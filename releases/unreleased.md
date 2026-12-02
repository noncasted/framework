# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

### `AddResolution(isOwnPage)`: a build in the page of a portal

Who: client, every game that calls `AddResolution()` (neon-dodge).
Why: CrazyGames does not serve the `index.html` of the build: it loads `Build/*.loader.js` into a page of its own, so
`render-resolution.js` (inlined into `index.html` by `RenderResolutionInjection`) is not there and
`WebRenderResolution.jslib` threw `render-resolution.js is not in the page` at the start. `AddResolution` takes
`bool isOwnPage`: true -> `WebRenderPixelRatio` as before (the page script must be there, it still throws without it);
false -> `NoRenderPixelRatio`: the engine keeps the pixel ratio of the browser, the setting changes nothing.

Search: `git grep -n 'AddResolution()' -- 'client/Assets/*.cs'`

Do:
- `builder.AddResolution()` -> `builder.AddResolution(isOwnPage: <the build runs in its own index.html>)`; false for a
  build a portal hosts in its own page (neon-dodge: `platform != PlatformType.CrazyGames`).
- Any other jslib of the game that reads a global of the template (`window.loadingScreen` of the cover, ...) has a
  variant for such a build too: the page of the portal has none of the template.

Check: the build of the portal boots on a page with only the Unity loader (neon-dodge: `tools/p2p/run.mjs --scenario
cg-bare`), the web build keeps its resolution setting.

### `IPlatformMoments.ReportCompleted`, `IPlatformLeaderboard`; CrazyGames completion, leaderboard and auth listener

Who: client, every game that implements `IPlatformMoments` (a fake of its tests included) or calls `AddCrazyGames`
(neon-dodge); a game whose scope injects the new `IPlatformLeaderboard`.
Why: the QA checklist of the CrazyGames Developer Portal (task `crazygames_coop` of neon-dodge): game completion, the
leaderboard score and the auth listener. `publish` has two new concepts any platform may have:

- `IPlatformMoments.ReportCompleted(int percentage)`: how much of the game the player has completed, 0..100 (out of the
  range throws); `PlatformCompletion.Of(done, total)` rounds down. CrazyGames -> `reportGameCompletedPercentage`,
  `NoPlatformMoments` checks the range only.
- `IPlatformLeaderboard.Submit(long score)` with `NoPlatformLeaderboard`. `AddCrazyGames` registers it in every case:
  `CrazyGamesLeaderboard` (the score encrypted by `CrazyGamesScoreCipher` + the plain value -> `submitScore`) when the SDK
  has initialised and the new `PlatformOptions.CrazyGamesLeaderboardKey` (core, the OptionsContainer asset) is set, else
  `NoPlatformLeaderboard`. A key that is not 32 bytes of base64 throws while the scope is built.
- `ICrazyGamesSdk`: `ReportGameCompletedPercentage`, `SubmitScore(encrypted, score)`, `AddAuthListener` /
  `RemoveAuthListener` (a login while the game runs; a logout reloads the page by itself).

Search: `git grep -nE ': IPlatformMoments|: ICrazyGamesSdk|AddCrazyGames|NoPlatformInvites' -- 'client/Assets/*.cs'`

Do:
- An own `IPlatformMoments` implements `ReportCompleted` (a fake records it).
- Register `NoPlatformLeaderboard` as `IPlatformLeaderboard` next to `NoPlatformInvites` in the arm without
  `AddCrazyGames` when a scope injects it (neon-dodge: the `#else` arm of `AddPublisher`).
- A game on CrazyGames with a leaderboard sets `CrazyGamesLeaderboardKey` in its OptionsContainer to the Encryption Key of
  the Leaderboard settings of the portal; a game with the Data module reacts to a login (`AddAuthListener` through its
  user service): its services hold the guest saves (neon-dodge reloads the page).

Check: the client compiles; on CrazyGames the preview of the portal logs `reportGameCompletedPercentage` at the start and
`submitScore` after a result.

### Event sources: a subscription whose lifetime ends during a pass is skipped

Who: client and backend, every game (behaviour of `common/Reactive/Events`: `EventSource*`, `ViewableDelegate*`,
`LifetimedValue<T>` / `ViewableProperty<T>` and everything built on them).
Why: a handler that ends the lifetime of a later subscription of the same source during the same pass (a run ended
inside the event that ends it) used to have that later handler still called once, with its lifetime already over
(neon-dodge: `[SpriteText] ... set while not shown` at the squad result). Now the rest of the pass skips a subscription
removed during it; a subscription added during a pass is still first called by the next pass, as before.

Search: `git grep -nE 'DuringInvoke|DuringPass|after (its|the) lifetime' -- '*Tests*'` (tests that pinned the old
call-after-end), then the handlers that terminate a lifetime inside a handler of the same source:
`git grep -nE '(Advise|View|ViewTrue|AdviseTrue|ViewNotNull)\(.*Terminate\(\)' -- 'client/Assets/*.cs' 'backend/*.cs'`.

Do:
- A test that counted one more call of a handler whose lifetime ended earlier in the same pass expects no call.
- Code that relied on that last call (a final value delivered to a subscription its sibling had just ended) takes the
  value before ending the lifetime, or subscribes on a lifetime that outlives the pass.

Check: the tests of the game pass (pixel-swarm, mines-leader, peace-data-reborn, gamejam-autobattler: no test named after
the old behaviour by the search above at their HEAD of 2026-12-03).
