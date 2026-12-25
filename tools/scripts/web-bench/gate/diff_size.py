"""Build artifact, WASM symbol, and .data archive size attribution diff for perf-gate."""
from __future__ import annotations

import json
from pathlib import Path
import re
import subprocess
import sys
from typing import Any, Mapping

GATE_DIR = Path(__file__).resolve().parent
FRAMEWORK_ROOT = GATE_DIR.parents[3]
WEBGL_CUT_DIR = FRAMEWORK_ROOT / 'tools' / 'scripts' / 'webgl-cut'
MEASUREMENTS_TOOLS_DIR = FRAMEWORK_ROOT / 'client' / 'measurements' / 'tools'

for _path in (WEBGL_CUT_DIR, MEASUREMENTS_TOOLS_DIR):
    if str(_path) not in sys.path:
        sys.path.append(str(_path))

import player  # noqa: E402
import symbols  # noqa: E402
import wasm_binary  # noqa: E402

# Keep gate/ ahead of client/measurements/tools (which also defines report.py) after player.py mutates sys.path.
if str(GATE_DIR) in sys.path:
    sys.path.remove(str(GATE_DIR))
sys.path.insert(0, str(GATE_DIR))

import schema  # noqa: E402

_HASH_PREFIX_RE = re.compile(r'^[0-9a-fA-F]{32}(?=\.)')


def _logical_name(filename: str) -> str:
    return _HASH_PREFIX_RE.sub('<hash>', filename)


def _select_artifacts(build_dir: str | Path) -> dict[str, Path]:
    return {_logical_name(name): p for name, p in schema.discover_build_artifacts(build_dir).items()}


def _find_artifact(build_dir: str | Path, base_suffix: str) -> Path | None:
    for name, p in schema.discover_build_artifacts(build_dir).items():
        if any(name.endswith(base_suffix + comp) for comp in ('.br', '.gz', '')):
            return p
    return None


def _decompress_file(path: Path) -> bytes:
    if not path.is_file():
        raise FileNotFoundError(f'artifact not found: {path}')
    try:
        return player.decompress(str(path))
    except (subprocess.CalledProcessError, OSError, EOFError, ValueError) as exc:
        raise ValueError(f'failed to decompress {path}: {exc}') from exc


def _make_delta_entry(name: str, base_bytes: int, cand_bytes: int) -> dict[str, Any]:
    delta = cand_bytes - base_bytes
    return {
        'name': name,
        'baseline_bytes': base_bytes,
        'candidate_bytes': cand_bytes,
        'delta_bytes': delta,
        'baseline_kib': round(base_bytes / 1024.0, 2),
        'candidate_kib': round(cand_bytes / 1024.0, 2),
        'delta_kib': round(delta / 1024.0, 2),
    }


def _rank_deltas(
    base_map: Mapping[str, int],
    cand_map: Mapping[str, int],
    *,
    top_n: int = 10,
    include_unchanged: bool = False,
) -> list[dict[str, Any]]:
    if top_n < 1:
        raise ValueError(f'top_n must be >= 1, got {top_n}')
    keys = set(base_map) | set(cand_map)
    regressed: list[dict[str, Any]] = []
    improved: list[dict[str, Any]] = []
    unchanged: list[dict[str, Any]] = []
    for k in keys:
        b = int(base_map.get(k, 0))
        c = int(cand_map.get(k, 0))
        entry = _make_delta_entry(k, b, c)
        if entry['delta_bytes'] > 0:
            regressed.append(entry)
        elif entry['delta_bytes'] < 0:
            improved.append(entry)
        elif include_unchanged:
            unchanged.append(entry)
    regressed.sort(key=lambda e: (-e['delta_bytes'], e['name']))
    improved.sort(key=lambda e: (e['delta_bytes'], e['name']))
    unchanged.sort(key=lambda e: e['name'])
    return regressed[:top_n] + improved[:top_n] + (unchanged if include_unchanged else [])


def _load_explicit_symbol_map(path: str | Path) -> dict[str, Any]:
    p = Path(path)
    if not p.is_file():
        raise FileNotFoundError(f'symbol map not found: {p}')
    try:
        data = json.loads(p.read_text(encoding='utf-8'))
    except json.JSONDecodeError as exc:
        raise ValueError(f'invalid symbol map JSON {p}: {exc}') from exc
    if not isinstance(data, dict) or not isinstance(data.get('functions'), dict):
        raise ValueError(f'invalid symbol map structure (missing functions dict): {p}')
    return data


def _sizes_from_symbol_map(smap: Mapping[str, Any], bodies: list[tuple[int, int, int]] | None) -> dict[str, int]:
    body_sizes = {idx: end - start for idx, start, end in bodies} if bodies is not None else {}
    out: dict[str, int] = {}
    for idx_str, info in smap['functions'].items():
        if not isinstance(info, dict):
            continue
        idx = int(idx_str)
        raw_size = info.get('size')
        size = int(raw_size) if raw_size is not None else body_sizes.get(idx, 0)
        label = info.get('key') or info.get('name') or f'wasm-function[{idx}]'
        out[str(label)] = out.get(str(label), 0) + size
    return out


def extract_wasm_symbol_sizes(
    build_dir: str | Path,
    *,
    symbol_map_path: str | Path | None = None,
) -> dict[str, int]:
    """Extract per-symbol WASM body sizes (bytes) using symbols.py sidecar and/or wasm_binary.Module."""
    smap = _load_explicit_symbol_map(symbol_map_path) if symbol_map_path is not None else symbols.load_symbol_map(build_dir)
    wasm_path = _find_artifact(build_dir, '.wasm')
    bodies: list[tuple[int, int, int]] | None = None
    module: wasm_binary.Module | None = None

    if smap is not None:
        needs_bodies = any(isinstance(v, dict) and v.get('size') is None for v in smap['functions'].values())
        if needs_bodies and wasm_path is not None:
            module = wasm_binary.Module(_decompress_file(wasm_path))
            bodies = module.bodies()
        return _sizes_from_symbol_map(smap, bodies)

    if wasm_path is None:
        return {}
    raw = _decompress_file(wasm_path)
    try:
        module = wasm_binary.Module(raw)
        bodies = module.bodies()
        names = module.function_names()
    except (ValueError, IndexError) as exc:
        raise ValueError(f'invalid WASM binary {wasm_path}: {exc}') from exc

    out: dict[str, int] = {}
    for idx, start, end in bodies:
        label = names.get(idx) or f'wasm-function[{idx}]'
        out[label] = out.get(label, 0) + (end - start)
    return out


def extract_data_entry_sizes(build_dir: str | Path) -> dict[str, int]:
    """Extract internal entry sizes (bytes) from a build's UnityWebData1.0 .data/.data.br/.data.gz archive."""
    data_path = _find_artifact(build_dir, '.data')
    if data_path is None:
        return {}
    raw = _decompress_file(data_path)
    try:
        entries = player.data_entries(raw)
    except Exception as exc:
        raise ValueError(f'corrupt .data archive {data_path}: {exc}') from exc
    out: dict[str, int] = {}
    for name_bytes, content in entries:
        name = name_bytes.decode('utf-8', 'replace')
        out[name] = out.get(name, 0) + len(content)
    return out


def diff_file_sizes(base_dir: str | Path, cand_dir: str | Path) -> list[dict[str, Any]]:
    """Diff Brotli/gzip/raw build artifact sizes between baseline and candidate build directories."""
    base_files = {k: p.stat().st_size for k, p in _select_artifacts(base_dir).items()}
    cand_files = {k: p.stat().st_size for k, p in _select_artifacts(cand_dir).items()}
    return _rank_deltas(base_files, cand_files, top_n=max(len(base_files) + len(cand_files), 1), include_unchanged=True)


def diff_symbol_maps(
    base_symbols: Mapping[str, int],
    cand_symbols: Mapping[str, int],
    *,
    top_n: int = 10,
) -> list[dict[str, Any]]:
    """Rank top N regressed and improved WASM symbols from pre-extracted symbol-size dicts."""
    return _rank_deltas(base_symbols, cand_symbols, top_n=top_n)


def diff_data_archives(
    base_dir: str | Path,
    cand_dir: str | Path,
    *,
    top_n: int = 10,
) -> list[dict[str, Any]]:
    """Rank top N regressed and improved internal entries between two builds' .data archives."""
    base_entries = extract_data_entry_sizes(base_dir)
    cand_entries = extract_data_entry_sizes(cand_dir)
    return _rank_deltas(base_entries, cand_entries, top_n=top_n)


def _format_summary(
    total_base_kib: float,
    total_cand_kib: float,
    wasm_symbols: list[dict[str, Any]],
    data_entries: list[dict[str, Any]],
) -> str:
    delta = total_cand_kib - total_base_kib
    sign = '+' if delta > 0 else ''
    pct = f' ({sign}{(delta / total_base_kib) * 100.0:.2f}%)' if total_base_kib > 0 else ''
    parts = [f'Total download {sign}{delta:.2f} KiB{pct} ({total_base_kib:.2f} -> {total_cand_kib:.2f} KiB)']
    if wasm_symbols:
        top = wasm_symbols[0]
        s = '+' if top['delta_kib'] > 0 else ''
        parts.append(f"top WASM symbol `{top['name']}` ({s}{top['delta_kib']:.2f} KiB)")
    if data_entries:
        top = data_entries[0]
        s = '+' if top['delta_kib'] > 0 else ''
        parts.append(f"top .data entry `{top['name']}` ({s}{top['delta_kib']:.2f} KiB)")
    return '; '.join(parts)


def diff_builds(
    base_dir: str | Path,
    cand_dir: str | Path,
    *,
    top_n: int = 10,
    base_symbols: Mapping[str, int] | None = None,
    cand_symbols: Mapping[str, int] | None = None,
    base_symbol_map: str | Path | None = None,
    cand_symbol_map: str | Path | None = None,
) -> dict[str, Any]:
    """Compute structured size attribution across build files, WASM symbols, and .data entries."""
    files = diff_file_sizes(base_dir, cand_dir)
    total_base_bytes = sum(f['baseline_bytes'] for f in files)
    total_cand_bytes = sum(f['candidate_bytes'] for f in files)
    total_base_kib = round(total_base_bytes / 1024.0, 2)
    total_cand_kib = round(total_cand_bytes / 1024.0, 2)
    total_delta_kib = round((total_cand_bytes - total_base_bytes) / 1024.0, 2)

    if base_symbols is not None or cand_symbols is not None:
        wasm_diff = diff_symbol_maps(base_symbols or {}, cand_symbols or {}, top_n=top_n)
    else:
        b_syms = extract_wasm_symbol_sizes(base_dir, symbol_map_path=base_symbol_map)
        c_syms = extract_wasm_symbol_sizes(cand_dir, symbol_map_path=cand_symbol_map)
        wasm_diff = diff_symbol_maps(b_syms, c_syms, top_n=top_n)

    data_diff = diff_data_archives(base_dir, cand_dir, top_n=top_n)
    summary = _format_summary(total_base_kib, total_cand_kib, wasm_diff, data_diff)
    return {
        'summary': summary,
        'total_baseline_kib': total_base_kib,
        'total_candidate_kib': total_cand_kib,
        'total_delta_kib': total_delta_kib,
        'files': files,
        'wasm_symbols': wasm_diff,
        'data_entries': data_diff,
    }
