// Test double for the CrazyGames HTML5 SDK used by the Unity WebGL bridge.
//
// The Unity bridge loads crazygames-sdk-v3.js and waits for its load event. The stub intercepts insertion of that
// script, sets window.CrazyGames.SDK and fires load without a network request. Launch data comes from the page URL:
//   cg_invite=<JSON object>  SDK.game.inviteParams (an invite link of the stub carries it), null without it
//   instantJoin=true         SDK.game.isInstantMultiplayer
// SDK calls are logged as "[CGStub] <call> <JSON>". All data belongs to the page and is seeded anew on reload.
// cgStubLogin(user) sets the current profile and notifies listeners; cgStubJoin(params) simulates an in-game join.

export const STUB_PREFIX = '[CGStub] ';
export const INVITE_PARAM = 'cg_invite';
export const SDK_URL = 'https://sdk.crazygames.com/';

// Runs in the page before any of its scripts (Page.addScriptToEvaluateOnNewDocument); `seed` is the Data module at the
// start (key -> string), the saves of the game included.
export function crazyGamesStub(seed, prefix, inviteParam, sdkUrl, {
    profile = null,
    accountAvailable = profile !== null,
    initDelayMs = 0,
    offline = false,
    adOutcome = 'unfilled',
    adDurationMs = 0,
    inviteExcludedParams = [],
} = {}) {
    const query = new URLSearchParams(location.search);
    const log = (call, value) => console.log(`${prefix}${call} ${JSON.stringify(value ?? null)}`);
    const data = new Map(Object.entries(seed));
    const joinListeners = [];
    const authListeners = [];
    const resolved = (value) => Promise.resolve(value);
    const invite = query.get(inviteParam);
    let currentUser = profile;

    const game = {
        inviteParams: invite === null ? null : JSON.parse(invite),
        isInstantMultiplayer: query.get('instantJoin') === 'true',
        isOfflineMode: offline,
        settings: { disableChat: false, muteAudio: false },
        quality: 'balanced',
        happytime: () => log('happytime'),
        gameplayStart: () => log('gameplayStart'),
        gameplayStop: () => log('gameplayStop'),
        reportGameCompletedPercentage: (percentage) => log('reportGameCompletedPercentage', percentage),
        inviteLink(params) {
            const url = new URL(location.href);
            for (const name of [inviteParam, 'instantJoin', ...inviteExcludedParams])
                url.searchParams.delete(name);
            url.searchParams.set(inviteParam, JSON.stringify(params));
            log('inviteLink', url.href);
            return url.href;
        },
        showInviteButton(params) {
            return game.inviteLink(params);
        },
        hideInviteButton: () => {},
        updateRoom: (params) => log('updateRoom', params),
        leftRoom: () => log('leftRoom'),
        setGameContext: () => {},
        clearGameContext: () => {},
        addJoinRoomListener: (listener) => joinListeners.push(listener),
        removeJoinRoomListener: (listener) => {
            const at = joinListeners.indexOf(listener);
            if (at >= 0)
                joinListeners.splice(at, 1);
        },
        addSettingsChangeListener: () => {},
        addQualityChangeListener: () => {},
    };

    const sdk = {
        environment: 'local',
        init() {
            log('init');
            return new Promise(resolve => {
                if (initDelayMs === null)
                    return;
                const complete = () => {
                    log('initResolved');
                    resolve();
                };
                if (initDelayMs === 0)
                    complete();
                else
                    setTimeout(complete, initDelayMs);
            });
        },
        game,
        ad: {
            hasAdblock: () => resolved(false),
            addAdblockPopupListener: () => {},
            requestAd(type, callbacks) {
                log('requestAd', type);
                setTimeout(() => {
                    if (adOutcome === 'finished') {
                        callbacks.adStarted();
                        setTimeout(() => callbacks.adFinished(), adDurationMs);
                    } else {
                        callbacks.adError({ code: adOutcome, message: 'simulated ad error' });
                    }
                }, 0);
                return resolved();
            },
        },
        banner: {
            requestOverlayBanners: (banners) => log('requestOverlayBanners', banners),
        },
        user: {
            isUserAccountAvailable: accountAvailable,
            systemInfo: { countryCode: 'US', locale: 'en-US', device: { type: 'desktop' }, os: { name: 'Linux', version: '' },
                browser: { name: 'Chrome', version: '' }, applicationType: 'web' },
            addAuthListener: (listener) => {
                authListeners.push(listener);
                log('addAuthListener');
            },
            removeAuthListener: (listener) => {
                const at = authListeners.indexOf(listener);
                if (at >= 0)
                    authListeners.splice(at, 1);
            },
            getUser: () => {
                log('getUser');
                return resolved(currentUser);
            },
            getUserToken: () => {
                log('getUserToken');
                return Promise.reject({ code: 'userNotAuthenticated', message: 'the stub does not issue tokens' });
            },
            showAuthPrompt: () => Promise.reject({ code: 'userCancelled', message: 'a guest' }),
            addScore: () => {},
            submitScore: (payload) => log('submitScore', payload),
        },
        data: {
            clear: () => data.clear(),
            getItem: (key) => {
                log('getItem', key);
                return data.get(key) ?? null;
            },
            removeItem: (key) => data.delete(key),
            setItem: (key, value) => {
                log('setItem', key);
                data.set(key, String(value));
            },
            syncUnityGameData: () => {},
        },
        analytics: { trackOrder: () => {} },
    };

    // The join room listener of the SDK while the game runs: the stand calls it by Runtime.evaluate.
    globalThis.cgStubJoin = (params) => joinListeners.forEach(listener => listener(params));

    globalThis.cgStubLogin = (user) => {
        currentUser = user;
        authListeners.forEach(listener => listener(user));
    };

    const append = Node.prototype.appendChild;
    Node.prototype.appendChild = function (node) {
        if (node instanceof HTMLScriptElement && node.src.startsWith(sdkUrl)) {
            globalThis.CrazyGames = { SDK: sdk };
            setTimeout(() => node.dispatchEvent(new Event('load')), 0);
            return node;
        }
        return append.call(this, node);
    };
}

// The source for Page.addScriptToEvaluateOnNewDocument.
export function crazyGamesStubSource(seed = {}, options = {}) {
    const args = [seed, STUB_PREFIX, INVITE_PARAM, SDK_URL, options].map(value => JSON.stringify(value)).join(', ');
    return `(${crazyGamesStub})(${args});`;
}

// The calls of the stub a page wrote (its console lines), in order: { call, value }.
export function stubCalls(lines) {
    return lines.flatMap(line => {
        const at = line.indexOf(STUB_PREFIX);
        if (at < 0)
            return [];
        const rest = line.slice(at + STUB_PREFIX.length);
        const space = rest.indexOf(' ');
        return [{ call: rest.slice(0, space), value: JSON.parse(rest.slice(space + 1)) }];
    });
}
