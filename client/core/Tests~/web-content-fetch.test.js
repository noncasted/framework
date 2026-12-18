// WebContentFetch_KeepOnly of WebContentFetch.jslib on node: the cache of the page is a stub, the jslib is loaded as
// emscripten merges it. Run by WebContentFetchJslibTests (EditMode), or by hand: node --test Tests~/web-content-fetch.test.js
const { test } = require('node:test');
const assert = require('node:assert');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const source = fs.readFileSync(path.join(__dirname, '..', 'Runtime', 'Content', 'Distribution', 'Web', 'WebContentFetch.jslib'), 'utf8');

function load(urls) {
    const library = {};
    const entries = new Set(urls);
    const cache = {
        keys: () => Promise.resolve([...entries].map(url => ({ url }))),
        delete: request => Promise.resolve(entries.delete(request.url))
    };
    const context = vm.createContext({
        LibraryManager: { library },
        mergeInto: (target, added) => Object.assign(target, added),
        UTF8ToString: value => value,
        WebContentFetchCache: () => Promise.resolve(cache),
        console: { log: () => { }, error: message => { throw new Error(message); } }
    });

    vm.runInContext(source, context);
    return { library, entries };
}

async function keepOnly(urls, directory, keep) {
    const { library, entries } = load(urls);
    library.WebContentFetch_KeepOnly(directory, keep.join('\n'));
    await new Promise(resolve => setImmediate(resolve));
    return [...entries].sort();
}

const content = 'https://cdn/StreamingAssets/Content';

test('the files of the builds before go, wherever they were fetched from; the kept ones stay', async () => {
    const left = await keepOnly([
        `${content}/Game.new.bundle`,
        `${content}/Game.old.bundle`,
        `${content}/Battle.new.bundle`,
        `https://old-cdn/v1/StreamingAssets/Content/Battle.old.bundle`
    ], 'Content', [`${content}/Game.new.bundle`, `${content}/Battle.new.bundle`]);

    assert.deepStrictEqual(left, [`${content}/Battle.new.bundle`, `${content}/Game.new.bundle`]);
});

test('an entry outside the content folder stays', async () => {
    const left = await keepOnly([`https://cdn/Build/x.data`, `https://cdn/StreamingAssets/Contents/y.bundle`, `${content}/old.bundle`], 'Content', []);

    assert.deepStrictEqual(left, [`https://cdn/Build/x.data`, `https://cdn/StreamingAssets/Contents/y.bundle`]);
});

// WebContentFetchGunzip: a .gz body sent as it is is unpacked, a body the browser decoded already goes as it is.
function gunzip() {
    const library = {};
    const context = vm.createContext({
        LibraryManager: { library },
        mergeInto: (target, added) => Object.assign(target, added),
        Response, Blob, DecompressionStream, Uint8Array, Promise
    });

    vm.runInContext(source, context);
    return library.$WebContentFetchGunzip;
}

test('a gzip body is unpacked', async () => {
    const raw = Buffer.from('UnityFS\0 a bundle '.repeat(50));
    const packed = require('node:zlib').gzipSync(raw);
    const buffer = packed.buffer.slice(packed.byteOffset, packed.byteOffset + packed.length);

    const unpacked = await gunzip()(buffer);

    assert.deepStrictEqual(Buffer.from(unpacked), raw);
});

test('a body that is no gzip is taken as it is', async () => {
    const raw = new Uint8Array(Buffer.from('UnityFS\0 decoded by the browser')).buffer;

    assert.strictEqual(await gunzip()(raw), raw);
});

const queueSource = fs.readFileSync(path.join(__dirname, '..', 'Runtime', 'Content', 'Distribution', 'Web', 'WebContentQueue.jslib'), 'utf8');

function loadFull({ cachesDescriptor, cache, fetchImpl, setTimeoutImpl } = {}) {
    const library = {};
    const written = new Map();
    const logs = [];
    const errors = [];
    const ctxObj = {
        LibraryManager: { library },
        mergeInto: (target, added) => Object.assign(target, added),
        UTF8ToString: value => value,
        FS: { writeFile: (p, bytes) => written.set(p, Buffer.from(bytes)) },
        location: { protocol: 'https:' },
        console: {
            log: m => logs.push(String(m)),
            error: m => errors.push(String(m))
        },
        fetch: fetchImpl || (() => Promise.reject(new Error('unexpected fetch'))),
        setTimeout: setTimeoutImpl || ((fn) => { const t = setImmediate(fn); return t; }),
        clearTimeout: clearImmediate,
        Response, Blob, DecompressionStream, Uint8Array, Promise, Error, DOMException, AbortController, Set
    };
    const context = vm.createContext(ctxObj);
    if (cachesDescriptor) {
        vm.runInContext(`Object.defineProperty(globalThis, 'caches', { get() { throw new DOMException('Caches denied', 'SecurityError'); }, configurable: true });`, context);
    } else if (cache !== undefined) {
        context.caches = { open: () => Promise.resolve(cache) };
    }
    vm.runInContext(queueSource, context);
    vm.runInContext(source, context);
    // Bind emscripten-style helpers into the VM global scope as the linker does.
    for (const key of Object.keys(library)) {
        if (key.startsWith('$') && !key.endsWith('__deps')) {
            context[key.slice(1)] = library[key];
        }
    }
    library.WebContentFetch_Limit(4);
    return { library, written, logs, errors };
}

async function runFetch(library, url, dest, gunzipFlag = false) {
    const id = library.WebContentFetch_Start(url, dest, gunzipFlag);
    for (let i = 0; i < 200; i++) {
        await new Promise(resolve => setImmediate(resolve));
        const status = library.WebContentFetch_Status(id);
        if (status !== 0)
            return status;
    }
    throw new Error('fetch did not settle');
}

const VALID_BUNDLE = Buffer.from('UnityFS\0\x00\x00\x00\x09payload-bytes');

test('WebContentFetchCache survives a throwing window.caches SecurityError getter', async () => {
    const { library, written, logs, errors } = loadFull({
        cachesDescriptor: {
            get() { throw new DOMException('Caches denied', 'SecurityError'); },
            configurable: true
        },
        fetchImpl: async () => new Response(VALID_BUNDLE, { status: 200 })
    });

    const status = await runFetch(library, `${content}/More.scenes.bundle`, '/tmp/More.scenes.bundle');
    assert.strictEqual(status, 1);
    assert.deepStrictEqual(written.get('/tmp/More.scenes.bundle'), VALID_BUNDLE);
    assert.strictEqual(errors.length, 0);
    assert.ok(logs.some(m => m.includes('Cache API getter threw')));
});

test('cache.match rejection falls back to network download', async () => {
    const { library, written } = loadFull({
        cache: {
            match: () => Promise.reject(new DOMException('Cache broken', 'UnknownError')),
            put: () => Promise.resolve(),
            delete: () => Promise.resolve(true)
        },
        fetchImpl: async () => new Response(VALID_BUNDLE, { status: 200 })
    });

    const status = await runFetch(library, `${content}/More.scenes.bundle`, '/tmp/More.scenes.bundle');
    assert.strictEqual(status, 1);
    assert.deepStrictEqual(written.get('/tmp/More.scenes.bundle'), VALID_BUNDLE);
});

test('corrupt cached bundle is evicted and re-fetched from network', async () => {
    const deleted = [];
    const stored = new Map([[`${content}/More.scenes.bundle`, Buffer.from('<html>corrupt</html>')]]);
    const { library, written } = loadFull({
        cache: {
            match: async url => stored.has(url) ? new Response(stored.get(url)) : undefined,
            put: async (url, resp) => { stored.set(url, Buffer.from(await resp.arrayBuffer())); },
            delete: async url => { deleted.push(url); return stored.delete(url); }
        },
        fetchImpl: async () => new Response(VALID_BUNDLE, { status: 200 })
    });

    const status = await runFetch(library, `${content}/More.scenes.bundle`, '/tmp/More.scenes.bundle');
    assert.strictEqual(status, 1);
    assert.deepStrictEqual(deleted, [`${content}/More.scenes.bundle`]);
    assert.deepStrictEqual(written.get('/tmp/More.scenes.bundle'), VALID_BUNDLE);
    assert.deepStrictEqual(stored.get(`${content}/More.scenes.bundle`), VALID_BUNDLE);
});

test('transient HTTP 503 and HTTP 200 HTML responses are retried without poisoning cache', async () => {
    let calls = 0;
    const stored = new Map();
    const { library, written } = loadFull({
        cache: {
            match: async () => undefined,
            put: async (url, resp) => { stored.set(url, Buffer.from(await resp.arrayBuffer())); },
            delete: async () => true
        },
        fetchImpl: async () => {
            calls++;
            if (calls === 1) return new Response('Service Unavailable', { status: 503 });
            if (calls === 2) return new Response('<html>captive portal</html>', { status: 200 });
            return new Response(VALID_BUNDLE, { status: 200 });
        }
    });

    const status = await runFetch(library, `${content}/Arena1.bundle`, '/tmp/Arena1.bundle');
    assert.strictEqual(status, 1);
    assert.strictEqual(calls, 3);
    assert.deepStrictEqual(written.get('/tmp/Arena1.bundle'), VALID_BUNDLE);
    assert.deepStrictEqual(stored.get(`${content}/Arena1.bundle`), VALID_BUNDLE);
});

test('permanent HTTP 404 fails without retrying', async () => {
    let calls = 0;
    const { library } = loadFull({
        cache: { match: async () => undefined, put: async () => {}, delete: async () => true },
        fetchImpl: async () => {
            calls++;
            return new Response('Not Found', { status: 404 });
        }
    });

    const status = await runFetch(library, `${content}/Missing.bundle`, '/tmp/Missing.bundle');
    assert.strictEqual(status, 2);
    assert.strictEqual(calls, 1);
});

test('WebContentFetch_Evict deletes the given URL from the cache', async () => {
    const deleted = [];
    const { library } = loadFull({
        cache: {
            delete: async url => { deleted.push(url); return true; }
        }
    });

    library.WebContentFetch_Evict(`${content}/Broken.bundle`);
    await new Promise(resolve => setImmediate(resolve));
    assert.deepStrictEqual(deleted, [`${content}/Broken.bundle`]);
});
