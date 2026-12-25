"""Snapshot extraction and interleaved A/B stand/thermal orchestration for perf-gate."""
from __future__ import annotations

from datetime import datetime, timezone
import json
import math
from pathlib import Path
import subprocess
import sys
from typing import Any, Callable, Sequence

import schema

GATE_DIR = Path(__file__).resolve().parent
STAND_DIR = GATE_DIR.parent / 'stand'
THERMAL_SCRIPT = GATE_DIR.parent / 'thermal' / 'thermal.py'
DEFAULT_STAND_END_SEC = 15.0
ExecFn = Callable[[Sequence[str]], subprocess.CompletedProcess[str]]


class EnvNoisyError(RuntimeError):
    """Raised when host load is too high or USB device is thermally hot (maps to EXIT_ENV_NOISY)."""


class RunnerError(RuntimeError):
    """Raised when build artifacts are missing or a stand/runner invocation fails."""


def _default_exec(cmd: Sequence[str]) -> subprocess.CompletedProcess[str]:
    return subprocess.run(list(cmd), text=True, capture_output=True, check=False)

def _utc_now() -> str:
    return datetime.now(timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ')

def _read_json(path: Path) -> Any:
    if not path.exists():
        raise FileNotFoundError(f'file not found: {path}')
    return json.loads(path.read_text(encoding='utf-8'))


def measure_download_kib(build_dir: str | Path) -> tuple[float, dict[str, float]]:
    """Measure WebGL download size in KiB from a build directory (prefers .br, then .gz, then raw)."""
    try:
        chosen = schema.discover_build_artifacts(build_dir)
    except (FileNotFoundError, ValueError) as exc:
        raise RunnerError(str(exc)) from exc
    breakdown = {name: round(p.stat().st_size / 1024.0, 2) for name, p in sorted(chosen.items())}
    return round(sum(p.stat().st_size for p in chosen.values()) / 1024.0, 2), breakdown


def _device_name_from_stand(summary: dict[str, Any]) -> str:
    args = summary.get('args')
    if isinstance(args, list):
        for i, tok in enumerate(args):
            if tok == '--device' and i + 1 < len(args) and isinstance(args[i + 1], str):
                return args[i + 1]
    dev = summary.get('device')
    if isinstance(dev, str) and dev.strip():
        return dev
    if isinstance(dev, dict) and 'width' in dev and 'height' in dev:
        return f"{dev['width']}x{dev['height']}"
    return 'stand'


def _opt_float(value: Any, name: str) -> float | None:
    if value is None:
        return None
    if isinstance(value, bool) or not isinstance(value, (int, float, str)):
        raise ValueError(f'{name}: expected finite number, got {value!r}')
    try:
        parsed = float(value)
    except ValueError as exc:
        raise ValueError(f'{name}: expected finite number, got {value!r}') from exc
    if not math.isfinite(parsed):
        raise ValueError(f'{name}: expected finite number, got {value!r}')
    return parsed


def extract_from_stand_summary(
    summary_path: str | Path, build_dir: str | Path, *,
    git_sha: str | None = None, build_id: str | None = None, scenario: str = 'default',
) -> schema.PerfSnapshot:
    """Normalize a web-bench/stand summary.json + build directory into a PerfSnapshot."""
    path = Path(summary_path)
    data = _read_json(path)
    if not isinstance(data, dict):
        raise ValueError(f'{path}: expected JSON object')
    if data.get('error'):
        raise RunnerError(f'{path}: stand run failed: {data["error"]}')

    boot, ft, heap = data.get('boot'), data.get('frameTimes'), data.get('wasmHeap')
    if not isinstance(boot, dict) or boot.get('totalMs') is None:
        raise ValueError(f'{path}: missing boot.totalMs in stand summary')
    if not isinstance(ft, dict) or ft.get('p95') is None:
        raise ValueError(f'{path}: missing frameTimes.p95 in stand summary')
    if not isinstance(heap, dict) or heap.get('peakTotalMB') is None:
        raise ValueError(f'{path}: missing wasmHeap.peakTotalMB in stand summary')

    download_kib, download_files = measure_download_kib(build_dir)
    spans = boot.get('spans') if isinstance(boot.get('spans'), dict) and boot.get('spans') else None
    env: dict[str, Any] = {'source': 'stand'}
    for src, dst in (('cpu', 'cpu_throttle'), ('angle', 'angle')):
        if data.get(src) is not None:
            env[dst] = data[src]
    for src, dst in (('loadBefore', 'load_before'), ('loadAfter', 'load_after')):
        if (lv := _opt_float(data.get(src), f'{path}:{src}')) is not None:
            env[dst] = lv

    return schema.PerfSnapshot(
        timestamp=str(data.get('ended') or data.get('started') or _utc_now()),
        git_sha=git_sha or 'unknown', build_id=build_id or Path(build_dir).name or 'build',
        device=_device_name_from_stand(data), scenario=scenario, samples=1,
        metrics=schema.Metrics(
            download_kib=download_kib, boot_ms=boot['totalMs'], frame_p95_ms=ft['p95'],
            peak_wasm_heap_mib=heap['peakTotalMB'], frame_p50_ms=ft.get('p50'),
            frame_p99_ms=ft.get('p99'), peak_wasm_used_mib=heap.get('peakUsedMB'),
            boot_spans_ms=spans, download_files_kib=download_files,
        ),
        env=env,
    )


def _boot_from_startup_spans(raw: Any) -> tuple[float | None, dict[str, float] | None]:
    if not isinstance(raw, list) or not raw:
        return None, None
    spans: dict[str, float] = {}
    starts, ends = [], []
    for item in raw:
        if not isinstance(item, dict) or not isinstance(item.get('name'), str):
            continue
        dur = item.get('duration')
        if dur is None and isinstance(item.get('start'), (int, float)) and isinstance(item.get('end'), (int, float)):
            dur = float(item['end']) - float(item['start'])
            starts.append(float(item['start']))
            ends.append(float(item['end']))
        if isinstance(dur, (int, float)) and dur >= 0:
            spans[item['name']] = round(float(dur), 2)
    if not spans:
        return None, None
    return (round(max(ends) - min(starts), 2) if starts and ends else round(sum(spans.values()), 2)), spans


def extract_from_webgl_cut_report(
    report_path: str | Path, build_dir: str | Path | None = None, *,
    git_sha: str | None = None, build_id: str | None = None, device: str = 'webgl-cut', scenario: str = 'validate',
) -> schema.PerfSnapshot:
    """Normalize a webgl-cut suite-report.json (+ case run.json/startup.json) into a PerfSnapshot."""
    path = Path(report_path)
    data = _read_json(path)
    if not isinstance(data, dict) or 'summary' not in data or 'cases' not in data:
        raise ValueError(f'{path}: not a webgl-cut suite-report.json')
    if data['summary'].get('failed', 0) > 0:
        raise RunnerError(f'{path}: webgl-cut suite had {data["summary"]["failed"]} failed case(s)')

    if build_dir is not None:
        resolved_build = Path(build_dir)
    else:
        raw_build = data.get('build')
        if not isinstance(raw_build, str) or not raw_build.strip():
            raise ValueError(f'{path}: missing non-empty build path (pass --build or set report.build)')
        resolved_build = Path(raw_build)
    download_kib, download_files = measure_download_kib(resolved_build)
    emb = data.get('metrics') if isinstance(data.get('metrics'), dict) else {}
    boot_ms, boot_spans = emb.get('boot_ms'), emb.get('boot_spans_ms')
    frame_p95, peak_heap, peak_used = emb.get('frame_p95_ms'), emb.get('peak_wasm_heap_mib'), emb.get('peak_wasm_used_mib')

    for case in data.get('cases', []):
        if not (cid := case.get('id')):
            continue
        cdir = path.parent / cid
        if boot_ms is None and (cdir / 'startup.json').exists():
            boot_ms, boot_spans = _boot_from_startup_spans(_read_json(cdir / 'startup.json'))
        if (cdir / 'run.json').exists():
            run_data = _read_json(cdir / 'run.json')
            if isinstance(hv := run_data.get('wasmTotalMB', run_data.get('wasmHeapMB')), (int, float)):
                peak_heap = max(peak_heap or 0.0, float(hv))
            if isinstance(uv := run_data.get('wasmUsedMB'), (int, float)):
                peak_used = max(peak_used or 0.0, float(uv))
            ft_p95 = run_data.get('frameP95Ms')
            if ft_p95 is None and isinstance(run_data.get('frameTimes'), dict):
                ft_p95 = run_data['frameTimes'].get('p95')
            if isinstance(ft_p95, (int, float)):
                frame_p95 = max(frame_p95 or 0.0, float(ft_p95))

    for label, val in (('boot_ms', boot_ms), ('frame_p95_ms', frame_p95), ('peak_wasm_heap_mib', peak_heap)):
        if val is None:
            raise ValueError(f'{path}: missing required metric {label} in suite-report/case artifacts')
    return schema.PerfSnapshot(
        timestamp=str(data.get('timestamp') or _utc_now()),
        git_sha=git_sha or str(data.get('wasm') or 'unknown')[:12],
        build_id=build_id or str(data.get('platform') or resolved_build.name),
        device=device, scenario=scenario, samples=1,
        metrics=schema.Metrics(
            download_kib=download_kib, boot_ms=boot_ms, frame_p95_ms=frame_p95,
            peak_wasm_heap_mib=peak_heap, peak_wasm_used_mib=peak_used,
            boot_spans_ms=boot_spans, download_files_kib=download_files,
        ),
        env={'source': 'webgl-cut', 'mode': data.get('mode', 'validate')},
    )


def check_host_quiet(max_load: float | None = None, timeout: int = 0, *, exec_fn: ExecFn | None = None) -> None:
    """Verify host load is below threshold via stand/quiet.sh; raise EnvNoisyError if busy."""
    cmd = [str(STAND_DIR / 'quiet.sh'), '--timeout', str(timeout)]
    if max_load is not None:
        cmd.extend(['--max', str(max_load)])
    res = (exec_fn or _default_exec)(cmd)
    if res.returncode != 0:
        raise EnvNoisyError(f'host load check failed (exit {res.returncode}): {(res.stderr or res.stdout).strip()}')

def check_device_thermal(usb_device: str, *, exec_fn: ExecFn | None = None) -> dict[str, Any]:
    """Check USB device thermal state via thermal.py check; raise EnvNoisyError on exit 3 (hot)."""
    res = (exec_fn or _default_exec)([sys.executable, str(THERMAL_SCRIPT), '--device', usb_device, 'check'])
    if res.returncode == schema.EXIT_ENV_NOISY:
        raise EnvNoisyError(f'USB device {usb_device} is hot: {(res.stdout or res.stderr).strip()}')
    if res.returncode == schema.EXIT_CONFIG:
        raise schema.ConfigError(f'thermal config error for {usb_device}: {(res.stderr or "").strip()}')
    if res.returncode != 0:
        raise RunnerError(f'thermal check failed for {usb_device} (exit {res.returncode}): {(res.stderr or "").strip()}')
    return json.loads(res.stdout) if res.stdout.strip() else {'cold': True}

def _guard_env(max_load: float | None, usb_device: str | None, allow_noisy: bool, exec_fn: ExecFn | None) -> None:
    if not allow_noisy:
        check_host_quiet(max_load=max_load, exec_fn=exec_fn)
        if usb_device:
            check_device_thermal(usb_device, exec_fn=exec_fn)


def _stand_common_args(
    device: str, end_seconds: float, project_dir: str | Path | None,
    config_path: str | Path | None, extra_args: Sequence[str],
) -> list[str]:
    if isinstance(end_seconds, bool) or not math.isfinite(end_seconds) or end_seconds <= 0:
        raise ValueError(f'--end must be a positive number of seconds, got {end_seconds!r}')
    end_tok = str(int(end_seconds)) if float(end_seconds).is_integer() else str(end_seconds)
    args = ['--device', device, '--end', end_tok]
    if project_dir is None and config_path is not None and Path(config_path).resolve().parent.name == '.claude':
        project_dir = Path(config_path).resolve().parent.parent
    if project_dir is not None: args.extend(['--project', str(project_dir)])
    if config_path is not None: args.extend(['--config', str(config_path)])
    args.extend(extra_args)
    return args

def run_stand_single(
    build_dir: str | Path, out_dir: str | Path, *, runs: int = 1, device: str = 'mali-g52',
    end_seconds: float = DEFAULT_STAND_END_SEC, project_dir: str | Path | None = None,
    config_path: str | Path | None = None, max_load: float | None = None, usb_device: str | None = None,
    extra_args: Sequence[str] = (), git_sha: str | None = None, build_id: str | None = None,
    scenario: str = 'default', allow_noisy: bool = False, exec_fn: ExecFn | None = None,
) -> list[schema.PerfSnapshot]:
    """Run web-bench/stand/run.mjs N times for one build and extract PerfSnapshots."""
    stand_args = _stand_common_args(device, end_seconds, project_dir, config_path, extra_args)
    _guard_env(max_load, usb_device, allow_noisy, exec_fn)
    run, out_root, snaps = exec_fn or _default_exec, Path(out_dir), []
    for i in range(1, runs + 1):
        run_out = out_root / f'run_{i}'
        res = run(['node', str(STAND_DIR / 'run.mjs'), '--build', str(build_dir), '--out', str(run_out), *stand_args])
        if res.returncode != 0:
            raise RunnerError(f'stand run {i} failed (exit {res.returncode}): {(res.stderr or res.stdout).strip()}')
        snaps.append(extract_from_stand_summary(run_out / 'summary.json', build_dir, git_sha=git_sha, build_id=build_id, scenario=scenario))
    return snaps

def run_ab_stand(
    base_build: str | Path, head_build: str | Path, out_dir: str | Path, *, runs: int = 3, device: str = 'mali-g52',
    end_seconds: float = DEFAULT_STAND_END_SEC, project_dir: str | Path | None = None,
    config_path: str | Path | None = None, max_load: float | None = None, usb_device: str | None = None,
    extra_args: Sequence[str] = (), base_sha: str | None = None, head_sha: str | None = None,
    scenario: str = 'default', allow_noisy: bool = False, exec_fn: ExecFn | None = None,
) -> tuple[list[schema.PerfSnapshot], list[schema.PerfSnapshot]]:
    """Run interleaved A/B stand series via stand/batch.sh and extract base/head PerfSnapshot lists."""
    stand_args = _stand_common_args(device, end_seconds, project_dir, config_path, extra_args)
    _guard_env(max_load, usb_device, allow_noisy, exec_fn)
    out_root = Path(out_dir)
    cmd = [
        str(STAND_DIR / 'batch.sh'), '--out', str(out_root),
        '--variant', f'base:{base_build}', '--variant', f'head:{head_build}', '--runs', str(runs),
    ]
    if max_load is not None: cmd.extend(['--max-load', str(max_load)])
    cmd.extend(['--', *stand_args])
    res = (exec_fn or _default_exec)(cmd)
    if res.returncode != 0:
        raise RunnerError(f'batch.sh failed (exit {res.returncode}): {(res.stderr or res.stdout).strip()}')
    base_snaps = [extract_from_stand_summary(out_root / f'base_{i}' / 'summary.json', base_build, git_sha=base_sha, build_id='base', scenario=scenario) for i in range(1, runs + 1)]
    head_snaps = [extract_from_stand_summary(out_root / f'head_{i}' / 'summary.json', head_build, git_sha=head_sha, build_id='head', scenario=scenario) for i in range(1, runs + 1)]
    return base_snaps, head_snaps
