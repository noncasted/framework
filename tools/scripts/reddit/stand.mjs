#!/usr/bin/env node
// A local stand-in of Reddit for the Devvit app of a game: no account, no playtest, no upload.
//
//   node tools/scripts/reddit/stand.mjs --app <devvit app dir> [--module <file>] [--user <name> | --logged-out]
//                                       [--time <ISO>] [--port <n>] [--forms submit|cancel] [--height <px>]
//
// - the post: http://localhost:<port>/ (default 7480), a page like a post of Reddit: a title, the frame of the game
//   (620 px wide at most, --height 512 the inline `tall` view), comments below, so a swipe over the frame can scroll it.
//   It answers the effects of the page of the game (@devvit/web/client posts them to its parent): a form is submitted
//   (--forms submit) or canceled, requestExpandedMode opens its entrypoint in a frame over the whole viewport, the rest
//   (toast, login prompt, navigation, share) is shown under the frame; all are logged to its console as `stand: <effect>`.
// - the webview: http://127.0.0.1:<port + 1>/ (another site: an out-of-process frame, as on Reddit), the built page
//   <app>/dist/client with the headers of the CDN of Reddit (static.mjs) and its CSP (`script-src 'self' ... 'wasm-unsafe-eval'`,
//   `connect-src 'self' blob:`), the global `devvit` of the webview (the context of the post, the entrypoints, the mode) added to index.html;
//   /api/* and /internal/* go to the server of the app.
// - the server: the default export of --module (default src/server/stand.ts of the app, loaded by the vite of the app):
//   `({ user, time }) => { fetch(Request): Promise<Response>, logs?(): string[] }` - the real routes of the app over its
//   test deps in memory (the kit's TestApp); `user` is `--user` (default stand_player: t2_stand_player) or undefined
//   (--logged-out); `time` the start of its clock (--time, default now). The state lives as long as the process.
//   Every call is printed with its status, then the new lines of `logs` (Journeys, comments, flairs).
//
// Build the page first (`npm run build` in the app). reddit-check.mjs check and drive.mjs take the post by --url.
import http from 'node:http';
import { createRequire } from 'node:module';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { serveFile } from './static.mjs';

const HERE = path.dirname(fileURLToPath(import.meta.url));

// The CSP of the webview of Reddit (script-src as recorded on Reddit; blob: in connect-src for the wasm stream).
const CSP = "default-src 'self'; script-src 'self' webview.devvit.net webview-dev.devvit.net 'wasm-unsafe-eval'; "
    + "connect-src 'self' blob:; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; worker-src 'self' blob:; font-src 'self' data:";

const USAGE = 'Usage: stand.mjs --app <devvit app dir> [--module <file>] [--user <name> | --logged-out] [--time <ISO>] [--port <n>] [--forms submit|cancel] [--height <px>]';

function parse(argv) {
    const options = { app: null, module: 'src/server/stand.ts', user: 'stand_player', time: undefined, port: 7480, forms: 'submit', height: 512 };
    for (let i = 0; i < argv.length; i++) {
        const a = argv[i];
        if (a === '--app') options.app = path.resolve(argv[++i]);
        else if (a === '--module') options.module = argv[++i];
        else if (a === '--user') options.user = argv[++i];
        else if (a === '--logged-out') options.user = undefined;
        else if (a === '--time') options.time = argv[++i];
        else if (a === '--port') options.port = Number(argv[++i]);
        else if (a === '--forms') options.forms = argv[++i];
        else if (a === '--height') options.height = Number(argv[++i]);
        else throw new Error(`Unknown argument ${a}`);
    }
    if (!options.app) throw new Error('--app is required');
    if (options.forms !== 'submit' && options.forms !== 'cancel') throw new Error(`--forms ${options.forms}: submit or cancel`);
    if (options.time !== undefined && Number.isNaN(Date.parse(options.time))) throw new Error(`--time ${options.time}: not an ISO moment`);
    return options;
}

// The server of the app through the vite of the app (TypeScript, its imports resolved as its build does).
async function loadServer(options) {
    const require = createRequire(path.join(options.app, 'package.json'));
    const vite = await import(pathToFileURL(require.resolve('vite')).href);
    const nodeServer = await import(pathToFileURL(require.resolve('@hono/node-server')).href);
    const { module } = await vite.runnerImport(path.resolve(options.app, options.module),
        { root: options.app, configFile: false, logLevel: 'warn', resolve: { preserveSymlinks: true } });
    const server = module.default({ user: options.user, time: options.time });
    return { server, listener: nodeServer.getRequestListener((request) => server.fetch(request)) };
}

// The global `devvit` the host of Reddit gives a webview: the context of the post, the URLs of the entrypoints of
// devvit.json and the mode: expanded (2) in the frame the post opens for requestExpandedMode (`?stand-expanded`), else
// inline (1).
function devvitGlobal(options) {
    const context = { postId: 't3_stand', appName: 'stand', subredditName: 'stand', subredditId: 't5_stand',
        ...(options.user ? { userId: `t2_${options.user}`, username: options.user } : {}) };
    const config = JSON.parse(fs.readFileSync(path.join(options.app, 'devvit.json'), 'utf8'));
    const entrypoints = Object.fromEntries(Object.entries(config.post.entrypoints)
        .map(([name, entrypoint]) => [name, `http://127.0.0.1:${options.port + 1}/${entrypoint.entry}`]));
    return `globalThis.devvit = { ...${JSON.stringify({ context, entrypoints })}, `
        + `webViewMode: new URLSearchParams(location.search).has('stand-expanded') ? 2 : 1 };\n`;
}

function webview(options, root, server, listener) {
    const script = devvitGlobal(options);
    const inject = (file, body) => (path.basename(file) === 'index.html'
        ? Buffer.from(body.toString('utf8').replace('<head>', '<head>\n    <script src="/__stand/devvit.js"></script>'))
        : body);
    return http.createServer((request, response) => {
        const pathname = new URL(request.url, 'http://localhost').pathname;
        if (pathname === '/__stand/devvit.js') {
            response.writeHead(200, { 'content-type': 'text/javascript', 'cache-control': 'no-cache' });
            response.end(script);
            return;
        }
        if (pathname.startsWith('/api/') || pathname.startsWith('/internal/')) {
            response.on('finish', () => {
                console.log(`api ${request.method} ${pathname} -> ${response.statusCode}`);
                for (const line of server.logs?.() ?? []) console.log(`  ${line}`);
            });
            listener(request, response);
            return;
        }
        serveFile(root, request, response, { 'content-security-policy': CSP }, inject);
    });
}

function post(options, webviewUrl) {
    const html = fs.readFileSync(path.join(HERE, 'stand-post.html'), 'utf8')
        .replaceAll('{{WEBVIEW}}', webviewUrl)
        .replaceAll('{{HEIGHT}}', String(options.height))
        .replaceAll('{{FORMS}}', options.forms)
        .replaceAll('{{USER}}', options.user ?? '');
    return http.createServer((request, response) => {
        const pathname = new URL(request.url, 'http://localhost').pathname;
        if (pathname !== '/' && pathname !== '/index.html') {
            response.writeHead(404, { 'content-type': 'text/plain' });
            response.end('not found');
            return;
        }
        response.writeHead(200, { 'content-type': 'text/html; charset=utf-8', 'cache-control': 'no-cache' });
        response.end(html);
    });
}

const listen = (server, port, host) => new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, host, resolve);
});

try {
    const options = parse(process.argv.slice(2));
    const root = path.join(options.app, 'dist/client');
    if (!fs.existsSync(path.join(root, 'index.html'))) throw new Error(`${root}/index.html is missing: npm run build in the app`);
    const { server, listener } = await loadServer(options);
    const webviewUrl = `http://127.0.0.1:${options.port + 1}/index.html`;
    await listen(webview(options, root, server, listener), options.port + 1, '127.0.0.1');
    await listen(post(options, webviewUrl), options.port, 'localhost');
    console.log(`stand: post http://localhost:${options.port}/ (webview ${webviewUrl}), user ${options.user ? `t2_${options.user}` : 'logged out'}, forms ${options.forms}`);
} catch (error) {
    console.error(error.message.startsWith('Unknown argument') || error.message.startsWith('--') ? `${error.message}\n${USAGE}` : (error.stack ?? error));
    process.exit(2);
}
