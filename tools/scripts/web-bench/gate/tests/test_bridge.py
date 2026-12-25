"""Tests for web-bench/gate/bridge.py and `perf_gate.py bridge` CLI."""
from __future__ import annotations

import contextlib
import copy
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest

HERE = Path(__file__).resolve().parent
GATE_DIR = HERE.parent
FIXTURES = HERE / 'fixtures'
sys.path.insert(0, str(GATE_DIR))

import bridge  # noqa: E402
import perf_gate  # noqa: E402
import schema  # noqa: E402


def _run_cli(argv: list[str]) -> tuple[int, str, str]:
    out, err = io.StringIO(), io.StringIO()
    with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        rc = perf_gate.main(argv)
    return rc, out.getvalue(), err.getvalue()


def _load_fixture() -> dict:
    return json.loads((FIXTURES / 'perf_digest.json').read_text(encoding='utf-8'))


class BridgeMappingTests(unittest.TestCase):
    def test_selects_worst_offender_and_maps_to_stand_preset(self):
        digest = bridge.load_digest(FIXTURES / 'perf_digest.json')
        doc = bridge.build_preset(digest)
        self.assertEqual(doc['selectedTier'], 'low-mobile')
        self.assertEqual(doc['verdict'], 'FAIL')

        preset = doc['preset']
        self.assertEqual(preset['standDevice'], 'phone-800')
        self.assertEqual(preset['cpuThrottle'], 6)
        self.assertEqual(preset['viewport'], {'width': 800, 'height': 360})
        self.assertEqual(preset['dpr'], 2.0)
        self.assertTrue(preset['mobile'])
        self.assertEqual(preset['runs'], 5)
        self.assertEqual(preset['standCliArgs'], ['--device', 'phone-800', '--size', '800x360', '--dpr', '2', '--cpu', '6'])
        # Regressed tier derives target budget from baseline_build
        self.assertEqual(preset['targetBudget']['source'], 'baseline_build')
        self.assertEqual(preset['targetBudget']['bootP95Ms'], 5500.0)
        self.assertEqual(preset['targetBudget']['frameP95Ms'], 24.0)
        self.assertEqual(preset['targetBudget']['peakHeapMb'], 135.0)

    def test_maps_all_five_device_tiers(self):
        expected = {
            'low-mobile': ('phone-800', 6, 800, 360, 2.0, True),
            'mid-mobile': ('mali-g52', 4, 895, 393, 2.75, True),
            'high-mobile': ('mali-g52', 2, 895, 393, 2.75, True),
            'desktop': ('desktop', 1, 1280, 720, 1.0, False),
            'unknown': ('mali-g52', 4, 895, 393, 2.75, True),
        }
        base = _load_fixture()
        template_cohort = copy.deepcopy(base['cohorts'][1])
        for tier, (dev, cpu, w, h, dpr, mobile) in expected.items():
            d = copy.deepcopy(base)
            c = copy.deepcopy(template_cohort)
            c['deviceTier'] = tier
            d['cohorts'] = [c]
            d['worstOffenders'] = []
            d['verdict'] = 'PASS'
            res = bridge.build_preset(d)
            p = res['preset']
            self.assertEqual(p['standDevice'], dev)
            self.assertEqual(p['cpuThrottle'], cpu)
            self.assertEqual(p['viewport'], {'width': w, 'height': h})
            self.assertEqual(p['dpr'], dpr)
            self.assertEqual(p['mobile'], mobile)
            self.assertEqual(p['targetBudget']['source'], 'candidate_build')

    def test_tier_override_and_all_tiers(self):
        digest = bridge.load_digest(FIXTURES / 'perf_digest.json')
        desktop = bridge.build_preset(digest, tier='desktop')
        self.assertEqual(desktop['selectedTier'], 'desktop')
        self.assertEqual(desktop['preset']['standDevice'], 'desktop')
        self.assertEqual(desktop['preset']['cpuThrottle'], 1)
        self.assertFalse(desktop['preset']['mobile'])

        all_doc = bridge.build_preset(digest, all_tiers=True)
        self.assertEqual([t['deviceTier'] for t in all_doc['targets']], ['low-mobile', 'desktop'])
        md = bridge.render_markdown(all_doc)
        self.assertIn('## All Target Tiers', md)
        self.assertIn('--device phone-800 --size 800x360 --dpr 2 --cpu 6', md)

    def test_fail_fast_on_invalid_or_nan_digest(self):
        with tempfile.TemporaryDirectory() as tmp:
            p = Path(tmp) / 'nan.json'
            p.write_text('{"schemaVersion": 1, "x": NaN}', encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'non-finite'):
                bridge.load_digest(p)

        missing_key = _load_fixture()
        del missing_key['cohorts'][0]['candidate']['frameP95Ms']
        with self.assertRaisesRegex(ValueError, 'frameP95Ms'):
            bridge.validate_digest(missing_key)

        bad_ver = _load_fixture()
        bad_ver['schemaVersion'] = 99
        with self.assertRaisesRegex(ValueError, 'schemaVersion'):
            bridge.validate_digest(bad_ver)

        bad_tier = _load_fixture()
        bad_tier['cohorts'][0]['deviceTier'] = 'watch'
        with self.assertRaisesRegex(ValueError, 'deviceTier'):
            bridge.validate_digest(bad_tier)

        with self.assertRaisesRegex(ValueError, 'not present'):
            bridge.build_preset(_load_fixture(), tier='high-mobile')

    def test_zero_imports_from_client_telemetry_p14(self):
        src = (GATE_DIR / 'bridge.py').read_text(encoding='utf-8')
        self.assertNotIn('import digest', src)
        self.assertNotIn('from digest', src)
        self.assertNotIn('import api', src)


class BridgeCliTests(unittest.TestCase):
    def test_perf_gate_bridge_cli_writes_preset_and_markdown(self):
        with tempfile.TemporaryDirectory() as tmp:
            out_json = Path(tmp) / 'preset.json'
            out_md = Path(tmp) / 'preset.md'
            rc, out, err = _run_cli([
                'bridge', '--digest', str(FIXTURES / 'perf_digest.json'),
                '--out', str(out_json), '--md-out', str(out_md),
            ])
            self.assertEqual(rc, schema.EXIT_PASS, err)
            self.assertIn('# Perf Gate Bridge: `low-mobile` (FAIL)', out)
            self.assertIn('node tools/scripts/web-bench/stand/run.mjs --device phone-800', out)
            self.assertTrue(out_json.exists())
            self.assertTrue(out_md.exists())
            parsed = json.loads(out_json.read_text(encoding='utf-8'))
            self.assertEqual(parsed['selectedTier'], 'low-mobile')
            self.assertEqual(parsed['preset']['cpuThrottle'], 6)

    def test_perf_gate_bridge_cli_returns_exit_config_on_bad_input(self):
        with tempfile.TemporaryDirectory() as tmp:
            bad = Path(tmp) / 'bad.json'
            bad.write_text('{"schemaVersion": 1}', encoding='utf-8')
            rc, _, err = _run_cli(['bridge', '--digest', str(bad)])
            self.assertEqual(rc, schema.EXIT_CONFIG)
            self.assertIn('config/input error', err)


if __name__ == '__main__':
    unittest.main()
