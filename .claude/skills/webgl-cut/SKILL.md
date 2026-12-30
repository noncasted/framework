---
name: webgl-cut
description: Profile-guided symbol-aware WebGL WASM cutting, lossless global-metadata.dat repacking (v2), automatic player runtime hardening, static boundary verification, and automated parallel browser verification for any framework game (`tools/framework/tools/scripts/webgl-cut/`). Protects 100% of game, framework, Emscripten/DOM, IL2CPP RuntimeInvoker, and anonymous thunk code with unbounded game/framework call-graph closure (`engine-bcl-1hop`), enforces static boundary and bare-export gates, guards storage/WebAudio load crashes (`harden.py`), runs second-pass dead-data zeroing, emits reproducible bare release builds, and verifies traps, audio, boot spans, WASM heap budgets, and visual motion. Use when cutting a WebGL build for size, configuring `.claude/webgl-cut.json` or a game suite adapter, resolving a `WASM_TRAP_COLD_ID` or Chrome/Safari WASM stack, or running `/webgl-cut`.
---

# WebGL Cut

Shared framework pipeline in `tools/framework/tools/scripts/webgl-cut/` (core engine & canonical policy in `tools/framework/client/measurements/tools/{wasm_cut.py,wasm_cut_policy.json,data_repack.py}`).

**Consolidated crash postmortem & prevention catalog:** `tools/framework/tools/scripts/webgl-cut/WEBGL_CRASH_CATALOG.md` (read before touching stripping policies, `.jslib` plugins, or adding a new game adapter).

```bash
WC=tools/framework/tools/scripts/webgl-cut
```

## Policy & Safety Gates (`engine-bcl-1hop`, default)

- **Always protected:**
  - `100%` of `game`, `framework`, `emscripten`, `il2cpp` (`RuntimeInvoker_*`), and `anonymous` thunk functions.
  - **Unbounded direct-call closure** (`closureDepthByCategory: {"game": -1, "framework": -1}`) from all game and framework roots (prevents multi-hop cold BCL/Unity helper traps such as `Int32::Parse`, `IBinary(Integer|Float)ParseAndFormatInfo`, score encryption, DST boundaries), while keeping `1`-hop closure for `emscripten`/`il2cpp`.
  - **All WASM exports** (`kind == 0`: `SetFullscreen`, `SendPasteEvent`, `GetMetricsInfo`, `RefreshHeadingUpdatesEnabled`, etc.) retained unconditionally in both `strip.py` and `wasm_cut.py`.
  - **Universal engine/BCL patterns** matched against both `name` and `signature`: exception/stacktrace/logging (`Exception`, `StackTrace`, `RuntimeType::GetMethods`, `BindingsAllocator_CUSTOM_AllocateCoreString`), engine shutdown (`ApplicationWantsToQuit`, `ApplicationQuit_UnmanagedCallers`, `::MainThreadCleanup(`, `::RemoveFromManager(`), GC finalizers (`::Finalize()`), coroutines (`MonoBehaviour_CUSTOM_*Coroutine*`, `YieldInstruction`), `UnityWebRequest`/`DownloadHandler`, `MarshallingAccessor`, `webgl::`/`ScreenManagerWebGL::`/`LocalFileSystemWebGL::`, `GfxDeviceGLES::HandleInvalidState`, `NHxRoughness`, `PlayerPrefs`, deep-link/quality callbacks, and `IBinary(Integer|Float)ParseAndFormatInfo`.
- **Automatic static & release gates:**
  - `strip.py:verify_boundaries`: fails the cut before optimization if any WASM export (or 1–2 hop callee), `framework.js` `SendMessage` target (or 1-hop callee), `game`/`framework` direct callee, or critical cleanup/finalizer/coroutine hook is stripped.
  - `harden.py` (default on, `--no-harden` to opt out): idempotently patches Unity `loader.js` (`window.indexedDB` / `window.caches` `SecurityError` guard for Brave/Firefox ETP/Safari ITP) and `framework.js` (`WEBAudio.audioContext.decodeAudioData` Promise rejection + silent buffer fallback).
  - `pipeline.py:verify_bare_exports`: asserts that `ship/Build/*.wasm.br` has **0 diagnostic exports** (`__cold_id`, `__write_profile`).
- **Never ship `--strip-scope all`:** stripping unprofiled game/framework functions causes rare gameplay/mobile branch traps in production. Keep `engine-bcl-1hop` (or `engine-bcl`).

## Wiring a game (`.claude/webgl-cut.json`)

Place project values in `<game>/.claude/webgl-cut.json` (no game code or paths in the framework):

```json
{
  "adapter": "tools/scripts/webgl_size/game_suite.mjs",
  "symbolRegistry": "tools/scripts/webgl_size/retained-symbols.json",
  "protectAllShapes": true,
  "shapesRegistry": "tools/scripts/webgl_size/retained-shapes.txt",
  "exportCmd": ["bash", "tools/scripts/webgl_size/control.sh", "{rev}", "{platform}", "lean", "{export}"],
  "packCmd": ["python3", "tools/scripts/webgl_size/lean.py", "{export}", "{packed}"],
  "postStripCmd": null,
  "clusterUrl": "http://127.0.0.1:7401/ready",
  "budget": 3800000,
  "concurrency": 8,
  "bareVerifyGroups": "boot,tutorial,campaign,menus,lifecycle,faults"
}
```

### Optional release patches

Leave `policy` unset to inherit fixes from the canonical policy. Keep symbol and shape registries in the game.
For a first run with `protectAllShapes`, create the configured empty shapes file before training.
Use the following `postStripCmd` array in the game config, keeping only the options the player needs.

```json
["python3", "tools/framework/tools/scripts/webgl-cut/post_strip.py", "{src}", "{dst}",
 "--scene", "Lobby", "--scene", "Arena", "--heap-growth", "18", "--telemetry", "--portal"]
```

- Each `--scene NAME` selects a hashed `NAME.scenes.<hash>.bundle.gz` in the framework content queue. Retry once after ten seconds without headers. Cancellation still wins.
- `--heap-growth N` changes the Unity 7000.0.0b1 geometric growth expression from 20 percent to N (1–19). Measure the game's heap on cold boot before choosing this value.
- `--telemetry` requires the framework crash script in `<script data-telemetry-crash>` and the telemetry module in Unity. Only indexed players report `WasmStrip.Build_<hash>.Function_<index>`. Keep the indexed player, its sibling JSON and the packed symbols together.
- `--portal` also requires `--telemetry`, HTTPS `telemetry-url` metadata, `<script data-startup-trace>` and the boot block from `const bootTags =` through the line before `const loadingCover =`. That block defines `pageStage` and `reportLoadFailure`. For older exports pass `--template PATH` to read the missing handler. The loader then reports failures on hosts that replace index.html.
- The patches check the generated JS layout. Inspect changed Unity glue on mismatch. Games needing a custom content step can call `post_strip.build` with a `content_patch(content_dir, framework_bytes)` callback returning updated bytes and a manifest dictionary.

### Suite adapter contract (ESM module)

The game adapter exports:
- `ALL_GROUPS`: array of scenario group names (e.g. `['boot', 'tutorial', 'gameplay', 'menus', 'lifecycle', 'multiplayer', 'faults']`).
- `detectPlatform(buildDir)`: returns platform string.
- `buildPlan(platform, mode, ctx)`: returns array of `CaseSpec` (`id`, `group`, `command`, `args`, `browsers`, `serialGroup`, `visual`, `checkAudio`, `requireBootSpans`, `allowConsoleError`, optional `maxWasmMB`, optional `maxWasmUsedMB`).
- `verifyCaseExtra(item, caseDir, ctx)` *(optional)*: game-specific assertions (verdict files, save persistence, etc.).

**Mandatory fault & lifecycle coverage for every adapter** (see `WEBGL_CRASH_CATALOG.md` §7):
- Every suite except the forced negative probe runs `gl-no-etc2`, even with a group filter. The runner repeats the first normal `boot` case unless the adapter defines that id. Use the shared `capture.mjs`, inject its source before the loader and save after rendering. The case must actually draw with `WEBGL_compressed_texture_etc` hidden. For ETC2 content, define the case explicitly and verify that Unity decompressed a texture and the game became playable.
- Mobile emulation (`Emulation.setUserAgentOverride` + `Emulation.setTouchEmulationEnabled` **before** navigation) so mobile-only branches (`AutoFrameRate`, `AdaptiveResolution`, touch controls, `PlayerPrefs`) are profiled.
- Privacy-shield storage throws (`window.caches` / `window.indexedDB` `SecurityError`), corrupt cloud save JSON, rejecting `SDK.init()`, rejected `decodeAudioData()`.
- Lazy bundle HTTP 503 + corrupt `Cache API` entry + missing `DecompressionStream` on raw `.bundle.gz` + unrecoverable boot/transition abort showing visible Reload UI (including on bare Portal HTML without `index.html`).
- Constrained WebGL2 float FBO (`getExtension('EXT_color_buffer_[half_]float') -> null`), `WEBGL_lose_context`, `?glcheck` synthetic `GL.recordError`.
- Lifecycle & host boundaries: `unityInstance.Quit()`, `unityInstance.SetFullscreen(1/0)`, `Ctrl+V` paste, `lockPointer` without gesture, non-whitelisted host (`SiteLock`, validate-only), and `maxWasmUsedMB` / `maxWasmMB` heap budget on cold boot.

## Common commands (from the game root)

Production defaults are **on by default**: `engine-bcl-1hop`, `--harden`, `--release-bare`, `--persist-registry`, `--negative-check`, `BINARYEN_CORES=min(6, cpus)`, and auto `--out builds/<platform>-cut-<timestamp>` (override with `--out`, `--no-harden`, `--no-release-bare`, `--no-persist-registry`, `--no-negative-check`, or `.claude/webgl-cut.json`).

```bash
# Full end-to-end cut, hardening, auto-converge, bare release, reproducibility check, and negative self-test
python3 "$WC/pipeline.py" --platform crazygames

# Reuse an existing packed build + coverage profile (fast iteration)
python3 "$WC/pipeline.py" \
  --platform crazygames \
  --reuse-packed builds/e2e/packed \
  --reuse-profile builds/e2e/observed.profile \
  --out builds/cut-v2

# Resolve a __cold_id trap index from a real device or browser console
python3 "$WC/symbols.py" resolve builds/e2e/packed <cold_id>

# Symbolicate a Chrome or Safari 18 WASM crash stack from production telemetry
python3 "$WC/symbols.py" decode-stack builds/e2e/packed crash.log --cut-build builds/e2e/round-1

# Resolve a telemetry category against its matching indexed build
python3 "$WC/resolve_strip.py" "$CATEGORY" builds/e2e/round-1 builds/e2e/packed

# For portals supplying HTML, package Build and StreamingAssets only.
# Check the startup budget separately. The ZIP command checks release evidence and file hashes.
python3 "$WC/portal_zip.py" builds/e2e builds/portal.zip

# Apply storage/WebAudio hardening standalone to any Unity WebGL build
python3 "$WC/harden.py" builds/my-webgl-build
```

## Mandatory real-device gate

Before shipping a cut build to production, verify the indexed build (`round-1`) on **real Android Chrome and real iOS/iPadOS Safari** using the `device-lab` skill (Apple Metal / Mali / Adreno drivers can hit GPU-specific Unity WebGL2 branches that headless desktop Chromium never executes). Any `WASM_TRAP_COLD_ID=<id>` resolves via `symbols.py resolve`; add game/BCL symbols to the game's `retained-symbols.json`, and universal engine/GPU patterns to `tools/framework/client/measurements/tools/wasm_cut_policy.json`.
