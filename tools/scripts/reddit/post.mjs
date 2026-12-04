// A part of reddit-check.mjs, not a command of its own.
import { PROFILE } from './cdp.mjs';
import { host } from './record.mjs';

const sleep = (ms) => new Promise(r => setTimeout(r, ms));

// The playtest url opens the subreddit: the newest post is the one of the app (the playtest creates it on install).
// Only a post of the subreddit of the page: the page also links posts of other games (the drawer of featured games).
export async function openNewestPost(page) {
    const { result } = await page.send('Runtime.evaluate', {
        expression: `(() => { const sub = location.pathname.match(/^\\/r\\/[^/]+/)?.[0] ?? ''; const a = [...document.querySelectorAll('a[href*="' + sub + '/comments/"]')][0]; return a ? a.href : null; })()`,
        returnByValue: true,
    });
    return result.value;
}

export function isReddit(url) {
    return /(^|\.)reddit\.com$/.test(host(url));
}

export async function loggedIn(page) {
    const { result } = await page.send('Runtime.evaluate', {
        expression: `!!document.querySelector('[data-testid="user-drawer-button"], #expand-user-drawer-button, faceplate-tracker[noun="user_menu"], button[aria-label*="profile" i]') && !document.querySelector('a[href*="/login"]')`,
        returnByValue: true,
    });
    return result.value;
}

// A cold start: the HTTP cache of the browser and the storage of the webviews (UnityCache in IndexedDB, the Cache API)
// are cleared after the splash loaded and before the click, so the game downloads everything. The storage of a frame is
// partitioned by the top-level site (Storage.clearDataForOrigin fails on it): each frame clears its own.
export async function clearCaches(browser, state) {
    await browser.send('Network.clearBrowserCache', {}, [...state.sessions.keys()][0]);
    const cleared = [];
    for (const [sessionId, s] of state.sessions) {
        if (s.kind !== 'iframe') continue;
        let result;
        try {
            ({ result } = await browser.send('Runtime.evaluate', {
            expression: `(async () => {
                const dbs = indexedDB.databases ? await indexedDB.databases() : [];
                await Promise.all(dbs.map(d => new Promise(r => { const q = indexedDB.deleteDatabase(d.name); q.onsuccess = q.onerror = q.onblocked = r; })));
                const keys = self.caches ? await caches.keys() : [];
                await Promise.all(keys.map(k => caches.delete(k)));
                return dbs.length + ' databases, ' + keys.length + ' caches';
            })()`,
            awaitPromise: true,
            returnByValue: true,
            }, sessionId));
        } catch { continue; } // a frame that went away while the list was walked
        cleared.push(`${host(s.url)}: ${result.value}`);
    }
    console.log(`cold: browser cache cleared; ${cleared.join('; ') || 'no webview frame'}`);
}

// The subreddit of the playtest, then its newest post (with the playtest parameter kept). A url outside Reddit (the local
// stand-in, stand.mjs) is the post itself.
export async function openPost(page, options) {
    await page.send('Page.navigate', { url: options.url });
    if (!isReddit(options.url)) {
        await sleep(2000);
        return;
    }
    await sleep(8000);

    if (!(await loggedIn(page)))
        console.log(`warning: the page shows no logged-in user; run "reddit-check.mjs login" once (profile ${PROFILE})`);

    const post = await openNewestPost(page);
    if (post) {
        console.log(`post: ${post}`);
        const url = new URL(post);
        url.searchParams.set('playtest', new URL(options.url).searchParams.get('playtest') ?? '');
        await page.send('Page.navigate', { url: url.toString() });
        await sleep(8000);
    } else {
        console.log('post: none found on the subreddit page, looking for the splash right here');
    }
}
