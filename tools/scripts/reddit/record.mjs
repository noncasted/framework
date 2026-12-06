// A part of reddit-check.mjs, not a command of its own.

// Every frame of the page (the webviews of Devvit are out-of-process iframes) is attached with its console and network.
export function record(browser, page) {
    const sessions = new Map([[page.id, { url: 'page', kind: 'page' }]]);
    const log = [];
    const responses = new Map();
    const failures = [];
    const requests = [];

    const enable = async (sessionId) => {
        const send = (m, p) => browser.send(m, p, sessionId);
        await Promise.all([send('Runtime.enable'), send('Log.enable'), send('Network.enable'), send('Page.enable').catch(() => {})]);
        await send('Target.setAutoAttach', { autoAttach: true, waitForDebuggerOnStart: false, flatten: true });
    };

    browser.on('Target.attachedToTarget', ({ sessionId, targetInfo }, parent) => {
        sessions.set(sessionId, { url: targetInfo.url, kind: targetInfo.type, targetId: targetInfo.targetId, parent });
        enable(sessionId).catch(() => {});
    });
    browser.on('Target.detachedFromTarget', ({ sessionId }) => sessions.delete(sessionId));
    browser.on('Target.targetInfoChanged', ({ targetInfo }) => {
        for (const s of sessions.values()) if (s.targetId === targetInfo.targetId) s.url = targetInfo.url;
    });
    const where = (sessionId) => host(sessions.get(sessionId)?.url ?? '?');

    browser.on('Runtime.consoleAPICalled', ({ type, args, timestamp }, sessionId) => {
        const text = args.map(a => a.value ?? a.description ?? a.type).join(' ');
        log.push({ level: type, where: where(sessionId), sessionId, text, timestamp });
    });
    browser.on('Runtime.exceptionThrown', ({ exceptionDetails }, sessionId) => {
        const text = exceptionDetails.exception?.description ?? exceptionDetails.text;
        log.push({ level: 'exception', where: where(sessionId), sessionId, text });
    });
    browser.on('Log.entryAdded', ({ entry }, sessionId) => {
        log.push({ level: entry.level, where: where(sessionId), sessionId, text: `${entry.text}${entry.url ? ` (${entry.url})` : ''}` });
    });
    browser.on('Network.responseReceived', ({ requestId, response }, sessionId) => {
        if (/\/(Build|StreamingAssets)\//.test(response.url) || response.status >= 400)
            responses.set(requestId, { url: response.url, status: response.status, headers: lower(response.headers), where: where(sessionId), size: 0,
                range: ranges.get(requestId) });
    });
    browser.on('Network.loadingFinished', ({ requestId, encodedDataLength }) => {
        const r = responses.get(requestId);
        if (r) r.size = encodedDataLength;
    });
    browser.on('Network.loadingFailed', ({ requestId, errorText, blockedReason, canceled }, sessionId) => {
        if (!canceled) failures.push({ requestId, errorText, blockedReason, where: where(sessionId), url: responses.get(requestId)?.url });
    });
    browser.on('Network.requestWillBeSent', ({ requestId, request, wallTime }, sessionId) => {
        requests.push({ url: request.url, method: request.method, sessionId, timestamp: wallTime * 1000 });
        for (const f of failures) if (f.requestId === requestId && !f.url) f.url = request.url;
        failedUrls.set(requestId, request.url);
        const range = lower(request.headers ?? {}).range;
        if (range) ranges.set(requestId, range);
    });
    const failedUrls = new Map();
    // The Range header of each request: the content directories fetch spans of their archives.
    const ranges = new Map();

    return { sessions, log, requests, responses, failures, failedUrls, enable };
}

export function lower(headers) {
    return Object.fromEntries(Object.entries(headers).map(([k, v]) => [k.toLowerCase(), v]));
}

export function host(url) {
    try { return new URL(url).host; } catch { return url; }
}
