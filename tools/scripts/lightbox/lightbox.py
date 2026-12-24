#!/usr/bin/env python3
"""Lightbox (Лайтбокс): the media viewer and visual picker for desktop and terminal agents.

  lightbox.py show --from TEXT [--history] <path>...          add media to the viewer, each captioned with its origin
  lightbox.py show --hook                         read a PostToolUse(Read) JSON from stdin
  lightbox.py pick --title T --from TEXT [--delay MS] "A=<path>:<caption>" ...
                                                  show a grid of variants, block until the user answers, print JSON
  lightbox.py pick --wait TICKET                 resume a pick or read its saved answer
  lightbox.py app ...                             the window itself (started by the commands above)
  lightbox.py debug eval <js> | snapshot <png>    drive the window from a script (checks)

A shown image or a variant is a PNG / JPEG / GIF / WebP / SVG, a video (MP4 / WebM / MOV / MKV),
a 3D model (BLEND / GLB / glTF / FBX / OBJ / STL / PLY, requires Blender), a sound (MP3 / WAV /
OGG / Opus / FLAC / M4A, shown as its waveform over a spectrogram) or, for a variant only, a folder of frame PNGs (played
at --delay ms). GIFs, videos and folders of frames play on one timeline with a slider as long as the longest of them:
a shorter one stops on its last frame until the timeline starts over. Videos play with sound in the viewer and the
large view. In a grid, the first video with sound is audible; use the speaker buttons to switch tracks or mute the
current one. A sound has a player of its own under its picture (play / pause, a position slider and shared volume),
repeats and starts on demand. The large view of a variant goes on from the same moment.
Drag a model to orbit, middle-drag to pan, wheel to zoom, 0 to reset. Grid cameras are linked by default.
The pick prints {"selected": ["B", "D"], "note": "..."} and exits 0 (an empty "selected" with a note: none of them fits,
the note says why); a cancelled pick prints
{"cancelled": "<reason>"} and exits 3.

The window lives on the workspace of the terminal that runs the session, takes no focus, and quits when the terminal
does. Every image is snapshotted into $XDG_RUNTIME_DIR/lightbox-<terminal pid>/ when shown, so later edits of the
file do not change what the history shows.

Files: session.py finds the terminal and talks to its window (starting it when needed), window.py is the window,
store.py the snapshots and the history, media.py decodes GIFs and probes videos (ffmpeg), ui/ the page. install.sh links lightbox-show and lightbox-pick into ~/.local/bin.
"""
import argparse
import json
import os
import string
import sys
from pathlib import Path

import tickets
from agent_hook import marker
from media import AUDIO_SUFFIXES, VIDEO_SUFFIXES
from models import MODEL_SUFFIXES
from session import request

IMAGE_SUFFIXES = {".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg", ".tif", ".tiff"}
EXIT_CANCELLED = 3


def image_path(text):
    path = Path(text).expanduser()
    if not path.exists():
        raise SystemExit(f"lightbox: no such file: {text}")
    path = path.resolve()
    if path.is_dir():
        frames = sorted(p for p in path.iterdir() if p.suffix.lower() == ".png")
        if not frames:
            raise SystemExit(f"lightbox: no png frames in {text}")
    elif path.suffix.lower() not in IMAGE_SUFFIXES | VIDEO_SUFFIXES | AUDIO_SUFFIXES | MODEL_SUFFIXES:
        raise SystemExit(f"lightbox: unsupported media file: {text}")
    return str(path)


def command_show(args):
    if args.hook:
        payload = json.load(sys.stdin)
        # Subagents read images for their own checks; only the main session pops up.
        if payload.get("agent_id"):
            return
        path = payload.get("tool_input", {}).get("file_path", "")
        if Path(path).suffix.lower() not in IMAGE_SUFFIXES or not Path(path).is_file():
            return
        items = [{"path": str(Path(path).resolve()), "from": "Read tool (Claude looked at the file)"}]
    else:
        if not args.paths:
            raise SystemExit("usage: lightbox-show --from '<where the media came from>' <path>...")
        if len(args.paths) > 1 and not args.history:
            raise SystemExit("lightbox-show: for multiple images use lightbox-pick --title 'Выбор' --from 'source' "
                             "A.png B.png and wait for JSON. For unrelated history entries use --history.")
        if not args.source:
            raise SystemExit("lightbox-show: --from is required: say where the media came from "
                             "(the tool, scene, script or URL that produced it), e.g. "
                             "--from 'Unity Play, scene Arena, camera Main'")
        items = [{"path": image_path(p), "from": args.source} for p in args.paths]
        for item in items:
            if Path(item["path"]).is_dir():
                raise SystemExit("lightbox-show: a folder of frames is a variant of lightbox-pick, "
                                 "show a GIF instead")
    answer = request({"cmd": "show", "items": items})
    if "error" in answer:
        raise SystemExit(f"lightbox-show: {answer['error']}")


def parse_variant(index, text):
    label = string.ascii_uppercase[index] if index < 26 else str(index + 1)
    if "=" in text.split(":", 1)[0]:
        label, text = text.split("=", 1)
    path, _, caption = text.partition(":")
    return {"label": label, "path": image_path(path), "caption": caption}


def command_pick(args):
    session = os.environ.get("CODEX_THREAD_ID") or os.environ.get("LIGHTBOX_SESSION")
    if (args.wait or args.ack) and (args.variants or args.title or args.source):
        raise SystemExit("usage: lightbox-pick (--wait | --ack) TICKET")
    if args.ack:
        if not session:
            raise SystemExit("lightbox-pick: no desktop session")
        path = marker(session)
        if not path.exists() or path.read_text() != args.ack:
            raise SystemExit("lightbox-pick: no matching pending ticket")
        state = json.loads((tickets.directory() / args.ack).read_text())
        if "pid" in state and Path(f"/proc/{state['pid']}").exists():
            raise SystemExit("lightbox-pick: still waiting for the user")
        path.unlink()
        return
    if args.wait:
        ticket = args.wait
    else:
        if session and marker(session).exists():
            pending = marker(session).read_text()
            raise SystemExit(f"lightbox-pick: read the previous choice first: lightbox-pick --wait {pending}")
        ticket = open_pick(args)
        if session:
            marker(session).write_text(ticket)
    print(f"Waiting for Lightbox. Do not finish the turn. If interrupted: lightbox-pick --wait {ticket}",
          file=sys.stderr, flush=True)
    answer = tickets.wait(ticket)
    print(json.dumps(answer, ensure_ascii=False), flush=True)
    if session and marker(session).exists() and marker(session).read_text() == ticket:
        print(f"After reading the answer run: lightbox-pick --ack {ticket}", file=sys.stderr)
    if "cancelled" in answer:
        sys.exit(EXIT_CANCELLED)


def open_pick(args):
    if not args.title or not args.variants:
        raise SystemExit("usage: lightbox-pick --title TITLE --from SOURCE A.png B.png")
    if not args.source:
        raise SystemExit("lightbox-pick: --from is required: where the variants came from "
                         "(the generator, render setup or script)")
    items = [parse_variant(i, v) for i, v in enumerate(args.variants)]
    labels = [item["label"] for item in items]
    if len(set(labels)) != len(labels):
        raise SystemExit(f"lightbox-pick: duplicate labels: {labels}")
    answer = request({"cmd": "pick", "title": args.title, "from": args.source, "delay": args.delay, "items": items})
    if "error" in answer:
        raise SystemExit(f"lightbox-pick: {answer['error']}")
    return answer["ticket"]


def command_debug(args):
    if args.action == "eval":
        answer = request({"cmd": "eval", "script": args.value})
    else:
        answer = request({"cmd": "snapshot", "path": str(Path(args.value).resolve())})
    if "error" in answer:
        raise SystemExit(f"lightbox: {answer['error']}")


def command_app(args):
    from window import App
    App(args).run()


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)

    show = commands.add_parser("show")
    show.add_argument("--from", dest="source", help="where the media came from")
    show.add_argument("--history", action="store_true", help="multiple independent viewer entries")
    show.add_argument("--hook", action="store_true", help="read a PostToolUse(Read) JSON from stdin")
    show.add_argument("paths", nargs="*")
    show.set_defaults(handler=command_show)

    pick = commands.add_parser("pick")
    action = pick.add_mutually_exclusive_group()
    action.add_argument("--wait", help="resume a pick by ticket")
    action.add_argument("--ack", help="confirm the agent has read the JSON answer")
    pick.add_argument("--title", help="what is being chosen")
    pick.add_argument("--from", dest="source", help="where the variants came from")
    pick.add_argument("--delay", type=int, default=100, help="ms per frame of a folder of frames")
    pick.add_argument("variants", nargs="*", help='"A=<path>:<caption>" (the label is optional: A, B, C... by order)')
    pick.set_defaults(handler=command_pick)

    debug = commands.add_parser("debug")
    debug.add_argument("action", choices=["eval", "snapshot"])
    debug.add_argument("value")
    debug.set_defaults(handler=command_debug)

    app = commands.add_parser("app")
    app.add_argument("--app-id", required=True)
    app.add_argument("--socket", required=True)
    app.add_argument("--cache", required=True)
    app.add_argument("--monitor-size", required=True)
    app.add_argument("--terminal-pid", type=int)
    app.set_defaults(handler=command_app)

    args = parser.parse_args()
    args.handler(args)


if __name__ == "__main__":
    main()
