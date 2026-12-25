"""Production telemetry cohort digest: build-over-build regression detection (GET /cohorts -> MD + perf-digest.json)."""
from __future__ import annotations

from dataclasses import dataclass
import json
import math
from pathlib import Path
from typing import Any

from common import SERVICE, USAGE, Failure

SCHEMA_VERSION = 1
VALID_TIERS = ("low-mobile", "mid-mobile", "high-mobile", "desktop", "unknown")
_VERDICT_RANK = {"NO_DATA": 0, "PASS": 1, "WARN": 2, "FAIL": 3}


@dataclass(frozen=True)
class MetricSpec:
    key: str
    label: str
    unit: str
    warn_pct: float
    fail_pct: float
    warn_abs: float | None = None
    fail_abs: float | None = None
    allow_negative: bool = False


METRIC_SPECS: tuple[MetricSpec, ...] = (
    MetricSpec("bootP50Ms", "Boot P50", "ms", warn_pct=5.0, fail_pct=10.0),
    MetricSpec("bootP95Ms", "Boot P95", "ms", warn_pct=5.0, fail_pct=10.0),
    MetricSpec("frameP95Ms", "Frame P95", "ms", warn_pct=5.0, fail_pct=10.0),
    MetricSpec("freezeRate", "Freeze Rate", "", warn_pct=25.0, fail_pct=50.0, warn_abs=0.02, fail_abs=0.05),
    MetricSpec("peakHeapMb", "Peak Heap", "MB", warn_pct=5.0, fail_pct=10.0),
    MetricSpec("heapGrowthMbPerMin", "Heap Growth", "MB/min", warn_pct=20.0, fail_pct=50.0, warn_abs=0.5, fail_abs=1.0, allow_negative=True),
    MetricSpec("errorRate", "Error Rate", "", warn_pct=25.0, fail_pct=50.0, warn_abs=0.02, fail_abs=0.05),
)


def _req_str(value: Any, name: str) -> str:
    if not isinstance(value, str) or not value.strip():
        raise Failure(SERVICE, f"cohorts payload invalid: {name} must be a non-empty string, got {value!r}")
    return value


def _req_nonneg_int(value: Any, name: str) -> int:
    if isinstance(value, bool) or not isinstance(value, int) or value < 0:
        raise Failure(SERVICE, f"cohorts payload invalid: {name} must be a non-negative integer, got {value!r}")
    return value


def _opt_metric_num(value: Any, name: str, *, allow_negative: bool) -> float | None:
    if value is None:
        return None
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        raise Failure(SERVICE, f"cohorts payload invalid: {name} must be a finite number or null, got {value!r}")
    num = float(value)
    if not math.isfinite(num) or (not allow_negative and num < 0.0):
        raise Failure(SERVICE, f"cohorts payload invalid: {name} out of range: {value!r}")
    return num


def _validate_group(raw: Any, index: int) -> dict[str, Any]:
    prefix = f"groups[{index}]"
    if not isinstance(raw, dict):
        raise Failure(SERVICE, f"cohorts payload invalid: {prefix} must be an object")
    for req in ("buildVersion", "deviceTier", "sessionCount", "startupCount", "sampleGpuModels"):
        if req not in raw:
            raise Failure(SERVICE, f"cohorts payload invalid: {prefix}.{req} is missing")

    build_version = _req_str(raw["buildVersion"], f"{prefix}.buildVersion")
    device_tier = _req_str(raw["deviceTier"], f"{prefix}.deviceTier")
    if device_tier not in VALID_TIERS:
        raise Failure(SERVICE, f"cohorts payload invalid: {prefix}.deviceTier unknown value {device_tier!r}")
    session_count = _req_nonneg_int(raw["sessionCount"], f"{prefix}.sessionCount")
    startup_count = _req_nonneg_int(raw["startupCount"], f"{prefix}.startupCount")

    gpus = raw["sampleGpuModels"]
    if not isinstance(gpus, list) or not all(isinstance(g, str) for g in gpus):
        raise Failure(SERVICE, f"cohorts payload invalid: {prefix}.sampleGpuModels must be a list of strings")

    validated: dict[str, Any] = {
        "buildVersion": build_version, "deviceTier": device_tier,
        "sessionCount": session_count, "startupCount": startup_count, "sampleGpuModels": list(gpus),
    }
    for spec in METRIC_SPECS:
        if spec.key not in raw:
            raise Failure(SERVICE, f"cohorts payload invalid: {prefix}.{spec.key} is missing")
        validated[spec.key] = _opt_metric_num(raw[spec.key], f"{prefix}.{spec.key}", allow_negative=spec.allow_negative)
    return validated


def _validate_payload(payload: Any) -> tuple[str, int | None, list[str], list[dict[str, Any]]]:
    if not isinstance(payload, dict):
        raise Failure(SERVICE, "cohorts payload invalid: expected JSON object")
    for req in ("generatedUtc", "builds", "groups"):
        if req not in payload:
            raise Failure(SERVICE, f"cohorts payload invalid: missing required field {req!r}")
    generated_utc = _req_str(payload["generatedUtc"], "generatedUtc")
    since_hours = payload.get("sinceHours")
    if since_hours is not None and (isinstance(since_hours, bool) or not isinstance(since_hours, int) or since_hours <= 0):
        raise Failure(SERVICE, f"cohorts payload invalid: sinceHours must be positive int or null, got {since_hours!r}")
    raw_builds = payload["builds"]
    if not isinstance(raw_builds, list) or not all(isinstance(b, str) and b.strip() for b in raw_builds):
        raise Failure(SERVICE, "cohorts payload invalid: builds must be a list of non-empty strings")
    raw_groups = payload["groups"]
    if not isinstance(raw_groups, list):
        raise Failure(SERVICE, "cohorts payload invalid: groups must be a list")
    groups = [_validate_group(g, idx) for idx, g in enumerate(raw_groups)]
    return generated_utc, since_hours, list(raw_builds), groups


def _select_builds(builds: list[str], baseline_build: str | None, candidate_build: str | None) -> tuple[str, str]:
    if bool(baseline_build) != bool(candidate_build):
        raise Failure(USAGE, "--baseline-build and --candidate-build must be provided together")
    if baseline_build and candidate_build:
        if baseline_build == candidate_build:
            raise Failure(USAGE, f"--baseline-build and --candidate-build must differ (both {baseline_build!r})")
        missing = [b for b in (baseline_build, candidate_build) if b not in builds]
        if missing:
            raise Failure(SERVICE, f"requested build(s) not present in /cohorts response: {', '.join(missing)} (available: {', '.join(builds) or 'none'})")
        return baseline_build, candidate_build
    if len(builds) < 2:
        raise Failure(SERVICE, f"cannot compare builds: /cohorts returned {len(builds)} build(s) ({', '.join(builds) or 'none'}); at least 2 required")
    return builds[-2], builds[-1]


def _eval_metric(spec: MetricSpec, base: float | None, cand: float | None) -> dict[str, Any]:
    if base is None or cand is None:
        return {"baseline": base, "candidate": cand, "deltaAbs": None, "deltaPct": None, "status": "NO_DATA"}
    delta_abs = round(cand - base, 6)
    delta_pct = round(((cand - base) / base) * 100.0, 2) if base > 0.0 else (0.0 if cand == base else None)
    is_fail = (delta_pct is not None and delta_pct >= spec.fail_pct) or (spec.fail_abs is not None and delta_abs >= spec.fail_abs)
    is_warn = (delta_pct is not None and delta_pct >= spec.warn_pct) or (spec.warn_abs is not None and delta_abs >= spec.warn_abs)
    status = "FAIL" if is_fail else ("WARN" if is_warn else "PASS")
    return {"baseline": base, "candidate": cand, "deltaAbs": delta_abs, "deltaPct": delta_pct, "status": status}


def _severity_key(cohort: dict[str, Any]) -> tuple[int, int, int, float, int]:
    deltas = cohort["deltas"]
    fail_n = sum(1 for d in deltas.values() if d["status"] == "FAIL")
    warn_n = sum(1 for d in deltas.values() if d["status"] == "WARN")
    max_pct = max((d["deltaPct"] for d in deltas.values() if d["deltaPct"] is not None), default=0.0)
    volume = cohort["sessionCount"] + cohort["startupCount"]
    return (_VERDICT_RANK[cohort["verdict"]], fail_n, warn_n, max_pct, volume)


def compute_digest(
    payload: Any,
    *,
    baseline_build: str | None = None,
    candidate_build: str | None = None,
) -> dict[str, Any]:
    """Validate a GET /cohorts payload and compute build-over-build regressions per device tier."""
    generated_utc, since_hours, builds, groups = _validate_payload(payload)
    base_ver, cand_ver = _select_builds(builds, baseline_build, candidate_build)

    by_key: dict[tuple[str, str], dict[str, Any]] = {}
    for group in groups:
        key = (group["buildVersion"], group["deviceTier"])
        if key in by_key:
            raise Failure(SERVICE, f"cohorts payload invalid: duplicate cohort for build={key[0]!r}, tier={key[1]!r}")
        by_key[key] = group

    base_tiers = {tier for build, tier in by_key if build == base_ver}
    cand_tiers = {tier for build, tier in by_key if build == cand_ver}
    common_tiers = [t for t in VALID_TIERS if t in base_tiers and t in cand_tiers]
    if not common_tiers:
        raise Failure(SERVICE, f"no overlapping device tiers between baseline {base_ver!r} and candidate {cand_ver!r}")

    cohorts: list[dict[str, Any]] = []
    for tier in common_tiers:
        base_g = by_key[(base_ver, tier)]
        cand_g = by_key[(cand_ver, tier)]
        deltas = {spec.key: _eval_metric(spec, base_g[spec.key], cand_g[spec.key]) for spec in METRIC_SPECS}
        regressed = [spec.key for spec in METRIC_SPECS if deltas[spec.key]["status"] in ("WARN", "FAIL")]
        verdict = max((d["status"] for d in deltas.values()), key=lambda s: _VERDICT_RANK[s], default="NO_DATA")
        if verdict == "NO_DATA":
            verdict = "PASS"
        gpus = list(dict.fromkeys([*cand_g["sampleGpuModels"], *base_g["sampleGpuModels"]]))
        cohorts.append({
            "deviceTier": tier, "verdict": verdict, "baseline": base_g, "candidate": cand_g,
            "deltas": deltas, "regressedMetrics": regressed, "sampleGpuModels": gpus,
            "sessionCount": cand_g["sessionCount"], "startupCount": cand_g["startupCount"],
        })

    cohorts.sort(key=_severity_key, reverse=True)
    overall = max((c["verdict"] for c in cohorts), key=lambda s: _VERDICT_RANK[s])
    worst_offenders = [
        {
            "deviceTier": c["deviceTier"], "verdict": c["verdict"],
            "regressedMetrics": list(c["regressedMetrics"]), "sessionCount": c["sessionCount"],
            "startupCount": c["startupCount"], "sampleGpuModels": list(c["sampleGpuModels"]),
        }
        for c in cohorts if c["verdict"] in ("WARN", "FAIL")
    ]
    return {
        "schemaVersion": SCHEMA_VERSION, "generatedUtc": generated_utc, "sinceHours": since_hours,
        "baselineBuild": base_ver, "candidateBuild": cand_ver, "verdict": overall,
        "cohorts": cohorts, "worstOffenders": worst_offenders,
    }


def _fmt_val(val: float | None, unit: str) -> str:
    if val is None:
        return "-"
    return f"{val:.3f}" if unit == "" else f"{val:.2f} {unit}"


def _fmt_delta(delta: dict[str, Any], unit: str) -> str:
    if delta["deltaAbs"] is None:
        return "-"
    sign = "+" if delta["deltaAbs"] > 0 else ""
    abs_str = f"{sign}{delta['deltaAbs']:.3f}" if unit == "" else f"{sign}{delta['deltaAbs']:.2f} {unit}"
    if delta["deltaPct"] is None:
        return abs_str
    psign = "+" if delta["deltaPct"] > 0 else ""
    return f"{abs_str} ({psign}{delta['deltaPct']:.1f}%)"


def render_markdown(digest_doc: dict[str, Any]) -> str:
    """Render a production cohort digest as human-readable Markdown."""
    since = f"{digest_doc['sinceHours']}h" if digest_doc["sinceHours"] is not None else "all"
    lines = [
        f"# Production Telemetry Digest: {digest_doc['verdict']}",
        "",
        f"- **Baseline Build:** `{digest_doc['baselineBuild']}`",
        f"- **Candidate Build:** `{digest_doc['candidateBuild']}`",
        f"- **Window:** `{since}` (generated `{digest_doc['generatedUtc']}`)",
    ]
    offenders = digest_doc["worstOffenders"]
    if offenders:
        lines.extend(["", "## Worst Offenders", ""])
        for off in offenders:
            gpus = ", ".join(off["sampleGpuModels"]) or "n/a"
            metrics = ", ".join(off["regressedMetrics"])
            lines.append(
                f"- `{off['deviceTier']}` **{off['verdict']}** (sessions={off['sessionCount']}, "
                f"startups={off['startupCount']}, GPUs: {gpus}) -> {metrics}"
            )
    else:
        lines.extend(["", "_No regressed device cohorts detected._"])

    for cohort in digest_doc["cohorts"]:
        gpus = ", ".join(cohort["sampleGpuModels"]) or "n/a"
        lines.extend([
            "",
            f"## Cohort: `{cohort['deviceTier']}` ({cohort['verdict']})",
            "",
            f"- Sessions: {cohort['baseline']['sessionCount']} -> {cohort['candidate']['sessionCount']} | "
            f"Startups: {cohort['baseline']['startupCount']} -> {cohort['candidate']['startupCount']} | GPUs: {gpus}",
            "",
            "| Metric | Baseline | Candidate | Delta | Status |",
            "|--------|---:|---:|---:|--------|",
        ])
        for spec in METRIC_SPECS:
            d = cohort["deltas"][spec.key]
            lines.append(
                f"| {spec.label} | {_fmt_val(d['baseline'], spec.unit)} | {_fmt_val(d['candidate'], spec.unit)} "
                f"| {_fmt_delta(d, spec.unit)} | {d['status']} |"
            )
    return "\n".join(lines) + "\n"


def render_json(digest_doc: dict[str, Any]) -> str:
    return json.dumps(digest_doc, indent=2, allow_nan=False) + "\n"


def run(api, arguments) -> None:
    """Subcommand entry point for `telemetry digest`."""
    builds_param = arguments.builds
    if not builds_param and arguments.baseline_build and arguments.candidate_build:
        builds_param = f"{arguments.baseline_build},{arguments.candidate_build}"
    payload = api.cohorts(builds=builds_param, tier=arguments.tier, since_hours=arguments.since_hours, limit=arguments.limit)
    digest_doc = compute_digest(payload, baseline_build=arguments.baseline_build, candidate_build=arguments.candidate_build)
    json_text = render_json(digest_doc)
    if arguments.json_out:
        out_path = Path(arguments.json_out)
        out_path.parent.mkdir(parents=True, exist_ok=True)
        out_path.write_text(json_text, encoding="utf-8")
    if arguments.json:
        print(json_text, end="")
    else:
        print(render_markdown(digest_doc), end="")
