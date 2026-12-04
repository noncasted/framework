# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

### The platform Reddit (Devvit Web)
Who: client, a game published on Reddit (neon-dodge); the others nothing: `PlatformType.Reddit = 160` and the `PLATFORM_REDDIT` define are new, nothing
else changes without that define.
Search: `git grep -nE 'platform\.reddit|PLATFORM_REDDIT|AddReddit' -- client/Packages/manifest.json 'client/Assets/*.cs' 'client/Assets/*.asset'`
Do: add `"com.noncasted.framework.platform.reddit": "file:../../tools/framework/client/platforms/reddit"` to `client/Packages/manifest.json`, a build profile
`reddit` with the define `PLATFORM_REDDIT` (WebGL, GZip + the decompression fallback), the profile -> `PlatformType.Reddit` in the build step of the game that maps
the profiles; reference `Internal.Platforms.Reddit` from the assembly of the publisher and call `await builder.AddReddit(platformOptions)` under
`#if PLATFORM_REDDIT || UNITY_EDITOR` in an arm of its own (it registers the saves, moments, login, auth, ads, banners, invites and leaderboard itself;
`client/platforms/reddit/CLAUDE.md`). In a `PLATFORM_REDDIT` player `BackendOptions.Url` is `""`: the meta requests go to the Devvit server of the app,
which must answer the paths the game uses; there are no sockets on Reddit.

### The Devvit kit and the Reddit tools
Who: a game published on Reddit (neon-dodge); the others nothing.
Search: `git grep -n 'devvit-kit\|devvit-pack' -- tools/devvit tools/scripts`
Do: the Devvit app of the game (`tools/devvit`) starts as a copy of `client/platforms/reddit/Devvit~/app-template` and depends on
`"@noncasted/devvit-kit": "file:../framework/client/platforms/reddit/Devvit~"`; its server mounts `platformRoutes(devvitDeps)` at `/api/platform`,
its page calls `runPage(...)` (`client/platforms/reddit/CLAUDE.md` § Devvit kit). The WebGL build goes into the app by
`tools/framework/tools/scripts/reddit/devvit-pack.sh <build dir> tools/devvit`; `reddit-check.mjs --app tools/devvit` checks a playtest.
