"""Markdown and machine-readable JSON report renderer for perf-gate."""
from __future__ import annotations

import json
from typing import Any

_METRIC_META: dict[str, tuple[str, str]] = {
    'download_kib': ('Download Size', 'KiB'),
    'boot_ms': ('Boot Time', 'ms'),
    'frame_p95_ms': ('Frame P95', 'ms'),
    'peak_wasm_heap_mib': ('Peak WASM Heap', 'MiB'),
}


def _as_dict(comparison: Any) -> dict[str, Any]:
    if hasattr(comparison, 'to_dict') and callable(comparison.to_dict):
        return dict(comparison.to_dict())
    if isinstance(comparison, dict):
        return dict(comparison)
    raise TypeError(f'expected ComparisonResult or dict, got {type(comparison).__name__}')


def _fmt_num(val: float | None, unit: str = '') -> str:
    if val is None:
        return '-'
    suffix = f' {unit}' if unit else ''
    return f'{val:.2f}{suffix}'


def _fmt_delta(val: float | None, unit: str = '') -> str:
    if val is None:
        return '-'
    sign = '+' if val > 0 else ''
    suffix = f' {unit}' if unit else ''
    return f'{sign}{val:.2f}{suffix}'


def _fmt_pct(val: float | None) -> str:
    if val is None:
        return 'n/a'
    sign = '+' if val > 0 else ''
    return f'{sign}{val:.2f}%'


def render_json(
    comparison: Any,
    *,
    size_attribution: dict[str, Any] | None = None,
    cpu_attribution: dict[str, Any] | None = None,
) -> str:
    """Serialize a comparison verdict (plus optional size/CPU attribution) as strict JSON."""
    payload = _as_dict(comparison)
    if size_attribution is not None:
        payload['size_attribution'] = size_attribution
    if cpu_attribution is not None:
        payload['cpu_attribution'] = cpu_attribution
    return json.dumps(payload, indent=2, allow_nan=False) + '\n'


def _render_kib_table(heading: str, col_label: str, items: list[dict[str, Any]]) -> list[str]:
    if not items:
        return []
    lines = [
        f'### {heading}',
        '',
        f'| {col_label} | Baseline (KiB) | Candidate (KiB) | Delta (KiB) |',
        '|------|---:|---:|---:|',
    ]
    for item in items:
        name = str(item.get('name', 'unknown'))
        base_v = _fmt_num(item.get('baseline_kib', item.get('baseline')))
        cand_v = _fmt_num(item.get('candidate_kib', item.get('candidate')))
        delta_v = _fmt_delta(item.get('delta_kib', item.get('delta')))
        lines.append(f'| `{name}` | {base_v} | {cand_v} | {delta_v} |')
    lines.append('')
    return lines


def _render_size_attribution(data: dict[str, Any]) -> list[str]:
    lines = ['', '## Size Attribution', '']
    if summary := data.get('summary'):
        lines.extend([str(summary), ''])
    has_structured = any(k in data for k in ('files', 'wasm_symbols', 'data_entries'))
    if has_structured:
        lines.extend(_render_kib_table('Build Artifacts', 'File', data.get('files') or []))
        lines.extend(_render_kib_table('Top WASM Symbols', 'Symbol', data.get('wasm_symbols') or []))
        lines.extend(_render_kib_table('Top .data Entries', 'Entry', data.get('data_entries') or []))
        if not any(data.get(k) for k in ('files', 'wasm_symbols', 'data_entries')) and not summary:
            lines.append('_No significant size deltas attributed._')
        return lines
    return _render_generic_attribution(lines, data, 'KiB')


def _render_cpu_attribution(data: dict[str, Any]) -> list[str]:
    lines = ['', '## CPU Attribution', '']
    if summary := data.get('summary'):
        lines.extend([str(summary), ''])
    has_structured = any(k in data for k in ('phases', 'hot_functions'))
    if has_structured:
        phases = data.get('phases') or []
        if phases:
            lines.extend([
                '### Player-Loop Phases',
                '',
                '| Phase | Baseline (ms/f) | Candidate (ms/f) | Delta (ms/f) |',
                '|-------|---:|---:|---:|',
            ])
            for p in phases:
                lines.append(
                    f"| `{p.get('name', 'unknown')}` | {_fmt_num(p.get('baseline_ms'))} "
                    f"| {_fmt_num(p.get('candidate_ms'))} | {_fmt_delta(p.get('delta_ms'))} |"
                )
            lines.append('')
        funcs = data.get('hot_functions') or []
        if funcs:
            lines.extend([
                '### Top Hot Functions',
                '',
                '| Function | Self Base (ms/f) | Self Cand (ms/f) | Self Delta (ms/f) | Incl Delta (ms/f) |',
                '|----------|---:|---:|---:|---:|',
            ])
            for fn in funcs:
                lines.append(
                    f"| `{fn.get('name', 'unknown')}` | {_fmt_num(fn.get('baseline_self_ms'))} "
                    f"| {_fmt_num(fn.get('candidate_self_ms'))} | {_fmt_delta(fn.get('delta_self_ms'))} "
                    f"| {_fmt_delta(fn.get('delta_incl_ms'))} |"
                )
            lines.append('')
        if not phases and not funcs and not summary:
            lines.append('_No significant CPU deltas attributed._')
        return lines
    return _render_generic_attribution(lines, data, 'ms')


def _render_generic_attribution(lines: list[str], data: dict[str, Any], value_unit: str) -> list[str]:
    entries = data.get('top') or data.get('entries') or data.get('items') or []
    if entries:
        lines.append(f'| Item | Baseline ({value_unit}) | Candidate ({value_unit}) | Delta ({value_unit}) |')
        lines.append('|------|---:|---:|---:|')
        for item in entries:
            name = str(item.get('name', 'unknown'))
            base_v = _fmt_num(item.get('baseline'))
            cand_v = _fmt_num(item.get('candidate'))
            delta_v = _fmt_delta(item.get('delta'))
            lines.append(f'| `{name}` | {base_v} | {cand_v} | {delta_v} |')
    elif not data.get('summary'):
        lines.append('_No significant deltas attributed._')
    return lines


def render_markdown(
    comparison: Any,
    *,
    size_attribution: dict[str, Any] | None = None,
    cpu_attribution: dict[str, Any] | None = None,
) -> str:
    """Render a comparison verdict, per-metric table, boot spans, and optional attribution as Markdown."""
    data = _as_dict(comparison)
    verdict = data['verdict']
    base = data['baseline']
    cand = data['candidate']
    strict_tag = ' (strict)' if data.get('strict') else ''

    lines = [
        f'# Perf Gate: {verdict}{strict_tag}',
        '',
        f'- **Baseline:** `{base["build_id"]}` (`{base["git_sha"]}`, samples={base.get("samples", 1)})',
        f'- **Candidate:** `{cand["build_id"]}` (`{cand["git_sha"]}`, samples={cand.get("samples", 1)})',
        f'- **Device / Scenario:** `{cand["device"]}` / `{cand.get("scenario", "default")}`',
        f'- **Exit Code:** `{data["exit_code"]}`',
    ]

    noise_reasons = data.get('noise_reasons') or []
    if noise_reasons:
        lines.extend(['', '### Environment / Noise Warnings', ''])
        for reason in noise_reasons:
            lines.append(f'- {reason}')

    lines.extend([
        '',
        '## Metrics',
        '',
        '| Metric | Baseline | Candidate | Delta | Delta % | Status |',
        '|--------|---:|---:|---:|---:|--------|',
    ])
    metrics_map = data.get('metrics') or {}
    for key, (label, unit) in _METRIC_META.items():
        m = metrics_map.get(key)
        if not m:
            continue
        status = m['status']
        if m.get('reason'):
            status = f'{status} ({m["reason"]})'
        lines.append(
            f'| {label} | {_fmt_num(m["baseline"], unit)} | {_fmt_num(m["candidate"], unit)} '
            f'| {_fmt_delta(m["delta_abs"], unit)} | {_fmt_pct(m["delta_pct"])} | {status} |'
        )

    boot_spans = data.get('boot_spans') or {}
    if boot_spans:
        lines.extend([
            '',
            '## Boot Spans',
            '',
            '| Span | Baseline (ms) | Candidate (ms) | Delta (ms) | Delta % |',
            '|------|---:|---:|---:|---:|',
        ])
        for span_name, info in boot_spans.items():
            lines.append(
                f'| {span_name} | {_fmt_num(info.get("baseline"))} | {_fmt_num(info.get("candidate"))} '
                f'| {_fmt_delta(info.get("delta_abs"))} | {_fmt_pct(info.get("delta_pct"))} |'
            )

    if size_attribution is not None:
        lines.extend(_render_size_attribution(size_attribution))
    if cpu_attribution is not None:
        lines.extend(_render_cpu_attribution(cpu_attribution))

    return '\n'.join(lines) + '\n'
