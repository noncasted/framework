# Unity 7 and .NET 10 Engineering Findings

Reference distilled from isolated experiments on Unity `7000.0.0b1` (`6a6fc7a3751b`, bundled `.NET SDK 10.0.303`, CoreCLR `.NET 10.0.10`, Roslyn `5.6.0.0`) and Host `.NET SDK 10.0.114` (`.NET 10.0.14`, Roslyn `5.0.0-dev`) against `/projects/framework` (`5aacfab2`).

---

## 1. Unity 7000.0.0b1 MSBuild & UPM `file:` Packages

- **External `file:` packages work natively.** Unity `7000.0.0b1` compiles external UPM `file:` packages (`file:../../...`), discovers their Roslyn analyzers (`UnityRoslynAnalyzers.props`), and compiles them in-graph alongside `Assets/` `.asmdef`, hand-authored `Unity.Sdk` `.csproj`, plain `.NET 10` `<ProjectReference>`, and NuGet `<PackageReference>` dependencies.
  - The `7000.0.0a23` `overrides.json` workaround (embedding `com.cysharp.memorypack` in `Packages/`) is **no longer needed on `7000.0.0b1+`**, provided DLL-only external packages carry an empty marker `.asmdef` (`Runtime/MemoryPack.UnityPackage.asmdef`).
  - Clean batchmode restore + compile: `10.31 s` wall (`CompileScripts: 3044 ms`); 1-file incremental: `1414 ms` (`1563.9 ms` on a 32-project graph).
- **`*.gen.csproj` clutter:** Unity generates and overwrites `*.gen.csproj` next to every `.asmdef`, including inside external `file:` package folders (`common/`, `shared/`, `client/core/`, etc.). Add `*.gen.csproj` and `*.slnx` to `.gitignore` in both the framework submodule and consumer repos.
- **Settings propagation boundary:** `UnityProject.Build.props` and `Directory.Build.props` (even with `ProjectSettings/enableDirectoryBuild.config`) are guarded by `$(CurrentPackageName) == ''` in `Unity.Sdk` and apply **only** to `Assets/` projects — never to embedded or external `file:` packages. `.editorconfig` follows Roslyn's directory walk (consumer `.editorconfig` reaches `Assets/` and embedded `Packages/`; external `file:` packages follow their own tree, e.g. `tools/framework/.editorconfig`).
- **`Directory.Packages.props` (CPM) pitfall:** `Unity.Sdk` disables `Directory.Build.*` by default, but does **not** set `ImportDirectoryPackagesProps=false`. A Unity project inside a monorepo with root Central Package Management inherits CPM, breaking `<PackageReference Include="..." Version="..." />` with `NU1008` in CLI and an opaque `OperationCanceledException` in Unity's `NugetRestoreEngine`. Fix: place a local `Directory.Packages.props` in the Unity project setting `<ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>` (or manage Unity NuGet versions via `<PackageVersion>` in root CPM).
- **`NuGet.config` & policy:** Unity generates `NuGet.config` with an absolute machine-local `Unity Source` path (`/tools/unity/7000.0.0b1/Editor/Data/MSBuild/sdk-nugets`) and no `<clear />` — **do not commit verbatim**. Unity enforces a mandatory NuGet blocklist (`MSBU0006` / `MSBU0007`, no opt-out); `System.IO.Hashing 10.0.3` and `Newtonsoft.Json 13.0.3` passed.
- **CLI build without Editor:** `global.json` pins SDK `10.0.303`, so host `dotnet` (`10.0.114`) fails with `exit 155`. Use Unity's bundled SDK against the generated `.slnx` (or pass `-p:SolutionDir="<project>/"` to `Main.EntryPoint.csproj`, otherwise `UnitySolutionDir.props` fails with `MSB4019` on external `file:` packages):
  ```bash
  /tools/unity/7000.0.0b1/Editor/Data/DotNetSdk/dotnet build <project>.slnx --no-restore
  ```
  Observed CLI timings: `3.54 s` with restore, `1.32 s` no-op, `1.49 s` 1-file incremental (`-m:1`).

---

## 2. Roslyn Host Version Matrix & C# 14 Extension Blocks

| Host | SDK / Path | `Microsoft.CodeAnalysis.CSharp` | Max Loadable Roslyn Pin |
|---|---|---:|---|
| **Unity `6000.0.58f2`** (legacy Unity 6) | `Editor/Data/DotNetSdkRoslyn/` | `4.3.0.0` (`4.3.1`) | **`4.3.0`** |
| **Host `.NET SDK 10.0.114`** | `/usr/share/dotnet/sdk/10.0.114/Roslyn/bincore/` | `5.0.0-dev` | **`5.0.0`** (cross-host .NET 10 ceiling) |
| **Unity `7000.0.0b1`** (`a10`/`a23` same) | `Editor/Data/DotNetSdk/sdk/10.0.303/Roslyn/bincore/` | `5.6.0.0` | `5.6.0` |

- **Target & pin rules:** Analyzers and source generators must remain `TargetFramework=netstandard2.0`. Keep `Microsoft.CodeAnalysis.CSharp 4.3.0` (`Microsoft.CodeAnalysis.Analyzers 3.3.4`) while Unity `6000.0` is supported; bump to `5.0.0` (+ `Microsoft.CodeAnalysis.Analyzers 3.11.0` to avoid `NU1605`, + fix `CS8602` in `ContainerGenerator/Scope/HarvestText.cs:24`) on Unity 7-only branches.
- **Verification:** `ContainerGenerator.Verify` (`188/188`) and `Analyzers.Verify` (`69/69`) pass on both `4.3.0` and `5.0.0`. External `file:` (`4.3.0`) and embedded (`5.0.0`) packages emit byte-for-byte identical `.g.cs` files in Unity `7000.0.0b1` with `0` `CS8032` errors. CLI code fixes (`dotnet format analyzers` with a `netstandard2.0` `CodeFixProvider`) ran in `3.16 s` (`2 -> 0` warnings) on both SDKs.
- **C# 14 extension-block caveat:**
  - `Framework.Analyzers` (`FWR001`–`FWR006`) handle `extension(...)` blocks cleanly with exact locations and zero crashes.
  - `ContainerGenerator` **silently misses** scope roots (`Construct()`) declared inside `extension(IScopeBuilder)` (because `method.Parameters` is empty; the receiver is `method.ContainingType.ExtensionParameter`) and **fails cross-assembly calls** with `CINGR003` due to a `MethodId` mismatch between declaration and call site (needs `method.AssociatedExtensionImplementation`, available in Roslyn `5.0.0+`).

---

## 3. CoreCLR ALC Code Reload & Leak Detection

Unity 7 loads user/package assemblies into a collectible `AssemblyLoadContext` (`User #N`), unloaded and replaced on every code reload, while `UnityEngine.*`, `UnityEditor.*`, and the .NET BCL stay in the non-collectible `Default` ALC (289 assemblies).

### Reload & Enter Play Mode Timings (`7000.0.0b1`, `-batchmode -nographics`, 5 cycles, `BenchScene.unity`)

| Operation | 55 asm (framework core) | 127 asm (+ extra Unity pkgs) |
|---|---:|---:|
| **Script edit -> compile + code reload** | **1636.8 ms** (`1593–1900 ms`; native reload `0.41–0.50 s`) | **2458.0 ms** (`2066–2530 ms`; native reload `0.97–1.06 s`) |
| **Enter Play Mode — `WithDomainReload`** | **833.5 ms** (`800–1009 ms`; exit `161.8 ms`) | **1391.0 ms** (`1298–1633 ms`; exit `188.8 ms`) |
| **Enter Play Mode — `DisableDomainReload`** (Unity 7 default) | **50.6 ms** (`48.9–53.2 ms`; exit `63.9 ms`) | **48.3 ms** (`48.2–52.7 ms`; exit `61.7 ms`) |

- **CI leak gate:** Pass `-enable-alc-leak-detection` to EditMode and in-editor PlayMode test runs (`~1–2 s` overhead). Unity forces a final reload + 5 GC/finalizer passes, writes `Logs/ALCLeaks-<pid>-<timestamp>.json` with exact `PathToRoot` and `Root`, and exits with **`EXIT=3`** on any disallowed leak. Use `-enable-alc-leak-detection each-reload` to pinpoint the offending test/cycle. Reserve `-record-managed-allocation-callstacks 2` for targeted debugging only (slowed reloads to `~90 s` each).
- **`AssemblyLoadContext.All` pitfall:** `AssemblyLoadContext.All` removes a collectible ALC the moment `Unload()` starts, even when it is pinned on the heap (reported `userAlcs=1` while 3 leaked ALCs remained alive). Always use `-enable-alc-leak-detection` or a `WeakReference`.
- **Observed leaks:** Framework core (`308/308` `Internal.Tests` + PlayMode) had **`0` leaks** (`EXIT=0`). Deliberate `AppDomain.CurrentDomain.ProcessExit` subscription leaked `+1 ALC/cycle` (`EXIT=3`) and dropped to `0` (`EXIT=0`) when unsubscribed in `AssemblyReloadEvents.beforeAssemblyReload`. Unity's own `com.unity.purchasing@5.5.0`, `com.unity.services.*`, and `com.unity.collab-proxy@2.14.0` leaked **89 identities** (`TimerQueue`, `AppDomain::s_domain`, `EXIT=3`) until removed from `manifest.json`.
- **Static state & reload discipline:** A `static` field inside `User #N` does not leak an ALC; only roots in `Default` (`AppDomain`, `TimerQueue`, ThreadPool, `GCHandle`, native callbacks) do. Under `DisableDomainReload`, static state persists across Play Mode runs — reset explicitly (`[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]` / `[AutoStaticsCleanup]`; note `GeneratedScopeRegistry.Unregister` still needs to clear `_variantRoots`). `DefaultWebSocket` and `NativeWebRtcPeer` (`GCHandle` / `CancellationTokenSource`) need live Unity 7 reload tests.

---

## 4. CoreCLR vs. WebGL IL2CPP (`Optimize Size`) Benchmarks & Build Size

**Core rule:** Never extrapolate desktop CoreCLR JIT microbenchmarks to WebGL IL2CPP `Optimize Size`. Several CoreCLR wins regressed severely in stripped WebGL WASM (`7000.0.0b1`, `aggressive-lean`, `gzip -9`, headless Chromium smoke `0` errors, identical grand checksum `17178005743879`).

| Candidate | Desktop CoreCLR (steady median, alloc) | WebGL Δ WASM / Δ Total gzip | WebGL IL2CPP Runtime | Verdict |
|---|---|---:|---|---|
| **`CollectionsMarshal.AsSpan`** (`ScopeRegistrations`) | `-18.8%` (`17.9 -> 14.5 ns`), `0 B` | `-0.02` / **`-0.03 KiB`** (shared) | **`-58.3%`** (`120.0 -> 50.0 ns`) | **Adopt (Unity 7)**; never on callback-invoking lists (`ModifiableList`, `EventSource`, `Lifetime.Terminate`, `Updater`) |
| **`CollectionsMarshal.GetValueRefOrAddDefault`** (`NetworkObjectsCollection`, `HeapSnapshotCollector`) | `-22.9%` (`932 -> 718 ns`) / `-45.8%` (`51.9 -> 28.2 us`) | `-0.02` / **`-0.03 KiB`** (client) | **`-43.5%`** (`39.1 -> 22.1 us`) | **Adopt** (`HeapSnapshotCollector` now on backend; `NetworkObjectsCollection` on Unity 7) |
| **1-member `static abstract` `IGeneratedScope`** (`ContainerGenerator`, 20 scopes) | Cold reg `-67.2%` (`3.02 -> 0.99 ms`, `-2,728 B`); removes `20` `<>c`, `-40` methods, `-40` fields, `-980 B` IL, `Delegate.Method` | `-0.51` / **`-0.74 KiB`** (`-0.22 KiB` metadata) | Steady Registry `+8.5%` (`295 -> 320 ns`) | **Adopt (Unity 7 / `net10.0`)** — shrinks WASM & metadata as scope count grows |
| **`SessionTickets.TryRead`** (`ReadOnlySpan<char>.Split`) | `-5.6%` (`968 -> 914 ns`), `368 B -> 0 B` | N/A (backend only) | N/A (backend only) | **Adopt now (backend `net10.0`)** |
| **`[InlineArray(256)]`** (`WebRtcFraming` pattern) | `-49.4%` (`22.0 -> 11.1 ns`), `272 B -> 0 B` | `+0.08` / `+0.22 KiB` | **`-63.2%`** (`190.0 -> 70.0 ns`) | **Defer** until `WebRtcFraming` accepts `ReadOnlySpan<byte>` instead of `Action<byte[]>` |
| **`LocalSessionServer.FindByTicket`** (`Span.Split`) | `-72.1%` (`200.8 -> 56.0 ns`), `416 B -> 0 B` | `+3.02` / `+4.12 KiB` (combined) | `+1.5%` (`3,230 -> 3,280 ns`, neutral) | **Defer** (warm offline/P2P path only) |
| **`TelemetryGlCallErrorLines`** (`ReadOnlySpan<char>.Split`) | `-20.8%` (`973 -> 771 ns`), `4,128 B -> 1,064 B` | `+3.02` / `+4.12 KiB` (combined) | **`2.05x` slower** (`12,650 -> 25,950 ns`) | **Reject on WebGL** (`SpanSplitEnumerator` scalar fallback under `Optimize Size`) |
| **`TelemetryTextCleaner`** (`Dictionary.GetAlternateLookup<ReadOnlySpan<char>>`) | `-36.7%` (`76.7 -> 48.6 ns`), `536 B -> 0 B` | `+3.02` / `+4.12 KiB` (combined) | **`14.4x` slower** (`410 -> 5,895 ns`) | **Reject on WebGL** (`IAlternateEqualityComparer` not devirtualized under `Optimize Size`) |
| **`FrozenDictionary` / `FrozenSet`** (`GeneratedScopeRegistry`, `LocalizationTable`) | Lookup `-19%` to `-49%`; ctor `3.1x–5.5x` slower | `+17.47` / **`+33.25 KiB`** (`+18.50 KiB` metadata) | Lookup `-22%` (`45 -> 35 ns`), ctor **`7x` slower** (`100 -> 700 us`), **`1.7 ms`** freeze stall | **Reject on WebGL** (`+33.25 KiB` download + startup stalls for `-10 ns/op`) |

### Synchronous container build in the Unity 7 editor

The generated registry now uses `IGeneratedScope.Create(in ScopeBuild)`. The earlier 20-scope experiment
above measured factory registration at startup. The following measurements cover a warmed build with the
registry already populated.

[EntityAllocationTests](../client/core/Tests/Editor/Container/Benchmarks/EntityAllocationTests.cs) runs on
`7000.0.0b1` in EditMode with container diagnostics off. One service takes `WithParameter(42)`, one existing
target receives it through `[Inject]`, and the builder registers its event loop. Each figure is the minimum
per-thread allocation delta across 32 iterations on Linux x64. The baseline uses the same installer on `d3a10fa5`.

| Operation | Baseline | Stack build |
|---|---:|---:|
| Installer and event loop registration on existing builders | 112 B | 0 B |
| `ScopeContainer.Create` including the lifetime link | 400 B | 344 B |
| Registration and creation combined | 512 B | 344 B |
| Direct generated constructor with the same lifetime link | — | 344 B |

Creating the two builders and the event loop separately costs 168 B in the current implementation.
The control constructs the same container, service, view injector and child lifetime. Matching the control
means no extra allocation for dispatch, parameter binding or finding injection targets in this graph.
The first use of a pool, larger graphs, a value requested as an interface, and collections that services
retain can all allocate. The table excludes loading, setup and teardown. WebGL allocation sizes remain unmeasured.

---

## 5. WebGL Compatibility Analyzer Rules (`FWR007`–`FWR009`)

Symbol-based Roslyn `DiagnosticAnalyzer` (`netstandard2.0`, Roslyn `4.3.0`) validated on `97/97` fixtures (`UNITY_WEBGL`, `UNITY_EDITOR`, `UNITY_STANDALONE`, `UNITY_WEBGL+UNITY_EDITOR`) and a read-only scan of `1,019` framework runtime/shared files (`11` real hits — all in unguarded `client/modules/network/Runtime/Sockets/DefaultWebSocket.cs`, `0` false positives).

| Rule | Default Severity | Catches | Safe WebGL Alternative |
|---|---|---|---|
| **`FWR007`** | **Error** | Unsupported threading/TPL/timers/async I/O: `Task.Run`, `TaskFactory.StartNew`, `Task.Delay`, `ThreadPool.*`, `Thread`, `System.Threading.Timer`, timeout `CancellationTokenSource(int/TimeSpan)` & `CancelAfter`, `Parallel.*`, PLINQ (`AsParallel`), `FileStream.*Async`, `UniTask.RunOnThreadPool` / `SwitchToThreadPool` / `Run` | `UniTask.Delay` / `UniTask.Yield` (PlayerLoop), `Awaitable`, parameterless `new CancellationTokenSource()`, synchronous `FileStream` on `MEMFS`, or `#if !UNITY_WEBGL \|\| UNITY_EDITOR` |
| **`FWR008`** | **Error** | Unsupported .NET networking: `HttpClient` / `HttpClientHandler` / `SocketsHttpHandler`, `WebRequest` / `WebClient`, `System.Net.Sockets` (`Socket`, `TcpClient`, `UdpClient`, `NetworkStream`), `System.Net.Dns`, `ClientWebSocket` | `UnityWebRequest`, framework `JsWebSocket`, JS `fetch` / WebRTC plugin, or `#if !UNITY_WEBGL \|\| UNITY_EDITOR` |
| **`FWR009`** | **Warning** | Blocking waits on single-threaded browser loop: `Task.Wait` / `WaitAll` / `WaitAny`, `Task<T>.Result`, explicit `GetAwaiter().GetResult()`, `WaitHandle.Wait*`, `Thread.Sleep` / `Join`, `ManualResetEventSlim.Wait`, `SemaphoreSlim.Wait` (`await task` is clean) | `await` with `UniTask` / `Awaitable` |

- **Activation:** `framework_rules.webgl_compat` defaults to `auto` (active when `UNITY_WEBGL && !UNITY_EDITOR`; skips `*.Editor`, `Editor/`, tests/benchmarks, and third-party code). Set `framework_rules.webgl_compat = true` in `.editorconfig` for `dotnet build` / CI checks.
- **Guard pattern:** Wrap desktop/editor-only runtime types (e.g. `DefaultWebSocket.cs`, `NetTelemetryHttp.cs`) in `#if !UNITY_WEBGL || UNITY_EDITOR`.
