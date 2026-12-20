"""Universal Unity WebGL player runtime hardening (storage SecurityError & WebAudio decode guards).

Applied automatically by `webgl-cut/pipeline.py` (and usable standalone on any Unity WebGL build)
to prevent non-stripping load crashes observed in production across privacy-shielded browsers
(Brave Shields, Firefox Strict ETP, Safari ITP) and broken/software audio codecs.

Idempotent: safe to run before or after consumer post-strip hooks.
"""

import argparse
import hashlib
import json
import re
import subprocess
from pathlib import Path

from player import MARKER, replace, sha

STORAGE_IDB_TARGET = "b=window.indexedDB||window.mozIndexedDB||window.webkitIndexedDB||window.msIndexedDB"
STORAGE_IDB_SAFE = (
    "b=(function(){try{return window.indexedDB||window.mozIndexedDB"
    "||window.webkitIndexedDB||window.msIndexedDB}catch(e){return null}})()"
)
STORAGE_CACHES_TARGET = "void 0===window.caches"
STORAGE_CACHES_SAFE = "(function(){try{return void 0===window.caches}catch(e){return!0}})()"

AUDIO_DECODE_TARGET = (
    b"WEBAudio.audioContext.decodeAudioData(audioData,"
    b"function(_buffer){soundClip.buffer=_buffer},"
    b'function(_error){soundClip.error=true;console.log("Decode error: "+_error)})'
)
AUDIO_DECODE_SAFE = (
    b"(function(p){if(p&&p.catch)p.catch(function(){})})("
    b"WEBAudio.audioContext.decodeAudioData(audioData,"
    b"function(_buffer){soundClip.buffer=_buffer},"
    b"function(_error){try{soundClip.buffer=WEBAudio.audioContext.createBuffer(1,1,22050)}"
    b'catch(_e){soundClip.error=true}console.log("Decode error: "+_error)}))'
)


def guard_storage(loader_text):
    """Wrap unguarded window.indexedDB and window.caches getters in Unity loader.js.

    Returns (updated_text, changed_bool). Idempotent if already guarded.
    """
    updated = loader_text
    if STORAGE_IDB_SAFE not in updated and STORAGE_IDB_TARGET in updated:
        updated = updated.replace(STORAGE_IDB_TARGET, STORAGE_IDB_SAFE, 1)
    if STORAGE_CACHES_SAFE not in updated and STORAGE_CACHES_TARGET in updated:
        updated = updated.replace(STORAGE_CACHES_TARGET, STORAGE_CACHES_SAFE, 1)
    return updated, updated != loader_text


def guard_audio_decode(framework_bytes):
    """Swallow rejected decodeAudioData Promises and substitute a 1-sample silent AudioBuffer.

    Modern browsers reject the returned Promise even when an error callback is passed, and
    Unity sets soundClip.error = true which fails FSB loading and can hang boot.
    Returns (updated_bytes, changed_bool). Idempotent if already guarded.
    """
    updated = framework_bytes
    if AUDIO_DECODE_SAFE not in updated and AUDIO_DECODE_TARGET in updated:
        updated = updated.replace(AUDIO_DECODE_TARGET, AUDIO_DECODE_SAFE, 1)
    return updated, updated != framework_bytes


def _find_loader(build_dir):
    build = Path(build_dir) / "Build"
    if not build.is_dir():
        return None
    matches = sorted(p for p in build.iterdir() if p.name.endswith(".loader.js"))
    return matches[0] if len(matches) == 1 else None


def _find_framework_br(build_dir):
    build = Path(build_dir) / "Build"
    if not build.is_dir():
        return None
    matches = sorted(p for p in build.iterdir() if p.name.endswith(".framework.js.br"))
    return matches[0] if len(matches) == 1 else None


def harden_build(build_dir, *, window=24):
    """Apply universal storage and WebAudio hardening in-place on a copied WebGL build directory.

    Updates hash-named `*.loader.js` references in `index.html`, recompresses `*.framework.js.br`
    preserving the Unity Brotli marker, and refreshes `<build_dir>.json` manifest hashes if present.
    """
    build_dir = Path(build_dir)
    result = {
        "storageGuarded": False,
        "audioDecodeGuarded": False,
        "loaderChanged": False,
        "frameworkChanged": False,
    }

    loader_path = _find_loader(build_dir)
    if loader_path is not None:
        loader_text = loader_path.read_text(encoding="utf-8")
        guarded_loader, changed = guard_storage(loader_text)
        result["storageGuarded"] = (
            STORAGE_IDB_SAFE in guarded_loader or STORAGE_CACHES_SAFE in guarded_loader
        )
        if changed:
            body = guarded_loader.encode("utf-8")
            index_path = build_dir / "index.html"
            if re.fullmatch(r"[0-9a-f]{32}\.loader\.js", loader_path.name):
                updated_path = loader_path.with_name(hashlib.md5(body).hexdigest() + ".loader.js")
                updated_path.write_bytes(body)
                if updated_path != loader_path:
                    loader_path.unlink()
                    if index_path.is_file():
                        html = index_path.read_text(encoding="utf-8")
                        index_path.write_text(html.replace(loader_path.name, updated_path.name), encoding="utf-8")
            else:
                loader_path.write_bytes(body)
            result["loaderChanged"] = True

    fw_path = _find_framework_br(build_dir)
    fw_sha = None
    if fw_path is not None:
        fw_raw = subprocess.check_output(["brotli", "-d", "-c", fw_path])
        guarded_fw, changed = guard_audio_decode(fw_raw)
        result["audioDecodeGuarded"] = AUDIO_DECODE_SAFE in guarded_fw
        if changed:
            index_path = build_dir / "index.html"
            hashed_in_html = (
                re.fullmatch(r"[0-9a-f]{32}\.framework\.js\.br", fw_path.name)
                and index_path.is_file()
                and fw_path.name in index_path.read_text(encoding="utf-8")
            )
            if hashed_in_html:
                replace(build_dir, ".framework.js.br", guarded_fw, window=window)
            else:
                compressed = subprocess.check_output(
                    ["brotli", "-c", "-q", "11", "-w", str(window), "-C", MARKER],
                    input=guarded_fw,
                )
                fw_path.write_bytes(compressed)
            result["frameworkChanged"] = True
            fw_sha = sha(guarded_fw)

    manifest_path = Path(str(build_dir) + ".json")
    if manifest_path.is_file():
        info = json.loads(manifest_path.read_text())
        if fw_sha is not None and "framework" in info:
            info["framework"] = fw_sha
        info["hardening"] = result
        manifest_path.write_text(json.dumps(info, indent=2) + "\n")

    return result


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("build", type=Path, help="WebGL build directory to harden in-place")
    cli.add_argument("--window", type=int, default=24, choices=range(10, 25))
    args = cli.parse_args()
    print(json.dumps(harden_build(args.build, window=args.window), indent=2))
