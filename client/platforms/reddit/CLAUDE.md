# Platform reddit

A game on Reddit runs as a Devvit Web app: an interactive post whose web view loads the WebGL build from the CDN of
Reddit and talks only to the Devvit server of the app (TypeScript, Redis). Package
`com.noncasted.framework.platform.reddit`, namespace `Global.Publisher.Reddit`, assembly `Internal.Platforms.Reddit`
(compiled for `PLATFORM_REDDIT` and the editor only, so the game calls it under `#if PLATFORM_REDDIT || UNITY_EDITOR`).

## Unity side

- `await builder.AddReddit(PlatformOptions)` holds the whole choice of the publisher. On `PlatformType.Reddit`: the
  Devvit server (`IDevvitApi`: `WebDevvitApi` over `fetch` of the page in a WebGL player, `EditorDevvitApi` with the
  platform routes in memory and the user `editor` in the editor), the page (`IRedditPage`: share sheet, login prompt,
  toast, the confirm form of a comment, navigateTo), `RedditUser` read once while the scope is built (`GET
  /api/platform/user`; no answer or server refusal = logged out), the saves (`RedditSaves` on the server for a logged in user, one JSON of
  at most `RedditSaves.LimitBytes` = 256 KB, a bigger save throws; the saves of itch, PlayerPrefs of the page, for a
  logged out viewer), `RedditMoments` (`Loaded` -> Journeys App.Ready once; nothing else), `RedditLogin` (offered to a
  logged out viewer, the prompt reloads the page after a login, so `Prompt` returns false), `GuestPlatformAuth` (the
  server knows the user from its context, the client has no credential) and the `NoPlatform` ads, banners, invites and
  leaderboard. Any other platform: the `NoPlatform` set, the saves are the game's.
- `BackendOptions.Url` is `""` in a `PLATFORM_REDDIT` player: the meta requests of the game go same-origin to the Devvit
  server, which answers the paths the game needs. There are no sockets (`WebSocketFactory` has no Reddit arm): the game
  runs without multiplayer there.
- `DevvitApiException`: status 0 = no answer (network, timeout, abort), else the status and the body; `Refusal` maps the
  statuses the client may cause (400, 401, 404, 409, 422, 429, 5xx) to `DevvitRefusal`, any other is a broken contract.
- The page side of the jslibs is the kit (`Devvit~/src/client`): `globalThis.devvitTakeEarly` (requests started at
  PLAY), `devvitShare`, `devvitLogin`, `devvitToast`, `devvitOpenUrl`, `devvitConfirmComment`.
- Tests: `Internal.Platforms.Reddit.Tests` (EditMode) over `EditorDevvitApi` + `EditorPlatformRoutes`.

## Routes of the kit (`/api/platform/*`)

`GET user` -> `{ loggedIn, name }`; `GET saves` -> `{ json }` (`""` for none, 401 logged out); `POST saves { json }` ->
`{ ok }` (413 above 256 KB; an empty `json` clears the save, used after a broken one); `POST journeys/app-ready`;
`GET social` -> `{ loggedIn, subscribed }`; `POST subscribe {}`.

## Facts of the platform

- CSP of the web view: `script-src 'self' webview.devvit.net webview-dev.devvit.net 'wasm-unsafe-eval'` (no `blob:`
  scripts: the loader of Unity is patched; `blob:` is allowed in `connect-src`, `data:` is not). The client reaches only
  its own Devvit server; the server reaches only allowlisted domains (an approval by Reddit, slow and uncertain), so
  the Devvit server with Redis is the backend of the build.
- The CDN serves `.js` gzipped, `.unityweb` as `application/gzip` without a content encoding, no brotli, Range works:
  build with GZip + the decompression fallback, the wasm is streamed through `DecompressionStream`.
- The inline view must fit 620x512 and phones; a vertical swipe over the game must scroll the post outside a run.
  Expanded mode is the fallback for a game that needs the whole screen.
- `npm run dev` / `devvit playtest` does not see changes of `public/` until restarted. Crunch textures do not decode on
  7000.0.0a10.
- Reddity features: Journeys (App.Ready, Start, End, Interaction), comments posted as the user after a confirm form,
  user flair, subscribe to the subreddit; a logged out viewer of the feed sees the post too (no user id, no saves).
- Accounts: the Devvit CLI is logged in per machine (`~/.devvit/token`); a playtest needs a subreddit the developer
  moderates.

## Devvit kit (`Devvit~`, npm package `@noncasted/devvit-kit`)

The generic web part of a Devvit app of a game: TypeScript sources without a build step (the vite of the game bundles
them; `~` hides the folder from Unity). A game depends on it by `"@noncasted/devvit-kit":
"file:../framework/client/platforms/reddit/Devvit~"` in the `package.json` of its app (`tools/devvit`) and copies
`app-template/` once (`devvit.json`, `vite.config.ts`, `src/client/{index.html,script.ts}`, `src/server/index.ts`). The app keeps
`preserveSymlinks: true` in its vite config (the template) and in its tsconfig: the imports of the kit (hono, `@devvit/web`) then
resolve from the `node_modules` of the app, not from those of `Devvit~` (two copies, two `context` of Devvit, two `Hono` types).
When `Devvit~` has its own `node_modules` (after `npm ci` here) the symlink alone is not enough: the app also lists
`resolve.dedupe: ['@devvit/web', '@devvit/server', '@devvit/redis', '@devvit/reddit', 'hono']`, and its `package.json` pins
`overrides: { "@devvit/server": "<the version of @devvit/web>" }` (`@devvit/analytics` hoists a newer one): mixed copies lose
the context of the request on Devvit (`No context found` in a trigger), while a local run still works. Node
>= 22 (24 in `engines`); `npm ci && npm test && npx tsc --build && npm run lint` here, the stage `devvit` of `test-all.sh`.

- `@noncasted/devvit-kit/client`: `runPage({ companyName, productName, productVersion, pixelRatio: { min, max },
  earlyRequests, load: 'play' | 'now', phoneEntry? })` is the whole page: the poster controller over the ids `#game-poster`,
  `#poster-progress`, `#game-progress`, `#poster-play`, `#game-error` (the look is the game's), `window.loadingScreen`
  (`hide`, `showInstantly`, `fail`) and `window.loadingStatus.startFailed` (the cover the startup of the game drives), the
  bridge (`globalThis.devvit{Share,ShareData,Login,Toast,OpenUrl,ConfirmComment}`, the page side of `RedditPage.jslib`),
  `devvitTakeEarly` (the requests of `earlyRequests` sent at PLAY, taken by `DevvitApi.jslib`), the optional
  `devvitStartupStage(content | meta | ready)` of a game that reports its stages, the wasm streamed through
  `DecompressionStream` + `instantiateWasm`, the prefetch of the build 3 s after the load, Unity on PLAY. With `phoneEntry` the
  PLAY of a phone (`playTarget.ts`: `context.client` of the Reddit apps, a mobile user agent, iPadOS) opens that entrypoint
  in the expanded view instead (the same page, `load: 'now'` when `getWebViewMode()` is `expanded`), while a computer runs
  the game in the post: the expanded modal of a desktop opens in the "Mobile" frame of the size menu of Reddit by default,
  and no API picks its size (`requestExpandedMode` takes a title only, `@devvit/web` 0.15).
- `runSplash({ gameEntry })` (`splash.ts`): the light page of the inline view (the poster and PLAY over `#poster-play`,
  `#game-error`, no Unity, the build prefetched 3 s after the load) whose PLAY calls `requestExpandedMode(event,
  gameEntry)`: the game is a second entrypoint of `devvit.json` whose page runs `runPage({ load: 'now' })`. The expanded
  view is the whole screen on a phone and a modal on a desktop (about 725x545 at 1600x1000: the height of a modal is capped
  at 512 by the schema); the frames of Reddit allow no Fullscreen API (`allow="clipboard-write; web-share"`). A game whose
  inline view must stay light on a computer too uses it; for the whole phone screen alone `phoneEntry` is enough.
- `@noncasted/devvit-kit/server`: `platformRoutes(devvitDeps)` mounted at `/api/platform` (the routes above); `PlatformDeps`
  (store, user of the request, clock, users, Journeys, social) with `devvitDeps` the real one, a game extends the type with
  its own; the core (`Store` / `redisStore`, `transactRetry`, `HttpError` + `errorResponse`, strict JSON readers, `hash32`,
  `utcDay`, `gameDays(launchDate)`, profiles `u:{userId}` written by `GET user`, `rememberJourney` / `lastJourney`); the
  daily kit: `submitBest` / `standing` / `top` / `boardSummary` of the board `daily:{yyyymmdd}` (an integer score, higher
  is better, kept 30 days; no ZADD GT in Devvit: a read then a write), `ensureDailyPost(deps, texts)` (one post per UTC
  day with a lock, the texts of the game made only when the post is made), `ensureSticky`, the streak `streak:{userId}`
  (`recordStreakDay`, `loadStreak`), `refreshFlair(deps, userId, text, style)` (written when the text changes).
- `@noncasted/devvit-kit/testing`: `MemoryStore`, `TestDeps` (a user, a clock, the Journeys and Reddit as logs; a game
  extends it), `TestApp(deps, mount)` with the platform routes and the routes of the game.
- Keys of the kit in Redis: `save:`, `social:`, `journey:`, `u:`, `daily:`, `daily:post:`, `post:{id}:sticky`, `streak:`,
  `flair:`; a game keeps its own keys apart from them.

## Tools (`tools/scripts/reddit` of the framework)

- `devvit-pack.sh <WebGL build dir> <devvit app dir>`: `Build/*` -> `public/Build/Game.*` (the blob URL of the loader
  replaced by `Build/Game.framework.js`, exactly one or it fails; data and framework unpacked, `Game.data.txt`; the wasm
  kept gzip), `StreamingAssets` -> `public/StreamingAssets`. Tested by `tests/devvit-pack-test.sh` (stage `reddit-pack`).
- `stand.mjs --app <dir> [--user <name> | --logged-out] [--time <ISO>] [--port 7480] [--forms submit|cancel] [--height 512]`:
  a local stand-in of Reddit, no account or playtest. The post `http://localhost:<port>/` (a page that scrolls, the frame
  620 px wide at most and `--height` high, the whole width on a phone; it answers the effects of `@devvit/web/client`: a
  form submitted or canceled, a toast, the login prompt, navigation, a share shown and logged as `stand: ...`); the
  webview `http://127.0.0.1:<port + 1>/` (another site: an out-of-process frame) serves `<app>/dist/client` with the
  headers of the CDN of Reddit (`static.mjs`: gzip text, `.unityweb` as `application/gzip`, Range, Content-Length, ETag)
  and its CSP, plus the global `devvit` of the webview; `/api/*`, `/internal/*` go to the default export of
  `--module` (default `src/server/stand.ts` of the app, loaded by the vite of the app): `({ user, time }) => { fetch,
  logs? }`, the real routes of the app over the kit's `TestApp` and test deps in memory (`TestApp.fetch`). Every call is
  printed with its status and the new Journeys / Reddit lines. `reddit-check check --url http://localhost:7480/` and
  `drive.mjs --url ...` (`--mobile --size 844x390` for a phone in landscape, `--dpr 1` for its touch commands: at a
  DPR above 1 Chromium misplaces the touches of the frame) take it; a url outside Reddit is opened as the post itself in
  a fresh profile.
- `reddit-check.mjs login | check | lighthouse | lighthouse-local` and `drive.mjs`: headless Chromium on a persistent
  Reddit profile (`~/.local/share/reddit-check/profile`) against the playtest of `--app <dir>` (its `devvit.json`:
  `name`, `dev.subreddit`) or `--url`; without arguments they print the usage and exit 2. `--timing --ready <text>` waits for
  the log line of the game that starts with the text (Info lines are cut in a release build);
  `--timing --ready-request <part of a url>` waits for the first request whose url contains it instead, e.g.
  `/api/platform/journeys/app-ready` that `RedditMoments` posts once on Loaded.
