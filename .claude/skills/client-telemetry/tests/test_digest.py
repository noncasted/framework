"""Tests for client-telemetry digest.py and `telemetry digest` CLI."""
from __future__ import annotations

import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

TESTS_DIR = Path(__file__).resolve().parent
SKILL_DIR = TESTS_DIR.parent
sys.path.insert(0, str(SKILL_DIR))
sys.path.insert(0, str(TESTS_DIR))

import digest  # noqa: E402
from common import SERVICE, USAGE, Failure  # noqa: E402
from fake_backend import FakeBackend  # noqa: E402

SCRIPT = SKILL_DIR / "telemetry"
TOKEN = "s3cr3t-Token-digest-99"


def _group(
    build: str,
    tier: str,
    *,
    sessions: int = 20,
    startups: int = 18,
    boot_p50: float | None = 3500.0,
    boot_p95: float | None = 5200.0,
    frame_p95: float | None = 22.0,
    freeze_rate: float | None = 0.02,
    peak_heap: float | None = 130.0,
    heap_growth: float | None = 0.3,
    error_rate: float | None = 0.01,
    gpus: list[str] | None = None,
) -> dict:
    return {
        "buildVersion": build,
        "deviceTier": tier,
        "sessionCount": sessions,
        "startupCount": startups,
        "bootP50Ms": boot_p50,
        "bootP95Ms": boot_p95,
        "frameP95Ms": frame_p95,
        "freezeRate": freeze_rate,
        "peakHeapMb": peak_heap,
        "heapGrowthMbPerMin": heap_growth,
        "errorRate": error_rate,
        "sampleGpuModels": list(gpus if gpus is not None else ["Adreno (TM) 610"]),
    }


def _sample_payload() -> dict:
    return {
        "generatedUtc": "2026-12-25T10:00:00Z",
        "sinceHours": 24,
        "builds": ["1.1.0", "1.2.0", "1.3.0"],
        "groups": [
            _group("1.1.0", "low-mobile", boot_p95=5000.0, frame_p95=20.0),
            _group("1.2.0", "low-mobile", sessions=25, startups=22, boot_p50=3600.0, boot_p95=5500.0, frame_p95=24.0,
                   freeze_rate=0.02, peak_heap=135.0, heap_growth=0.4, error_rate=0.01, gpus=["Adreno (TM) 610"]),
            _group("1.3.0", "low-mobile", sessions=18, startups=16, boot_p50=4100.0, boot_p95=6800.0, frame_p95=29.5,
                   freeze_rate=0.09, peak_heap=152.0, heap_growth=1.6, error_rate=0.08, gpus=["Adreno (TM) 610", "Mali-G57"]),
            _group("1.2.0", "mid-mobile", sessions=30, startups=28, boot_p50=2800.0, boot_p95=4100.0, frame_p95=18.0,
                   freeze_rate=0.01, peak_heap=120.0, heap_growth=0.2, error_rate=0.01, gpus=["Mali-G68"]),
            _group("1.3.0", "mid-mobile", sessions=32, startups=29, boot_p50=2850.0, boot_p95=4380.0, frame_p95=18.4,
                   freeze_rate=0.01, peak_heap=122.0, heap_growth=0.25, error_rate=0.01, gpus=["Mali-G68"]),
            _group("1.2.0", "desktop", sessions=40, startups=38, boot_p50=1500.0, boot_p95=2100.0, frame_p95=12.0,
                   freeze_rate=0.0, peak_heap=110.0, heap_growth=-0.1, error_rate=0.0, gpus=["RTX 4070"]),
            _group("1.3.0", "desktop", sessions=42, startups=40, boot_p50=1490.0, boot_p95=2120.0, frame_p95=12.1,
                   freeze_rate=0.0, peak_heap=111.0, heap_growth=-0.05, error_rate=0.0, gpus=["RTX 4070"]),
        ],
    }


class DigestLogicTests(unittest.TestCase):
    def test_auto_selects_two_most_recent_builds_and_ranks_worst_offenders(self):
        doc = digest.compute_digest(_sample_payload())
        self.assertEqual(doc["schemaVersion"], 1)
        self.assertEqual(doc["baselineBuild"], "1.2.0")
        self.assertEqual(doc["candidateBuild"], "1.3.0")
        self.assertEqual(doc["verdict"], "FAIL")

        # low-mobile FAIL > mid-mobile WARN (bootP95 +6.83%) > desktop PASS
        tiers = [(c["deviceTier"], c["verdict"]) for c in doc["cohorts"]]
        self.assertEqual(tiers, [("low-mobile", "FAIL"), ("mid-mobile", "WARN"), ("desktop", "PASS")])

        offenders = doc["worstOffenders"]
        self.assertEqual([o["deviceTier"] for o in offenders], ["low-mobile", "mid-mobile"])
        self.assertEqual(offenders[0]["sessionCount"], 18)
        self.assertEqual(offenders[0]["startupCount"], 16)
        self.assertEqual(offenders[0]["sampleGpuModels"], ["Adreno (TM) 610", "Mali-G57"])
        self.assertIn("frameP95Ms", offenders[0]["regressedMetrics"])
        self.assertIn("bootP95Ms", offenders[0]["regressedMetrics"])
        self.assertIn("freezeRate", offenders[0]["regressedMetrics"])
        self.assertIn("errorRate", offenders[0]["regressedMetrics"])

    def test_null_metrics_marked_no_data_without_fabricating_zeros(self):
        payload = {
            "generatedUtc": "2026-12-25T10:00:00Z",
            "sinceHours": 12,
            "builds": ["1.0.0", "1.1.0"],
            "groups": [
                _group("1.0.0", "desktop", boot_p50=None, boot_p95=None, frame_p95=16.0),
                _group("1.1.0", "desktop", boot_p50=1400.0, boot_p95=None, frame_p95=16.2),
            ],
        }
        doc = digest.compute_digest(payload)
        self.assertEqual(doc["verdict"], "PASS")
        deltas = doc["cohorts"][0]["deltas"]
        self.assertEqual(deltas["bootP50Ms"]["status"], "NO_DATA")
        self.assertIsNone(deltas["bootP50Ms"]["deltaAbs"])
        self.assertEqual(deltas["bootP95Ms"]["status"], "NO_DATA")
        self.assertEqual(deltas["frameP95Ms"]["status"], "PASS")
        # Strict JSON serialization succeeds (no NaN/Inf)
        parsed = json.loads(digest.render_json(doc))
        self.assertEqual(parsed["verdict"], "PASS")

    def test_explicit_baseline_and_candidate_builds(self):
        doc = digest.compute_digest(_sample_payload(), baseline_build="1.1.0", candidate_build="1.2.0")
        self.assertEqual(doc["baselineBuild"], "1.1.0")
        self.assertEqual(doc["candidateBuild"], "1.2.0")
        self.assertEqual([c["deviceTier"] for c in doc["cohorts"]], ["low-mobile"])

    def test_fail_fast_on_fewer_than_two_builds_or_mismatched_flags(self):
        single = {
            "generatedUtc": "2026-12-25T10:00:00Z",
            "sinceHours": 24,
            "builds": ["1.3.0"],
            "groups": [_group("1.3.0", "low-mobile")],
        }
        with self.assertRaises(Failure) as ctx:
            digest.compute_digest(single)
        self.assertEqual(ctx.exception.code, SERVICE)

        with self.assertRaises(Failure) as ctx2:
            digest.compute_digest(_sample_payload(), baseline_build="1.2.0")
        self.assertEqual(ctx2.exception.code, USAGE)

        with self.assertRaises(Failure) as ctx3:
            digest.compute_digest(_sample_payload(), baseline_build="1.2.0", candidate_build="9.9.9")
        self.assertEqual(ctx3.exception.code, SERVICE)

    def test_fail_fast_on_malformed_or_missing_cohort_fields(self):
        bad_missing_metric = _sample_payload()
        del bad_missing_metric["groups"][0]["frameP95Ms"]
        with self.assertRaises(Failure):
            digest.compute_digest(bad_missing_metric)

        bad_nan = _sample_payload()
        bad_nan["groups"][0]["bootP95Ms"] = float("nan")
        with self.assertRaises(Failure):
            digest.compute_digest(bad_nan)

        bad_tier = _sample_payload()
        bad_tier["groups"][0]["deviceTier"] = "smart-fridge"
        with self.assertRaises(Failure):
            digest.compute_digest(bad_tier)

        bad_count = _sample_payload()
        bad_count["groups"][0]["sessionCount"] = -1
        with self.assertRaises(Failure):
            digest.compute_digest(bad_count)

        no_overlap = {
            "generatedUtc": "2026-12-25T10:00:00Z",
            "sinceHours": 24,
            "builds": ["1.0.0", "1.1.0"],
            "groups": [_group("1.0.0", "low-mobile"), _group("1.1.0", "desktop")],
        }
        with self.assertRaises(Failure):
            digest.compute_digest(no_overlap)


class DigestCliTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.temp = Path(temp.name)
        self.backend = FakeBackend(TOKEN)
        self.addCleanup(self.backend.close)
        self.env_file = self.temp / "deploy.env"
        self.env_file.write_text(f"CONSOLE_TOKEN={TOKEN}\n", encoding="utf-8")
        self.backend.cohorts = _sample_payload()

    def _run(self, *args: str) -> subprocess.CompletedProcess:
        env = {"PATH": os.environ["PATH"], "HOME": str(self.temp)}
        res = subprocess.run(
            [str(SCRIPT), *args, "--url", self.backend.url, "--env-file", str(self.env_file)],
            capture_output=True, text=True, timeout=30, env=env,
        )
        self.assertNotIn(TOKEN, res.stdout + res.stderr)
        self.assertNotIn("Traceback", res.stderr)
        return res

    def test_cli_digest_markdown_and_json_out(self):
        out_json = self.temp / "perf-digest.json"
        res = self._run("digest", "--since-hours", "24", "--json-out", str(out_json))
        self.assertEqual(res.returncode, 0, res.stderr)
        self.assertIn("# Production Telemetry Digest: FAIL", res.stdout)
        self.assertIn("## Worst Offenders", res.stdout)
        self.assertIn("`low-mobile` **FAIL**", res.stdout)
        self.assertTrue(out_json.exists())
        data = json.loads(out_json.read_text(encoding="utf-8"))
        self.assertEqual(data["baselineBuild"], "1.2.0")
        self.assertEqual(data["candidateBuild"], "1.3.0")
        self.assertIn("/api/client-telemetry/cohorts?sinceHours=24&limit=100", self.backend.requests[-1])

    def test_cli_digest_json_stdout_and_tier_filter(self):
        res = self._run("digest", "--baseline-build", "1.2.0", "--candidate-build", "1.3.0", "--tier", "low-mobile", "--json")
        self.assertEqual(res.returncode, 0, res.stderr)
        data = json.loads(res.stdout)
        self.assertEqual([c["deviceTier"] for c in data["cohorts"]], ["low-mobile"])
        self.assertIn("builds=1.2.0%2C1.3.0", self.backend.requests[-1])
        self.assertIn("tier=low-mobile", self.backend.requests[-1])

    def test_cli_digest_fails_fast_when_only_one_build(self):
        self.backend.cohorts = {
            "generatedUtc": "2026-12-25T10:00:00Z",
            "sinceHours": 24,
            "builds": ["1.3.0"],
            "groups": [_group("1.3.0", "low-mobile")],
        }
        res = self._run("digest")
        self.assertEqual(res.returncode, SERVICE)
        self.assertIn("at least 2 required", res.stderr)


if __name__ == "__main__":
    unittest.main()
