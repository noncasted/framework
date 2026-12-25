---
name: deploy-client
description: Test, build and upload the Unity WebGL client of the game in one background run of tools/framework/tools/scripts/deploy-client.sh - the local tests (tools/scripts/run-tests.sh) and one batchmode Unity build per target (.claude/deploy-client.json) run in parallel, each in its own reflink copy of the working tree, with submodule stripping and checks; the uploads to the Coolify host (tools/scripts/deploy-webgl.sh) follow only when everything passed. The open Unity editor is not used. Use when the user runs /deploy-client or asks to build and deploy the web client or the Telegram build, ship the WebGL build, or update the client on Coolify ("задеплой клиент", "залей клиент", "залей веб билд", "залей телеграм билд", "залей фронт", "деплой клиента", "деплой телеграма").
---

# Deploy Client

One script does the whole run: `tools/framework/tools/scripts/deploy-client.sh`, from the root of the game. It takes a
reflink snapshot of the working tree (uncommitted edits, `tools/framework` and `client/Library` included), runs the
tests of the game in it and, at the same time, one batchmode Unity per target, each in its own reflink copy of the
snapshot; checks every build; uploads target after target only when the tests and every check passed; deletes the copies.
The open editor of the user is not touched - no MCP, no profile switch, no handover to other sessions. The scheme of the
run, the json, the environment and the exit codes are in the comment at the top of the script.

Why copies: Unity's incremental build (Bee) deletes the output of the previous build when the next one writes to another
folder, so the build of one target strips the payload of another (an `index.html` shipped without its wasm). Each target
builds in its own copy and uploads from it, so no build sees the output of another.
A passed build leaves its `client/Library` (without `Bee` and the stripping backups) in
`/var/tmp/<game>-deploy-client.<key of the tree>.<target>`; the next build of that target from the same tree starts from it
when it is newer than the Library of the tree, so a tree without its own editor (a worktree) does not import again in every
build what came since its Library was last updated.

The game describes itself in `.claude/deploy-client.json`: the tests and deploy scripts, the targets (name, build
profile, output, arguments of the deploy script, what `index.html` must or must not hold, files the output must hold),
the pairs of template files that must be byte-equal. A target that is not in the json does not exist: stop and say so.
The urls, credentials, the backend baked into the build and the notes for people are in `.claude/project-skills.md`
§ deploy-client. Without the json the script exits 2: stop and say the game has to add it.

Invoking this skill is the user's go-ahead for the uploads - do not ask again. Never upload a build that was not produced
by this run, and never one from a tree whose tests fail: the script enforces both (failed tests kill the builds of the
run, nothing is uploaded).

## Arguments

DEPLOY below is the `deploy` script of the json, ARGS(t) the `deployArgs` of target t (pixel-swarm:
`tools/scripts/deploy-webgl.sh` and `--target web`).

| Argument | What runs |
|----------|-----------|
| none | `deploy-client.sh`: tests + every target of the json, in its order |
| `<target>` ... | `deploy-client.sh <target> ...`: tests + those targets |
| `--platforms=<t>&<t>...` (also `,` or `+` between them) | `deploy-client.sh '--platforms=<t>&<t>'`: the same as the targets one by one (quote it, `&` is a shell operator); mixes with positional targets, a target named twice runs once. Each name is a target of the json (`website&telegram&steam` only where the json has those) |
| `--notest` / `skip-tests` (with any of the above) | `deploy-client.sh [targets] --notest`: no tests |
| `--no-deploy` (with any of the above) | `deploy-client.sh [targets] --no-deploy`: tests, builds and checks, no upload (a dry run, or a measure of the times) |
| `--perf-gate` (with any of the above) | `deploy-client.sh [targets] --perf-gate`: runs `web-bench/gate/perf_gate.py check` on each built target before upload; aborts upload on non-zero exit |
| `--perf-gate-strict` (with any of the above) | implies `--perf-gate` and passes `--strict` to `perf_gate.py` (treats WARN as FAIL, exit 1) |
| a target with `"upload": false` in the json | built, checked and kept in `<root>/<output>` (with `--no-deploy` too), never uploaded, needs no `deployArgs` (a portal that takes the files by hand: CrazyGames) |
| `--list [t]` | only `DEPLOY ARGS(t) --list` (every target when none is given; a target with `"upload": false` is skipped), then report |
| `--rollback <t> <tag>` | only `DEPLOY ARGS(t) --rollback <tag>`, then report. The target is required: tags of the targets look alike |

`--notest` only when the user typed it (or `skip-tests`) in this request - never on your own, not even to save time or
after a failing test run. `--list` and `--rollback` never run the tests or a build.

## Step 1 - Preflight

Read `.claude/deploy-client.json` and run, in parallel, `DEPLOY ARGS(t) --list` for every target of this run.

- `--list` proves the SSH credentials work before minutes of tests and builds. If it fails, stop and report (the
  credentials are in `.claude/project-skills.md`). `(no releases yet)` is fine: the target was never deployed.
- Remember the live tag of each target: the report gives it as the rollback target.

The checks of the game itself are hooks of the json, run by the script, not by you: `preflight` before the snapshot (with
`--notest` too: what must hold for any upload, it may regenerate a derived file of the tree) and `beforeUpload` after the
builds passed, before the first upload (it may wait, for a backend going out; not run with `--no-deploy`). A failed hook
stops the run, nothing is uploaded. A hook gets `DEPLOY_TARGETS` (the targets of the run for `preflight`, those about
to be uploaded for `beforeUpload`), so a check of one host can skip itself for a target that does not use it. What the
hooks of a game check is in `.claude/project-skills.md` § deploy-client.

## Step 2 - Run

From the root of the game, in the background (`run_in_background`), then wait for the notification - do not poll, do not
sleep:

```bash
tools/framework/tools/scripts/deploy-client.sh [targets] ['--platforms=<t>&<t>'] [--notest] [--no-deploy] [--perf-gate] [--perf-gate-strict]
```

A full run takes several minutes (the longest build plus the uploads). Environment, only when needed:

- `FRAMEWORK_SOURCE=<dir>` - `tools/framework` of the snapshot from that folder: deploy a change of the framework before
  the pointer of the submodule moves (only when the user or the task says so).
- `KEEP_COPY=1` - keep the copies (path printed at the end) to look into a failed build; delete them by hand afterwards,
  each is a full tree.
- `UNITY_BUILD_SLOTS`, `UNITY_BUILD_MIN_FREE_GB`, `UNITY_BUILD_MEM_WAIT`, `UNITY_BUILD_TIMEOUT` - see the script; leave
  the defaults unless the user asks.

The `checks <t>` stage (`tools/scripts/deploy-client/verify.sh`) also checks the content bundles of the build (the
`ContentBundle` assets, `CONTENT.md`): `Library/ContentShipped` of the copy written by this run, every file of it in
`StreamingAssets/Content` of the output exactly as shipped or preloaded into the `.data`, named by the catalog inside the
`.data` (unpacked with `brotli`, which must be installed: without it the check fails; the catalog is in `data.unity3d`, a UnityFS
archive of LZ4 blocks, which `deploy-client/webdata.py` unpacks for the search), each a bundle (`UnityFS`, a `.gz`
unpacking into one), no file of another build next to them. Its detail is `content N bundle files (P preloaded, B bytes
shipped)`. A failure here is a broken build: report it, do not upload by hand.

Never pass `FORCE=1` and never work around a refusal of the deploy script: it refuses a build whose `build-guid.txt` is
already live (`FORCE=1` only when the user asked for a redeploy of the same build), a web build on the telegram target and
the other way round, an `index.html` that references a missing `Build/*` payload. Report the refusal.

## Step 3 - Outcome

The script ends with `==== deploy-client summary ====`: a table stage / result / seconds / details (`preflight`,
snapshot, copies, tests, `build <t>`, `checks <t>`, `before upload`, `deploy <t>`; the hooks only when the json has them), the total time and memory, `Logs: <folder>` and `DEPLOY-CLIENT PASSED`
or `DEPLOY-CLIENT FAILED`. Logs (default `/tmp/<game>-deploy-client/<time>/`): `preflight.log`, `before-upload.log`, `snapshot.log`, `tests.log` and `tests/` (with `tests/report.md` when the tests of the game write one: the steps of the test run and the Unity EditMode tests per assembly),
`build-<t>.log` (Unity) and `build-<t>.out`, `deploy-<t>.log`, `deploy-<t>-list.log`.

- Exit 0 - everything passed and every target was uploaded, `--list` names the new tag as current.
- Exit 1 - a stage failed, the summary says which. A failed `preflight`: nothing was built; a failed `before upload`:
  the builds passed, nothing was uploaded - report its last line. Failed tests: the script prints the failed tests and the summary of the
  test run, nothing was built to the end or uploaded. A failed build, check, or `perf-gate <t>`: nothing was uploaded (note: `perf-gate` exits `1` on regression FAIL, `2` on config/baseline error, `3` on noisy host). A failed upload:
  the targets before it stay deployed, the rest were not uploaded - report which.
- Exit 2 - bad arguments or `.claude/deploy-client.json` (an unknown target, a missing field): fix the call or report the
  json, do not edit the script.

Do not fix the tests, do not rerun with `--notest`, do not retry a build on your own - the user decides. The `wasm-ld`
heap-corruption abort in LTO is random (`WEBGL_TROUBLESHOOTING.md` B4 of the framework docs): say so in the report and let the user decide on a
rerun. `low memory`: the tests refuse with less than 8 GB available, a build fails after `UNITY_BUILD_MEM_WAIT` seconds
below `UNITY_BUILD_MIN_FREE_GB` - report it, the user may close something and rerun. `Waiting for a free build slot` /
`Waiting for memory` in `build-<t>.out` is normal: other builds on the machine hold the slots; the run goes on by itself.

## Step 4 - Report

Tell the user, in Russian, from the summary:

- the tests: passed with the totals per suite (the test summary the script printed) and the Unity EditMode tests per
  assembly from `<Logs>/tests/report.md` when it is there (a short table: assembly, total, passed, failed), or "skipped by `--notest`", or
  the failed tests and the log folder
- per target: the tag and the size uploaded, the url (`URL: ...` from `deploy-<t>.log` when `PUBLIC_URL` is set in
  `deploy.env`; otherwise the url of `.claude/project-skills.md`; a Telegram Mini App link is the one BotFather has, with the
  trailing slash), and the rollback command `DEPLOY ARGS(t) --rollback <tag>` with the live tag of step 1 (none for a
  first deploy)
- once: the stripping of the `checks <t>` rows (backup folder, number of submodules, bytes; the names are the
  `SubmodulesToStrip` of the stripping settings of the game), whether `deploy-<t>.log` has `nginx.conf changed` (then the
  web service needs a restart in Coolify; until then a path served by it may still show the old config), the total time
  and the log folder

- the `preflight` detail when it changed the tree (a regenerated file): name the file and offer to commit it

The builds do not change the working tree (they reserialize assets in their copies only); only a `preflight` may, and its
detail says so.
