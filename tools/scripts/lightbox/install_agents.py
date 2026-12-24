"""Install personal Lightbox rules and hooks without replacing unrelated settings."""
import json
import os
import shlex
import shutil
from pathlib import Path

here = Path(__file__).resolve().parent
home = Path.home()
codex = Path(os.environ.get("CODEX_HOME", home / ".codex"))
google = home / ".gemini/config"
script = home / ".local/lib/lightbox/agent_hook.py"
script.parent.mkdir(parents=True, exist_ok=True)
shutil.copyfile(here / script.name, script)
command = "python3 -I " + shlex.quote(str(script))
rules = (here / "agent-rules.md").read_text()


def update(path, edit):
    path.parent.mkdir(parents=True, exist_ok=True)
    old = path.read_text() if path.exists() else ""
    new = edit(old)
    if new != old:
        path.write_text(new)
        print(path)


def add_rules(old):
    start, end = "<!-- lightbox:start -->", "<!-- lightbox:end -->"
    block = f"{start}\n{rules}{end}\n"
    if start in old:
        before, after = old.split(start, 1)
        return before + block + after.split(end, 1)[1].removeprefix("\n")
    return old + ("\n\n" if old else "") + block


def add_hooks(old, anti):
    data = json.loads(old or "{}")
    handler = {"type": "command", "command": command}
    if anti:
        data["lightbox"] = {"SessionStart": [handler], "Stop": [handler]}
    else:
        stops = data.setdefault("hooks", {}).setdefault("Stop", [])
        group = {"hooks": [handler]}
        if group not in stops:
            stops.append(group)
    return json.dumps(data, ensure_ascii=False, indent=2) + "\n"


update(codex / "AGENTS.md", add_rules)
update(google / "rules/lightbox.md", lambda _: "---\ntrigger: always_on\n---\n" + rules)
for folder in (codex, google):
    update(folder / "hooks.json", lambda old: add_hooks(old, folder == google))
print("Review the Lightbox Stop hook in Codex /hooks. Start new chats to load the rules.")
