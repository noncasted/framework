---
name: webgl-cut
description: Profile-guided symbol-aware WebGL WASM cutting, lossless global-metadata.dat repacking (v2) and automated parallel browser verification for any framework game (`tools/framework/tools/scripts/webgl-cut/`). Protects 100% of game, framework, Emscripten/DOM and IL2CPP RuntimeInvoker code (`engine-bcl-1hop`), strips uncalled UnityEngine.*, .NET BCL and native C++ engine code, runs second-pass dead-data zeroing, emits reproducible bare release builds, and verifies traps, audio, boot spans and visual motion. Use when cutting a WebGL build for size, configuring `.claude/webgl-cut.json` or a game suite adapter, resolving a `WASM_TRAP_COLD_ID`, or running `/webgl-cut`.
---

# WebGL Cut

Shared framework pipeline in `tools/framework/tools/scripts/webgl-cut/` (core engine & canonical policy in `tools/framework/client/measurements/tools/{wasm_cut.py,wasm_cut_policy.json,data_repack.py}`).

```bash
WC=tools/framework/tools/scripts/webgl-cut
```

## Policy (`engine-bcl-1hop`, default)

- **Always protected:** 100% of game assemblies, 100% of framework assemblies, Emscripten/DOM event callbacks, IL2CPP `RuntimeInvoker_*` (called indirectly via function tables), Apple GPU / WebKit WebGL2 roughness LUT (`NHxRoughness`), mobile `PlayerPrefs` native hooks, plus 1-hop direct callees and the game's portable `retained-symbols.json`.
- **Stripped:** uncalled `UnityEngine.*`, `.NET BCL`, and Unity C++ engine functions not reached during automated profiling.
- **Never ship `--strip-scope all`:** stripping unprofiled game/framework functions causes rare gameplay/mobile branch traps in production. Keep `engine-bcl-1hop` (or `engine-bcl` for unbounded transitive closure).

## Wiring a game (`.claude/webgl-cut.json`)

Place project values in `<game>/.claude/webgl-cut.json` (no game code or paths in the framework):

```json
{
  "adapter": "tools/scripts/webgl_size/game_suite.mjs",
  "symbolRegistry": "tools/scripts/webgl_size/retained-symbols.json",
  "exportCmd": ["bash", "tools/scripts/webgl_size/control.sh", "{rev}", "{platform}", "lean", "{export}"],
  "packCmd": ["python3", "tools/scripts/webgl_size/lean.py", "{export}", "{packed}"],
  "postStripCmd": null,
  "clusterUrl": "http://127.0.0.1:7401/ready",
  "budget": 3800000,
  "concurrency": 8,
  "bareVerifyGroups": "boot,tutorial,campaign,menus,lifecycle,faults"
}
```

### Suite adapter contract (ESM module)

The game adapter exports:
- `ALL_GROUPS`: array of scenario group names (e.g. `['boot', 'tutorial', 'gameplay', 'menus', 'lifecycle', 'multiplayer', 'faults']`).
- `detectPlatform(buildDir)`: returns platform string.
- `buildPlan(platform, mode, ctx)`: returns array of `CaseSpec` (`id`, `group`, `command`, `args`, `browsers`, `serialGroup`, `visual`, `checkAudio`, `requireBootSpans`, `allowConsoleError`).
- `verifyCaseExtra(item, caseDir, ctx)` *(optional)*: game-specific assertions (verdict files, save persistence, etc.).

**Mobile emulation in training:** any mobile scenario must set a mobile User-Agent (`Emulation.setUserAgentOverride`) and `Emulation.setTouchEmulationEnabled({ enabled: true, maxTouchPoints: 5 })` **before** navigation so mobile-only branches (`AutoFrameRate`, `AdaptiveResolution`, touch controls, `PlayerPrefs`) are profiled automatically.

## Common commands (from the game root)

Production defaults are **on by default**: `engine-bcl-1hop`, `--release-bare`, `--persist-registry`, `--negative-check`, `BINARYEN_CORES=min(6, cpus)`, and auto `--out builds/<platform>-cut-<timestamp>` (override with `--out`, `--no-release-bare`, `--no-persist-registry`, `--no-negative-check`, or `.claude/webgl-cut.json`).

```bash
# Full end-to-end cut, auto-converge, bare release, reproducibility check, and negative self-test
python3 "$WC/pipeline.py" --platform crazygames

# Reuse an existing packed build + coverage profile (fast iteration)
python3 "$WC/pipeline.py" \
  --platform crazygames \
  --reuse-packed builds/e2e/packed \
  --reuse-profile builds/e2e/observed.profile \
  --out builds/cut-v2 \
  --strip-scope engine-bcl-1hop \
  --release-bare \
  --negative-check

# Resolve a __cold_id trap index from a real device or browser console
python3 "$WC/symbols.py" resolve builds/e2e/packed <cold_id>
```

## Mandatory real-device gate

Before shipping a cut build to production, verify the indexed build (`round-1`) on **real Android Chrome and real iOS/iPadOS Safari** using the `device-lab` skill (Apple Metal / Mali / Adreno drivers can hit GPU-specific Unity WebGL2 branches that headless desktop Chromium never executes). Any `WASM_TRAP_COLD_ID=<id>` resolves via `symbols.py resolve`; add game/BCL symbols to the game's `retained-symbols.json`, and universal engine/GPU patterns to `tools/framework/client/measurements/tools/wasm_cut_policy.json`.
