// Pure Node PNG decoder and automated visual sanity checks (no external dependencies).
// Detects blank/black/flat frames (e.g. missing Quad or broken SRP) and frozen gameplay canvases.
import fs from 'node:fs';
import { inflateSync } from 'node:zlib';

const PNG_SIGNATURE = Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]);

function paeth(a, b, c) {
    const p = a + b - c;
    const pa = Math.abs(p - a);
    const pb = Math.abs(p - b);
    const pc = Math.abs(p - c);
    return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
}

export function decodePng(buffer) {
    if (buffer.length < 24 || !buffer.subarray(0, 8).equals(PNG_SIGNATURE))
        throw new Error('Not a valid PNG file');
    let offset = 8;
    let width = 0;
    let height = 0;
    let bitDepth = 0;
    let colorType = 0;
    const idat = [];
    while (offset + 8 <= buffer.length) {
        const len = buffer.readUInt32BE(offset);
        const type = buffer.toString('ascii', offset + 4, offset + 8);
        const data = buffer.subarray(offset + 8, offset + 8 + len);
        offset += 12 + len;
        if (type === 'IHDR') {
            width = data.readUInt32BE(0);
            height = data.readUInt32BE(4);
            bitDepth = data[8];
            colorType = data[9];
        } else if (type === 'IDAT') {
            idat.push(data);
        } else if (type === 'IEND') {
            break;
        }
    }
    if (bitDepth !== 8 || (colorType !== 2 && colorType !== 6))
        throw new Error(`Unsupported PNG format: depth=${bitDepth} colorType=${colorType}`);
    const bpp = colorType === 6 ? 4 : 3;
    const stride = width * bpp;
    const raw = inflateSync(Buffer.concat(idat));
    if (raw.length < height * (stride + 1))
        throw new Error('Truncated PNG image data');
    const prev = new Uint8Array(stride);
    const curr = new Uint8Array(stride);
    const rgba = new Uint8Array(width * height * 4);
    for (let y = 0; y < height; y++) {
        const filter = raw[y * (stride + 1)];
        const rowOffset = y * (stride + 1) + 1;
        for (let i = 0; i < stride; i++) {
            const x = raw[rowOffset + i];
            const a = i >= bpp ? curr[i - bpp] : 0;
            const b = prev[i];
            const c = i >= bpp ? prev[i - bpp] : 0;
            if (filter === 0) curr[i] = x;
            else if (filter === 1) curr[i] = (x + a) & 255;
            else if (filter === 2) curr[i] = (x + b) & 255;
            else if (filter === 3) curr[i] = (x + ((a + b) >> 1)) & 255;
            else if (filter === 4) curr[i] = (x + paeth(a, b, c)) & 255;
            else throw new Error(`Unsupported PNG filter ${filter}`);
        }
        const dstRow = y * width * 4;
        if (bpp === 4) {
            rgba.set(curr, dstRow);
        } else {
            for (let x = 0; x < width; x++) {
                rgba[dstRow + x * 4] = curr[x * 3];
                rgba[dstRow + x * 4 + 1] = curr[x * 3 + 1];
                rgba[dstRow + x * 4 + 2] = curr[x * 3 + 2];
                rgba[dstRow + x * 4 + 3] = 255;
            }
        }
        prev.set(curr);
    }
    return { width, height, rgba };
}

export function analyzeFrame(pngPath) {
    const { width, height, rgba } = decodePng(fs.readFileSync(pngPath));
    const pixels = width * height;
    // Sample every 2nd pixel in each dimension for speed (~4x faster with identical statistics).
    let count = 0;
    let sum = 0;
    let sumSq = 0;
    let nonDark = 0;
    const buckets = new Set();
    for (let y = 0; y < height; y += 2) {
        for (let x = 0; x < width; x += 2) {
            const i = (y * width + x) * 4;
            const r = rgba[i];
            const g = rgba[i + 1];
            const b = rgba[i + 2];
            const luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            sum += luma;
            sumSq += luma * luma;
            if (luma > 18) nonDark++;
            buckets.add(((r >> 4) << 8) | ((g >> 4) << 4) | (b >> 4));
            count++;
        }
    }
    const meanLuma = sum / Math.max(1, count);
    const variance = Math.max(0, sumSq / Math.max(1, count) - meanLuma * meanLuma);
    const stdLuma = Math.sqrt(variance);
    const nonDarkRatio = nonDark / Math.max(1, count);
    const isBlank = stdLuma < 2.0 || buckets.size < 4 || nonDarkRatio < 0.015;
    return {
        width,
        height,
        pixels,
        meanLuma: +meanLuma.toFixed(2),
        stdLuma: +stdLuma.toFixed(2),
        nonDarkRatio: +nonDarkRatio.toFixed(4),
        uniqueBuckets: buckets.size,
        isBlank,
    };
}

export function diffFrames(pngPathA, pngPathB) {
    const a = decodePng(fs.readFileSync(pngPathA));
    const b = decodePng(fs.readFileSync(pngPathB));
    if (a.width !== b.width || a.height !== b.height)
        return { resized: true, changedRatio: 1, meanAbsDiff: 255 };
    let count = 0;
    let changed = 0;
    let totalDiff = 0;
    for (let y = 0; y < a.height; y += 2) {
        for (let x = 0; x < a.width; x += 2) {
            const i = (y * a.width + x) * 4;
            const d = (Math.abs(a.rgba[i] - b.rgba[i]) +
                       Math.abs(a.rgba[i + 1] - b.rgba[i + 1]) +
                       Math.abs(a.rgba[i + 2] - b.rgba[i + 2])) / 3;
            totalDiff += d;
            if (d > 8) changed++;
            count++;
        }
    }
    return {
        resized: false,
        changedRatio: +(changed / Math.max(1, count)).toFixed(4),
        meanAbsDiff: +(totalDiff / Math.max(1, count)).toFixed(2),
    };
}

export function verifyVisuals(folder, { requireMotion = false, frames = ['start.png', 'end.png'] } = {}) {
    const stats = {};
    const issues = [];
    for (const name of frames) {
        const full = `${folder}/${name}`;
        if (!fs.existsSync(full)) continue;
        const info = analyzeFrame(full);
        stats[name] = info;
        if (info.isBlank)
            issues.push(`${name}: blank/flat frame (std=${info.stdLuma}, buckets=${info.uniqueBuckets}, nonDark=${info.nonDarkRatio})`);
    }
    let delta = null;
    const startPath = `${folder}/start.png`;
    const endPath = `${folder}/end.png`;
    if (requireMotion && fs.existsSync(startPath) && fs.existsSync(endPath)) {
        delta = diffFrames(startPath, endPath);
        if (!delta.resized && delta.changedRatio < 0.002 && delta.meanAbsDiff < 0.5)
            issues.push(`static canvas between start.png and end.png (changed=${delta.changedRatio}, diff=${delta.meanAbsDiff})`);
    }
    return { ok: issues.length === 0, stats, delta, issues };
}
