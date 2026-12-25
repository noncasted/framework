"""Tests for web-bench/gate/diff_cpu.py (.cpuprofile hot functions and Unity phase deltas)."""
from __future__ import annotations

import contextlib
import io
import json
from pathlib import Path
import shutil
import sys
import tempfile
import unittest

HERE = Path(__file__).resolve().parent
GATE_DIR = HERE.parent
FIXTURES = HERE / 'fixtures'
sys.path.insert(0, str(GATE_DIR))

import diff_cpu  # noqa: E402
import perf_gate  # noqa: E402
import report  # noqa: E402
import schema  # noqa: E402
import stats  # noqa: E402

BASE_PROF = FIXTURES / 'baseline.cpuprofile'
CAND_PROF = FIXTURES / 'candidate_regressed.cpuprofile'


class DiffCpuTests(unittest.TestCase):
    def test_diff_cpuprofiles_ranks_hot_function_regression_and_improvement(self):
        attr = diff_cpu.diff_cpuprofiles(BASE_PROF, CAND_PROF, base_frames=10, cand_frames=10, top_n=5)
        # Baseline busy = 130ms / 10 = 13.0 ms/f; Candidate busy = 175ms / 10 = 17.5 ms/f
        self.assertAlmostEqual(attr['baseline_busy_ms_per_frame'], 13.0)
        self.assertAlmostEqual(attr['candidate_busy_ms_per_frame'], 17.5)
        self.assertAlmostEqual(attr['delta_busy_ms_per_frame'], 4.5)

        funcs = attr['hot_functions']
        # Physics_Step grew +40ms / 10 = +4.0 ms/f self; PhysX_Simulate +1.5 ms/f; AI_Think improved -1.0 ms/f
        self.assertEqual(funcs[0]['name'], 'Physics_Step')
        self.assertAlmostEqual(funcs[0]['delta_self_ms'], 4.0)
        self.assertAlmostEqual(funcs[0]['delta_incl_ms'], 4.0)

        by_name = {f['name']: f for f in funcs}
        self.assertAlmostEqual(by_name['PhysX_Simulate']['delta_self_ms'], 1.5)
        self.assertAlmostEqual(by_name['AI_Think']['delta_self_ms'], -1.0)
        # IL2CPP hash stripped from Game_OnUpdate; self unchanged (0.0), incl grew +3.0 (+4.0 - 1.0)
        self.assertIn('Game_OnUpdate', by_name)
        self.assertAlmostEqual(by_name['Game_OnUpdate']['delta_incl_ms'], 3.0)

    def test_diff_cpuprofiles_computes_unity_phase_and_gc_deltas(self):
        attr = diff_cpu.diff_cpuprofiles(BASE_PROF, CAND_PROF, base_frames=10, cand_frames=10)
        phases = {p['name']: p for p in attr['phases']}
        # Update: base (5+20+25+30)=80ms/10=8.0, cand (5+60+15+30)=110ms/10=11.0 -> +3.0
        self.assertAlmostEqual(phases['Update']['delta_ms'], 3.0)
        # FixedUpdate: base 30ms/10=3.0, cand 45ms/10=4.5 -> +1.5
        self.assertAlmostEqual(phases['FixedUpdate']['delta_ms'], 1.5)
        # GC: base 5ms/10=0.5, cand 10ms/10=1.0 -> +0.5
        self.assertAlmostEqual(phases['GC']['delta_ms'], 0.5)
        # outside loop (GL js): glDraw unchanged at 2.0 ms/f
        self.assertAlmostEqual(phases['outside loop (GL js)']['delta_ms'], 0.0)
        self.assertEqual(attr['phases'][0]['name'], 'Update')

    def test_diff_cpuprofiles_resolves_unnamed_wasm_with_symbol_map(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            base_data = json.loads(BASE_PROF.read_text(encoding='utf-8'))
            cand_data = json.loads(CAND_PROF.read_text(encoding='utf-8'))
            for d in (base_data, cand_data):
                for node in d['nodes']:
                    if node['callFrame']['functionName'] == 'Physics_Step':
                        node['callFrame']['functionName'] = 'wasm-function[42]'
            bp = t / 'base.cpuprofile'
            cp = t / 'cand.cpuprofile'
            bp.write_text(json.dumps(base_data), encoding='utf-8')
            cp.write_text(json.dumps(cand_data), encoding='utf-8')
            smap_path = t / 'build.symbols.json'
            smap_path.write_text(json.dumps({
                'version': 1,
                'functions': {'42': {'key': 'managed:Game::PhysicsStep', 'name': 'PhysicsStep'}},
            }), encoding='utf-8')

            attr = diff_cpu.diff_cpuprofiles(
                bp, cp, base_frames=10, cand_frames=10,
                base_symbol_map=smap_path, cand_symbol_map=smap_path,
            )
        self.assertEqual(attr['hot_functions'][0]['name'], 'managed:Game::PhysicsStep')
        self.assertAlmostEqual(attr['hot_functions'][0]['delta_self_ms'], 4.0)

    def test_uses_stand_summary_frames_and_discovers_cpuprofile(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            bdir = t / 'base_1'
            cdir = t / 'head_1'
            bdir.mkdir()
            cdir.mkdir()
            shutil.copy(BASE_PROF, bdir / 'cpu_10.cpuprofile')
            shutil.copy(CAND_PROF, cdir / 'cpu_10.cpuprofile')
            summary = {'steps': [{'kind': 'prof', 'file': 'cpu_10.cpuprofile', 'frames': 20}]}
            (bdir / 'summary.json').write_text(json.dumps(summary), encoding='utf-8')
            (cdir / 'summary.json').write_text(json.dumps(summary), encoding='utf-8')

            bp = diff_cpu.discover_cpuprofile(bdir)
            cp = diff_cpu.discover_cpuprofile(cdir)
            self.assertEqual(bp, bdir / 'cpu_10.cpuprofile')
            self.assertEqual(cp, cdir / 'cpu_10.cpuprofile')
            attr = diff_cpu.diff_cpuprofiles(bp, cp)
        self.assertAlmostEqual(attr['baseline_frames'], 20.0)
        self.assertAlmostEqual(attr['hot_functions'][0]['delta_self_ms'], 2.0)

    def test_fail_fast_on_missing_corrupt_or_missing_frames(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            with self.assertRaises(FileNotFoundError):
                diff_cpu.diff_cpuprofiles(t / 'missing.cpuprofile', CAND_PROF, base_frames=10, cand_frames=10)

            bad_json = t / 'bad.cpuprofile'
            bad_json.write_text('{not json', encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'invalid cpuprofile'):
                diff_cpu.diff_cpuprofiles(bad_json, CAND_PROF, base_frames=10, cand_frames=10)

            bad_struct = t / 'incomplete.cpuprofile'
            bad_struct.write_text(json.dumps({'nodes': [], 'samples': [1], 'timeDeltas': []}), encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'invalid cpuprofile'):
                diff_cpu.diff_cpuprofiles(bad_struct, CAND_PROF, base_frames=10, cand_frames=10)

            # No frames, no frame_ms, and no sibling summary.json -> fail fast
            with self.assertRaisesRegex(ValueError, 'summary.json'):
                diff_cpu.diff_cpuprofiles(BASE_PROF, CAND_PROF)

    def test_report_and_perf_gate_cli_wire_cpu_attribution(self):
        attr = diff_cpu.diff_cpuprofiles(BASE_PROF, CAND_PROF, base_frames=10, cand_frames=10)
        res = stats.compare_snapshots(
            schema.load_snapshot(FIXTURES / 'baseline_snapshot.json'),
            schema.load_snapshot(FIXTURES / 'candidate_fail_snapshot.json'),
        )
        md = report.render_markdown(res, cpu_attribution=attr)
        self.assertIn('## CPU Attribution', md)
        self.assertIn('### Player-Loop Phases', md)
        self.assertIn('### Top Hot Functions', md)
        self.assertIn('`Physics_Step`', md)

        with tempfile.TemporaryDirectory() as tmp:
            json_out = Path(tmp) / 'report.json'
            out_buf, err_buf = io.StringIO(), io.StringIO()
            with contextlib.redirect_stdout(out_buf), contextlib.redirect_stderr(err_buf):
                rc = perf_gate.main([
                    'compare',
                    '--base', str(FIXTURES / 'baseline_snapshot.json'),
                    '--head', str(FIXTURES / 'candidate_fail_snapshot.json'),
                    '--baseline-cpuprofile', str(BASE_PROF),
                    '--candidate-cpuprofile', str(CAND_PROF),
                    '--json-out', str(json_out),
                ])
            self.assertEqual(rc, schema.EXIT_FAIL, err_buf.getvalue())
            self.assertIn('## CPU Attribution', out_buf.getvalue())
            payload = json.loads(json_out.read_text(encoding='utf-8'))
            self.assertEqual(payload['cpu_attribution']['hot_functions'][0]['name'], 'Physics_Step')


if __name__ == '__main__':
    unittest.main()
