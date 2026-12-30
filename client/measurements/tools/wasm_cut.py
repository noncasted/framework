#!/usr/bin/env python3
"""Profile-guided, symbol-aware WASM function cutting and post-strip dead-data zeroing.

Keeps 100% of protected categories (game, framework, Emscripten/DOM by default under
`engine-bcl-1hop`) plus all functions observed during headless smoke execution and their
1-hop direct callees, replaces remaining cold engine/BCL/IL2CPP functions with trap stubs,
verifies with indexed traps (`__cold_id`) in an auto-converge loop, optionally switches to
bare traps (`unreachable`) and zeroes newly unreachable static data symbols via dead_data.

Standalone dry-run/comparison on an existing measurement project:
  tools/wasm_cut.py <unity version> <variant> [--scope SCOPE] [--no-bare] [--no-post-dead-data]
"""
import argparse
import collections
import glob
import hashlib
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dead_data  # noqa: E402
import wasm_binary as wb  # noqa: E402

TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parent
POLICY_PATH = TOOLS / 'wasm_cut_policy.json'

FEATURES = [
    '--enable-simd',
    '--enable-exception-handling',
    '--enable-bulk-memory',
    '--enable-bulk-memory-opt',
    '--enable-nontrapping-float-to-int',
]
PASSES = [
    *FEATURES,
    '--low-memory-unused',
    '--zero-filled-memory',
    '--duplicate-function-elimination',
    '--remove-unused-module-elements',
    '-Oz',
    '--merge-similar-functions',
    '--duplicate-function-elimination',
    '--optimize-stack-ir',
]
GUFA_PASSES = [
    *FEATURES,
    '--low-memory-unused',
    '--zero-filled-memory',
    '--gufa-optimizing',
    '-Oz',
    '--optimize-stack-ir',
]


class WasmCutError(Exception):
    pass


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def encode_uleb(n):
    if n < 0:
        raise ValueError(f'Negative ULEB128 value: {n}')
    out = bytearray()
    while True:
        byte = n & 0x7F
        n >>= 7
        if n:
            out.append(byte | 0x80)
        else:
            out.append(byte)
            return bytes(out)


def encode_sleb_nonneg(n):
    if n < 0:
        raise ValueError(f'Expected non-negative SLEB128 value: {n}')
    if n < 64:
        return bytes([n])
    return bytes([0x80 | (n & 0x7F)]) + encode_sleb_nonneg(n >> 7)


def replace_section(data, tag, body):
    _, _, start, end = wb.Module(data).section(tag)
    prefix = data[: start - len(encode_uleb(end - start))]
    if prefix[-1] != tag:
        raise WasmCutError(f'Unexpected section header for tag {tag}')
    return prefix + encode_uleb(len(body)) + body + data[end:]


def exported_functions(raw_or_module):
    """Return all function indices exported from a WASM module (Export section kind == 0)."""
    module = raw_or_module if isinstance(raw_or_module, wb.Module) else wb.Module(raw_or_module)
    sec = module.section(7)
    if sec is None:
        return set()
    _, _, p, _ = sec
    count, p = wb.uleb(module.data, p)
    result = set()
    for _ in range(count):
        _, p = wb.name(module.data, p)
        kind = module.data[p]
        idx, p = wb.uleb(module.data, p + 1)
        if kind == 0:
            result.add(idx)
    return result


def exported_names(raw_or_module):
    """Return all export names from a WASM module (all export kinds)."""
    module = raw_or_module if isinstance(raw_or_module, wb.Module) else wb.Module(raw_or_module)
    sec = module.section(7)
    if sec is None:
        return []
    _, _, p, _ = sec
    count, p = wb.uleb(module.data, p)
    result = []
    for _ in range(count):
        exp_name, p = wb.name(module.data, p)
        _, p = wb.uleb(module.data, p + 1)
        result.append(exp_name)
    return result


def extend_section(data, tag, entry):
    _, _, first, last = wb.Module(data).section(tag)
    count, start = wb.uleb(data, first)
    return replace_section(data, tag, encode_uleb(count + 1) + data[start:last] + entry), count


def keep_function_names_only(raw):
    """Retain only subsection 1 (function names) of the WASM custom 'name' section.

    Binaryen's --zero-filled-memory splits data segments and asserts on duplicate data-segment
    names (subsection 9) when -g is passed. Keeping only subsection 1 avoids that crash while
    preserving 100% of function names.
    """
    module = wb.Module(raw)
    if not module.has(0, 'name'):
        return raw
    _, _, sec_start, sec_end = module.section(0, 'name')
    pos, end = module.custom_payload('name')
    func_sub = None
    while pos < end:
        kind = raw[pos]
        sz, body_start = wb.uleb(raw, pos + 1)
        if kind == 1:
            func_sub = raw[pos : body_start + sz]
            break
        pos = body_start + sz
    prefix_len = len(encode_uleb(sec_end - sec_start))
    sec_header_pos = sec_start - prefix_len - 1
    if raw[sec_header_pos] != 0:
        raise WasmCutError('Unexpected custom name section header')
    if func_sub is None:
        return raw[:sec_header_pos] + raw[sec_end:]
    payload = b'\x04name' + func_sub
    return raw[:sec_header_pos] + b'\x00' + encode_uleb(len(payload)) + payload + raw[sec_end:]


def strip_debug_names(raw, binaryen):
    with tempfile.TemporaryDirectory() as work:
        src = Path(work) / 'named.wasm'
        dst = Path(work) / 'stripped.wasm'
        src.write_bytes(raw)
        subprocess.run(
            [os.path.join(binaryen, 'wasm-opt'), str(src), *FEATURES, '--strip-debug', '-o', str(dst)],
            check=True,
        )
        return dst.read_bytes()


def load_policy(path=POLICY_PATH):
    return json.loads(Path(path).read_text())


def load_method_map(path):
    if not path or not Path(path).is_file():
        raise WasmCutError(f'Missing IL2CPP MethodMap.tsv: {path}')
    result = {}
    with Path(path).open(encoding='utf-8', errors='replace') as handle:
        for line in handle:
            parts = line.rstrip('\n').split('\t')
            if len(parts) >= 3:
                result[parts[0]] = (parts[2], parts[1])
    if not result:
        raise WasmCutError(f'Empty or invalid IL2CPP MethodMap.tsv: {path}')
    return result


def find_method_map(project):
    candidates = glob.glob(os.path.join(project, 'Library', 'Bee', 'artifacts', '**', 'MethodMap.tsv'), recursive=True)
    if not candidates:
        return None
    return max(candidates, key=os.path.getmtime)


def scan_direct_calls(data, start, end):
    """Extract direct function targets (call, return_call, ref.func) from one WASM body."""
    noop = lambda _v, _p: None
    targets = set()
    locals_count, position = wb.uleb(data, start)
    for _ in range(locals_count):
        _, position = wb.uleb(data, position)
        position = wb.value_type(data, position)
    while position < end:
        opcode = data[position]
        position += 1
        if opcode in (0x10, 0x12, 0xD2):
            target, position = wb.uleb(data, position)
            targets.add(target)
        elif opcode == 0x41:
            _, position = wb.sleb(data, position)
        elif 0x28 <= opcode <= 0x3E:
            position = wb.memarg(data, position, noop)
        elif opcode in (0x20, 0x21, 0x22, 0x23, 0x24, 0x0C, 0x0D, 0x07, 0x08, 0x09, 0x18, 0x25, 0x26, 0xD5, 0xD6):
            _, position = wb.uleb(data, position)
        elif opcode in (0x02, 0x03, 0x04, 0x06):
            position = wb.block_type(data, position)
        elif opcode in (0x11, 0x13):
            _, position = wb.uleb(data, position)
            _, position = wb.uleb(data, position)
        elif opcode in (0x14, 0x15):
            _, position = wb.uleb(data, position)
        elif opcode == 0x0E:
            count, position = wb.uleb(data, position)
            for _ in range(count + 1):
                _, position = wb.uleb(data, position)
        elif opcode == 0x42:
            _, position = wb.sleb(data, position)
        elif opcode == 0x43:
            position += 4
        elif opcode == 0x44:
            position += 8
        elif opcode == 0x1C:
            count, position = wb.uleb(data, position)
            for _ in range(count):
                position = wb.value_type(data, position)
        elif opcode in (0x3F, 0x40):
            _, position = wb.uleb(data, position)
        elif opcode == 0xD0:
            position = wb.heap_type(data, position)
        elif opcode == 0x1F:
            position = wb.block_type(data, position)
            clauses, position = wb.uleb(data, position)
            for _ in range(clauses):
                clause, position = data[position], position + 1
                if clause in (0, 1):
                    _, position = wb.uleb(data, position)
                _, position = wb.uleb(data, position)
        elif opcode == 0xFC:
            position = wb.prefixed_misc(data, position)
        elif opcode == 0xFD:
            position = wb.prefixed_simd(data, position, noop)
        elif opcode == 0xFE:
            sub, position = wb.uleb(data, position)
            if sub == 0x03:
                position += 1
            else:
                position = wb.memarg(data, position, noop)
        elif opcode in (0x00, 0x01, 0x05, 0x0A, 0x0B, 0x0F, 0x19, 0x1A, 0x1B, 0xD1, 0xD3, 0xD4) or 0x45 <= opcode <= 0xC4:
            pass
        else:
            raise WasmCutError(f'Unsupported opcode {opcode:#x} at {position - 1}')
    if position != end:
        raise WasmCutError(f'Body decoded past end: {position} != {end}')
    return targets


def extract_call_graph(raw):
    module = wb.Module(raw)
    imports = module.imported_functions()
    bodies = module.bodies()
    defined = {index for index, _, _ in bodies}
    edges = {}
    for index, start, end in bodies:
        callees = sorted(t for t in scan_direct_calls(raw, start, end) if t >= imports and t in defined and t != index)
        if callees:
            edges[index] = callees
    return edges


def classify_function(name, method_map, policy):
    """Classify one WASM function by symbol name and IL2CPP MethodMap entry.

    Any managed assembly outside Unity/BCL/Framework prefixes defaults to 'game'.
    """
    game_asms = set(policy.get('gameAssemblies', ()))
    strippable_asms = set(policy.get('strippableAssemblies', ()))
    fw_asms = set(policy.get('frameworkAssemblies', ()))
    fw_prefixes = tuple(policy.get('frameworkAssemblyPrefixes', ()))
    unity_prefixes = tuple(policy.get('unityAssemblyPrefixes', ('UnityEngine', 'Unity.')))
    bcl_prefixes = tuple(policy.get('bclAssemblyPrefixes', ('System', 'mscorlib', 'netstandard')))
    emscripten_res = [re.compile(p) for p in policy.get('protectedNativePatterns', ())]
    il2cpp_res = [re.compile(p) for p in policy.get('il2cppPatterns', ())]

    if not name:
        return {'name': None, 'category': 'anonymous', 'assembly': None, 'signature': None, 'key': None}

    lookup = name
    if lookup not in method_map and '$' in lookup:
        lookup = lookup.split('$', 1)[0]

    if lookup in method_map:
        assembly, signature = method_map[lookup]
        if assembly in game_asms:
            category = 'game'
        elif assembly in strippable_asms:
            category = 'bcl'
        elif assembly in fw_asms or assembly.startswith(fw_prefixes):
            category = 'framework'
        elif assembly.startswith(unity_prefixes):
            category = 'unity'
        elif assembly.startswith(bcl_prefixes):
            category = 'bcl'
        else:
            category = 'game'
        return {
            'name': name,
            'category': category,
            'assembly': assembly,
            'signature': signature,
            'key': f'managed:{assembly}::{signature}',
        }

    if any(rx.search(name) for rx in emscripten_res):
        category = 'emscripten'
    elif any(rx.search(name) for rx in il2cpp_res):
        category = 'il2cpp'
    else:
        category = 'native'

    return {'name': name, 'category': category, 'assembly': None, 'signature': None, 'key': f'native:{name}'}


def extract_symbol_map(named_raw, stripped_raw, method_map_path=None, policy=None):
    policy = policy or load_policy()
    named_mod = wb.Module(named_raw)
    stripped_mod = wb.Module(stripped_raw)
    named_bodies = named_mod.bodies()
    stripped_bodies = stripped_mod.bodies()
    if len(named_bodies) != len(stripped_bodies) or named_mod.imported_functions() != stripped_mod.imported_functions():
        raise WasmCutError(
            f'Named WASM ({len(named_bodies)} bodies) does not match stripped WASM ({len(stripped_bodies)} bodies)'
        )
    names = named_mod.function_names()
    if not names:
        raise WasmCutError('Named WASM contains no name section; pass -measurementKeepSymbols and -g')
    method_map = load_method_map(method_map_path)
    functions = {}
    for index, start, end in stripped_bodies:
        info = classify_function(names.get(index), method_map, policy)
        info['size'] = end - start
        functions[str(index)] = info
    if not any(f['assembly'] is not None for f in functions.values()):
        raise WasmCutError(
            f'MethodMap.tsv ({method_map_path}) matched 0 of {len(names)} named WASM functions'
        )
    edges = {str(k): v for k, v in extract_call_graph(stripped_raw).items()}
    return {
        'version': 1,
        'original': sha256(stripped_raw),
        'imports': stripped_mod.imported_functions(),
        'count': len(stripped_bodies),
        'namedCount': sum(1 for f in functions.values() if f['name']),
        'functions': functions,
        'edges': edges,
    }


def compute_closure(roots, edges, max_depth=-1):
    visited = set(roots)
    if max_depth == 0:
        return visited
    queue = collections.deque((node, 0) for node in roots)
    while queue:
        node, depth = queue.popleft()
        if max_depth > 0 and depth >= max_depth:
            continue
        for callee in edges.get(node, ()):
            if callee not in visited:
                visited.add(callee)
                queue.append((callee, depth + 1))
    return visited


# Unity calls these through the function table when native ETC2 support is missing.
# Keep their direct dependencies even for projects replacing the default policy.
_ETC2_DECODER = re.compile(
    r'::(?:ETC2Block|EACBlock|DecompressETC2(?:Dispatch)?)<'
    r'|::(?:Get64BitBlock|Get128BitBlock(?:Start|End)|ReadNoBlock|DecompressNoBlock)\('
)


def evaluate_policy(symbol_map, observed, *, scope=None, policy=None, extra_retained=()):
    policy = policy or load_policy()
    scope = scope or policy.get('defaultScope', 'engine-bcl-1hop')
    if scope not in policy['scopes']:
        raise WasmCutError(f'Unknown strip scope: {scope}')
    scope_cfg = policy['scopes'][scope]
    protected_cats = set(scope_cfg.get('protectedCategories', ()))
    closure_depth = int(scope_cfg.get('closureDepth', 1))
    closure_by_cat = {
        cat: int(depth) for cat, depth in scope_cfg.get('closureDepthByCategory', {}).items()
    }
    native_res = [re.compile(p) for p in policy.get('protectedNativePatterns', ())]
    unbounded_res = [_ETC2_DECODER, *(re.compile(p) for p in policy.get('unboundedNativePatterns', ()))]
    protected_asms = set(policy.get('protectedAssemblies', ())) if scope_cfg.get('protectAssemblies') else set()

    functions = {int(k): v for k, v in symbol_map['functions'].items()}
    edges = {int(k): v for k, v in symbol_map.get('edges', {}).items()}

    by_policy = set()
    by_unbounded_pattern = set()
    for index, info in functions.items():
        name_or_sig = info.get('name') or ''
        sig = info.get('signature') or ''
        matched_asm = bool(protected_asms and info.get('assembly') in protected_asms)
        matched_unbounded = matched_asm or (name_or_sig and any(rx.search(name_or_sig) for rx in unbounded_res)) or (
            sig and any(rx.search(sig) for rx in unbounded_res)
        )
        if matched_unbounded:
            by_policy.add(index)
            by_unbounded_pattern.add(index)
            continue
        if info['category'] in protected_cats:
            by_policy.add(index)
        else:
            if (name_or_sig and any(rx.search(name_or_sig) for rx in native_res)) or (
                sig and any(rx.search(sig) for rx in native_res)
            ):
                by_policy.add(index)

    direct_keep = (set(observed) | set(extra_retained) | by_policy) & functions.keys()
    full_keep = compute_closure(direct_keep, edges, max_depth=closure_depth)
    if by_unbounded_pattern:
        full_keep |= compute_closure(by_unbounded_pattern & functions.keys(), edges, max_depth=-1)
    for cat, cat_depth in closure_by_cat.items():
        if cat_depth == closure_depth:
            continue
        cat_roots = {i for i in direct_keep if functions[i]['category'] == cat}
        if cat_roots:
            full_keep |= compute_closure(cat_roots, edges, max_depth=cat_depth)
    by_closure = full_keep - direct_keep

    breakdown = {}
    for index, info in functions.items():
        cat = info['category']
        entry = breakdown.setdefault(
            cat,
            {'total': 0, 'observed': 0, 'protected': 0, 'strippable': 0, 'totalBytes': 0, 'strippableBytes': 0},
        )
        entry['total'] += 1
        entry['totalBytes'] += info['size']
        if index in observed:
            entry['observed'] += 1
        if index in full_keep:
            entry['protected'] += 1
        else:
            entry['strippable'] += 1
            entry['strippableBytes'] += info['size']

    return {
        'scope': scope,
        'keep': full_keep,
        'policyCount': len(by_policy),
        'closureCount': len(by_closure),
        'breakdown': breakdown,
    }


def parse_profile(raw, profile_bytes):
    bodies = wb.Module(raw).bodies()
    if len(profile_bytes) < 8:
        raise WasmCutError('Invalid wasm-split profile: too short')
    flags = list(struct.iter_unpack('<I', profile_bytes[8:]))
    if len(bodies) != len(flags) or not any(hit for (hit,) in flags):
        raise WasmCutError(f'Invalid wasm-split profile: {len(flags)} flags for {len(bodies)} bodies')
    return {index for (index, _, _), (hit,) in zip(bodies, flags, strict=True) if hit}


def rewrite_wasm(raw, keep_set, *, indexed=True):
    """Replace non-kept defined function bodies with indexed or bare trap stubs."""
    module = wb.Module(raw)
    functions = module.bodies()
    global_index = None
    if indexed:
        raw, global_index = extend_section(raw, 6, bytes([0x7F, 1, 0x41, 0, 0x0B]))
        label = b'__cold_id'
        raw, _ = extend_section(raw, 7, encode_uleb(len(label)) + label + bytes([3]) + encode_uleb(global_index))
    code = bytearray(encode_uleb(len(functions)))
    removed = []
    for index, start, end in functions:
        body = module.data[start:end]
        if index and index not in keep_set:
            removed.append(index)
            if indexed:
                body = b'\x00\x41' + encode_sleb_nonneg(index) + b'\x24' + encode_uleb(global_index) + b'\x00\x0B'
            else:
                body = b'\x00\x00\x0B'
        code += encode_uleb(len(body)) + body
    return replace_section(raw, 10, bytes(code)), removed


def optimize_cut(raw, binaryen, *, gufa=True):
    with tempfile.TemporaryDirectory() as work:
        src = Path(work) / 'cut.wasm'
        dst = Path(work) / 'opt.wasm'
        src.write_bytes(raw)
        subprocess.run([os.path.join(binaryen, 'wasm-opt'), str(src), *PASSES, '-o', str(dst)], check=True)
        if gufa:
            subprocess.run([os.path.join(binaryen, 'wasm-opt'), str(dst), *GUFA_PASSES, '-o', str(dst)], check=True)
        return dst.read_bytes()


def check_layout_allowing_zeroed(base, final, end):
    """Verify every non-zero byte of `final`'s data matches `base` byte-for-byte."""
    image = bytearray(end)
    for address, start, stop in base.data_segments()[:2]:
        image[address : address + stop - start] = base.data[start:stop]
    shipped = bytearray(end)
    for address, start, stop in final.data_segments():
        if address + stop - start > end:
            raise dead_data.DeadDataError(f'data segment ends at {address + stop - start:#x}, past {end:#x}')
        shipped[address : address + stop - start] = final.data[start:stop]
    for i in range(end):
        val = shipped[i]
        if val != 0 and val != image[i]:
            raise dead_data.DeadDataError(
                f'non-zero data byte at {i:#x} differs ({val:#x} != {image[i]:#x}): not the same link'
            )
    return shipped


def zero_post_strip(project, stripped_wasm, binaryen):
    """Zero data symbols unreachable from `stripped_wasm` and compact zeroed segments."""
    folder = os.path.join(project, 'DeadData')
    os.makedirs(folder, exist_ok=True)
    base = wb.Module(Path(dead_data.relink(project, folder)).read_bytes())
    final = wb.Module(stripped_wasm)
    symbols, end = dead_data.data_symbols(base)
    before_image = check_layout_allowing_zeroed(base, final, end)
    live, _ = dead_data.live_symbols(base, final, symbols, end)
    zeroed, dead_offsets = dead_data.zero(final, symbols, live, end)
    newly_zeroed = sum(1 for at in dead_offsets if before_image[at] != 0)
    brotli_before = len(subprocess.run(['brotli', '-c', '-q', '11'], input=stripped_wasm, stdout=subprocess.PIPE, check=True).stdout)
    if newly_zeroed == 0:
        return stripped_wasm, {
            'newlyZeroedBytes': 0,
            'totalDeadBytes': len(dead_offsets),
            'deadSymbols': len(symbols) - len(live),
            'rawBefore': len(stripped_wasm),
            'rawAfter': len(stripped_wasm),
            'brotliBefore': brotli_before,
            'brotliAfter': brotli_before,
        }
    with tempfile.TemporaryDirectory() as work:
        src = Path(work) / 'zeroed.wasm'
        dst = Path(work) / 'compact.wasm'
        src.write_bytes(zeroed)
        subprocess.run(
            [
                os.path.join(binaryen, 'wasm-opt'),
                str(src),
                *FEATURES,
                '--zero-filled-memory',
                '--low-memory-unused',
                '-Oz',
                '--optimize-stack-ir',
                '-o',
                str(dst),
            ],
            check=True,
        )
        compact = dst.read_bytes()
    brotli_after = len(subprocess.run(['brotli', '-c', '-q', '11'], input=compact, stdout=subprocess.PIPE, check=True).stdout)
    return compact, {
        'newlyZeroedBytes': newly_zeroed,
        'totalDeadBytes': len(dead_offsets),
        'deadSymbols': len(symbols) - len(live),
        'rawBefore': len(stripped_wasm),
        'rawAfter': len(compact),
        'brotliBefore': brotli_before,
        'brotliAfter': brotli_after,
    }


def run_smoke(build_dir, screenshot, wasm_profile=None):
    cmd = ['node', str(TOOLS / 'smoke.mjs'), str(build_dir), str(screenshot)]
    if wasm_profile:
        cmd += ['--wasm-profile', str(wasm_profile)]
    proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, timeout=300)
    if proc.returncode != 0:
        return {'status': 'crashed', 'coldId': 0, 'errors': [proc.stderr.strip()[-2000:]]}
    return json.loads(proc.stdout)


def _write_temp_build(output, temp_dir, wasm_bytes, quality=5):
    shutil.rmtree(temp_dir, ignore_errors=True)
    shutil.copytree(output, temp_dir)
    shipped = glob.glob(os.path.join(temp_dir, 'Build', '*.wasm.br'))
    if len(shipped) != 1:
        raise WasmCutError(f'Expected one .wasm.br in {temp_dir}/Build, found {shipped}')
    compressed = subprocess.run(['brotli', '-c', '-q', str(quality)], input=wasm_bytes, stdout=subprocess.PIPE, check=True).stdout
    Path(shipped[0]).write_bytes(compressed)
    return shipped[0]


def cut_build(editor, project, output, cut_config, *, overwrite_output=True):
    """Run the full symbol-aware WASM cut pipeline on a built measurement project."""
    binaryen = os.path.join(os.path.dirname(editor), 'Data', 'PlaybackEngines', 'WebGLSupport', 'BuildTools', 'Emscripten', 'binaryen', 'bin')
    shipped_list = glob.glob(os.path.join(output, 'Build', '*.wasm.br'))
    if len(shipped_list) != 1:
        raise WasmCutError(f'Expected one .wasm.br in {output}/Build, found {shipped_list}')
    shipped_path = shipped_list[0]

    scope = cut_config.get('scope', 'engine-bcl-1hop')
    gufa = bool(cut_config.get('gufa', True))
    post_dead_data = bool(cut_config.get('postDeadData', True))
    bare = bool(cut_config.get('bare', True))
    max_rounds = int(cut_config.get('maxRounds', 3))
    policy = load_policy(cut_config.get('policyPath', POLICY_PATH))

    cut_dir = Path(project) / 'Cut'
    cut_dir.mkdir(parents=True, exist_ok=True)

    # Preserve pre-cut named wasm so standalone comparisons can reuse it without rebuilding Unity,
    # while invalidating the cache whenever Build-WebGL/Build/*.wasm.br changes from a rebuild.
    pre_cut_named_path = cut_dir / 'pre_cut.named.wasm'
    pre_cut_stripped_path = cut_dir / 'pre_cut.stripped.wasm'
    pre_cut_shipped_hash_path = cut_dir / 'pre_cut.shipped.sha256'
    post_cut_shipped_hash_path = cut_dir / 'post_cut.shipped.sha256'

    shipped_hash = sha256(Path(shipped_path).read_bytes())
    cached_hashes = {
        p.read_text().strip()
        for p in (pre_cut_shipped_hash_path, post_cut_shipped_hash_path)
        if p.is_file()
    }
    cache_valid = (
        not overwrite_output
        and pre_cut_named_path.is_file()
        and pre_cut_stripped_path.is_file()
        and shipped_hash in cached_hashes
    )
    if cache_valid:
        named_raw = pre_cut_named_path.read_bytes()
        stripped_raw = pre_cut_stripped_path.read_bytes()
    else:
        named_raw = subprocess.run(['brotli', '-d', '-c', shipped_path], stdout=subprocess.PIPE, check=True).stdout
        pre_cut_named_path.write_bytes(named_raw)
        stripped_raw = strip_debug_names(named_raw, binaryen)
        pre_cut_stripped_path.write_bytes(stripped_raw)
        pre_cut_shipped_hash_path.write_text(shipped_hash + '\n')
        if post_cut_shipped_hash_path.exists():
            post_cut_shipped_hash_path.unlink()

    pre_cut_brotli = len(subprocess.run(['brotli', '-c', '-q', '11'], input=stripped_raw, stdout=subprocess.PIPE, check=True).stdout)

    method_map_path = find_method_map(project)
    if method_map_path is None:
        raise WasmCutError(f'Missing IL2CPP MethodMap.tsv under {project}/Library/Bee/artifacts')
    symbol_map = extract_symbol_map(named_raw, stripped_raw, method_map_path=method_map_path, policy=policy)
    (cut_dir / 'symbols.json').write_text(json.dumps(symbol_map, indent=2) + '\n')

    # Train profile on pre-cut stripped wasm (reuse if same hash and cache is still valid).
    profile_path = cut_dir / 'observed.profile'
    profile_hash_path = cut_dir / 'observed.sha256'
    if (
        overwrite_output
        or not cache_valid
        or not profile_path.is_file()
        or not profile_hash_path.is_file()
        or profile_hash_path.read_text().strip() != symbol_map['original']
    ):
        with tempfile.TemporaryDirectory() as work:
            src = Path(work) / 'base.wasm'
            inst = Path(work) / 'inst.wasm'
            src.write_bytes(stripped_raw)
            subprocess.run(
                [os.path.join(binaryen, 'wasm-split'), '--instrument', '--all-features', str(src), '-o', str(inst)],
                check=True,
            )
            inst_bytes = inst.read_bytes()
        train_dir = cut_dir / 'Train-WebGL'
        try:
            _write_temp_build(output, train_dir, inst_bytes, quality=5)
            if profile_path.exists():
                profile_path.unlink()
            train_run = run_smoke(train_dir, cut_dir / 'train.png', wasm_profile=profile_path)
            if train_run.get('status') != 'ready' or train_run.get('errors') or not profile_path.is_file():
                raise WasmCutError(
                    f'WASM training smoke failed: status={train_run.get("status")} errors={train_run.get("errors")} '
                    f'profileError={train_run.get("wasmProfileError")}'
                )
            profile_hash_path.write_text(symbol_map['original'] + '\n')
        finally:
            shutil.rmtree(train_dir, ignore_errors=True)

    observed = parse_profile(stripped_raw, profile_path.read_bytes())
    exp_ids = exported_functions(stripped_raw)
    base_retained = set(exp_ids)
    for exp_idx in exp_ids:
        base_retained.update(symbol_map.get('edges', {}).get(str(exp_idx), ()))
    recovered = set()
    recovered_symbols = []
    policy_result = None
    removed = []
    indexed_wasm = None

    verify_dir = cut_dir / 'Verify-WebGL'
    try:
        for round_num in range(1, max_rounds + 1):
            policy_result = evaluate_policy(
                symbol_map,
                observed,
                scope=scope,
                policy=policy,
                extra_retained=base_retained | recovered,
            )
            rewritten, removed = rewrite_wasm(stripped_raw, policy_result['keep'], indexed=True)
            indexed_wasm = optimize_cut(rewritten, binaryen, gufa=gufa)
            _write_temp_build(output, verify_dir, indexed_wasm, quality=5)
            verify_run = run_smoke(verify_dir, cut_dir / f'verify-r{round_num}.png')
            cold_id = int(verify_run.get('coldId') or 0)
            if verify_run.get('status') == 'ready' and not verify_run.get('errors') and cold_id == 0:
                print(
                    f'WASM cut ({scope}) converged on round {round_num}: '
                    f'{len(removed)}/{symbol_map["count"]} functions stripped, 0 traps',
                    flush=True,
                )
                break
            if cold_id > 0 and cold_id not in recovered:
                info = symbol_map['functions'].get(str(cold_id)) or {'name': None, 'category': 'unknown', 'key': None}
                recovered.add(cold_id)
                recovered_symbols.append({'index': cold_id, 'name': info.get('name'), 'category': info.get('category'), 'key': info.get('key')})
                print(
                    f'WASM cut ({scope}) round {round_num} caught trap {cold_id} ({info.get("key") or info.get("name")}); recovering',
                    flush=True,
                )
                continue
            raise WasmCutError(
                f'WASM cut ({scope}) round {round_num} failed without recoverable trap: '
                f'status={verify_run.get("status")} coldId={cold_id} errors={verify_run.get("errors")}'
            )
        else:
            raise WasmCutError(f'WASM cut ({scope}) did not converge in {max_rounds} rounds')
    finally:
        shutil.rmtree(verify_dir, ignore_errors=True)

    # Emit final release binary (bare traps if enabled, then post-strip dead-data zeroing).
    if bare:
        bare_rewritten, removed = rewrite_wasm(stripped_raw, policy_result['keep'], indexed=False)
        final_wasm = optimize_cut(bare_rewritten, binaryen, gufa=gufa)
    else:
        final_wasm = indexed_wasm

    indexed_brotli = len(subprocess.run(['brotli', '-c', '-q', '11'], input=indexed_wasm, stdout=subprocess.PIPE, check=True).stdout)
    bare_brotli = len(subprocess.run(['brotli', '-c', '-q', '11'], input=final_wasm, stdout=subprocess.PIPE, check=True).stdout)

    post_dd_stats = None
    if post_dead_data:
        final_wasm, post_dd_stats = zero_post_strip(project, final_wasm, binaryen)

    final_brotli_bytes = subprocess.run(['brotli', '-c', '-q', '11'], input=final_wasm, stdout=subprocess.PIPE, check=True).stdout
    final_brotli = len(final_brotli_bytes)

    if overwrite_output:
        Path(shipped_path).write_bytes(final_brotli_bytes)
        post_cut_shipped_hash_path.write_text(sha256(final_brotli_bytes) + '\n')
    else:
        # Verify non-destructive comparison build with smoke too.
        cmp_dir = cut_dir / f'Compare-{scope}-WebGL'
        try:
            _write_temp_build(output, cmp_dir, final_wasm, quality=5)
            cmp_run = run_smoke(cmp_dir, cut_dir / f'compare-{scope}.png')
            if cmp_run.get('status') != 'ready' or cmp_run.get('errors'):
                raise WasmCutError(f'Final smoke for scope {scope} failed: {cmp_run}')
        finally:
            shutil.rmtree(cmp_dir, ignore_errors=True)

    stats = {
        'scope': scope,
        'bare': bare,
        'gufa': gufa,
        'totalFunctions': symbol_map['count'],
        'namedFunctions': symbol_map['namedCount'],
        'observedFunctions': len(observed),
        'keptFunctions': len(policy_result['keep']),
        'strippedFunctions': len(removed),
        'policyProtected': policy_result['policyCount'],
        'closureProtected': policy_result['closureCount'],
        'rounds': round_num,
        'recoveredSymbols': recovered_symbols,
        'preCutWasmRaw': len(stripped_raw),
        'preCutWasmBrotli': pre_cut_brotli,
        'indexedCutWasmBrotli': indexed_brotli,
        'bareCutWasmBrotli': bare_brotli,
        'finalWasmRaw': len(final_wasm),
        'finalWasmBrotli': final_brotli,
        'postDeadData': post_dd_stats,
        'breakdown': policy_result['breakdown'],
    }
    stats_name = 'stats.json' if overwrite_output else f'stats-{scope}.json'
    (cut_dir / stats_name).write_text(json.dumps(stats, indent=2) + '\n')
    print(
        f'WASM cut ({scope}, bare={bare}): wasm brotli {pre_cut_brotli // 1024} -> {final_brotli // 1024} KiB '
        f'({(final_brotli - pre_cut_brotli) / 1024:+.1f} KiB, {len(removed)}/{symbol_map["count"]} functions cut)',
        flush=True,
    )
    return stats


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('version')
    parser.add_argument('variant')
    parser.add_argument('--scope', default='engine-bcl-1hop', choices=['engine-bcl', 'engine-bcl-1hop', 'game-only', 'all'])
    parser.add_argument('--no-bare', action='store_true')
    parser.add_argument('--no-post-dead-data', action='store_true')
    parser.add_argument('--no-gufa', action='store_true')
    args = parser.parse_args()

    editor = os.path.join(os.environ.get('UNITY_EDITORS', '/tools/unity'), args.version, 'Editor', 'Unity')
    project = os.path.join(ROOT, 'projects', f'{args.version}-{args.variant}')
    output = os.path.join(project, 'Build-WebGL')
    stats = cut_build(
        editor,
        project,
        output,
        {
            'scope': args.scope,
            'bare': not args.no_bare,
            'postDeadData': not args.no_post_dead_data,
            'gufa': not args.no_gufa,
        },
        overwrite_output=False,
    )
    print(json.dumps(stats, indent=2))


if __name__ == '__main__':
    main()
