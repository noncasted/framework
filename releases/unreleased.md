# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

### 1. Adopt the shared CrazyGames adapters

Who: CrazyGames clients with their own profile, offline-mode, clipboard, ad pause, login reload, Brotli helper or browser stub.

Search: `git grep -nE 'CrazySDK\.(IsInitialized|User|Game)|IPlatformUser|IPlatformOfflineMode|IClipboardCopy|PlatformAdPause|PageReload|CrazyGamesBrotli|crazyGamesStubSource' -- client/Assets tools`

Do: use the profile, offline and clipboard contracts from `Global.Publisher` in `Internal.Publish` and remove local duplicates. Register the game's clipboard before the awaited `AddCrazyGames` call. Use the installer's profile and offline selection and remove any second SDK readiness check. To keep ad pause and login reload, explicitly register `PlatformAdPause` and `PlatformLogin` as `IScopeSetup`, plus `PageReload` as `IPageReload` for WebGL reloads. Remove any copied reload bridge so its native symbol appears only once. If applicable, use the editor-only `CrazyGamesBrotli.Recompress(output)` after a successful CrazyGames build and the shared `Tests~/WebGL/crazygames_sdk.mjs` in the browser stand. Keep game save fixtures, UI and session policy in the game. [CrazyGames setup and verification](../client/platforms/crazygames/CLAUDE.md).

Check the behaviour: delay SDK initialization past the timeout and verify the whole session keeps local saves, the neutral profile and offline adapters, and the game's default clipboard. Check the real SDK's account/data handover and multiplayer flows in Preview.

### 2. Update custom CrazyGames SDK implementations

Who: clients and tests with their own `ICrazyGamesSdk` implementation.

Search: `git grep -n 'ICrazyGamesSdk' -- 'client/Assets/*.cs'`

Do: implement `UniTask<PortalUser> GetUser()` and `bool IsOfflineMode { get; }`. Keep `GetUsername()` for login eligibility. The package uses the profile result for both name and avatar. A fake without an account can return a completed task with a null profile and report offline mode as false. [CrazyGames SDK facade](../client/platforms/crazygames/Runtime/CrazyGamesSdk.cs).
