"""Tests for web-bench/gate/stats.py."""
from __future__ import annotations

import json
import os
from pathlib import Path
import sys
import unittest

HERE = Path(__file__).resolve().parent
FIXTURES = HERE / 'fixtures'
sys.path.insert(0, str(HERE.parent))

import schema  # noqa: E402
import stats  # noqa: E402


def _load_fixture(name: str):
    return json.loads((FIXTURES / name).read_text(encoding='utf-8'))


def _snap(
    download_kib: float = 4000.0,
    boot_ms: float = 2000.0,
    frame_p95_ms: float = 20.0,
    peak_wasm_heap_mib: float = 120.0,
    env: dict | None = None,
    samples: int = 1,
) -> schema.PerfSnapshot:
    return schema.PerfSnapshot(
        timestamp='2026-12-25T10:00:00Z',
        git_sha='abc1234',
        build_id='web',
        device='mali-g52',
        samples=samples,
        metrics=schema.Metrics(
            download_kib=download_kib,
            boot_ms=boot_ms,
            frame_p95_ms=frame_p95_ms,
            peak_wasm_heap_mib=peak_wasm_heap_mib,
        ),
        env=env or {},
    )


class SummaryStatsTests(unittest.TestCase):
    def test_summarize_samples_computes_median_iqr_and_ratio(self):
        st = stats.summarize_samples([10.0, 20.0, 20.0, 22.0, 30.0])
        self.assertEqual(st.count, 5)
        self.assertAlmostEqual(st.median, 20.0)
        self.assertAlmostEqual(st.q1, 20.0)
        self.assertAlmostEqual(st.q3, 22.0)
        self.assertAlmostEqual(st.iqr, 2.0)
        self.assertAlmostEqual(st.iqr_ratio, 0.10)
        self.assertAlmostEqual(st.minimum, 10.0)
        self.assertAlmostEqual(st.maximum, 30.0)

    def test_summarize_samples_fails_fast_on_empty_or_nan(self):
        with self.assertRaises(ValueError):
            stats.summarize_samples([])
        with self.assertRaises(ValueError):
            stats.summarize_samples([1.0, float('nan')])

    def test_aggregate_snapshots_uses_median_and_sums_samples(self):
        runs = [
            _snap(download_kib=4000.0, boot_ms=1900.0, frame_p95_ms=19.0, peak_wasm_heap_mib=120.0),
            _snap(download_kib=4000.0, boot_ms=2000.0, frame_p95_ms=20.0, peak_wasm_heap_mib=120.0),
            _snap(download_kib=4000.0, boot_ms=2100.0, frame_p95_ms=21.0, peak_wasm_heap_mib=120.0),
        ]
        agg, per_metric = stats.aggregate_snapshots(runs)
        self.assertEqual(agg.samples, 3)
        self.assertAlmostEqual(agg.metrics.boot_ms, 2000.0)
        self.assertAlmostEqual(agg.metrics.frame_p95_ms, 20.0)
        self.assertEqual(per_metric['boot_ms'].count, 3)


class CompareVerdictTests(unittest.TestCase):
    def test_fixture_pass_verdict(self):
        base = schema.load_snapshot(FIXTURES / 'baseline_snapshot.json')
        cand = schema.load_snapshot(FIXTURES / 'candidate_pass_snapshot.json')
        res = stats.compare_snapshots(base, cand)
        self.assertEqual(res.verdict, 'PASS')
        self.assertEqual(res.exit_code, schema.EXIT_PASS)
        self.assertIn('Unity: preRun to runtime', res.boot_spans)
        self.assertAlmostEqual(res.boot_spans['Unity: preRun to runtime']['delta_abs'], -10.0)

    def test_fixture_warn_and_strict_mode(self):
        base = schema.load_snapshot(FIXTURES / 'baseline_snapshot.json')
        cand = schema.load_snapshot(FIXTURES / 'candidate_warn_snapshot.json')
        res = stats.compare_snapshots(base, cand)
        self.assertEqual(res.verdict, 'WARN')
        self.assertEqual(res.exit_code, schema.EXIT_PASS)
        self.assertEqual(res.metrics['download_kib'].status, 'WARN')  # +30 KiB >= +25 KiB warnAbs
        self.assertEqual(res.metrics['boot_ms'].status, 'WARN')  # +6% >= +5% warnPct

        res_strict = stats.compare_snapshots(base, cand, strict=True)
        self.assertEqual(res_strict.verdict, 'WARN')
        self.assertEqual(res_strict.exit_code, schema.EXIT_FAIL)

    def test_fixture_fail_verdict(self):
        base = schema.load_snapshot(FIXTURES / 'baseline_snapshot.json')
        cand = schema.load_snapshot(FIXTURES / 'candidate_fail_snapshot.json')
        res = stats.compare_snapshots(base, cand)
        self.assertEqual(res.verdict, 'FAIL')
        self.assertEqual(res.exit_code, schema.EXIT_FAIL)
        for m in schema.HARD_METRICS:
            self.assertEqual(res.metrics[m].status, 'FAIL')

    def test_download_kib_or_rule_triggers_on_pct_or_abs(self):
        # Small build (1000 KiB): +15 KiB is +1.5% (>= 1% WARN, < 25 KiB)
        res_pct = stats.compare_snapshots(_snap(download_kib=1000.0), _snap(download_kib=1015.0))
        self.assertEqual(res_pct.metrics['download_kib'].status, 'WARN')
        # Large build (10000 KiB): +55 KiB is +0.55% (< 1%, >= 50 KiB FAIL)
        res_abs = stats.compare_snapshots(_snap(download_kib=10000.0), _snap(download_kib=10055.0))
        self.assertEqual(res_abs.metrics['download_kib'].status, 'FAIL')


class NoiseRejectionTests(unittest.TestCase):
    def test_noisy_series_returns_exit_env_noisy_not_false_fail(self):
        base_runs = [_snap(boot_ms=2000.0, frame_p95_ms=20.0) for _ in range(3)]
        noisy_runs = [schema.PerfSnapshot.from_dict(d) for d in _load_fixture('noisy_series.json')]
        res = stats.compare_series(base_runs, noisy_runs)
        self.assertEqual(res.verdict, 'NOISY')
        self.assertEqual(res.exit_code, schema.EXIT_ENV_NOISY)
        self.assertTrue(any('IQR/median' in r for r in res.noise_reasons))

    def test_allow_noisy_bypasses_noisy_verdict_but_keeps_reasons(self):
        base_runs = [_snap(boot_ms=2000.0, frame_p95_ms=20.0) for _ in range(3)]
        noisy_runs = [schema.PerfSnapshot.from_dict(d) for d in _load_fixture('noisy_series.json')]
        res = stats.compare_series(base_runs, noisy_runs, allow_noisy=True)
        self.assertEqual(res.verdict, 'FAIL')
        self.assertEqual(res.exit_code, schema.EXIT_FAIL)
        self.assertTrue(res.noise_reasons)

    def test_env_thermal_hot_and_host_load_trigger_noisy(self):
        base = _snap()
        hot = _snap(boot_ms=2500.0, env={'thermal_hot': True})
        res_hot = stats.compare_snapshots(base, hot)
        self.assertEqual(res_hot.verdict, 'NOISY')
        self.assertEqual(res_hot.exit_code, schema.EXIT_ENV_NOISY)

        cfg = schema.GateConfig(max_host_load=2.0)
        busy = _snap(boot_ms=2500.0, env={'load_after': 4.5})
        res_busy = stats.compare_snapshots(base, busy, cfg)
        self.assertEqual(res_busy.verdict, 'NOISY')
        self.assertEqual(res_busy.exit_code, schema.EXIT_ENV_NOISY)


if __name__ == '__main__':
    unittest.main()
