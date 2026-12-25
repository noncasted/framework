"""Symbol-aware WASM analysis, declarative policy evaluation, and portable symbol retention.

Delegates core classification, call-graph extraction, closure, and policy evaluation to the
canonical implementation in `client/measurements/tools/wasm_cut.py` so measurements and game
pipelines share a single source of truth (`wasm_cut_policy.json`).
"""

import argparse
import datetime
import json
import re
import struct
from pathlib import Path

from player import read, sha
import wasm_cut
from wasm_binary import Module, sleb, uleb

WASM_FRAME_RE = re.compile(
    r"(?:(?P<file>[^\s@()]+?):)?wasm-function\[(?P<idx>\d+)\](?::0x(?P<off>[\da-fA-F]+))?"
)


def parse_wasm_frames(text):
    """Extract ordered (index, offset_or_none, filename_or_none) tuples from Chrome or Safari WASM stacks."""
    frames = []
    for match in WASM_FRAME_RE.finditer(text or ""):
        idx = int(match.group("idx"))
        off = int(match.group("off"), 16) if match.group("off") else None
        fname = match.group("file")
        if fname:
            fname = fname.rstrip(".")
        frames.append((idx, off, fname or None))
    return frames

POLICY_PATH = wasm_cut.POLICY_PATH
SYMBOLS_REGISTRY_PATH = Path("retained-symbols.json")

load_policy = wasm_cut.load_policy
load_method_map = wasm_cut.load_method_map
scan_direct_calls = wasm_cut.scan_direct_calls
extract_call_graph = wasm_cut.extract_call_graph
classify_function = wasm_cut.classify_function
keep_function_names_only = wasm_cut.keep_function_names_only
extract_symbol_map = wasm_cut.extract_symbol_map
compute_closure = wasm_cut.compute_closure


def load_symbol_registry(path=SYMBOLS_REGISTRY_PATH):
    if path is None:
        return {"version": 1, "symbols": {}}
    path = Path(path)
    if not path.exists():
        return {"version": 1, "symbols": {}}
    data = json.loads(path.read_text())
    if not isinstance(data.get("symbols"), dict):
        raise ValueError(f"Invalid symbol registry: {path}")
    return data


def save_symbol_registry(path, entries):
    path = Path(path)
    registry = load_symbol_registry(path)
    symbols = registry["symbols"]
    added = 0
    today = datetime.date.today().isoformat()
    for key, meta in entries.items():
        if key not in symbols:
            added += 1
            symbols[key] = {
                "reason": meta.get("reason", "observed trap"),
                "category": meta.get("category", "unknown"),
                "addedAt": meta.get("addedAt", today),
            }
    registry["symbols"] = dict(sorted(symbols.items()))
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(registry, indent=2) + "\n")
    return added, len(registry["symbols"])


def sidecar_path(build_dir):
    return Path(str(build_dir) + ".symbols.json")


def load_symbol_map(build_dir, expected_original=None):
    path = sidecar_path(build_dir)
    if not path.is_file():
        return None
    data = json.loads(path.read_text())
    if expected_original is not None and data.get("original") != expected_original:
        raise ValueError(f"Symbol map SHA mismatch: {path}")
    if data.get("namedCount", 0) > 0 and not any(
        isinstance(fn, dict) and (fn.get("key") or "").startswith("managed:")
        for fn in data.get("functions", {}).values()
    ):
        raise ValueError(
            f"Symbol map has {data['namedCount']} named functions but zero managed symbols (missing MethodMap.tsv?): {path}"
        )
    return data


def evaluate_policy(
    symbol_map,
    observed,
    *,
    scope=None,
    policy=None,
    registry=None,
    extra_retained=(),
):
    """Evaluate stripping policy, mapping portable symbol registry keys to function indices."""
    extra_indices = set()
    extra_keys = set()
    for item in extra_retained or ():
        if isinstance(item, int):
            extra_indices.add(item)
        else:
            extra_keys.add(str(item))
    registry_keys = set(registry.get("symbols", {}).keys()) if registry else set()
    registry_indices = set()
    if registry_keys or extra_keys:
        for k, info in symbol_map["functions"].items():
            fn_key = info.get("key")
            fn_name = info.get("name")
            if registry_keys and (fn_key in registry_keys or fn_name in registry_keys):
                registry_indices.add(int(k))
            if extra_keys and (fn_key in extra_keys or fn_name in extra_keys):
                extra_indices.add(int(k))
    res = wasm_cut.evaluate_policy(
        symbol_map,
        observed,
        scope=scope,
        policy=policy,
        extra_retained=extra_indices | registry_indices,
    )
    res["registryCount"] = len(registry_indices)
    res["extraRetainedCount"] = len(extra_indices)
    return res


def resolve_index(symbol_map, func_index):
    if symbol_map is None:
        return None
    return symbol_map["functions"].get(str(func_index))


def summarize_profile(build_dir, profile_path=None, scope="engine-bcl-1hop", policy_path=POLICY_PATH, registry_path=None, extra_retained=()):
    raw = read(Path(build_dir), ".wasm.br")
    smap = load_symbol_map(build_dir, expected_original=sha(raw))
    if smap is None:
        raise FileNotFoundError(f"Missing symbol map: {sidecar_path(build_dir)}")
    module = Module(raw)
    observed = set()
    if profile_path is not None:
        flags = struct.iter_unpack("<I", Path(profile_path).read_bytes()[8:])
        observed = {i for (i, _, _), (hit,) in zip(module.bodies(), flags, strict=True) if hit}
    exp_ids = wasm_cut.exported_functions(module)
    retained = set(extra_retained or ()) | exp_ids
    if exp_ids and smap.get("edges"):
        edges_map = smap["edges"]
        for exp_idx in exp_ids:
            retained.update(edges_map.get(str(exp_idx), ()))
    policy = load_policy(policy_path)
    registry = load_symbol_registry(registry_path) if registry_path else {"version": 1, "symbols": {}}
    res = evaluate_policy(smap, observed, scope=scope, policy=policy, registry=registry, extra_retained=retained)
    return {
        "build": str(build_dir),
        "scope": res["scope"],
        "totalFunctions": smap["count"],
        "namedFunctions": smap["namedCount"],
        "observed": len(observed),
        "protected": len(res["keep"]),
        "strippable": smap["count"] - len(res["keep"]),
        "breakdown": res["breakdown"],
    }


def decode_stack(packed_build, text, cut_build=None):
    """Decode Chrome and Safari WASM stack frames against packed `.symbols.json` (and optional cut build)."""
    smap = load_symbol_map(packed_build)
    if smap is None:
        raise FileNotFoundError(f"Missing symbol map: {sidecar_path(packed_build)}")
    cut_bodies = None
    cut_raw = None
    if cut_build is not None:
        cut_raw = read(Path(cut_build), ".wasm.br")
        cut_bodies = {i: (start, end) for i, start, end in Module(cut_raw).bodies()}
    decoded = []
    for func_idx, offset, fname in parse_wasm_frames(text):
        entry = {"frameIndex": func_idx, "offset": hex(offset) if offset is not None else None, "file": fname}
        resolved_idx = func_idx
        if cut_bodies is not None and func_idx in cut_bodies:
            start, end = cut_bodies[func_idx]
            body = cut_raw[start:end]
            if body[:2] == b"\x00\x41":
                orig_idx, p = sleb(body, 2)
                if p < len(body) and body[p] == 0x24:
                    _, q = uleb(body, p + 1)
                    if body[q:] == b"\x00\x0b":
                        entry["stubTrap"] = True
                        entry["originalIndex"] = orig_idx
                        resolved_idx = orig_idx
            elif body == b"\x00\x00\x0b":
                entry["stubTrap"] = True
                entry["bareStub"] = True
        if cut_bodies is None or entry.get("originalIndex") is not None:
            sym = resolve_index(smap, resolved_idx)
            if sym:
                entry["symbol"] = sym.get("key") or sym.get("name")
                entry["category"] = sym.get("category")
                entry["assembly"] = sym.get("assembly")
        decoded.append(entry)
    return decoded


def cli_main():
    cli = argparse.ArgumentParser(description=__doc__)
    sub = cli.add_subparsers(dest="cmd", required=True)
    p_res = sub.add_parser("resolve", help="Resolve one or more WASM function indices against .symbols.json")
    p_res.add_argument("build", type=Path)
    p_res.add_argument("indices", type=int, nargs="+")
    p_sum = sub.add_parser("summary", help="Print category/policy coverage summary")
    p_sum.add_argument("build", type=Path)
    p_sum.add_argument("--profile", type=Path, default=None)
    p_sum.add_argument("--scope", default="engine-bcl-1hop")
    p_sum.add_argument("--policy", type=Path, default=POLICY_PATH)
    p_sum.add_argument("--registry", type=Path, default=None)
    p_stk = sub.add_parser("decode-stack", help="Decode Chrome or Safari WASM crash stack frames")
    p_stk.add_argument("build", type=Path, help="Packed build directory with .symbols.json")
    p_stk.add_argument("log", type=Path, help="Crash log or stack trace file (use '-' for stdin)")
    p_stk.add_argument("--cut-build", type=Path, default=None, help="Optional indexed/bare cut build to inspect trap stubs")
    args = cli.parse_args()
    if args.cmd == "resolve":
        smap = load_symbol_map(args.build)
        if smap is None:
            raise FileNotFoundError(f"Missing symbol map: {sidecar_path(args.build)}")
        for idx in args.indices:
            print(idx, json.dumps(resolve_index(smap, idx)))
    elif args.cmd == "summary":
        print(
            json.dumps(
                summarize_profile(
                    args.build,
                    args.profile,
                    args.scope,
                    policy_path=args.policy,
                    registry_path=args.registry,
                ),
                indent=2,
            )
        )
    elif args.cmd == "decode-stack":
        import sys

        text = sys.stdin.read() if str(args.log) == "-" else args.log.read_text(errors="replace")
        print(json.dumps(decode_stack(args.build, text, cut_build=args.cut_build), indent=2))


if __name__ == "__main__":
    cli_main()
