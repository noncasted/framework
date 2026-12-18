// Pure-JS crash reporting in TelemetryHttp.jslib and WebTemplate~/telemetry-crash.js on node.
// Run by TelemetryHttpCrashTests (EditMode), or by hand: node --test Tests~/telemetry-http-crash.test.js
const { test } = require('node:test');
const assert = require('node:assert');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const httpSource = fs.readFileSync(path.join(__dirname, '..', 'Runtime', 'Sending', 'Http', 'TelemetryHttp.jslib'), 'utf8');
const httpJslib = httpSource.replace(/\{\{\{\s*makeDynCall\('[a-z]+',\s*'([^']+)'\)\s*\}\}\}/g, 'dynCall($1)');

const errorsSource = fs.readFileSync(path.join(__dirname, '..', 'Runtime', 'Errors', 'Web', 'TelemetryBrowserErrors.jslib'), 'utf8');
const errorsJslib = errorsSource.replace(/\{\{\{\s*makeDynCall\('[a-z]+',\s*'([^']+)'\)\s*\}\}\}/g, 'dynCall($1)');

const bootScriptSource = fs.readFileSync(path.join(__dirname, '..', 'WebTemplate~', 'telemetry-crash.js'), 'utf8');

function flushMicrotasks() {
    return new Promise(resolve => setImmediate(resolve));
}

function loadPage({ now = () => 1000, fetchImpl, loadBootScript = false, loadErrors = false, userAgent = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/130.0.0.0 Safari/537.36' } = {}) {
    const library = {};
    const listeners = { error: new Set(), unhandledrejection: new Set() };
    const memory = new Map();
    const fetchCalls = [];
    let nextPointer = 16;

    const defaultFetch = (url, options) => {
        fetchCalls.push({ url, options, body: JSON.parse(options.body) });

        if (url.endsWith('/start') || url.endsWith('/crash'))
            return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":true,"sessionId":"11111111-1111-4111-8111-111111111111"}') });

        if (url.endsWith('/batch'))
            return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":true}') });

        return Promise.resolve({ status: 200, text: () => Promise.resolve('{}') });
    };

    const wrappedFetch = (url, options) => {
        if (fetchImpl)
            return fetchImpl(url, options, fetchCalls);

        return defaultFetch(url, options);
    };

    const windowObj = {
        devicePixelRatio: 2,
        addEventListener: (name, listener) => listeners[name].add(listener),
        removeEventListener: (name, listener) => listeners[name].delete(listener)
    };

    const context = vm.createContext({
        LibraryManager: { library },
        mergeInto: (target, added) => Object.assign(target, added),
        autoAddDeps: () => {},
        window: windowObj,
        navigator: { userAgent, hardwareConcurrency: 8, deviceMemory: 4, maxTouchPoints: 0 },
        screen: { width: 1920, height: 1080 },
        Date: { now },
        setTimeout,
        clearTimeout,
        fetch: wrappedFetch,
        crypto: require('node:crypto').webcrypto,
        lengthBytesUTF8: text => Buffer.byteLength(text),
        UTF8ToString: pointer => memory.get(pointer) || '',
        _malloc: () => (nextPointer += 16),
        _free: pointer => memory.delete(pointer),
        stringToUTF8: (text, pointer) => memory.set(pointer, text),
        dynCall: handler => handler
    });

    if (loadBootScript)
        vm.runInContext(bootScriptSource, context);

    vm.runInContext(httpJslib, context);

    for (const key of Object.keys(library).filter(k => k.startsWith('$') && !k.endsWith('__deps')))
        context[key.slice(1)] = library[key];

    context._TelemetryHttpCrashStop = library.TelemetryHttpCrashStop;

    if (loadErrors) {
        vm.runInContext(errorsJslib, context);

        for (const key of Object.keys(library).filter(k => k.startsWith('$') && !k.endsWith('__deps')))
            context[key.slice(1)] = library[key];

        context._TelemetryBrowserErrorsStop = library.TelemetryBrowserErrorsStop;
    }

    function allocString(text) {
        const ptr = context._malloc(Buffer.byteLength(text) + 1);
        context.stringToUTF8(text, ptr);
        return ptr;
    }

    return {
        library,
        window: windowObj,
        listeners,
        fetchCalls,
        memory,
        configureHttp: (baseUrl, version = '0.1.0') => {
            library.TelemetryHttpCrashConfigure(allocString(baseUrl), allocString(version));
        },
        httpPost: (id, url, payload, callback = () => {}) => {
            library.TelemetryHttpPost(id, allocString(url), allocString(JSON.stringify(payload)), 5000, callback);
        },
        fire: (name, event) => [...listeners[name]].forEach(listener => listener(event))
    };
}

test('TelemetryHttp.jslib reads nothing forbidden about the page', () => {
    for (const fragment of ['location', 'document', 'href', 'navigator', 'filename', 'referrer', 'localStorage'])
        assert.ok(!httpSource.replace(/\/\/.*$/gm, '').includes(fragment), fragment);
});

test('boot script reads nothing forbidden about the page', () => {
    for (const fragment of ['location', 'document', 'href', 'filename', 'referrer', 'localStorage', 'navigator.language', 'navigator.connection', 'getBattery', 'geolocation', 'Intl.', 'getTimezoneOffset'])
        assert.ok(!bootScriptSource.replace(/\/\/.*$/gm, '').includes(fragment), fragment);
});

test('active session crash posts directly to active linkId and sessionId with keepalive and scrubbed URLs', async () => {
    let time = 10000;
    const page = loadPage({ now: () => time, loadErrors: true });
    page.configureHttp('https://meta.example/api/telemetry', '1.2.3');

    page.httpPost(1, 'https://meta.example/api/telemetry/start', {
        linkId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
        device: { platform: 'webgl', buildVersion: '1.2.3', browser: 'Chrome', browserMajor: 130 },
        tags: ['run']
    });
    await flushMicrotasks();

    page.library.TelemetryBrowserErrorsListen(() => { throw new Error('should not enter halted wasm'); });

    time = 15250;
    page.fire('error', {
        message: 'Uncaught RuntimeError: unreachable',
        error: {
            name: 'RuntimeError',
            stack: 'RuntimeError: unreachable\n at https://game.example/Build/a.wasm:wasm-function[123]:0x45\n at https://game.example/Build/a.framework.js?token=secret:1:2'
        }
    });
    await flushMicrotasks();

    assert.strictEqual(page.fetchCalls.length, 2);
    const batch = page.fetchCalls[1];
    assert.strictEqual(batch.url, 'https://meta.example/api/telemetry/batch');
    assert.strictEqual(batch.options.keepalive, true);
    assert.strictEqual(batch.body.linkId, 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa');
    assert.strictEqual(batch.body.sessionId, '11111111-1111-4111-8111-111111111111');
    assert.strictEqual(batch.body.errors.length, 1);
    assert.strictEqual(batch.body.errors[0].time, 5250);
    assert.strictEqual(batch.body.errors[0].level, 'Exception');
    assert.strictEqual(batch.body.errors[0].repeat, 1);
    assert.strictEqual(batch.body.errors[0].category, 'BrowserCrash');
    assert.strictEqual(batch.body.errors[0].message, 'Uncaught RuntimeError: unreachable');
    assert.ok(!batch.body.errors[0].stack.includes('game.example'));
    assert.ok(!batch.body.errors[0].stack.includes('secret'));
    assert.ok(batch.body.errors[0].stack.includes('wasm-function[123]:0x45'));
});

test('crash waits for an in-flight batch request before posting to the active session', async () => {
    let resolveInFlight;
    const calls = [];
    const page = loadPage({
        loadErrors: true,
        fetchImpl: (url, options) => {
            calls.push({ url, body: JSON.parse(options.body) });

            if (url.endsWith('/start'))
                return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":true,"sessionId":"11111111-1111-4111-8111-111111111111"}') });

            if (calls.length === 2) {
                return new Promise(resolve => {
                    resolveInFlight = () => resolve({ status: 200, text: () => Promise.resolve('{"enabled":true}') });
                });
            }

            return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":true}') });
        }
    });

    page.configureHttp('https://meta.example/api/telemetry');
    page.httpPost(1, 'https://meta.example/api/telemetry/start', { linkId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', device: { platform: 'webgl' } });
    await flushMicrotasks();

    // Start a normal batch that stays in flight.
    page.httpPost(2, 'https://meta.example/api/telemetry/batch', { linkId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', sessionId: '11111111-1111-4111-8111-111111111111' });
    assert.strictEqual(calls.length, 2);

    page.library.TelemetryBrowserErrorsListen(() => {});
    page.fire('error', { message: 'RuntimeError: unreachable', error: { name: 'RuntimeError', stack: 'at wasm' } });
    await flushMicrotasks();

    // Must not have collided while the previous batch is still in flight.
    assert.strictEqual(calls.length, 2);

    resolveInFlight();
    await flushMicrotasks();
    await flushMicrotasks();

    assert.strictEqual(calls.length, 3);
    assert.strictEqual(calls[2].url, 'https://meta.example/api/telemetry/batch');
    assert.strictEqual(calls[2].body.errors[0].message, 'RuntimeError: unreachable');
});

test('when active session batch is rejected, falls back to standalone crash session with cached device', async () => {
    const calls = [];
    const page = loadPage({
        loadErrors: true,
        fetchImpl: (url, options) => {
            const body = JSON.parse(options.body);
            calls.push({ url, body });

            if (url.endsWith('/start') && calls.length === 1)
                return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":true,"sessionId":"11111111-1111-4111-8111-111111111111"}') });

            if (url.endsWith('/batch') && body.sessionId === '11111111-1111-4111-8111-111111111111')
                return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":false}') });

            if (url.endsWith('/start'))
                return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":true,"sessionId":"22222222-2222-4222-8222-222222222222"}') });

            return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":true}') });
        }
    });

    page.configureHttp('https://meta.example/api/telemetry', '0.9.0');
    page.httpPost(1, 'https://meta.example/api/telemetry/start', {
        linkId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
        device: { platform: 'webgl', buildVersion: '0.9.0', gpu: 'Adreno 730' }
    });
    await flushMicrotasks();

    page.library.TelemetryBrowserErrorsListen(() => {});
    page.fire('error', { message: 'RuntimeError: unreachable', error: { name: 'RuntimeError', stack: 'at wasm' } });
    await flushMicrotasks();
    await flushMicrotasks();
    await flushMicrotasks();

    assert.deepStrictEqual(calls.map(c => c.url), [
        'https://meta.example/api/telemetry/start',
        'https://meta.example/api/telemetry/batch',
        'https://meta.example/api/telemetry/crash'
    ]);
    assert.deepStrictEqual(calls[2].body.tags, ['crash']);
    assert.strictEqual(calls[2].body.device.gpu, 'Adreno 730');
    assert.strictEqual(calls[2].body.errors[0].message, 'RuntimeError: unreachable');
});

test('standalone crash falls back to /start -> /batch -> /end when backend returns 404 on /crash', async () => {
    const calls = [];
    const page = loadPage({
        loadBootScript: true,
        fetchImpl: (url, options) => {
            const body = JSON.parse(options.body);
            calls.push({ url, body });

            if (url.endsWith('/crash'))
                return Promise.resolve({ status: 404, text: () => Promise.resolve('') });

            if (url.endsWith('/start'))
                return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":true,"sessionId":"22222222-2222-4222-8222-222222222222"}') });

            return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":true}') });
        }
    });

    page.window.telemetryCrash.configure({ baseUrl: 'https://meta.example/api/telemetry', buildVersion: '0.2.0' });
    page.window.telemetryCrash.report('WASM load failed', 'at loader.js', 'BootCrash');
    await flushMicrotasks();
    await flushMicrotasks();
    await flushMicrotasks();

    assert.deepStrictEqual(calls.map(c => c.url), [
        'https://meta.example/api/telemetry/crash',
        'https://meta.example/api/telemetry/start',
        'https://meta.example/api/telemetry/batch',
        'https://meta.example/api/telemetry/end'
    ]);
    assert.strictEqual(calls[2].body.sessionId, '22222222-2222-4222-8222-222222222222');
    assert.strictEqual(calls[2].body.errors[0].message, 'WASM load failed');
});

test('crash between sessions after /end opens a standalone crash session', async () => {
    const page = loadPage({ loadErrors: true });
    page.configureHttp('https://meta.example/api/telemetry', '0.5.0');

    // Open and end a session (e.g. Gameplay -> Menu transition).
    page.httpPost(1, 'https://meta.example/api/telemetry/start', {
        linkId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
        device: { platform: 'webgl', buildVersion: '0.5.0', browser: 'Chrome', browserMajor: 130 }
    });
    await flushMicrotasks();
    page.library.TelemetryBrowserErrorsListen(() => {});
    page.library.TelemetryBrowserErrorsStop();
    page.httpPost(2, 'https://meta.example/api/telemetry/end', {
        linkId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa',
        sessionId: '11111111-1111-4111-8111-111111111111'
    });
    await flushMicrotasks();

    // Now WASM traps while loading Menu (no active session, TelemetryBrowserErrors stopped).
    page.fire('error', { message: 'RuntimeError: unreachable', error: { name: 'RuntimeError', stack: 'at menu' } });
    await flushMicrotasks();
    await flushMicrotasks();

    const urls = page.fetchCalls.map(c => c.url);
    assert.deepStrictEqual(urls, [
        'https://meta.example/api/telemetry/start',
        'https://meta.example/api/telemetry/end',
        'https://meta.example/api/telemetry/crash'
    ]);
    assert.deepStrictEqual(page.fetchCalls[2].body.tags, ['crash']);
    assert.strictEqual(page.fetchCalls[2].body.errors[0].message, 'RuntimeError: unreachable');
});

test('cross-origin empty-stack Script error outside a session does not open a crash session', async () => {
    const page = loadPage();
    page.configureHttp('https://meta.example/api/telemetry', '0.5.0');

    page.fire('error', { message: 'Script error.', error: null });
    await flushMicrotasks();

    assert.strictEqual(page.fetchCalls.length, 0);
});

test('server enabled=false disables pure-JS crash sending', async () => {
    const calls = [];
    const page = loadPage({
        fetchImpl: (url, options) => {
            calls.push({ url, body: JSON.parse(options.body) });
            return Promise.resolve({ status: 200, text: () => Promise.resolve('{"enabled":false}') });
        }
    });

    page.configureHttp('https://meta.example/api/telemetry', '0.5.0');
    page.httpPost(1, 'https://meta.example/api/telemetry/start', { linkId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', device: { platform: 'webgl' } });
    await flushMicrotasks();

    page.fire('error', { message: 'RuntimeError: unreachable', error: { name: 'RuntimeError', stack: 'at wasm' } });
    await flushMicrotasks();

    assert.strictEqual(calls.length, 1);
});

test('duplicate crash messages are deduplicated and total reports are capped', async () => {
    const page = loadPage();
    page.configureHttp('https://meta.example/api/telemetry', '0.5.0');
    page.httpPost(1, 'https://meta.example/api/telemetry/start', { linkId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', device: { platform: 'webgl' } });
    await flushMicrotasks();

    for (let i = 0; i < 5; i++)
        page.window.telemetryCrash.send('RuntimeError: same', 'at a', 'BrowserCrash');

    for (let i = 0; i < 20; i++)
        page.window.telemetryCrash.send('RuntimeError: unique ' + i, 'at a', 'BrowserCrash');

    await flushMicrotasks();

    // 1 initial /start + 8 capped crash /batch calls (1 'same' + 7 unique).
    assert.strictEqual(page.fetchCalls.length, 1 + 8);
});

test('pre-WASM boot script reports load failure and hands off cleanly to TelemetryHttp.jslib', async () => {
    const page = loadPage({ loadBootScript: true, loadErrors: true });

    // Before configure: buffered, nothing sent yet.
    page.window.telemetryCrash.report('WASM instantiate failed: Out of memory', 'at https://game.example/loader.js:1:2', 'BootCrash');
    await flushMicrotasks();
    assert.strictEqual(page.fetchCalls.length, 0);

    // Configure flushes buffered boot crash.
    page.window.telemetryCrash.configure({ baseUrl: 'https://meta.example/api/telemetry/', buildVersion: '0.2.0' });
    await flushMicrotasks();
    await flushMicrotasks();

    assert.deepStrictEqual(page.fetchCalls.map(c => c.url), [
        'https://meta.example/api/telemetry/crash'
    ]);
    assert.deepStrictEqual(page.fetchCalls[0].body.tags, ['boot_crash']);
    assert.strictEqual(page.fetchCalls[0].body.device.browser, 'Chrome');
    assert.strictEqual(page.fetchCalls[0].body.device.browserMajor, 130);
    assert.strictEqual(page.fetchCalls[0].body.device.os, 'Windows');
    assert.strictEqual(page.fetchCalls[0].body.device.buildVersion, '0.2.0');
    assert.strictEqual(page.fetchCalls[0].body.errors[0].category, 'BootCrash');
    assert.ok(!page.fetchCalls[0].body.errors[0].stack.includes('game.example'));

    // Handoff when WebTelemetryHttp configures: boot script removes its listeners, only TelemetryHttp listens.
    page.configureHttp('https://meta.example/api/telemetry', '0.2.0');
    assert.strictEqual(page.listeners.error.size, 1);
    assert.strictEqual(page.listeners.unhandledrejection.size, 1);
});
