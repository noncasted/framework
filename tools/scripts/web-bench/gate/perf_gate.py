#!/usr/bin/env python3
"""Root CLI composer for the WebGL closed-loop performance regression gate (perf-gate).

Subcommands:
  snapshot   Measure a build or normalize an existing stand/webgl-cut artifact into perf-snapshot.json
  compare    Compare two snapshots or run an interleaved A/B stand comparison between two builds
  check      Compare a candidate build/snapshot against the saved baseline in baselineDir
  bridge     Map a production telemetry perf-digest.json to web-bench/stand emulation presets

Exit codes: 0 PASS (or WARN without --strict), 1 FAIL (or WARN with --strict),
2 config/usage/validation error, 3 noisy host or hot device.
"""
from __future__ import annotations

import argparse
from pathlib import Path
import sys
import tempfile
from typing import Sequence

GATE_DIR = Path(__file__).resolve().parent
if str(GATE_DIR) not in sys.path:
    sys.path.insert(0, str(GATE_DIR))

import bridge  # noqa: E402
import diff_cpu  # noqa: E402
import diff_size  # noqa: E402
import report  # noqa: E402
import runner  # noqa: E402
import schema  # noqa: E402
import stats  # noqa: E402


def _add_common_flags(p: argparse.ArgumentParser, *, default_runs: int) -> None:
    p.add_argument('--config', help='Path to device-lab.json containing optional perfGate overrides')
    p.add_argument('--project', help='Project root directory (resolves .claude/device-lab.json & baselineDir)')
    p.add_argument('--runs', type=int, default=default_runs, help=f'Number of stand runs (default {default_runs})')
    p.add_argument('--end', type=float, default=runner.DEFAULT_STAND_END_SEC,
                   help=f'Stand run duration in seconds (default {runner.DEFAULT_STAND_END_SEC:g})')
    p.add_argument('--device-preset', default='mali-g52', help='Stand device emulation preset (default mali-g52)')
    p.add_argument('--usb-device', help='Optional USB device name for thermal.py pre-run check')
    p.add_argument('--scenario', default='default', help='Scenario label recorded in snapshot')
    p.add_argument('--allow-noisy', action='store_true', help='Bypass noise/thermal rejection (off by default)')


def _add_report_flags(p: argparse.ArgumentParser) -> None:
    p.add_argument('--strict', action='store_true', help='Treat WARN as FAIL (exit code 1)')
    p.add_argument('--out', help='Output directory for stand runs and reports')
    p.add_argument('--json-out', help='Write machine-readable JSON report to this path')
    p.add_argument('--md-out', help='Write Markdown report to this path')
    p.add_argument('--attribute', action='store_true', help='Run size/CPU attribution even on PASS')
    p.add_argument('--baseline-build', help='Explicit baseline build dir for size attribution')
    p.add_argument('--candidate-build', help='Explicit candidate build dir for size attribution')
    p.add_argument('--baseline-cpuprofile', help='Baseline .cpuprofile for CPU attribution')
    p.add_argument('--candidate-cpuprofile', help='Candidate .cpuprofile for CPU attribution')


def _build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog='perf_gate.py',
        description='Automated WebGL performance regression gate.',
    )
    sub = parser.add_subparsers(dest='command', required=True)

    p_snap = sub.add_parser('snapshot', help='Extract or measure a perf-snapshot.json')
    p_snap.add_argument('--build', help='Path to WebGL build directory')
    p_snap.add_argument('--from-summary', help='Extract from existing web-bench/stand summary.json')
    p_snap.add_argument('--from-suite-report', help='Extract from existing webgl-cut suite-report.json')
    p_snap.add_argument('--out', help='Write normalized perf-snapshot.json to this path')
    p_snap.add_argument('--history', help='Append snapshot to this JSONL history file')
    p_snap.add_argument('--append-history', action='store_true', help='Append snapshot to <baselineDir>/history.jsonl')
    p_snap.add_argument('--stand-out', help='Directory for stand run outputs when measuring live')
    p_snap.add_argument('--git-sha', help='Git commit SHA metadata')
    p_snap.add_argument('--build-id', help='Build identifier metadata')
    _add_common_flags(p_snap, default_runs=1)

    p_cmp = sub.add_parser('compare', help='Compare two snapshots or two WebGL builds (interleaved A/B)')
    p_cmp.add_argument('--base', required=True, help='Baseline build directory or perf-snapshot.json')
    p_cmp.add_argument('--head', required=True, help='Candidate build directory or perf-snapshot.json')
    p_cmp.add_argument('--from-snapshots', action='store_true', help='Treat --base and --head as JSON snapshot files')
    p_cmp.add_argument('--base-sha', help='Override baseline git SHA')
    p_cmp.add_argument('--head-sha', help='Override candidate git SHA')
    _add_common_flags(p_cmp, default_runs=3)
    _add_report_flags(p_cmp)

    p_chk = sub.add_parser('check', help='Compare a candidate build/snapshot against saved baseline')
    p_chk.add_argument('--build', '--head', dest='head', required=True, help='Candidate build dir or snapshot JSON')
    p_chk.add_argument('--baseline', help='Explicit baseline snapshot JSON (defaults to latest in baselineDir)')
    p_chk.add_argument('--update-baseline', action='store_true', help='Update baselineDir on PASS')
    p_chk.add_argument('--git-sha', help='Override candidate git SHA')
    p_chk.add_argument('--build-id', help='Override candidate build ID')
    _add_common_flags(p_chk, default_runs=3)
    _add_report_flags(p_chk)

    p_br = sub.add_parser('bridge', help='Map production perf-digest.json to web-bench/stand presets')
    p_br.add_argument('--digest', required=True, help='Path to perf-digest.json from client-telemetry digest')
    p_br.add_argument('--tier', choices=list(bridge.VALID_TIERS), help='Override target device tier')
    p_br.add_argument('--all-tiers', action='store_true', help='Emit presets for all cohorts in the digest')
    p_br.add_argument('--out', help='Write stand preset JSON to this path')
    p_br.add_argument('--md-out', help='Write Markdown summary to this path')

    return parser


def _resolve_baseline_dir(cfg: schema.GateConfig, project: str | None) -> Path:
    bdir = Path(cfg.baseline_dir)
    if not bdir.is_absolute() and project:
        return Path(project) / bdir
    return bdir


def _is_json_input(path_str: str) -> bool:
    p = Path(path_str)
    return p.suffix.lower() == '.json' and p.is_file()


def _compute_attribution(
    result: stats.ComparisonResult, args: argparse.Namespace, *,
    base_build: str | Path | None = None, head_build: str | Path | None = None,
    base_run_dir: Path | None = None, head_run_dir: Path | None = None,
) -> tuple[dict | None, dict | None]:
    force = bool(getattr(args, 'attribute', False))
    b_build = getattr(args, 'baseline_build', None) or base_build
    h_build = getattr(args, 'candidate_build', None) or head_build
    size_attr = (
        diff_size.diff_builds(b_build, h_build)
        if (force or result.metrics['download_kib'].status in ('WARN', 'FAIL')) and b_build and h_build
        else None
    )

    b_prof = getattr(args, 'baseline_cpuprofile', None) or diff_cpu.discover_cpuprofile(base_run_dir)
    h_prof = getattr(args, 'candidate_cpuprofile', None) or diff_cpu.discover_cpuprofile(head_run_dir)
    cpu_attr = None
    if (force or result.metrics['frame_p95_ms'].status in ('WARN', 'FAIL')) and b_prof and h_prof:
        b_fms = result.baseline.metrics.frame_p50_ms or result.baseline.metrics.frame_p95_ms
        h_fms = result.candidate.metrics.frame_p50_ms or result.candidate.metrics.frame_p95_ms
        cpu_attr = diff_cpu.diff_cpuprofiles(b_prof, h_prof, base_frame_ms=b_fms, cand_frame_ms=h_fms)
    return size_attr, cpu_attr


def _emit_report(
    result: stats.ComparisonResult, args: argparse.Namespace,
    size_attr: dict | None = None, cpu_attr: dict | None = None,
) -> None:
    md = report.render_markdown(result, size_attribution=size_attr, cpu_attribution=cpu_attr)
    print(md, end='')
    if getattr(args, 'md_out', None):
        md_path = Path(args.md_out)
        md_path.parent.mkdir(parents=True, exist_ok=True)
        md_path.write_text(md, encoding='utf-8')
    if getattr(args, 'json_out', None):
        js_path = Path(args.json_out)
        js_path.parent.mkdir(parents=True, exist_ok=True)
        js_path.write_text(report.render_json(result, size_attribution=size_attr, cpu_attribution=cpu_attr), encoding='utf-8')


def _cmd_snapshot(args: argparse.Namespace, cfg: schema.GateConfig, exec_fn: runner.ExecFn | None) -> int:
    if args.from_summary:
        if not args.build:
            raise schema.ConfigError('--build is required with --from-summary')
        snap = runner.extract_from_stand_summary(
            args.from_summary, args.build, git_sha=args.git_sha, build_id=args.build_id, scenario=args.scenario
        )
    elif args.from_suite_report:
        snap = runner.extract_from_webgl_cut_report(
            args.from_suite_report, args.build, git_sha=args.git_sha, build_id=args.build_id, scenario=args.scenario
        )
    elif args.build:
        with tempfile.TemporaryDirectory(prefix='perf-gate-snap-') as tmp:
            out_dir = Path(args.stand_out) if args.stand_out else Path(tmp)
            snaps = runner.run_stand_single(
                args.build, out_dir, runs=args.runs, device=args.device_preset, end_seconds=args.end,
                project_dir=args.project, config_path=args.config, max_load=cfg.max_host_load,
                usb_device=args.usb_device, git_sha=args.git_sha, build_id=args.build_id,
                scenario=args.scenario, allow_noisy=args.allow_noisy, exec_fn=exec_fn,
            )
        snap, _ = stats.aggregate_snapshots(snaps)
    else:
        raise schema.ConfigError('snapshot requires --build, --from-summary, or --from-suite-report')

    if args.out:
        schema.save_snapshot(snap, args.out)
    else:
        print(report.render_json(snap), end='')

    if args.history:
        schema.append_history(args.history, snap)
    elif args.append_history:
        schema.append_history(_resolve_baseline_dir(cfg, args.project) / 'history.jsonl', snap)
    return schema.EXIT_PASS


def _cmd_compare(args: argparse.Namespace, cfg: schema.GateConfig, exec_fn: runner.ExecFn | None) -> int:
    base_is_json = Path(args.base).suffix.lower() == '.json'
    head_is_json = Path(args.head).suffix.lower() == '.json'
    if not args.from_snapshots and base_is_json != head_is_json:
        raise schema.ConfigError(
            'compare cannot mix a snapshot .json file with a build directory; '
            'use `check --baseline <snapshot.json> --build <dir>` or pass two snapshots / two build directories'
        )
    use_snaps = args.from_snapshots or (base_is_json and head_is_json)
    if use_snaps:
        base_snap, head_snap = schema.load_snapshot(args.base), schema.load_snapshot(args.head)
        result = stats.compare_snapshots(base_snap, head_snap, cfg, allow_noisy=args.allow_noisy)
        size_attr, cpu_attr = _compute_attribution(result, args)
    else:
        with tempfile.TemporaryDirectory(prefix='perf-gate-ab-') as tmp:
            out_dir = Path(args.out) if args.out else Path(tmp)
            base_runs, head_runs = runner.run_ab_stand(
                args.base, args.head, out_dir, runs=args.runs, device=args.device_preset, end_seconds=args.end,
                project_dir=args.project, config_path=args.config, max_load=cfg.max_host_load,
                usb_device=args.usb_device, base_sha=args.base_sha, head_sha=args.head_sha,
                scenario=args.scenario, allow_noisy=args.allow_noisy, exec_fn=exec_fn,
            )
            result = stats.compare_series(base_runs, head_runs, cfg, allow_noisy=args.allow_noisy)
            size_attr, cpu_attr = _compute_attribution(
                result, args, base_build=args.base, head_build=args.head,
                base_run_dir=out_dir / 'base_1', head_run_dir=out_dir / 'head_1',
            )
    _emit_report(result, args, size_attr, cpu_attr)
    return result.exit_code


def _load_saved_baseline(args: argparse.Namespace, cfg: schema.GateConfig) -> schema.PerfSnapshot:
    if args.baseline:
        return schema.load_snapshot(args.baseline)
    bdir = _resolve_baseline_dir(cfg, args.project)
    history_path = bdir / 'history.jsonl'
    entries = schema.read_history(history_path, limit=1)
    if entries:
        return entries[-1]
    baseline_json = bdir / 'baseline.json'
    if baseline_json.exists():
        return schema.load_snapshot(baseline_json)
    raise schema.ConfigError(f'no saved baseline found in {bdir} (expected history.jsonl or baseline.json)')


def _cmd_check(args: argparse.Namespace, cfg: schema.GateConfig, exec_fn: runner.ExecFn | None) -> int:
    baseline = _load_saved_baseline(args, cfg)
    if _is_json_input(args.head):
        head_snap = schema.load_snapshot(args.head)
        result = stats.compare_snapshots(baseline, head_snap, cfg, allow_noisy=args.allow_noisy)
        size_attr, cpu_attr = _compute_attribution(result, args)
    else:
        with tempfile.TemporaryDirectory(prefix='perf-gate-chk-') as tmp:
            out_dir = Path(args.out) if args.out else Path(tmp)
            head_runs = runner.run_stand_single(
                args.head, out_dir, runs=args.runs, device=args.device_preset, end_seconds=args.end,
                project_dir=args.project, config_path=args.config, max_load=cfg.max_host_load,
                usb_device=args.usb_device, git_sha=args.git_sha, build_id=args.build_id,
                scenario=args.scenario, allow_noisy=args.allow_noisy, exec_fn=exec_fn,
            )
            head_snap, _ = stats.aggregate_snapshots(head_runs)
            result = stats.compare_series([baseline], head_runs, cfg, allow_noisy=args.allow_noisy)
            size_attr, cpu_attr = _compute_attribution(result, args, head_build=args.head, head_run_dir=out_dir / 'run_1')

    _emit_report(result, args, size_attr, cpu_attr)
    if args.update_baseline and result.verdict == 'PASS':
        bdir = _resolve_baseline_dir(cfg, args.project)
        schema.save_snapshot(head_snap, bdir / 'baseline.json')
        schema.append_history(bdir / 'history.jsonl', head_snap)
    return result.exit_code


def main(argv: Sequence[str] | None = None, *, exec_fn: runner.ExecFn | None = None) -> int:
    parser = _build_parser()
    args = parser.parse_args(argv)
    try:
        if args.command == 'bridge':
            return bridge.run_cli(args)
        strict_override = True if getattr(args, 'strict', False) else None
        cfg = schema.load_gate_config(
            project_dir=args.project,
            config_path=args.config,
            strict_override=strict_override,
        )
        if args.command == 'snapshot':
            return _cmd_snapshot(args, cfg, exec_fn)
        if args.command == 'compare':
            return _cmd_compare(args, cfg, exec_fn)
        if args.command == 'check':
            return _cmd_check(args, cfg, exec_fn)
        raise schema.ConfigError(f'unknown command: {args.command}')
    except runner.EnvNoisyError as exc:
        print(f'perf-gate: NOISY: {exc}', file=sys.stderr)
        return schema.EXIT_ENV_NOISY
    except (schema.ConfigError, ValueError, FileNotFoundError) as exc:
        print(f'perf-gate: config/input error: {exc}', file=sys.stderr)
        return schema.EXIT_CONFIG
    except runner.RunnerError as exc:
        print(f'perf-gate: runner error: {exc}', file=sys.stderr)
        return schema.EXIT_FAIL


if __name__ == '__main__':
    sys.exit(main())
