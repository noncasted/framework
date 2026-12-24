"""One private, resumable answer per picker, retained for the desktop login."""
import json
import os
import re
import tempfile
import time
from pathlib import Path


def directory():
    return Path(os.environ["XDG_RUNTIME_DIR"]) / "lightbox-answers"


def create():
    folder = directory()
    folder.mkdir(mode=0o700, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=folder, delete=False, mode="w") as file:
        json.dump({"pid": os.getpid()}, file)
        return Path(file.name).name


def finish(ticket, answer):
    target = directory() / ticket
    temporary = target.with_suffix(".tmp")
    temporary.write_text(json.dumps(answer, ensure_ascii=False))
    temporary.replace(target)


def wait(ticket):
    if not re.fullmatch(r"[a-zA-Z0-9_-]+", ticket):
        raise SystemExit("lightbox-pick: invalid ticket")
    path = directory() / ticket
    if not path.is_file():
        raise SystemExit(f"lightbox-pick: unknown ticket {ticket}")
    while True:
        state = json.loads(path.read_text())
        if "pid" not in state:
            return state
        if not Path(f"/proc/{state['pid']}").exists():
            # The window may have committed the answer just before exiting.
            state = json.loads(path.read_text())
            if "pid" in state:
                return {"cancelled": "window exited without an answer"}
            return state
        time.sleep(0.25)
