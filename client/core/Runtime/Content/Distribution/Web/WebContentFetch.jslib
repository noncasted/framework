// The fetches of the content bundles into the emscripten file system (FS), polled by WebContentFetch.cs: 0 running,
// 1 fetched, 2 failed, 3 taken from the cache of the page. The responses are kept in the Cache API (the cache "content"):
// only for URLs whose content never changes (a bundle file is named by its hash). An aborted fetch writes nothing and
// logs nothing. A file is written with FS.writeFile and cached by its URL. With gunzip a body that starts with the magic of
// gzip is unpacked by DecompressionStream first (a bundle the build shipped as .gz, which a host sends as it is: the CDN of
// Devvit sets no Content-Encoding for binary types); a body the browser decoded already (a host that sends
// Content-Encoding: gzip) has no such magic and is taken as it is. The cache keeps the unpacked bytes.
// At most `limit` requests go to the server at once (WebContentFetch_Limit): the others wait in the order they started;
// a slot is held until the body is read and is freed by an error or an abort too. A read from the cache takes no slot.
mergeInto(LibraryManager.library, {
    $WebContentFetches: { next: 1, entries: {}, cache: null, limit: 0, active: 0, waiting: [] },

    // The bytes of a gzip stream unpacked, other bytes as they are (decoded by the browser already). Needs DecompressionStream
    // (Chrome 80, Firefox 113, Safari 16.4).
    $WebContentFetchGunzip: function (buffer) {
        var bytes = new Uint8Array(buffer);

        if (bytes.length < 2 || bytes[0] !== 0x1f || bytes[1] !== 0x8b)
            return Promise.resolve(buffer);

        if (typeof DecompressionStream === 'undefined')
            return Promise.reject(new Error('no DecompressionStream in this browser to unpack a .gz file'));

        return new Response(new Blob([bytes]).stream().pipeThrough(new DecompressionStream('gzip'))).arrayBuffer();
    },

    // Checks that unpacked bytes begin with a Unity AssetBundle magic header ("UnityFS\0", "UnityWeb\0", "UnityRaw\0").
    // Rejects truncated, empty, or HTML error responses before they can poison the Cache API or Emscripten FS.
    $WebContentFetchValidBundle: function (buffer) {
        if (!buffer || buffer.byteLength < 8)
            return false;

        var b = new Uint8Array(buffer, 0, 8);

        if (b[0] !== 0x55 || b[1] !== 0x6e || b[2] !== 0x69 || b[3] !== 0x74 || b[4] !== 0x79 || b[7] !== 0x00)
            return false;

        return (b[5] === 0x46 && b[6] === 0x53)
            || (b[5] === 0x57 && b[6] === 0x65)
            || (b[5] === 0x52 && b[6] === 0x61);
    },

    // Cancellable delay between transient download retries.
    $WebContentFetchDelay: function (ms, signal) {
        return new Promise(function (resolve, reject) {
            if (signal.aborted) {
                reject(new DOMException('The fetch was aborted during retry delay', 'AbortError'));
                return;
            }

            var timer = setTimeout(function () {
                signal.removeEventListener('abort', onAbort);
                resolve();
            }, ms);

            function onAbort() {
                clearTimeout(timer);
                reject(new DOMException('The fetch was aborted during retry delay', 'AbortError'));
            }

            signal.addEventListener('abort', onAbort, { once: true });
        });
    },

    // Runs a fetch: work(controller) resolves to a status (1 or 3) once the bytes are written.
    $WebContentFetchRun__deps: ['$WebContentFetches'],
    $WebContentFetchRun: function (what, work) {
        var id = WebContentFetches.next++;
        var controller = new AbortController();
        var entry = { status: 0, controller: controller };
        WebContentFetches.entries[id] = entry;

        Promise.resolve()
            .then(function () { return work(controller); })
            .then(function (status) {
                if (!controller.signal.aborted)
                    entry.status = status;
            })
            .catch(function (error) {
                if (controller.signal.aborted)
                    return;

                console.error('[Content] Fetching ' + what + ' failed: ' + error);
                entry.status = 2;
            });

        return id;
    },

    WebContentFetch_Start__deps: ['$WebContentFetchCache', '$WebContentFetchRun', '$WebContentFetchQueued', '$WebContentFetchGunzip', '$WebContentFetchValidBundle', '$WebContentFetchDelay', '$FS'],
    WebContentFetch_Start: function (urlPointer, pathPointer, gunzip) {
        var url = UTF8ToString(urlPointer);
        var path = UTF8ToString(pathPointer);
        var retryDelays = [300, 1000];

        return WebContentFetchRun(url + ' into ' + path, function (controller) {
            function write(buffer, status) {
                if (!controller.signal.aborted)
                    FS.writeFile(path, new Uint8Array(buffer));

                return status;
            }

            function downloadOnce(cache) {
                return WebContentFetchQueued(url, { signal: controller.signal }, function (response) {
                    if (!response.ok) {
                        var err = new Error('HTTP ' + response.status);
                        err.httpStatus = response.status;
                        throw err;
                    }
                }).then(function (buffer) {
                    return gunzip ? WebContentFetchGunzip(buffer) : buffer;
                }).then(function (buffer) {
                    if (!WebContentFetchValidBundle(buffer))
                        throw new Error('Invalid Unity bundle header (' + (buffer ? buffer.byteLength : 0) + ' bytes)');

                    var stored = cache === null ? Promise.resolve() : cache.put(url, new Response(buffer)).catch(function (error) {
                        if (!controller.signal.aborted)
                            console.error('[Content] Keeping ' + url + ' in the cache failed: ' + error);
                    });

                    return stored.then(function () { return write(buffer, 1); });
                });
            }

            function isRetryable(error) {
                if (controller.signal.aborted)
                    return false;

                if (error && typeof error.httpStatus === 'number')
                    return error.httpStatus >= 500 || error.httpStatus === 408 || error.httpStatus === 429;

                if (error && error.message && error.message.indexOf('no DecompressionStream') >= 0)
                    return false;

                return true;
            }

            function download(cache, attempt) {
                return downloadOnce(cache).catch(function (error) {
                    if (attempt >= retryDelays.length || !isRetryable(error))
                        throw error;

                    return WebContentFetchDelay(retryDelays[attempt], controller.signal)
                        .then(function () { return download(cache, attempt + 1); });
                });
            }

            function readCached(cache) {
                return cache.match(url)
                    .then(function (cached) {
                        if (!cached)
                            return { ok: false, cache: cache };

                        return cached.arrayBuffer().then(function (buffer) {
                            if (WebContentFetchValidBundle(buffer))
                                return { ok: true, buffer: buffer };

                            console.error('[Content] Cached ' + url + ' has an invalid bundle header: evicting and re-fetching');
                            return cache.delete(url).catch(function () { }).then(function () { return { ok: false, cache: cache }; });
                        });
                    })
                    .catch(function (error) {
                        if (controller.signal.aborted)
                            throw error;

                        console.error('[Content] Reading ' + url + ' from the cache failed (' + error + '): fetching from network');
                        return { ok: false, cache: null };
                    });
            }

            return WebContentFetchCache().then(function (cache) {
                if (cache === null)
                    return download(null, 0);

                return readCached(cache).then(function (result) {
                    return result.ok ? write(result.buffer, 3) : download(result.cache, 0);
                });
            });
        });
    },

    // Removes one entry from the Cache API after the engine fails to open its bytes (e.g. truncated bundle).
    WebContentFetch_Evict__deps: ['$WebContentFetchCache'],
    WebContentFetch_Evict: function (urlPointer) {
        var url = UTF8ToString(urlPointer);

        WebContentFetchCache()
            .then(function (cache) {
                if (cache !== null)
                    return cache.delete(url);
            })
            .catch(function (error) {
                console.error('[Content] Evicting ' + url + ' from the cache failed: ' + error);
            });
    },

    WebContentFetch_Status__deps: ['$WebContentFetches'],
    WebContentFetch_Status: function (id) {
        var entry = WebContentFetches.entries[id];

        if (entry === undefined)
            throw new Error('[Content] No fetch ' + id);

        if (entry.status !== 0)
            delete WebContentFetches.entries[id];

        return entry.status;
    },

    WebContentFetch_Abort__deps: ['$WebContentFetches'],
    WebContentFetch_Abort: function (id) {
        var entry = WebContentFetches.entries[id];

        if (entry === undefined)
            throw new Error('[Content] No fetch ' + id + ' to abort');

        delete WebContentFetches.entries[id];
        entry.controller.abort();
    },

    // Only the entries of the content (their URL holds the folder /Content/, on any host and path, so the builds before at
    // another URL go too): the other entries of the page stay.
    WebContentFetch_KeepOnly__deps: ['$WebContentFetchCache'],
    WebContentFetch_KeepOnly: function (directoryPointer, urlsPointer) {
        var directory = '/' + UTF8ToString(directoryPointer) + '/';
        var keep = new Set(UTF8ToString(urlsPointer).split('\n'));

        function url(request) {
            var at = request.url.indexOf('?');
            return at < 0 ? request.url : request.url.substring(0, at);
        }

        WebContentFetchCache()
            .then(function (cache) {
                if (cache === null)
                    return;

                return cache.keys().then(function (requests) {
                    var stale = requests.filter(function (request) { return url(request).indexOf(directory) >= 0 && !keep.has(url(request)); });

                    return Promise.all(stale.map(function (request) { return cache.delete(request); })).then(function () {
                        if (stale.length > 0)
                            console.log('[Content] Removed ' + stale.length + ' entries of the builds before from the cache');
                    });
                });
            })
            .catch(function (error) {
                console.error('[Content] Removing the files of the builds before from the cache failed: ' + error);
            });
    }
});
