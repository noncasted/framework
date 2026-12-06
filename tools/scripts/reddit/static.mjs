// The files of a built page served the way the CDN of Reddit serves a webview (from `reddit-check check`): html / js / css /
// json / txt gzip-encoded, .unityweb as application/gzip without a Content-Encoding (the loader of Unity unpacks it), the
// rest as it is, Range answered with 206, a Content-Length on every answer. Used by lighthouse-local and stand.mjs; not a command of its own.
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';

const TYPES = {
    '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.png': 'image/png',
    '.webp': 'image/webp', '.woff2': 'font/woff2', '.json': 'application/json', '.map': 'application/json',
    '.txt': 'text/plain', '.unityweb': 'application/gzip', '.bundle': 'application/octet-stream',
};

// Served gzip-encoded; the rest (the .unityweb of Unity, images, fonts, archives) as they are.
const TEXT = new Set(['.html', '.js', '.css', '.json', '.map', '.txt']);

// Answers a GET of a file under `root` (`/` is index.html); `headers` are added to every answer (the CSP of a webview),
// `transform(file, body)` may replace the body of a text file (the stand-in adds its script to index.html).
export function serveFile(root, request, response, headers = {}, transform = (file, body) => body) {
    const pathname = decodeURIComponent(new URL(request.url, 'http://localhost').pathname);
    const file = path.join(root, pathname === '/' ? 'index.html' : pathname);
    if (!file.startsWith(root) || !fs.existsSync(file) || !fs.statSync(file).isFile()) {
        response.writeHead(404, { 'content-type': 'text/plain' });
        response.end('not found');
        return;
    }
    const extension = path.extname(file);
    // no-cache with a validator: a second fetch of a file (the prefetch of the page, then the load) is a 304.
    const stat = fs.statSync(file);
    const etag = `"${stat.size.toString(16)}-${Math.floor(stat.mtimeMs).toString(16)}"`;
    const all = { ...headers, 'content-type': TYPES[extension] ?? 'application/octet-stream', 'cache-control': 'no-cache', etag };
    if (request.headers['if-none-match'] === etag) {
        response.writeHead(304, all);
        response.end();
        return;
    }
    if (TEXT.has(extension)) {
        const gzip = zlib.gzipSync(transform(file, fs.readFileSync(file)));
        response.writeHead(200, { ...all, 'content-encoding': 'gzip', 'content-length': gzip.length });
        response.end(gzip);
        return;
    }
    const body = fs.readFileSync(file);
    // The content directories of the game fetch spans of their archives by Range (206, as Reddit answers).
    const range = /^bytes=(\d+)-(\d*)$/.exec(request.headers.range ?? '');
    if (range) {
        const start = Number(range[1]);
        const end = range[2] ? Math.min(Number(range[2]), body.length - 1) : body.length - 1;
        response.writeHead(206, { ...all, 'accept-ranges': 'bytes', 'content-range': `bytes ${start}-${end}/${body.length}`,
            'content-length': end + 1 - start });
        response.end(body.subarray(start, end + 1));
        return;
    }
    // The wasm stream of the kit needs the Content-Length for its progress, as the CDN sends it.
    response.writeHead(200, { ...all, 'accept-ranges': 'bytes', 'content-length': body.length });
    response.end(body);
}
