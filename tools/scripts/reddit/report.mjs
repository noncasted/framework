// A part of reddit-check.mjs, not a command of its own.
import path from 'node:path';

export function report(state) {
    console.log('\nBuild files:');
    const builds = [...state.responses.values()].filter(r => /\/Build\//.test(r.url));
    for (const r of builds)
        console.log(`  ${r.status} ${path.basename(new URL(r.url).pathname).padEnd(24)} ${String(r.size).padStart(9)} B  ` +
            `type=${r.headers['content-type'] ?? '-'} encoding=${r.headers['content-encoding'] ?? '-'} (${r.where})`);
    if (builds.length === 0)
        console.log('  none requested');

    // The content directories (StreamingAssets/Content/<name>): the index, then the Range requests of a fetched archive (206).
    console.log('\nStreamingAssets:');
    const streaming = [...state.responses.values()].filter(r => /\/StreamingAssets\//.test(r.url));
    for (const r of streaming)
        console.log(`  ${r.status} ${new URL(r.url).pathname.split('/StreamingAssets/')[1].padEnd(56)} ${String(r.size).padStart(9)} B  ` +
            `range=${r.range ?? '-'} content-range=${r.headers['content-range'] ?? '-'} encoding=${r.headers['content-encoding'] ?? '-'} (${r.where})`);
    if (streaming.length === 0)
        console.log('  none requested');

    console.log('\nFailed requests:');
    const failures = state.failures.map(f => ({ ...f, url: f.url ?? state.failedUrls.get(f.requestId) }));
    for (const f of failures)
        console.log(`  ${f.errorText}${f.blockedReason ? ` blocked:${f.blockedReason}` : ''} ${f.url ?? '?'} (${f.where})`);
    for (const r of state.responses.values())
        if (r.status >= 400) console.log(`  HTTP ${r.status} ${r.url} (${r.where})`);
    if (failures.length === 0 && ![...state.responses.values()].some(r => r.status >= 400))
        console.log('  none');

    // The frames of the webviews of Devvit: the console of the game and of its splash, not the noise of reddit.com.
    const game = state.log.filter(l => !/reddit\.com$/.test(l.where) && l.where !== 'page');
    console.log(`\nConsole of the webviews (${game.length} lines, the page itself left out):`);
    for (const l of game.slice(-80))
        console.log(`  [${l.level}] ${l.where}: ${l.text.split('\n')[0].slice(0, 300)}`);

    const errors = game.filter(l => l.level === 'error' || l.level === 'exception');
    // 304: UnityCache revalidated its copy of the .data file.
    const badBuild = builds.some(r => r.status !== 200 && r.status !== 304) || builds.length === 0;
    console.log(`\nresult: ${errors.length} errors in the webviews, ${builds.length} Build files${badBuild ? ' (missing or failed)' : ''}`);
    return errors.length === 0 && !badBuild ? 0 : 1;
}
