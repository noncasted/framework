"""Bridge production telemetry perf-digest.json to local web-bench/stand/run.mjs presets.

One-way JSON contract (P14): reads perf-digest.json produced by client-telemetry/digest.py
with zero Python imports from .claude/skills/client-telemetry/.
"""
from __future__ import annotations

import json
import math
from pathlib import Path
from typing import Any

SCHEMA_VERSION = 1
VALID_TIERS = ('low-mobile', 'mid-mobile', 'high-mobile', 'desktop', 'unknown')
VALID_VERDICTS = ('PASS', 'WARN', 'FAIL')
_DELTA_STATUSES = ('PASS', 'WARN', 'FAIL', 'NO_DATA')
_METRIC_KEYS = ('bootP50Ms', 'bootP95Ms', 'frameP95Ms', 'freezeRate', 'peakHeapMb', 'heapGrowthMbPerMin', 'errorRate')

# Emulation presets aligned with tools/scripts/web-bench/stand/config.mjs (DEVICES & --cpu).
_TIER_PROFILES: dict[str, dict[str, Any]] = {
    'low-mobile':  {'standDevice': 'phone-800', 'cpuThrottle': 6, 'viewport': {'width': 800, 'height': 360},  'dpr': 2.0,  'mobile': True,  'userAgent': 'android-mobile', 'baseRuns': 3, 'regressedRuns': 5},
    'mid-mobile':  {'standDevice': 'mali-g52',  'cpuThrottle': 4, 'viewport': {'width': 895, 'height': 393},  'dpr': 2.75, 'mobile': True,  'userAgent': 'android-mobile', 'baseRuns': 3, 'regressedRuns': 5},
    'high-mobile': {'standDevice': 'mali-g52',  'cpuThrottle': 2, 'viewport': {'width': 895, 'height': 393},  'dpr': 2.75, 'mobile': True,  'userAgent': 'android-mobile', 'baseRuns': 3, 'regressedRuns': 3},
    'desktop':     {'standDevice': 'desktop',   'cpuThrottle': 1, 'viewport': {'width': 1280, 'height': 720}, 'dpr': 1.0,  'mobile': False, 'userAgent': None,             'baseRuns': 3, 'regressedRuns': 3},
    'unknown':     {'standDevice': 'mali-g52',  'cpuThrottle': 4, 'viewport': {'width': 895, 'height': 393},  'dpr': 2.75, 'mobile': True,  'userAgent': 'android-mobile', 'baseRuns': 3, 'regressedRuns': 3},
}


def _reject_nan(token: str) -> Any:
    raise ValueError(f'non-finite JSON constant not allowed: {token}')


def _req_str(value: Any, name: str) -> str:
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f'{name}: expected non-empty string, got {value!r}')
    return value


def _req_nonneg_int(value: Any, name: str) -> int:
    if isinstance(value, bool) or not isinstance(value, int) or value < 0:
        raise ValueError(f'{name}: expected non-negative int, got {value!r}')
    return value


def _opt_finite(value: Any, name: str, *, allow_negative: bool = False) -> float | None:
    if value is None:
        return None
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise ValueError(f'{name}: expected finite number or null, got {value!r}')
    num = float(value)
    if not math.isfinite(num) or (not allow_negative and num < 0.0):
        raise ValueError(f'{name}: out of range: {value!r}')
    return num


def _validate_group_metrics(group: Any, prefix: str) -> dict[str, Any]:
    if not isinstance(group, dict):
        raise ValueError(f'{prefix}: expected object')
    out: dict[str, Any] = {}
    for key in _METRIC_KEYS:
        if key not in group:
            raise ValueError(f'{prefix}.{key}: missing required field')
        out[key] = _opt_finite(group[key], f'{prefix}.{key}', allow_negative=(key == 'heapGrowthMbPerMin'))
    return out


def _validate_cohort(cohort: Any, idx: int) -> dict[str, Any]:
    prefix = f'cohorts[{idx}]'
    if not isinstance(cohort, dict):
        raise ValueError(f'{prefix}: expected object')
    for req in ('deviceTier', 'verdict', 'baseline', 'candidate', 'deltas', 'regressedMetrics', 'sampleGpuModels', 'sessionCount', 'startupCount'):
        if req not in cohort:
            raise ValueError(f'{prefix}.{req}: missing required field')
    tier = _req_str(cohort['deviceTier'], f'{prefix}.deviceTier')
    if tier not in VALID_TIERS:
        raise ValueError(f'{prefix}.deviceTier: unknown tier {tier!r}')
    verdict = _req_str(cohort['verdict'], f'{prefix}.verdict')
    if verdict not in VALID_VERDICTS:
        raise ValueError(f'{prefix}.verdict: expected PASS|WARN|FAIL, got {verdict!r}')
    _req_nonneg_int(cohort['sessionCount'], f'{prefix}.sessionCount')
    _req_nonneg_int(cohort['startupCount'], f'{prefix}.startupCount')
    if not isinstance(cohort['sampleGpuModels'], list) or not all(isinstance(g, str) for g in cohort['sampleGpuModels']):
        raise ValueError(f'{prefix}.sampleGpuModels: expected list of strings')
    if not isinstance(cohort['regressedMetrics'], list) or not all(isinstance(m, str) for m in cohort['regressedMetrics']):
        raise ValueError(f'{prefix}.regressedMetrics: expected list of strings')
    _validate_group_metrics(cohort['baseline'], f'{prefix}.baseline')
    _validate_group_metrics(cohort['candidate'], f'{prefix}.candidate')
    deltas = cohort['deltas']
    if not isinstance(deltas, dict):
        raise ValueError(f'{prefix}.deltas: expected object')
    for key, delta in deltas.items():
        if not isinstance(delta, dict) or delta.get('status') not in _DELTA_STATUSES:
            raise ValueError(f'{prefix}.deltas.{key}: invalid delta status')
        _opt_finite(delta.get('deltaAbs'), f'{prefix}.deltas.{key}.deltaAbs', allow_negative=True)
        _opt_finite(delta.get('deltaPct'), f'{prefix}.deltas.{key}.deltaPct', allow_negative=True)
    return cohort


def validate_digest(data: Any) -> dict[str, Any]:
    """Strictly validate a perf-digest.json dictionary (fail fast on missing/NaN fields)."""
    if not isinstance(data, dict):
        raise ValueError(f'perf-digest: expected JSON object, got {type(data).__name__}')
    for req in ('schemaVersion', 'generatedUtc', 'baselineBuild', 'candidateBuild', 'verdict', 'cohorts', 'worstOffenders'):
        if req not in data:
            raise ValueError(f'perf-digest.{req}: missing required field')
    if isinstance(data['schemaVersion'], bool) or data['schemaVersion'] != SCHEMA_VERSION:
        raise ValueError(f'perf-digest.schemaVersion: unsupported version {data["schemaVersion"]!r} (expected {SCHEMA_VERSION})')
    _req_str(data['generatedUtc'], 'perf-digest.generatedUtc')
    _req_str(data['baselineBuild'], 'perf-digest.baselineBuild')
    _req_str(data['candidateBuild'], 'perf-digest.candidateBuild')
    if data['verdict'] not in VALID_VERDICTS:
        raise ValueError(f'perf-digest.verdict: expected PASS|WARN|FAIL, got {data["verdict"]!r}')
    cohorts = data['cohorts']
    if not isinstance(cohorts, list) or not cohorts:
        raise ValueError('perf-digest.cohorts: expected non-empty list')
    for idx, cohort in enumerate(cohorts):
        _validate_cohort(cohort, idx)
    offenders = data['worstOffenders']
    if not isinstance(offenders, list):
        raise ValueError('perf-digest.worstOffenders: expected list')
    for idx, off in enumerate(offenders):
        if not isinstance(off, dict) or off.get('deviceTier') not in VALID_TIERS:
            raise ValueError(f'perf-digest.worstOffenders[{idx}]: invalid deviceTier')
    return data


def load_digest(path: str | Path) -> dict[str, Any]:
    raw = json.loads(Path(path).read_text(encoding='utf-8'), parse_constant=_reject_nan)
    return validate_digest(raw)


def _derive_budget(cohort: dict[str, Any]) -> dict[str, Any]:
    """Derive local target budgets from production metrics (baseline when regressed, else candidate)."""
    is_regressed = cohort['verdict'] in ('WARN', 'FAIL')
    src = cohort['baseline'] if is_regressed else cohort['candidate']
    fallback = cohort['candidate'] if is_regressed else cohort['baseline']

    def pick(key: str) -> float | None:
        return src[key] if src[key] is not None else fallback[key]

    return {
        'source': 'baseline_build' if is_regressed else 'candidate_build',
        'bootP95Ms': pick('bootP95Ms'),
        'frameP95Ms': pick('frameP95Ms'),
        'peakHeapMb': pick('peakHeapMb'),
        'freezeRate': pick('freezeRate'),
        'errorRate': pick('errorRate'),
    }


def _preset_for_cohort(cohort: dict[str, Any]) -> dict[str, Any]:
    tier = cohort['deviceTier']
    prof = _TIER_PROFILES[tier]
    runs = prof['regressedRuns'] if cohort['verdict'] in ('WARN', 'FAIL') else prof['baseRuns']
    w, h = prof['viewport']['width'], prof['viewport']['height']
    cli_args = [
        '--device', prof['standDevice'],
        '--size', f'{w}x{h}',
        '--dpr', f"{prof['dpr']:g}",
        '--cpu', str(prof['cpuThrottle']),
    ]
    return {
        'deviceTier': tier,
        'verdict': cohort['verdict'],
        'standDevice': prof['standDevice'],
        'cpuThrottle': prof['cpuThrottle'],
        'viewport': {'width': w, 'height': h},
        'dpr': prof['dpr'],
        'mobile': prof['mobile'],
        'userAgent': prof['userAgent'],
        'runs': runs,
        'standCliArgs': cli_args,
        'regressedMetrics': list(cohort['regressedMetrics']),
        'sampleGpuModels': list(cohort['sampleGpuModels']),
        'sessionCount': cohort['sessionCount'],
        'startupCount': cohort['startupCount'],
        'targetBudget': _derive_budget(cohort),
    }


def build_preset(digest: dict[str, Any], *, tier: str | None = None, all_tiers: bool = False) -> dict[str, Any]:
    """Map worst-offender (or explicitly chosen) production cohort(s) to web-bench/stand presets."""
    validate_digest(digest)
    by_tier = {c['deviceTier']: c for c in digest['cohorts']}

    if tier is not None:
        if tier not in VALID_TIERS:
            raise ValueError(f'unknown tier {tier!r} (expected one of {", ".join(VALID_TIERS)})')
        if tier not in by_tier:
            raise ValueError(f'tier {tier!r} not present in digest cohorts ({", ".join(by_tier)})')
        selected = [by_tier[tier]]
    elif all_tiers:
        selected = list(digest['cohorts'])
    elif digest['worstOffenders']:
        off_tier = digest['worstOffenders'][0]['deviceTier']
        if off_tier not in by_tier:
            raise ValueError(f'worstOffenders tier {off_tier!r} missing from cohorts')
        selected = [by_tier[off_tier]]
    else:
        selected = [max(digest['cohorts'], key=lambda c: c['sessionCount'] + c['startupCount'])]

    targets = [_preset_for_cohort(c) for c in selected]
    primary = targets[0]
    return {
        'schemaVersion': SCHEMA_VERSION,
        'baselineBuild': digest['baselineBuild'],
        'candidateBuild': digest['candidateBuild'],
        'verdict': digest['verdict'],
        'selectedTier': primary['deviceTier'],
        'preset': primary,
        'targets': targets,
    }


def render_json(preset_doc: dict[str, Any]) -> str:
    return json.dumps(preset_doc, indent=2, allow_nan=False) + '\n'


def render_markdown(preset_doc: dict[str, Any]) -> str:
    """Render stand emulation preset(s) and ready-to-run run.mjs CLI flags as Markdown."""
    p = preset_doc['preset']
    cli_str = ' '.join(p['standCliArgs'])
    lines = [
        f"# Perf Gate Bridge: `{preset_doc['selectedTier']}` ({preset_doc['verdict']})",
        '',
        f"- **Builds:** `{preset_doc['baselineBuild']}` -> `{preset_doc['candidateBuild']}`",
        f"- **Stand Preset:** `--device {p['standDevice']}` | CPU `{p['cpuThrottle']}x` | "
        f"Viewport `{p['viewport']['width']}x{p['viewport']['height']}` @ `{p['dpr']:g}x` | "
        f"Mobile `{p['mobile']}` | Runs `{p['runs']}`",
        f"- **Sample GPUs:** {', '.join(p['sampleGpuModels']) or 'n/a'}",
        f"- **Regressed Metrics:** {', '.join(p['regressedMetrics']) or 'none'}",
        '',
        '## Stand Command',
        '',
        '```bash',
        f'node tools/scripts/web-bench/stand/run.mjs {cli_str} --build <dir> --out <out_dir>',
        '```',
        '',
        '## Target Budget',
        '',
        f"- Source: `{p['targetBudget']['source']}`",
        f"- Boot P95: `{p['targetBudget']['bootP95Ms']}` ms | Frame P95: `{p['targetBudget']['frameP95Ms']}` ms | "
        f"Peak Heap: `{p['targetBudget']['peakHeapMb']}` MB",
    ]
    if len(preset_doc['targets']) > 1:
        lines.extend(['', '## All Target Tiers', '', '| Tier | Verdict | Stand Device | CPU | Viewport | Runs |', '|------|---------|--------------|----:|----------|-----:|'])
        for t in preset_doc['targets']:
            vp = f"{t['viewport']['width']}x{t['viewport']['height']}@{t['dpr']:g}"
            lines.append(f"| `{t['deviceTier']}` | {t['verdict']} | `{t['standDevice']}` | {t['cpuThrottle']}x | {vp} | {t['runs']} |")
    return '\n'.join(lines) + '\n'


def run_cli(args: Any) -> int:
    """Execute `perf_gate.py bridge` subcommand."""
    digest = load_digest(args.digest)
    preset_doc = build_preset(digest, tier=args.tier, all_tiers=args.all_tiers)
    md = render_markdown(preset_doc)
    if args.out:
        out_path = Path(args.out)
        out_path.parent.mkdir(parents=True, exist_ok=True)
        out_path.write_text(render_json(preset_doc), encoding='utf-8')
    if getattr(args, 'md_out', None):
        md_path = Path(args.md_out)
        md_path.parent.mkdir(parents=True, exist_ok=True)
        md_path.write_text(md, encoding='utf-8')
    print(md, end='')
    return 0
