# Framework docs

Docs shared by every game built on the framework. Names below are relative to this folder, accessible at
`.agents/docs` and `.claude/docs` in the framework. From a game, use `tools/framework/.agents/docs` or
`tools/framework/.claude/docs`. Read
`ARCHITECTURE_PRINCIPLES.md` before starting work and open the other docs when their keywords come up.

Paths inside the docs:
- `client/core`, `client/flow`, `client/modules`, `client/platforms`, `shared`, `common` and
  `backend/{Common,Infrastructure,Cluster,Console,Session,Hosting}` are the framework (`tools/framework/...` in a game).
- `client/Assets/...` and the rest of `backend/...` (`Meta`, `Orchestration`, `Tools`) are examples from a game; another
  game has the same parts under its own names.
- A doc named here that is absent from this folder (`ENTITIES.md` of a game, `CODEGEN.md`, `NETWORK.md`, `CLAUDE_MISTAKES.md`,
  ...) belongs to the game: `.claude/docs` of the project, if it has one.

A doc of a game wins where it states a local exception; a rule true for every game belongs here, not in the game.

@ARCHITECTURE_PRINCIPLES.md

**New code is built from the docs, not from scratch.** Before planning or writing a new feature, entity, scope or
module, read `ARCHITECTURE_PATTERNS.md` (the sections of the touched layers) and, for gameplay,
`GAMEPLAY_ARCHITECTURE.md`; then open the closest analogue in the reference of the game (`.claude/project-skills.md`
§ architecture, pixel-swarm when the game names none) and follow its layout. A plan says which analogue it follows.

The framework of a game is updated by a release with the `update-framework` skill, which also carries out what the release asks of the game.

The cluster and the Unity editor are tools of the agent: start, restart, rebuild and recover them with the `control` skill, without
asking the user. Agents testing in parallel take their own copy of the project with its own editor (`control copy create`).

A session that takes a task from `docs/tasks` (a folder `docs/tasks/current/<task>` or a file of it, by a path, `/workflow`,
`/orchestrate`, `/auto`) starts its first reply with the line `/rename <task>` for the user to type: the agent cannot rename
the session itself. Once per task.

Research media of a project: work in progress is in `docs/media/research/<topic>`, finished research in
`docs/media/research/complete/<topic>`. A session that finished its task and left files in `docs/media` runs the
`media-cleanup` skill. Before a new study look in both places.

## Contracts by area

Before working in a folder below, open its contract and any more specific matching contract. Paths are relative to
the framework root.

| Area | Contract |
|------|----------|
| `common` | [Common reactive primitives](COMMON.md) |
| `shared` | [Shared protocol](SHARED_PROTOCOL.md) |
| `client/core` | [Client core](CLIENT_CORE.md) |
| `client/flow` | [Client flow](CLIENT_FLOW.md) |
| `client/modules` | [Client modules](CLIENT_MODULES.md) |
| `client/modules/network` | [Network client](CLIENT_NETWORK.md) |
| `client/modules/telemetry` | [Client telemetry module](CLIENT_TELEMETRY.md) |
| `client/platforms` | [Client platforms](CLIENT_PLATFORMS.md) |
| `client/packages/com.unity.render-pipelines.core`, `client/packages/com.unity.render-pipelines.universal` | [Unity render pipeline forks](UNITY_RENDER_PIPELINES.md) |
| `backend` | [Persisted type names](BACKEND.md) |
| `backend/Cluster` | [Cluster and monolith](BACKEND_CLUSTER.md) |
| `backend/Infrastructure` | [Telemetry defaults](BACKEND_INFRASTRUCTURE.md) |
| `backend/Console` | [Console](BACKEND_CONSOLE.md) |
| `backend/Session` | [Sessions](BACKEND_SESSION.md) |
| `backend/Hosting` | [Session hosting and lobbies](BACKEND_HOSTING.md) |
| `backend/ClientTelemetry` | [Client telemetry backend](BACKEND_CLIENT_TELEMETRY.md) |
| `backend/ClientTelemetry.TestHost` | [Client telemetry test host](BACKEND_CLIENT_TELEMETRY_TEST_HOST.md) |
| `backend/MatchMetrics`, `client/modules/match-metrics` | [Match metrics](MATCH_METRICS.md) |
| `deploy` | [Deploy registry](DEPLOY_REGISTRY.md) |
| `deploy/observability` | [Observability stack](OBSERVABILITY.md) |
| `.claude/skills`, `.agents/skills` | [Shared skills](SHARED_SKILLS.md) |

## Keyword -> doc

| Keywords | Doc |
|----------|-----|
| planning a feature or a refactoring, "if X the plan has Y" | ARCHITECTURE_PATTERNS.md |
| container, DI, IScopeBuilder, IEntityBuilder, Register, As<>, ISceneService, IScopeSetup, OnSetup(), [Inject], ScopeLoadOptions, ContainerScopeParent, CINGR, Container Graph | COMMON_CONTAINER.md |
| content bundle, ContentBundle, AssetBundle, ContentReference, ContentScene, IContentLoader, IContentLoadersCollection, ContentEntryPoint, AddContentBundle, ContentRoot, AddContent, LoadContent, RequestContent, IsPreloaded, IsGzip, IContentBuildStep, IContentLayoutStep, ContentBuild, IContentDistribution, folders of Runtime/Content and Editor/Content, content directory (0.7 release candidates), Addressables (removed in 0.8) | CONTENT.md |
| HierarchyBindings, *Bindings.g.cs, ObjectBindings, Create Object Bindings, Regenerate bindings | HIERARCHY_BINDINGS.md |
| Lifetime, Advise, View, Terminate, subscription, cleanup, Lifetime Graph, LifetimeAnalytics, lifetime leak | COMMON_LIFETIMES.md, COMMON_LIFETIMES_PATTERNS.md |
| EventSource, ViewableProperty, ViewableList, reactive, observable, event | COMMON_REACTIVE_BASICS.md, then COMMON_REACTIVE_VALUES.md, COMMON_REACTIVE_COLLECTIONS.md, COMMON_REACTIVE_PATTERNS.md |
| new gameplay feature, entity, player, enemy, prefab of an entity, ScopeEntityView, IEntityScopeLoader, Build* root, AddXSync, folders of a gameplay assembly, Model / Views split | GAMEPLAY_ARCHITECTURE.md |
| IState, IStateMachine, IStateHandle, ObjectStateDefinition, state machine, states of an entity, enum State | STATE_MACHINES.md, GAMEPLAY_ARCHITECTURE.md § States |
| UniTask, async, IReadOnlyList, file I/O, callback wrapping | API_DESIGN_FULL.md |
| member order, _camelCase, NoAwait, Async suffix, braces, comments, public setters, file size, catch | CODE_STYLE_FULL.md |
| Grain, IGrainWithGuidKey, [Transaction], constructor injection, State<T>, IStateValue, [GenerateSerializer], [Id(N)], StatesLookup, StateCollection, jsonb, IStateStorage, DirectStorage, EventState, Marten, GrainState, PostgreSQL, IOrleans, GetGrain, messaging, ListenDurableQueue, PushTransactionalQueue | COMMON_ORLEANS.md |
| delivery semantics, DurableQueue, RuntimeChannel, RuntimePipe, catch-up, GapDetected, observer keep-alive, dead letter | MESSAGING.md |
| match metrics, match-metrics, MatchMetrics, IMatchMetrics, IMatchMetricsStream, IMatchCounter, IMatchGauge, MatchTags, IMatchMetricsClock, clock of the run, buckets, series, AddSocketMatchMetrics, IMatchMetricsSocket, SharedMatchMetrics, tags 220-223, IMatchMetricsAdmission, IMatchMetricsConnections, MatchMetricsSchema, match_metric_*, MatchMetricBatchWriter, IMatchMetricsWriter, IMatchMetricsReader, /api/match-metrics | MATCH_METRICS.md (contract: `backend/MatchMetrics/Contract/CONTRACT.md`) |
| Blazor, razor, @inject, UiComponent, early return, console UI | BLAZOR.md |
| which pattern to use, decision | DECISION_TREES.md |
| log, logging, Debug.Log, ILog, ILog<T>, Logs.Of, LogOptions, LogRule, LogLevel, ILogSink, log template, FRAMEWORK_LOG_DEBUG, log.info marks | LOGGING.md |
| WebGL, iOS, iPadOS, Safari, WebKit, Android, Mali, ANGLE, Metal, shader, nointerpolation, flat varying, ImmCB, GPU hang, frame every 5 s, black screen, context lost, INVALID_OPERATION, ?glcheck, DPR, fullscreen, silent mode, JSPI, emscripten, wasm, stripping, Bee, Brotli, CRC Mismatch, Cache API, Telegram WebView, test on a device, FWR007, FWR008, FWR009, FrozenDictionary, GetAlternateLookup, CollectionsMarshal | WEBGL_TROUBLESHOOTING.md |
| ALC leak, -enable-alc-leak-detection, DisableDomainReload, UnityProject.Build.props, ManagePackageVersionsCentrally, *.gen.csproj | CLIENT_CORE.md |
| Framework.Analyzers, FWR010, FWR011, FWR012, FWR013, FWR014, FWR015, Analyzers.CodeFixes, fw-inspect | CLIENT_CORE.md, client/core/Source~/Analyzers/README.md |
| rendering, com.noncasted.framework.rendering, QuadMesh, StaticTilemaps, TilemapMeshes, TilemapTextureMesh, TilemapMeshMaterials, StaticTilemapsBaker, _SPRITE_MESH | CLIENT_MODULES.md |
