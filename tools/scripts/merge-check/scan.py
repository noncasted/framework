"""What of a repository is not in its target branch, and which sessions of Claude Code left it.

Items:
- branch: a local branch (a worktree's or a loose one, `copy/*` of control too) with commits whose patch the target lacks;
- detached: a worktree on a detached HEAD with such commits that no branch holds;
- files: uncommitted files of a worktree that sessions edited, per worktree (the main one included).
An item is `live` while one of its sessions runs, `closed` when all its sessions have ended, `old` when no session of the
window touched it. Only `closed` items are what a forgotten session left behind.
"""

import os
from dataclasses import dataclass, field

import gitrepo
import transcripts


@dataclass
class Item:
    kind: str  # branch | detached | files
    ref: str  # branch name, sha, or worktree path for files
    worktree: str | None
    commits: list[str] = field(default_factory=list)
    behind: int = 0
    files: list[str] = field(default_factory=list)  # edited by the Edit / Write tools of the sessions
    probable: list[str] = field(default_factory=list)  # touched by their Bash commands only (a guess)
    last_time: float = 0.0
    sessions: list = field(default_factory=list)
    hints: list = field(default_factory=list)  # sessions that touched files without an owner, none active at their change

    @property
    def state(self):
        if not self.sessions:
            return "old"
        return "live" if any(s.live for s in self.sessions) else "closed"

    def to_json(self, repo):
        return {
            "kind": self.kind,
            "ref": self.ref,
            "worktree": self.worktree,
            "state": self.state,
            "commits": self.commits,
            "behind": self.behind,
            "files": [os.path.relpath(f, self.worktree or repo.root) for f in self.files],
            "probable": [os.path.relpath(f, self.worktree or repo.root) for f in self.probable],
            "last_time": self.last_time,
            "sessions": [session_json(s) for s in self.sessions],
            "hints": [session_json(s) for s in self.hints],
        }


def session_json(session):
    return {
        "id": session.id,
        "label": session.label(),
        "title": session.title,
        "last_prompt": session.last_prompt,
        "last_time": session.last_time,
        "live": session.live,
        "transcript": session.transcripts[0] if session.transcripts else None,
    }


def touched(repo, session):
    """Worktree path -> (files edited there by the tools, paths Bash may have written there), and the branches the
    session ran on (its folders' branches and the branches of the worktrees it edited)."""
    trees = {}
    for path in session.edited:
        wt = repo.worktree_of(path)
        if wt is not None:
            trees.setdefault(wt.path, (set(), set()))[0].add(path)
    for path in session.bash_paths:
        wt = repo.worktree_of(path.rstrip("/"))
        if wt is not None and path.rstrip("/") != repo.root:
            trees.setdefault(wt.path, (set(), set()))[1].add(path)
    branches = set()
    for cwd, branch in session.places:
        wt = repo.worktree_of(cwd)
        if wt is None:
            continue
        trees.setdefault(wt.path, (set(), set()))
        if branch and branch != "HEAD":
            branches.add(branch)
    for path in trees:
        wt = next(w for w in repo.worktrees if w.path == path)
        if wt.branch:
            branches.add(wt.branch)
    return trees, branches


def claim(dirty, tree_touch):
    """The dirty files a session edited for sure, and the ones only its Bash commands point at."""
    edited, bash = tree_touch
    certain = dirty & edited
    probable = set()
    for path in dirty - certain:
        for p in bash:
            if path == p or (p.endswith("/") and path.startswith(p)):
                probable.add(path)
                break
    return certain, probable


def assign(dirty, claims):
    """File -> (edited for sure, the sessions that own it). Many sessions touch a busy folder; the owner of a file is
    the one active when the file last changed: a sure editor first, a Bash guess second, else the last sure editor."""
    owners = {}
    for path in dirty:
        sure = [s for s, (certain, _) in claims if path in certain]
        guess = [s for s, (_, probable) in claims if path in probable]
        mtime = os.lstat(path).st_mtime if os.path.lexists(path) else None
        active_sure = [s for s in sure if mtime is not None and s.active_at(mtime)]
        active_guess = [s for s in guess if mtime is not None and s.active_at(mtime)]
        if active_sure:
            owners[path] = (True, active_sure)
        elif active_guess:
            owners[path] = (False, active_guess)
        elif sure:
            owners[path] = (True, [max(sure, key=lambda s: s.last_time)])
    return owners


def scan(repo, sessions):
    touch = {s.id: touched(repo, s) for s in sessions}
    sessions = [s for s in sessions if touch[s.id][0] or touch[s.id][1]]
    items = []

    for branch in gitrepo.branches(repo):
        if repo.ignored(branch):
            continue
        commits = gitrepo.unique_commits(repo, branch)
        if not commits:
            continue
        wt = next((w for w in repo.worktrees if w.branch == branch), None)
        owners = [s for s in sessions if branch in touch[s.id][1]]
        items.append(Item("branch", branch, wt.path if wt else None, commits, gitrepo.behind(repo, branch),
                          last_time=gitrepo.last_commit_time(repo, branch), sessions=owners))

    for wt in repo.worktrees:
        if not wt.exists:
            continue
        if wt.branch is None and wt.head and not gitrepo.on_any_branch(repo, wt.head):
            commits = gitrepo.unique_commits(repo, wt.head)
            if commits:
                owners = [s for s in sessions if wt.path in touch[s.id][0]]
                items.append(Item("detached", wt.head, wt.path, commits, gitrepo.behind(repo, wt.head),
                                  last_time=gitrepo.last_commit_time(repo, wt.head), sessions=owners))
        dirty = set(gitrepo.dirty_files(wt))
        if not dirty:
            continue
        claims = [(s, claim(dirty, touch[s.id][0][wt.path])) for s in sessions if wt.path in touch[s.id][0]]
        owners = assign(dirty, claims)
        owned = set()
        for s in sessions:  # an item per session: a file two sessions wrote at its last change goes under both
            certain = {f for f, (sure, who) in owners.items() if s in who and sure}
            probable = {f for f, (sure, who) in owners.items() if s in who and not sure}
            if certain or probable:
                owned |= certain | probable
                items.append(Item("files", wt.path, wt.path, files=sorted(certain), probable=sorted(probable),
                                  sessions=[s], last_time=s.last_time))
        if dirty - owned:
            orphans = dirty - owned
            hints = [s for s, (certain, probable) in claims if orphans & (certain | probable)]
            hints = sorted(hints, key=lambda s: s.last_time, reverse=True)[:5]
            changed = max((os.lstat(f).st_mtime for f in orphans if os.path.lexists(f)), default=0.0)
            items.append(Item("files", wt.path, wt.path, files=sorted(orphans), last_time=changed, hints=hints))
    return items


def scan_path(path, days):
    repo = gitrepo.open_repo(path)
    if repo is None:
        return None, []
    return repo, scan(repo, transcripts.load_sessions(days))
