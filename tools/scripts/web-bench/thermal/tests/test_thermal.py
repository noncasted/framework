# Tests of thermal.py: python3 -m unittest discover -s tools/scripts/web-bench/thermal/tests
#
# fixtures/ are real outputs of 2026-12-04: android-*.txt of a Redmi 12 (23053RN02Y, Android 13) warm after a run on
# the cable, ios-battery.json of an iPad 7 (iOS 18) hot after a run (the keys of `diagnostics battery single` it reads).
import contextlib
import io
import json
import os
import sys
import types
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))
import readings  # noqa: E402
import thermal  # noqa: E402
import devicelab  # noqa: E402


def fixture(name):
    with open(os.path.join(HERE, 'fixtures', name)) as f:
        return f.read()


ANDROID = {'name': 'phone', 'kind': 'android'}
IOS = {'name': 'tablet', 'kind': 'ios'}


class ParseAndroid(unittest.TestCase):
    def test_reads_current_hal_temperatures_battery_and_chip_cooling(self):
        sample = readings.parse_android(fixture('android-thermalservice.txt'), fixture('android-battery.txt'))
        self.assertEqual(sample['status'], 0)
        self.assertEqual(sample['battery'], 41.8)
        # The current section, not the cached one above it (CPU 64.2 there).
        self.assertEqual(sample['cpu'], 56.7)
        self.assertEqual(sample['skin'], 45.0)
        self.assertEqual(sample['throttling'], ['cpu_adaptive_0=1'])
        self.assertTrue(sample['charging'])

    def test_thermal_status_above_zero_is_hot(self):
        service = fixture('android-thermalservice.txt').replace('Thermal Status: 0', 'Thermal Status: 2')
        sample = readings.parse_android(service, fixture('android-battery.txt'))
        self.assertIn('android thermal status 2', readings.verdict(sample, {'battery': 99, 'skin': 99}))

    def test_without_hal_section_fails(self):
        service = fixture('android-thermalservice.txt').split('Current temperatures from HAL:')[0]
        with self.assertRaises(readings.ThermalError):
            readings.parse_android(service, fixture('android-battery.txt'))

    def test_lock_code(self):
        self.assertTrue(readings.has_lock_code("java.lang.IllegalArgumentException: Credential can't be null or empty"))
        self.assertFalse(readings.has_lock_code('Lock credential verified successfully'))
        with self.assertRaises(readings.ThermalError):
            readings.has_lock_code('something else')


class ParseIos(unittest.TestCase):
    def test_battery_temperature_in_hundredths_and_charge_limit(self):
        sample = readings.parse_ios(json.loads(fixture('ios-battery.json')))
        self.assertEqual(sample, {'battery': 45.7, 'charging': False, 'chargeLimit': 2})
        reasons = readings.verdict(sample, readings.limits(IOS))
        self.assertEqual(reasons, ['battery 45.7 >= 35.0', 'iOS limits the charge (index 2)'])


class Limits(unittest.TestCase):
    def test_defaults_and_override(self):
        self.assertEqual(readings.limits(ANDROID), {'battery': 36.0, 'skin': 38.0})
        self.assertEqual(readings.limits(dict(ANDROID, thermal={'skin': 40})), {'battery': 36.0, 'skin': 40.0})

    def test_unknown_key_fails(self):
        with self.assertRaises(devicelab.ConfigError):
            readings.limits(dict(IOS, thermal={'skin': 40}))

    def test_cold_below_limits(self):
        cold = {'status': 0, 'battery': 33.0, 'skin': 35.0, 'cpu': 70.0}
        self.assertEqual(readings.verdict(cold, readings.limits(ANDROID)), [])


class Cooldown(unittest.TestCase):
    """cooldown with the device replaced by a list of samples."""

    def run_cooldown(self, batteries, timeout=3600, settle=0):
        """Samples every 30 s of a fake clock; after the list the last value repeats."""
        clock = [0.0]
        calls = []

        def read(device):
            index = min(int(clock[0] // 30), len(batteries) - 1)
            return {'battery': batteries[index], 'charging': False, 'chargeLimit': 0}

        def rest(device, log):
            calls.append('rest')
            return lambda: calls.append('give back')

        def sleep(seconds):
            clock[0] += seconds
        fake_time = types.SimpleNamespace(sleep=sleep, monotonic=lambda: clock[0])
        originals = readings.read, readings.rest, thermal.time
        readings.read, readings.rest, thermal.time = read, rest, fake_time
        out, err = io.StringIO(), io.StringIO()
        try:
            with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
                code = thermal.cooldown(IOS, interval=30, timeout=timeout, settle=settle)
        finally:
            readings.read, readings.rest, thermal.time = originals
        return code, calls, json.loads(out.getvalue().splitlines()[-1]), err.getvalue()

    def test_cold_device_is_not_touched(self):
        code, calls, last, _ = self.run_cooldown([30.0])
        self.assertEqual((code, calls, last['cold']), (0, [], True))

    def test_hot_device_rests_until_cold_and_gets_its_screen_back(self):
        code, calls, last, err = self.run_cooldown([36.0, 35.5, 34.5])
        self.assertEqual((code, calls), (0, ['rest', 'give back']))
        self.assertEqual(last['battery'], 34.5)
        self.assertIn('cold after', err)

    def test_cold_must_hold_for_the_settle_time(self):
        # settle 60 s at 30 s = the first cold sample and 2 more; the rebound at 36.0 starts the count again.
        code, calls, last, _ = self.run_cooldown([35.5, 34.9, 35.2, 34.9, 34.8, 34.7, 99.0], settle=60)
        self.assertEqual((code, last['battery']), (0, 34.7))

    def test_a_reading_falling_fast_is_warned_about(self):
        _, _, _, err = self.run_cooldown([39.6, 34.3], settle=0)
        self.assertIn('faster than a device cools in air', err)
        _, _, _, err = self.run_cooldown([40.0, 39.8, 34.9], settle=0)
        self.assertIn('faster than a device cools in air', err)

    def test_a_cold_source_makes_the_settle_20_minutes(self):
        # 1200 s at 30 s = the first cold sample and 40 more; 30 are not enough.
        code, _, _, _ = self.run_cooldown([39.6, 34.3, 34.0], settle=0, timeout=30 * 40)
        self.assertEqual(code, 1)
        code, _, last, _ = self.run_cooldown([39.6, 34.3, 34.0], settle=0, timeout=30 * 41)
        self.assertEqual((code, last['battery']), (0, 34.0))

    def test_slow_natural_cooling_is_not_warned_about(self):
        _, _, _, err = self.run_cooldown([36.0, 35.5, 35.0, 34.9], settle=0)
        self.assertNotIn('faster', err)

    def test_not_cold_in_time_exits_1_and_gives_the_screen_back(self):
        code, calls, last, err = self.run_cooldown([40.0], timeout=600)
        self.assertEqual((code, calls, last['cold']), (1, ['rest', 'give back'], False))
        self.assertIn('not cold for', err)


if __name__ == '__main__':
    unittest.main()
