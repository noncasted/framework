---
name: merge-check
description: Find the work of Claude Code sessions of this repository that never reached main - branches and worktrees with commits not in main, a detached HEAD with lost commits, files edited and left uncommitted - tell which session left each and whether it still runs, and merge the work of the closed sessions into main. Use when the user runs /merge-check, asks whether all sessions merged their work, what was not merged or committed, to collect forgotten work, or when the SessionStart hook reported unmerged work ("мерж чек", "проверь невлитое", "что не влито", "собери правки сессий", "забытые сессии", "влей всё в main").
---

# merge-check

The user runs 5-10 sessions at once, some in worktrees or branches, and closes terminals without checking that the
work reached main. This skill finds what is left and merges it. Tool: `merge-check` (in `~/.local/bin`, sources in
`/projects/framework/tools/scripts/merge-check`).

## 1. Scan

```bash
merge-check scan [--days 14]          # the report; --json for the same as data
```

The target is the branch of the main worktree (`main`; `git config merge-check.target <branch>` overrides it, e.g. `v2`).
Items, grouped by state:
- `branch` - a local branch (of a worktree, a loose one, `copy/<copy>/<branch>` of `control`) with commits whose patch the
  target lacks (`git cherry`: rebased or cherry-picked commits count as merged);
- `detached` - a worktree on a detached HEAD with commits no branch holds (lost when the worktree goes);
- `files` - uncommitted files of a worktree, the main one included, under the session that wrote them: `правлены` by the
  Edit / Write tools for sure, `вероятно` by its Bash commands (cd into the folder, a path in a write) - the session that
  was active when the file last changed.

States: `НЕ ВЛИТО, сессии закрыты` is the target of this skill; `В РАБОТЕ` - a session still runs (a process in
`~/.claude/sessions` or a background job not done, or a transcript written in the last 3 minutes): never touch it, its
agent owns it; `БЕЗ СЕССИИ` - nothing of the last N days touched it (old branches, files without a known author; `возможно`
names sessions that touched those files earlier). Copies of `control` keep uncommitted work in `refs/copies/<copy>/wip`:
`control copy list` of that project shows what is not delivered.

## 2. Understand each closed item

For each item of the closed sessions, before merging:
- read the commits (`git log --stat <target>..<branch>`) or the diff of the files;
- read the end of the session: its last prompt is in the report; the last messages are in the transcript
  (`merge-check scan --json` gives `transcript`; `tail -c 20000 <transcript> | grep -o '"text":"[^"]*"' | tail -5`).

Do not merge when the session ended with the work rejected or abandoned ("не надо", "откати", a failed experiment, a
WIP commit marked as not compiling) or when the commits are a deploy mirror or a release branch: list such items with the
reason and ask the user once (AskUserQuestion) whether to merge, leave or ignore them for good. Everything else of the
closed sessions is merged without asking: that is what the user asked this skill for.

## 3. Merge

Work in the main worktree, which stays on the target branch. It may hold uncommitted files of live sessions: never stash,
reset, checkout or commit them; stage only paths of the item being handled.

1. **Uncommitted files of a closed session in its own worktree**: commit them there first with the conventions of the
   `commit` skill of the project (`git -C <worktree> add <files>`, a message from what the diff does), then merge the branch.
   Skip build output, logs and scratch (`.build/`, `*.log`, temp scripts): list them in the report instead.
2. **Uncommitted files of a closed session in the main worktree**: commit just those paths on the target
   (`git commit -- <paths>`), a commit per session. A `вероятно` file: check its diff matches the session's task first;
   a file another live session also edits is left alone and reported.
3. **Branch** (and a detached HEAD after `git branch rescue/<short-sha> <sha>`): in the main worktree
   `git merge --no-ff <branch> -m "Merge <branch>: <what it brings>"` (the style of the merges in `git log --merges`).
   - git refuses because the merge would touch files uncommitted in the main worktree: those belong to a live session;
     report the item and go on, do not force.
   - Conflicts: resolve them when the intent of both sides is clear from the commits; otherwise `git merge --abort` and
     report the item with the conflicting files.
   - Branches of one orchestrated task (`lane/*`, steps of `orchestrate`) merge in the order of the task's plan when it
     has one (`docs/tasks/current/<task>`), else oldest first.
4. After the merges, build what the merged commits touch, the way the project's `CLAUDE.md` asks (in the framework at
   least `dotnet build framework.slnx` for backend changes); a failure caused by a merge is fixed or reported, never
   left silent.
5. Leave worktrees and merged branches in place (a worktree may hold a Library copy or scratch the user wants); offer
   `git worktree remove <path>` and `git branch -d <branch>` for the merged ones in the final report. Nothing is pushed.

A branch that must never be merged (a deploy mirror, a frozen experiment): `merge-check ignore '<glob>'` adds it to
`git config merge-check.ignore` of the repository, so neither the scan nor the hooks report it again.

## 4. Report

In Russian, short: what was merged (branch -> commit of the merge), committed (session, files), left and why (live,
rejected, conflict, refused by git), what needs the user. Run `merge-check scan` again at the end and show what remains.

## The hooks

Installed once by `tools/scripts/merge-check/install.sh` into `~/.claude/settings.json`:
- `Stop` - after every turn of a session: when its branch has commits not in the target, or files it edited are not
  committed, a line `⚠⚠⚠ НЕ ВЛИТО В MAIN ⚠⚠⚠` with what is left;
- `SessionEnd` - a closing session with such work raises a critical desktop notification (it stays until dismissed) with
  `claude --resume <id>`, and appends to `~/.cache/claude-merge-check/closed-unmerged.log`; a terminal killed outright
  may skip it, the next SessionStart catches that;
- `SessionStart` - lists the work closed sessions of the repository left and suggests `/merge-check`.
