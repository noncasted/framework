"""Instrument a final player or merge verified coverage from individual browser endpoints."""

import argparse
import json
import subprocess
import tempfile
from pathlib import Path

from player import BIN, copy_build, read, replace, sha


def record(path, **values):
    Path(str(path) + ".json").write_text(json.dumps(values, indent=2) + "\n")


def check_manifest(module_hash, path, data):
    info = json.loads(Path(str(path) + ".json").read_text())
    if info["original"] != module_hash or info["profile"] != sha(data):
        raise ValueError(f"Profile or WASM SHA-256 mismatch: {path}")
    return info


def check(raw, path):
    info = check_manifest(sha(raw), path, path.read_bytes())
    with tempfile.TemporaryDirectory() as work:
        source = Path(work) / "original.wasm"
        source.write_bytes(raw)
        subprocess.run(
            [
                BIN / "wasm-split",
                "--print-profile=" + str(path),
                "--all-features",
                "-u",
                source,
            ],
            stdout=subprocess.DEVNULL,
            check=True,
        )
    return info


def instrument(source, target):
    raw = read(source, ".wasm.br")
    with tempfile.TemporaryDirectory() as work:
        wasm = Path(work) / "input.wasm"
        wasm.write_bytes(raw)
        output = Path(work) / "profile.wasm"
        subprocess.run(
            [BIN / "wasm-split", "--instrument", "--all-features", wasm, "-o", output],
            check=True,
        )
        changed = output.read_bytes()
    copy_build(source, target)
    replace(target, ".wasm.br", changed, quality=4)
    record(target, original=sha(raw), wasm=sha(changed), kind="instrumented")


def merge(source, target, profiles):
    raw = read(source, ".wasm.br")
    contributions = []
    observed = set()
    # wasm-split validates the module checksum of the first input and the merged output.
    # Require identical Binaryen headers and body counts in addition to each input's SHA-256 pair.
    module_hash = sha(raw)
    check(raw, profiles[0])
    reference = profiles[0].read_bytes()
    for path in profiles:
        data = path.read_bytes()
        info = check_manifest(module_hash, path, data)
        if data[:8] != reference[:8] or len(data) != len(reference):
            raise ValueError(f"Different profile header or function count: {path}")
        hits = {i for i, v in enumerate(memoryview(data)[8:].cast("I")) if v}
        if not hits:
            raise ValueError(f"Empty coverage: {path}")
        contributions.append(
            dict(info, path=str(path), count=len(hits), added=len(hits - observed))
        )
        observed.update(hits)
    subprocess.run(
        [BIN / "wasm-split", "--merge-profiles", *profiles, "-o", target], check=True
    )
    record(
        target,
        original=sha(raw),
        profile=sha(target.read_bytes()),
        observed=len(observed),
        inputs=contributions,
    )
    check(raw, target)
    print(f"{len(observed)} functions from {len(profiles)} profiles")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("action", choices=["instrument", "merge"])
    cli.add_argument("source", type=Path)
    cli.add_argument("target", type=Path)
    cli.add_argument("profiles", type=Path, nargs="*")
    args = cli.parse_args()
    if args.target.exists() or Path(str(args.target) + ".json").exists():
        cli.error("Choose an unused output path")
    if args.action == "instrument" and not args.profiles:
        instrument(args.source, args.target)
    elif args.action == "merge" and args.profiles:
        merge(args.source, args.target, args.profiles)
    else:
        cli.error("Only merge requires profiles")
