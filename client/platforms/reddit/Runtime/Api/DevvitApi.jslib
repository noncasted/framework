var LibraryDevvitApi = {
    $DevvitApiRequests: {},

    // One request to a path of the Devvit server of the page: a GET (bodyPointer 0) or a POST of a JSON text. The callback gets
    // the status (0: no response: the network, the timeout, an abort) and the text of the answer or of the failure, exactly
    // once. Nothing is repeated here. A request the page started early with the same method, path and body (at PLAY,
    // globalThis.devvitTakeEarly of the kit, Devvit~/src/client/earlyRequests.ts) gives its answer instead of a new fetch.
    DevvitApiRequest: function (id, methodPointer, urlPointer, bodyPointer, timeoutMs, callback) {
        var method = UTF8ToString(methodPointer);
        var url = UTF8ToString(urlPointer);
        var body = bodyPointer ? UTF8ToString(bodyPointer) : '';
        var controller = new AbortController();
        var timer = setTimeout(function () { controller.abort('timeout'); }, timeoutMs);

        DevvitApiRequests[id] = controller;

        var takeEarly = globalThis.devvitTakeEarly;
        var early = takeEarly ? takeEarly(method, url, body) : null;
        var answer;

        if (early) {
            var aborted = new Promise(function (resolve) {
                controller.signal.addEventListener('abort', function () {
                    resolve({ status: 0, text: String(controller.signal.reason) });
                });
            });
            answer = Promise.race([early, aborted]);
        } else {
            var init = { method: method, credentials: 'same-origin', signal: controller.signal };

            if (bodyPointer) {
                init.headers = { 'Content-Type': 'application/json' };
                init.body = body;
            }

            answer = fetch(url, init).then(function (response) {
                return response.text().then(function (text) {
                    return { status: response.status, text: text };
                });
            }).catch(function (error) {
                var reason = controller.signal.aborted ? String(controller.signal.reason) : 'network: ' + (error && error.name ? error.name : String(error));
                return { status: 0, text: reason };
            });
        }

        answer.then(function (result) {
            clearTimeout(timer);
            delete DevvitApiRequests[id];

            var size = lengthBytesUTF8(result.text) + 1;
            var pointer = _malloc(size);

            try {
                stringToUTF8(result.text, pointer, size);
                {{{ makeDynCall('viii', 'callback') }}}(id, result.status, pointer);
            } catch (error) {
                // The boundary of the page: a wasm that is dead at this point has nothing to say to.
            } finally {
                _free(pointer);
            }
        });
    },

    DevvitApiAbort: function (id) {
        var controller = DevvitApiRequests[id];

        if (controller)
            controller.abort('aborted');
    }
};

autoAddDeps(LibraryDevvitApi, '$DevvitApiRequests');
mergeInto(LibraryManager.library, LibraryDevvitApi);
