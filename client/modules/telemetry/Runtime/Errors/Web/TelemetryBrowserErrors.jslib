var LibraryTelemetryBrowserErrors = {
    // Only the text and the stack of an error go over: the file name and the address of the page are not even read. Both
    // texts are scrubbed on the managed side, where a stack also loses its urls.
    // A loop of errors is bounded here too: every call makes managed strings.
    $telemetryBrowserErrorsState: {
        maxMessage: 2048,
        maxStack: 8192,
        maxPerSecond: 16,
        windowStart: 0,
        inWindow: 0,
        isInside: false,
        callback: null,
        onError: null,
        onRejection: null
    },

    $telemetryBrowserErrorsIsFatal: function (message, error) {
        try {
            if (error && error.name === 'RuntimeError')
                return true;
        } catch (ignored) {
        }

        return /\b(?:RuntimeError|WebAssembly|Out of memory|memory access out of bounds|unreachable|Maximum call stack)\b|\babort\(/i.test(message);
    },

    $telemetryBrowserErrorsSendCrash: function (message, stack, sourceEvent) {
        try {
            var crash = window.telemetryCrash;

            if (crash && typeof crash.send === 'function')
                crash.send(message, stack, 'BrowserCrash', sourceEvent);
        } catch (ignored) {
        }
    },

    $telemetryBrowserErrorsReport__deps: ['TelemetryBrowserErrorsStop', '$telemetryBrowserErrorsIsFatal', '$telemetryBrowserErrorsSendCrash'],
    $telemetryBrowserErrorsReport: function (message, stack, error, sourceEvent) {
        var state = telemetryBrowserErrorsState;

        // An error inside the call below: a dead wasm throws on any entry.
        if (state.isInside)
            return;

        var now = Date.now();

        if (now - state.windowStart >= 1000) {
            state.windowStart = now;
            state.inWindow = 0;
        }

        if (state.inWindow >= state.maxPerSecond)
            return;

        state.inWindow++;
        state.isInside = true;

        var messagePointer = 0;
        var stackPointer = 0;
        var messageText = '';
        var stackText = '';

        try {
            messageText = String(message).slice(0, state.maxMessage);
            stackText = String(stack).slice(0, state.maxStack);

            // A fatal WASM trap halts Unity's player loop so the managed queue will never flush. When the pure-JS HTTP
            // crash channel is present, send directly from JS without re-entering the halted module.
            var hasCrashChannel = Boolean(window.telemetryCrash && typeof window.telemetryCrash.send === 'function');

            if (hasCrashChannel && telemetryBrowserErrorsIsFatal(messageText, error)) {
                _TelemetryBrowserErrorsStop();
                telemetryBrowserErrorsSendCrash(messageText, stackText, sourceEvent);
                return;
            }

            var messageSize = lengthBytesUTF8(messageText) + 1;
            var stackSize = lengthBytesUTF8(stackText) + 1;

            messagePointer = _malloc(messageSize);
            stackPointer = _malloc(stackSize);
            stringToUTF8(messageText, messagePointer, messageSize);
            stringToUTF8(stackText, stackPointer, stackSize);

            {{{ makeDynCall('vii', 'state.callback') }}}(messagePointer, stackPointer);
        } catch (caught) {
            // The boundary of the page: the module has no way to the managed side any more, the page must not hear about
            // it. Hand the error to the pure-JS crash channel if available and stop calling into the dead module.
            _TelemetryBrowserErrorsStop();
            telemetryBrowserErrorsSendCrash(messageText || 'Script error', stackText, sourceEvent);
        } finally {
            if (messagePointer) {
                try {
                    _free(messagePointer);
                } catch (ignored) {
                }
            }

            if (stackPointer) {
                try {
                    _free(stackPointer);
                } catch (ignored) {
                }
            }

            state.isInside = false;
        }
    },

    TelemetryBrowserErrorsListen__deps: ['$telemetryBrowserErrorsReport', 'TelemetryBrowserErrorsStop'],
    TelemetryBrowserErrorsListen: function (callback) {
        var state = telemetryBrowserErrorsState;

        // A scope loaded again: the old lifetime may end after the new one started, one pair of listeners in any case.
        _TelemetryBrowserErrorsStop();
        state.callback = callback;

        try {
            if (window.telemetryCrash && typeof window.telemetryCrash.setManagedActive === 'function')
                window.telemetryCrash.setManagedActive(true);
        } catch (ignored) {
        }

        state.onError = function (event) {
            var message = 'Script error';
            var stack = '';
            var error = null;

            try {
                error = event.error;
                message = event.message || (error && error.message) || 'Script error';
                stack = (error && error.stack) || '';
            } catch (ignored) {
                message = 'Script error';
                stack = '';
                error = null;
            }

            telemetryBrowserErrorsReport(message, stack, error, event);
        };

        // What was rejected may be anything, a getter that throws too. Only an error or a string says something.
        state.onRejection = function (event) {
            var message = 'Unhandled rejection';
            var stack = '';
            var reason = null;

            try {
                reason = event.reason;

                if (typeof reason === 'string') {
                    message = reason;
                } else if (reason && typeof reason.message === 'string') {
                    message = reason.message;
                    stack = reason.stack || '';
                }
            } catch (error) {
                message = 'Unhandled rejection, not readable';
                stack = '';
                reason = null;
            }

            telemetryBrowserErrorsReport(message, stack, reason, event);
        };

        window.addEventListener('error', state.onError);
        window.addEventListener('unhandledrejection', state.onRejection);
    },

    TelemetryBrowserErrorsStop: function () {
        var state = telemetryBrowserErrorsState;

        if (state.onError === null)
            return;

        window.removeEventListener('error', state.onError);
        window.removeEventListener('unhandledrejection', state.onRejection);
        state.onError = null;
        state.onRejection = null;
        state.callback = null;

        try {
            if (window.telemetryCrash && typeof window.telemetryCrash.setManagedActive === 'function')
                window.telemetryCrash.setManagedActive(false);
        } catch (ignored) {
        }
    }
};

autoAddDeps(LibraryTelemetryBrowserErrors, '$telemetryBrowserErrorsState');
mergeInto(LibraryManager.library, LibraryTelemetryBrowserErrors);
