# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

### New Roslyn analyzer warnings (`FWR010`–`FWR015`)
Who: client and backend of every game using `Framework.Analyzers.dll`.
Search: build the game (`dotnet build` or Unity compile) and check for `FWR010`–`FWR015` warnings:
- `FWR010` — empty `catch` block (`catch (OperationCanceledException)` is allowed)
- `FWR011` — `async void` method or local function (`(object, EventArgs)` handlers are allowed)
- `FWR012` — direct `UnityEngine.Debug.Log*` or `System.Console.Write*` (runtime and editor; tests/benchmarks skipped)
- `FWR013` — runtime `new GameObject(...)`, `GameObject.Find*`, `Object.FindObject*`, `Resources.Load*` (client runtime only)
- `FWR014` — `System.AppDomain` event subscription (`+=`) in client assemblies
- `FWR015` — double dictionary lookup (`ContainsKey` followed by `dict[key]` read; use `TryGetValue`)

Do: fix findings in game code (use `#pragma warning disable FWR012` in intentional logging sinks). To opt out per rule in `dotnet build`, add to `.editorconfig` (Unity ignores `.editorconfig`):
```ini
[*.cs]
dotnet_diagnostic.FWR010.severity = none
dotnet_diagnostic.FWR011.severity = none
dotnet_diagnostic.FWR012.severity = none
dotnet_diagnostic.FWR013.severity = none
dotnet_diagnostic.FWR014.severity = none
dotnet_diagnostic.FWR015.severity = none
```

### WebRTC framing and peer send APIs use `ReadOnlySpan<byte>` (`BREAKING:`)
Who: client of any game implementing or calling `IWebRtcPeer`, `IWebRtcChannels`, `WebRtcFraming`, or `WebRtcFrameAssembler` (`client/modules/network`).
Search: `git grep -nE 'IWebRtcPeer|IWebRtcChannels|WebRtcFraming|WebRtcFrameAssembler' -- 'client/Assets/*.cs'`
Do: update callers and custom implementations to the span-based zero-allocation signatures:
- `IWebRtcPeer.Send(byte[])` -> `IWebRtcPeer.Send(ReadOnlySpan<byte>)`
- `IWebRtcChannels.Send(int, byte[])` -> `IWebRtcChannels.Send(int, ReadOnlySpan<byte>)`
- `WebRtcFraming.Split(byte[], int, Action<byte[]>)` -> `WebRtcFraming.Split(ReadOnlySpan<byte>, int, WebRtcFraming.PartHandler)` or `WebRtcFraming.Split<TState>(ReadOnlySpan<byte>, int, TState, ReadOnlySpanAction<byte, TState>)`
- `WebRtcFrameAssembler.Add(byte[])` -> `WebRtcFrameAssembler.Add(ReadOnlySpan<byte>)`

### Optional `client/modules/rendering` module (`com.noncasted.framework.rendering`)
Who: client of any game adopting `QuadMesh` or `StaticTilemaps` (and games like `pixel-swarm` replacing local copies).
Search: `git grep -nE 'QuadMesh|StaticTilemaps|TilemapMeshMaterials' -- 'client/Assets/*.cs'`
Do:
- Add `"com.noncasted.framework.rendering": "file:../../tools/framework/client/modules/rendering"` to `client/Packages/manifest.json` and reference `Internal.Rendering` (and `Internal.Rendering.Tilemaps` / `Internal.Rendering.Editor` when using tilemap baking).
- Keep the `_SPRITE_MESH` shader keyword in shaders used with `TilemapMeshMaterials` / `StaticTilemaps`.
- In WebGL submodule stripping configs, keep both `Mesh Script Bindings` and `Mesh Advanced Editing API` (stripping the latter stubs `Mesh` APIs used by `QuadMesh` and `TilemapTextureMesh`).
- Optionally remove game-local duplicates of `QuadMesh` and `StaticTilemaps` (e.g. in `pixel-swarm`) and switch imports to `Global.Rendering` / `Global.Rendering.Editor`.

### No action
- `client/core/Source~/Analyzers.CodeFixes`: optional Roslyn code-fix providers for `FWR011` and `FWR015` (separate from `Framework.Analyzers.dll` so Unity never loads `Microsoft.CodeAnalysis.Workspaces`).
- `tools/scripts/fw-inspect` (`tools/Inspect`): Roslyn-based CLI for inspecting `scopes`, `entities`, `states`, `network`, `deps`, and `symbols` (`--format json|md`).
- `tools/scripts/web-bench/gate/perf_gate.py`: opt-in WebGL performance regression gate (`baseline`, `compare`, `check`, `bridge`) with CPU profile attribution, optional `--perf-gate` / `--perf-gate-strict` flags in `webgl-cut` and `deploy-client.sh`, and optional `perfGate` config in `.claude/device-lab.json` (default baseline dir `docs/perf/baselines/`).
- `backend/ClientTelemetry` (`GET /cohorts`) & `telemetry digest`: additive cohort-level performance read endpoint and CLI digest for bridging production regressions to local stand presets.
- WebGL IL2CPP core/common hot-path optimizations (`EventSource`, `ModifiableList`, `Lifetime`, `Updater`, `ScopeRegistrations`, `NetworkObjectsCollection`): automatic on update, no game action needed.
