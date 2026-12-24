"""Resolve a WasmStrip error category against the exact indexed build and its local packed symbols."""

import argparse
import json
import re
from pathlib import Path

from player import file, read, sha
from symbols import load_symbol_map, resolve_index


def resolve(category, build, packed):
    match = re.fullmatch(r"WasmStrip\.Build_([a-f0-9]{32})\.Function_([1-9][0-9]*)", category)
    if not match or file(build, ".wasm.br").name != match[1] + ".wasm.br":
        raise ValueError("Expected the WasmStrip category of this player")
    info = json.loads(Path(str(build) + ".json").read_text())
    index = int(match[2])
    if (info["kind"] != "trap" or not info.get("stripTelemetry") or index not in info["removed"]
            or info["wasm"] != sha(read(build, ".wasm.br"))):
        raise ValueError("Function not removed in this indexed build or build mismatch")
    symbols = load_symbol_map(packed, expected_original=info["original"])
    symbol = resolve_index(symbols, index)
    if not symbol:
        raise ValueError("Missing symbol for the original WASM")
    return {"functionIndex": index, "original": info["original"], **symbol}


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("category")
    cli.add_argument("build", type=Path)
    cli.add_argument("packed", type=Path)
    print(json.dumps(resolve(**vars(cli.parse_args())), indent=2))
