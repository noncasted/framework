# Modules

Assemblies `Internal.<Module>`, namespaces `Global.<Module>` (the global scope of the game registers
them). Each has an `Add*` extension of `IScopeBuilder`; prefabs and options come as arguments (the project owns
the assets and its generated `GlobalPrefabs` / `GlobalAssets`), so the project's global `Construct` calls them:

- `animations` (`Internal.Animations`, namespace `Internal`, no `Add*`): sprite animations of entities on the
  updater (`ForwardSpriteAnimation`, `RegisterSpriteForwardAnimation`), the
  `SpriteAnimationRenderer` component. `ISpriteAnimationData` stays in core (the sprite catalogue returns it).
  A long frame skips whole rounds in constant time. A cancellation handler may start a replacement play immediately.
- `backend` (`AddBackend`): HTTP get / post / media.
- `cameras` (`AddCamera(GlobalCamera prefab)`): camera of the global scope, `ICurrentCamera` (the camera of the
  scene set by the game: `Current`, the reactive `Value`, `SetOutputResolution` for the screen and the render texture
  of every camera set later), `ICameraUtils` (`ScreenToWorld` takes a perspective camera's point on its near plane).
- `audio` (`AddAudio(player, listener)`): pooled sounds with limits, crossfaded music on two sources. The scope
  must have an `IAudioVolume` (the settings of the game implement it). Button sounds are wired by the game. Sounds
  go on lines (`AudioLine.Music` / `SFX`, lines of the game with `AudioLine.Of<TVolume>`), may be trimmed
  (`SoundPlay.WithTrim`), clips loaded at runtime play as `clip.ToSound()`, music may be bound to a lifetime.
- `inputs` (`AddInput(InputOptions, EventSystem prefab)`): input scheme, gamepad by meaning, back / pause.
  Controls of a game (aim, sticks, touch layout) are options of the game. `InputManager.asset` of the project must
  hold the axes `Gamepad Axis 1..10` (type: joystick axis, axis N-1): `GamepadReader` throws at build without them.
  A platform without a gamepad layout (macOS, Android, iOS) gets `NoGamepadReader`.
- `ui` (`AddUI`, `AddLoadingScreen(prefab)`, `AddScreenSafeArea`, `AddClientOutdatedNotice(style)`): UI state
  machine and input constraints, design elements (+ editors), gamepad navigation (the event system
  prefab needs a `StandaloneInputModule`), safe area, loading screen, the notice of an outdated client
  (`IClientOutdatedNotice` of the core, shown by the network on close code 4001; built from code, the game gives
  the font, texts and colors in `ClientOutdatedNoticeStyle`; needs `IUINavigation`, so `AddUINavigation` too). `AddUI` = `AddUIStateMachine` + `AddUINavigation`: a game on `InputSystemUIInputModule` without a gamepad
  registers `AddUIStateMachine` only. Kinds of input constraints are instances of `InputConstraints` (`Game` in the
  framework, the project declares its own). Depends on `inputs` and `layout`.
- `layout` (`Internal.Layout`, `Internal.Layout.Editor`, namespace `Global.UI`): design layouts of `RectTransform`s
  (`DesignContainer`, `DesignGrid`, `DesignItem`) and their inspectors, without uGUI / TMP / inputs, so a game without
  `ui` (sprites only) uses them too.
- `publish`: platform abstractions (`ISaves`: `Load` once, awaited by `await builder.AddSaves(saves)` in the installer, `IPlatformAuth`, back button, inventory, invites, achievements; `IPlatformAds`: midgame, rewarded with a `RewardedAdResult`
  that is `Granted` only for an ad watched to its end, `IsRewardedAvailable`, the observable `IsPlaying`, one ad at a time; `IPlatformMoments`:
  one-off `PlatformMoment`s by `Report`, the gameplay by `Play(lifetime)`, overlapping plays counted, the share of the game completed by
  `ReportCompleted(0..100)` (`PlatformCompletion.Of`); `IPlatformLeaderboard`: `Submit(long)` a whole score to the leaderboard of the
  platform; `NoPlatformAds` / `NoPlatformMoments` / `NoPlatformLeaderboard` elsewhere).
  The built-in save adapters require a completed `Load` before `Get` or `Save`. A failed read leaves both operations disabled.
  Lobby presence follows the newest live `ShowInLobby` call. An already ended lifetime leaves the active room alone.
  `IPlatformUser` exposes the profile name, avatar URL and lifetime-bound login listener. `PlatformUser` supplies the
  guest profile. `IPlatformOfflineMode` exposes the platform's offline status, with `NoPlatformOfflineMode` as its default.
  `IClipboardCopy` lets the game or platform supply clipboard behavior. A game can opt into `PlatformAdPause`
  (`IPlatformAds` and `IUpdater`) or `PlatformLogin` (`IPlatformUser` and `IPageReload`) by registering each as
  `IScopeSetup`. Register the included WebGL `PageReload` as `IPageReload` to reload the page on an account change.
  The project composes its publisher from the platforms; registrations under a runtime `if` around another installer are all
  built by the generator, so a platform choice is made with `#if` or inside one installer.
- `browser` (`Internal.Browser`): fullscreen, leave confirmation and clipboard of a web page.
- `network` (`Internal.Network`, namespace `Internal`): [CLIENT_NETWORK.md](CLIENT_NETWORK.md).
- `localization` (`AddLocalization(LocalizationOptions)`): texts in several languages from the table asset of the
  game (`Localization.json`, a column per `Language`), `TextKey` declared in code, `LocalizedText` with format
  arguments, the static `Localizer` (current language, `FromSystem`, `Next`), no uGUI / TMP. `LocalizedLabel` (keeps a
  TMP text in the current language) is the separate assembly `Internal.Localization.Tmp`, compiled only when the project has
  `com.unity.ugui` 2.x (`versionDefines` -> `FRAMEWORK_TMP`).
- `settings` (`AddSettings(SettingsOptions)`, `AddSettings<TSettings, TSave, TService>(SettingsOptions<TSave>)`):
  the settings of the player in the saves (`ISaves`): the volumes as the `IAudioVolume` of `audio`, the defaults from the options asset of the game; a game with settings of its own derives
  `SettingsSave`, `Settings<TSave>` (`OnPush`) and `SettingsOptions<TSave>` and injects its own interface over
  `ISettings<TSave>`. A language is a field of the save of the game (`OnLoad`, `OnPush`). Depends on `audio`, `publish`.
- `resolution` (`AddResolution(isOwnPage, AdaptiveResolutionOptions)`, after `AddUpdater`, namespace `Global.Resolution`): the render
  resolution of a phone or a tablet on the web, Auto / Low / High (`ResolutionMode`; Auto is Low on iOS and iPadOS). In Auto on a
  phone the adaptive resolution (`AdaptiveResolutionRule`) scales that ratio by 0.9 a level while the frames come late (3 windows
  of 1 s over 1.06 of the target interval: down; a step that leaves the frames slow without cutting the interval by 5% gets one
  more step against the same time before - a display of whole intervals (iOS: 33 / 50 ms) hides the gain of one - and two that do
  not pay are taken back for the session; 30 s at the rate: one up, back for the session if it is slow), never under `MinRatio` 1,
  the level remembered on the device (`Resolution.AdaptiveLevel.2`), the first start of iOS / iPadOS at `IosStartLevel` 7 (iPad 7:
  23 fps at DPR 2, 59 at 1); on a portal page (`isOwnPage` false) the scale goes to `Module.devicePixelRatio`
  (`PortalRenderPixelRatio`), where `?dpr=native|<n>` of the frame sets the ratio instead. The settings of the game implement `IResolutionSetting`.
  The build puts `WebTemplate~/render-resolution.js` first into the `<head>` (`RenderResolutionInjection`); the template calls
  `renderResolution.pixelRatio(canvas, max)` before `createUnityInstance` and `renderResolution.follow(module, canvas, max)` on a
  mobile page (device / k with k a whole number, the short side at least 360, `?dpr=native|<n>`). `isOwnPage` false (a portal
  that loads the build into its own page, CrazyGames): no page script, the setting changes nothing (only the adaptive scale). `AddResolutionTelemetry` in the
  scope of the telemetry: `settings.resolution`.
- `framerate` (`AddFrameRate(AutoFrameRateOptions)`, after `AddUpdater`, namespace `Global.FrameRate`): `Application.targetFrameRate`,
  strongest first: `?fps=native|<n>` of the page, the choice of the settings (`IFrameRateSetting`, Auto / 30 / 60), Auto: the rate
  of the screen on a desktop, on a phone `AutoFrameRateRule` (work of a frame above 12 ms for 8 s -> 30, only while the frames come at
  about 60, at most 22 ms apart: below that the limit of the web skips every other frame; below 6 ms for 30 s -> 60),
  remembered on the device (`FrameRate.AutoLow.3`). `AddFrameRateTelemetry`: the marks `fps.auto.<limit>`. The `*.Telemetry` assemblies
  of both compile only with the `telemetry` package (`FRAMEWORK_TELEMETRY`, a version define; `client/project` sets it).
- `lobbies` (`Internal.Lobbies`, namespace `Global.Lobbies`; `AddMatchmaking`, `AddLobbyNetworkService`):
  `IMatchmaking` (search, solo, lobby create / join / match join, tickets) over the meta socket the game registers
  as `IMetaSocket`; `LobbyNetworkService`, the client of the lobby service of a lobby session (a derived one adds the
  properties of the game in `CollectProperties`); `OfflineLobbyService` for the offline local server (the game
  gives `IOfflineLobbyMatches`); `SessionData`, `LobbyJoinResult`, `SessionSearchResult`. Depends on `network`.
- `telemetry` (`Internal.Telemetry`, namespace `Global.Telemetry`): metrics, errors and the startup trace of a client,
  [CLIENT_TELEMETRY.md](CLIENT_TELEMETRY.md). Depends on `network`.
- `match-metrics`: what a game writes about a match, [MATCH_METRICS.md](MATCH_METRICS.md).
- `playtest` (`Internal.Playtest`, `Internal.Playtest.UGUI`, `Internal.Playtest.Editor`, namespace `Internal.Playtest`):
  Editor and Development agent playtest harness — compact JSON runtime snapshots (`ContainerRegistryDebug` scopes,
  `IStateMachine`, optional `UIStateMachine` stack and `InputConstraintsStorage`, `IPlaytestProbe`, `IPlaytestCommand`),
  pluggable UI click adapters (`IPlaytestUiAdapter`, automatic `UguiPlaytestAdapter` under `com.unity.ugui`),
  deterministic `Updater.StepFrame`, off-focus `Camera.Render()` capture + PNG diff, and 4 Unity MCP tools
  (`playtest_snapshot`, `playtest_act`, `playtest_time`, `playtest_capture`, CLI in `tools/scripts/playtest.py`).
  Compiled out under `#if UNITY_EDITOR || DEVELOPMENT_BUILD` and stripped from non-development player builds by
  `PlayerAssemblyFilter` (0 bytes in WebGL release).
- `rendering` (`com.noncasted.framework.rendering`, no `Add*`): WebGL/Safari/Mali-safe batched rendering utilities,
  zero framework dependencies:
  - `Runtime/` (`Internal.Rendering`, namespace `Global.Rendering`): `QuadMesh` — dynamic quad batching into a `Mesh`
    via `SetVertices`/`SetColors`/`SetUVs`/`SetIndices` (never `SetVertexBufferParams`/`SetVertexBufferData`, which
    trigger out-of-bounds memory access in the Unity WebGL player). Games using WebGL submodule stripping must keep
    both `Mesh Script Bindings` and `Mesh Advanced Editing API`.
  - `Tilemaps/` (`Internal.Rendering.Tilemaps`, namespace `Global.Rendering`, gated on `com.unity.modules.tilemap` via
    `FRAMEWORK_TILEMAP`): `StaticTilemaps` (runtime `Awake` bake or pre-baked `ApplyPreBaked`, instantiates a
    serialized `MeshRenderer` template per tilemap and main texture), `TilemapMeshes`, `TilemapTextureMesh`,
    `TilemapMeshMaterials` (`Framework/Rendering/Tilemap Mesh Materials`, enables the `_SPRITE_MESH` shader keyword).
  - `Editor/` (`Internal.Rendering.Editor`, namespace `Global.Rendering.Editor`, Editor-only): `StaticTilemapsBaker`
    (optional build-time/context baker into scene or prefab baked parts).
