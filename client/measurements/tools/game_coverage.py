#!/usr/bin/env python3
"""Writes which wasm functions a WebGL build of a game calls while it plays: <out>/called.txt, as tools/coverage.py does
for the measured scenes.

The debug wasm of the Unity project that made the build (Library/Bee/artifacts/WebGL/build/debug_WebGL_wasm/build.wasm,
the code before the submodule stripping, with its name section) is instrumented by `wasm-split --instrument` of the
emscripten of that editor and put into a copy of the build (<out>/Coverage-WebGL) in place of its wasm; index.html of the
copy keeps the instance of the wasm for the profile. The copy runs on the headless stand of the game (web-bench
stand/run.mjs: the production host mapped to the copy, the meta cut) with its autorun query for --end seconds; a scenario
step writes the profile (export __write_profile) before the end, `wasm-split --print-profile` reads it back.

The project must be the one that built this exact build (a kept copy of deploy-client --no-deploy): another build of it
rewrote the debug wasm. A function the run does not list may still be called by another level, menu or device.

Usage: tools/game_coverage.py <game root> <build dir> <unity project> <out dir> [--end <s>] [--query <text>] [--gpu]
  e.g. tools/game_coverage.py /projects/pixel-swarm <work>/web/builds/website <work>/web/client /tmp/ps-coverage --end 420
"""
import argparse
import base64
import glob
import json
import os
import re
import shutil
import subprocess
import sys

FRAMEWORK = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))
STAND = os.path.join(FRAMEWORK, 'tools', 'scripts', 'web-bench', 'stand', 'run.mjs')

# The instance of the wasm, kept for the profile of wasm-split: emscripten does not expose its exports.
KEEP_INSTANCE = '''<script>{
    const keep = (result) => { window.__wasmInstance = result.instance ?? result; return result; };
    const streaming = WebAssembly.instantiateStreaming;
    WebAssembly.instantiateStreaming = (...args) => streaming.apply(WebAssembly, args).then(keep);
    const plain = WebAssembly.instantiate;
    WebAssembly.instantiate = (...args) => plain.apply(WebAssembly, args).then(keep);
}</script>'''

WRITE_PROFILE = '''(() => {
    const exports = window.__wasmInstance.exports;
    if (!exports.__write_profile)
        throw new Error('no __write_profile export: the wasm is not instrumented by wasm-split');
    const memory = Object.values(exports).find(value => value instanceof WebAssembly.Memory);
    const size = 1 << 22;
    const pointer = exports.malloc(size);
    const bytes = new Uint8Array(memory.buffer, pointer, exports.__write_profile(pointer, size));
    let text = '';
    for (let i = 0; i < bytes.length; i += 0x8000)
        text += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
    return 'profile:' + btoa(text);
})()'''


def main():
    parser = argparse.ArgumentParser(usage=__doc__)
    parser.add_argument('game')
    parser.add_argument('build')
    parser.add_argument('project')
    parser.add_argument('out')
    parser.add_argument('--end', type=int, default=300)
    parser.add_argument('--query', default='')
    parser.add_argument('--gpu', action='store_true')
    args = parser.parse_args()

    version = editor_version(args.project)
    binaryen = os.path.join(os.environ.get('UNITY_EDITORS', '/tools/unity'), version, 'Editor', 'Data', 'PlaybackEngines',
                            'WebGLSupport', 'BuildTools', 'Emscripten', 'binaryen', 'bin')
    wasm = os.path.join(args.project, 'Library', 'Bee', 'artifacts', 'WebGL', 'build', 'debug_WebGL_wasm', 'build.wasm')
    if not os.path.exists(wasm):
        sys.exit(f'no debug wasm in {args.project}')
    os.makedirs(args.out, exist_ok=True)
    copy = os.path.join(args.out, 'Coverage-WebGL')
    shutil.rmtree(copy, ignore_errors=True)
    subprocess.run(['cp', '-a', '--reflink=auto', args.build, copy], check=True)
    shipped = glob.glob(os.path.join(copy, 'Build', '*.wasm.br'))
    if len(shipped) != 1:
        sys.exit(f'expected one .wasm.br in {copy}/Build, found {shipped}')
    instrumented = os.path.join(args.out, 'coverage.wasm')
    subprocess.run([os.path.join(binaryen, 'wasm-split'), '--instrument', '--all-features', '-g', wasm, '-o', instrumented], check=True)
    with open(shipped[0], 'wb') as output:
        subprocess.run(['brotli', '-q', '5', '-c', instrumented], stdout=output, check=True)
    os.remove(instrumented)
    index = os.path.join(copy, 'index.html')
    with open(index) as file:
        html = file.read()
    if '<head>' not in html:
        sys.exit(f'no <head> in {index}')
    with open(index, 'w') as file:
        file.write(html.replace('<head>', '<head>' + KEEP_INSTANCE, 1))

    scenario = os.path.join(args.out, 'scenario.json')
    with open(scenario, 'w') as file:
        json.dump([{'at': args.end - 10, 'eval': WRITE_PROFILE}], file)
    stand = os.path.join(args.out, 'stand')
    shutil.rmtree(stand, ignore_errors=True)
    command = ['node', STAND, '--build', copy, '--autorun', '--device', 'desktop', '--scenario', scenario,
               '--shot', ','.join(str(s) for s in range(30, args.end, 60)), '--end', str(args.end), '--out', stand]
    if args.query:
        command += ['--query', args.query]
    if args.gpu:
        command.append('--gpu')
    with open(os.path.join(args.out, 'stand.log'), 'w') as log:
        run = subprocess.run(command, cwd=args.game, stdout=log, stderr=subprocess.STDOUT)
    summary = json.load(open(os.path.join(stand, 'summary.json')))
    values = [step.get('value') for step in summary.get('steps', []) if isinstance(step.get('value'), str)
              and step['value'].startswith('profile:')]
    if not values:
        sys.exit(f'no profile from the stand (exit {run.returncode}): {summary.get("error")}, see {stand}')
    profile = os.path.join(args.out, 'coverage.profile')
    with open(profile, 'wb') as file:
        file.write(base64.b64decode(values[0][len('profile:'):]))
    for step in summary['steps']:
        if isinstance(step.get('value'), str) and step['value'].startswith('profile:'):
            step['value'] = f'<profile, {len(values[0])} base64 chars>'
    with open(os.path.join(stand, 'summary.json'), 'w') as file:
        json.dump(summary, file, indent=1)

    printed = subprocess.run([os.path.join(binaryen, 'wasm-split'), '--print-profile=' + profile, '--all-features', '-u', wasm],
                             stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, check=True).stdout
    called = sorted({line[2:] for line in printed.splitlines() if line.startswith('+ ') and not line[2:].isdigit()})
    with open(os.path.join(args.out, 'called.txt'), 'w') as file:
        file.write('\n'.join(called) + '\n')
    shutil.rmtree(copy)
    print(f'{len(called)} called functions -> {args.out}/called.txt (stand exit {run.returncode}, '
          f'console {summary.get("console")}, warnings {summary.get("warnings")})')


def editor_version(project):
    with open(os.path.join(project, 'ProjectSettings', 'ProjectVersion.txt')) as file:
        match = re.search(r'm_EditorVersion: (\S+)', file.read())
    if not match:
        sys.exit(f'no editor version in {project}/ProjectSettings/ProjectVersion.txt')
    return match.group(1)


if __name__ == '__main__':
    main()
