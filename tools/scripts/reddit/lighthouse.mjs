// Lighthouse of the page of the game (mobile, Lighthouse 13.6.0 through npx), the way Reddit measures it for the inline
// view: the URL of the webview of the post opened in a tab of its own. Not a command of its own: see reddit-check.mjs.
//
//   reddit:  Chromium on the profile of reddit-check (the cookies of the login) opens the post of the playtest, takes the
//            src of the frame of the game (*-webview.devvit.net) and Lighthouse opens it in a new tab of the same browser
//            (--port of its DevTools), so the webview gets the same cookies and the same one-time URL.
//   local:   a static server of a built page (`npm run build` in the app -> dist/client, Build/ inside) with the
//            headers of Reddit (from `reddit-check check`): .unityweb as application/gzip without Content-Encoding (the
//            loader of Unity unpacks it), html / js / css / json gzip-encoded, Range answered with 206; /api/* 404 (no Devvit
//            server). Lighthouse starts its own headless Chromium.
//
// Reports: <out>/<name>.report.{html,json}; the scores are printed (performance, accessibility, best-practices, seo) with
// FCP, LCP, TBT, CLS, Speed Index.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { CHROMIUM } from './cdp.mjs';
import { serveFile } from './static.mjs';

const LIGHTHOUSE = 'lighthouse@13.6.0';
const CATEGORIES = 'performance,accessibility,best-practices,seo';

// A static server of `dir` on a free port with the headers of Reddit (static.mjs); resolves to { url, close }.
export function serveLocal(dir) {
    const root = path.resolve(dir);
    const server = http.createServer((request, response) => serveFile(root, request, response));
    return new Promise((resolve) => server.listen(0, '127.0.0.1', () => resolve({
        url: `http://127.0.0.1:${server.address().port}/index.html`,
        close: () => new Promise((done) => server.close(done)),
    })));
}

// Lighthouse of `url`; `port`: the DevTools port of a running Chromium (a tab of it), otherwise its own headless one.
export async function runLighthouse({ url, out, name, port }) {
    fs.mkdirSync(out, { recursive: true });
    const base = path.join(out, name);
    const args = ['-y', LIGHTHOUSE, url, `--only-categories=${CATEGORIES}`, '--output=json', '--output=html',
        `--output-path=${base}`, '--quiet'];
    if (port) args.push(`--port=${port}`);
    else args.push(`--chrome-path=${CHROMIUM}`, '--chrome-flags=--headless=new --no-first-run');

    const code = await new Promise((resolve) => {
        const child = spawn('npx', args, { stdio: ['ignore', 'inherit', 'inherit'] });
        child.on('exit', resolve);
    });
    if (code !== 0)
        throw new Error(`lighthouse exited with ${code}`);
    return summary(`${base}.report.json`);
}

// The scores and the main metrics of a report, printed one per line.
export function summary(reportPath) {
    const report = JSON.parse(fs.readFileSync(reportPath, 'utf8'));
    const score = (id) => Math.round((report.categories[id]?.score ?? 0) * 100);
    const metric = (id) => report.audits[id]?.displayValue ?? '-';
    const result = {
        performance: score('performance'), accessibility: score('accessibility'), bestPractices: score('best-practices'),
        seo: score('seo'), fcp: metric('first-contentful-paint'), lcp: metric('largest-contentful-paint'),
        tbt: metric('total-blocking-time'), cls: metric('cumulative-layout-shift'), si: metric('speed-index'),
    };
    console.log(`lighthouse ${report.finalDisplayedUrl ?? report.finalUrl}`);
    console.log(`  performance ${result.performance}, accessibility ${result.accessibility}, best-practices ${result.bestPractices}, seo ${result.seo}`);
    console.log(`  FCP ${result.fcp}, LCP ${result.lcp}, TBT ${result.tbt}, CLS ${result.cls}, Speed Index ${result.si}`);
    const failed = Object.values(report.categories).flatMap((c) => c.auditRefs)
        .map((ref) => report.audits[ref.id])
        .filter((a) => a && a.score !== null && a.score < 0.9 && a.scoreDisplayMode !== 'informative' && a.scoreDisplayMode !== 'notApplicable' && a.scoreDisplayMode !== 'manual');
    const unique = [...new Map(failed.map((a) => [a.id, a])).values()];
    if (unique.length > 0)
        console.log(`  below 90: ${unique.map((a) => `${a.id}${a.displayValue ? ` (${a.displayValue})` : ''}`).join(', ')}`);
    console.log(`  report: ${reportPath.replace(/\.json$/, '.html')}`);
    return result;
}
