"""Tests for web-bench/gate/runner.py, report.py, and perf_gate.py CLI."""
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

import perf_gate  # noqa: E402
import report  # noqa: E402
import runner  # noqa: E402
import schema  # noqa: E402
import stats  # noqa: E402


def _make_fake_build(root: Path, *, wasm_kb: int = 2048, data_kb: int = 1024, comp: str = '.br') -> Path:
    build_dir = root / 'Build'
    build_dir.mkdir(parents=True, exist_ok=True)
    (build_dir / f'game.wasm{comp}').write_bytes(b'w' * (wasm_kb * 1024))
    (build_dir / f'game.data{comp}').write_bytes(b'd' * (data_kb * 1024))
    (build_dir / f'game.framework.js{comp}').write_bytes(b'f' * (64 * 1024))
    (build_dir / 'game.loader.js').write_bytes(b'l' * (16 * 1024))
    return root


def _run_cli(argv: list[str], *, exec_fn=None) -> tuple[int, str, str]:
    out, err = io.StringIO(), io.StringIO()
    with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        rc = perf_gate.main(argv, exec_fn=exec_fn)
    return rc, out.getvalue(), err.getvalue()


class RunnerExtractionTests(unittest.TestCase):
    def test_measure_download_kib_prefers_br_over_gz_and_raw(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = _make_fake_build(Path(tmp), wasm_kb=100, data_kb=50, comp='.br')
            (root / 'Build' / 'game.wasm').write_bytes(b'x' * (500 * 1024))
            (root / 'Build' / 'game.wasm.gz').write_bytes(b'y' * (200 * 1024))
            total, files = runner.measure_download_kib(root)
        self.assertAlmostEqual(total, 100 + 50 + 64 + 16)
        self.assertIn('game.wasm.br', files)
        self.assertNotIn('game.wasm', files)

    def test_measure_download_kib_fails_fast_on_empty_or_missing_dir(self):
        with tempfile.TemporaryDirectory() as tmp:
            with self.assertRaises(runner.RunnerError):
                runner.measure_download_kib(tmp)
            with self.assertRaises(runner.RunnerError):
                runner.measure_download_kib(Path(tmp) / 'missing')

    def test_extract_from_stand_summary_fixture(self):
        with tempfile.TemporaryDirectory() as tmp:
            bdir = _make_fake_build(Path(tmp), wasm_kb=2800, data_kb=1100)
            snap = runner.extract_from_stand_summary(
                FIXTURES / 'stand_summary.json', bdir, git_sha='sha999', build_id='web', scenario='autorun'
            )
        self.assertAlmostEqual(snap.metrics.download_kib, 2800 + 1100 + 64 + 16)
        self.assertAlmostEqual(snap.metrics.boot_ms, 2150.5)
        self.assertAlmostEqual(snap.metrics.frame_p95_ms, 19.2)
        self.assertAlmostEqual(snap.metrics.peak_wasm_heap_mib, 128.0)
        self.assertEqual(snap.device, 'mali-g52')
        self.assertEqual(snap.env['cpu_throttle'], 6)

    def test_extract_from_webgl_cut_suite_report_fixture_and_case_dirs(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            bdir = _make_fake_build(t / 'build', wasm_kb=2000, data_kb=900)
            snap = runner.extract_from_webgl_cut_report(FIXTURES / 'webgl_cut_suite_report.json', bdir)
            self.assertAlmostEqual(snap.metrics.boot_ms, 2050.0)
            self.assertAlmostEqual(snap.metrics.frame_p95_ms, 18.6)
            self.assertAlmostEqual(snap.metrics.peak_wasm_heap_mib, 124.0)

            # Also verify extraction from per-case startup.json + run.json (without embedded metrics).
            case_dir = t / 'suite' / 'smoke'
            case_dir.mkdir(parents=True)
            (case_dir / 'startup.json').write_text(json.dumps([
                {'name': 'Unity: framework to preRun', 'start': 100, 'end': 400},
                {'name': 'Unity: preRun to runtime', 'start': 400, 'end': 1200},
            ]), encoding='utf-8')
            (case_dir / 'run.json').write_text(json.dumps({
                'wasmTotalMB': 112.0, 'wasmUsedMB': 80.5, 'frameP95Ms': 17.4,
            }), encoding='utf-8')
            rep = t / 'suite' / 'suite-report.json'
            rep.write_text(json.dumps({
                'platform': 'web', 'mode': 'validate', 'build': str(bdir),
                'summary': {'total': 1, 'passed': 1, 'failed': 0},
                'cases': [{'id': 'smoke', 'ok': True}],
            }), encoding='utf-8')
            snap2 = runner.extract_from_webgl_cut_report(rep)
            self.assertAlmostEqual(snap2.metrics.boot_ms, 1100.0)
            self.assertAlmostEqual(snap2.metrics.frame_p95_ms, 17.4)
            self.assertAlmostEqual(snap2.metrics.peak_wasm_heap_mib, 112.0)

    def test_extract_fails_fast_on_bad_load_and_missing_report_build(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            bdir = _make_fake_build(t / 'build')
            for bad in ('NaN', 'not-a-float', True, float('inf')):
                summary = json.loads((FIXTURES / 'stand_summary.json').read_text(encoding='utf-8'))
                summary['loadBefore'] = bad
                sp = t / 'bad_summary.json'
                sp.write_text(json.dumps(summary), encoding='utf-8')
                with self.assertRaisesRegex(ValueError, 'loadBefore'):
                    runner.extract_from_stand_summary(sp, bdir)

            rep = t / 'no_build_report.json'
            rep.write_text(json.dumps({
                'platform': 'web', 'mode': 'validate', 'build': '',
                'summary': {'total': 1, 'passed': 1, 'failed': 0}, 'cases': [],
            }), encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'build'):
                runner.extract_from_webgl_cut_report(rep)


class ReportRendererTests(unittest.TestCase):
    def test_render_markdown_and_json_with_optional_attribution(self):
        base = schema.load_snapshot(FIXTURES / 'baseline_snapshot.json')
        cand = schema.load_snapshot(FIXTURES / 'candidate_fail_snapshot.json')
        res = stats.compare_snapshots(base, cand)
        size_attr = {'summary': 'WASM grew by +80 KiB', 'top': [{'name': 'Foo::Bar', 'baseline': 10.0, 'candidate': 90.0, 'delta': 80.0}]}
        cpu_attr = {'summary': 'Physics tick regressed', 'top': [{'name': 'PhysX::Step', 'baseline': 2.0, 'candidate': 5.5, 'delta': 3.5}]}

        md = report.render_markdown(res, size_attribution=size_attr, cpu_attribution=cpu_attr)
        self.assertIn('# Perf Gate: FAIL', md)
        self.assertIn('## Boot Spans', md)
        self.assertIn('## Size Attribution', md)
        self.assertIn('`Foo::Bar`', md)
        self.assertIn('## CPU Attribution', md)
        self.assertIn('`PhysX::Step`', md)

        js = json.loads(report.render_json(res, size_attribution=size_attr, cpu_attribution=cpu_attr))
        self.assertEqual(js['verdict'], 'FAIL')
        self.assertEqual(js['size_attribution']['top'][0]['name'], 'Foo::Bar')
        self.assertEqual(js['cpu_attribution']['top'][0]['name'], 'PhysX::Step')


class PerfGateCliTests(unittest.TestCase):
    def test_cli_help_exits_zero(self):
        res = subprocess.run([sys.executable, str(GATE_DIR / 'perf_gate.py'), '--help'], capture_output=True, text=True)
        self.assertEqual(res.returncode, 0)
        self.assertIn('snapshot', res.stdout)
        self.assertIn('compare', res.stdout)
        self.assertIn('check', res.stdout)

    def test_snapshot_subcommand_from_summary_writes_file_and_history(self):
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            bdir = _make_fake_build(t / 'build', wasm_kb=2000, data_kb=1000)
            out_snap = t / 'snap.json'
            hist = t / 'history.jsonl'
            rc, _, err = _run_cli([
                'snapshot', '--from-summary', str(FIXTURES / 'stand_summary.json'),
                '--build', str(bdir), '--out', str(out_snap), '--history', str(hist), '--git-sha', 'abc111',
            ])
            self.assertEqual(rc, 0, err)
            loaded = schema.load_snapshot(out_snap)
            self.assertEqual(loaded.git_sha, 'abc111')
            self.assertEqual(len(schema.read_history(hist)), 1)

    def test_compare_snapshots_exit_codes_and_strict_mode(self):
        base = str(FIXTURES / 'baseline_snapshot.json')
        with tempfile.TemporaryDirectory() as tmp:
            json_out = Path(tmp) / 'report.json'
            md_out = Path(tmp) / 'report.md'
            rc_pass, out_pass, _ = _run_cli([
                'compare', '--base', base, '--head', str(FIXTURES / 'candidate_pass_snapshot.json'),
                '--json-out', str(json_out), '--md-out', str(md_out),
            ])
            self.assertEqual(rc_pass, schema.EXIT_PASS)
            self.assertIn('# Perf Gate: PASS', out_pass)
            self.assertEqual(json.loads(json_out.read_text(encoding='utf-8'))['verdict'], 'PASS')
            self.assertIn('# Perf Gate: PASS', md_out.read_text(encoding='utf-8'))

        rc_warn, _, _ = _run_cli(['compare', '--base', base, '--head', str(FIXTURES / 'candidate_warn_snapshot.json')])
        self.assertEqual(rc_warn, schema.EXIT_PASS)

        rc_warn_strict, _, _ = _run_cli([
            'compare', '--base', base, '--head', str(FIXTURES / 'candidate_warn_snapshot.json'), '--strict',
        ])
        self.assertEqual(rc_warn_strict, schema.EXIT_FAIL)

        rc_fail, _, _ = _run_cli(['compare', '--base', base, '--head', str(FIXTURES / 'candidate_fail_snapshot.json')])
        self.assertEqual(rc_fail, schema.EXIT_FAIL)

    def test_compare_ab_build_dirs_with_mocked_exec_and_env_noisy(self):
        summary_text = (FIXTURES / 'stand_summary.json').read_text(encoding='utf-8')
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            b1 = _make_fake_build(t / 'base_build', wasm_kb=2000, data_kb=1000)
            b2 = _make_fake_build(t / 'head_build', wasm_kb=2005, data_kb=1000)
            calls: list[list[str]] = []

            def fake_exec_ok(cmd):
                calls.append(list(cmd))
                if cmd[0].endswith('batch.sh'):
                    out_dir = Path(cmd[cmd.index('--out') + 1])
                    for variant in ('base', 'head'):
                        for i in (1, 2):
                            d = out_dir / f'{variant}_{i}'
                            d.mkdir(parents=True, exist_ok=True)
                            (d / 'summary.json').write_text(summary_text, encoding='utf-8')
                return subprocess.CompletedProcess(cmd, 0, '{"cold": true}', '')

            rc, out, err = _run_cli([
                'compare', '--base', str(b1), '--head', str(b2), '--runs', '2', '--usb-device', 'ipad7',
            ], exec_fn=fake_exec_ok)
            self.assertEqual(rc, schema.EXIT_PASS, err)
            self.assertIn('# Perf Gate: PASS', out)
            self.assertTrue(any('quiet.sh' in c[0] for c in calls))
            self.assertTrue(any('thermal.py' in ' '.join(c) for c in calls))
            self.assertTrue(any('batch.sh' in c[0] for c in calls))

            # Busy host (quiet.sh exits 1) -> EXIT_ENV_NOISY (3)
            def fake_exec_busy(cmd):
                return subprocess.CompletedProcess(cmd, 1, '', 'load 15.0 >= 12')

            rc_busy, _, _ = _run_cli(['compare', '--base', str(b1), '--head', str(b2)], exec_fn=fake_exec_busy)
            self.assertEqual(rc_busy, schema.EXIT_ENV_NOISY)

            # Hot USB device (thermal.py exits 3) -> EXIT_ENV_NOISY (3)
            def fake_exec_hot(cmd):
                if 'thermal.py' in ' '.join(cmd):
                    return subprocess.CompletedProcess(cmd, 3, '{"cold": false, "reasons": ["battery 39C"]}', '')
                return subprocess.CompletedProcess(cmd, 0, '', '')

            rc_hot, _, _ = _run_cli(
                ['compare', '--base', str(b1), '--head', str(b2), '--usb-device', 'ipad7'], exec_fn=fake_exec_hot
            )
            self.assertEqual(rc_hot, schema.EXIT_ENV_NOISY)

    def test_check_subcommand_uses_baseline_dir_and_updates_only_on_pass(self):
        with tempfile.TemporaryDirectory() as tmp:
            proj = Path(tmp)
            bdir = proj / 'docs' / 'perf' / 'baselines'
            base_snap = schema.load_snapshot(FIXTURES / 'baseline_snapshot.json')
            schema.append_history(bdir / 'history.jsonl', base_snap)

            # FAIL does not update baseline
            rc_fail, _, _ = _run_cli([
                'check', '--project', str(proj), '--build', str(FIXTURES / 'candidate_fail_snapshot.json'),
                '--update-baseline',
            ])
            self.assertEqual(rc_fail, schema.EXIT_FAIL)
            self.assertEqual(len(schema.read_history(bdir / 'history.jsonl')), 1)

            # PASS updates baseline
            rc_pass, _, _ = _run_cli([
                'check', '--project', str(proj), '--build', str(FIXTURES / 'candidate_pass_snapshot.json'),
                '--update-baseline',
            ])
            self.assertEqual(rc_pass, schema.EXIT_PASS)
            self.assertEqual(len(schema.read_history(bdir / 'history.jsonl')), 2)
            self.assertTrue((bdir / 'baseline.json').exists())

    def test_missing_baseline_or_bad_config_returns_exit_config(self):
        with tempfile.TemporaryDirectory() as tmp:
            rc_no_base, _, _ = _run_cli([
                'check', '--project', tmp, '--build', str(FIXTURES / 'candidate_pass_snapshot.json'),
            ])
            self.assertEqual(rc_no_base, schema.EXIT_CONFIG)

            rc_bad_cfg, _, _ = _run_cli([
                'compare', '--base', str(FIXTURES / 'baseline_snapshot.json'),
                '--head', str(FIXTURES / 'candidate_pass_snapshot.json'),
                '--config', str(Path(tmp) / 'nope.json'),
            ])
            self.assertEqual(rc_bad_cfg, schema.EXIT_CONFIG)

    def test_stand_single_and_ab_forward_end_project_and_config(self):
        summary_text = (FIXTURES / 'stand_summary.json').read_text(encoding='utf-8')
        with tempfile.TemporaryDirectory() as tmp:
            t = Path(tmp)
            proj = t / 'game'
            cfg = proj / '.claude' / 'device-lab.json'
            cfg.parent.mkdir(parents=True)
            cfg.write_text('{"host": "example.test", "metaHost": "meta.test"}\n', encoding='utf-8')
            b1 = _make_fake_build(t / 'b1', wasm_kb=2000, data_kb=1000)
            b2 = _make_fake_build(t / 'b2', wasm_kb=2000, data_kb=1000)
            single_cmds: list[list[str]] = []

            def fake_single(cmd):
                single_cmds.append(list(cmd))
                if cmd[0] == 'node' and cmd[1].endswith('run.mjs'):
                    out_dir = Path(cmd[cmd.index('--out') + 1])
                    out_dir.mkdir(parents=True, exist_ok=True)
                    (out_dir / 'summary.json').write_text(summary_text, encoding='utf-8')
                return subprocess.CompletedProcess(cmd, 0, '', '')

            # Derive --project from --config when --project is omitted, and forward default --end 15.
            runner.run_stand_single(b1, t / 's1', config_path=cfg, allow_noisy=True, exec_fn=fake_single)
            node_cmd = next(c for c in single_cmds if c[0] == 'node')
            self.assertEqual(node_cmd[node_cmd.index('--end') + 1], '15')
            self.assertEqual(node_cmd[node_cmd.index('--project') + 1], str(proj.resolve()))
            self.assertEqual(node_cmd[node_cmd.index('--config') + 1], str(cfg))

            # CLI snapshot forwards custom --end and --project to run_stand_single.
            single_cmds.clear()
            rc_snap, _, err_snap = _run_cli([
                'snapshot', '--build', str(b1), '--project', str(proj), '--end', '25', '--allow-noisy',
            ], exec_fn=fake_single)
            self.assertEqual(rc_snap, schema.EXIT_PASS, err_snap)
            node_cmd2 = next(c for c in single_cmds if c[0] == 'node')
            self.assertEqual(node_cmd2[node_cmd2.index('--end') + 1], '25')
            self.assertEqual(node_cmd2[node_cmd2.index('--project') + 1], str(proj))

            # CLI compare forwards --end, --project, --config after `--` to batch.sh.
            ab_cmds: list[list[str]] = []

            def fake_ab(cmd):
                ab_cmds.append(list(cmd))
                if cmd[0].endswith('batch.sh'):
                    out_dir = Path(cmd[cmd.index('--out') + 1])
                    for variant in ('base', 'head'):
                        d = out_dir / f'{variant}_1'
                        d.mkdir(parents=True, exist_ok=True)
                        (d / 'summary.json').write_text(summary_text, encoding='utf-8')
                return subprocess.CompletedProcess(cmd, 0, '', '')

            rc_ab, _, err_ab = _run_cli([
                'compare', '--base', str(b1), '--head', str(b2), '--runs', '1',
                '--project', str(proj), '--config', str(cfg), '--end', '40', '--allow-noisy',
            ], exec_fn=fake_ab)
            self.assertEqual(rc_ab, schema.EXIT_PASS, err_ab)
            batch_cmd = next(c for c in ab_cmds if c[0].endswith('batch.sh'))
            tail = batch_cmd[batch_cmd.index('--') + 1:]
            self.assertEqual(tail[tail.index('--end') + 1], '40')
            self.assertEqual(tail[tail.index('--project') + 1], str(proj))
            self.assertEqual(tail[tail.index('--config') + 1], str(cfg))

            # Non-positive --end fails fast with EXIT_CONFIG (2).
            rc_bad_end, _, _ = _run_cli(['snapshot', '--build', str(b1), '--end', '0', '--allow-noisy'], exec_fn=fake_single)
            self.assertEqual(rc_bad_end, schema.EXIT_CONFIG)

    def test_compare_rejects_mixed_snapshot_and_build_dir(self):
        snap = str(FIXTURES / 'baseline_snapshot.json')
        called = False

        def should_not_run(cmd):
            nonlocal called
            called = True
            return subprocess.CompletedProcess(cmd, 0, '', '')

        with tempfile.TemporaryDirectory() as tmp:
            bdir = str(_make_fake_build(Path(tmp) / 'build'))
            rc1, _, err1 = _run_cli(['compare', '--base', snap, '--head', bdir], exec_fn=should_not_run)
            self.assertEqual(rc1, schema.EXIT_CONFIG)
            self.assertIn('check --baseline', err1)
            self.assertFalse(called)

            rc2, _, err2 = _run_cli(['compare', '--base', bdir, '--head', snap], exec_fn=should_not_run)
            self.assertEqual(rc2, schema.EXIT_CONFIG)
            self.assertIn('check --baseline', err2)
            self.assertFalse(called)


if __name__ == '__main__':
    unittest.main()
