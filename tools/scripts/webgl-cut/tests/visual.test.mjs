import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { deflateSync } from 'node:zlib';
import { analyzeFrame, decodePng, diffFrames, verifyVisuals } from '../visual.mjs';

function crc32(buf) {
    let c = 0xffffffff;
    for (let i = 0; i < buf.length; i++) {
        c ^= buf[i];
        for (let k = 0; k < 8; k++) c = (c >>> 1) ^ (0xedb88320 & -(c & 1));
    }
    return (c ^ 0xffffffff) >>> 0;
}

function chunk(type, data) {
    const t = Buffer.from(type, 'ascii');
    const len = Buffer.alloc(4);
    len.writeUInt32BE(data.length, 0);
    const crc = Buffer.alloc(4);
    crc.writeUInt32BE(crc32(Buffer.concat([t, data])), 0);
    return Buffer.concat([len, t, data, crc]);
}

function makePng(width, height, pixelFn) {
    const ihdr = Buffer.alloc(13);
    ihdr.writeUInt32BE(width, 0);
    ihdr.writeUInt32BE(height, 4);
    ihdr[8] = 8; // bit depth
    ihdr[9] = 6; // RGBA
    const raw = Buffer.alloc(height * (1 + width * 4));
    for (let y = 0; y < height; y++) {
        const row = y * (1 + width * 4);
        raw[row] = 0; // filter None
        for (let x = 0; x < width; x++) {
            const [r, g, b, a = 255] = pixelFn(x, y);
            raw[row + 1 + x * 4] = r;
            raw[row + 1 + x * 4 + 1] = g;
            raw[row + 1 + x * 4 + 2] = b;
            raw[row + 1 + x * 4 + 3] = a;
        }
    }
    return Buffer.concat([
        Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
        chunk('IHDR', ihdr),
        chunk('IDAT', deflateSync(raw)),
        chunk('IEND', Buffer.alloc(0)),
    ]);
}

test('visual detects blank/black frames and motion delta', () => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'visual-test-'));
    try {
        const black = path.join(dir, 'black.png');
        const sceneA = path.join(dir, 'start.png');
        const sceneB = path.join(dir, 'end.png');
        fs.writeFileSync(black, makePng(32, 32, () => [0, 0, 0]));
        fs.writeFileSync(sceneA, makePng(32, 32, (x, y) => [x * 8, y * 8, (x + y) * 4]));
        fs.writeFileSync(sceneB, makePng(32, 32, (x, y) => [255 - x * 8, y * 8, 180]));

        assert.equal(decodePng(fs.readFileSync(sceneA)).width, 32);
        assert.equal(analyzeFrame(black).isBlank, true);
        assert.equal(analyzeFrame(sceneA).isBlank, false);
        assert.equal(diffFrames(sceneA, sceneA).changedRatio, 0);
        assert(diffFrames(sceneA, sceneB).changedRatio > 0.5);

        const okMotion = verifyVisuals(dir, { requireMotion: true });
        assert.equal(okMotion.ok, true);

        fs.copyFileSync(sceneA, sceneB);
        const staticFail = verifyVisuals(dir, { requireMotion: true });
        assert.equal(staticFail.ok, false);
        assert.match(staticFail.issues[0], /static canvas/);

        fs.copyFileSync(black, sceneA);
        const blankFail = verifyVisuals(dir, { requireMotion: false });
        assert.equal(blankFail.ok, false);
        assert.match(blankFail.issues[0], /blank\/flat frame/);
    } finally {
        fs.rmSync(dir, { recursive: true, force: true });
    }
});
