"""Apply opt-in Unity WebGL release patches to a copy of a cut player."""

import argparse
import hashlib
import json
import re
from pathlib import Path

from harden import guard_audio_decode
from player import copy_build, file, read, replace, sha
from strip_telemetry import portal_loader, strip_telemetry

ENTRY = b"function WebContentFetchQueued(url,init,check){"
SUFFIX = ".framework.js.br"


def retry_scene(framework, names):
    if not names or not all(re.fullmatch(r"[a-zA-Z0-9_-]+", name) for name in names):
        raise ValueError("Expected scene bundle names")
    if framework.count(ENTRY) != 1 or b"async function fetchScene(" in framework:
        raise ValueError("Unexpected or already patched content queue")
    start = framework.index(ENTRY)
    call = b"return fetch(url,init).then("
    end = framework.index(b".finally(WebContentFetchFree)", start)
    if framework.count(call, start, end) != 1:
        raise ValueError("Unknown web content queue")
    helper = Path(__file__).with_name("retry_scene.js").read_bytes()
    choose = (
        rb"return (/\/StreamingAssets\/Content\/(?:" + "|".join(names).encode() + rb")\.scenes\.[a-f0-9]{32}\.bundle\.gz(?:[?#]|$)/"
        b".test(url)?fetchScene:fetch)(url,init).then("
    )
    queue = framework[start:end].replace(call, choose)
    return framework[:start] + queue.replace(ENTRY, ENTRY + helper) + framework[end:]


def tune_heap_growth(framework, percent):
    if type(percent) is not int or not 1 <= percent < 20:
        raise ValueError("Expected a reduced growth percentage from 1 to 19")
    # Unity 7000.0.0b1 emits the geometric growth factor in the JS runtime.
    # Preserve the requested size, growth cap and fallback tries, reserving less spare space.
    original = b"oldSize*(1+.2/cutDown)"
    if framework.count(original) != 1:
        raise ValueError("Check Unity heap growth code before packaging this player")
    return framework.replace(original, f"oldSize*(1+.{percent:02d}/cutDown)".encode())


def build(source, target, *, scenes=(), heap_growth=None, telemetry=False, portal=False,
          template=None, content_patch=None):
    if portal and not telemetry:
        raise ValueError("Portal reporting requires strip telemetry")
    manifest = Path(str(source) + ".json")
    result = Path(str(target) + ".json")
    if result.exists():
        raise FileExistsError(result)
    info = json.loads(manifest.read_text())
    if sha(read(source, ".wasm.br")) != info["wasm"]:
        raise ValueError("Wrong source manifest")
    framework = read(source, SUFFIX)
    if content_patch:
        framework, metadata = content_patch(source / "StreamingAssets/Content", framework)
        info.update(metadata)
    if scenes:
        framework = retry_scene(framework, scenes)
    framework, _ = guard_audio_decode(framework)
    release = info["kind"] in ("trap", "bare")
    if release and heap_growth is not None:
        framework = tune_heap_growth(framework, heap_growth)
        info["heapGrowthPercent"] = heap_growth
    if release and telemetry:
        html, framework = strip_telemetry((source / "index.html").read_text(), framework,
                                          file(source, ".wasm.br").name.split(".")[0])
        if portal:
            body = portal_loader(html, file(source, ".loader.js").read_text(), template).encode()
    copy_build(source, target)
    if release and telemetry:
        if portal:
            loader = file(target, ".loader.js")
            updated = loader.with_name(hashlib.md5(body).hexdigest() + ".loader.js")
            updated.write_bytes(body)
            loader.unlink()
            html = html.replace(loader.name, updated.name)
            info["portalLoader"] = sha(body)
        (target / "index.html").write_text(html)
        info["stripTelemetry"] = True
    replace(target, SUFFIX, framework)
    info.update(framework=sha(framework), retryScene=bool(scenes))
    with result.open("x") as out:
        json.dump(info, out, indent=2)
        out.write("\n")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path)
    cli.add_argument("target", type=Path)
    cli.add_argument("--scene", dest="scenes", action="append", default=[])
    cli.add_argument("--heap-growth", type=int)
    cli.add_argument("--telemetry", action="store_true")
    cli.add_argument("--portal", action="store_true")
    cli.add_argument("--template", type=Path)
    build(**vars(cli.parse_args()))
