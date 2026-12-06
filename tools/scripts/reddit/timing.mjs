// A part of reddit-check.mjs, not a command of its own.
const sleep = (ms) => new Promise(r => setTimeout(r, ms));

// The startup after the click, in ms from it: the frame of the game (the one that logs a line starting
// with `ready`, the "game ready" line of the game, or the first request whose url contains `readyRequest`, the
// ready mark of a platform), its navigation, the Build files (resource timing of the frame), the marks of the page and the log of the game.
export async function timing(browser, state, clickedAt, waitMs, from, readyLine, readyRequest) {
    const deadline = Date.now() + waitMs;
    const find = () => readyRequest
        ? state.requests.find(r => r.url.includes(readyRequest))
        : state.log.find(l => l.text.startsWith(readyLine));
    let ready = null;
    while (Date.now() < deadline && !(ready = find()))
        await sleep(200);

    if (!ready) {
        console.log(`timing: no ${readyRequest ? `request to "${readyRequest}"` : `"${readyLine}"`} in ${waitMs / 1000} s`);
        return;
    }

    const { result } = await browser.send('Runtime.evaluate', {
        expression: `JSON.stringify({
            origin: performance.timeOrigin,
            navigation: performance.getEntriesByType('navigation').map(e => ({ responseEnd: e.responseEnd, domContentLoaded: e.domContentLoadedEventEnd }))[0],
            resources: performance.getEntriesByType('resource').filter(e => e.name.includes('/Build/') || e.name.includes('/StreamingAssets/'))
                .map(e => ({ name: e.name.split('/').pop(), start: e.startTime, end: e.responseEnd, size: e.transferSize, body: e.decodedBodySize })),
            marks: performance.getEntriesByType('mark').map(e => ({ name: e.name, time: e.startTime })),
        })`,
        returnByValue: true,
    }, ready.sessionId);
    if (result.value === undefined)
        throw new Error(`timing: the frame of the game did not answer: ${result.description ?? JSON.stringify(result)}`);
    const t = JSON.parse(result.value);
    const fromClick = (frameMs) => Math.round(t.origin + frameMs - clickedAt);
    const rows = [['frame of the game opened', Math.round(t.origin - clickedAt)]];
    if (t.navigation) rows.push(['index.html received', fromClick(t.navigation.responseEnd)]);
    for (const m of t.marks) rows.push([m.name, fromClick(m.time)]);
    for (const r of t.resources)
        rows.push([`${r.name} (${Math.round(r.size / 1024)} KB over the network${r.size === 0 ? ', from a cache' : ''})`,
            `${fromClick(r.start)} -> ${fromClick(r.end)}`]);
    rows.push([`game ready (${readyRequest ? `${ready.method} ${ready.url}` : ready.text.trim()})`, Math.round(ready.timestamp - clickedAt)]);

    console.log(`\ntiming, ms from the ${from}:`);
    for (const [name, value] of rows.sort((a, b) => parseInt(a[1]) - parseInt(b[1])))
        console.log(`  ${String(value).padStart(13)}  ${name}`);
}
