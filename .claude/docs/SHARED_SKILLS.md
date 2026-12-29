# Shared skills

A game links each shared skill it uses: `ln -s ../../tools/framework/.claude/skills/<name> .claude/skills/<name>` (one link
per skill: a folder of skills nested under the project would load late and under a prefixed name). The name of the skill
and its `.claude/skills/<name>/...` paths stay as they are; its own skills sit next to the links. Edit a skill at its target
here, the tools do not write through a link. `update-framework` lists the shared skills a game has not linked (`status.sh`, `skills`)
and offers them; a refused one is written in `.claude/project-skills.md` § update-framework as `` Not linked: `<name>` ``. No values of a game in a skill: `.claude/project-skills.md` (targets, urls,
look), `.claude/code-audit.json` (folders of the dependency check, namespaces of the game), `.claude/control.json` (cluster, editor), `.claude/deploy-client.json` (targets of the client deploy), `.claude/webgl-cut.json` (WebGL WASM cut adapter, build hooks, symbol registry, budget), `.claude/override-packages` (registry and
patches); `${CLAUDE_PROJECT_DIR}` for absolute paths.

Cheap agents run in Claude Code on OpenCode Go: the profile `~/.claude-opencode` (the `clo` alias), never the profile of the
Anthropic subscription. In that profile every subagent runs on the model and effort of the session: a hook of the profile
drops the `model` / `effort` of an Agent call, so the per-step models of `orchestrate` apply only in the Anthropic profile. The subagents of the skill `audit-swarm` (`audit-scout`, `audit-verifier`, on the model of the session)
live in `.claude/skills/audit-swarm/agents`; its `install.sh`, run once per machine, links them into the user agents of that profile
(`~/.claude-opencode/agents`), so no project keeps an agents folder for them and the profile of the subscription never sees them.

Use Lightbox only for user-facing images. `lightbox-show` shows one preview (`--history` for unrelated entries).
For choices use `lightbox-pick` with separate files. Wait for JSON in the same turn and honor the note as well as
the selection. `--wait TICKET` recovers the answer during this desktop login even after a command disconnects.
`--ack TICKET` tells the desktop Stop hook the agent has read the result. Exit 3 is cancellation.
`tools/scripts/lightbox/install.sh --agents` installs the launchers, personal Codex and Antigravity rules and
hooks. Review the Codex Stop hook in `/hooks` and start new conversations. Codex uses CODEX_THREAD_ID,
Antigravity gets a LIGHTBOX_SESSION prefix at SessionStart. The hooks request one continuation for missed answers.
Run `python3 -m unittest discover -s tools/scripts/lightbox` for the picker tests.

For 3D comparisons, `visualize` passes individual model paths to `lightbox-pick` with the same labels and JSON answer
as image picks. Blender is a local dependency only for model files. The offline WebGL viewer ships in
`tools/scripts/lightbox/ui/renderer.min.js`. Rebuild it after changing `tools/scripts/lightbox/Source~/renderer.js`
with `npm ci && npm run build` in that directory.

## Unity processes

`control editor` and `control copy` own long-lived editors. They use the package's
session-scoped stdio bootstrap when available. Start one-off Unity processes through
`.claude/skills/control/control unity -- "$UNITY" ...`, even in tests and deployment scripts.
This preserves the executable's exit code and applies the user's `claude-control/editor.json`
graphics policy. Keep `-nographics` on jobs that already use the null renderer.
The `graphics` field of a running editor reports its launch arguments and Vulkan driver setting.
A `graphics_error` blocks automatic reuse of an incompatible editor without stopping it.
