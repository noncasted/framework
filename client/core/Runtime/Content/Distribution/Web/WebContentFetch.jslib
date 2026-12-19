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

    // Pure-JS RFC 1952 (gzip) + RFC 1951 (DEFLATE) fallback for browsers lacking DecompressionStream (e.g. Firefox 100-112).
    $WebContentFetchGunzipFallback: function (bytes) {
        if (bytes.length < 18 || bytes[0] !== 0x1f || bytes[1] !== 0x8b || bytes[2] !== 8)
            throw new Error('Invalid gzip header');

        var flg = bytes[3];
        var pos = 10;
        if (flg & 4) {
            if (pos + 2 > bytes.length) throw new Error('Truncated gzip extra');
            pos += 2 + (bytes[pos] | (bytes[pos + 1] << 8));
        }
        if (flg & 8) { while (pos < bytes.length && bytes[pos] !== 0) pos++; pos++; }
        if (flg & 16) { while (pos < bytes.length && bytes[pos] !== 0) pos++; pos++; }
        if (flg & 2) pos += 2;
        if (pos > bytes.length - 8) throw new Error('Truncated gzip header');

        var bitBuf = 0, bitLen = 0, endPos = bytes.length - 8;
        function bits(n) {
            while (bitLen < n) {
                if (pos >= endPos) throw new Error('Truncated deflate stream');
                bitBuf |= bytes[pos++] << bitLen;
                bitLen += 8;
            }
            var v = bitBuf & ((1 << n) - 1);
            bitBuf >>>= n;
            bitLen -= n;
            return v;
        }
        function buildTree(lengths, count) {
            var blCount = new Int32Array(16), maxBits = 0;
            for (var i = 0; i < count; i++) {
                var l = lengths[i];
                if (l > 0) { blCount[l]++; if (l > maxBits) maxBits = l; }
            }
            if (maxBits === 0) return { table: new Int32Array(1), maxBits: 1 };
            var nextCode = new Int32Array(16), code = 0;
            for (var b = 1; b <= maxBits; b++) {
                code = (code + blCount[b - 1]) << 1;
                nextCode[b] = code;
            }
            var table = new Int32Array(1 << maxBits);
            table.fill(-1);
            for (var sym = 0; sym < count; sym++) {
                var len = lengths[sym];
                if (len === 0) continue;
                var c = nextCode[len]++, rev = 0;
                for (var j = 0; j < len; j++) rev = (rev << 1) | ((c >>> j) & 1);
                var entry = (sym << 5) | len, step = 1 << len;
                for (var idx = rev; idx < table.length; idx += step) table[idx] = entry;
            }
            return { table: table, maxBits: maxBits };
        }
        function decode(tree) {
            while (bitLen < tree.maxBits && pos < endPos) {
                bitBuf |= bytes[pos++] << bitLen;
                bitLen += 8;
            }
            var entry = tree.table[bitBuf & ((1 << tree.maxBits) - 1)];
            if (entry < 0) throw new Error('Invalid Huffman code');
            var len = entry & 31;
            if (len > bitLen) throw new Error('Truncated Huffman code');
            bitBuf >>>= len;
            bitLen -= len;
            return entry >>> 5;
        }

        var lenBase = [3,4,5,6,7,8,9,10,11,13,15,17,19,23,27,31,35,43,51,59,67,83,99,115,131,163,195,227,258];
        var lenExt  = [0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5,0];
        var dstBase = [1,2,3,4,5,7,9,13,17,25,33,49,65,97,129,193,257,385,513,769,1025,1537,2049,3073,4097,6145,8193,12289,16385,24577];
        var dstExt  = [0,0,0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7,8,8,9,9,10,10,11,11,12,12,13,13];
        var clOrder = [16,17,18,0,8,7,9,6,10,5,11,4,12,3,13,2,14,1,15];

        var expectedSize = (bytes[bytes.length - 4] | (bytes[bytes.length - 3] << 8)
            | (bytes[bytes.length - 2] << 16) | (bytes[bytes.length - 1] << 24)) >>> 0;
        var out = new Uint8Array(expectedSize > 0 && expectedSize <= 64 * 1024 * 1024 ? expectedSize : Math.max(256, bytes.length * 3));
        var outPos = 0;
        function grow(need) {
            if (outPos + need <= out.length) return;
            var next = new Uint8Array(Math.max(out.length * 2, outPos + need));
            next.set(out.subarray(0, outPos));
            out = next;
        }

        var fixedLit = null, fixedDst = null;
        var bfinal = 0;
        while (!bfinal) {
            bfinal = bits(1);
            var btype = bits(2);
            if (btype === 0) {
                var drop = bitLen & 7;
                bitBuf >>>= drop;
                bitLen -= drop;
                while (bitLen >= 8) { pos--; bitLen -= 8; }
                bitBuf = 0; bitLen = 0;
                if (pos + 4 > endPos) throw new Error('Truncated stored block');
                var slen = bytes[pos] | (bytes[pos + 1] << 8);
                var nlen = bytes[pos + 2] | (bytes[pos + 3] << 8);
                pos += 4;
                if ((slen ^ 0xffff) !== nlen || pos + slen > endPos) throw new Error('Corrupt stored block');
                grow(slen);
                out.set(bytes.subarray(pos, pos + slen), outPos);
                outPos += slen;
                pos += slen;
            } else if (btype === 1 || btype === 2) {
                var litTree, dstTree;
                if (btype === 1) {
                    if (!fixedLit) {
                        var fl = new Uint8Array(288);
                        fl.fill(8, 0, 144); fl.fill(9, 144, 256); fl.fill(7, 256, 280); fl.fill(8, 280, 288);
                        fixedLit = buildTree(fl, 288);
                        var fd = new Uint8Array(32); fd.fill(5);
                        fixedDst = buildTree(fd, 32);
                    }
                    litTree = fixedLit; dstTree = fixedDst;
                } else {
                    var hlit = bits(5) + 257, hdist = bits(5) + 1, hclen = bits(4) + 4;
                    var clLen = new Uint8Array(19);
                    for (var ci = 0; ci < hclen; ci++) clLen[clOrder[ci]] = bits(3);
                    var clTree = buildTree(clLen, 19);
                    var lens = new Uint8Array(hlit + hdist), li = 0;
                    while (li < hlit + hdist) {
                        var s = decode(clTree);
                        if (s < 16) { lens[li++] = s; }
                        else if (s === 16) {
                            if (li === 0) throw new Error('Invalid repeat code');
                            var rep = bits(2) + 3, prev = lens[li - 1];
                            while (rep-- > 0 && li < lens.length) lens[li++] = prev;
                        } else if (s === 17) {
                            var z1 = bits(3) + 3;
                            while (z1-- > 0 && li < lens.length) lens[li++] = 0;
                        } else {
                            var z2 = bits(7) + 11;
                            while (z2-- > 0 && li < lens.length) lens[li++] = 0;
                        }
                    }
                    litTree = buildTree(lens.subarray(0, hlit), hlit);
                    dstTree = buildTree(lens.subarray(hlit), hdist);
                }
                while (true) {
                    var sym = decode(litTree);
                    if (sym < 256) {
                        grow(1);
                        out[outPos++] = sym;
                    } else if (sym === 256) {
                        break;
                    } else {
                        var lc = sym - 257;
                        if (lc >= lenBase.length) throw new Error('Invalid length symbol');
                        var matchLen = lenBase[lc] + (lenExt[lc] ? bits(lenExt[lc]) : 0);
                        var dc = decode(dstTree);
                        if (dc >= dstBase.length) throw new Error('Invalid distance symbol');
                        var dist = dstBase[dc] + (dstExt[dc] ? bits(dstExt[dc]) : 0);
                        if (dist > outPos) throw new Error('Invalid deflate back-reference');
                        grow(matchLen);
                        for (var k = 0; k < matchLen; k++) {
                            out[outPos] = out[outPos - dist];
                            outPos++;
                        }
                    }
                }
            } else {
                throw new Error('Invalid deflate block type');
            }
        }

        if ((outPos >>> 0) !== expectedSize)
            throw new Error('Gzip size mismatch: expected ' + expectedSize + ', got ' + outPos);

        return outPos === out.length ? out.buffer : out.slice(0, outPos).buffer;
    },

    // The bytes of a gzip stream unpacked, other bytes as they are (decoded by the browser already). Uses native
    // DecompressionStream where available (Chrome 80, Firefox 113, Safari 16.4), else the pure-JS fallback above.
    $WebContentFetchGunzip__deps: ['$WebContentFetchGunzipFallback'],
    $WebContentFetchGunzip: function (buffer) {
        var bytes = new Uint8Array(buffer);

        if (bytes.length < 2 || bytes[0] !== 0x1f || bytes[1] !== 0x8b)
            return Promise.resolve(buffer);

        if (typeof DecompressionStream !== 'undefined') {
            try {
                return new Response(new Blob([bytes]).stream().pipeThrough(new DecompressionStream('gzip'))).arrayBuffer();
            } catch (error) {
                // Fall through to pure-JS gunzip if DecompressionStream rejects 'gzip'.
            }
        }

        try {
            return Promise.resolve(WebContentFetchGunzipFallback(bytes));
        } catch (error) {
            return Promise.reject(error);
        }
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
