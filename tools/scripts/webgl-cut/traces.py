"""Recover earlier indexed traps overwritten by later callbacks on the same page."""

import argparse
import json
import re
from pathlib import Path

from player import file, read, sha
from symbols import WASM_FRAME_RE, load_symbol_map, parse_wasm_frames, resolve_index
from wasm_binary import Module, sleb, uleb


def calls(raw, filename, text):
    # Only decode a complete indexed stub ending at the reported unreachable.
    frames = re.findall(
        r"RuntimeError: unreachable\s+at [^\s]*?"
        + re.escape(filename)
        + r":wasm-function\[(\d+)\]:0x([\da-f]+)",
        text,
    )
    bodies = {i: (start, end) for i, start, end in Module(raw).bodies()}
    for function, offset in sorted(set(frames)):
        start, end = bodies[int(function)]
        body = raw[start:end]
        if body[:2] != b"\x00\x41":
            continue
        index, p = sleb(body, 2)
        if body[p] != 0x24:
            continue
        _, q = uleb(body, p + 1)
        if body[q:] == b"\x00\x0b" and start + q == int(offset, 16):
            yield index, int(function), int(offset, 16)


def extract(build, trap, console, dest, source=None):
    info = json.loads(Path(str(build) + ".json").read_text())
    event = json.loads(trap.read_text())
    raw = read(build, ".wasm.br")
    if (
        info["kind"] != "trap"
        or event["event"] != "STRIPPED_FUNCTION_CALLED"
        or info["original"] != event["original"]
        or sha(raw) != info["wasm"]
        or info["wasm"] != event["wasm"]
    ):
        raise ValueError("Mismatched player or trap")
    smap = load_symbol_map(source, expected_original=info["original"]) if source else None
    seen = set()
    extracted = []
    for index, function, offset in calls(
        raw, file(build, ".wasm.br").name, console.read_text()
    ):
        if index not in info["removed"]:
            raise ValueError("Index absent from removal list")
        if index not in seen:
            seen.add(index)
            entry = dict(
                event, functionIndex=index, optimizedIndex=function, offset=offset
            )
            sym = resolve_index(smap, index)
            if sym:
                entry["symbol"] = sym["name"]
                entry["symbolKey"] = sym["key"]
                entry["category"] = sym["category"]
                entry["assembly"] = sym["assembly"]
                entry["signature"] = sym["signature"]
            out_path = dest / f"{trap.stem}-{index}.json"
            with out_path.open("x") as out:
                json.dump(entry, out, indent=2)
                out.write("\n")
            extracted.append(entry)
            label = f" ({entry['symbolKey']})" if entry.get("symbolKey") else ""
            print(console, function, "->", index, label)
    if event["functionIndex"] not in seen:
        raise ValueError("Could not confirm the last trap in the console")
    return extracted


def scan_console(build, console, source=None):
    """Recover all indexed traps from a console log even when __cold_id was cleared or reset."""
    info = json.loads(Path(str(build) + ".json").read_text())
    if info["kind"] != "trap":
        return []
    raw = read(build, ".wasm.br")
    if sha(raw) != info["wasm"]:
        raise ValueError("Mismatched player WASM")
    smap = load_symbol_map(source, expected_original=info["original"]) if source else None
    removed = set(info["removed"])
    found = []
    seen = set()
    for index, function, offset in calls(
        raw, file(build, ".wasm.br").name, Path(console).read_text(errors="replace")
    ):
        if index in removed and index not in seen:
            seen.add(index)
            entry = {
                "original": info["original"],
                "wasm": info["wasm"],
                "event": "STRIPPED_FUNCTION_CALLED",
                "functionIndex": index,
                "optimizedIndex": function,
                "offset": offset,
            }
            sym = resolve_index(smap, index)
            if sym:
                entry["symbol"] = sym["name"]
                entry["symbolKey"] = sym["key"]
                entry["category"] = sym["category"]
                entry["assembly"] = sym["assembly"]
                entry["signature"] = sym["signature"]
            found.append(entry)
    return found


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    for name in ("build", "trap", "console", "dest"):
        cli.add_argument(name, type=Path)
    cli.add_argument("--source", type=Path, default=None, help="Original packed build with .symbols.json")
    extract(**vars(cli.parse_args()))
