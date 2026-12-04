// Chromium with the persistent profile of reddit-check and a minimal CDP client over the browser socket with flat
// sessions (node >= 22: the built-in WebSocket and fetch). Not a command of its own: see reddit-check.mjs.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

export const CHROMIUM = process.env.CHROMIUM || '/usr/bin/chromium';

// The cookies of the Reddit account live here, outside every repository; one Chromium at a time may use it.
export const PROFILE = process.env.REDDIT_CHECK_PROFILE || path.join(os.homedir(), '.local/share/reddit-check/profile');

// A headless Chromium names itself HeadlessChrome in the user agent; Reddit answers such a browser differently.
// The login window keeps the cookies encrypted with the key of the keyring; the headless browser must read them the same way.
const PASSWORD_STORE = process.env.REDDIT_CHECK_PASSWORD_STORE || 'gnome-libsecret';

const USER_AGENT = 'Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36';

export function requireChromium(profile = PROFILE) {
    if (!fs.existsSync(CHROMIUM))
        throw new Error(`Chromium not found at ${CHROMIUM} (set CHROMIUM)`);
    fs.mkdirSync(profile, { recursive: true });
    if (fs.existsSync(path.join(profile, 'SingletonLock')))
        throw new Error(`The profile ${profile} is in use by another Chromium (close it, or remove SingletonLock if none runs)`);
}

// A fresh profile of its own for a page outside Reddit (the local stand-in): no cookies needed, no lock shared.
export function freshProfile() {
    return fs.mkdtempSync(path.join(os.tmpdir(), 'reddit-check-'));
}

// A visible window on the profile; resolves when the user closes it.
export function openWindow(url) {
    requireChromium();
    const chrome = spawn(CHROMIUM, [`--user-data-dir=${PROFILE}`, `--password-store=${PASSWORD_STORE}`, '--no-first-run', '--no-default-browser-check', url],
        { stdio: 'ignore' });
    return new Promise((resolve) => chrome.on('exit', resolve));
}

// A browser on the profile (headless unless `visible`), a session of its first page and its DevTools port.
export async function launch({ visible, width, height, profile = PROFILE }) {
    requireChromium(profile);
    const flags = [`--user-data-dir=${profile}`, `--password-store=${PASSWORD_STORE}`, '--remote-debugging-port=0', '--no-first-run', '--no-default-browser-check',
        '--autoplay-policy=no-user-gesture-required', `--window-size=${width},${height}`, `--user-agent=${USER_AGENT}`];
    if (!visible)
        flags.push('--headless=new');
    const chrome = spawn(CHROMIUM, [...flags, 'about:blank'], { stdio: ['ignore', 'ignore', 'pipe'], detached: true });

    const browserWs = await new Promise((resolve, reject) => {
        let buffer = '';
        const timer = setTimeout(() => reject(new Error('Chromium did not print its DevTools url in 20 s')), 20000);
        chrome.stderr.on('data', (d) => {
            buffer += d;
            const m = buffer.match(/DevTools listening on (ws:\/\/\S+)/);
            if (m) { clearTimeout(timer); resolve(m[1]); }
        });
        chrome.on('exit', (code) => { clearTimeout(timer); reject(new Error(`Chromium exited with ${code}: ${buffer.slice(-600)}`)); });
    });

    const browser = await connect(browserWs);
    browser.close = async () => {
        browser.closing = true;
        try { await browser.send('Browser.close'); } catch { /* the socket goes down with the browser */ }
        await new Promise((resolve) => {
            const timer = setTimeout(() => { try { process.kill(-chrome.pid, 'SIGKILL'); } catch { /* gone */ } resolve(); }, 5000);
            chrome.on('exit', () => { clearTimeout(timer); resolve(); });
            if (chrome.exitCode !== null) { clearTimeout(timer); resolve(); }
        });
    };
    chrome.on('exit', (code, signal) => {
        if (!browser.closing) browser.fail(new Error(`Chromium exited (${code ?? signal})`));
    });

    const { targetInfos } = await browser.send('Target.getTargets');
    const page = targetInfos.find(t => t.type === 'page');
    if (!page)
        throw new Error('Chromium has no page target');
    const { sessionId } = await browser.send('Target.attachToTarget', { targetId: page.targetId, flatten: true });
    return { browser, page: browser.session(sessionId, page), port: Number(new URL(browserWs).port) };
}

// One socket, many sessions: `send(method, params, sessionId)`, events to the listeners of `on(method, fn)` with
// (params, sessionId).
async function connect(url) {
    const ws = new WebSocket(url);
    await new Promise((resolve, reject) => { ws.onopen = resolve; ws.onerror = () => reject(new Error(`CDP socket ${url} failed`)); });
    let next = 1;
    const pending = new Map();
    const listeners = new Map();
    let failure = null;

    const client = {
        send(method, params = {}, sessionId) {
            if (failure) return Promise.reject(failure);
            const id = next++;
            const message = { id, method, params };
            if (sessionId) message.sessionId = sessionId;
            ws.send(JSON.stringify(message));
            return new Promise((resolve, reject) => pending.set(id, { resolve, reject, method }));
        },
        on(method, fn) {
            if (!listeners.has(method)) listeners.set(method, []);
            listeners.get(method).push(fn);
        },
        fail(error) {
            failure = error;
            for (const p of pending.values()) p.reject(error);
            pending.clear();
        },
        session(sessionId, info) {
            return { id: sessionId, info, send: (method, params) => client.send(method, params, sessionId) };
        },
    };

    ws.onmessage = (event) => {
        const message = JSON.parse(event.data);
        if (message.id) {
            const p = pending.get(message.id);
            if (!p) return;
            pending.delete(message.id);
            if (message.error) p.reject(new Error(`${p.method}: ${message.error.message}`));
            else p.resolve(message.result);
            return;
        }
        for (const fn of listeners.get(message.method) || [])
            fn(message.params, message.sessionId);
    };
    ws.onclose = () => client.fail(new Error('CDP socket closed'));
    return client;
}
