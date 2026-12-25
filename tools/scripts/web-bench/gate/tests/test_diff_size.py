"""Tests for web-bench/gate/diff_size.py (build files, WASM symbols, .data archives)."""
from __future__ import annotations

import contextlib
import io
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

HERE = Path(__file__).resolve().parent
GATE_DIR = HERE.parent
FIXTURES = HERE / 'fixtures'
sys.path.insert(0, str(GATE_DIR))

import diff_size  # noqa: E402
import perf_gate  # noqa: E402
import player  # noqa: E402
import report  # noqa: E402
import schema  # noqa: E402
import stats  # noqa: E402


def _uleb(value: int) -> bytes:
    out = bytearray()
    while True:
        b = value & 0x7F
        value >>= 7
        if value:
            out.append(b | 0x80)
        else:
            out.append(b)
            return bytes(out)


def _section(sec_id: int, payload: bytes) -> bytes:
    return bytes([sec_id]) + _uleb(len(payload)) + payload


def _make_wasm(func_specs: list[tuple[str, int]]) -> bytes:
    """Build a minimal valid WASM binary with named functions of controllable body sizes."""
    # Type section: 1 type () -> ()
    type_sec = _section(1, _uleb(1) + b'\x60\x00\x00')
    # Function section: N functions all using type 0
    func_sec = _section(3, _uleb(len(func_specs)) + b'\x00' * len(func_specs))
    # Code section: each body is local_count=0 + nop*pad + end(0x0b)
    bodies = bytearray(_uleb(len(func_specs)))
    for _, body_len in func_specs:
        pad = max(0, body_len - 2)
        body = b'\x00' + (b'\x01' * pad) + b'\x0b'
        bodies += _uleb(len(body)) + body
    code_sec = _section(10, bytes(bodies))
    # Custom 'name' section (subsection 1 = function names)
    name_entries = bytearray(_uleb(len(func_specs)))
    for idx, (fname, _) in enumerate(func_specs):
        encoded = fname.encode('utf-8')
        name_entries += _uleb(idx) + _uleb(len(encoded)) + encoded
    name_sub = b'\x01' + _uleb(len(name_entries)) + bytes(name_entries)
    custom_payload = _uleb(4) + b'name' + name_sub
    name_sec = _section(0, custom_payload)
    return b'\x00asm\x01\x00\x00\x00' + type_sec + func_sec + code_sec + name_sec


def _brotli(raw: bytes) -> bytes:
    return subprocess.run(['brotli', '-c', '-q', '1'], input=raw, stdout=subprocess.PIPE, check=True).stdout


def _make_synthetic_build(
    root: Path,
    *,
    prefix: str = 'game',
    wasm_specs: list[tuple[str, int]],
    data_files: list[tuple[bytes, bytes]],
    compress: bool = True,
) -> Path:
    bdir = root / 'Build'
    bdir.mkdir(parents=True, exist_ok=True)
    wasm_raw = _make_wasm(wasm_specs)
    data_raw = player.pack_data(data_files)
    fw_raw = b'// framework\n' * 128
    ext = '.br' if compress else ''
    (bdir / f'{prefix}.wasm{ext}').write_bytes(_brotli(wasm_raw) if compress else wasm_raw)
    (bdir / f'{prefix}.data{ext}').write_bytes(_brotli(data_raw) if compress else data_raw)
    (bdir / f'{prefix}.framework.js{ext}').write_bytes(_brotli(fw_raw) if compress else fw_raw)
    (bdir / f'{prefix}.loader.js').write_bytes(b'// loader\n' * 64)
    return root


class DiffSizeTests(unittest.TestCase):
    def test_diff_file_sizes_matches_hashed_artifacts_and_prefers_br(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            b1 = _make_synthetic_build(
                t / 'b1', prefix='0123456789abcdef0123456789abcdef',
                wasm_specs=[('Foo', 200)], data_files=[(b'a.bin', b'x' * 2048)], compress=True,
            )
            b2 = _make_synthetic_build(
                t / 'b2', prefix='fedcba9876543210fedcba9876543210',
                wasm_specs=[('Foo', 200)], data_files=[(b'a.bin', bytes(range(256)) * 32)], compress=True,
            )
            # Add uncompressed .data alongside .data.br in b2; .br must still be preferred
            (b2 / 'Build' / 'extra.data').write_bytes(b'z' * 99999)
            files = diff_size.diff_file_sizes(b1, b2)
        names = {f['name']: f for f in files}
        self.assertIn('<hash>.data.br', names)
        self.assertNotIn('extra.data', names)
        self.assertGreater(names['<hash>.data.br']['delta_bytes'], 0)

    def test_diff_symbol_maps_ranks_regressed_and_improved(self):
        base = {'Alpha': 4096, 'Beta': 8192, 'Unchanged': 1024}
        cand = {'Alpha': 12288, 'Beta': 4096, 'Unchanged': 1024, 'Gamma': 2048}
        ranked = diff_size.diff_symbol_maps(base, cand, top_n=5)
        self.assertEqual([r['name'] for r in ranked], ['Alpha', 'Gamma', 'Beta'])
        self.assertEqual(ranked[0]['delta_bytes'], 8192)
        self.assertAlmostEqual(ranked[0]['delta_kib'], 8.0)
        self.assertEqual(ranked[-1]['delta_bytes'], -4096)

    def test_diff_builds_extracts_wasm_symbols_and_brotli_data_entries(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            b1 = _make_synthetic_build(
                t / 'base',
                wasm_specs=[('Game::Tick', 512), ('Physics::Step', 1024), ('UI::Draw', 2048)],
                data_files=[(b'level0', b'A' * 4096), (b'global-metadata.dat', b'M' * 8192)],
                compress=True,
            )
            b2 = _make_synthetic_build(
                t / 'cand',
                wasm_specs=[('Game::Tick', 512), ('Physics::Step', 9216), ('UI::Draw', 1024)],
                data_files=[(b'level0', b'A' * 16384), (b'global-metadata.dat', b'M' * 6144)],
                compress=True,
            )
            attr = diff_size.diff_builds(b1, b2, top_n=5)

        self.assertIn('summary', attr)
        self.assertIn('Physics::Step', attr['summary'])
        self.assertIn('level0', attr['summary'])
        self.assertEqual(attr['wasm_symbols'][0]['name'], 'Physics::Step')
        self.assertEqual(attr['wasm_symbols'][0]['delta_bytes'], 8192)
        self.assertEqual(attr['wasm_symbols'][1]['name'], 'UI::Draw')
        self.assertEqual(attr['wasm_symbols'][1]['delta_bytes'], -1024)
        self.assertEqual(attr['data_entries'][0]['name'], 'level0')
        self.assertEqual(attr['data_entries'][0]['delta_bytes'], 12288)
        self.assertEqual(attr['data_entries'][1]['name'], 'global-metadata.dat')
        self.assertEqual(attr['data_entries'][1]['delta_bytes'], -2048)

        # Verify report renderer consumes the structured size_attribution cleanly
        res = stats.compare_snapshots(
            schema.load_snapshot(FIXTURES / 'baseline_snapshot.json'),
            schema.load_snapshot(FIXTURES / 'candidate_fail_snapshot.json'),
        )
        md = report.render_markdown(res, size_attribution=attr)
        self.assertIn('## Size Attribution', md)
        self.assertIn('### Top WASM Symbols', md)
        self.assertIn('`Physics::Step`', md)
        self.assertIn('### Top .data Entries', md)
        self.assertIn('`level0`', md)

    def test_extract_wasm_symbol_sizes_from_sidecar_symbols_json(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            b1 = _make_synthetic_build(t / 'base', wasm_specs=[('f0', 100)], data_files=[(b'd', b'x')], compress=False)
            b2 = _make_synthetic_build(t / 'cand', wasm_specs=[('f0', 100)], data_files=[(b'd', b'x')], compress=False)
            Path(f'{b1}.symbols.json').write_text(json.dumps({
                'version': 1, 'namedCount': 1,
                'functions': {'0': {'key': 'managed:Game::BigFn', 'name': 'BigFn', 'size': 2048}},
            }), encoding='utf-8')
            Path(f'{b2}.symbols.json').write_text(json.dumps({
                'version': 1, 'namedCount': 1,
                'functions': {'0': {'key': 'managed:Game::BigFn', 'name': 'BigFn', 'size': 10240}},
            }), encoding='utf-8')
            attr = diff_size.diff_builds(b1, b2)
        self.assertEqual(attr['wasm_symbols'][0]['name'], 'managed:Game::BigFn')
        self.assertEqual(attr['wasm_symbols'][0]['delta_bytes'], 8192)

    def test_fail_fast_on_missing_empty_or_corrupt_archives(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            empty = t / 'empty'
            empty.mkdir()
            valid = _make_synthetic_build(t / 'valid', wasm_specs=[('f', 64)], data_files=[(b'x', b'y')], compress=False)

            with self.assertRaises(FileNotFoundError):
                diff_size.diff_builds(t / 'missing', valid)
            with self.assertRaises(ValueError):
                diff_size.diff_builds(empty, valid)

            # Corrupt .data (not UnityWebData1.0)
            bad_data = _make_synthetic_build(t / 'bad_data', wasm_specs=[('f', 64)], data_files=[(b'x', b'y')], compress=False)
            (bad_data / 'Build' / 'game.data').write_bytes(b'NOT_UNITY_WEB_DATA')
            with self.assertRaisesRegex(ValueError, 'corrupt .data archive'):
                diff_size.diff_builds(valid, bad_data)

            # Corrupt .wasm.br (invalid brotli stream)
            bad_br = _make_synthetic_build(t / 'bad_br', wasm_specs=[('f', 64)], data_files=[(b'x', b'y')], compress=True)
            (bad_br / 'Build' / 'game.wasm.br').write_bytes(b'not valid brotli bytes')
            with self.assertRaisesRegex(ValueError, 'failed to decompress'):
                diff_size.diff_builds(valid, bad_br)

            # Corrupt raw .wasm (invalid magic)
            bad_wasm = _make_synthetic_build(t / 'bad_wasm', wasm_specs=[('f', 64)], data_files=[(b'x', b'y')], compress=False)
            (bad_wasm / 'Build' / 'game.wasm').write_bytes(b'BADWASM')
            with self.assertRaisesRegex(ValueError, 'invalid WASM binary'):
                diff_size.diff_builds(valid, bad_wasm)

    def test_perf_gate_cli_triggers_size_attribution_on_fail_and_attribute_flag(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            b1 = _make_synthetic_build(t / 'b1', wasm_specs=[('HeavyFn', 1024)], data_files=[(b'tex', b'1' * 4096)], compress=False)
            b2 = _make_synthetic_build(t / 'b2', wasm_specs=[('HeavyFn', 9216)], data_files=[(b'tex', b'1' * 8192)], compress=False)
            json_out = t / 'fail.json'
            out_buf, err_buf = io.StringIO(), io.StringIO()
            with contextlib.redirect_stdout(out_buf), contextlib.redirect_stderr(err_buf):
                rc = perf_gate.main([
                    'compare',
                    '--base', str(FIXTURES / 'baseline_snapshot.json'),
                    '--head', str(FIXTURES / 'candidate_fail_snapshot.json'),
                    '--baseline-build', str(b1), '--candidate-build', str(b2),
                    '--json-out', str(json_out),
                ])
            self.assertEqual(rc, schema.EXIT_FAIL, err_buf.getvalue())
            self.assertIn('## Size Attribution', out_buf.getvalue())
            payload = json.loads(json_out.read_text(encoding='utf-8'))
            self.assertEqual(payload['size_attribution']['wasm_symbols'][0]['name'], 'HeavyFn')

            # On PASS, attribution is skipped unless --attribute is set
            pass_out = t / 'pass.json'
            with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                rc_pass = perf_gate.main([
                    'compare',
                    '--base', str(FIXTURES / 'baseline_snapshot.json'),
                    '--head', str(FIXTURES / 'candidate_pass_snapshot.json'),
                    '--baseline-build', str(b1), '--candidate-build', str(b2),
                    '--json-out', str(pass_out),
                ])
            self.assertEqual(rc_pass, schema.EXIT_PASS)
            self.assertNotIn('size_attribution', json.loads(pass_out.read_text(encoding='utf-8')))

            attr_out = t / 'pass_attr.json'
            with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()):
                rc_attr = perf_gate.main([
                    'compare',
                    '--base', str(FIXTURES / 'baseline_snapshot.json'),
                    '--head', str(FIXTURES / 'candidate_pass_snapshot.json'),
                    '--baseline-build', str(b1), '--candidate-build', str(b2),
                    '--attribute', '--json-out', str(attr_out),
                ])
            self.assertEqual(rc_attr, schema.EXIT_PASS)
            self.assertIn('size_attribution', json.loads(attr_out.read_text(encoding='utf-8')))


if __name__ == '__main__':
    unittest.main()
