var LibraryRedditPage = {
    // The toast of the page; a page without it (or without Devvit) only logs the text.
    $redditPageToast: function (text) {
        try {
            var toast = globalThis.devvitToast;

            if (!toast)
                throw new Error('devvitToast is missing on the page');
            toast(text);
        } catch (error) {
            console.warn('[RedditPage] the toast "' + text + '" failed: ' + (error && error.message ? error.message : String(error)));
        }
    },

    RedditPageShare__deps: ['$redditPageToast'],
    // showShareSheet of the page (globalThis.devvitShare(title, text, data): Promise<void>, the kit, Devvit~/src/client/bridge.ts).
    RedditPageShare: function (title, text, data) {
        var share = globalThis.devvitShare;
        var titleValue = UTF8ToString(title);
        var textValue = UTF8ToString(text);
        var dataValue = UTF8ToString(data);
        var shared = share
            ? Promise.resolve().then(function () { return share(titleValue, textValue, dataValue); })
            : Promise.reject(new Error('devvitShare is missing on the page'));

        shared.catch(function (error) {
            console.warn('[RedditPage] the share failed: ' + (error && error.message ? error.message : String(error)));
            redditPageToast('Could not share. Try again later');
        });
    },

    // showToast of the page (globalThis.devvitToast(text): void).
    RedditPageToast__deps: ['$redditPageToast'],
    RedditPageToast: function (text) {
        redditPageToast(UTF8ToString(text));
    },

    // showLoginPrompt of the page (globalThis.devvitLogin(): void).
    RedditPageLogin: function () {
        var login = globalThis.devvitLogin;

        try {
            if (!login)
                throw new Error('devvitLogin is missing on the page');
            login();
        } catch (error) {
            console.warn('[RedditPage] the login prompt failed: ' + (error && error.message ? error.message : String(error)));
        }
    },

    // navigateTo of the page (globalThis.devvitOpenUrl(url): void).
    RedditPageOpenUrl: function (url) {
        var open = globalThis.devvitOpenUrl;
        var value = UTF8ToString(url);

        try {
            if (!open)
                throw new Error('devvitOpenUrl is missing on the page');
            open(value);
        } catch (error) {
            console.warn('[RedditPage] opening ' + value + ' failed: ' + (error && error.message ? error.message : String(error)));
        }
    },

    // The form that confirms the comment of a result (globalThis.devvitConfirmComment(text): Promise<boolean>). The callback
    // gets the id and 1 for an accepted form, 0 for a cancel or a failure, exactly once.
    RedditPageConfirm: function (id, text, callback) {
        var confirm = globalThis.devvitConfirmComment;
        var value = UTF8ToString(text);
        var asked = confirm
            ? Promise.resolve().then(function () { return confirm(value); })
            : Promise.reject(new Error('devvitConfirmComment is missing on the page'));

        asked.catch(function (error) {
            console.warn('[RedditPage] the form failed: ' + (error && error.message ? error.message : String(error)));
            return false;
        }).then(function (accepted) {
            try {
                {{{ makeDynCall('vii', 'callback') }}}(id, accepted ? 1 : 0);
            } catch (error) {
                // The boundary of the page: a wasm that is dead at this point has nothing to say to.
            }
        });
    }
};

mergeInto(LibraryManager.library, LibraryRedditPage);
