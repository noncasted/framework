// Interactive driver of a playtest post on the profile of reddit-check: an agent appends commands to a file, one per line,
// and reads the output (the console of the game frame, every /api/* call with its body and answer, the replies).
//   node tools/scripts/reddit/drive.mjs (--app <dir> | --url <post url>) [--cmd <file>] [--mobile] [--size WxH] [--dpr N] [--no-play]
// --app: the playtest of the Devvit app in <dir> (its devvit.json, as reddit-check.mjs); --url outside Reddit (the post of
// the local stand-in, stand.mjs) is the post itself, opened in a fresh profile; its effects (`stand: ...`) are printed.
// --mobile: a phone (390x844 unless --size, DPR 3 unless --dpr, touch, mobile UA); --size: the viewport (844x390 a phone in
// landscape). Touch commands want --dpr 1: with a DPR above 1 Chromium places the touches of the out-of-process frame of the
// stand-in now and then at the point divided by the DPR (a tap on MENU lands top left: seen 2026-12-05).
// Without --no-play the PLAY of the poster is clicked first.
// Commands (fractions fx fy of the game canvas; names of shots go to builds/reddit-check-<name>.png of the
// current folder):
//   tap fx fy                mouse click on the canvas
//   touch fx fy              touch tap on the canvas (touchStart, 100 ms, touchEnd)
//   swipe fx fy dy [n]       touch drag from the point: n touchMove steps (10) of dy px each (-30 = finger up), then
//                            touchEnd; prints scrollY of the page before and after
//   shot name | pageshot name   the canvas region / the whole viewport
//   eval js | pageeval js    evaluate in the game frame / the top page (awaits promises)
//   pageclick x y            mouse click at a point of the top page (CSS px of the viewport)
//   goto url                 navigate the top page
//   quit
import fs from 'node:fs';
import path from 'node:path';
import { freshProfile, launch } from './cdp.mjs';
import { isReddit } from './post.mjs';
import { playtestUrl } from './playtest.mjs';

const sleep = (ms) => new Promise(r => setTimeout(r, ms));
const args = process.argv.slice(2);
const flag = (name) => args.includes(name);
const value = (name, fallback) => (args.includes(name) ? args[args.indexOf(name) + 1] : fallback);
const URL_ = flag('--app') ? playtestUrl(path.resolve(value('--app'))) : value('--url');
if (!URL_) {
    console.error('Usage: drive.mjs (--app <dir> | --url <post url>) [--cmd <file>] [--mobile] [--size WxH] [--dpr N] [--no-play]');
    process.exit(2);
}
const CMD = value('--cmd', '/tmp/reddit-drive.cmd');
const MOBILE = flag('--mobile');
const DPR = Number(value('--dpr', '3'));
const [WIDTH, HEIGHT] = value('--size', MOBILE ? '390x844' : '1280x1100').split('x').map(Number);
const REDDIT = isReddit(URL_);
const MOBILE_UA = 'Mozilla/5.0 (Linux; Android 13; 23053RN02Y) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36';
const SHOTS = path.resolve('builds') + '/';
fs.mkdirSync(SHOTS, { recursive: true });
fs.writeFileSync(CMD, '');

const { browser, page } = await launch({ visible: false, width: WIDTH, height: HEIGHT, ...(REDDIT ? {} : { profile: freshProfile() }) });
const sessions = new Map();
const t0 = Date.now();
const ts = () => ((Date.now() - t0) / 1000).toFixed(1).padStart(6);
const enable = async (sid) => {
    const send = (m, p) => browser.send(m, p, sid);
    await Promise.all([send('Runtime.enable'), send('Network.enable'), send('Log.enable').catch(() => {}), send('Page.enable').catch(() => {})]);
    if (MOBILE) {
        await send('Emulation.setTouchEmulationEnabled', { enabled: true, maxTouchPoints: 5 }).catch(() => {});
        // An out-of-process frame keeps the user agent of the browser unless overridden in its own session.
        await send('Emulation.setUserAgentOverride', { userAgent: MOBILE_UA }).catch(() => {});
    }
    // A new frame waits until its session is set up (its user agent above), then runs.
    await send('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: true, flatten: true });
    await send('Runtime.runIfWaitingForDebugger').catch(() => {});
};
browser.on('Target.attachedToTarget', ({ sessionId, targetInfo }, parent) => {
    sessions.set(sessionId, { url: targetInfo.url, targetId: targetInfo.targetId, parent, kind: targetInfo.type });
    enable(sessionId).catch(() => {});
});
browser.on('Target.targetInfoChanged', ({ targetInfo }) => {
    for (const s of sessions.values()) if (s.targetId === targetInfo.targetId) s.url = targetInfo.url;
});
browser.on('Runtime.consoleAPICalled', ({ type, args: a }, sid) => {
    const s = sessions.get(sid);
    const text = a.map(x => x.value ?? x.description ?? x.type).join(' ');
    if (!s || /GPU stall|swiftshader|memorysetup|reduce startup time/.test(text)) return;
    if (s.kind === 'page' && !/Intervention|cancel|^stand: /i.test(text)) return;
    console.log(`${ts()} [${type}] ${text.split('\n')[0].slice(0, 400)}`);
});
browser.on('Log.entryAdded', ({ entry }) => {
    if (/Intervention|cancel/i.test(entry.text)) console.log(`${ts()} [${entry.level}] ${entry.text.slice(0, 300)}`);
});
browser.on('Runtime.exceptionThrown', ({ exceptionDetails }) =>
    console.log(`${ts()} [exception] ${(exceptionDetails.exception?.description ?? exceptionDetails.text).split('\n')[0]}`));
const requests = new Map();
// The calls of the game to its server: /api/* of the webview (*-webview.devvit.net on Reddit, any frame of the stand-in).
browser.on('Network.requestWillBeSent', ({ requestId, request }, sid) => {
    if (REDDIT ? /devvit\.net\/api\//.test(request.url) : sid !== page.id && /^\/api\//.test(new URL(request.url).pathname))
        requests.set(requestId, { url: request.url, method: request.method, body: request.postData });
});
browser.on('Network.responseReceived', ({ requestId, response }, sid) => {
    const r = requests.get(requestId);
    if (r) { r.status = response.status; r.sid = sid; }
});
browser.on('Network.loadingFinished', async ({ requestId }) => {
    const r = requests.get(requestId);
    if (!r) return;
    let body = '';
    try { body = (await browser.send('Network.getResponseBody', { requestId }, r.sid)).body; } catch { /* no body */ }
    console.log(`${ts()} API ${r.method} ${new URL(r.url).pathname} ${r.body ? r.body.slice(0, 200) : ''} -> ${r.status} ${body.slice(0, 400)}`);
});

if (MOBILE) {
    await page.send('Emulation.setDeviceMetricsOverride', { width: WIDTH, height: HEIGHT, deviceScaleFactor: DPR, mobile: true });
    await page.send('Emulation.setTouchEmulationEnabled', { enabled: true, maxTouchPoints: 5 });
    await page.send('Emulation.setUserAgentOverride', { userAgent: MOBILE_UA });
}
await enable(page.id);
sessions.set(page.id, { url: 'page', kind: 'page' });

const evaluate = async (sid, expression) =>
    (await browser.send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true }, sid)).result;

// The newest frame with the canvas: the expanded view over the post when one is open.
async function gameFrame() {
    for (const [sid, s] of [...sessions].reverse()) {
        if (s.kind !== 'iframe' || (REDDIT && !/-webview\.devvit\.net$/.test(new URL(s.url).host))) continue;
        try {
            const result = await evaluate(sid, `(() => { const c = document.getElementById('game-canvas'); if (!c) return null;
                const r = c.getBoundingClientRect(); return JSON.stringify({ x: r.x, y: r.y, w: r.width, h: r.height }); })()`);
            if (result.value) return { sid, rect: JSON.parse(result.value) };
        } catch { /* a frame going away */ }
    }
    return null;
}

// The position of a frame in the top page: the box of its owner element in the parent frame, up the chain of frames.
async function frameOffset(sid) {
    const s = sessions.get(sid);
    if (!s || !s.parent || !sessions.has(s.parent)) return { x: 0, y: 0 };
    await browser.send('DOM.enable', {}, s.parent);
    const { backendNodeId } = await browser.send('DOM.getFrameOwner', { frameId: s.targetId }, s.parent);
    const { model } = await browser.send('DOM.getBoxModel', { backendNodeId }, s.parent);
    const above = await frameOffset(s.parent);
    return { x: model.content[0] + above.x, y: model.content[1] + above.y };
}

async function click(sid, x, y) {
    for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased'])
        await browser.send('Input.dispatchMouseEvent', { type, x, y, button: 'left', clickCount: 1 }, sid);
}

// Touch points of an out-of-process frame are in the coordinates of the top page: the frame offset is added.
async function touchPoint(g, fx, fy) {
    const off = await frameOffset(g.sid);
    return { x: off.x + g.rect.x + g.rect.w * fx, y: off.y + g.rect.y + g.rect.h * fy };
}

const scrollY = async () => (await evaluate(page.id, 'window.scrollY')).value;

await page.send('Page.navigate', { url: URL_ });
await sleep(REDDIT ? 10000 : 2000);
if (REDDIT && !/\/comments\//.test(URL_)) {
    const post = (await evaluate(page.id, `(() => { const sub = location.pathname.match(/^\\/r\\/[^/]+/)?.[0] ?? '';
        const a = [...document.querySelectorAll('a[href*="' + sub + '/comments/"]')][0]; return a ? a.href : null; })()`)).value;
    console.log(`${ts()} newest post: ${post}`);
}
if (!flag('--no-play')) {
    for (let i = 0; i < 15; i++) {
        const g = await gameFrame();
        if (g) {
            const result = await evaluate(g.sid, `(() => { const b = document.querySelector('#poster-play:not([hidden])'); if (!b) return null;
                b.scrollIntoView({ block: 'center' }); const r = b.getBoundingClientRect(); return JSON.stringify({ x: r.x + r.width / 2, y: r.y + r.height / 2 }); })()`);
            if (result.value) {
                const p = JSON.parse(result.value);
                await click(g.sid, p.x, p.y);
                console.log(`${ts()} PLAY clicked`);
                break;
            }
        }
        await sleep(1000);
    }
}
console.log(`${ts()} READY for commands (${CMD})`);

let done = 0;
for (;;) {
    const lines = fs.readFileSync(CMD, 'utf8').split('\n').filter(Boolean);
    while (done < lines.length) {
        const [cmd, ...rest] = lines[done++].split(' ');
        try {
            if (cmd === 'quit') { await browser.close(); process.exit(0); }
            if (cmd === 'goto') { await page.send('Page.navigate', { url: rest[0] }); console.log(`${ts()} goto ${rest[0]}`); continue; }
            if (cmd === 'pageeval') { const r = await evaluate(page.id, rest.join(' ')); console.log(`${ts()} pageeval: ${JSON.stringify(r.value ?? r.description).slice(0, 3000)}`); continue; }
            if (cmd === 'pageclick') { await click(page.id, Number(rest[0]), Number(rest[1])); console.log(`${ts()} pageclick ${rest[0]},${rest[1]}`); continue; }
            if (cmd === 'pageshot') {
                const { data } = await page.send('Page.captureScreenshot', { format: 'png' });
                fs.writeFileSync(`${SHOTS}reddit-check-${rest[0]}.png`, Buffer.from(data, 'base64'));
                console.log(`${ts()} pageshot ${rest[0]}`);
                continue;
            }
            const g = await gameFrame();
            if (!g) { console.log(`${ts()} ERR ${cmd}: no game frame`); continue; }
            if (cmd === 'tap') {
                const [fx, fy] = rest.map(Number);
                await click(g.sid, g.rect.x + g.rect.w * fx, g.rect.y + g.rect.h * fy);
                console.log(`${ts()} tap ${fx},${fy}`);
            } else if (cmd === 'touch') {
                const p = await touchPoint(g, Number(rest[0]), Number(rest[1]));
                await browser.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [p] }, g.sid);
                await sleep(100);
                await browser.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] }, g.sid);
                console.log(`${ts()} touch ${rest[0]},${rest[1]}`);
            } else if (cmd === 'swipe') {
                const [fx, fy, dy, n = 10] = rest.map(Number);
                const p = await touchPoint(g, fx, fy);
                const before = await scrollY();
                await browser.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [p] }, g.sid);
                for (let i = 1; i <= n; i++) {
                    await sleep(16);
                    await browser.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: p.x, y: p.y + dy * i }] }, g.sid);
                }
                await browser.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] }, g.sid);
                await sleep(800);
                console.log(`${ts()} swipe ${fx},${fy} ${n}x${dy}px: scrollY ${before} -> ${await scrollY()}`);
            } else if (cmd === 'shot') {
                const off = await frameOffset(g.sid);
                const { data } = await page.send('Page.captureScreenshot', { format: 'png',
                    clip: { x: off.x + g.rect.x, y: off.y + g.rect.y + await scrollY(), width: g.rect.w, height: g.rect.h, scale: 1 } });
                fs.writeFileSync(`${SHOTS}reddit-check-${rest[0]}.png`, Buffer.from(data, 'base64'));
                console.log(`${ts()} shot ${rest[0]} (${Math.round(g.rect.w)}x${Math.round(g.rect.h)})`);
            } else if (cmd === 'eval') {
                const r = await evaluate(g.sid, rest.join(' '));
                console.log(`${ts()} eval: ${JSON.stringify(r.value ?? r.description).slice(0, 3000)}`);
            } else {
                console.log(`${ts()} ERR unknown command ${cmd}`);
            }
        } catch (e) { console.log(`${ts()} ERR ${cmd}: ${e.message}`); }
    }
    await sleep(300);
}
