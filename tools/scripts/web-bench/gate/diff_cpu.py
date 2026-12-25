"""CPU .cpuprofile hot-function and Unity player-loop phase attribution diff for perf-gate."""
from __future__ import annotations

import json
from pathlib import Path
import re
import sys
from typing import Any, Callable, Mapping

GATE_DIR = Path(__file__).resolve().parent
PROFILE_DIR = GATE_DIR.parent / 'profile'

if str(PROFILE_DIR) not in sys.path:
    sys.path.append(str(PROFILE_DIR))

import cpuprofile  # noqa: E402
import runs  # noqa: E402

_WASM_FUNC_RE = re.compile(r'^wasm-function\[(\d+)\]$')
_SKIP_FUNCTIONS = frozenset(cpuprofile.IDLE_ROOTS) | {'(root)'}
_PHASE_PREFIX = '#phase '
_GC_ROW = '#(garbage collector)'


def discover_cpuprofile(run_dir: str | Path | None) -> Path | None:
    """Return the first .cpuprofile inside a stand run directory (or None if absent)."""
    if run_dir is None:
        return None
    root = Path(run_dir)
    if not root.is_dir():
        return None
    profiles = sorted(root.glob('*.cpuprofile'))
    return profiles[0] if profiles else None


def _load_symbol_map(source: str | Path | Mapping[str, Any] | None) -> Mapping[str, Any] | None:
    if source is None:
        return None
    if isinstance(source, Mapping):
        if not isinstance(source.get('functions'), Mapping):
            raise ValueError('invalid symbol map dict: missing "functions" mapping')
        return source
    path = Path(source)
    if not path.is_file():
        raise FileNotFoundError(f'symbol map not found: {path}')
    try:
        data = json.loads(path.read_text(encoding='utf-8'))
    except json.JSONDecodeError as exc:
        raise ValueError(f'invalid symbol map JSON {path}: {exc}') from exc
    if not isinstance(data, dict) or not isinstance(data.get('functions'), dict):
        raise ValueError(f'invalid symbol map structure (missing functions dict): {path}')
    return data


def _name_resolver(symbol_map: Mapping[str, Any] | None) -> Callable[[str], str]:
    functions = symbol_map['functions'] if symbol_map is not None else None

    def resolve(raw_name: str) -> str:
        name = raw_name or '(anon)'
        if functions is not None:
            m = _WASM_FUNC_RE.match(name)
            if m:
                info = functions.get(m.group(1))
                if isinstance(info, Mapping):
                    name = str(info.get('key') or info.get('name') or name)
        return cpuprofile.short(name, cpuprofile.RUN_WIDTH)

    return resolve


def _load_profile(path: str | Path) -> cpuprofile.Profile:
    p = Path(path)
    if not p.is_file():
        raise FileNotFoundError(f'cpuprofile not found: {p}')
    try:
        return cpuprofile.Profile(str(p))
    except (cpuprofile.ProfileError, json.JSONDecodeError, KeyError, TypeError, ValueError) as exc:
        raise ValueError(f'invalid cpuprofile {p}: {exc}') from exc


def _resolve_frames(
    prof: cpuprofile.Profile,
    frames: float | None,
    frame_ms: float | None,
) -> float:
    if frames is not None:
        try:
            return float(cpuprofile.frames_of(prof, frames, None))
        except cpuprofile.ProfileError as exc:
            raise ValueError(str(exc)) from exc
    try:
        return float(cpuprofile.frames_of(prof, None, None))
    except cpuprofile.ProfileError as stand_exc:
        if frame_ms is not None:
            try:
                return float(cpuprofile.frames_of(prof, None, frame_ms))
            except cpuprofile.ProfileError as exc:
                raise ValueError(str(exc)) from exc
        raise ValueError(str(stand_exc)) from stand_exc


def _ms_per_frame(us: float, frames: float) -> float:
    return (us / 1000.0) / frames


def _extract_phase_ms(run_rows: Mapping[str, float], frames: float) -> dict[str, float]:
    phases: dict[str, float] = {}
    for key, us in run_rows.items():
        if key.startswith(_PHASE_PREFIX):
            phase_name = key[len(_PHASE_PREFIX):]
            phases[phase_name] = _ms_per_frame(us, frames)
    if _GC_ROW in run_rows:
        phases['GC'] = _ms_per_frame(run_rows[_GC_ROW], frames)
    return phases


def _rank_hot_functions(
    base_self: Mapping[str, float],
    base_incl: Mapping[str, float],
    base_frames: float,
    cand_self: Mapping[str, float],
    cand_incl: Mapping[str, float],
    cand_frames: float,
    *,
    top_n: int,
) -> list[dict[str, Any]]:
    if top_n < 1:
        raise ValueError(f'top_n must be >= 1, got {top_n}')
    names = (set(base_self) | set(cand_self) | set(base_incl) | set(cand_incl)) - _SKIP_FUNCTIONS
    regressed: list[dict[str, Any]] = []
    improved: list[dict[str, Any]] = []

    for name in names:
        if name.startswith('#') and name in runs.NOT_GROWTH:
            continue
        b_self = _ms_per_frame(base_self.get(name, 0.0), base_frames)
        c_self = _ms_per_frame(cand_self.get(name, 0.0), cand_frames)
        d_self = c_self - b_self
        b_incl = _ms_per_frame(base_incl.get(name, 0.0), base_frames)
        c_incl = _ms_per_frame(cand_incl.get(name, 0.0), cand_frames)
        d_incl = c_incl - b_incl
        if abs(d_self) < 1e-9 and abs(d_incl) < 1e-9:
            continue
        entry = {
            'name': name,
            'baseline_self_ms': round(b_self, 4),
            'candidate_self_ms': round(c_self, 4),
            'delta_self_ms': round(d_self, 4),
            'baseline_incl_ms': round(b_incl, 4),
            'candidate_incl_ms': round(c_incl, 4),
            'delta_incl_ms': round(d_incl, 4),
        }
        if d_self > 0 or (abs(d_self) < 1e-9 and d_incl > 0):
            regressed.append(entry)
        else:
            improved.append(entry)

    regressed.sort(key=lambda e: (-e['delta_self_ms'], -e['delta_incl_ms'], e['name']))
    improved.sort(key=lambda e: (e['delta_self_ms'], e['delta_incl_ms'], e['name']))
    return regressed[:top_n] + improved[:top_n]


def _diff_phases(base_phases: Mapping[str, float], cand_phases: Mapping[str, float]) -> list[dict[str, Any]]:
    rows: list[dict[str, Any]] = []
    for name in sorted(set(base_phases) | set(cand_phases)):
        b = base_phases.get(name, 0.0)
        c = cand_phases.get(name, 0.0)
        rows.append({
            'name': name,
            'baseline_ms': round(b, 4),
            'candidate_ms': round(c, 4),
            'delta_ms': round(c - b, 4),
        })
    rows.sort(key=lambda r: (-r['delta_ms'], r['name']))
    return rows


def diff_cpuprofiles(
    base_path: str | Path,
    cand_path: str | Path,
    *,
    base_frames: float | None = None,
    cand_frames: float | None = None,
    base_frame_ms: float | None = None,
    cand_frame_ms: float | None = None,
    base_symbol_map: str | Path | Mapping[str, Any] | None = None,
    cand_symbol_map: str | Path | Mapping[str, Any] | None = None,
    top_n: int = 10,
) -> dict[str, Any]:
    """Diff two .cpuprofile files and rank top hot-function and Unity player-loop phase deltas (ms/frame)."""
    base_prof = _load_profile(base_path)
    cand_prof = _load_profile(cand_path)
    b_frames = _resolve_frames(base_prof, base_frames, base_frame_ms)
    c_frames = _resolve_frames(cand_prof, cand_frames, cand_frame_ms)

    b_smap = _load_symbol_map(base_symbol_map)
    c_smap = _load_symbol_map(cand_symbol_map)

    b_self, b_incl = base_prof.self_and_inclusive(key=_name_resolver(b_smap))
    c_self, c_incl = cand_prof.self_and_inclusive(key=_name_resolver(c_smap))

    b_rows = base_prof.run_rows()
    c_rows = cand_prof.run_rows()
    b_busy = round(_ms_per_frame(b_rows.get('#busy', 0.0), b_frames), 4)
    c_busy = round(_ms_per_frame(c_rows.get('#busy', 0.0), c_frames), 4)
    d_busy = round(c_busy - b_busy, 4)

    hot_functions = _rank_hot_functions(b_self, b_incl, b_frames, c_self, c_incl, c_frames, top_n=top_n)
    phases = _diff_phases(_extract_phase_ms(b_rows, b_frames), _extract_phase_ms(c_rows, c_frames))

    sign = '+' if d_busy > 0 else ''
    parts = [f'Busy CPU {sign}{d_busy:.2f} ms/frame ({b_busy:.2f} -> {c_busy:.2f} ms/frame)']
    if hot_functions:
        top = hot_functions[0]
        ss = '+' if top['delta_self_ms'] > 0 else ''
        si = '+' if top['delta_incl_ms'] > 0 else ''
        parts.append(
            f"top function `{top['name']}` ({ss}{top['delta_self_ms']:.2f} self / {si}{top['delta_incl_ms']:.2f} incl ms/f)"
        )
    if phases and abs(phases[0]['delta_ms']) > 0:
        tp = phases[0]
        sp = '+' if tp['delta_ms'] > 0 else ''
        parts.append(f"top phase `{tp['name']}` ({sp}{tp['delta_ms']:.2f} ms/f)")

    return {
        'summary': '; '.join(parts),
        'baseline_frames': round(b_frames, 4),
        'candidate_frames': round(c_frames, 4),
        'baseline_busy_ms_per_frame': b_busy,
        'candidate_busy_ms_per_frame': c_busy,
        'delta_busy_ms_per_frame': d_busy,
        'hot_functions': hot_functions,
        'phases': phases,
    }
