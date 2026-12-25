"""Statistical aggregation, noise rejection, and regression verdict engine for perf-gate."""
from __future__ import annotations

from dataclasses import dataclass
import math
from typing import Any, Sequence

import schema

OPT_FLOAT_METRICS = ('frame_p50_ms', 'frame_p99_ms', 'peak_wasm_used_mib')


def percentile(values: Sequence[float], pct: float) -> float:
    """Linearly interpolated percentile (0..100) over a non-empty sequence of finite floats."""
    if not values:
        raise ValueError('percentile requires at least one value')
    ordered = sorted(float(v) for v in values)
    for v in ordered:
        if not math.isfinite(v):
            raise ValueError(f'non-finite value in samples: {v!r}')
    if len(ordered) == 1:
        return ordered[0]
    idx = (pct / 100.0) * (len(ordered) - 1)
    lo, hi = math.floor(idx), math.ceil(idx)
    return ordered[lo] if lo == hi else ordered[lo] + (ordered[hi] - ordered[lo]) * (idx - lo)


@dataclass(frozen=True)
class MetricStats:
    """Summary statistics over repeated measurements of one metric."""

    count: int
    median: float
    q1: float
    q3: float
    iqr: float
    iqr_ratio: float
    minimum: float
    maximum: float

    def to_dict(self) -> dict[str, Any]:
        return {
            'count': self.count, 'median': round(self.median, 4),
            'q1': round(self.q1, 4), 'q3': round(self.q3, 4),
            'iqr': round(self.iqr, 4), 'iqr_ratio': round(self.iqr_ratio, 4),
            'min': round(self.minimum, 4), 'max': round(self.maximum, 4),
        }


def summarize_samples(values: Sequence[float]) -> MetricStats:
    """Compute median, quartiles, IQR, and IQR/median noise ratio for one metric."""
    if not values:
        raise ValueError('summarize_samples requires at least one value')
    ordered = sorted(float(v) for v in values)
    for v in ordered:
        if not math.isfinite(v):
            raise ValueError(f'non-finite sample value: {v!r}')
    med, q1, q3 = percentile(ordered, 50.0), percentile(ordered, 25.0), percentile(ordered, 75.0)
    iqr = q3 - q1
    return MetricStats(len(ordered), med, q1, q3, iqr, (iqr / med) if med > 0.0 else 0.0, ordered[0], ordered[-1])


def _median_map(maps: Sequence[dict[str, float] | None]) -> dict[str, float] | None:
    present = [m for m in maps if m]
    if not present:
        return None
    keys = list(dict.fromkeys(k for m in present for k in m))
    return {k: round(percentile([m[k] for m in present if k in m], 50.0), 4) for k in keys}


def _extract_loads(snapshots: Sequence[schema.PerfSnapshot]) -> list[float]:
    loads: list[float] = []
    for snap in snapshots:
        for key in ('load_before', 'load_after', 'host_load', 'max_observed_load'):
            val = snap.env.get(key)
            if isinstance(val, (int, float)) and not isinstance(val, bool) and math.isfinite(val):
                loads.append(float(val))
    return loads


def aggregate_snapshots(snapshots: Sequence[schema.PerfSnapshot]) -> tuple[schema.PerfSnapshot, dict[str, MetricStats]]:
    """Aggregate repeated snapshots into one median snapshot plus per-metric spread stats."""
    if not snapshots:
        raise ValueError('aggregate_snapshots requires at least one snapshot')
    per_metric = {m: summarize_samples([getattr(s.metrics, m) for s in snapshots]) for m in schema.HARD_METRICS}
    hard_vals = {m: round(st.median, 4) for m, st in per_metric.items()}
    opt_vals = {
        m: round(percentile(vals, 50.0), 4) if (vals := [v for s in snapshots if (v := getattr(s.metrics, m)) is not None]) else None
        for m in OPT_FLOAT_METRICS
    }
    env = dict(snapshots[-1].env)
    if any(s.env.get('noisy') is True for s in snapshots):
        env['noisy'] = True
    if any(s.env.get('thermal_hot') is True or s.env.get('cold') is False for s in snapshots):
        env['thermal_hot'] = True
    if loads := _extract_loads(snapshots):
        env['max_observed_load'] = max(loads)
    ref = snapshots[-1]
    agg = schema.PerfSnapshot(
        timestamp=ref.timestamp, git_sha=ref.git_sha, build_id=ref.build_id,
        device=ref.device, scenario=ref.scenario, samples=sum(s.samples for s in snapshots),
        metrics=schema.Metrics(
            **hard_vals, **opt_vals,
            boot_spans_ms=_median_map([s.metrics.boot_spans_ms for s in snapshots]),
            download_files_kib=_median_map([s.metrics.download_files_kib for s in snapshots]),
        ),
        env=env,
    )
    return agg, per_metric


def detect_noise_reasons(
    label: str,
    snapshot: schema.PerfSnapshot,
    series_stats: dict[str, MetricStats] | None,
    config: schema.GateConfig,
) -> list[str]:
    """Return human-readable reasons why a snapshot/series is environmentally noisy or hot."""
    reasons: list[str] = []
    env = snapshot.env
    if env.get('noisy') is True:
        reasons.append(f'{label}: environment flagged noisy')
    if env.get('thermal_hot') is True or env.get('cold') is False:
        reasons.append(f'{label}: device thermal check reported hot')
    if config.max_host_load is not None:
        loads = _extract_loads([snapshot])
        if loads and max(loads) > config.max_host_load:
            reasons.append(f'{label}: host load {max(loads):.2f} > maxHostLoad {config.max_host_load:.2f}')
    if series_stats:
        for metric, st in series_stats.items():
            if st.count >= 2 and st.iqr_ratio > config.max_iqr_ratio:
                reasons.append(f'{label}.{metric}: IQR/median {st.iqr_ratio:.3f} > maxIqrRatio {config.max_iqr_ratio:.3f}')
    return reasons


@dataclass(frozen=True)
class MetricComparison:
    """Comparison outcome for a single hard metric."""

    metric: str
    baseline: float
    candidate: float
    delta_abs: float
    delta_pct: float | None
    status: str
    reason: str | None = None
    baseline_stats: MetricStats | None = None
    candidate_stats: MetricStats | None = None

    def to_dict(self) -> dict[str, Any]:
        out: dict[str, Any] = {
            'metric': self.metric, 'baseline': round(self.baseline, 4), 'candidate': round(self.candidate, 4),
            'delta_abs': round(self.delta_abs, 4),
            'delta_pct': round(self.delta_pct, 2) if self.delta_pct is not None else None,
            'status': self.status,
        }
        if self.reason is not None:
            out['reason'] = self.reason
        if self.baseline_stats is not None:
            out['baseline_stats'] = self.baseline_stats.to_dict()
        if self.candidate_stats is not None:
            out['candidate_stats'] = self.candidate_stats.to_dict()
        return out


@dataclass(frozen=True)
class ComparisonResult:
    """Overall gate comparison verdict across all hard metrics."""

    verdict: str
    exit_code: int
    strict: bool
    baseline: schema.PerfSnapshot
    candidate: schema.PerfSnapshot
    metrics: dict[str, MetricComparison]
    boot_spans: dict[str, dict[str, float | None]]
    noise_reasons: list[str]

    def to_dict(self) -> dict[str, Any]:
        return {
            'verdict': self.verdict, 'exit_code': self.exit_code, 'strict': self.strict,
            'noise_reasons': list(self.noise_reasons),
            'baseline': self.baseline.to_dict(), 'candidate': self.candidate.to_dict(),
            'metrics': {k: v.to_dict() for k, v in self.metrics.items()},
            'boot_spans': dict(self.boot_spans),
        }


def _evaluate_metric(
    metric: str, base_val: float, cand_val: float, threshold: schema.MetricThreshold,
    base_stats: MetricStats | None = None, cand_stats: MetricStats | None = None,
) -> MetricComparison:
    delta_abs = cand_val - base_val
    delta_pct: float | None = ((delta_abs / base_val) * 100.0) if base_val > 0.0 else (0.0 if cand_val == 0.0 else None)
    if delta_abs <= 0.0:
        return MetricComparison(metric, base_val, cand_val, delta_abs, delta_pct, 'PASS', None, base_stats, cand_stats)

    fail_reasons: list[str] = []
    if delta_pct is not None and delta_pct >= threshold.fail_pct:
        fail_reasons.append(f'+{delta_pct:.2f}% >= fail {threshold.fail_pct:g}%')
    elif delta_pct is None and threshold.fail_abs is None:
        fail_reasons.append(f'+{delta_abs:.2f} from 0 baseline')
    if threshold.fail_abs is not None and delta_abs >= threshold.fail_abs:
        fail_reasons.append(f'+{delta_abs:.2f} >= failAbs {threshold.fail_abs:g}')
    if fail_reasons:
        return MetricComparison(metric, base_val, cand_val, delta_abs, delta_pct, 'FAIL', '; '.join(fail_reasons), base_stats, cand_stats)

    warn_reasons: list[str] = []
    if delta_pct is not None and delta_pct >= threshold.warn_pct:
        warn_reasons.append(f'+{delta_pct:.2f}% >= warn {threshold.warn_pct:g}%')
    if threshold.warn_abs is not None and delta_abs >= threshold.warn_abs:
        warn_reasons.append(f'+{delta_abs:.2f} >= warnAbs {threshold.warn_abs:g}')
    if warn_reasons:
        return MetricComparison(metric, base_val, cand_val, delta_abs, delta_pct, 'WARN', '; '.join(warn_reasons), base_stats, cand_stats)
    return MetricComparison(metric, base_val, cand_val, delta_abs, delta_pct, 'PASS', None, base_stats, cand_stats)


def _compare_boot_spans(base_spans: dict[str, float] | None, cand_spans: dict[str, float] | None) -> dict[str, dict[str, float | None]]:
    if not base_spans and not cand_spans:
        return {}
    b_map, c_map = base_spans or {}, cand_spans or {}
    out: dict[str, dict[str, float | None]] = {}
    for k in dict.fromkeys([*b_map.keys(), *c_map.keys()]):
        bv, cv = b_map.get(k), c_map.get(k)
        out[k] = {
            'baseline': bv, 'candidate': cv,
            'delta_abs': round(cv - bv, 4) if bv is not None and cv is not None else None,
            'delta_pct': round(((cv - bv) / bv) * 100.0, 2) if (bv and cv is not None) else None,
        }
    return out


def _build_comparison(
    baseline: schema.PerfSnapshot, candidate: schema.PerfSnapshot, config: schema.GateConfig,
    strict: bool, allow_noisy: bool,
    base_stats: dict[str, MetricStats] | None, cand_stats: dict[str, MetricStats] | None,
) -> ComparisonResult:
    noise_reasons = (
        detect_noise_reasons('baseline', baseline, base_stats, config)
        + detect_noise_reasons('candidate', candidate, cand_stats, config)
    )
    comparisons = {
        m: _evaluate_metric(
            m, getattr(baseline.metrics, m), getattr(candidate.metrics, m), config.thresholds[m],
            base_stats[m] if base_stats else None, cand_stats[m] if cand_stats else None,
        )
        for m in schema.HARD_METRICS
    }
    boot_spans = _compare_boot_spans(baseline.metrics.boot_spans_ms, candidate.metrics.boot_spans_ms)
    if noise_reasons and not allow_noisy:
        verdict, exit_code = 'NOISY', schema.EXIT_ENV_NOISY
    elif any(c.status == 'FAIL' for c in comparisons.values()):
        verdict, exit_code = 'FAIL', schema.EXIT_FAIL
    elif any(c.status == 'WARN' for c in comparisons.values()):
        verdict, exit_code = 'WARN', (schema.EXIT_FAIL if strict else schema.EXIT_PASS)
    else:
        verdict, exit_code = 'PASS', schema.EXIT_PASS
    return ComparisonResult(verdict, exit_code, strict, baseline, candidate, comparisons, boot_spans, noise_reasons)


def compare_snapshots(
    baseline: schema.PerfSnapshot, candidate: schema.PerfSnapshot,
    config: schema.GateConfig | None = None, *, strict: bool | None = None, allow_noisy: bool = False,
) -> ComparisonResult:
    """Compare two normalized snapshots against GateConfig thresholds."""
    cfg = config or schema.GateConfig()
    return _build_comparison(baseline, candidate, cfg, cfg.strict if strict is None else strict, allow_noisy, None, None)


def compare_series(
    baseline_runs: Sequence[schema.PerfSnapshot], candidate_runs: Sequence[schema.PerfSnapshot],
    config: schema.GateConfig | None = None, *, strict: bool | None = None, allow_noisy: bool = False,
) -> ComparisonResult:
    """Aggregate repeated baseline/candidate runs and compare medians with IQR noise rejection."""
    cfg = config or schema.GateConfig()
    base_agg, base_stats = aggregate_snapshots(baseline_runs)
    cand_agg, cand_stats = aggregate_snapshots(candidate_runs)
    return _build_comparison(base_agg, cand_agg, cfg, cfg.strict if strict is None else strict, allow_noisy, base_stats, cand_stats)
