# Releases of the framework

A game stands on a release, not on a random commit, and gets the list of what to change on its side. The source of truth: the tag
`vX.Y.Z` and the file `X.Y.Z.md` next to this one. A game is updated by the skill `update-framework`, a release is cut by the skill `release-framework`.

| Version | Date | Contents | What a game does |
|--------|------|------------|-----------------|
| [0.1.0](0.1.0.md) | 2026-11-02 | Audit of the client, big files cut, no public setters | Yes: the client API, the backend tests |
| [0.2.0](0.2.0.md) | 2026-11-02 | Fixes of channels, transactions, lobbies and the close of connections, the backend cut, `control` copies | Yes: the backend tests, `.gitignore`, `control` |
| [0.2.1](0.2.1.md) | 2026-11-03 | The skill `media-cleanup`, the commands of `update-framework` in zsh | Yes: a link to the skill `media-cleanup` |
| [0.2.2](0.2.2.md) | 2026-11-03 | `deploy-client`: the argument `--notest` | No |
| [0.3.0](0.3.0.md) | 2026-11-03 | Telemetry of the clients (optional), the stages of the startup trace | Yes: `GameProfiler.Stage` |
| [0.4.0](0.4.0.md) | 2026-11-04 | Telemetry: frame, WebGL, page, previous session; the network without allocations; screen canvases; WebGL stripping; `deploy-client` in parallel, `device-lab` | Yes: `IScreenCanvasCamera`, the font of `NetworkOptions`, the network API, stripping, `deploy-client.json`, `ILobbyMatches.Create` |
| [0.5.0](0.5.0.md) | 2026-11-06 | The modules `resolution` and `framerate`, `Internal.TestTools`, the backend packages, WebRTC with channels and `PeerMesh`, sprites from modules, `audit-swarm` | Yes: the modules from pixel-swarm, `Aspire.AppHost.Sdk`, `InjectGameObject` |
| [0.5.1](0.5.1.md) | 2026-11-07 | `deploy-client`: the argument `--platforms=` | No |
| [0.6.0](0.6.0.md) | 2026-11-09 | Console: online by unique users, Home without the infrastructure cards; attempts to connect to Postgres; the offer of a peer in `PeerMesh`; hooks of `deploy-client` | Yes: `HomeInfrastructureSection` -> `HomeClusterSection`, `AddOnlineTracker`, `OnlineWidget`, the state tests |
| [0.7.0](0.7.0.md) | 2026-11-15 | Audit of the backend: the contract of a connection, `Reserve` with a reason, cluster states through methods, meters at the features, `AddConsoleInfrastructure`; the module `match-metrics`; the reconnect window of a host; Regenerate All with a validator | Yes: gateways and `Closed`, `Reserve`, `OperationProgress`, `ServiceDefaults`, `RequeueStuck`, console, the backend tests, bindings |
| [0.8.0](0.8.0.md) | 2026-11-16 | Content on the AssetBundles of the engine instead of Addressables (`ContentBundle`, `IContentLoader`, `ContentReference` / `ContentScene`); the core without uGUI and `Framework.Shared`; telemetry over HTTP; the package `layout`; `CINGR017` | Yes: content and the manifest, asmdef `Internal.UGUI` / `Internal.Layout` / `Internal.Telemetry.Socket`, WebGL templates and nginx, `brotli` |
| [0.9.0](0.9.0.md) | 2026-11-17 | Content: bundles out of the build (`build.Exclude`), shared bundles of the game (`IContentSharedBundles`), an error on a dirty scene; `moves` in `update-override-packages` | Yes: `BeforeContentBuild(ContentBuildContext)`, an own sync of the shared bundles -> `IContentSharedBundles` |
| [0.9.1](0.9.1.md) | 2026-11-17 | `deploy-client`: the content check reads the catalog from the unpacked `data.unity3d` | No |
| [0.9.2](0.9.2.md) | 2026-11-17 | Content layout: an asset needed by the assets and scenes of one bundle and by another bundle is a duplicate, not a hidden dependency on the bundle with the scenes | Yes: resync the shared bundles, drop the manual roots of the preloaded bundle |
| [0.9.3](0.9.3.md) | 2026-11-17 | Fixes of the audits of the backend and the client of 2026-11-16: a dirty write outside a transaction is an error, `SharedViewableProperty<T>`, the lobbies of a failed server, the catalogue generators fail on a broken input, P2P network, dead code | Yes: `DbLookup` -> `SideEffectTables`, the fakes of `IClusterParticipantContext`, `Game.Hosting.Collection`, `IsJoinable`, `TraceExtensions.Start`, `MockEntry.Process` -> `UniTask` |
| [0.10.0](0.10.0.md) | 2026-11-17 | The startup trace keeps the backend trace id of the socket, the console draws the backend trace from the Aspire dashboard; `GameProfiler.Background`; the web load of content only in the WebGL player | Yes: `AcceptStartup(trace, backendTrace)` |
| [0.11.0](0.11.0.md) | 2026-11-18 | The content code laid out by role, new names (`IContentLoadersCollection`, `ContentEntryPoint`, distributions); the phase `IContentLayoutStep`; `update-framework` offers the shared skills not linked | Yes: `IContentBundles` -> `IContentLoadersCollection`, `ScopeLoadOptions.ServiceScene`, `ContentEntryPoint.RegisterMain` |
| [0.12.0](0.12.0.md) | 2026-11-20 | The ping overlay in its own assembly `Internal.Network.Overlay`: `Internal.Network` without uGUI / TMP | Yes: `NetworkOverlayOptions`, `AddNetworkLatencyOverlay` in the session scope |
| [0.13.0](0.13.0.md) | 2026-11-24 | A queue of the game in the quick search; MemoryPack of the client without rare collections; Web Stripping Tool 1.4.1 and new submodules; `GAMEPLAY_ARCHITECTURE.md`, `/orchestrate --architecture`; Lightbox | Yes: `ISessionSearch.GetOrCreate(userId, queue, ...)`, `ISessionRequester.Request(userId, queue)`, golden files and the protocol hash |
| [0.13.1](0.13.1.md) | 2026-11-25 | The sprite catalogue: the clips of a PNG strip (Multiple Animations), `EditorCatalogues.Bind` for catalogues outside Play mode | No |
| [0.14.0](0.14.0.md) | 2026-11-25 | One phase of a scope `IScopeSetup`, the order by explicit calls; saves load explicitly (`ISaves.Load`, `AddSaves`); the end of an entity reaches its listeners before the container and the assets; `CINGR018`; the lobby code comes back from a match to a new lobby; network events without a source are not lost | Yes: scope stages -> constructor / `OnSetup` / explicit calls, `scope.Initialize()` -> `Start`, `await AddItchSaves()`, `ISaves.Load` in fakes, `PassToMatch(…, leaderId, userIds)` |
| [0.15.0](0.15.0.md) | 2026-11-25 | The client logger: `ILog<T>` from the generator, templates without allocations below the level, `Debug` outside release, levels in `OptionsContainer`; the runtime of the framework on it; telemetry errors with the category and the template, the marks `log.*` | Yes: every `Debug.Log*` of the game -> the logger, log levels, golden files and `ProtocolHash`, `Logs.Of<X>()` in `new` of the network and module types, `EnableLogs` |
| [0.15.1](0.15.1.md) | 2026-11-25 | Notes: step 4 of 0.15.0 is required (every `Debug.Log*` of the game -> the logger), `LOGGING.md` | No (step 4 of 0.15.0 by its new wording) |
| [0.16.0](0.16.0.md) | 2026-11-25 | `PrefabPool<T>` in the core (taken for a lifetime), the agents of `audit-swarm` in the skill, `start-cluster` without its ports table, editor tools on the logger, docs in English; analyzers not shipped | Yes: drop `.omp`, the ports of `start-cluster` in the notes of the game, an own `PrefabPool` may clash |
| [0.17.0](0.17.0.md) | 2026-11-25 | The Roslyn analyzers of the code rules shipped (FWR001-FWR006 as warnings, third-party code skipped by path), generators write `// <auto-generated/>`; the OTel defaults of the hosts in the framework, `ConfigsInitializer.Init` from the content root, `AddMetricsSnapshots`, the monolith runner (optional), the console traces from the Aspire dashboard or VictoriaTraces; the observability stack of the VPS, `backend-logs` | Yes: third-party code under `Assets/Plugins`, Regenerate All, the dll in `backend/Directory.Build.props`, severities, `AddTelemetryDefaults`, `ConfigsInitializer.Init(environment, ...)` and `config.runtimePipe.json` / `config.runtimeChannel.json`, `AddMetricsSnapshots`, `AddConsoleAspireDashboardTraces` |
| [0.18.0](0.18.0.md) | 2026-11-25 | The analyzer dll in the backend images and deploy mirrors, `/ready` from the framework without health spans, the monolith runner throws the real reason of a stopped host; optional deploy on the observability stack and monolith recipe; one top-level type per file in the framework (FWR003) | Yes: `!tools/framework/client/core/Analyzers/Framework.Analyzers.dll` in `.dockerignore` and the deploy mirror, `TelemetryInstrumentation.ReadyEndpointPath` / `IsHealthCheck` |
| [0.18.1](0.18.1.md) | 2026-11-25 | The skills without oh-my-pi: `audit-swarm` on Claude Code agents in the OpenCode Go profile (`clo`), `context_meter.py` finds the transcripts of that profile | No |
| [0.18.2](0.18.2.md) | 2026-11-26 | The folder tree of a task: the fixed cells of a gameplay assembly in `GAMEPLAY_ARCHITECTURE.md`, `plan-architecture` asks to approve the tree, `orchestrate --architecture` starts no code before it | No |
| [0.18.3](0.18.3.md) | 2026-11-26 | `framerate` owns `QualitySettings.vSyncCount` (a limit: vSync off, the rate of the screen: vSync 1); `IUpdater.RunPostUpdate`; mines-leader deploys on the monolith | No |
| [0.18.4](0.18.4.md) | 2026-11-27 | Content: the link.xml of the bundles keeps the serialized classes of their data (`[SerializeReference]` types were stripped by IL2CPP) | No (rebuild the client) |
| [0.19.0](0.19.0.md) | 2026-12-02 | The platform CrazyGames (optional: saves, ads, moments, invites by link), `IPlatformAds` / `IPlatformMoments`; invites by kind with joinable lobbies; the presence code of a user, `EntryStatus.Waiting`, a running match by a code; `Cors:AllowedOrigins` wildcards; `"upload": false` of `deploy-client`; the stripping tool on 7000.0.0a23 with three new groups | Yes: `IPlatformInvites.Invite` / `ShowInLobby(…, isJoinable)`, `ILobbyCodes` fakes, the protocol golden files and `ProtocolHash`, `new LobbySessions(…, IRunningMatchFactory, …)` |
| [0.20.0](0.20.0.md) | 2026-12-03 | CrazyGames for the portal QA: `IPlatformMoments.ReportCompleted`, `IPlatformLeaderboard` (encrypted score by `CrazyGamesLeaderboardKey`), the auth listener; `AddResolution(isOwnPage)`; event sources skip a subscription ended during the pass; preloaded WebGL bundles uncompressed; `merge-check`, Lightbox timeline | Yes: `AddResolution(isOwnPage: ...)`, an own `IPlatformMoments` implements `ReportCompleted`, `NoPlatformLeaderboard` beside `NoPlatformInvites` |
| [0.20.1](0.20.1.md) | 2026-12-04 | Device Lab: the heat of a device, `thermal.py` check / watch / cooldown, `run-res.sh` waits for a cold device; `iosctl.py` refuses a port of another process; `merge-check` in a submodule | No |
| [0.20.2](0.20.2.md) | 2026-12-04 | Device Lab: `cooldown` holds a settle time, a cold source under a device (a frozen board) makes it 20 min | No |
| [0.20.3](0.20.3.md) | 2026-12-04 | Device Lab: `adbctl.py open` takes the page into fullscreen by a tap, the viewport of every run (iOS recorded); adb restarts under a batchmode Unity | No |
| [0.21.0](0.21.0.md) | 2026-12-06 | Reddit Devvit Web, adaptive mobile render resolution, CrazyGames banners and login, per-user Vulkan driver for control | Yes, for consumers of the changed resolution API, custom CrazyGames SDKs, and Reddit integrations |
| [0.22.0](0.22.0.md) | 2026-12-06 | Centralized framework contracts and Lightbox for visual comparisons | Yes, update references to moved framework docs |
| [0.22.1](0.22.1.md) | 2026-12-07 | The `control unity` launcher for scripted Unity runs | No |
| [0.23.0](0.23.0.md) | 2026-12-11 | Shared CrazyGames platform adapters, optional publish policies, WebGL Brotli and browser test fixture | Yes, for games adopting shared adapters or implementing the SDK facade |
| [0.24.0](0.24.0.md) | 2026-12-14 | MemoryPack 1.22.0, .NET 10 / C# 14 (`common`, `shared`, file-scoped namespaces, extension blocks), Unity `7000.0.0b1`, Roslyn 5.0.0 `ContainerGenerator` & `FWR007`–`FWR009`, `required`/`init` protocol messages | Yes: Unity `7000.0.0b1`, `MemoryPack` `1.22.0`, `required`/`init` protocol message construction |
| [0.24.1](0.24.1.md) | 2026-12-14 | Lightbox 3D model previews (`visualize`), Unity `7000.0.0b1` WebGL baseline measurements, Unity 7 `.NET 10` docs and `-enable-alc-leak-detection` in `test-all.sh` | No |
| [0.25.0](0.25.0.md) | 2026-12-15 | Lower allocation costs for generated containers and entities, combined Rider solution, Devvit lockfile fix | Only hand-written factories that mutate or rebuild the active builder |
| [0.25.1](0.25.1.md) | 2026-12-17 | Shared `webgl-cut` WASM cutting & parallel verification pipeline, lossless `global-metadata.dat` v2 repacker, mobile/Safari-hardened `engine-bcl-1hop` policy, `aggressive-cut` measurements and `webgl-cut` skill | No |
| [0.25.2](0.25.2.md) | 2026-12-17 | Pure-JS WebGL crash reporting for HTTP client telemetry (`TelemetryHttp.jslib`, `TelemetryBrowserErrors.jslib`, `WebTemplate~/telemetry-crash.js`) | No |
| [0.25.3](0.25.3.md) | 2026-12-17 | `webgl-cut` production defaults on (`--release-bare`, `--persist-registry`, `--negative-check`, auto `--out`, `bareVerifyGroups` config) | No |
| [0.25.4](0.25.4.md) | 2026-12-20 | WebGL bundle recovery, crash reports, WASM retention, CrazyGames startup and saves, Lightbox playback | No |
| [0.25.5](0.25.5.md) | 2026-12-24 | WebGL Cut safety checks, portal packaging, WASM diagnostics and browser recovery | No |
| [0.26.0](0.26.0.md) | 2026-12-24 | Recoverable Lightbox choices and optional desktop hooks | Update local approval instructions and multi-file `lightbox-show` calls |
| [0.27.0](0.27.0.md) | 2026-12-25 | Framework-wide backend/client/analyzer/webgl-cut audit hardening and Unity 7 IL2CPP WebGL preservation | Yes: `LobbySessions`/`LobbyReturns` (`ILobbyReservations`), `IOpenLobbiesWatcher.Lobbies`, `IClientTelemetryReader.GetErrorGroup`, `DeploymentState.DeployId`, compound-key `Delete<T>`, `IBehaviourNode.Reset(time)`, `IPlatformUser` lifetimes, `TelemetryHttpTransport` ctor, `FWR001` on `[MemoryPackable]`, `ContainerGenerator` rebuild |
| [0.28.0](0.28.0.md) | 2026-12-25 | Forked Unity built-in packages (`rp.core`, `rp.universal`, `ugui`) updated to `7000.0.0b2`, `7000.0.0b2` WebGL measurements, `IClientTelemetrySwitch` enabled by default | Yes: Unity `7000.0.0b2`, clean up manual WebGL ICU/`icudt.dat` workarounds, check `IClientTelemetrySwitch` default |
| [0.28.1](0.28.1.md) | 2026-12-25 | `webgl-cut/repack.py` Unity `7000.0.0*` support and `drop_data` / `drop_builtin_resources` options | No |
| [0.29.0](0.29.0.md) | 2026-12-25 | Roslyn analyzers `FWR010`–`FWR015` + code fixes, WebGL IL2CPP hot paths & span WebRTC framing, `rendering` & `playtest` modules, `fw-inspect`, `perf-gate`, telemetry cohorts | Yes: `FWR010`–`FWR015` warnings, `ReadOnlySpan<byte>` WebRTC APIs, optional `rendering` module |
| [0.30.0](0.30.0.md) | 2026-12-29 | State transactions, deploy cleanup, lobbies, reconnects, telemetry, match metrics, content loading, platform saves and Unity graphics settings | Check ASP.NET Core 10.0.16+, gateway handlers, lobby ids, query keys, playtest initializers and save loading |

## Versions

`0.MINOR.PATCH` while the API changes freely:

- `MINOR`: a game has something to do (an API, an asset, a setting, a new required dependency, a behaviour it relies on).
- `PATCH`: an update without actions, only the pointer moves.

## How to update a game

If the skill is already linked: `/update-framework` (or `/update-framework 0.2.0`, `/update-framework main`).

In a game whose pointer is older than the skill, from the root of the project:

```
git -C tools/framework fetch --tags origin
git -C tools/framework show v0.1.0:.claude/skills/update-framework/SKILL.md
```

This is an instruction for an agent: give it this output and ask it to carry it out. Step 6 of the skill creates the link.

## How to record changes

A change that makes a game do something adds its step to [unreleased.md](unreleased.md) in the same commit. The file has
`merge=union`, parallel branches do not conflict. `BREAKING:` in the commit message stays (rule 8), but the games read the steps.

## The format of a release file

```markdown
---
version: 0.2.0
date: 2026-11-10
base: v0.1.0
---
# 0.2.0

In one or two sentences: what went in and why to update.

## State of the games
A table: the game, the pointer, what is left (from a search over the HEAD of the game), what was really built.

## Steps
### 1. Title
Who: client / backend, which games.
Search: `git grep -nE '...' -- 'client/Assets/*.cs'`
Do: before -> after, a link to an example.

## Check the behaviour
What changed without a compile error and how to notice it.

## No action
What went in and needs nothing, one line each.
```

`base` is read by `status.sh`: the commit or the tag before the first commit of the release. If the pointer of a game is older than it, the
release file says what else to read. The search runs from the root of the game.
