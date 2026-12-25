---
name: device-lab
description: Measure and debug the WebGL client of a game outside the player's hands - the headless Chromium stand over CDP (a phone emulated, CPU throttled, the production host mapped to a local build, the meta cut), A/B series on a quiet machine, CPU profiles of the wasm with function names, GL call counts and the GL probe, and real devices over USB - iPhone / iPad Safari (ios_webkit_debug_proxy, Safari restart, screenshots, GL probes of uniforms, textures and buffers), Android Chrome over adb, local builds served to phones on the LAN with a remote log. Use when the user asks to run the stand, a headless run, a wasm profile, an A/B of two builds, to open or restart Safari on the iPhone or iPad, to test on a phone, Android, adb, a LAN build, a GL probe, whether a device is hot or must cool down, or why a build is slow or broken on a device. Also /device-lab and the Russian requests ("стенд", "прогон на стенде", "профиль wasm", "профиль с именами", "A/B сборок", "сравни сборки", "перезапусти Safari", "залип WebGL", "сборка в LAN", "на телефоне по сети", "GL-пробник", "пробник uniform", "скриншот с телефона", "нагрев телефона", "девайс горячий", "остуди девайс", "cooldown").
---

# Device Lab

The scripts are in `tools/scripts/web-bench/` of the framework; from the root of a game:

```
WB=tools/framework/tools/scripts/web-bench    # in the framework itself: WB=tools/scripts/web-bench
```

`ls $WB` empty or missing: the submodule of the game is older than web-bench - update it (`update-framework`) or point `WB` at a
checkout of the framework that has it (`WB=/projects/framework/tools/scripts/web-bench`).

Pick the section of the table by the need, read its file and run it. Every script has a header and `--help`: read it before the
first run of a script, the files below only choose and connect.

| Need | Section |
|------|---------|
| a measure or a bug reproduced in headless Chromium: CPU profile, GL calls per frame, a recorded frame, screenshots, a scenario over the JS API of the game, an A/B of builds | [stand.md](stand.md) |
| reading a `.cpuprofile`: self / inclusive top, callers, children, player-loop phases, profiles side by side, the cost per object count; the debug wasm with function names | [profile.md](profile.md) |
| iPhone / iPad Safari over USB: open a page, eval JS, restart a stuck Safari, screenshots, a production run, GL probes | [ios.md](ios.md) |
| a local build on a phone of the LAN with its console in a log file | [lan.md](lan.md) |
| Chrome on an Android phone over adb: open, eval, screenshot | [android.md](android.md) |
| the heat of a phone / tablet: is it cold enough to measure, let it cool, its temperature along a series | [Heat](#heat-of-a-device) below |
| automated A/B perf regression gate, size/CPU attribution, baseline checks, prod telemetry digest bridge | [Perf Gate](#perf-gate) below |

**The telemetry of a session is not here.** A production run on a device (`ios/run-res.sh`, a run the user starts) is read with the
`client-telemetry` skill: do not repeat its analysis. The stand and the LAN builds send no telemetry at all (below).

## Configuration

Values of the game: `.claude/device-lab.json` at the root of the game (no values of a game in the scripts or here):

```json
{
  "host": "game.example",              // production host of the page; the stand maps it to the local build
  "metaHost": "meta.game.example",     // the host the build really opens its meta / telemetry socket to; mapped to 127.0.0.1:1 (cut)
  "builds": {"web": "client/Build"},   // named builds for --build / --variant: folders from the root, each with index.html and Build/
  "autorunQuery": "?autorun=1",        // query that makes the game play itself (--autorun, run-res.sh, probe-run.py --autorun)
  "scenarioApi": "stress"              // window.<scenarioApi>.<method> called by the "call" steps of a stand scenario
}
```

`host` and `metaHost` are required, the rest only for the options that use them. `metaHost` must be where the build really goes:
check `summary.meta.sockets` of the first run of a build - a socket to `host` itself (a warning `WEBSOCKET TO THE PAGE HOST`)
means the build takes an empty or relative meta url and `metaHost` is not what it uses (the local server got it, nothing left
the machine, but the meta check saw nothing). The notes of the game (which build is fresh, its
rows file for `profile.py`) are in `.claude/project-skills.md` § device-lab.

Values of the machine: `~/.config/device-lab/devices.json` (`DEVICE_LAB_DEVICES` overrides), data in `~/.local/share/device-lab`
(`DEVICE_LAB_HOME`: `pmd/` venv of pymobiledevice3, `ddi/<version>/`, `certs/<host>/` of the stand, `run/` pid files and logs):

```json
{"devices": [
  {"name": "iphone11", "kind": "ios", "udid": "<udid>", "proxyPort": 9232, "ddi": "~/.local/share/device-lab/ddi/16.6"},
  {"name": "ipad7", "kind": "ios", "udid": "<udid>", "proxyPort": 9233, "ddiAutoMount": true, "tunnel": "userspace"},
  {"name": "android-mali", "kind": "android", "serial": null, "cdpPort": 9224}
]}
```

- ios: exactly one of `ddi` (a folder with `DeveloperDiskImage.dmg(.signature)`, iOS <= 16) and `ddiAutoMount` (iOS 17+);
  `tunnel: "userspace"` for the developer services of iOS 17+ without root. `ios/setup.sh` writes a template and validates it.
- android: `serial` null = the only connected device; `cdpPort` the local port of the adb forward (default 9222: give each
  device its own port).
- Ports are per device and per stand: two proxies, a stand and an adb forward can run at once only on different ports. Keep the
  devices off 9222-9229: a desktop Chrome with remote debugging (the CrazyGames preview of a game, another session) listens
  there. On 2026-12-04 Chrome held 9222 / 9223, the proxyPort of both iOS devices, and `iosctl.py` sent Safari commands to the
  tabs of the user; `iosctl.py` and `adbctl.py` now refuse a port another process holds.

## A build for the stand and the devices

The stand and `lan/` need a full build: `index.html` and its `Build/*.{loader.js,framework.js.br,wasm.br,data.br}`. An `index.html`
without `Build/` (an output folder Bee emptied, see `deploy-client`) fails the stand with a 404 and exit 1: that is right, take
another build.

- A fresh build without the editor and without an upload: the script of `deploy-client` from the root of the game,
  `KEEP_COPY=1 tools/framework/tools/scripts/deploy-client.sh <target> --no-deploy [--notest]` (in the background, minutes). It takes
  the batchmode slots `/tmp/claude-1000/unity-build.slot<i>.lock` of the machine (never a Unity of your own beside them),
  prints `Copies kept: <work>`; the build is `<work>/<target>/<output of the target>` and its Unity project
  `<work>/<target>/client` (the debug wasm of `profile/debug-wasm.sh`). Copy the build out (`cp -a --reflink=auto`),
  then delete `<work>`: each copy is a full tree. `--notest` is fine here, nothing is uploaded.
- An existing build of the game: `builds` of `.claude/device-lab.json` (the notes of `project-skills.md` say how fresh it is).
- Never build in the open editor of the user or in the working tree of another session.

## Rules

- **No stand session reaches the production telemetry.** The stand maps the meta host to `127.0.0.1:1`, every host but the page
  and the meta to `~NOTFOUND`, and stops with exit 3 the moment a request to the meta or another host gets an answer; `--prod` / `PROD=1` lifts that only when the user asked for production explicitly. Once
  the stand leaked sessions (Linux Chrome155, fake Chrome140 Android10) into the telemetry of a game. After a change of the stand
  run `--leak-test`: it must end with exit 3.
- **A quiet machine for every measure.** The 1-minute load average below 12 (`stand/quiet.sh`, built into `--quiet` and
  `batch.sh`): a load of 31 from builds of other sessions spoiled a whole A/B once. Below 12 is still noisy: identical builds gave
  ±30% (busy 2.5-4.8 ms/frame) on this machine. A difference under 30% needs `--max-load 6`-`8` and 3 runs per point, reported as
  the median and min-max. An A/B runs on one machine, interleaved before / after (`stand/batch.sh`).
- **One Chromium stand at a time** unless the user asked for parallel ones (then another `--port`): before a series
  `pgrep -fa remote-debugging-port` - wait for a stand of someone else to end, or name it in the report.
- **At 60 fps the frame time is the rAF interval**, not the work: compare busy ms/frame (`#busy` of `profile.py`), not frame time
  or fps.
- **Devices are noisy.** An iPhone after three runs in a row gave x2 CPU in every system, and one on the charger throttles: every
  measure on a device starts cold ([Heat](#heat-of-a-device)); compare builds on the stand, confirm on the device.
- **Stop servers by pid** (`ss -ltnp 'sport = :<port>'`), never `pkill -f <pattern>`: the pattern matches the own shell (exit 144).
  A port held by a process this session did not start belongs to someone else: take another port.
- **iPhone / iPad:** the screen unlocked (Auto-Lock: Never), Web Inspector on, nobody touches it during a series. A stuck WebGL
  (about 1 frame in 5 s on every page) is cured only by `ios/safari-restart.sh`; every series starts from a fresh Safari.
- **LAN:** only tcp 8770-8771 reach the machine from a phone (ufw); a local build sends no telemetry (the meta answers 403 to a LAN
  origin), its measure is the remote log.
- Outputs go to `/tmp/claude-1000/<topic>/...` or the scratchpad, never into the tree of the game.

## Heat of a device

A phone heats under a game and throttles its chip: the same build gives a lower fps after an hour of runs, and an A/B taken
across that drift measures the heat. `$WB/thermal/thermal.py --device <name>` reads it over USB (Android: `dumpsys
thermalservice` - the thermal status, skin, CPU, GPU, the CPU / GPU cooling devices - and the battery; iOS: only the battery
temperature and the charge limit of `pymobiledevice3 diagnostics battery`, no chip sensor over USB). Read its `--help`.

```
T() { python3 "$WB/thermal/thermal.py" --device <name> "$@"; }
T check                     # one JSON sample with "cold" and "reasons"; exit 0 cold, 3 hot
T cooldown [--timeout 1800] # hot: every page of Chrome / Safari to about:blank, the screen darkened where allowed, waits until cold; exit 1 if not
T watch --interval 30 --log <out>/thermal.jsonl   # in the background next to a series: a judged sample every 30 s
```

**The agent decides by itself, without asking the user:**
- Before every measure on a device (a run, each point of an A/B, each repeat): `T check`. Exit 3: `T cooldown`, then measure.
  `ios/run-res.sh` does both itself and writes `thermal start` / `thermal end` into `run.txt` (`--hot` only for a study of the heat).
- A series longer than ~10 minutes runs `T watch` in the background; a run during which a sample turned `"cold": false`, or
  whose `thermal end` is hot, is doubtful: say so in the report, and for an A/B cool down and repeat that point.
- Never measure on a cold source (a board from the freezer, an ice pack): the battery sensor sits at the case and reads
  cold in seconds while the chip is still warm, and a player's phone lies on nothing cold. A cold source speeds a cooldown up;
  take the device off it before the measure. `cooldown` calls a device cold only after `--settle` seconds (120) below the
  limits in a row; a reading falling faster than 2 C/min is a cold source, warned about, and the settle becomes 20 min.
- `cooldown` exit 1 (not cold in its timeout): the reasons name the cause - charging on the cable keeps the battery warm, a
  hot room keeps everything warm. Report it with the temperatures and measure only what does not need a cold device.
- A device is shared: before `cooldown` (it blanks the pages of every tab) look whether another session uses it
  (`ListAgents`, the pages of `iosctl.py list` / `adbctl.py list`); a page of another game or of a local server not started by
  this session is someone else's run - wait for it or ask, never blank it.
- The limits of cold are per device: `"thermal": {"battery": 35, "skin": 37}` of its entry in `devices.json` (defaults
  android 36 / 38, ios 35 C). Android in hot weather idles warmer: raise its limit there rather than wait forever.

Measured 2026-12-04: Redmi 12 after runs on the cable battery 41.8, skin 45, CPU 57 (status 0, `cpu_adaptive_0` already 1);
iPad 7 after runs battery 45.7 with the charge limited (index 2); a resting iPhone 11 on the cable 31.2. The Redmi has a lock code
(an off screen would lock it) and refuses the brightness to adb without "USB debugging (Security settings)": its `cooldown` only
stops the game. Its `cpu_adaptive_0` stays 1 at CPU 43 C too: a cooling device is information, the verdict ignores it. A
background tab Chrome froze does not answer CDP: `cooldown` leaves it after 5 s. A frozen board under the iPad at 39.6 C: 34.3
16 s later, 28.7 two minutes later (in air the same iPad lost 0.2 C/min on the cable); taken off, it rose from 28.2 to its resting
34.1 over 20 min. The iPhone under-read by 3 C the same way. From the board to rest 25 min, about what the air alone takes:
the board cools the sensor much more than the device.

## Perf Gate

`python3 "$WB/gate/perf_gate.py"` runs the closed-loop WebGL performance regression gate across four hard metrics: **Download KiB**, **Boot ms**, **Frame P95 ms**, and **Peak WASM Heap MiB** (full schema and default thresholds in `$WB/gate/README.md`).

```bash
PG() { python3 "$WB/gate/perf_gate.py" "$@"; }
PG snapshot --build <dir> [--from-summary summary.json | --from-suite-report suite-report.json] --out perf-snapshot.json [--append-history] [--project <root>]
PG compare  --base <build|snapshot.json> --head <build|snapshot.json> [--runs 3] [--strict] [--attribute] [--md-out report.md] [--json-out report.json]
PG check    --build <build|snapshot.json> [--baseline <snapshot.json>] [--update-baseline] [--strict] [--project <root>]
PG bridge   --digest perf-digest.json [--tier low-mobile|mid-mobile|high-mobile|desktop|unknown] [--all-tiers] [--out preset.json]
```

- **Exit codes:** `0` PASS (or WARN without `--strict`), `1` FAIL (or WARN with `--strict`), `2` config/schema/CLI error, `3` noisy host load, excessive run variance, or hot USB device (not a build regression; override only with `--allow-noisy`).
- **Attribution:** on `download_kib` or `frame_p95_ms` WARN/FAIL (or always with `--attribute`), `compare` and `check` automatically attribute download deltas to build files, WASM symbols, and `.data.br` entries (`diff_size.py`), and CPU deltas to `.cpuprofile` functions and Unity player-loop phases (`diff_cpu.py`).
- **Baselines and config:** saved baselines (`baseline.json` and append-only `history.jsonl`) live in `docs/perf/baselines/` of the consumer game repository by default, configurable via an optional `"perfGate"` block (`baselineDir`, `strict`, `maxHostLoad`, `maxIqrRatio`, `thresholds`) in `.claude/device-lab.json`.

## Report

In Russian: what ran (build, device or preset, CPU rate, steps), the numbers with their units and frames (ms/frame, GL calls per
frame, fps), the A/B as before / after / delta with the spread of the runs and the load of the machine, the files (absolute
paths: summary, profiles, screenshots), the temperatures at the start and the end of the device runs, the viewport of each (fullscreen or not, inner and
screen size: the bars of the browser change the numbers), and anything that makes a
number doubtful (load, heat, a failed step). Open screenshots
with `lightbox-show --from '<device, build, step>'`.

The WebGL problems already met and how they were found: `.claude/docs/WEBGL_TROUBLESHOOTING.md` of the framework.
