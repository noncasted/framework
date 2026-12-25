"""Normalized perf-snapshot.json schema, default thresholds, config loading, and JSONL history store.

Exit codes: 0 PASS (or WARN without --strict), 1 FAIL (or WARN with --strict),
2 config/usage error, 3 noisy host or hot device.
"""
from __future__ import annotations

from dataclasses import dataclass, field
import json
import math
from pathlib import Path
from typing import Any

SCHEMA_VERSION = 1
EXIT_PASS, EXIT_FAIL, EXIT_CONFIG, EXIT_ENV_NOISY = 0, 1, 2, 3
DEFAULT_BASELINE_DIR = 'docs/perf/baselines'
DEFAULT_MAX_IQR_RATIO = 0.15

HARD_METRICS = ('download_kib', 'boot_ms', 'frame_p95_ms', 'peak_wasm_heap_mib')
_OPT_FLOATS = ('frame_p50_ms', 'frame_p99_ms', 'peak_wasm_used_mib')
_OPT_MAPS = ('boot_spans_ms', 'download_files_kib')
_GATE_KEYS = frozenset({'thresholds', 'strict', 'baselineDir', 'maxHostLoad', 'maxIqrRatio'})
_THRESHOLD_KEYS = frozenset({'warnPct', 'failPct', 'warnAbs', 'failAbs'})
_ARTIFACT_SUFFIXES = ('.wasm', '.data', '.framework.js')
_COMP_PREFERENCE = ('.br', '.gz', '')


class ConfigError(ValueError):
    """Invalid perf-gate configuration or threshold override."""


def _req_str(value: Any, name: str) -> str:
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f'{name}: expected non-empty string, got {value!r}')
    return value

def _req_int(value: Any, name: str, minimum: int = 0) -> int:
    if isinstance(value, bool) or not isinstance(value, int) or value < minimum:
        raise ValueError(f'{name}: expected integer >= {minimum}, got {value!r}')
    return value

def _req_nonneg(value: Any, name: str) -> float:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ValueError(f'{name}: expected finite number, got {value!r}')
    f = float(value)
    if not math.isfinite(f) or f < 0.0:
        raise ValueError(f'{name}: expected finite number >= 0, got {value!r}')
    return f

def _opt_nonneg(value: Any, name: str) -> float | None:
    return None if value is None else _req_nonneg(value, name)

def _opt_float_map(value: Any, name: str) -> dict[str, float] | None:
    if value is None:
        return None
    if not isinstance(value, dict):
        raise ValueError(f'{name}: expected object mapping string -> number, got {type(value).__name__}')
    return {_req_str(k, f'{name} key'): _req_nonneg(v, f'{name}.{k}') for k, v in value.items()}

def _reject_nan(token: str) -> Any:
    raise ValueError(f'non-finite JSON constant not allowed: {token}')

def discover_build_artifacts(build_dir: str | Path) -> dict[str, Path]:
    """Select WebGL build artifacts (.wasm/.data/.framework.js preferring .br>.gz>raw, plus .loader.js)."""
    root = Path(build_dir)
    if not root.is_dir():
        raise FileNotFoundError(f'build directory not found: {root}')
    scan = root / 'Build' if (root / 'Build').is_dir() else root
    files = sorted(p for p in scan.iterdir() if p.is_file())
    chosen: dict[str, Path] = {}
    for suffix in _ARTIFACT_SUFFIXES:
        for comp in _COMP_PREFERENCE:
            if matches := [p for p in files if p.name.endswith(suffix + comp)]:
                chosen.update({p.name: p for p in matches})
                break
    chosen.update({p.name: p for p in files if p.name.endswith('.loader.js')})
    if not chosen:
        raise ValueError(f'no WebGL build artifacts (.wasm/.data/.framework.js/.loader.js) found in {scan}')
    return chosen


@dataclass(frozen=True)
class MetricThreshold:
    """Regression thresholds for one metric. Pct and abs (when set) are OR-evaluated (whichever triggers)."""
    warn_pct: float
    fail_pct: float
    warn_abs: float | None = None
    fail_abs: float | None = None

    def __post_init__(self) -> None:
        wp, fp = _req_nonneg(self.warn_pct, 'warn_pct'), _req_nonneg(self.fail_pct, 'fail_pct')
        if wp > fp: raise ConfigError(f'warn_pct ({wp}) must be <= fail_pct ({fp})')
        wa, fa = _opt_nonneg(self.warn_abs, 'warn_abs'), _opt_nonneg(self.fail_abs, 'fail_abs')
        if wa is not None and fa is not None and wa > fa:
            raise ConfigError(f'warn_abs ({wa}) must be <= fail_abs ({fa})')
        for k, v in (('warn_pct', wp), ('fail_pct', fp), ('warn_abs', wa), ('fail_abs', fa)):
            object.__setattr__(self, k, v)

    def to_dict(self) -> dict[str, Any]:
        out: dict[str, Any] = {'warnPct': self.warn_pct, 'failPct': self.fail_pct}
        if self.warn_abs is not None: out['warnAbs'] = self.warn_abs
        if self.fail_abs is not None: out['failAbs'] = self.fail_abs
        return out

# Approved defaults: download_kib (+1%/+25KiB WARN, +3%/+50KiB FAIL, OR); others (+5% WARN, +10% FAIL).
DEFAULT_THRESHOLDS: dict[str, MetricThreshold] = {
    'download_kib': MetricThreshold(warn_pct=1.0, fail_pct=3.0, warn_abs=25.0, fail_abs=50.0),
    'boot_ms': MetricThreshold(warn_pct=5.0, fail_pct=10.0),
    'frame_p95_ms': MetricThreshold(warn_pct=5.0, fail_pct=10.0),
    'peak_wasm_heap_mib': MetricThreshold(warn_pct=5.0, fail_pct=10.0),
}

@dataclass(frozen=True)
class GateConfig:
    """Resolved perf-gate configuration (defaults merged with .claude/device-lab.json overrides)."""
    thresholds: dict[str, MetricThreshold] = field(default_factory=lambda: dict(DEFAULT_THRESHOLDS))
    strict: bool = False
    baseline_dir: str = DEFAULT_BASELINE_DIR
    max_host_load: float | None = None
    max_iqr_ratio: float = DEFAULT_MAX_IQR_RATIO

    def __post_init__(self) -> None:
        if not isinstance(self.strict, bool): raise ConfigError(f'strict: expected bool, got {self.strict!r}')
        _req_str(self.baseline_dir, 'baseline_dir')
        _opt_nonneg(self.max_host_load, 'max_host_load')
        _req_nonneg(self.max_iqr_ratio, 'max_iqr_ratio')
        if missing := [m for m in HARD_METRICS if m not in self.thresholds]:
            raise ConfigError(f'thresholds missing required metrics: {", ".join(missing)}')
        if extra := [m for m in self.thresholds if m not in HARD_METRICS]:
            raise ConfigError(f'thresholds has unknown metrics: {", ".join(extra)}')

@dataclass(frozen=True)
class Metrics:
    """Normalized performance metrics for one build/device/scenario measurement."""
    download_kib: float
    boot_ms: float
    frame_p95_ms: float
    peak_wasm_heap_mib: float
    frame_p50_ms: float | None = None
    frame_p99_ms: float | None = None
    peak_wasm_used_mib: float | None = None
    boot_spans_ms: dict[str, float] | None = None
    download_files_kib: dict[str, float] | None = None

    def __post_init__(self) -> None:
        for k in HARD_METRICS: object.__setattr__(self, k, _req_nonneg(getattr(self, k), f'metrics.{k}'))
        for k in _OPT_FLOATS: object.__setattr__(self, k, _opt_nonneg(getattr(self, k), f'metrics.{k}'))
        for k in _OPT_MAPS: object.__setattr__(self, k, _opt_float_map(getattr(self, k), f'metrics.{k}'))

    def to_dict(self) -> dict[str, Any]:
        out: dict[str, Any] = {k: getattr(self, k) for k in HARD_METRICS}
        out.update({k: v for k in _OPT_FLOATS if (v := getattr(self, k)) is not None})
        out.update({k: dict(v) for k in _OPT_MAPS if (v := getattr(self, k)) is not None})
        return out

    @classmethod
    def from_dict(cls, data: Any) -> Metrics:
        if not isinstance(data, dict): raise ValueError(f'metrics: expected object, got {type(data).__name__}')
        for key in HARD_METRICS:
            if key not in data: raise ValueError(f'metrics.{key}: missing required field')
        return cls(**{k: data[k] for k in HARD_METRICS}, **{k: data.get(k) for k in _OPT_FLOATS + _OPT_MAPS})

@dataclass(frozen=True)
class PerfSnapshot:
    """Normalized perf-snapshot.json record."""
    timestamp: str
    git_sha: str
    build_id: str
    device: str
    metrics: Metrics
    scenario: str = 'default'
    samples: int = 1
    schema_version: int = SCHEMA_VERSION
    env: dict[str, Any] = field(default_factory=dict)

    def __post_init__(self) -> None:
        if _req_int(self.schema_version, 'schema_version', minimum=1) != SCHEMA_VERSION:
            raise ValueError(f'schema_version: unsupported version {self.schema_version} (expected {SCHEMA_VERSION})')
        for k in ('timestamp', 'git_sha', 'build_id', 'device', 'scenario'): _req_str(getattr(self, k), k)
        _req_int(self.samples, 'samples', minimum=1)
        if not isinstance(self.metrics, Metrics): raise ValueError(f'metrics: expected Metrics, got {type(self.metrics).__name__}')
        if not isinstance(self.env, dict): raise ValueError(f'env: expected object, got {type(self.env).__name__}')

    def to_dict(self) -> dict[str, Any]:
        return {
            'schema_version': self.schema_version, 'timestamp': self.timestamp, 'git_sha': self.git_sha,
            'build_id': self.build_id, 'device': self.device, 'scenario': self.scenario,
            'samples': self.samples, 'metrics': self.metrics.to_dict(), 'env': dict(self.env),
        }

    @classmethod
    def from_dict(cls, data: Any) -> PerfSnapshot:
        if not isinstance(data, dict): raise ValueError(f'snapshot: expected JSON object, got {type(data).__name__}')
        for key in ('schema_version', 'timestamp', 'git_sha', 'build_id', 'device', 'metrics'):
            if key not in data: raise ValueError(f'{key}: missing required field')
        return cls(
            schema_version=data['schema_version'], timestamp=data['timestamp'], git_sha=data['git_sha'],
            build_id=data['build_id'], device=data['device'], scenario=data.get('scenario', 'default'),
            samples=data.get('samples', 1), metrics=Metrics.from_dict(data['metrics']), env=data.get('env', {}),
        )


def save_snapshot(snapshot: PerfSnapshot, path: str | Path) -> None:
    target = Path(path)
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(json.dumps(snapshot.to_dict(), indent=2, allow_nan=False) + '\n', encoding='utf-8')

def load_snapshot(path: str | Path) -> PerfSnapshot:
    return PerfSnapshot.from_dict(json.loads(Path(path).read_text(encoding='utf-8'), parse_constant=_reject_nan))

def append_history(path: str | Path, snapshot: PerfSnapshot) -> None:
    target = Path(path)
    target.parent.mkdir(parents=True, exist_ok=True)
    with target.open('a', encoding='utf-8') as f:
        f.write(json.dumps(snapshot.to_dict(), separators=(',', ':'), allow_nan=False) + '\n')

def read_history(path: str | Path, limit: int | None = None) -> list[PerfSnapshot]:
    target = Path(path)
    if not target.exists():
        return []
    if limit is not None:
        _req_int(limit, 'limit', minimum=1)
    entries: list[PerfSnapshot] = []
    with target.open('r', encoding='utf-8') as f:
        for lineno, line in enumerate(f, start=1):
            if not (stripped := line.strip()):
                continue
            try:
                entries.append(PerfSnapshot.from_dict(json.loads(stripped, parse_constant=_reject_nan)))
            except (json.JSONDecodeError, ValueError) as exc:
                raise ValueError(f'{target}:{lineno}: invalid history entry: {exc}') from exc
    return entries[-limit:] if limit is not None else entries


def load_gate_config(
    project_dir: str | Path | None = None,
    config_path: str | Path | None = None,
    strict_override: bool | None = None,
) -> GateConfig:
    """Load GateConfig from .claude/device-lab.json's optional `perfGate` block, falling back to defaults."""
    raw_gate: dict[str, Any] = {}
    if config_path is not None:
        cfg_file = Path(config_path)
        if not cfg_file.exists():
            raise ConfigError(f'config file not found: {cfg_file}')
        raw_gate = _read_perf_gate_block(cfg_file)
    elif project_dir is not None and (cfg_file := Path(project_dir) / '.claude' / 'device-lab.json').exists():
        raw_gate = _read_perf_gate_block(cfg_file)
    if unknown := sorted(set(raw_gate) - _GATE_KEYS):
        raise ConfigError(f'perfGate has unknown keys: {", ".join(unknown)}')
    try:
        return GateConfig(
            thresholds=_parse_thresholds(raw_gate.get('thresholds')),
            strict=raw_gate.get('strict', False) if strict_override is None else strict_override,
            baseline_dir=raw_gate.get('baselineDir', DEFAULT_BASELINE_DIR),
            max_host_load=raw_gate.get('maxHostLoad'),
            max_iqr_ratio=raw_gate.get('maxIqrRatio', DEFAULT_MAX_IQR_RATIO),
        )
    except ValueError as exc:
        raise ConfigError(str(exc)) from exc

def _parse_thresholds(raw_t: Any) -> dict[str, MetricThreshold]:
    thresholds = dict(DEFAULT_THRESHOLDS)
    if raw_t is None:
        return thresholds
    if not isinstance(raw_t, dict):
        raise ConfigError('perfGate.thresholds: expected object')
    for metric, spec in raw_t.items():
        if metric not in DEFAULT_THRESHOLDS:
            raise ConfigError(f'perfGate.thresholds: unknown metric {metric!r}')
        if not isinstance(spec, dict):
            raise ConfigError(f'perfGate.thresholds.{metric}: expected object')
        if bad := sorted(set(spec) - _THRESHOLD_KEYS):
            raise ConfigError(f'perfGate.thresholds.{metric} has unknown keys: {", ".join(bad)}')
        base = DEFAULT_THRESHOLDS[metric]
        try:
            thresholds[metric] = MetricThreshold(
                warn_pct=spec.get('warnPct', base.warn_pct), fail_pct=spec.get('failPct', base.fail_pct),
                warn_abs=spec.get('warnAbs', base.warn_abs), fail_abs=spec.get('failAbs', base.fail_abs),
            )
        except ValueError as exc:
            raise ConfigError(f'perfGate.thresholds.{metric}: {exc}') from exc
    return thresholds

def _read_perf_gate_block(cfg_file: Path) -> dict[str, Any]:
    try:
        data = json.loads(cfg_file.read_text(encoding='utf-8'), parse_constant=_reject_nan)
    except (json.JSONDecodeError, ValueError) as exc:
        raise ConfigError(f'{cfg_file}: invalid JSON: {exc}') from exc
    if not isinstance(data, dict):
        raise ConfigError(f'{cfg_file}: expected JSON object')
    block = data.get('perfGate')
    if block is not None and not isinstance(block, dict):
        raise ConfigError(f'{cfg_file}: perfGate must be an object')
    return block or {}
