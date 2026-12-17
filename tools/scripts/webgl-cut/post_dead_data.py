"""Second-pass dead-data zeroing after profile-guided WASM function stripping.

Delegates layout verification and dead-data zeroing to the canonical implementation
in `client/measurements/tools/wasm_cut.py`.
"""

from pathlib import Path

from player import BIN
import wasm_cut

check_layout_allowing_zeroed = wasm_cut.check_layout_allowing_zeroed


def zero_post_strip(project, stripped_wasm):
    return wasm_cut.zero_post_strip(project, stripped_wasm, BIN)


def find_dead_data_project(packed_dir):
    """Locate a cached relink or a legacy WebGL export."""
    packed_dir = Path(packed_dir).resolve()
    candidates = [
        packed_dir.parent / "src/client",
        packed_dir / "src/client",
        packed_dir.parent.parent / "src/client",
    ]
    for cand in candidates:
        if (cand / "DeadData/tmp/emscripten_temp/emcc-01-base.wasm").is_file() and any(
            (cand / "Library/Bee").glob("Player*.dag.json")
        ):
            return cand
        if (cand / "DeadData/build.wasm").is_file() and (cand / "DeadData/build.wasm.map").is_file():
            return cand
    return None
