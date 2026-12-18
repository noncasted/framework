// Pure-JS boot crash reporter put into the <head> of a WebGL build (TelemetryCrashInjection). Catches load failures
// (window.error, unhandledrejection, or explicit window.telemetryCrash.report calls from the template's loader/catch)
// before Unity/WASM starts and posts them to the HTTP telemetry intake (/start -> /batch -> /end) with fetch(keepalive).
//
// Inert until the template calls window.telemetryCrash.configure({ baseUrl, buildVersion }). Once WebTelemetryHttp starts
// in Unity, TelemetryHttp.jslib calls window.telemetryCrash.handoff() and takes over with active-session reporting.
// Nothing here throws into the page, and only the closed list of device fields leaves the browser.
(function () {
    'use strict';

    if (window.telemetryCrash)
        return;

    var maxMessage = 2048;
    var maxStack = 8192;
    var maxReports = 4;
    var maxKeepaliveBytes = 60000;
    var zeroGuid = '00000000-0000-0000-0000-000000000000';

    var baseUrl = null;
    var buildVersion = '';
    var tags = ['boot_crash'];
    var disabled = false;
    var handedOff = false;
    var sentCount = 0;
    var seen = {};
    var pending = [];

    function stripUrls(text) {
        return text
            .replace(/[a-zA-Z][a-zA-Z0-9+.\-]*:\/\/[^\s?#]*(?:[?#][^\r\n]*)?/g, function (match) {
                var wasmIndex = match.indexOf(':wasm-function[');
                return wasmIndex !== -1 ? '<url> ' + match.slice(wasmIndex + 1) : '<url>';
            })
            .replace(/\b(?:data|blob|javascript|about|mailto|tel|sms|tg):[^\s]*/g, '<url>');
    }

    function newUuid() {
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
    }

    // Closed list of device fields (same parsing rules as TelemetryWeb.jslib, without creating a WebGL context during boot).
    function readDevice() {
        function major(text, pattern) {
            var match = pattern.exec(text);
            return match === null ? 0 : parseInt(match[1], 10);
        }

        function isIpad(text) {
            return /iPad/.test(text) || (/Macintosh/.test(text) && (navigator['maxTouchPoints'] || 0) > 1);
        }

        function isTelegram(text) {
            return /Telegram/.test(text) || window['TelegramWebviewProxy'] !== undefined || window['TelegramWebview'] !== undefined;
        }

        function readBrowser(text) {
            var chromium = /Chrome\/(\d+)/;

            if (isTelegram(text))
                return { name: 'Telegram WebView', major: major(text, chromium) };

            if (/; wv\)/.test(text))
                return { name: 'Android WebView', major: major(text, chromium) };

            var known = [
                ['Edge', /Edg(?:e|A|iOS)?\/(\d+)/],
                ['Opera', /OPR\/(\d+)/],
                ['Samsung Internet', /SamsungBrowser\/(\d+)/],
                ['Yandex', /YaBrowser\/(\d+)/],
                ['Chrome', /CriOS\/(\d+)/],
                ['Firefox', /(?:Firefox|FxiOS)\/(\d+)/],
                ['Chrome', chromium],
                ['Safari', /Version\/(\d+)[.\d]* (?:Mobile\/\S+ )?Safari/]
            ];

            for (var i = 0; i < known.length; i++) {
                var version = major(text, known[i][1]);

                if (version > 0)
                    return { name: known[i][0], major: version };
            }

            if (/(iPhone|iPad|iPod).*AppleWebKit/.test(text) || isIpad(text))
                return { name: 'iOS WebView', major: 0 };

            return { name: '', major: 0 };
        }

        function readOs(text) {
            if (isIpad(text))
                return { name: 'iPadOS', major: major(text, / OS (\d+)_/) };

            var known = [
                ['iOS', /(?:iPhone|iPad|iPod).* OS (\d+)/, /iPhone|iPad|iPod/],
                ['Android', /Android (\d+)/, /Android/],
                ['Windows', /Windows NT (\d+)/, /Windows/],
                ['macOS', /Mac OS X (\d+)/, /Macintosh/],
                ['ChromeOS', /$^/, /CrOS/],
                ['Linux', /$^/, /Linux/]
            ];

            for (var i = 0; i < known.length; i++) {
                if (known[i][2].test(text))
                    return { name: known[i][0], major: major(text, known[i][1]) };
            }

            return { name: '', major: 0 };
        }

        var ua = (typeof navigator !== 'undefined' && navigator['userAgent']) || '';
        var browser = readBrowser(ua);
        var os = readOs(ua);
        var cores = typeof navigator !== 'undefined' && navigator['hardwareConcurrency'] ? navigator['hardwareConcurrency'] : 0;
        var memoryClass = typeof navigator !== 'undefined' && navigator['deviceMemory'] ? navigator['deviceMemory'] : 0;
        var sw = typeof screen !== 'undefined' && screen.width ? screen.width : 0;
        var sh = typeof screen !== 'undefined' && screen.height ? screen.height : 0;
        var dpr = window.devicePixelRatio || 0;

        return {
            platform: 'webgl',
            buildVersion: buildVersion,
            browser: browser.name,
            browserMajor: browser.major,
            os: os.name,
            osMajor: os.major,
            gpu: '',
            cores: cores,
            memoryClass: memoryClass,
            screenWidth: sw,
            screenHeight: sh,
            dpr: dpr
        };
    }

    function postJson(url, payload) {
        var body = JSON.stringify(payload);
        var options = {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: body,
            credentials: 'same-origin'
        };

        if (body.length <= maxKeepaliveBytes)
            options.keepalive = true;

        return fetch(url, options).then(function (response) {
            return response.text().then(function (text) {
                return { status: response.status, text: text };
            });
        }).catch(function () {
            return { status: 0, text: '' };
        });
    }

    function send(entry) {
        if (disabled || !baseUrl || typeof fetch !== 'function')
            return;

        if (sentCount >= maxReports)
            return;

        if (seen[entry.message])
            return;

        seen[entry.message] = true;
        sentCount++;

        var linkId = newUuid();
        var device = readDevice();
        var errorItem = {
            time: 0,
            level: 'Exception',
            message: entry.message,
            stack: entry.stack,
            repeat: 1,
            category: entry.category
        };

        function sendLegacy() {
            var startPayload = {
                linkId: linkId,
                device: device,
                tags: tags,
                startupId: zeroGuid,
                hasPrevious: false,
                previous: { sessionId: zeroGuid }
            };

            return postJson(baseUrl + '/start', startPayload).then(function (result) {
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
                    disabled = true;
                    return;
                }

                if (!answer.sessionId)
                    return;

                var batchPayload = {
                    linkId: linkId,
                    sessionId: answer.sessionId,
                    names: [],
                    samples: [],
                    errors: [errorItem],
                    marks: []
                };

                return postJson(baseUrl + '/batch', batchPayload).then(function () {
                    return postJson(baseUrl + '/end', {
                        linkId: linkId,
                        sessionId: answer.sessionId
                    });
                });
            });
        }

        // Single atomic keepalive POST so page reloads/closes cannot drop the error body after /start.
        postJson(baseUrl + '/crash', {
            linkId: linkId,
            device: device,
            tags: tags,
            errors: [errorItem]
        }).then(function (result) {
            if (result.status === 404 || result.status === 405)
                return sendLegacy();

            if (result.status < 200 || result.status >= 300)
                return;

            try {
                var answer = JSON.parse(result.text);

                if (answer && answer.enabled === false)
                    disabled = true;
            } catch (error) {
            }
        }).catch(function () {});
    }

    function report(message, stack, category) {
        try {
            if (handedOff || disabled)
                return;

            var messageText = stripUrls(String(message || 'Script error')).slice(0, maxMessage);
            var stackText = stripUrls(String(stack || '')).slice(0, maxStack);
            var entry = {
                message: messageText,
                stack: stackText,
                category: category || 'BootCrash'
            };

            if (!baseUrl) {
                if (pending.length < maxReports)
                    pending.push(entry);

                return;
            }

            send(entry);
        } catch (error) {
        }
    }

    function onError(event) {
        if (handedOff)
            return;

        var error = event.error;
        var message = event.message || (error && error.message) || 'Script error';
        var stack = (error && error.stack) || '';

        if (!stack && (message === 'Script error.' || message === 'Script error'))
            return;

        report(message, stack, 'BootCrash');
    }

    function onRejection(event) {
        if (handedOff)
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

        report(message, stack, 'BootCrash');
    }

    window.addEventListener('error', onError);
    window.addEventListener('unhandledrejection', onRejection);

    window.telemetryCrash = {
        configure: function (options) {
            try {
                if (handedOff || !options || !options.baseUrl)
                    return;

                baseUrl = String(options.baseUrl).replace(/\/+$/, '');

                if (options.buildVersion)
                    buildVersion = String(options.buildVersion);

                if (Array.isArray(options.tags) && options.tags.length > 0)
                    tags = options.tags.slice();

                var queued = pending.splice(0, pending.length);

                for (var i = 0; i < queued.length; i++)
                    send(queued[i]);
            } catch (error) {
            }
        },

        report: report,

        handoff: function () {
            if (handedOff)
                return;

            handedOff = true;
            pending.length = 0;
            window.removeEventListener('error', onError);
            window.removeEventListener('unhandledrejection', onRejection);
        }
    };
})();
