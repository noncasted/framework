// Extracts frame-time percentiles, boot spans, and peak WASM heap from a CDP/probe session for stand/run.mjs.
const MIB = 1024 * 1024;

function round2(v) {
    return Math.round(v * 100) / 100;
}

export function percentile(sorted, p) {
    if (!sorted.length) return null;
    if (sorted.length === 1) return sorted[0];
    const idx = (p / 100) * (sorted.length - 1);
    const lo = Math.floor(idx);
    const hi = Math.ceil(idx);
    if (lo === hi) return sorted[lo];
    return sorted[lo] + (sorted[hi] - sorted[lo]) * (idx - lo);
}

export function summarizeFrameTimes(samples) {
    if (!Array.isArray(samples) || !samples.length)
        return { p50: null, p95: null, p99: null, sampleCount: 0 };
    const valid = samples.filter((v) => typeof v === 'number' && Number.isFinite(v) && v > 0);
    if (!valid.length)
        return { p50: null, p95: null, p99: null, sampleCount: 0 };
    valid.sort((a, b) => a - b);
    return {
        p50: round2(percentile(valid, 50)),
        p95: round2(percentile(valid, 95)),
        p99: round2(percentile(valid, 99)),
        sampleCount: valid.length,
    };
}

export function summarizeBoot(raw) {
    const spans = {};
    let totalMs = null;

    if (raw && Array.isArray(raw.startupSpans) && raw.startupSpans.length) {
        let minStart = Infinity;
        let maxEnd = -Infinity;
        let sum = 0;
        for (const s of raw.startupSpans) {
            if (!s || typeof s.name !== 'string') continue;
            const dur = typeof s.duration === 'number' && Number.isFinite(s.duration)
                ? s.duration
                : (typeof s.start === 'number' && typeof s.end === 'number' ? s.end - s.start : null);
            if (dur === null || !Number.isFinite(dur) || dur < 0) continue;
            spans[s.name] = round2(dur);
            sum += dur;
            if (typeof s.start === 'number' && typeof s.end === 'number') {
                if (s.start < minStart) minStart = s.start;
                if (s.end > maxEnd) maxEnd = s.end;
            }
        }
        if (Object.keys(spans).length)
            totalMs = Number.isFinite(minStart) && maxEnd >= minStart ? round2(maxEnd - minStart) : round2(sum);
    } else if (raw && Array.isArray(raw.measures) && raw.measures.length) {
        const unity = raw.measures.filter((m) => m && typeof m.name === 'string' && m.name.startsWith('Unity: '));
        const list = unity.length ? unity : raw.measures;
        let minStart = Infinity;
        let maxEnd = -Infinity;
        let sum = 0;
        for (const m of list) {
            if (!m || typeof m.name !== 'string') continue;
            if (typeof m.duration !== 'number' || !Number.isFinite(m.duration) || m.duration < 0) continue;
            spans[m.name] = round2(m.duration);
            sum += m.duration;
            if (typeof m.startTime === 'number' && Number.isFinite(m.startTime)) {
                if (m.startTime < minStart) minStart = m.startTime;
                const end = m.startTime + m.duration;
                if (end > maxEnd) maxEnd = end;
            }
        }
        if (Object.keys(spans).length)
            totalMs = Number.isFinite(minStart) && maxEnd >= minStart ? round2(maxEnd - minStart) : round2(sum);
    }

    if (totalMs === null && raw && typeof raw.firstGlFrameMs === 'number' && Number.isFinite(raw.firstGlFrameMs) && raw.firstGlFrameMs > 0)
        totalMs = round2(raw.firstGlFrameMs);
    if (totalMs === null && raw?.nav && typeof raw.nav.loadEventEnd === 'number' && raw.nav.loadEventEnd > 0)
        totalMs = round2(raw.nav.loadEventEnd);

    return { totalMs, spans };
}

export function summarizeWasmHeap(raw) {
    if (!raw || typeof raw !== 'object')
        return null;
    if (typeof raw.peakTotalBytes !== 'number' || !Number.isFinite(raw.peakTotalBytes) || raw.peakTotalBytes <= 0)
        return null;
    const used = typeof raw.peakUsedBytes === 'number' && Number.isFinite(raw.peakUsedBytes) && raw.peakUsedBytes > 0
        ? round2(raw.peakUsedBytes / MIB)
        : null;
    return { peakTotalMB: round2(raw.peakTotalBytes / MIB), peakUsedMB: used };
}

const COLLECT_EXPR = `(() => {
    const gp = window.__gp;
    const measures = typeof performance.getEntriesByType === 'function'
        ? performance.getEntriesByType('measure').map(m => ({ name: m.name, startTime: m.startTime, duration: m.duration }))
        : [];
    const navList = typeof performance.getEntriesByType === 'function' ? performance.getEntriesByType('navigation') : [];
    const nav = navList && navList[0] ? { loadEventEnd: navList[0].loadEventEnd, domContentLoadedEventEnd: navList[0].domContentLoadedEventEnd } : null;
    const startupSpans = Array.isArray(window.__startupSpans) ? window.__startupSpans : null;
    return {
        frameTimes: gp && typeof gp.frameTimes === 'function' ? gp.frameTimes() : [],
        heap: gp && typeof gp.heap === 'function' ? gp.heap() : null,
        boot: {
            firstGlFrameMs: gp && typeof gp.firstGlFrameMs === 'number' ? gp.firstGlFrameMs : null,
            startupSpans,
            measures,
            nav,
        },
    };
})()`;

export async function collectMetrics(session) {
    const raw = await session.evaluate(COLLECT_EXPR);
    return {
        frameTimes: summarizeFrameTimes(raw?.frameTimes),
        boot: summarizeBoot(raw?.boot),
        wasmHeap: summarizeWasmHeap(raw?.heap),
    };
}
