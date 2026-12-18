"""Opt-in experiment. Any missed call stops the player. Never use as a release step."""

import argparse
import json
import struct
import subprocess
import tempfile
from pathlib import Path
from post_dead_data import find_dead_data_project, zero_post_strip
from profile import check, record
from retention import indices, portable, protected
from symbols import (
    POLICY_PATH,
    SYMBOLS_REGISTRY_PATH,
    evaluate_policy,
    load_policy,
    load_symbol_map,
    load_symbol_registry,
)

from player import BIN, MARKER, copy_build, read, replace, sha
from wasm_binary import Module, name, uleb

FEATURES = [
    "--enable-simd",
    "--enable-exception-handling",
    "--enable-bulk-memory",
    "--enable-bulk-memory-opt",
    "--enable-nontrapping-float-to-int",
]
PASSES = [
    *FEATURES,
    "--duplicate-function-elimination",
    "--remove-unused-module-elements",
    "-Oz",
    "--merge-similar-functions",
    "--duplicate-function-elimination",
    "--optimize-stack-ir",
]
GUFA_PASSES = ["--gufa-optimizing", "-Oz", "--optimize-stack-ir"]


def encode(n, signed=False):
    if n < (64 if signed else 128):
        return bytes([n])
    return bytes([128 | (n & 127)]) + encode(n >> 7, signed)


def section(data, tag, body):
    _, _, start, end = Module(data).section(tag)
    prefix = data[: start - len(encode(end - start))]
    if prefix[-1] != tag:
        raise ValueError(f"Unsupported section {tag}")
    return prefix + encode(len(body)) + body + data[end:]


def extend(raw, tag, entry):
    _, _, first, last = Module(raw).section(tag)
    count, start = uleb(raw, first)
    return section(raw, tag, encode(count + 1) + raw[start:last] + entry), count


def exported_functions(module):
    """Return all function indices exported from the WASM module (Export section kind == 0)."""
    sec = module.section(7)
    if sec is None:
        return set()
    _, _, p, _ = sec
    count, p = uleb(module.data, p)
    result = set()
    for _ in range(count):
        _, p = name(module.data, p)
        kind = module.data[p]
        idx, p = uleb(module.data, p + 1)
        if kind == 0:
            result.add(idx)
    return result


def batch_ids(path, original):
    plan = json.loads(path.read_text())
    if plan["original"] != original:
        raise ValueError("Batch WASM SHA-256 mismatch")
    return indices(plan["remove"])


def rewrite(raw, profile, minimum, force=None, retained=(), *, indexed=True, batch=None):
    if batch is not None and (minimum != 0 or force is not None or not indexed):
        raise ValueError("An explicit batch needs threshold 0 and indexed diagnostics only")
    module = Module(raw)
    _, _, p, _ = module.section(2)
    count, p = uleb(raw, p)
    for _ in range(count):
        _, p = name(raw, p)
        _, p = name(raw, p)
        if raw[p] != 0:
            raise ValueError("Expected function imports only")
        _, p = uleb(raw, p + 1)
    functions = module.bodies()
    flags = list(struct.iter_unpack("<I", profile[8:]))
    if len(functions) != len(flags) or not any(profile[8:]):
        raise ValueError("Invalid profile")
    # Preserve the original index across Binaryen renumbering. Zero is reserved for "no trap".
    if indexed:
        raw, index = extend(raw, 6, bytes([0x7F, 1, 0x41, 0, 0x0B]))
        label = b"__cold_id"
        raw, _ = extend(raw, 7, encode(len(label)) + label + bytes([3]) + encode(index))
    code = bytearray(encode(len(functions)))
    removed = []
    for (i, start, end), (hit,) in zip(functions, flags, strict=True):
        body = module.data[start:end]
        selected = len(body) >= minimum if batch is None else i in batch
        if i and ((selected and not hit and i not in retained) or (i == force and hit)):
            removed.append(i)
            body = bytes([0, 0, 11])  # no locals, unreachable, end
            if indexed:
                # i32.const id, global.set before unreachable
                body = b"\0\x41" + encode(i, True) + b"\x24" + encode(index) + body[1:]
        code += encode(len(body)) + body
    if batch is not None and batch != set(removed):
        rejected = sorted(batch.difference(removed))
        raise ValueError(f"Unknown, observed or retained indices: {rejected}")
    if force is not None and (
        force not in removed or not flags[force - functions[0][0]][0]
    ):
        raise ValueError("The negative test needs an observed function")
    return section(raw, 10, code), removed


def build(
    source,
    target,
    profile,
    minimum,
    force=None,
    events=(),
    *,
    size_only=False,
    bare=False,
    window=24,
    batch=None,
    gufa=False,
    post_dead_data=False,
    dead_data_project=None,
    strip_scope=None,
    policy_path=POLICY_PATH,
    symbol_registry_path=SYMBOLS_REGISTRY_PATH,
    extra_retained=(),
):
    if minimum < 0 or ((size_only or bare) and force is not None):
        raise ValueError("Invalid threshold or negative test without diagnostics")
    raw = read(source, ".wasm.br")
    original = check(raw, profile)["original"]
    selected = None if batch is None else batch_ids(batch, original)
    # A recorded call is evidence even when a random replay or network race takes a different path.
    # Always retain all exported WASM functions (SetFullscreen, SendPasteEvent, GetMetricsInfo, etc.)
    # so host/portal JS wrappers and browser DOM event listeners can never trap on a stripped export.
    retained = protected(original) | set(extra_retained)
    if selected is None:
        retained |= exported_functions(Module(raw))
    for path in events:
        event = json.loads(path.read_text())
        index = event["functionIndex"]
        if (
            event["original"] != original
            or event["event"] != "STRIPPED_FUNCTION_CALLED"
            or not isinstance(index, int)
            or index <= 0
        ):
            raise ValueError(f"Invalid trap or WASM SHA-256 mismatch: {path}")
        retained.add(index)
    profile_bytes = profile.read_bytes()
    policy_summary = None
    smap = load_symbol_map(source, expected_original=original)
    if smap is not None and strip_scope != "legacy":
        # Named functions use exact semantic identity (policy.json + retained-symbols.json);
        # keep WAT shape fingerprints only as a safety net for anonymous/unnamed thunks.
        anon_ids = {int(k) for k, v in smap["functions"].items() if not v.get("name")}
        if anon_ids:
            retained |= portable(raw) & anon_ids
        policy = load_policy(policy_path)
        registry = load_symbol_registry(symbol_registry_path)
        effective_scope = strip_scope or policy.get("defaultScope", "engine-bcl-1hop")
        flags = struct.iter_unpack("<I", profile_bytes[8:])
        observed = {
            i for (i, _, _), (hit,) in zip(Module(raw).bodies(), flags, strict=True) if hit
        }
        policy_result = evaluate_policy(
            smap,
            observed,
            scope=effective_scope,
            policy=policy,
            registry=registry,
            extra_retained=retained,
        )
        retained = retained | policy_result["keep"]
        policy_summary = {
            "scope": effective_scope,
            "policyProtected": policy_result["policyCount"],
            "registryProtected": policy_result["registryCount"],
            "closureProtected": policy_result["closureCount"],
            "breakdown": policy_result["breakdown"],
        }
    elif strip_scope in ("engine-bcl", "engine-bcl-1hop", "game-only", "all") and smap is None:
        raise ValueError(
            f"--strip-scope {strip_scope} requires {source}.symbols.json (rebuild via updated lean.py)"
        )
    else:
        retained |= portable(raw)
    indexed = not (size_only or bare)
    changed, removed = rewrite(
        raw, profile_bytes, minimum, force, retained,
        indexed=indexed, batch=selected,
    )
    with tempfile.TemporaryDirectory() as work:
        path = Path(work) / "changed.wasm"
        path.write_bytes(changed)
        output = Path(work) / "opt.wasm"
        subprocess.run([BIN / "wasm-opt", path, *PASSES, "-o", output], check=True)
        if gufa:
            # Run on the serialized module so Binaryen sees the new trap bodies.
            subprocess.run(
                [BIN / "wasm-opt", output, *FEATURES, *GUFA_PASSES, "-o", output],
                check=True,
            )
        wasm = output.read_bytes()
    dd_stats = None
    if post_dead_data or dead_data_project is not None:
        dd_proj = dead_data_project or find_dead_data_project(source)
        if dd_proj is None:
            raise ValueError(f"--post-dead-data requested but no Library/Bee project found near {source}")
        wasm, dd_stats = zero_post_strip(dd_proj, wasm)
    if size_only:
        # trial0 comparison only. Never write a runnable build without the original failure index.
        compressed = subprocess.check_output(
            ["brotli", "-c", "-q", "11", "-w", str(window), "-C", MARKER], input=wasm
        )
        record(
            target,
            original=sha(raw),
            wasm=sha(wasm),
            kind="size-only",
            gufa=gufa,
            postDeadData=dd_stats,
            profile=sha(profile_bytes),
            minimum=minimum,
            window=window,
            policy=policy_summary,
            retained=sorted(retained),
            removed=len(removed),
            compressed=len(compressed),
        )
        print(f"{len(removed)} bare traps, {len(compressed)} bytes Brotli")
        return
    copy_build(source, target)
    replace(target, ".wasm.br", wasm, window=window)
    record(
        target,
        original=sha(raw),
        wasm=sha(wasm),
        kind="bare" if bare else "trap",
        gufa=gufa,
        postDeadData=dd_stats,
        selection="batch" if selected is not None else "threshold",
        profile=sha(profile_bytes),
        minimum=minimum,
        window=window,
        policy=policy_summary,
        negative=force,
        retained=sorted(retained),
        removed=removed,
    )
    tag = "bare" if bare else "trapped"
    print(f"{len(removed)} {tag}, {len(wasm)} bytes raw, {sha(wasm)}")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path)
    cli.add_argument("target", type=Path)
    cli.add_argument("profile", type=Path)
    cli.add_argument("minimum", type=int)
    cli.add_argument("--negative", type=int)
    cli.add_argument("--gufa", action="store_true", help="Run an extra GUFA pass after stripping")
    cli.add_argument(
        "--batch", type=Path, help="JSON with original SHA-256 and exact remove list (minimum 0)"
    )
    cli.add_argument("--retain-event", type=Path, action="append", default=[])
    cli.add_argument(
        "--size-only",
        action="store_true",
        help="Only measure unindexed traps, no player",
    )
    cli.add_argument(
        "--bare",
        action="store_true",
        help="Write a runnable build with bare unreachable traps (no __cold_id diagnostic global)",
    )
    cli.add_argument(
        "--post-dead-data",
        action="store_true",
        help="Run second-pass dead-data zeroing after stripping using the sibling Bee relink",
    )
    cli.add_argument("--dead-data-project", type=Path, default=None)
    cli.add_argument(
        "--strip-scope",
        choices=["engine-bcl", "engine-bcl-1hop", "game-only", "all", "legacy"],
        default=None,
        help="Symbol protection scope (defaults to policy.json defaultScope when .symbols.json exists)",
    )
    cli.add_argument("--policy", type=Path, default=POLICY_PATH)
    cli.add_argument("--symbol-registry", type=Path, default=SYMBOLS_REGISTRY_PATH)
    cli.add_argument(
        "--window",
        type=int,
        default=24,
        choices=range(10, 25),
        help="Brotli lgwin for WASM",
    )
    args = cli.parse_args()
    if (
        args.target.exists()
        or Path(str(args.target) + ".json").exists()
        or args.minimum < 0
    ):
        cli.error("Choose an unused path and a nonnegative threshold")
    build(
        args.source,
        args.target,
        args.profile,
        args.minimum,
        args.negative,
        args.retain_event,
        batch=args.batch,
        gufa=args.gufa,
        size_only=args.size_only,
        bare=args.bare,
        post_dead_data=args.post_dead_data,
        dead_data_project=args.dead_data_project,
        window=args.window,
        strip_scope=args.strip_scope,
        policy_path=args.policy,
        symbol_registry_path=args.symbol_registry,
    )
