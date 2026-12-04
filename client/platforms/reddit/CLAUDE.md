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
  /api/platform/user`; no answer = logged out), the saves (`RedditSaves` on the server for a logged in user, one JSON of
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
