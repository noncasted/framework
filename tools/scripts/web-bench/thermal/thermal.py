#!/usr/bin/env python3
"""The heat of a phone or a tablet of devices.json: read it, decide whether a measure on it is fair, let it cool.

A hot device throttles its chip: after an hour of runs the same build gives a lower fps, and an A/B taken across that
drift compares the heat, not the builds. Every measure on a device starts cold (`check` exit 0, else `cooldown`) and
records the temperature at its start and its end.

Usage: thermal.py --device <name> <command> ...
  read                       one sample as JSON (see readings.py for the fields)
  check                      the sample with "cold": true|false and "reasons"; exit 0 cold, 3 hot
  watch [--interval S] [--seconds N] [--log FILE]
                             a sample with its verdict every S seconds (30) for N seconds (until stopped), JSON lines
                             on stdout and appended to FILE: run it in the background next to a long series
  cooldown [--interval S] [--timeout S]
                             cold: prints the sample, exit 0, touches nothing. Hot: stops the game (every page of
                             Chrome / Safari to about:blank), darkens the device (Android: screen off without a lock
                             code, else brightness 1 if adb may write settings; iOS: nothing more), samples every S seconds (30) to stderr until
                             cold, gives the screen back and prints the cold sample (exit 0); not cold in --timeout
                             seconds (1800): exit 1 with the last sample and the reasons. Charging heats the battery:
                             a device that stays hot on the cable is named in the reasons.

Cold is below the limits of the device: "thermal": {"battery": 35, "skin": 37} of its entry in devices.json; defaults
android battery 36 / skin 38, ios battery 35 (C). Hot as well: an Android thermal status above 0 (the system throttles),
an iOS charge limit above 0 (iOS slows the charge of a hot battery).
Environment: DEVICE_LAB_DEVICES, DEVICE_LAB_HOME (see ios/devicelab.py).
Exit codes: 0 cold, 3 hot (check), 1 not cold in time (cooldown) or a device error, 2 configuration.
Example:
  thermal.py --device ipad7 check || thermal.py --device ipad7 cooldown --timeout 1200
  thermal.py --device android-mali watch --interval 20 --log /tmp/bench/thermal.jsonl &
"""
import argparse
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import readings  # noqa: E402
from readings import ThermalError  # noqa: E402
import devicelab  # noqa: E402


def judged(device):
    sample = readings.read(device)
    reasons = readings.verdict(sample, readings.limits(device))
    if reasons and sample.get('charging'):
        reasons.append('charging (the cable heats the battery)')
    return {**sample, 'cold': not reasons, 'reasons': reasons}


def emit(sample, log_file=None):
    line = json.dumps(sample, ensure_ascii=False)
    print(line, flush=True)
    if log_file:
        with open(log_file, 'a') as f:
            f.write(line + '\n')


def log(message):
    print(f'thermal: {message}', file=sys.stderr, flush=True)


def watch(device, interval, seconds, log_file):
    end = time.monotonic() + seconds if seconds else None
    while True:
        emit(judged(device), log_file)
        if end is not None and time.monotonic() + interval > end:
            return 0
        time.sleep(interval)


def cooldown(device, interval, timeout):
    sample = judged(device)
    if sample['cold']:
        emit(sample)
        return 0
    log(f'{device["name"]} is hot: {"; ".join(sample["reasons"])}')
    started = time.monotonic()
    give_back = readings.rest(device, log)
    try:
        while not sample['cold'] and time.monotonic() - started < timeout:
            time.sleep(interval)
            sample = judged(device)
            minutes = (time.monotonic() - started) / 60
            log(f'{minutes:4.1f} min  battery {sample["battery"]:.1f}'
                + (f'  skin {sample["skin"]:.1f}' if sample.get('skin') is not None else '')
                + ('  cold' if sample['cold'] else f'  ({"; ".join(sample["reasons"])})'))
    finally:
        give_back()
    emit(sample)
    if not sample['cold']:
        log(f'not cold in {timeout:.0f} s: {"; ".join(sample["reasons"])}')
        return 1
    log(f'cold after {(time.monotonic() - started) / 60:.1f} min')
    return 0


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--device', required=True, help='a device name of devices.json (android or ios)')
    sub = parser.add_subparsers(dest='command', required=True)
    sub.add_parser('read')
    sub.add_parser('check')
    p = sub.add_parser('watch')
    p.add_argument('--interval', type=float, default=30)
    p.add_argument('--seconds', type=float)
    p.add_argument('--log')
    p = sub.add_parser('cooldown')
    p.add_argument('--interval', type=float, default=30)
    p.add_argument('--timeout', type=float, default=1800)
    args = parser.parse_args(argv)
    device = readings.device_entry(args.device)
    readings.limits(device)
    if args.command == 'read':
        emit(readings.read(device))
        return 0
    if args.command == 'check':
        sample = judged(device)
        emit(sample)
        return 0 if sample['cold'] else 3
    if args.command == 'watch':
        return watch(device, args.interval, args.seconds, args.log)
    return cooldown(device, args.interval, args.timeout)


if __name__ == '__main__':
    try:
        sys.exit(main(sys.argv[1:]))
    except (ThermalError, devicelab.ConfigError) as e:
        print(f'thermal: {e}', file=sys.stderr)
        sys.exit(2 if isinstance(e, devicelab.ConfigError) else 1)
    except KeyboardInterrupt:
        sys.exit(130)
