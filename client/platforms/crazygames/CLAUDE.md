# CrazyGames platform

## Install and configure

1. Use the existing package `com.noncasted.framework.platform.crazygames` and the framework fork of `com.crazygames.sdk` (5.39.0). Their local UPM paths from a game's `client/Packages/manifest.json` are `file:../../tools/framework/client/platforms/crazygames` and `file:../../tools/framework/client/packages/com.crazygames.sdk`. The platform depends on core, publish and itch. Resolve these to the same framework checkout.
2. Reference `Internal.Publish` for the neutral contracts and `Internal.Platforms.CrazyGames` for the installer. Both the CrazyGames runtime assembly and `CrazyGames.SDK` compile with `PLATFORM_CRAZYGAMES || UNITY_EDITOR`. Use the same guards at call sites and add `PLATFORM_CRAZYGAMES` to the CrazyGames WebGL profile. The game's `PlatformOptions` selects `PlatformType.CrazyGames` in the Editor and supplies `SdkInitTimeout`. Keep the define out of other player profiles.
3. Keep a project-owned `CrazyGamesSettings.asset` (type `CrazySettings`) in a `Resources` folder. The SDK reads it as `Resources/CrazyGamesSettings`. Configure Editor test users and ad simulation in this asset, and keep the SDK fork's importer settings and any deliberate domain allowlist. [SDK setup and local testing](https://docs.crazygames.com/sdk/intro/), [fork patches](../../packages/com.crazygames.sdk/FORK.md).
4. Enable the Data Module in the game's Developer Portal settings. Successful startup reads `crazygames_save_v1` from the SDK Data Module before the scope starts. Entries use the full save type names. Keep the existing key and type names when migrating an existing game. The framework caps the JSON at 1,000,000 UTF-8 bytes. [Data Module](https://docs.crazygames.com/sdk/data/).

## Compose the runtime scope

Register the game's default clipboard before calling the platform installer if any scope consumes `IClipboardCopy`. The successful CrazyGames branch supplies its clipboard, using the SDK's WebGL bridge inside the portal iframe. The default continues to serve the SDK timeout path and other platforms. Invoke clipboard copy from a user gesture.

```csharp
// Scope installer fragment. Add your IUpdater before opting into PlatformAdPause.
builder.Register<GameClipboard>().As<IClipboardCopy>();
#if PLATFORM_CRAZYGAMES || UNITY_EDITOR
await builder.AddCrazyGames(platformOptions);
#endif

// Opt into one or both policies in a scope with their dependencies registered.
builder.Register<PlatformAdPause>().As<IScopeSetup>();
builder.Register<PageReload>().As<IPageReload>();
builder.Register<PlatformLogin>().As<IScopeSetup>();
```

The example uses `Global.Publisher` and `Internal`, plus `Global.Publisher.CrazyGames` under the same compile guard as the installer. Supply the game's non-CrazyGames publisher on profiles where the installer is compiled out. If those profiles opt into these policies, provide `NoPlatformAds` as `IPlatformAds` and `PlatformUser` as `IPlatformUser` when the selected platform has no implementations of its own.

If the installer runs for another platform, it registers neutral services and leaves saves to that platform's installer. A CrazyGames timeout selects neutral services, the default clipboard, and itch/PlayerPrefs saves for the entire session, even if the SDK later reports success. Keep startup and its service selection inside `AddCrazyGames`. Its invite listener is the one conditional `IScopeSetup` group in the scope. Choose the opt-in policies during composition and register the ones you use independently of that group. [Scope and container rules](../../../.claude/docs/COMMON_CONTAINER.md).

### Profiles, offline mode and saves

- `IPlatformUser.GetName(lifetime)` and `GetAvatarUrl(lifetime)` share a lazy profile lookup. A guest has null fields. The game decides where to show the name, how to fetch and validate an avatar URL, and what to show when the image is unavailable. `ListenLogin` delivers live login events and removes the SDK listener when the supplied lifetime ends. [User SDK](https://docs.crazygames.com/sdk/user/).
- Offer `IPlatformLogin.Prompt(lifetime)` from a user gesture when `IsOffered(lifetime)` returns true. The optional `PlatformLogin` service subscribes to `IPlatformUser` and calls `IPageReload` on login. The included bridge reloads the WebGL frame. Use a game-specific `IPageReload` or login handler if the game rebuilds account-bound state itself. On successful sign-in, the portal switches the Data Module to the account's existing data or carries guest data into a new account. Reloading abandons the in-memory guest save cache and reads the selected namespace on startup. [Account integration](https://docs.crazygames.com/requirements/account-integration/), [Data Module guest behavior](https://docs.crazygames.com/sdk/data/#guest-user-behaviour).
- `IPlatformOfflineMode.IsOffline` exposes the CrazyGames app's offline flag. Use it when deciding which features of the game need internet access. `NoPlatformOfflineMode` reports false for the neutral platform path. [Game SDK offline mode](https://docs.crazygames.com/sdk/game/#offline-mode).
- `IPlatformAuth` can request a portal token for an authenticated player. A game which adopts portal accounts must verify the token using the portal's public keys on its backend, check the token's game ID, and define account binding. Neon Dodge uses its existing guest-only session endpoint, including when a portal player is signed in. [User token verification](https://docs.crazygames.com/sdk/user/#verify-the-token).

Custom implementations and fakes of `ICrazyGamesSdk` must supply `UniTask<PortalUser> GetUser()` and `bool IsOfflineMode { get; }`. Return null from the profile lookup for guests. `GetUsername()` remains available for login eligibility and the framework bridge projects it from `GetUser()`.

### Ads, banners and game events

- Use `IPlatformAds` for one midgame or rewarded request at a time. Offer rewarded placements only when `IsRewardedAvailable` is true and pay rewards only when the result is `Granted`. The optional `PlatformAdPause` translates `IsPlaying` into a counted `IUpdater` pause. Ending the ad or disposing the scope releases that pause. The SDK's `Time.timeScale` pause does not stop the framework updater by itself. Ad placements and reward amounts belong to the game. [Video ads](https://docs.crazygames.com/sdk/video-ads/).
- Use `IPlatformBanners` only when `IsAvailable` is true. Give `Show` the screen lifetime, banner size and normalized center in the game frame, with Y increasing upwards. The adapter sends the current overlay set and clears it when the last lifetime ends. A new placement ends the old banner and shows a new one. Reserve space in the game's UI, using `FrameWidth` for scaling, and keep the two-banner limit. [Banner SDK and placement limits](https://docs.crazygames.com/sdk/banners/).
- Report the playable interval with `IPlatformMoments.Play(lifetime)`. Ending its lifetime stops gameplay reporting, and overlapping plays are counted. The first `gameplayStart` marks the Unity load-to-play time. Report `HappyTime` only for deliberate game events, and pass an integer percentage from 0 to 100 to `ReportCompleted`. [Game SDK](https://docs.crazygames.com/sdk/game/).
- For games enrolled in the portal's leaderboard feature, set `PlatformOptions.CrazyGamesLeaderboardKey` to the Base64 encryption key for that game (32 decoded bytes). Use `IPlatformLeaderboard.Submit(long)` with a game-defined score. With an empty key the installer supplies `NoPlatformLeaderboard`. [Leaderboards SDK](https://docs.crazygames.com/sdk/leaderboards-client/).

### Multiplayer

Use `IPlatformInvites` to transport the game's lobby code. For `InviteKind.Link`, call `MakeInviteLink(code)` and copy the returned URL with `IClipboardCopy`. The platform carries the code in `room`. Launch links and live join callbacks both update `JoinRequest`. Handle it in the game's routing flow, then call `ConsumeJoinRequest()`. Missing or empty `room` input is ignored with a warning. A non-empty code still needs the game's validation and a join-failure UI.

While the local player is in a lobby, call `ShowInLobby(lifetime, code, isJoinable)`. The adapter publishes the code as room ID and updates the joinable flag as it changes. Ending the active room lifetime leaves the platform room. A superseded room lifetime cannot update or leave its replacement. Handle `IsInstantMultiplayer` by opening a new private room with the game's default settings when directed by the platform. Lobby membership, match transitions, spectators and UI stay in the game. [Game SDK multiplayer methods](https://docs.crazygames.com/sdk/game/#multiplayer-features), [multiplayer requirements](https://docs.crazygames.com/requirements/multiplayer/).

## Build and host

- Keep build profiles, server URLs, stripping settings and deployment in the game. Build compressed WebGL output and validate the player with the actual shipping profile. The portal can load the Unity player in its own page, so verify boot and input without the game's `index.html`, injected shell, or custom template globals. Keep game file references relative. The vendor custom build is a separate build path with different output layouts. [Technical requirements](https://docs.crazygames.com/requirements/technical/), [Unity custom build](https://docs.crazygames.com/resources/unity-custom-build/).
- If using standard Unity `.br` output, the game's editor builder can reference `Internal.Platforms.CrazyGames.Editor` and call `CrazyGamesBrotli.Recompress(output)` after a successful CrazyGames build and after Unity stripping has finished. The helper requires one `*.wasm.br`, one `*.data.br` and one `*.framework.js.br` under `output/Build`. Put a `brotli` executable with the `-C` option for the Base64 metadata comment on the build machine's `PATH`. The helper retains Unity's Brotli marker, verifies decoded bytes before replacing smaller outputs and removes its scratch directory. Keep it as an explicit CrazyGames postprocessing step. It expects the standard layout described above.
- When hosting a compressed build for local verification, serve the correct MIME types and `Content-Encoding: br`. In a portal-owned page, use the actual canvas viewport and effective render DPR. The framework `resolution` module's portal path uses `isOwnPage: false`, with adaptive scale applied through Unity's module. Verify mobile orientation, safe area, touch, and rendering under the portal's real layout. [WebGL troubleshooting](../../../.claude/docs/WEBGL_TROUBLESHOOTING.md), [client modules](../../../.claude/docs/CLIENT_MODULES.md).
- For an external backend, allow the actual game frame origins in HTTP CORS and in the WebSocket origin check. Framework backends use `Cors:AllowedOrigins`. Avatar download hosts also need to permit the frame origin when an image is loaded through a CORS-restricted API. Verify both Preview and live hosting origins for the game. [WebGL hosting and origin checks](../../../.claude/docs/WEBGL_TROUBLESHOOTING.md#b12-the-server-of-the-build).
- Stage builds separately from uploading. Games using the framework deploy script can configure the CrazyGames target with `"upload": false` to keep the checked build locally and upload it from the Developer Portal. [Developer Portal and Preview](https://docs.crazygames.com/).

## Verify locally

Enable the package's EditMode tests with the game manifest's `testables` or use the framework's Unity test project. Run `Internal.Platforms.CrazyGames.Tests` and `Internal.Publish.Tests`. Build the game's CrazyGames player and all of its other profiles so editor-only branches, neutral fallbacks and generated DI are checked in their respective configurations. On non-CrazyGames builds, verify the CrazyGames SDK is absent from the player.

Use [the browser SDK fixture](Tests~/WebGL/crazygames_sdk.mjs) in a browser harness. Register the source with CDP `Page.addScriptToEvaluateOnNewDocument` before navigating. `crazyGamesStubSource(seed, options)` intercepts the SDK script load and simulates initialization. Use `stubCalls(consoleLines)` to read the recorded SDK calls. The game supplies its own save seed and assertions.

| Scenario | Fixture input |
| --- | --- |
| Initialization | `initDelayMs: 0` for immediate completion, a delay past the configured timeout for a late reply, or `null` for a pending init. Assert late completion leaves the same local save and service path. |
| Profile and offline | Pass `profile: null` for a guest and a profile containing `username` and `profilePictureUrl` for a signed-in user. `accountAvailable` can be set independently. Invoke `cgStubLogin(user)` to exercise the auth listener. Set `offline: true` to exercise the offline adapter. |
| Saves | Seed key-to-string Data Module entries. Observe reads and writes in console calls. State is page-local and the seed is applied again on reload. |
| Ads and banners | Set `adOutcome: 'finished'` and `adDurationMs` for a playing ad, or supply an error code such as `'unfilled'`. Observe overlay set creation, replacement and teardown. |
| Invites | Launch with `cg_invite` set to a URL-encoded JSON object, call `cgStubJoin(params)` for a live join, or launch with `instantJoin=true`. `inviteExcludedParams` removes game-specific query parameters when creating a link. |

## Verify in CrazyGames Preview

Upload the exact release candidate to Preview and check its version. Exercise the portal's own frame and supported browsers and devices. Use two independent browser profiles for real invite links, live friends-drawer joins, room state and Instant Multiplayer. For downloaded play, also test the offline flag on a supported CrazyGames app. [Preview](https://docs.crazygames.com/), [multiplayer requirements](https://docs.crazygames.com/requirements/multiplayer/), [app offline mode](https://docs.crazygames.com/resources/crazygames-app/#offline-mode).

With the Data Module enabled, verify guest-to-account handover, reload, a returning account's saved progress, real profile names and avatar URLs, and sign-out. Enable the portal's test ads and verify completed or unavailable midgame and rewarded ads, banner rendering and placement, and SDK event detection in the report. Check clipboard permissions and optional leaderboard events in the portal. [Data Module](https://docs.crazygames.com/sdk/data/), [User SDK](https://docs.crazygames.com/sdk/user/), [advertising requirements](https://docs.crazygames.com/requirements/ads/).
