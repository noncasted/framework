#!/usr/bin/env node
// Opens the playtest of the Devvit app as a logged-in Reddit user and reports what the game did:
//
//   node tools/scripts/reddit/reddit-check.mjs login
//       a visible Chromium on the profile of the tool: log into Reddit, close the window. Once; the cookies stay in
//       ~/.local/share/reddit-check/profile (REDDIT_CHECK_PROFILE), outside every repository.
//   node tools/scripts/reddit/reddit-check.mjs check (--app <dir> | --url <playtest url>) [--wait <s>] [--shot <png>] [--visible]
//                                                       [--timing] [--cold] [--tap[=mouse|touch|both]] [--tap-x f] [--tap-y f]
//       headless on the same profile: opens the subreddit of the playtest, the newest post of the app, clicks the launch
//       button of its splash or the PLAY of the poster (a real mouse click: requestExpandedMode and the sound take the
//       event), waits, writes a screenshot and
//       prints the responses of Build/*, the failed requests (CSP among them) and the console of every frame. --timing: the
//       startup in ms from the click (the frame of the game, Build files, the marks of the page, the line of --ready <text> of the
//       game, or the first request whose url contains --ready-request <part>, e.g. /api/platform/journeys/app-ready); every response of StreamingAssets with its Range, status and Content-Range; --cold: the HTTP cache and the storage of the webviews cleared before the click; --tap: after the wait, one tap on the
//       canvas of the game (its frame's own target), 3 s before the screenshot: a mouse click (--tap, --tap=mouse), a touch
//       (--tap=touch) or both, the mouse and 500 ms later the touch at the same point (--tap=both: two taps, a toggle sees
//       two); --tap-x / --tap-y: the point, fractions of the canvas from the left and the top (0.5, 0.5), each implies --tap.
//   node tools/scripts/reddit/reddit-check.mjs lighthouse (--app <dir> | --url <playtest url>) [--out <dir>] [--name <n>]
//       Lighthouse (mobile) of the webview of the game as Reddit measures the inline view: the same headless browser on the
//       profile opens the post, takes the src of the frame of the game and Lighthouse opens it in a new tab of that
//       browser (its DevTools port, the cookies of the login). Reports: builds/lighthouse/<name>.report.{html,json}.
//   node tools/scripts/reddit/reddit-check.mjs lighthouse-local (--app <dir> | --dir <built page>) [--out <dir>] [--name <n>]
//       the same for a local build without a login: `npm run build` in the app, then this serves <app>/dist/client (or
//       --dir) with the headers of Reddit (lighthouse.mjs) and runs Lighthouse in its own headless Chromium.
//
// --app <dir>: the Devvit app of the game; the playtest url is https://www.reddit.com/r/<dev.subreddit>/?playtest=<name> of
// its devvit.json. --url outside Reddit (the post of the local stand-in, stand.mjs: http://localhost:7480/) is opened as the
// post itself in a fresh profile. Paths (--shot, --out) are relative to the current folder (builds/ of the game when run from its root).
//
// Exit code: 0 the game ran (no error in the console of its frame, every Build file 200), 1 otherwise, 2 could not run.
import fs from 'node:fs';
import path from 'node:path';
import { freshProfile, launch, openWindow, PROFILE } from './cdp.mjs';
import { clickLaunch, tapGame } from './input.mjs';
import { clearCaches, isReddit, openPost } from './post.mjs';
import { record } from './record.mjs';
import { report } from './report.mjs';
import { playtestUrl, UsageError } from './playtest.mjs';
import { timing } from './timing.mjs';
import { runLighthouse, serveLocal } from './lighthouse.mjs';

const WIDTH = 1280;
const HEIGHT = 900;

const sleep = (ms) => new Promise(r => setTimeout(r, ms));

const USAGE = 'Usage: reddit-check.mjs login'
    + ' | check (--app dir | --url u) [--wait s] [--shot png] [--visible] [--timing (--ready text | --ready-request url-part)] [--cold] [--tap[=mouse|touch|both]] [--tap-x f] [--tap-y f]'
    + ' | lighthouse (--app dir | --url u) [--out dir] [--name n] | lighthouse-local (--app dir | --dir d) [--out dir] [--name n]';



function parse(argv) {
    const options = { command: argv[0], url: null, wait: 30, shot: path.resolve('builds/reddit-check.png'), visible: false,
        timing: false, ready: null, readyRequest: null, cold: false, tap: null, tapX: 0.5, tapY: 0.5, out: path.resolve('builds/lighthouse'), name: null,
        dir: null };
    for (let i = 1; i < argv.length; i++) {
        const a = argv[i];
        if (a === '--app') { const app = path.resolve(argv[++i]); options.url = playtestUrl(app); options.dir ??= path.join(app, 'dist/client'); }
        else if (a === '--url') options.url = argv[++i];
        else if (a === '--wait') options.wait = Number(argv[++i]);
        else if (a === '--shot') options.shot = path.resolve(argv[++i]);
        else if (a === '--visible') options.visible = true;
        else if (a === '--out') options.out = path.resolve(argv[++i]);
        else if (a === '--name') options.name = argv[++i];
        else if (a === '--dir') options.dir = path.resolve(argv[++i]);
        else if (a === '--timing') options.timing = true;
        else if (a === '--ready') options.ready = argv[++i];
        else if (a === '--ready-request') options.readyRequest = argv[++i];
        else if (a === '--cold') options.cold = true;
        else if (a === '--tap') options.tap = 'mouse';
        else if (a.startsWith('--tap=')) options.tap = tapKind(a.slice('--tap='.length));
        else if (a === '--tap-x') { options.tap ??= 'mouse'; options.tapX = fraction(a, argv[++i]); }
        else if (a === '--tap-y') { options.tap ??= 'mouse'; options.tapY = fraction(a, argv[++i]); }
        else throw new UsageError(`Unknown argument ${a}`);
    }
    if (!['login', 'check', 'lighthouse', 'lighthouse-local'].includes(options.command))
        throw new UsageError(options.command ? `Unknown command ${options.command}` : 'No command');
    if ((options.command === 'check' || options.command === 'lighthouse') && !options.url)
        throw new UsageError(`${options.command} needs --app or --url`);
    if (options.timing && !options.ready && !options.readyRequest)
        throw new UsageError('--timing needs --ready <the start of the log line of the game when it is ready> or --ready-request <a part of the url of the request it sends when ready>');
    if (options.command === 'lighthouse-local' && !options.dir)
        throw new UsageError('lighthouse-local needs --app or --dir');
    return options;
}

function tapKind(kind) {
    if (kind !== 'mouse' && kind !== 'touch' && kind !== 'both')
        throw new UsageError(`--tap=${kind}: expected mouse, touch or both`);
    return kind;
}

function fraction(name, value) {
    const f = Number(value);
    if (!(f >= 0 && f <= 1))
        throw new UsageError(`${name} ${value}: expected a fraction of the canvas, 0..1`);
    return f;
}

async function check(options) {
    const { browser, page } = await launch({ visible: options.visible, width: WIDTH, height: HEIGHT,
        ...(isReddit(options.url) ? {} : { profile: freshProfile() }) });
    const state = record(browser, page);
    try {
        await state.enable(page.id);
        await openPost(page, options);

        // The inline view starts the game with the post: --timing reloads the post (after clearing the caches with --cold)
        // and counts from the reload. An expanded view has a launch button: it counts from the click.
        let startedAt = Date.now();
        if (options.timing || options.cold) {
            if (options.cold)
                await clearCaches(browser, state);
            state.log.length = 0;
            state.responses.clear();
            state.failures.length = 0;
            startedAt = Date.now();
            await page.send('Page.reload', { ignoreCache: options.cold });
            await sleep(3000);
        }

        const clicked = await clickLaunch(browser, state, 10000);
        if (clicked) {
            startedAt = Date.now();
            console.log(`launch: clicked in ${clicked}`);
        } else {
            console.log('launch: no #start-button / PLAY, the inline view starts by itself');
        }

        if (options.timing)
            await timing(browser, state, startedAt, options.wait * 1000, clicked ? 'click' : 'reload of the post', options.ready, options.readyRequest);
        else
            await sleep(options.wait * 1000);

        if (options.tap) {
            const tapped = await tapGame(browser, state, options.tap, options.tapX, options.tapY);
            console.log(tapped ? `tap: ${tapped.taps} at ${tapped.at} in ${tapped.where}` : 'tap: no canvas in the webviews');
            await sleep(3000);
        }

        fs.mkdirSync(path.dirname(options.shot), { recursive: true });
        const { data } = await page.send('Page.captureScreenshot', { format: 'png' });
        fs.writeFileSync(options.shot, Buffer.from(data, 'base64'));
        console.log(`screenshot: ${options.shot}`);
    } finally {
        await browser.close();
    }
    return report(state);
}

// The frame of the game in the post: the webview of the app (*-webview.devvit.net on Reddit) whose page has the canvas.
async function webviewUrl(browser, state) {
    for (const [sessionId, s] of state.sessions) {
        if (s.kind !== 'iframe') continue;
        try {
            const { result } = await browser.send('Runtime.evaluate',
                { expression: `document.getElementById('game-canvas') ? location.href : null`, returnByValue: true }, sessionId);
            if (result.value) return result.value;
        } catch { continue; } // a frame that went away while the list was walked
    }
    return null;
}

async function lighthouseReddit(options) {
    const { browser, page, port } = await launch({ visible: false, width: WIDTH, height: HEIGHT });
    const state = record(browser, page);
    try {
        await state.enable(page.id);
        await openPost(page, options);
        const url = await webviewUrl(browser, state);
        if (!url)
            throw new Error('no frame of the game (#game-canvas in a frame) in the post');
        console.log(`webview: ${url}`);
        await runLighthouse({ url, out: options.out, name: options.name ?? 'reddit', port });
    } finally {
        await browser.close();
    }
    return 0;
}

async function lighthouseLocal(options) {
    const server = await serveLocal(options.dir);
    try {
        console.log(`serving ${options.dir} at ${server.url}`);
        await runLighthouse({ url: server.url, out: options.out, name: options.name ?? 'local' });
    } finally {
        await server.close();
    }
    return 0;
}

try {
    const options = parse(process.argv.slice(2));
    if (options.command === 'lighthouse')
        process.exit(await lighthouseReddit(options));
    if (options.command === 'lighthouse-local')
        process.exit(await lighthouseLocal(options));
    if (options.command === 'login') {
        console.log(`Log into Reddit in the window, then close it. Profile: ${PROFILE}`);
        await openWindow('https://www.reddit.com/login/');
        console.log('Saved.');
        process.exit(0);
    }
    process.exit(await check(options));
} catch (error) {
    console.error(error instanceof UsageError ? `${error.message}\n${USAGE}` : (error.stack ?? error));
    process.exit(2);
}
