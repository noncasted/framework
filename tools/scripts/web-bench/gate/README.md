# Performance Gate (`web-bench/gate`)

Automated closed-loop performance regression gate for Unity WebGL builds. Compares two builds (or current build against a saved baseline) across four hard metrics with noise/thermal awareness, size and CPU attribution, and production `ClientTelemetry` cohort bridging.

## Exit Codes

| Code | Constant | Meaning |
|------|----------|---------|
| `0` | `EXIT_PASS` | PASS (or WARN without `--strict`) |
| `1` | `EXIT_FAIL` | FAIL (regression above FAIL threshold, or WARN when `--strict` is set) |
| `2` | `EXIT_CONFIG` | Configuration, schema, or CLI usage error |
| `3` | `EXIT_ENV_NOISY` | Noisy host load, excessive run variance, or hot USB device (not a build regression) |

## Default Regression Thresholds

| Metric | Field | WARN | FAIL | Rule |
|--------|-------|------|------|------|
| Download size | `download_kib` | `+1%` or `+25 KiB` | `+3%` or `+50 KiB` | Whichever triggers (OR) |
| Boot time | `boot_ms` | `+5%` | `+10%` | Relative increase |
| Frame P95 | `frame_p95_ms` | `+5%` | `+10%` | Relative increase |
| Peak WASM Heap | `peak_wasm_heap_mib` | `+5%` | `+10%` | Relative increase |

Pass `--strict` to promote `WARN` to exit code `1`.

## `perf-snapshot.json` Schema (`schema_version = 1`)

All numeric fields must be finite and `>= 0`. Missing required fields, `NaN`, `Infinity`, negative values, or wrong types fail fast with `ValueError`.

```json
{
  "schema_version": 1,
  "timestamp": "2026-12-25T10:00:00Z",
  "git_sha": "abc1234",
  "build_id": "web",
  "device": "mali-g52",
  "scenario": "autorun",
  "samples": 3,
  "metrics": {
    "download_kib": 4120.5,
    "boot_ms": 2450.0,
    "frame_p95_ms": 18.4,
    "peak_wasm_heap_mib": 128.0,
    "frame_p50_ms": 14.2,
    "frame_p99_ms": 24.1,
    "peak_wasm_used_mib": 96.5,
    "boot_spans_ms": {
      "Unity: framework to preRun": 310.0,
      "Unity: preRun to runtime": 820.0
    },
    "download_files_kib": {
      "build.wasm.br": 2910.2,
      "build.data.br": 1150.3
    }
  },
  "env": {
    "cpu_throttle": 6,
    "angle": "swiftshader",
    "source": "stand"
  }
}
```

### Required fields
- Top-level: `schema_version` (`1`), `timestamp`, `git_sha`, `build_id`, `device`, `metrics`
- `metrics`: `download_kib`, `boot_ms`, `frame_p95_ms`, `peak_wasm_heap_mib`

### Optional fields
- Top-level: `scenario` (default `"default"`), `samples` (default `1`, integer `>= 1`), `env` (default `{}`)
- `metrics`: `frame_p50_ms`, `frame_p99_ms`, `peak_wasm_used_mib`, `boot_spans_ms`, `download_files_kib`

## Baseline History Store

Snapshots are persisted as newline-delimited JSON (`history.jsonl`) under the configured baseline directory (default `docs/perf/baselines/` in the consumer game repository).

## Game Config Overrides (`.claude/device-lab.json`)

Games may customize thresholds and baseline storage via an optional `perfGate` block in `.claude/device-lab.json`:

```json
{
  "perfGate": {
    "baselineDir": "docs/perf/baselines",
    "strict": false,
    "maxHostLoad": 2.0,
    "maxIqrRatio": 0.15,
    "thresholds": {
      "download_kib": { "warnPct": 1.0, "failPct": 3.0, "warnAbs": 25.0, "failAbs": 50.0 },
      "frame_p95_ms": { "warnPct": 5.0, "failPct": 10.0 }
    }
  }
}
```

## CLI Subcommands (`perf_gate.py`)

- `perf_gate.py snapshot --build <dir> --out <perf-snapshot.json> [options]` — Measure a build on the stand (or normalize an existing stand/`webgl-cut` output) into `perf-snapshot.json` and optionally append to `history.jsonl`.
- `perf_gate.py compare --base <build|snapshot> --head <build|snapshot> [--strict] [--out <dir>]` — Run an interleaved A/B comparison (or compare two snapshots), emit Markdown + JSON report, and run size/CPU attribution on WARN/FAIL.
- `perf_gate.py check --build <dir> [--baseline <snapshot>] [--strict]` — Compare a build against the saved baseline snapshot from `baselineDir`.
- `perf_gate.py bridge --digest <perf-digest.json> [--out <preset.json>]` — Translate a production `ClientTelemetry` cohort digest into local `web-bench/stand` emulation flags and target budgets.
