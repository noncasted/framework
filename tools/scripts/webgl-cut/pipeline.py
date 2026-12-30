"""End-to-end automated WebGL WASM cutting and gameplay verification pipeline (framework core).

Project-specific values (adapter module, export/pack commands, optional post-strip hook,
symbol registry, cluster URL, startup budget) come from `<project>/.claude/webgl-cut.json`
or explicit CLI flags. Zero game-specific logic lives here.
"""

import argparse
import datetime
import hashlib
import json
import os
import shutil
import subprocess
import sys
import urllib.request
from pathlib import Path

from harden import harden_build
from player import BIN, file as build_file, read, sha
from post_dead_data import find_dead_data_project
from profile import instrument, merge
from retention import portable, remember as remember_shapes
from strip import build as strip_build, verify_bare_exports
from symbols import (
    POLICY_PATH,
    load_symbol_map,
    save_symbol_registry,
    summarize_profile,
)
from traces import extract as extract_traps, scan_console

HERE = Path(__file__).resolve().parent
RUNNER = HERE / "runner.mjs"
PERF_GATE = HERE.parent / "web-bench" / "gate" / "perf_gate.py"


def run_perf_gate(project_root, ship_dir, suite_report_path, out, platform, baseline=None, strict=False):
    snap_path = out / "perf-snapshot.json"
    if suite_report_path and suite_report_path.is_file():
        snap_cmd = [
            sys.executable, str(PERF_GATE), "snapshot",
            "--from-suite-report", str(suite_report_path),
            "--build", str(ship_dir),
            "--out", str(snap_path),
            "--project", str(project_root),
            "--build-id", str(platform),
        ]
        snap_proc = subprocess.run(snap_cmd, cwd=project_root)
        if snap_proc.returncode != 0:
            return snap_proc.returncode
    head_arg = str(snap_path) if snap_path.is_file() else str(ship_dir)
    if baseline is not None:
        base_path = resolve_project_path(project_root, baseline)
        if not base_path.exists():
            print(f"[pipeline] ERROR: --perf-gate-baseline not found: {base_path}", file=sys.stderr)
            return 2
        if base_path.is_dir():
            cmd = [sys.executable, str(PERF_GATE), "compare", "--base", str(base_path), "--head", str(ship_dir)]
        elif base_path.suffix.lower() != ".json":
            print(
                f"[pipeline] ERROR: --perf-gate-baseline must be a .json snapshot file or build directory: {base_path}",
                file=sys.stderr,
            )
            return 2
        elif snap_path.is_file():
            cmd = [
                sys.executable, str(PERF_GATE), "compare", "--from-snapshots",
                "--base", str(base_path), "--head", str(snap_path),
            ]
        else:
            cmd = [sys.executable, str(PERF_GATE), "check", "--baseline", str(base_path), "--build", str(ship_dir)]
    else:
        cmd = [sys.executable, str(PERF_GATE), "check", "--build", head_arg]
    cmd += [
        "--project", str(project_root),
        "--candidate-build", str(ship_dir),
        "--md-out", str(out / "perf-gate.md"),
        "--json-out", str(out / "perf-gate.json"),
    ]
    if strict:
        cmd.append("--strict")
    return subprocess.run(cmd, cwd=project_root).returncode


def load_project_config(project_root, config_path=None):
    project_root = Path(project_root).resolve()
    path = Path(config_path).resolve() if config_path else (project_root / ".claude/webgl-cut.json")
    if not path.is_file():
        if config_path:
            raise FileNotFoundError(f"Missing webgl-cut config: {path}")
        return {}
    data = json.loads(path.read_text())
    if not isinstance(data, dict):
        raise ValueError(f"Expected JSON object in {path}")
    return data


def resolve_project_path(project_root, value):
    if value is None:
        return None
    p = Path(value)
    return p if p.is_absolute() else (Path(project_root).resolve() / p)


def format_cmd(template, **variables):
    return [str(part).format(**variables) for part in template]


def measure_build(build_dir):
    build_dir = Path(build_dir)
    wasm = build_file(build_dir, ".wasm.br").stat().st_size
    data = build_file(build_dir, ".data.br").stat().st_size
    framework = build_file(build_dir, ".framework.js.br").stat().st_size
    loader_path = next(
        (p for p in (build_dir / "Build").iterdir() if p.name.endswith((".loader.js", ".loader.js.br"))),
        None,
    )
    loader = loader_path.stat().st_size if loader_path else 0
    total_dir = sum(p.stat().st_size for p in build_dir.rglob("*") if p.is_file())
    streaming = (
        sum(p.stat().st_size for p in (build_dir / "StreamingAssets").rglob("*") if p.is_file())
        if (build_dir / "StreamingAssets").exists()
        else 0
    )
    return {
        "wasm": wasm,
        "data": data,
        "framework": framework,
        "loader": loader,
        "startup": wasm + data + framework + loader,
        "streaming": streaming,
        "total": total_dir,
    }


def dir_hashes(build_dir):
    build_dir = Path(build_dir)
    files = sorted(
        (p for p in build_dir.rglob("*") if p.is_file()),
        key=lambda p: p.relative_to(build_dir).as_posix(),
    )
    return {
        p.relative_to(build_dir).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
        for p in files
    }


def format_dir_hashes(hashes):
    return "".join(f"{digest}  {rel}\n" for rel, digest in sorted(hashes.items()))


def warn_stale_chromium():
    """Warn if pre-existing headless Chromium/SwiftShader processes are burning high host CPU."""
    if not shutil.which("ps"):
        return []
    try:
        out = subprocess.check_output(
            ["ps", "-eo", "pid=,pcpu=,etime=,args="], text=True, stderr=subprocess.DEVNULL
        )
    except Exception:
        return []
    hot = []
    for line in out.splitlines():
        parts = line.strip().split(None, 3)
        if len(parts) < 4:
            continue
        pid, pcpu, etime, cmd = parts
        try:
            cpu_val = float(pcpu)
        except ValueError:
            continue
        if cpu_val >= 50.0 and ("chrom" in cmd.lower()) and ("headless" in cmd.lower() or "swiftshader" in cmd.lower()):
            hot.append({"pid": int(pid), "cpu": cpu_val, "etime": etime})
    if hot:
        summary = ", ".join(f"pid={p['pid']} ({p['cpu']:.0f}% CPU, {p['etime']})" for p in hot[:6])
        print(
            f"[pipeline] WARNING: detected {len(hot)} pre-existing high-CPU Chromium/SwiftShader process(es): "
            f"{summary}. Stale browser instances can cause training timeouts and P2P lag.",
            file=sys.stderr,
        )
    return hot


def check_preflight(project_root, cluster_url=None, unit_test_commands=None, run_tests=True):
    for tool in ("brotli", "node", "python3"):
        if not shutil.which(tool):
            raise RuntimeError(f"Required tool not found on PATH: {tool}")
    for binary in ("wasm-opt", "wasm-split", "wasm-dis"):
        if not (BIN / binary).is_file():
            raise RuntimeError(f"Missing Binaryen tool: {BIN / binary}")
    warn_stale_chromium()
    if cluster_url:
        try:
            with urllib.request.urlopen(cluster_url, timeout=3) as resp:
                if resp.status != 200:
                    raise RuntimeError(f"Cluster {cluster_url} returned HTTP {resp.status}")
        except Exception as exc:
            raise RuntimeError(
                f"Local dev cluster is not ready at {cluster_url} ({exc}). "
                "Start it first with: .claude/skills/control/control cluster start"
            ) from exc
    if run_tests:
        subprocess.run(
            [sys.executable, "-m", "unittest", "discover", "-s", str(HERE / "tests"), "-p", "test_*.py"],
            cwd=project_root,
            check=True,
        )
        fw_js_tests = sorted(str(p) for p in (HERE / "tests").glob("*.test.mjs"))
        if fw_js_tests:
            subprocess.run(["node", "--test", *fw_js_tests], cwd=project_root, check=True)
        for cmd in unit_test_commands or []:
            subprocess.run(cmd, cwd=project_root, check=True)


def run_suite_cmd(
    project_root,
    adapter_path,
    build_dir,
    out_dir,
    mode,
    groups,
    concurrency,
    boot_spans,
    base_port,
    *,
    allow_negative=False,
):
    cmd = [
        "node",
        str(RUNNER),
        "--cwd",
        str(project_root),
        "--adapter",
        str(adapter_path),
        "--build",
        str(build_dir),
        "--out",
        str(out_dir),
        "--mode",
        mode,
        "--groups",
        groups,
        "--concurrency",
        str(concurrency),
        "--boot-spans",
        "1" if boot_spans else "0",
        "--base-port",
        str(base_port),
    ]
    if allow_negative:
        cmd.append("--allow-negative")
    proc = subprocess.run(cmd, cwd=project_root)
    report_path = Path(out_dir) / "suite-report.json"
    if not report_path.is_file():
        raise RuntimeError(f"Suite produced no report (exit {proc.returncode}): {out_dir}")
    return proc.returncode, json.loads(report_path.read_text())


def recover_round_traps(candidate_dir, packed_dir, report, traps_dir, round_num, work_registry):
    traps_dir.mkdir(parents=True, exist_ok=True)
    recovered_events = []
    new_symbols = {}
    seen_indices = set()
    for item in report.get("traps", []):
        case_id = item["caseId"]
        trap_path = Path(item["trapPath"]) if item.get("trapPath") else None
        console_path = Path(item["consolePath"]) if item.get("consolePath") else None
        entries = []
        if trap_path and trap_path.is_file() and console_path and console_path.is_file():
            case_traps = traps_dir / f"r{round_num}-{case_id}"
            case_traps.mkdir(parents=True, exist_ok=True)
            try:
                entries = extract_traps(
                    candidate_dir, trap_path, console_path, case_traps, source=packed_dir
                )
            except ValueError:
                entries = []
        if console_path and console_path.is_file():
            for entry in scan_console(candidate_dir, console_path, source=packed_dir):
                if all(e["functionIndex"] != entry["functionIndex"] for e in entries):
                    entries.append(entry)
        if not entries and trap_path and trap_path.is_file():
            raw_ev = json.loads(trap_path.read_text())
            if raw_ev.get("event") == "STRIPPED_FUNCTION_CALLED":
                entries = [raw_ev]
        for entry in entries:
            idx = entry["functionIndex"]
            if idx in seen_indices:
                continue
            seen_indices.add(idx)
            ev_file = traps_dir / f"r{round_num}-{case_id}-{idx}.json"
            if not ev_file.exists():
                ev_file.write_text(json.dumps(entry, indent=2) + "\n")
            recovered_events.append(ev_file)
            key = entry.get("symbolKey")
            if key:
                new_symbols[key] = {
                    "reason": f"auto-recovered trap in {case_id} (round {round_num})",
                    "category": entry.get("category", "unknown"),
                }
    if new_symbols:
        added, total = save_symbol_registry(work_registry, new_symbols)
        print(f"[pipeline] Recovered {len(seen_indices)} trapped functions ({added} new symbols, {total} total)")
    elif seen_indices:
        print(f"[pipeline] Recovered {len(seen_indices)} trapped function indices (no symbol names available)")
    return recovered_events, new_symbols


def apply_post_strip_hook(project_root, src_dir, dst_dir, post_strip_cmd):
    if not post_strip_cmd:
        return src_dir
    cmd = format_cmd(post_strip_cmd, src=str(src_dir), dst=str(dst_dir))
    subprocess.run(cmd, cwd=project_root, check=True)
    return dst_dir if Path(dst_dir).exists() else src_dir


def run_negative_self_test(
    project_root,
    adapter_path,
    packed_dir,
    profile_path,
    out_dir,
    window,
    gufa,
    strip_scope,
    policy_path,
    work_registry,
    base_port,
    negative_probe_cmd=None,
    extra_retained=(),
    events=(),
):
    raw = read(packed_dir, ".wasm.br")
    from wasm_binary import Module
    import struct

    flags = list(struct.iter_unpack("<I", profile_path.read_bytes()[8:]))
    bodies = Module(raw).bodies()
    observed_bodies = sorted(
        [(end - start, idx) for (idx, start, end), (hit,) in zip(bodies, flags, strict=True) if hit and idx > 0],
        reverse=True,
    )
    if not observed_bodies:
        raise RuntimeError("No observed functions available for negative self-test")
    forced_id = observed_bodies[0][1]
    neg_build = out_dir / "negative-build"
    neg_run = out_dir / "negative-run"
    strip_build(
        packed_dir,
        neg_build,
        profile_path,
        0,
        force=forced_id,
        events=events,
        window=window,
        gufa=gufa,
        strip_scope=strip_scope,
        policy_path=policy_path,
        symbol_registry_path=work_registry,
        extra_retained=extra_retained,
    )
    if negative_probe_cmd:
        cmd = format_cmd(negative_probe_cmd, build=str(neg_build), out=str(neg_run), port=str(base_port + 500))
        proc = subprocess.run(
            cmd,
            cwd=project_root,
            env={**os.environ, "SIZE_PORT": str(base_port + 500)},
        )
        trap_path = neg_run / "page0.trap.json"
        if proc.returncode == 0 or not trap_path.is_file():
            raise RuntimeError(f"Negative self-test failed to trap forced function {forced_id}")
        trap = json.loads(trap_path.read_text())
        if trap.get("event") != "STRIPPED_FUNCTION_CALLED":
            raise RuntimeError(f"Negative self-test expected STRIPPED_FUNCTION_CALLED, got {trap}")
        trapped_id = trap.get("functionIndex")
        if type(trapped_id) is not int or trapped_id != forced_id:
            raise RuntimeError(
                f"Negative self-test trapped function {trapped_id}, expected forced {forced_id}"
            )
    else:
        code, rep = run_suite_cmd(
            project_root,
            adapter_path,
            neg_build,
            neg_run,
            "validate",
            "boot",
            1,
            False,
            base_port + 500,
            allow_negative=True,
        )
        traps = rep.get("traps") or []
        if code == 0 or not traps:
            raise RuntimeError(f"Negative self-test failed to trap forced function {forced_id}")
        trap_indices = [t.get("functionIndex") for t in traps]
        if any(type(idx) is not int or idx != forced_id for idx in trap_indices):
            raise RuntimeError(
                f"Negative self-test trapped functions {trap_indices}, expected only forced {forced_id}"
            )
        trapped_id = trap_indices[0]
    print(f"[pipeline] Negative self-test PASS: forced {forced_id}, trapped {trapped_id}")
    return {"forced": forced_id, "trapped": trapped_id, "ok": True}


def write_markdown_report(path, summary):
    m_packed = summary["sizes"]["packed"]
    m_ship = summary["sizes"]["ship"]
    saved = m_packed["startup"] - m_ship["startup"]
    pct = (saved / m_packed["startup"] * 100.0) if m_packed["startup"] else 0.0
    lines = [
        "# Automated WebGL WASM Cut & Verification Report",
        "",
        f"- **Platform**: `{summary['platform']}`",
        f"- **Strip scope**: `{summary['stripScope']}` (threshold `{summary['threshold']}` B, GUFA `{summary['gufa']}`, post-dead-data `{summary['postDeadData']}`, bare release `{summary['releaseBare']}`)",
        f"- **Removed functions**: `{summary['removedCount']:,}`",
        f"- **Rounds**: `{summary['rounds']}` (status: **{summary['status']}**)",
        f"- **Deterministic repro**: `{summary['reproducible']}`",
        f"- **Budget (`{summary['budget']:,}` B)**: delta `{m_ship['startup'] - summary['budget']:+,}` B",
        "",
        "## Payload Sizes (bytes)",
        "",
        "| Stage | WASM.br | Data.br | Framework.br | Loader | Startup (4 files) | Total dir |",
        "|---|---:|---:|---:|---:|---:|---:|",
        f"| Packed control | {m_packed['wasm']:,} | {m_packed['data']:,} | {m_packed['framework']:,} | {m_packed['loader']:,} | {m_packed['startup']:,} | {m_packed['total']:,} |",
        f"| Stripped ship | {m_ship['wasm']:,} | {m_ship['data']:,} | {m_ship['framework']:,} | {m_ship['loader']:,} | {m_ship['startup']:,} | {m_ship['total']:,} |",
        f"| Delta | {m_ship['wasm'] - m_packed['wasm']:+,} | {m_ship['data'] - m_packed['data']:+,} | {m_ship['framework'] - m_packed['framework']:+,} | {m_ship['loader'] - m_packed['loader']:+,} | {-saved:+,} ({-pct:.1f}%) | {m_ship['total'] - m_packed['total']:+,} |",
        "",
    ]
    if summary.get("policyBreakdown"):
        lines += [
            "## Symbol Policy Breakdown",
            "",
            "| Category | Total | Observed | Protected | Strippable | Raw Bytes | Strippable Bytes |",
            "|---|---:|---:|---:|---:|---:|---:|",
        ]
        for cat, row in sorted(summary["policyBreakdown"].items()):
            lines.append(
                f"| `{cat}` | {row['total']:,} | {row['observed']:,} | {row['protected']:,} | {row['strippable']:,} | {row['totalBytes']:,} | {row['strippableBytes']:,} |"
            )
        lines.append("")
    val = summary.get("validationSummary")
    if val:
        lines += [
            "## Automated Gameplay Verification",
            "",
            f"- **Cases**: `{val['passed']}/{val['total']}` passed (`{val['failed']}` failed, `{val['traps']}` traps)",
            f"- **Audio verified cases**: `{val['audioVerifiedCases']}`",
        ]
        bare_val = summary.get("bareValidationSummary")
        if bare_val:
            lines.append(
                f"- **Bare verify cases**: `{bare_val['passed']}/{bare_val['total']}` passed (`{bare_val['failed']}` failed, `{bare_val['traps']}` traps)"
            )
        if summary.get("hardening"):
            h = summary["hardening"]
            lines.append(
                f"- **Player hardening**: `storageGuarded={h.get('storageGuarded')}`, `audioDecodeGuarded={h.get('audioDecodeGuarded')}`"
            )
        if summary.get("bareDiagnosticExports") is not None:
            lines.append(f"- **Bare diagnostic exports**: `{len(summary['bareDiagnosticExports'])}`")
        lines.append("")
    Path(path).write_text("\n".join(lines) + "\n")


def run_pipeline(args):
    project_root = Path(args.project).resolve()
    cfg = load_project_config(project_root, args.config)

    adapter = resolve_project_path(project_root, args.adapter or cfg.get("adapter"))
    if adapter is None or not adapter.is_file():
        raise FileNotFoundError(
            f"Suite adapter not found: {adapter}. Pass --adapter or configure 'adapter' in .claude/webgl-cut.json"
        )
    policy_path = resolve_project_path(project_root, args.policy or cfg.get("policy")) or POLICY_PATH
    symbol_registry = resolve_project_path(project_root, args.symbol_registry or cfg.get("symbolRegistry"))
    shapes_registry = resolve_project_path(project_root, cfg.get("shapesRegistry"))
    cluster_url = args.cluster_url if args.cluster_url is not None else cfg.get("clusterUrl")
    budget = args.budget if args.budget is not None else int(cfg.get("budget", 4_500_000))
    concurrency = args.concurrency if args.concurrency is not None else int(cfg.get("concurrency", 8))
    post_strip_cmd = None if args.no_post_strip else cfg.get("postStripCmd")
    export_cmd = cfg.get("exportCmd")
    pack_cmd = cfg.get("packCmd")
    unit_test_commands = cfg.get("unitTestCommands") or []
    negative_probe_cmd = cfg.get("negativeProbeCmd")
    release_bare = resolve_bool(args.release_bare, cfg.get("releaseBare"), True)
    persist_registry = resolve_bool(args.persist_registry, cfg.get("persistRegistry"), True)
    negative_check = resolve_bool(args.negative_check, cfg.get("negativeCheck"), True)
    enable_harden = resolve_bool(args.harden, cfg.get("harden"), True)
    bare_verify_groups = args.bare_verify_groups or cfg.get("bareVerifyGroups") or args.groups
    if "BINARYEN_CORES" not in os.environ:
        os.environ["BINARYEN_CORES"] = str(min(6, os.cpu_count() or 1))

    out = resolve_out_dir(project_root, args.out, args.platform, cfg)
    if out.exists():
        raise FileExistsError(f"Choose an unused output directory: {out}")
    out.mkdir(parents=True)

    if not args.skip_preflight:
        print("[pipeline] Stage 1: Preflight checks")
        check_preflight(
            project_root,
            cluster_url=cluster_url,
            unit_test_commands=unit_test_commands,
            run_tests=not args.skip_unit_tests,
        )

    # Stage 2: Build or reuse lean packed build
    if args.reuse_packed:
        packed = args.reuse_packed.resolve()
        print(f"[pipeline] Stage 2: Reusing packed build {packed}")
    else:
        if args.reuse_export:
            export_dir = args.reuse_export.resolve()
            print(f"[pipeline] Stage 2a: Reusing lean export {export_dir}")
        else:
            if not export_cmd:
                raise RuntimeError("No --reuse-packed/--reuse-export given and no exportCmd in .claude/webgl-cut.json")
            export_dir = out / "export"
            print(f"[pipeline] Stage 2a: Building lean Unity export ({args.platform} @ {args.rev})")
            subprocess.run(
                format_cmd(export_cmd, rev=args.rev, platform=args.platform, export=str(export_dir)),
                cwd=project_root,
                check=True,
            )
        packed = export_dir / "packed"
        if not packed.exists():
            if not pack_cmd:
                raise RuntimeError("Export has no packed/ output and no packCmd configured in .claude/webgl-cut.json")
            print(f"[pipeline] Stage 2b: Packing lean export -> {packed}")
            subprocess.run(
                format_cmd(pack_cmd, export=str(export_dir), packed=str(packed)),
                cwd=project_root,
                check=True,
            )

    raw_packed = read(packed, ".wasm.br")
    has_symbols = load_symbol_map(packed, expected_original=sha(raw_packed)) is not None
    effective_scope = args.strip_scope or cfg.get("stripScope")
    if effective_scope is None:
        effective_scope = "engine-bcl-1hop" if has_symbols else "legacy"
    # Matching a project fingerprint can only prevent a removal. Resolve once against
    # the packed input so every build (including the negative probe) uses the same IDs.
    extra_retained = set()
    if cfg.get("protectAllShapes"):
        if not shapes_registry or not shapes_registry.is_file():
            raise FileNotFoundError(
                f"protectAllShapes requires an existing shapesRegistry file (may be empty on first run): {shapes_registry}"
            )
        extra_retained = portable(raw_packed, shapes_registry)
    dd_project = find_dead_data_project(packed)
    use_post_dd = args.post_dead_data if args.post_dead_data is not None else (dd_project is not None)
    print(
        f"[pipeline] Packed WASM SHA-256={sha(raw_packed)[:12]} symbols={has_symbols} "
        f"scope={effective_scope} postDeadData={use_post_dd} releaseBare={release_bare} "
        f"persistRegistry={persist_registry} negativeCheck={negative_check}"
    )

    # Stage 3: Instrument & Train
    train_dir = out / "train"
    train_runs = out / "train-runs"
    observed_profile = out / "observed.profile"
    if args.reuse_profile:
        shutil.copy2(args.reuse_profile, observed_profile)
        shutil.copy2(Path(str(args.reuse_profile) + ".json"), Path(str(observed_profile) + ".json"))
        print(f"[pipeline] Stage 3: Reusing observed profile {args.reuse_profile}")
    else:
        print("[pipeline] Stage 3a: Instrumenting packed build")
        instrument(packed, train_dir)
        print(f"[pipeline] Stage 3b: Running automated training suite ({args.groups})")
        train_exit, train_report = run_suite_cmd(
            project_root, adapter, train_dir, train_runs, "train", args.groups, concurrency, False, args.base_port
        )
        if train_exit or train_report["summary"]["failed"]:
            raise RuntimeError(f"Training failed, refusing partial coverage: {train_runs}")
        profile_paths = [Path(p) for p in train_report.get("profiles", [])]
        if not profile_paths:
            raise RuntimeError("Training suite produced zero coverage profiles")
        print(f"[pipeline] Stage 3c: Merging {len(profile_paths)} profiles")
        merge(packed, observed_profile, profile_paths)

    if has_symbols:
        cov = summarize_profile(
            packed,
            observed_profile,
            scope=effective_scope if effective_scope != "legacy" else "engine-bcl-1hop",
            policy_path=policy_path,
            registry_path=symbol_registry,
            extra_retained=extra_retained,
        )
        (out / "coverage-summary.json").write_text(json.dumps(cov, indent=2) + "\n")
        print(
            f"[pipeline] Coverage: {cov['observed']}/{cov['totalFunctions']} observed, "
            f"{cov['protected']} protected, {cov['strippable']} strippable"
        )

    work_registry = out / "retained-symbols.work.json"
    if symbol_registry and symbol_registry.is_file():
        shutil.copy2(symbol_registry, work_registry)
    else:
        work_registry.write_text('{"version": 1, "symbols": {}}\n')

    # Stage 4 & 5: Strip -> Validate -> Auto-Converge Loop
    discovered_events = []
    all_new_symbols = {}
    winner_dir = None
    winner_manifest = None
    last_val_report = None
    last_candidate_dir = None
    last_candidate_manifest = None
    rounds_run = 0

    last_hardening = None
    for r in range(1, args.max_rounds + 1):
        rounds_run = r
        base_cand = out / f"round-{r}-base"
        final_cand = out / f"round-{r}"
        val_dir = out / f"validate-{r}"
        print(f"[pipeline] Round {r}/{args.max_rounds}: Stripping ({effective_scope}, threshold={args.threshold})")
        strip_build(
            packed,
            base_cand,
            observed_profile,
            args.threshold,
            events=discovered_events,
            window=args.window,
            gufa=args.gufa,
            bare=False,
            post_dead_data=use_post_dd,
            dead_data_project=dd_project if use_post_dd else None,
            strip_scope=effective_scope,
            policy_path=policy_path,
            symbol_registry_path=work_registry,
            extra_retained=extra_retained,
        )
        if enable_harden:
            last_hardening = harden_build(base_cand, window=args.window)
        candidate = apply_post_strip_hook(project_root, base_cand, final_cand, post_strip_cmd)
        last_candidate_dir = candidate
        last_candidate_manifest = json.loads(Path(str(candidate) + ".json").read_text())
        print(f"[pipeline] Round {r}/{args.max_rounds}: Running full automated validation suite")
        exit_code, val_report = run_suite_cmd(
            project_root,
            adapter,
            candidate,
            val_dir,
            "validate",
            args.groups,
            concurrency,
            args.boot_spans,
            args.base_port + r * 400,
        )
        last_val_report = val_report
        if exit_code == 0 and val_report["summary"]["failed"] == 0 and not val_report["summary"]["audioFailed"]:
            winner_dir = candidate
            winner_manifest = json.loads(Path(str(candidate) + ".json").read_text())
            print(
                f"[pipeline] Round {r}/{args.max_rounds}: VALIDATION PASSED "
                f"({val_report['summary']['passed']}/{val_report['summary']['total']})"
            )
            break

        if not val_report.get("traps"):
            print(f"[pipeline] Round {r}/{args.max_rounds}: Non-trap failures detected — stopping auto-converge")
            break

        new_ev, new_syms = recover_round_traps(
            candidate, packed, val_report, out / "traps", r, work_registry
        )
        if not new_ev:
            print(f"[pipeline] Round {r}/{args.max_rounds}: Could not recover trap indices — stopping")
            break
        discovered_events.extend(new_ev)
        all_new_symbols.update(new_syms)

    # Stage 6: Bare release emit, reproducibility check, negative self-test, ship copy, report
    reproducible = False
    negative_res = None
    bare_val_report = None
    bare_diag_exports = None
    ship_dir = out / "ship"
    if winner_dir is not None:
        final_source = winner_dir
        final_manifest = winner_manifest
        if release_bare:
            print("[pipeline] Stage 6a: Emitting bare release build (dropping __cold_id diagnostics)")
            bare_base = out / "bare-base"
            bare_final = out / "bare"
            strip_build(
                packed,
                bare_base,
                observed_profile,
                args.threshold,
                events=discovered_events,
                window=args.window,
                gufa=args.gufa,
                bare=True,
                post_dead_data=use_post_dd,
                dead_data_project=dd_project if use_post_dd else None,
                strip_scope=effective_scope,
                policy_path=policy_path,
                symbol_registry_path=work_registry,
                extra_retained=extra_retained,
            )
            if enable_harden:
                last_hardening = harden_build(bare_base, window=args.window)
            final_source = apply_post_strip_hook(project_root, bare_base, bare_final, post_strip_cmd)
            bare_diag_exports = verify_bare_exports(read(final_source, ".wasm.br"))
            if bare_diag_exports:
                raise RuntimeError(
                    f"Bare release WASM leaked forbidden diagnostic exports: {bare_diag_exports}"
                )
            final_manifest = json.loads(Path(str(final_source) + ".json").read_text())
            print(f"[pipeline] Stage 6b: Verifying bare release build ({bare_verify_groups})")
            bare_code, bare_val_report = run_suite_cmd(
                project_root,
                adapter,
                final_source,
                out / "validate-bare",
                "validate",
                bare_verify_groups,
                concurrency,
                args.boot_spans,
                args.base_port + (args.max_rounds + 1) * 400,
            )
            if bare_code != 0 or bare_val_report["summary"]["failed"] != 0 or bare_val_report["summary"]["audioFailed"]:
                raise RuntimeError(f"Bare release verification failed: {bare_val_report['summary']}")

        repro_base = out / "repro-base"
        repro_final = out / "repro"
        strip_build(
            packed,
            repro_base,
            observed_profile,
            args.threshold,
            events=discovered_events,
            window=args.window,
            gufa=args.gufa,
            bare=release_bare,
            post_dead_data=use_post_dd,
            dead_data_project=dd_project if use_post_dd else None,
            strip_scope=effective_scope,
            policy_path=policy_path,
            symbol_registry_path=work_registry,
            extra_retained=extra_retained,
        )
        if enable_harden:
            harden_build(repro_base, window=args.window)
        repro_dir = apply_post_strip_hook(project_root, repro_base, repro_final, post_strip_cmd)
        h_win = dir_hashes(final_source)
        h_rep = dir_hashes(repro_dir)
        if h_win != h_rep:
            raise RuntimeError("Reproducibility check failed: second pack differs from winning build")
        reproducible = True
        shutil.copytree(final_source, ship_dir)
        shutil.copy2(Path(str(final_source) + ".json"), Path(str(ship_dir) + ".json"))
        winner_manifest = final_manifest
        (out / "ship.sha256").write_text(format_dir_hashes(h_win))
        if negative_check:
            negative_res = run_negative_self_test(
                project_root,
                adapter,
                packed,
                observed_profile,
                out,
                args.window,
                args.gufa,
                effective_scope,
                policy_path,
                work_registry,
                args.base_port,
                negative_probe_cmd=negative_probe_cmd,
                extra_retained=extra_retained,
                events=discovered_events,
            )
        if persist_registry:
            if all_new_symbols and symbol_registry:
                save_symbol_registry(symbol_registry, all_new_symbols)
            if shapes_registry:
                remember_shapes(packed, [observed_profile], shapes_registry)

    perf_gate_code = None
    if getattr(args, "perf_gate", False) and winner_dir is not None and ship_dir.exists():
        bare_suite = out / "validate-bare" / "suite-report.json"
        round_suite = out / f"validate-{rounds_run}" / "suite-report.json"
        suite_report_path = bare_suite if bare_suite.is_file() else round_suite
        print("[pipeline] Stage 7: Running perf-gate")
        perf_gate_code = run_perf_gate(
            project_root,
            ship_dir,
            suite_report_path,
            out,
            args.platform,
            baseline=getattr(args, "perf_gate_baseline", None),
            strict=bool(getattr(args, "perf_gate_strict", False)),
        )

    measured_ship = ship_dir if ship_dir.exists() else (last_candidate_dir or packed)
    ship_sizes = measure_build(measured_ship)
    report_manifest = winner_manifest or last_candidate_manifest
    removed_list = (report_manifest or {}).get("removed") or []
    summary = {
        "status": "PASS" if winner_dir is not None else "FAIL",
        "platform": args.platform,
        "rev": args.rev,
        "packed": str(packed),
        "ship": str(ship_dir) if ship_dir.exists() else None,
        "stripScope": effective_scope,
        "threshold": args.threshold,
        "window": args.window,
        "gufa": args.gufa,
        "postDeadData": use_post_dd,
        "postDeadDataStats": (report_manifest or {}).get("postDeadData"),
        "releaseBare": release_bare,
        "hardening": last_hardening,
        "bareDiagnosticExports": bare_diag_exports,
        "removedCount": len(removed_list) if isinstance(removed_list, list) else int(removed_list),
        "rounds": rounds_run,
        "reproducible": reproducible,
        "negativeCheck": negative_res,
        "budget": budget,
        "withinBudget": ship_sizes["startup"] <= budget,
        "recoveredSymbols": sorted(all_new_symbols.keys()),
        "policyBreakdown": (report_manifest or {}).get("policy", {}).get("breakdown") if report_manifest else None,
        "sizes": {
            "packed": measure_build(packed),
            "ship": ship_sizes,
        },
        "validationSummary": last_val_report["summary"] if last_val_report else None,
        "bareValidationSummary": bare_val_report["summary"] if bare_val_report else None,
        "perfGateExitCode": perf_gate_code,
    }
    (out / "report.json").write_text(json.dumps(summary, indent=2) + "\n")
    write_markdown_report(out / "report.md", summary)
    print(f"[pipeline] Done: status={summary['status']} report={out / 'report.md'}")
    if summary["status"] != "PASS":
        sys.exit(1)
    if perf_gate_code not in (None, 0):
        sys.exit(perf_gate_code)
    return summary


def resolve_bool(cli_value, cfg_value, default):
    if cli_value is not None:
        return bool(cli_value)
    if cfg_value is not None:
        return bool(cfg_value)
    return bool(default)


def resolve_out_dir(project_root, cli_out, platform, cfg):
    if cli_out is not None:
        return Path(cli_out).resolve()
    base = cfg.get("outBaseDir") or "builds"
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    return (Path(project_root).resolve() / base / f"{platform}-cut-{stamp}").resolve()


def build_parser():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--project", type=Path, default=Path.cwd(), help="Consumer project root directory")
    cli.add_argument("--config", type=Path, default=None, help="Path to webgl-cut.json (default <project>/.claude/webgl-cut.json)")
    cli.add_argument("--platform", required=True, help="Target platform name (e.g. website, crazygames, itch)")
    cli.add_argument("--out", type=Path, default=None, help="Output directory (default builds/<platform>-cut-<timestamp>)")
    cli.add_argument("--rev", default="HEAD")
    cli.add_argument("--reuse-export", type=Path, default=None)
    cli.add_argument("--reuse-packed", type=Path, default=None)
    cli.add_argument("--reuse-profile", type=Path, default=None)
    cli.add_argument("--strip-scope", choices=["engine-bcl", "engine-bcl-1hop", "game-only", "all", "legacy"], default=None)
    cli.add_argument("--adapter", type=Path, default=None)
    cli.add_argument("--cluster-url", default=None)
    cli.add_argument("--policy", type=Path, default=None)
    cli.add_argument("--symbol-registry", type=Path, default=None)
    cli.add_argument("--threshold", type=int, default=0)
    cli.add_argument("--window", type=int, default=24, choices=range(10, 25))
    cli.add_argument("--gufa", action="store_true", default=True)
    cli.add_argument("--no-gufa", dest="gufa", action="store_false")
    cli.add_argument("--post-dead-data", action="store_true", default=None)
    cli.add_argument("--no-post-dead-data", dest="post_dead_data", action="store_false")
    cli.add_argument("--release-bare", action="store_true", default=None, help="Emit bare release build (default: on)")
    cli.add_argument("--no-release-bare", dest="release_bare", action="store_false")
    cli.add_argument("--bare-verify-groups", default=None)
    cli.add_argument("--no-post-strip", action="store_true", default=False)
    cli.add_argument("--groups", default="all")
    cli.add_argument("--concurrency", type=int, default=None)
    cli.add_argument("--boot-spans", action="store_true", default=True)
    cli.add_argument("--no-boot-spans", dest="boot_spans", action="store_false")
    cli.add_argument("--max-rounds", type=int, default=3)
    cli.add_argument("--budget", type=int, default=None)
    cli.add_argument("--base-port", type=int, default=8910)
    cli.add_argument("--persist-registry", action="store_true", default=None, help="Save recovered symbols/shapes to registry (default: on)")
    cli.add_argument("--no-persist-registry", dest="persist_registry", action="store_false")
    cli.add_argument("--negative-check", action="store_true", default=None, help="Run forced-trap negative self-test (default: on)")
    cli.add_argument("--no-negative-check", dest="negative_check", action="store_false")
    cli.add_argument("--harden", action="store_true", default=None, help="Apply storage/audio player hardening (default: on)")
    cli.add_argument("--no-harden", dest="harden", action="store_false")
    cli.add_argument("--skip-preflight", action="store_true")
    cli.add_argument("--skip-unit-tests", action="store_true")
    cli.add_argument("--perf-gate", action="store_true", default=False, help="Run web-bench/gate/perf_gate.py after verification passes")
    cli.add_argument("--perf-gate-baseline", type=Path, default=None, help="Explicit baseline snapshot JSON or build dir for --perf-gate")
    cli.add_argument("--perf-gate-strict", action="store_true", default=False, help="Treat perf-gate WARN as FAIL (exit 1)")
    return cli


if __name__ == "__main__":
    run_pipeline(build_parser().parse_args())
