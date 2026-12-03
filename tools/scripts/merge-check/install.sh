#!/bin/bash
# Install merge-check for every project of this machine: the command into ~/.local/bin, the skill into ~/.claude/skills,
# the Stop / SessionEnd / SessionStart hooks into ~/.claude/settings.json. Safe to run again.
set -euo pipefail

here=$(dirname "$(readlink -f "$0")")
bin="$HOME/.local/bin"
skills="$HOME/.claude/skills"
settings="$HOME/.claude/settings.json"

command -v notify-send >/dev/null || echo "install.sh: notify-send not found: SessionEnd cannot show its notification" >&2

mkdir -p "$bin" "$skills"
ln -sfn "$here/merge-check" "$bin/merge-check"
echo "$bin/merge-check -> $here/merge-check"
ln -sfn "$here/skill" "$skills/merge-check"
echo "$skills/merge-check -> $here/skill"

python3 -I - "$settings" <<'PY'
import json, os, sys

path = sys.argv[1]
settings = json.load(open(path)) if os.path.exists(path) else {}
hooks = settings.setdefault("hooks", {})
wanted = {
    "Stop": ("merge-check hook stop", 30, None),
    "SessionEnd": ("merge-check hook end", 30, None),
    "SessionStart": ("merge-check hook start", 60, "startup|resume"),
}
for event, (command, timeout, matcher) in wanted.items():
    groups = hooks.setdefault(event, [])
    if any(h.get("command") == command for g in groups for h in g.get("hooks", [])):
        continue
    group = {"matcher": matcher} if matcher else {}
    group["hooks"] = [{"type": "command", "command": command, "timeout": timeout}]
    groups.append(group)
    print(f"{path}: {event} -> {command}")
tmp = path + ".tmp"
with open(tmp, "w") as f:
    json.dump(settings, f, indent=2, ensure_ascii=False)
    f.write("\n")
os.replace(tmp, path)
PY
