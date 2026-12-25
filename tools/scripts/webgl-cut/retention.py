"""Optional hash- and shape-based WASM retention helpers for legacy mode."""

import argparse
import hashlib
import json
import re
import struct
import subprocess
import tempfile
from collections import defaultdict
from pathlib import Path

from player import BIN, read, sha
from profile import check
from wasm_binary import Module

REGISTRY = Path(__file__).with_name("retained-shapes.txt")


def indices(ids):
    if not isinstance(ids, list) or any(type(i) is not int or i <= 0 for i in ids):
        raise ValueError("Expected a list of positive function indices")
    if len(set(ids)) != len(ids):
        raise ValueError("Duplicate function index")
    return set(ids)


def protected(original, registry_path=None):
    path = Path(registry_path) if registry_path else Path(__file__).with_name("retained.json")
    if not path.is_file():
        return set()
    registry = json.loads(path.read_text())
    return set().union(*(indices(ids) for ids in registry.get(original, {}).values()))


def shapes(raw):
    # Binaryen names definitions from zero, separately from imports. Keep the signature,
    # locals, control flow and small literals. Calls and addresses can move at link time.
    # This is a similarity filter, not evidence that a function is unreachable.
    module = Module(raw)
    bodies = module.bodies()
    with tempfile.TemporaryDirectory() as work:
        source = Path(work) / "player.wasm"
        source.write_bytes(raw)
        wat = subprocess.check_output([BIN / "wasm-dis", source, "--all-features"])
    definitions = re.findall(rb"^ \(func \$(\d+) (.*?\n \))$", wat, re.M | re.S)
    groups = defaultdict(list)
    for n, ((index, _, _), (label, body)) in enumerate(zip(bodies, definitions, strict=True)):
        if int(label) != n:
            raise ValueError("Unexpected Binaryen function order")
        body = re.sub(rb"\((call|return_call|ref.func) \$\d+", rb"(\1 $target", body)
        body = re.sub(rb"\(type \$\d+\)", b"(type)", body, count=1)
        body = re.sub(rb"(i32.const |offset=)([0-9]{5,})", rb"\1address", body)
        groups[hashlib.sha256(body).digest()].append(index)
    return groups


def fingerprints(groups, keep):
    # Collisions can only keep additional code. Retain every ambiguous match.
    return {key.hex()[:32] for key, ids in groups.items() if not keep.isdisjoint(ids)}


def read_registry(path):
    keys = [line.strip() for line in Path(path).read_text().splitlines() if line.strip()]
    if any(not re.fullmatch("[0-9a-f]{32}", key) for key in keys):
        raise ValueError(f"Invalid retention registry: {path}")
    return set(keys)


def matched(groups, registry):
    return {i for key, ids in groups.items() if key.hex()[:32] in registry for i in ids}


def portable(raw, shapes_path=None):
    path = Path(shapes_path) if shapes_path else REGISTRY
    if not path.is_file():
        return set()
    registry = read_registry(path)
    if not registry:
        return set()
    return matched(shapes(raw), registry)


def remember(source, profiles, target, registry_path=None):
    raw = read(source, ".wasm.br")
    keep = protected(sha(raw), registry_path=registry_path)
    for profile in profiles:
        check(raw, profile)
        flags = struct.iter_unpack("<I", profile.read_bytes()[8:])
        keep.update(i for (i, _, _), (hit,) in zip(Module(raw).bodies(), flags, strict=True) if hit)
    if not keep:
        raise ValueError("No recorded paths for this module")
    keys = fingerprints(shapes(raw), keep)
    target = Path(target)
    before = read_registry(target) if target.exists() else set()
    result = before | keys
    target.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile("w", dir=target.parent, delete=False) as out:
        out.write("\n".join(sorted(result)) + "\n")
    Path(out.name).replace(target)
    print(f"{len(keys - before)} new fingerprints, {len(result)} protected")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path)
    cli.add_argument("profiles", type=Path, nargs="*")
    cli.add_argument("--out", type=Path, required=True)
    args = cli.parse_args()
    remember(args.source, args.profiles, args.out)
