#!/usr/bin/env python3
"""Builds and runs WebGL IL2CPP (Optimize Size) framework microbenchmarks on headless Chromium.

Wraps tools/measure.py (project assembly, Unity batchmode WebGL build, WASM/metadata/download sizes)
and tools/smoke.mjs (headless Chromium run with SwiftShader), parses [MICROBENCH_JSON] from the player
console, checks zero browser errors and identical grand checksum across runs, and prints a Markdown report.

Usage:
  client/measurements/tools/bench.py [--unity 7000.0.0b2] [--variant microbench] [--runs 2] [--skip-build] [--json-out <file>]
"""
import argparse
import json
import os
import statistics
import subprocess
import sys

TOOLS = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, TOOLS)
import measure  # noqa: E402

MARKER = '[MICROBENCH_JSON]'
DOWNLOADED = ('wasm', 'data', 'framework', 'loader', 'streaming')


def detect_unity7():
    root = os.environ.get('UNITY_EDITORS', '/tools/unity')
    if not os.path.isdir(root):
        sys.exit(f'No Unity editors directory at {root}')
    candidates = []
    for name in os.listdir(root):
        if name.startswith('7000.') and os.path.isfile(os.path.join(root, name, 'Editor', 'Unity')):
            candidates.append(name)
    if not candidates:
        sys.exit(f'No Unity 7000.* editor found under {root}')
    candidates.sort(key=measure.version_key)
    return candidates[-1]


def run_smoke_once(output_dir, screenshot_path):
    cmd = ['node', os.path.join(TOOLS, 'smoke.mjs'), output_dir, screenshot_path]
    proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, check=False)
    if proc.returncode != 0:
        raise RuntimeError(f'smoke.mjs exited {proc.returncode}:\n{proc.stderr.strip()}\n{proc.stdout.strip()}')
    result = json.loads(proc.stdout)
    if result.get('status') != 'ready':
        tail = '\n  '.join(result.get('console', [])[-10:])
        raise RuntimeError(f'smoke status={result.get("status")}: {result.get("line") or result.get("errors")}\n  {tail}')
    errors = result.get('errors') or []
    if errors:
        raise RuntimeError(f'browser reported {len(errors)} console/page error(s):\n  ' + '\n  '.join(errors))
    payload = extract_microbench_json(result)
    return result, payload


def extract_microbench_json(smoke_result):
    sources = [smoke_result.get('line') or ''] + list(smoke_result.get('console') or [])
    for text in sources:
        idx = text.find(MARKER)
        if idx >= 0:
            raw = text[idx + len(MARKER):].strip()
            return json.loads(raw)
    raise RuntimeError(f'{MARKER} not found in smoke output')


def summarize_sizes(build_dir, files):
    wasm = next((f for f in files if f['kind'] == 'wasm'), None)
    data = next((f for f in files if f['kind'] == 'data'), None)
    if wasm is None or data is None:
        raise RuntimeError('Missing wasm or data file in build output')

    metadata = next((entry for entry in data.get('contents', []) if entry['name'].endswith('global-metadata.dat')), None)
    metadata_gzip = 0
    if metadata is not None:
        data_raw = measure.decompress(os.path.join(build_dir, data['name']))
        for name_bytes, content in measure.data_entries(data_raw):
            if name_bytes.decode().endswith('global-metadata.dat'):
                metadata_gzip = measure.gzip_size(content)
                break

    dl_files = [f for f in files if f['kind'] in DOWNLOADED]
    return {
        'wasm': {
            'raw': wasm['raw'],
            'gzip': wasm['gzip'],
            'brotli': wasm['compressed'],
        },
        'data': {
            'raw': data['raw'],
            'gzip': data['gzip'],
            'brotli': data['compressed'],
        },
        'metadata': {
            'raw': metadata['raw'],
            'gzip': metadata_gzip,
            'brotli': metadata['compressed'],
        } if metadata else None,
        'total': {
            'raw': sum(f['raw'] for f in dl_files),
            'gzip': sum(f['gzip'] for f in dl_files),
            'brotli': sum(f['compressed'] for f in dl_files),
        },
    }


def fmt_kib(nbytes):
    return f'{nbytes / 1024.0:.2f}'


def fmt_time(ns):
    if ns >= 1000.0:
        return f'{ns / 1000.0:.2f} us/op'
    return f'{ns:.1f} ns/op'


def aggregate_runs(payloads):
    grand_checksums = [p['grandChecksum'] for p in payloads]
    if len(set(grand_checksums)) != 1:
        raise RuntimeError(f'Grand checksum mismatch across runs: {grand_checksums}')

    case_names = [c['name'] for c in payloads[0]['cases']]
    rows = []
    for idx, name in enumerate(case_names):
        samples = [p['cases'][idx] for p in payloads]
        checksums = [s['checksum'] for s in samples]
        if len(set(checksums)) != 1:
            raise RuntimeError(f'Case {name} checksum mismatch across runs: {checksums}')

        medians = [s['medianNs'] for s in samples]
        med = statistics.median(medians)
        variance_pct = ((max(medians) - min(medians)) / med * 100.0) if med > 0 and len(medians) > 1 else 0.0
        rows.append({
            'name': name,
            'iterations': samples[0]['iterations'],
            'rounds': samples[0]['rounds'],
            'medianNs': med,
            'runsNs': medians,
            'variancePct': variance_pct,
            'allocBytesPerOp': statistics.median([s['allocBytesPerOp'] for s in samples]),
            'heapDeltaPerOp': statistics.median([s['heapDeltaPerOp'] for s in samples]),
            'checksum': checksums[0],
        })
    return grand_checksums[0], rows


def print_markdown(version, variant, runs, sizes, grand_checksum, rows, smoke_seconds):
    print(f'## WebGL IL2CPP Microbenchmark ({version}, `{variant}`, {runs} runs)')
    print()
    print(f'- **Grand checksum**: `{grand_checksum}` (identical across all {runs} runs)')
    print(f'- **Browser errors**: `0` (smoke times: {", ".join(f"{s:.1f}s" for s in smoke_seconds)})')
    print()
    print('### Build Sizes (KiB)')
    print()
    print('| Artifact | Raw KiB | Gzip KiB | Brotli KiB |')
    print('|---|---:|---:|---:|')
    for label, key in (('WASM', 'wasm'), ('global-metadata.dat', 'metadata'), ('Data (.data)', 'data'), ('Total Download', 'total')):
        entry = sizes.get(key)
        if not entry:
            continue
        gzip_str = fmt_kib(entry['gzip']) if entry['gzip'] else 'n/a'
        print(f'| {label} | {fmt_kib(entry["raw"])} | {gzip_str} | {fmt_kib(entry["brotli"])} |')
    print()
    print('### Hot-Path Timings & Allocations')
    print()
    print('| Case | Median | Variance | Alloc/op (B) | Heap Δ/op (B) | Checksum |')
    print('|---|---:|---:|---:|---:|---|')
    for r in rows:
        print(f'| `{r["name"]}` | {fmt_time(r["medianNs"])} | {r["variancePct"]:.2f}% | {r["allocBytesPerOp"]:.1f} | {r["heapDeltaPerOp"]:.1f} | `{r["checksum"]}` |')


def ensure_framework_settings(project_dir):
    """Writes ProjectSettings/Framework.json and a minimal ContentBundle into the generated project so framework.core hooks run."""
    settings_dir = os.path.join(project_dir, 'ProjectSettings')
    os.makedirs(settings_dir, exist_ok=True)
    path = os.path.join(settings_dir, 'Framework.json')
    settings = {
        'ContentAssembly': 'Measurement.Runtime',
        'ContentFolder': 'Assets/Measurement',
        'ModuleRoots': [],
        'SceneFolders': [],
        'ArtFolder': '',
        'SoundsFolder': '',
        'MusicFolder': '',
        'FavoriteScenes': [],
        'StrippedPlayerAssemblies': [],
    }
    with open(path, 'w') as file:
        json.dump(settings, file, indent=2)
        file.write('\n')

    assets_dir = os.path.join(project_dir, 'Assets')
    os.makedirs(assets_dir, exist_ok=True)
    root_guid = '11111111111111111111111111111111'
    with open(os.path.join(assets_dir, 'MainRoot.txt'), 'w') as file:
        file.write('microbench\n')
    with open(os.path.join(assets_dir, 'MainRoot.txt.meta'), 'w') as file:
        file.write(
            'fileFormatVersion: 2\n'
            f'guid: {root_guid}\n'
            'TextScriptImporter:\n'
            '  externalObjects: {}\n'
            '  userData: \n'
            '  assetBundleName: \n'
            '  assetBundleVariant: \n'
        )
    bundle_path = os.path.join(assets_dir, 'Main.asset')
    with open(bundle_path, 'w') as file:
        file.write(
            '%YAML 1.1\n'
            '%TAG !u! tag:unity3d.com,2011:\n'
            '--- !u!114 &11400000\n'
            'MonoBehaviour:\n'
            '  m_ObjectHideFlags: 0\n'
            '  m_CorrespondingSourceObject: {fileID: 0}\n'
            '  m_PrefabInstance: {fileID: 0}\n'
            '  m_PrefabAsset: {fileID: 0}\n'
            '  m_GameObject: {fileID: 0}\n'
            '  m_Enabled: 1\n'
            '  m_EditorHideFlags: 0\n'
            '  m_Script: {fileID: 11500000, guid: 04fd5fef2205f8906860bb0e1ce60ce7, type: 3}\n'
            '  m_Name: Main\n'
            '  m_EditorClassIdentifier: \n'
            '  _roots:\n'
            f'  - {{fileID: 4900000, guid: {root_guid}, type: 3}}\n'
            '  _isPreloaded: 0\n'
            '  _isGzip: 0\n'
        )


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--unity', default=None, help='Unity version under /tools/unity (default: latest 7000.*)')
    parser.add_argument('--variant', default='microbench', help='Variant name under variants/ (default: microbench)')
    parser.add_argument('--runs', type=int, default=2, help='Number of headless Chromium runs (default: 2)')
    parser.add_argument('--skip-build', action='store_true', help='Reuse existing WebGL build')
    parser.add_argument('--json-out', default=None, help='Optional path to write full JSON summary')
    args = parser.parse_args()

    if args.runs < 1:
        sys.exit('--runs must be >= 1')

    version = args.unity or detect_unity7()
    editor = measure.editor_path(version)
    config, strip, _ = measure.prepare(editor, version, args.variant)
    paths = measure.Paths(version, args.variant)

    if args.skip_build:
        if not os.path.isfile(paths.record):
            sys.exit(f'No existing build record at {paths.record}; run without --skip-build first')
    else:
        ensure_framework_settings(paths.project)
        measure.assemble_and_build(editor, version, paths, config, strip, ['-measurementMissing', 'Ignore'])

    build_dir = os.path.join(paths.output, 'Build')
    files = measure.measure_files(build_dir) + measure.streaming_files(os.path.join(paths.output, 'StreamingAssets'))
    sizes = summarize_sizes(build_dir, files)

    payloads = []
    smoke_seconds = []
    for run_idx in range(1, args.runs + 1):
        shot = os.path.join(paths.project, f'microbench-run{run_idx}.png')
        smoke_res, payload = run_smoke_once(paths.output, shot)
        payloads.append(payload)
        smoke_seconds.append(smoke_res.get('seconds', 0.0))

    grand_checksum, rows = aggregate_runs(payloads)
    print_markdown(version, args.variant, args.runs, sizes, grand_checksum, rows, smoke_seconds)

    if args.json_out:
        summary = {
            'unity': version,
            'variant': args.variant,
            'runs': args.runs,
            'grandChecksum': grand_checksum,
            'smokeSeconds': smoke_seconds,
            'sizes': sizes,
            'cases': rows,
        }
        with open(args.json_out, 'w') as file:
            json.dump(summary, file, indent=2)
            file.write('\n')


if __name__ == '__main__':
    main()
