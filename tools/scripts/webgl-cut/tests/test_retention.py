"""Unit tests for shape-based retention registry helpers."""

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from player import BIN, MARKER, sha
from retention import portable, read_registry, remember


def _build_packed_wasm(tmp_dir):
    wat = tmp_dir / "mod.wat"
    wasm = tmp_dir / "mod.wasm"
    inst = tmp_dir / "inst.wasm"
    wat.write_text(
        """(module
          (import "env" "imp" (func $imp (param i32)))
          (memory (export "memory") 1)
          (func (export "hit") (call $imp (i32.const 1)))
          (func (call $imp (i32.const 2))))"""
    )
    subprocess.run([BIN / "wasm-as", wat, "--all-features", "-o", wasm], check=True)
    subprocess.run([BIN / "wasm-split", "--instrument", "--all-features", wasm, "-o", inst], check=True)
    coverage = subprocess.check_output(
        [
            "node",
            "-e",
            """
            const mod = new WebAssembly.Module(require('fs').readFileSync(0));
            const e = new WebAssembly.Instance(mod, { env: { imp() {} } }).exports;
            e.hit();
            const size = e.__write_profile(0, 0);
            e.__write_profile(0, size);
            process.stdout.write(Buffer.from(new Uint8Array(e.memory.buffer, 0, size)));
            """,
        ],
        input=inst.read_bytes(),
    )
    raw = wasm.read_bytes()
    packed = tmp_dir / "packed"
    (packed / "Build").mkdir(parents=True)
    name = "0" * 32 + ".wasm.br"
    (packed / "index.html").write_text(name)
    (packed / "Build" / name).write_bytes(
        subprocess.check_output(["brotli", "-c", "-q", "4", "-C", MARKER], input=raw)
    )
    return packed, raw, coverage


class RetentionRegistryTests(unittest.TestCase):
    def test_empty_registry_is_accepted_by_read_portable_and_remember(self):
        with tempfile.TemporaryDirectory() as work:
            w = Path(work)
            packed, raw, profile_bytes = _build_packed_wasm(w)
            empty_reg = w / "retained-shapes.txt"
            empty_reg.write_text("")

            self.assertEqual(read_registry(empty_reg), set())
            self.assertEqual(portable(raw, empty_reg), set())

            whitespace_reg = w / "blank-lines.txt"
            whitespace_reg.write_text("\n   \n\n")
            self.assertEqual(read_registry(whitespace_reg), set())
            self.assertEqual(portable(raw, whitespace_reg), set())

            profile = w / "observed.profile"
            profile.write_bytes(profile_bytes)
            Path(str(profile) + ".json").write_text(
                json.dumps({"original": sha(raw), "profile": sha(profile_bytes)})
            )

            remember(packed, [profile], empty_reg)
            keys = read_registry(empty_reg)
            self.assertEqual(len(keys), 1)
            self.assertIn(1, portable(raw, empty_reg))

    def test_malformed_registry_line_still_raises(self):
        with tempfile.TemporaryDirectory() as work:
            bad_reg = Path(work) / "bad-shapes.txt"
            bad_reg.write_text("not-a-32-hex-fingerprint\n")
            with self.assertRaisesRegex(ValueError, "Invalid retention registry"):
                read_registry(bad_reg)


if __name__ == "__main__":
    unittest.main()
