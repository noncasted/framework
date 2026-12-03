"""Sessions of Claude Code read from their transcripts (~/.claude/projects/*/<id>.jsonl and <id>/subagents/*.jsonl).

A transcript only grows, so each file is parsed once and then from the offset it was read up to; the summary is cached in
~/.cache/claude-merge-check/transcripts. What a session gives: the folders it ran in with their branch, the files it
edited, its title and last prompt, the time of its last line, and whether it is alive now.
"""

import calendar
import glob
import hashlib
import json
import os
import re
import time
from dataclasses import dataclass, field

CLAUDE_DIR = os.path.expanduser(os.environ.get("MERGE_CHECK_CLAUDE_DIR", "~/.claude"))
CACHE_DIR = os.path.expanduser(os.environ.get("MERGE_CHECK_CACHE_DIR", "~/.cache/claude-merge-check"))
CACHE_VERSION = 4
EDIT_TOOLS = ("Edit", "Write", "MultiEdit", "NotebookEdit")
ACTIVE_SECONDS = 180  # a transcript written this recently belongs to a session that is still working
JOB_DONE = {"done", "failed", "error", "cancelled", "canceled", "stopped", "killed"}

_CWD = re.compile(r'"cwd":"((?:[^"\\]|\\.)*)"')
_BRANCH = re.compile(r'"gitBranch":"((?:[^"\\]|\\.)*)"')
_TIME = re.compile(r'"timestamp":"([^"]+)"')
_ABS_PATH = re.compile(r"(?<![\w.~$-])(/(?:[\w.@+-]+/?)+)")
_WRITES = re.compile(r"sed -i|(?<![\d&>])>>?(?!&)(?!\s*/dev/null)|\btee\b|\bmv\b|\bcp\b|\brm\b|\bpatch\b|git (?:apply|checkout|restore|mv|rm)|write_text|write_bytes|open\(|\.write\(")


@dataclass
class Session:
    id: str
    transcripts: list[str] = field(default_factory=list)
    title: str = ""
    last_prompt: str = ""
    first_time: float = 0.0
    last_time: float = 0.0
    places: set = field(default_factory=set)  # (cwd, branch)
    edited: set = field(default_factory=set)
    bash_paths: set = field(default_factory=set)  # paths Bash may have written; a folder (cd target) ends with /
    live: bool = False
    name: str = ""

    def active_at(self, epoch):
        return self.first_time - 60 <= epoch <= self.last_time + 300

    def label(self):
        return self.name or self.title or self.id[:8]


def parse_file(path):
    """The summary of one transcript, read incrementally through the cache."""
    stat = os.stat(path)
    cache_path = os.path.join(CACHE_DIR, "transcripts", hashlib.sha1(path.encode()).hexdigest() + ".json")
    data = None
    if os.path.exists(cache_path):
        with open(cache_path) as f:
            cached = json.load(f)
        if cached.get("version") == CACHE_VERSION and cached["offset"] <= stat.st_size:
            data = cached
    if data is None:
        data = {"version": CACHE_VERSION, "offset": 0, "title": "", "name": "", "last_prompt": "", "first_time": "", "last_time": "",
                "places": [], "edited": [], "bash_paths": []}
    if data["offset"] == stat.st_size:
        return data
    places = {tuple(p) for p in data["places"]}
    edited = set(data["edited"])
    bash_paths = set(data["bash_paths"])
    with open(path, "rb") as f:
        f.seek(data["offset"])
        chunk = f.read(stat.st_size - data["offset"])
    end = chunk.rfind(b"\n") + 1  # a line being written stays for the next read
    for raw in chunk[:end].splitlines():
        _parse_line(raw.decode("utf-8", "replace"), data, places, edited, bash_paths)
    data["offset"] += end
    data["places"] = sorted(places)
    data["edited"] = sorted(edited)
    data["bash_paths"] = sorted(bash_paths)
    os.makedirs(os.path.dirname(cache_path), exist_ok=True)
    tmp = cache_path + ".tmp"
    with open(tmp, "w") as f:
        json.dump(data, f)
    os.replace(tmp, cache_path)
    return data


def _parse_line(line, data, places, edited, bash_paths):
    head = line[:40]
    if head.startswith('{"type":"ai-title"'):
        data["title"] = json.loads(line).get("aiTitle", "")
        return
    if head.startswith('{"type":"agent-name"'):
        data["name"] = json.loads(line).get("agentName", "")
        return
    if head.startswith('{"type":"last-prompt"'):
        data["last_prompt"] = json.loads(line).get("lastPrompt", "")
        return
    if '"type":"user"' not in line and '"type":"assistant"' not in line:
        return
    cwd = _last(_CWD, line)
    if cwd is not None:
        places.add((json.loads(f'"{cwd}"'), json.loads(f'"{_last(_BRANCH, line) or ""}"')))
    stamp = _last(_TIME, line)
    if stamp:
        data["last_time"] = max(data["last_time"], stamp)
        data["first_time"] = min(data["first_time"] or stamp, stamp)
    if '"tool_use"' not in line or not any(f'"name":"{tool}"' in line for tool in (*EDIT_TOOLS, "Bash")):
        return
    message = json.loads(line).get("message", {})
    for block in message.get("content", []) if isinstance(message.get("content"), list) else []:
        if block.get("type") != "tool_use":
            continue
        tool_input = block.get("input", {})
        if block.get("name") in EDIT_TOOLS:
            target = tool_input.get("file_path") or tool_input.get("notebook_path")
            if target:
                edited.add(os.path.normpath(target))
        elif block.get("name") == "Bash":
            bash_paths.update(_bash_paths(tool_input.get("command", "")))


def _bash_paths(command):
    """Where a shell command may have written: the cd targets (later relative writes land there) and, when the command
    looks like a write, every absolute path in it. A guess: it marks files as probably edited, never as certainly."""
    paths = set()
    for match in re.finditer(r"(?:^|[;&|(]\s*)cd\s+['\"]?(/[^\s'\";&|)]+)", command):
        paths.add(os.path.normpath(match.group(1)) + "/")  # a folder: the files below it count
    if _WRITES.search(command):
        paths.update(os.path.normpath(m.group(1)) for m in _ABS_PATH.finditer(command))
    return {p for p in paths if p.rstrip("/").count("/") >= 3}  # /, /projects, /projects/x are no evidence


def _last(pattern, line):
    found = None
    for found in pattern.finditer(line):
        pass
    return found.group(1) if found else None


def _iso_to_epoch(stamp):
    if not stamp:
        return 0.0
    return float(calendar.timegm(time.strptime(stamp[:19], "%Y-%m-%dT%H:%M:%S")))


def session_files(days):
    """Transcripts written within the last days, grouped by session id (the subagents of a session go with it)."""
    horizon = time.time() - days * 86400
    groups = {}
    root = os.path.join(CLAUDE_DIR, "projects")
    for path in glob.glob(os.path.join(root, "*", "*.jsonl")) + glob.glob(os.path.join(root, "*", "*", "subagents", "*.jsonl")):
        if os.path.getmtime(path) < horizon:
            continue
        parts = path[len(root) + 1:].split(os.sep)
        session_id = parts[1] if len(parts) == 4 else parts[1].removesuffix(".jsonl")
        groups.setdefault(session_id, []).append(path)
    return groups


def load_session(session_id, paths, live):
    session = Session(session_id, transcripts=sorted(paths))
    for path in session.transcripts:
        data = parse_file(path)
        if "/subagents/" not in path:
            session.title = data["title"] or session.title
            session.name = data["name"] or session.name
            session.last_prompt = data["last_prompt"] or session.last_prompt
        session.places |= {tuple(p) for p in data["places"]}
        session.edited |= set(data["edited"])
        session.bash_paths |= set(data["bash_paths"])
        session.last_time = max(session.last_time, _iso_to_epoch(data["last_time"]))
        first = _iso_to_epoch(data["first_time"])
        session.first_time = min(session.first_time or first, first) if first else session.first_time
    recent = any(time.time() - os.path.getmtime(p) < ACTIVE_SECONDS for p in session.transcripts)
    info = live.get(session_id)
    session.live = recent or info is not None
    if info:
        session.name = info or session.name
    return session


def load_sessions(days):
    live = live_sessions()
    return [load_session(sid, paths, live) for sid, paths in session_files(days).items()]


def load_one(transcript_path):
    """The session of a hook: its transcript and the transcripts of its subagents."""
    session_id = os.path.basename(transcript_path).removesuffix(".jsonl")
    subagents = glob.glob(os.path.join(transcript_path.removesuffix(".jsonl"), "subagents", "*.jsonl"))
    paths = [transcript_path] if os.path.exists(transcript_path) else []
    return load_session(session_id, paths + subagents, {})


def live_sessions():
    """Session id -> name of the interactive sessions with a running process and of the background jobs not finished."""
    result = {}
    for path in glob.glob(os.path.join(CLAUDE_DIR, "sessions", "*.json")):
        try:
            with open(path) as f:
                info = json.load(f)
            os.kill(int(info["pid"]), 0)
        except (OSError, ValueError, KeyError):
            continue
        result[info["sessionId"]] = info.get("name", "")
    for path in glob.glob(os.path.join(CLAUDE_DIR, "jobs", "*", "state.json")):
        try:
            with open(path) as f:
                state = json.load(f)
        except (OSError, ValueError):
            continue
        if state.get("state") in JOB_DONE:
            continue
        transcript = state.get("linkScanPath") or ""
        if transcript:
            result.setdefault(os.path.basename(transcript).removesuffix(".jsonl"), "")
    return result
