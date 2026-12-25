var LibraryTelemetryHttp = {
    // Active HTTP telemetry session and pure-JS crash fallback. When WASM halts (RuntimeError: unreachable, OOM) or crashes
    // between sessions, managed C# cannot run or flush batches, so pure-JS fetch(keepalive) reports the error directly to
    // the same HTTP intake (/batch on the active session, or a standalone /start -> /batch -> /end crash session).
    $telemetryHttpState: {
        maxMessage: 2048,
        maxStack: 8192,
        maxCrashReports: 8,
        maxKeepaliveBytes: 60000,
        inFlightWaitMs: 500,
        zeroGuid: '00000000-0000-0000-0000-000000000000',
        baseUrl: null,
        buildVersion: '',
        lastDevice: null,
        activeSession: null,
        disabled: false,
        inFlight: null,
        managedActive: false,
        crashCount: 0,
        seenMessages: {},
        lastEvent: null,
        onError: null,
        onRejection: null
    },

    $telemetryHttpStripUrls: function (text) {
        return text
            .replace(/[a-zA-Z][a-zA-Z0-9+.\-]*:\/\/[^\s?#]*(?:[?#][^\r\n]*)?/g, function (match) {
                var wasmIndex = match.indexOf(':wasm-function[');
                return wasmIndex !== -1 ? '<url> ' + match.slice(wasmIndex + 1) : '<url>';
            })
            .replace(/\b(?:data|blob|javascript|about|mailto|tel|sms|tg):[^\s]*/g, '<url>');
    },

    $telemetryHttpNewUuid: function () {
        if (typeof crypto !== 'undefined') {
            if (typeof crypto.randomUUID === 'function')
                return crypto.randomUUID();

            if (typeof crypto.getRandomValues === 'function') {
                var bytes = new Uint8Array(16);
                crypto.getRandomValues(bytes);
                bytes[6] = (bytes[6] & 0x0f) | 0x40;
                bytes[8] = (bytes[8] & 0x3f) | 0x80;
                var hex = '';

                for (var i = 0; i < 16; i++) {
                    var part = bytes[i].toString(16);
                    hex += part.length === 1 ? '0' + part : part;
                }

                return hex.slice(0, 8) + '-' + hex.slice(8, 12) + '-' + hex.slice(12, 16) + '-' + hex.slice(16, 20) + '-' + hex.slice(20);
            }
        }

        return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, function (ch) {
            var r = (Math.random() * 16) | 0;
            var v = ch === 'x' ? r : (r & 0x3) | 0x8;
            return v.toString(16);
        });
    },

    $telemetryHttpPostJson__deps: ['$telemetryHttpState'],
    $telemetryHttpPostJson: function (url, payload) {
        var body = JSON.stringify(payload);
        var options = {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: body,
            credentials: 'same-origin'
        };

        if (body.length <= telemetryHttpState.maxKeepaliveBytes)
            options.keepalive = true;

        return fetch(url, options).then(function (response) {
            return response.text().then(function (text) {
                return { status: response.status, text: text };
            });
        }).catch(function () {
            return { status: 0, text: '' };
        });
    },

    $telemetryHttpWaitInFlight__deps: ['$telemetryHttpState'],
    $telemetryHttpWaitInFlight: function (action) {
        var pending = telemetryHttpState.inFlight;

        if (!pending) {
            action();
            return;
        }

        var done = false;
        var finish = function () {
            if (done)
                return;

            done = true;
            clearTimeout(timer);
            action();
        };

        var timer = setTimeout(finish, telemetryHttpState.inFlightWaitMs);
        pending.then(finish, finish);
    },

    $telemetryHttpSendCrash__deps: ['$telemetryHttpState', '$telemetryHttpStripUrls', '$telemetryHttpNewUuid', '$telemetryHttpPostJson', '$telemetryHttpWaitInFlight'],
    $telemetryHttpSendCrash: function (message, stack, category, sourceEvent) {
        try {
            var state = telemetryHttpState;

            if (sourceEvent) {
                if (sourceEvent === state.lastEvent)
                    return;

                state.lastEvent = sourceEvent;
            }

            if (state.disabled || !state.baseUrl || typeof fetch !== 'function')
                return;

            if (state.crashCount >= state.maxCrashReports)
                return;

            var messageText = telemetryHttpStripUrls(String(message || 'Script error')).slice(0, state.maxMessage);
            var stackText = telemetryHttpStripUrls(String(stack || '')).slice(0, state.maxStack);

            if (state.seenMessages[messageText])
                return;

            state.seenMessages[messageText] = true;
            state.crashCount++;

            var errorCategory = category || 'BrowserCrash';

            function buildBatch(linkId, sessionId, timeMs) {
                return {
                    linkId: linkId,
                    sessionId: sessionId,
                    names: [],
                    samples: [],
                    errors: [{
                        time: timeMs < 0 ? 0 : timeMs,
                        level: 'Exception',
                        message: messageText,
                        stack: stackText,
                        repeat: 1,
                        category: errorCategory
                    }],
                    marks: []
                };
            }

            function sendStandalone() {
                var linkId = telemetryHttpNewUuid();
                var device = state.lastDevice || {
                    platform: 'webgl',
                    buildVersion: state.buildVersion || ''
                };
                var errorItem = {
                    time: 0,
                    level: 'Exception',
                    message: messageText,
                    stack: stackText,
                    repeat: 1,
                    category: errorCategory
                };

                function sendLegacy() {
                    var startPayload = {
                        linkId: linkId,
                        device: device,
                        tags: ['crash'],
                        startupId: state.zeroGuid,
                        hasPrevious: false,
                        previous: { sessionId: state.zeroGuid }
                    };

                    return telemetryHttpPostJson(state.baseUrl + '/start', startPayload).then(function (result) {
                        if (result.status < 200 || result.status >= 300)
                            return;

                        var answer = null;

                        try {
                            answer = JSON.parse(result.text);
                        } catch (error) {
                            return;
                        }

                        if (!answer)
                            return;

                        if (answer.enabled === false) {
                            state.disabled = true;
                            return;
                        }

                        if (!answer.sessionId)
                            return;

                        return telemetryHttpPostJson(state.baseUrl + '/batch', buildBatch(linkId, answer.sessionId, 0)).then(function () {
                            return telemetryHttpPostJson(state.baseUrl + '/end', {
                                linkId: linkId,
                                sessionId: answer.sessionId
                            });
                        });
                    });
                }

                telemetryHttpPostJson(state.baseUrl + '/crash', {
                    linkId: linkId,
                    device: device,
                    tags: ['crash'],
                    errors: [errorItem]
                }).then(function (result) {
                    if (result.status === 404 || result.status === 405)
                        return sendLegacy();

                    if (result.status < 200 || result.status >= 300)
                        return;

                    try {
                        var answer = JSON.parse(result.text);

                        if (answer && answer.enabled === false)
                            state.disabled = true;
                    } catch (error) {
                    }
                }).catch(function () {});
            }

            var session = state.activeSession;

            if (session) {
                var elapsed = Date.now() - session.startedAt;

                telemetryHttpWaitInFlight(function () {
                    telemetryHttpPostJson(session.baseUrl + '/batch', buildBatch(session.linkId, session.sessionId, elapsed)).then(function (result) {
                        var accepted = false;

                        if (result.status >= 200 && result.status < 300) {
                            try {
                                var answer = JSON.parse(result.text);
                                accepted = Boolean(answer && answer.enabled === true);
                            } catch (error) {
                                accepted = false;
                            }
                        }

                        if (!accepted) {
                            if (state.activeSession === session)
                                state.activeSession = null;

                            sendStandalone();
                        }
                    }).catch(function () {});
                });

                return;
            }

            sendStandalone();
        } catch (error) {
            // The boundary of the page: never throw back into the browser.
        }
    },

    TelemetryHttpCrashConfigure__deps: ['$telemetryHttpState', '$telemetryHttpSendCrash', 'TelemetryHttpCrashStop'],
    TelemetryHttpCrashConfigure: function (baseUrlPointer, buildVersionPointer) {
        var state = telemetryHttpState;
        var baseUrl = UTF8ToString(baseUrlPointer);
        var buildVersion = UTF8ToString(buildVersionPointer);

        _TelemetryHttpCrashStop();

        state.baseUrl = baseUrl;
        state.buildVersion = buildVersion;
        state.disabled = false;

        if (window.telemetryCrash && typeof window.telemetryCrash.handoff === 'function') {
            try {
                window.telemetryCrash.handoff();
            } catch (error) {
            }
        }

        window.telemetryCrash = {
            send: telemetryHttpSendCrash,
            report: telemetryHttpSendCrash,
            setManagedActive: function (active) {
                state.managedActive = Boolean(active);
            },
            handoff: function () {}
        };

        // Fallback listeners for crashes outside an active managed session (during boot after scope init, between
        // sessions on scene transitions, or after WASM has halted and TelemetryBrowserErrors stopped).
        state.onError = function (event) {
            if (state.managedActive)
                return;

            var message = 'Script error';
            var stack = '';

            try {
                var error = event.error;
                message = event.message || (error && error.message) || 'Script error';
                stack = (error && error.stack) || '';
            } catch (ignored) {
                message = 'Script error';
                stack = '';
            }

            // Cross-origin third-party script errors have no stack and no detail: do not open a standalone crash session.
            if (!stack && (message === 'Script error.' || message === 'Script error'))
                return;

            telemetryHttpSendCrash(message, stack, 'BrowserCrash', event);
        };

        state.onRejection = function (event) {
            if (state.managedActive)
                return;

            var message = 'Unhandled rejection';
            var stack = '';

            try {
                var reason = event.reason;

                if (typeof reason === 'string') {
                    message = reason;
                } else if (reason && typeof reason.message === 'string') {
                    message = reason.message;
                    stack = reason.stack || '';
                }
            } catch (error) {
                message = 'Unhandled rejection, not readable';
                stack = '';
            }

            telemetryHttpSendCrash(message, stack, 'BrowserCrash', event);
        };

        window.addEventListener('error', state.onError);
        window.addEventListener('unhandledrejection', state.onRejection);
    },

    TelemetryHttpCrashStop__deps: ['$telemetryHttpState'],
    TelemetryHttpCrashStop: function () {
        var state = telemetryHttpState;

        if (state.onError !== null) {
            window.removeEventListener('error', state.onError);
            window.removeEventListener('unhandledrejection', state.onRejection);
            state.onError = null;
            state.onRejection = null;
        }
    },

    // One POST of the telemetry. The callback gets the status (0: no response: the network, the timeout) and the text of the answer
    // or of the failure, exactly once. Nothing is repeated here.
    TelemetryHttpPost__deps: ['$telemetryHttpState'],
    TelemetryHttpPost: function (id, urlPointer, bodyPointer, timeoutMs, callback) {
        var state = telemetryHttpState;
        var url = UTF8ToString(urlPointer);
        var body = UTF8ToString(bodyPointer);
        var controller = typeof AbortController === 'undefined' ? null : new AbortController();
        var timer = controller === null ? 0 : setTimeout(function () { controller.abort(); }, timeoutMs);

        var isStart = url.slice(-6) === '/start';
        var isBatch = url.slice(-6) === '/batch';
        var isEnd = url.slice(-4) === '/end';
        var isStartup = url.slice(-8) === '/startup';
        var startBaseUrl = isStart ? url.slice(0, -6) : null;
        var startLinkId = null;
        var startAt = isStart ? Date.now() : 0;

        if (isStart || isStartup) {
            try {
                var parsed = JSON.parse(body);

                if (parsed) {
                    if (isStart && parsed.linkId)
                        startLinkId = parsed.linkId;

                    if (parsed.device)
                        state.lastDevice = parsed.device;
                }
            } catch (error) {
            }
        }

        if (isStart) {
            if (!state.baseUrl)
                state.baseUrl = startBaseUrl;

            state.activeSession = null;
        } else if (isEnd) {
            state.activeSession = null;
        }

        var request = fetch(url, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: body,
            credentials: 'same-origin',
            signal: controller === null ? undefined : controller.signal
        }).then(function (response) {
            return response.text().then(function (text) {
                return { status: response.status, text: text };
            });
        }).catch(function (error) {
            var name = error && error.name ? error.name : String(error);
            return { status: 0, text: name === 'AbortError' ? 'timeout' : 'network: ' + name };
        });

        state.inFlight = request;

        request.then(function (result) {
            clearTimeout(timer);

            if (state.inFlight === request)
                state.inFlight = null;

            if (result.status >= 200 && result.status < 300) {
                if (isStart) {
                    try {
                        var started = JSON.parse(result.text);

                        if (started && started.enabled === true && started.sessionId && startLinkId) {
                            state.disabled = false;
                            state.activeSession = {
                                baseUrl: startBaseUrl,
                                linkId: startLinkId,
                                sessionId: started.sessionId,
                                startedAt: startAt
                            };
                        } else if (started && started.enabled === false) {
                            state.disabled = true;
                            state.activeSession = null;
                        }
                    } catch (error) {
                    }
                } else if (isBatch) {
                    try {
                        var batchResult = JSON.parse(result.text);

                        if (batchResult && batchResult.enabled === false)
                            state.activeSession = null;
                    } catch (error) {
                    }
                }
            }

            var pointer = 0;

            try {
                var size = lengthBytesUTF8(result.text) + 1;
                pointer = _malloc(size);
                stringToUTF8(result.text, pointer, size);
                {{{ makeDynCall('viii', 'callback') }}}(id, result.status, pointer);
            } catch (error) {
                // The boundary of the page: a wasm that is dead at this point has nothing to say to, the page must not hear about it.
            } finally {
                if (pointer) {
                    try {
                        _free(pointer);
                    } catch (ignored) {
                    }
                }
            }
        });
    }
};

autoAddDeps(LibraryTelemetryHttp, '$telemetryHttpState');
mergeInto(LibraryManager.library, LibraryTelemetryHttp);
