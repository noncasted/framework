// A part of reddit-check.mjs, not a command of its own.
import { host } from './record.mjs';

const sleep = (ms) => new Promise(r => setTimeout(r, ms));

// The splash of the post: the frame whose document has #start-button (an expanded view), or the PLAY of the poster
// (#poster-play, shown when Unity loads by a tap). Clicked with the mouse of its own target.
export async function clickLaunch(browser, state, timeoutMs) {
    const deadline = Date.now() + timeoutMs;
    while (Date.now() < deadline) {
        for (const [sessionId, s] of state.sessions) {
            if (s.kind !== 'iframe' && s.kind !== 'page') continue;
            let rect;
            try {
                const { result } = await browser.send('Runtime.evaluate', {
                    expression: `(() => { const b = document.getElementById('start-button') ?? document.querySelector('#poster-play:not([hidden])'); if (!b) return null;
                        b.scrollIntoView({ block: 'center' }); const r = b.getBoundingClientRect();
                        return JSON.stringify({ x: r.x + r.width / 2, y: r.y + r.height / 2, w: r.width }); })()`,
                    returnByValue: true,
                }, sessionId);
                rect = result.value ? JSON.parse(result.value) : null;
            } catch { continue; }
            if (!rect || rect.w === 0) continue;
            for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased'])
                await browser.send('Input.dispatchMouseEvent', { type, x: rect.x, y: rect.y, button: 'left', clickCount: 1 }, sessionId);
            return host(s.url);
        }
        await sleep(1000);
    }
    return null;
}

// The canvas of the game: a mouse click and / or a touch tap at one point, in the frame's own target.
export async function tapGame(browser, state, kind, tapX, tapY) {
    for (const [sessionId, s] of state.sessions) {
        if (s.kind !== 'iframe' && s.kind !== 'page') continue;
        let rect;
        try {
            const { result } = await browser.send('Runtime.evaluate', {
                expression: `(() => { const c = document.querySelector('canvas'); if (!c) return null; const r = c.getBoundingClientRect();
                    return JSON.stringify({ x: r.x, y: r.y, w: r.width, h: r.height }); })()`,
                returnByValue: true,
            }, sessionId);
            rect = result.value ? JSON.parse(result.value) : null;
        } catch { continue; }
        if (!rect || rect.w === 0) continue;
        const point = { x: rect.x + rect.w * tapX, y: rect.y + rect.h * tapY };
        const taps = [];
        if (kind === 'mouse' || kind === 'both') {
            for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased'])
                await browser.send('Input.dispatchMouseEvent', { type, ...point, button: 'left', clickCount: 1 }, sessionId);
            taps.push('mouse');
        }
        if (kind === 'both')
            await sleep(500);
        if (kind === 'touch' || kind === 'both') {
            // Chromium takes the touch points of an out-of-process frame in the coordinates of the top page, the mouse
            // in the frame's own: the touch is shifted by the offset of the frame.
            const offset = await frameOffset(browser, state, sessionId);
            const touch = { x: point.x + offset.x, y: point.y + offset.y };
            await browser.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [touch] }, sessionId);
            await sleep(100);
            await browser.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] }, sessionId);
            taps.push('touch');
        }
        const at = `${Math.round(point.x - rect.x)},${Math.round(point.y - rect.y)} of ${Math.round(rect.w)}x${Math.round(rect.h)}`;
        return { taps: taps.join(' + '), at, where: host(s.url) };
    }
    return null;
}

// The position of a frame in the top page: the box of its owner element in the parent frame, up the chain of frames.
export async function frameOffset(browser, state, sessionId) {
    const s = state.sessions.get(sessionId);
    if (!s || !s.parent || !state.sessions.has(s.parent)) return { x: 0, y: 0 };
    await browser.send('DOM.enable', {}, s.parent);
    const { backendNodeId } = await browser.send('DOM.getFrameOwner', { frameId: s.targetId }, s.parent);
    const { model } = await browser.send('DOM.getBoxModel', { backendNodeId }, s.parent);
    const above = await frameOffset(browser, state, s.parent);
    return { x: model.content[0] + above.x, y: model.content[1] + above.y };
}
