"""Shared helpers for operating on disposable copies of Unity WebGL builds."""

import base64
import hashlib
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

FRAMEWORK = Path(__file__).resolve().parents[3]
MEASUREMENTS_TOOLS = FRAMEWORK / "client/measurements/tools"
DEPLOY_CLIENT_TOOLS = FRAMEWORK / "tools/scripts/deploy-client"

for _p in (MEASUREMENTS_TOOLS, DEPLOY_CLIENT_TOOLS):
    if str(_p) not in sys.path:
        sys.path.insert(0, str(_p))

import webdata
from measure import data_entries, decompress, pack_data

__all__ = [
    "BIN",
    "FRAMEWORK",
    "MARKER",
    "MEASUREMENTS_TOOLS",
    "copy_build",
    "data_entries",
    "detect_unity_version",
    "file",
    "find_binaryen",
    "pack_data",
    "read",
    "replace",
    "sha",
    "webdata",
]


def detect_unity_version(project_root=None):
    candidates = []
    if project_root is not None:
        candidates.append(Path(project_root) / "client/ProjectSettings/ProjectVersion.txt")
    candidates.append(Path.cwd() / "client/ProjectSettings/ProjectVersion.txt")
    candidates.append(FRAMEWORK / "client/project/ProjectSettings/ProjectVersion.txt")
    for pv in candidates:
        if pv.is_file():
            m = re.search(r"^m_EditorVersion:\s*(\S+)", pv.read_text(), re.M)
            if m:
                return m.group(1)
    return "7000.0.0b1"


def find_binaryen(project_root=None):
    override = os.environ.get("BINARYEN_BIN")
    if override:
        return Path(override)
    version = detect_unity_version(project_root)
    unity = Path(os.environ.get("UNITY_EDITORS", "/tools/unity")) / version / "Editor"
    candidate = unity / "Data/PlaybackEngines/WebGLSupport/BuildTools/Emscripten/binaryen/bin"
    if candidate.is_dir():
        return candidate
    wasm_opt = shutil.which("wasm-opt")
    if wasm_opt:
        return Path(wasm_opt).resolve().parent
    return candidate


BIN = find_binaryen()
MARKER = base64.b64encode(b"UnityWeb Compressed Content (brotli)").decode()


def sha(data):
    return hashlib.sha256(data).hexdigest()


def copy_build(source, dest):
    if source.resolve() in dest.resolve().parents:
        raise ValueError("Output must be outside the input build")
    shutil.copytree(source, dest)


def file(root, suffix):
    html = (root / "index.html").read_text()
    (name,) = set(re.findall(r"[0-9a-f]{32}" + re.escape(suffix) + r"(?![.\w])", html))
    return root / "Build" / name


def read(root, suffix):
    return decompress(str(file(root, suffix)))


def replace(root, suffix, raw, *, new_suffix=None, quality=11, window=24):
    old = file(root, suffix)
    ext = new_suffix or suffix
    blob = raw
    if ext.endswith(".br"):
        blob = subprocess.check_output(
            ["brotli", "-c", "-q", str(quality), "-w", str(window), "-C", MARKER],
            input=raw,
        )
        if subprocess.check_output(["brotli", "-dc"], input=blob) != raw:
            raise ValueError("Brotli round trip failed")
    target = old.with_name(hashlib.md5(blob).hexdigest() + ext)
    target.write_bytes(blob)
    if old != target:
        index = root / "index.html"
        index.write_text(index.read_text().replace(old.name, target.name))
        old.unlink()
    if file(root, ext) != target:
        raise ValueError("Broken reference after rewrite")
