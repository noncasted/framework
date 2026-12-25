"""Tests for web-bench/gate/schema.py."""
from __future__ import annotations

import json
import math
import os
from pathlib import Path
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import schema  # noqa: E402


def make_snapshot_dict(**overrides):
    data = {
        'schema_version': schema.SCHEMA_VERSION,
        'timestamp': '2026-12-25T10:00:00Z',
        'git_sha': 'abc1234',
        'build_id': 'web',
        'device': 'mali-g52',
        'scenario': 'autorun',
        'samples': 3,
        'metrics': {
            'download_kib': 4120.5,
            'boot_ms': 2450.0,
            'frame_p95_ms': 18.4,
            'peak_wasm_heap_mib': 128.0,
        },
        'env': {'cpu_throttle': 6, 'angle': 'swiftshader'},
    }
    data.update(overrides)
    return data


class SchemaConstantsAndDefaultsTests(unittest.TestCase):
    def test_exit_codes_match_contract(self):
        self.assertEqual(schema.EXIT_PASS, 0)
        self.assertEqual(schema.EXIT_FAIL, 1)
        self.assertEqual(schema.EXIT_CONFIG, 2)
        self.assertEqual(schema.EXIT_ENV_NOISY, 3)

    def test_default_thresholds_match_approved_values(self):
        t = schema.DEFAULT_THRESHOLDS
        self.assertEqual(t['download_kib'], schema.MetricThreshold(1.0, 3.0, 25.0, 50.0))
        self.assertEqual(t['boot_ms'], schema.MetricThreshold(5.0, 10.0))
        self.assertEqual(t['frame_p95_ms'], schema.MetricThreshold(5.0, 10.0))
        self.assertEqual(t['peak_wasm_heap_mib'], schema.MetricThreshold(5.0, 10.0))

    def test_default_gate_config(self):
        cfg = schema.load_gate_config()
        self.assertFalse(cfg.strict)
        self.assertEqual(cfg.baseline_dir, 'docs/perf/baselines')
        self.assertIsNone(cfg.max_host_load)
        self.assertEqual(cfg.thresholds, schema.DEFAULT_THRESHOLDS)


class SnapshotRoundTripTests(unittest.TestCase):
    def test_minimal_snapshot_round_trip(self):
        raw = make_snapshot_dict()
        snap = schema.PerfSnapshot.from_dict(raw)
        self.assertEqual(snap.to_dict(), raw)

    def test_full_snapshot_with_optional_breakdowns_file_round_trip(self):
        raw = make_snapshot_dict()
        raw['metrics'].update({
            'frame_p50_ms': 14.2,
            'frame_p99_ms': 24.8,
            'peak_wasm_used_mib': 96.5,
            'boot_spans_ms': {
                'Unity: framework to preRun': 310.0,
                'Unity: preRun to runtime': 820.0,
            },
            'download_files_kib': {
                'build.wasm.br': 2910.2,
                'build.data.br': 1150.3,
            },
        })
        snap = schema.PerfSnapshot.from_dict(raw)
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / 'nested' / 'perf-snapshot.json'
            schema.save_snapshot(snap, path)
            loaded = schema.load_snapshot(path)
        self.assertEqual(loaded, snap)
        self.assertEqual(loaded.to_dict(), raw)


class SnapshotValidationFailFastTests(unittest.TestCase):
    def test_rejects_missing_required_top_level_fields(self):
        for field_name in ('schema_version', 'timestamp', 'git_sha', 'build_id', 'device', 'metrics'):
            raw = make_snapshot_dict()
            del raw[field_name]
            with self.assertRaisesRegex(ValueError, field_name):
                schema.PerfSnapshot.from_dict(raw)

    def test_rejects_missing_required_metric_fields(self):
        for metric_name in schema.HARD_METRICS:
            raw = make_snapshot_dict()
            del raw['metrics'][metric_name]
            with self.assertRaisesRegex(ValueError, metric_name):
                schema.PerfSnapshot.from_dict(raw)

    def test_rejects_nan_and_inf_values(self):
        for bad in (float('nan'), float('inf'), float('-inf')):
            for metric_name in schema.HARD_METRICS:
                raw = make_snapshot_dict()
                raw['metrics'][metric_name] = bad
                with self.assertRaisesRegex(ValueError, metric_name):
                    schema.PerfSnapshot.from_dict(raw)

    def test_rejects_nan_in_json_file(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / 'bad.json'
            raw_text = json.dumps(make_snapshot_dict()).replace('4120.5', 'NaN')
            path.write_text(raw_text, encoding='utf-8')
            with self.assertRaisesRegex(ValueError, 'non-finite'):
                schema.load_snapshot(path)

    def test_rejects_negative_metrics_and_spans(self):
        raw = make_snapshot_dict()
        raw['metrics']['boot_ms'] = -1.0
        with self.assertRaisesRegex(ValueError, 'boot_ms'):
            schema.PerfSnapshot.from_dict(raw)

        raw2 = make_snapshot_dict()
        raw2['metrics']['boot_spans_ms'] = {'Unity: framework to preRun': -5.0}
        with self.assertRaisesRegex(ValueError, 'boot_spans_ms'):
            schema.PerfSnapshot.from_dict(raw2)

    def test_rejects_bool_and_string_for_numeric_fields(self):
        for bad in (True, False, '12.3', None):
            raw = make_snapshot_dict()
            raw['metrics']['frame_p95_ms'] = bad
            with self.assertRaisesRegex(ValueError, 'frame_p95_ms'):
                schema.PerfSnapshot.from_dict(raw)

    def test_rejects_bad_schema_version_empty_strings_and_zero_samples(self):
        with self.assertRaisesRegex(ValueError, 'schema_version'):
            schema.PerfSnapshot.from_dict(make_snapshot_dict(schema_version=2))
        with self.assertRaisesRegex(ValueError, 'git_sha'):
            schema.PerfSnapshot.from_dict(make_snapshot_dict(git_sha='   '))
        with self.assertRaisesRegex(ValueError, 'samples'):
            schema.PerfSnapshot.from_dict(make_snapshot_dict(samples=0))
        with self.assertRaisesRegex(ValueError, 'samples'):
            schema.PerfSnapshot.from_dict(make_snapshot_dict(samples=True))


class GateConfigTests(unittest.TestCase):
    def test_loads_overrides_from_project_device_lab_json(self):
        with tempfile.TemporaryDirectory() as tmp:
            cfg_path = Path(tmp) / '.claude' / 'device-lab.json'
            cfg_path.parent.mkdir(parents=True)
            cfg_path.write_text(json.dumps({
                'host': 'example.test',
                'metaHost': 'meta.example.test',
                'perfGate': {
                    'baselineDir': 'perf/custom-baselines',
                    'strict': True,
                    'maxHostLoad': 1.75,
                    'maxIqrRatio': 0.12,
                    'thresholds': {
                        'download_kib': {'warnPct': 2.0, 'failAbs': 80.0},
                        'boot_ms': {'failPct': 15.0},
                    },
                },
            }), encoding='utf-8')
            cfg = schema.load_gate_config(project_dir=tmp)
        self.assertTrue(cfg.strict)
        self.assertEqual(cfg.baseline_dir, 'perf/custom-baselines')
        self.assertEqual(cfg.max_host_load, 1.75)
        self.assertEqual(cfg.max_iqr_ratio, 0.12)
        self.assertEqual(cfg.thresholds['download_kib'], schema.MetricThreshold(2.0, 3.0, 25.0, 80.0))
        self.assertEqual(cfg.thresholds['boot_ms'], schema.MetricThreshold(5.0, 15.0))
        self.assertEqual(cfg.thresholds['frame_p95_ms'], schema.DEFAULT_THRESHOLDS['frame_p95_ms'])

    def test_strict_override_wins_over_config(self):
        with tempfile.TemporaryDirectory() as tmp:
            cfg_path = Path(tmp) / 'device-lab.json'
            cfg_path.write_text(json.dumps({'perfGate': {'strict': False}}), encoding='utf-8')
            cfg = schema.load_gate_config(config_path=cfg_path, strict_override=True)
        self.assertTrue(cfg.strict)

    def test_missing_default_device_lab_json_uses_defaults(self):
        with tempfile.TemporaryDirectory() as tmp:
            cfg = schema.load_gate_config(project_dir=tmp)
        self.assertEqual(cfg.baseline_dir, 'docs/perf/baselines')

    def test_missing_explicit_config_path_fails_fast(self):
        with self.assertRaises(schema.ConfigError):
            schema.load_gate_config(config_path='/nonexistent/path/device-lab.json')

    def test_rejects_unknown_keys_and_invalid_threshold_order(self):
        with tempfile.TemporaryDirectory() as tmp:
            p1 = Path(tmp) / 'bad1.json'
            p1.write_text(json.dumps({'perfGate': {'unknownKey': 1}}), encoding='utf-8')
            with self.assertRaisesRegex(schema.ConfigError, 'unknownKey'):
                schema.load_gate_config(config_path=p1)

            p2 = Path(tmp) / 'bad2.json'
            p2.write_text(json.dumps({'perfGate': {'thresholds': {'fps': {'warnPct': 5}}}}), encoding='utf-8')
            with self.assertRaisesRegex(schema.ConfigError, 'fps'):
                schema.load_gate_config(config_path=p2)

            p3 = Path(tmp) / 'bad3.json'
            p3.write_text(json.dumps({'perfGate': {'thresholds': {'boot_ms': {'warnPct': 12, 'failPct': 10}}}}), encoding='utf-8')
            with self.assertRaisesRegex(schema.ConfigError, 'warn_pct'):
                schema.load_gate_config(config_path=p3)


class HistoryStoreTests(unittest.TestCase):
    def test_read_missing_history_returns_empty_list(self):
        with tempfile.TemporaryDirectory() as tmp:
            self.assertEqual(schema.read_history(Path(tmp) / 'history.jsonl'), [])

    def test_append_and_read_history_with_limit(self):
        s1 = schema.PerfSnapshot.from_dict(make_snapshot_dict(git_sha='aaa1111'))
        s2 = schema.PerfSnapshot.from_dict(make_snapshot_dict(git_sha='bbb2222'))
        s3 = schema.PerfSnapshot.from_dict(make_snapshot_dict(git_sha='ccc3333'))
        with tempfile.TemporaryDirectory() as tmp:
            hist = Path(tmp) / 'baselines' / 'history.jsonl'
            schema.append_history(hist, s1)
            schema.append_history(hist, s2)
            schema.append_history(hist, s3)
            self.assertEqual(schema.read_history(hist), [s1, s2, s3])
            self.assertEqual(schema.read_history(hist, limit=2), [s2, s3])

    def test_corrupted_history_line_fails_fast_with_line_number(self):
        s1 = schema.PerfSnapshot.from_dict(make_snapshot_dict(git_sha='aaa1111'))
        with tempfile.TemporaryDirectory() as tmp:
            hist = Path(tmp) / 'history.jsonl'
            schema.append_history(hist, s1)
            with hist.open('a', encoding='utf-8') as f:
                f.write('{"schema_version": 1, "git_sha": "broken"}\n')
            with self.assertRaisesRegex(ValueError, r':2:'):
                schema.read_history(hist)


if __name__ == '__main__':
    unittest.main()
