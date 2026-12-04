"""The thermal state of a device of devices.json and the actions that let it cool: Android over adb, iOS over pymobiledevice3.

A sample is a dict: time (UTC), device, kind, battery (C), charging, and per kind
  android: status (the thermal status of Android, 0 none .. 6 shutdown), skin, cpu, gpu (C, HAL temperatures; null when
           the HAL has no sensor of that type), throttling (names of the CPU / GPU cooling devices above 0)
  ios:     chargeLimit (AppleChargeRateLimitIndex: iOS slows the charge of a hot battery, 0 = no limit)
iOS gives no CPU temperature and no thermal state over USB: the battery is the measure, its heat lags the chip by minutes.
"""
import json
import os
import re
import socket
import subprocess
import sys
import time
import types

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'ios'))
sys.path.insert(0, os.path.join(HERE, '..', 'android'))
import devicelab  # noqa: E402

# Cold means below these, Celsius; a device overrides them with "thermal": {"battery": 35, "skin": 37} in devices.json.
DEFAULT_LIMITS = {'android': {'battery': 36.0, 'skin': 38.0}, 'ios': {'battery': 35.0}}
# CoolingDevice types of the Android HAL that slow the chip: 2 CPU, 3 GPU.
CHIP_COOLING_TYPES = (2, 3)


class ThermalError(Exception):
    pass


def device_entry(name):
    found = [d for d in devicelab.load_devices() if d.get('name') == name]
    if not found:
        raise devicelab.ConfigError(f'no device {name!r} in {devicelab.devices_file()}')
    device = found[0]
    if device.get('kind') not in DEFAULT_LIMITS:
        raise devicelab.ConfigError(f'device {name!r}: kind {device.get("kind")!r} has no thermal reading (android, ios)')
    return device


def limits(device):
    own = device.get('thermal', {})
    defaults = DEFAULT_LIMITS[device['kind']]
    unknown = set(own) - set(defaults)
    if unknown:
        raise devicelab.ConfigError(f'device {device["name"]!r}: unknown "thermal" keys {sorted(unknown)} (known: {sorted(defaults)})')
    return {**defaults, **{k: float(v) for k, v in own.items()}}


def verdict(sample, device_limits):
    """The reasons the device is not cold; empty = cold."""
    reasons = []
    if sample.get('status'):
        reasons.append(f'android thermal status {sample["status"]}')
    for key, limit in device_limits.items():
        if sample.get(key) is not None and sample[key] >= limit:
            reasons.append(f'{key} {sample[key]:.1f} >= {limit:.1f}')
    if sample.get('chargeLimit'):
        reasons.append(f'iOS limits the charge (index {sample["chargeLimit"]})')
    return reasons


# --- Android --------------------------------------------------------------------------------------------------------

def parse_android(thermalservice, battery):
    status = re.search(r'^Thermal Status: (\d+)', thermalservice, re.M)
    if not status:
        raise ThermalError('dumpsys thermalservice has no "Thermal Status" (Android 10+ is needed)')
    current = thermalservice.split('Current temperatures from HAL:', 1)
    if len(current) != 2:
        raise ThermalError('dumpsys thermalservice has no "Current temperatures from HAL" (thermal HAL 2.0 is needed)')
    section = current[1].split('Current cooling devices from HAL:', 1)
    temps = {name.upper(): float(value) for value, name in
             re.findall(r'Temperature\{mValue=([-\d.]+), mType=-?\d+, mName=([^,]+),', section[0])}
    throttling = [f'{name}={value}' for value, kind, name in
                  re.findall(r'CoolingDevice\{mValue=(\d+), mType=(\d+), mName=([^}]+)\}', section[1] if len(section) == 2 else '')
                  if int(kind) in CHIP_COOLING_TYPES and int(value) > 0]
    level = re.search(r'^\s*temperature: (\d+)', battery, re.M)
    if not level:
        raise ThermalError('dumpsys battery has no "temperature"')
    powered = re.findall(r'^\s*(?:AC|USB|Wireless) powered: (true|false)', battery, re.M)
    return {'status': int(status.group(1)), 'battery': int(level.group(1)) / 10, 'skin': temps.get('SKIN'),
            'cpu': temps.get('CPU'), 'gpu': temps.get('GPU'), 'throttling': throttling, 'charging': 'true' in powered}


def _adbctl(device):
    import adbctl
    serial, port = adbctl.resolve(types.SimpleNamespace(device=device['name'], serial=None, port=None))
    return adbctl, serial, port


def read_android(device):
    adbctl, serial, _ = _adbctl(device)
    return parse_android(adbctl.adb(serial, 'shell', 'dumpsys', 'thermalservice'),
                         adbctl.adb(serial, 'shell', 'dumpsys', 'battery'))


def has_lock_code(verify_output):
    """`locksettings verify` without a credential: succeeds without a code, throws "can't be null or empty" with one."""
    if 'verified successfully' in verify_output:
        return False
    if "Credential can't be null or empty" in verify_output or "didn't match" in verify_output:
        return True
    raise ThermalError(f'unexpected answer of locksettings verify: {verify_output.strip()[:200]}')


def blank_android_page(adbctl, page):
    """Page.navigate of the page to about:blank; False when it does not answer in 5 s - Chrome freezes background tabs, and
    adbctl.call would end the process on that."""
    ws = adbctl.WebSocket(page['webSocketDebuggerUrl'].replace('localhost', '127.0.0.1'), timeout=5)
    ws.send(json.dumps({'id': 1, 'method': 'Page.navigate', 'params': {'url': 'about:blank'}}))
    try:
        while json.loads(ws.receive()).get('id') != 1:
            pass
    except socket.timeout:
        return False
    finally:
        ws.sock.close()
    return True


def rest_android(device, log):
    """Stops the pages of Chrome (about:blank) and darkens the phone; returns the function that gives the screen back.
    Without a lock code the screen goes off; with one it only dims, an off screen would lock the phone for the agent."""
    adbctl, serial, port = _adbctl(device)
    if adbctl.SOCKET in adbctl.adb(serial, 'shell', 'cat', '/proc/net/unix', check=False):
        adbctl.forward(serial, port)
        for page in adbctl.pages(port):
            if page['url'] != 'about:blank' and 'webSocketDebuggerUrl' in page:
                answered = blank_android_page(adbctl, page)
                log(f'chrome page {page["url"][:120]} -> ' + ('about:blank' if answered else
                    'no answer in 5 s: a tab Chrome froze in the background, it costs nothing, left as it is'))
    if not has_lock_code(adbctl.adb(serial, 'shell', 'locksettings verify 2>&1', check=False)):
        adbctl.adb(serial, 'shell', 'input', 'keyevent', 'KEYCODE_SLEEP')
        log('screen off')

        def wake():
            adbctl.adb(serial, 'shell', 'input', 'keyevent', 'KEYCODE_WAKEUP')
            adbctl.adb(serial, 'shell', 'wm', 'dismiss-keyguard')
        return wake
    mode = adbctl.adb(serial, 'shell', 'settings', 'get', 'system', 'screen_brightness_mode').strip()
    level = adbctl.adb(serial, 'shell', 'settings', 'get', 'system', 'screen_brightness').strip()
    refused = adbctl.adb(serial, 'shell', 'settings put system screen_brightness_mode 0 2>&1', check=False)
    if 'WRITE_SETTINGS' in refused:
        log('the phone has a lock code and refuses the brightness to adb (Xiaomi: Developer options > "USB debugging '
            '(Security settings)" off): the screen stays as it is, only the game is stopped')
        return lambda: None
    adbctl.adb(serial, 'shell', 'settings', 'put', 'system', 'screen_brightness', '1')
    log(f'the phone has a lock code: screen dimmed instead of off (brightness {level}, mode {mode} restored after)')

    def restore():
        adbctl.adb(serial, 'shell', 'settings', 'put', 'system', 'screen_brightness', level)
        adbctl.adb(serial, 'shell', 'settings', 'put', 'system', 'screen_brightness_mode', mode)
    return restore


# --- iOS ------------------------------------------------------------------------------------------------------------

def parse_ios(battery):
    if 'Temperature' not in battery:
        raise ThermalError('the battery diagnostics of the device have no "Temperature"')
    return {'battery': battery['Temperature'] / 100, 'charging': bool(battery.get('IsCharging')),
            'chargeLimit': int(battery.get('AppleChargeRateLimitIndex', 0))}


def read_ios(device):
    pmd = str(devicelab.require_pmd())
    result = subprocess.run([pmd, 'diagnostics', 'battery', 'single', '--udid', device['udid']],
                            capture_output=True, text=True, timeout=60)
    if result.returncode != 0:
        raise ThermalError(f'pymobiledevice3 diagnostics battery failed ({result.returncode}): {result.stderr.strip()[-300:]}')
    return parse_ios(json.loads(result.stdout))


def rest_ios(device, log):
    """Sends every page of Safari to about:blank through the proxy (started if needed); the screen stays on: USB cannot
    lock an iPhone, and a blank page costs next to nothing."""
    ctl = [str(devicelab.pmd_python()), os.path.join(HERE, '..', 'ios', 'iosctl.py'), '--device', device['name']]
    status = subprocess.run(ctl + ['proxy', 'status'], capture_output=True, text=True)
    if status.returncode == 3:
        subprocess.run(ctl + ['proxy', 'start'], capture_output=True, text=True, check=True)
        time.sleep(2)
    # The proxy lists the frames of a page (ads, captchas) as pages of their own: they go with their page, so the list
    # is read again after each navigation.
    for _ in range(20):
        listed = subprocess.run(ctl + ['list'], capture_output=True, text=True, check=True).stdout.splitlines()
        busy = [line for line in listed if line.split()[-1] != 'about:blank']
        if not busy:
            return lambda: None
        index = busy[0].split()[0]
        subprocess.run(ctl + ['--page', index, 'open', 'about:blank'], capture_output=True, text=True, check=True)
        log(f'safari page {busy[0].split()[-1][:120]} -> about:blank')
        time.sleep(2)
    raise ThermalError(f'safari pages still open after 20 navigations to about:blank: {busy}')


def read(device):
    values = read_android(device) if device['kind'] == 'android' else read_ios(device)
    return {'time': time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()), 'device': device['name'],
            'kind': device['kind'], **values}


def rest(device, log):
    return rest_android(device, log) if device['kind'] == 'android' else rest_ios(device, log)
