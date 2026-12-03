"""Git side of merge-check: the repository, its target branch, worktrees, branches and what is not in the target."""

import fnmatch
import os
import subprocess
from dataclasses import dataclass, field


def git(cwd, *args, check=True):
    result = subprocess.run(["git", "-C", cwd, "--no-optional-locks", *args], capture_output=True, text=True)
    if check and result.returncode != 0:
        raise RuntimeError(f"git {' '.join(args)} in {cwd}: {result.stderr.strip()}")
    return result.stdout


@dataclass
class Worktree:
    path: str
    head: str
    branch: str | None  # None when detached
    main: bool
    exists: bool
    submodules: list[str] = field(default_factory=list)  # absolute paths of submodules inside, they are other repos

    def owns(self, path):
        if path != self.path and not path.startswith(self.path + "/"):
            return False
        return not any(path == s or path.startswith(s + "/") for s in self.submodules)


@dataclass
class Repo:
    common_dir: str
    root: str  # the main worktree
    target: str
    worktrees: list[Worktree]
    ignore: list[str]

    @property
    def name(self):
        return os.path.basename(self.root)

    def worktree_of(self, path):
        """The worktree a path belongs to, None for a path of another repository (a submodule too)."""
        best = None
        for wt in self.worktrees:
            if wt.owns(path) and (best is None or len(wt.path) > len(best.path)):
                best = wt
        return best

    def ignored(self, branch):
        return any(fnmatch.fnmatchcase(branch, pattern) for pattern in self.ignore)


def find_toplevel(path):
    """The nearest existing folder of a path that is inside a git work tree, or None."""
    probe = path
    while probe and not os.path.isdir(probe):
        probe = os.path.dirname(probe)
    if not probe:
        return None
    result = subprocess.run(["git", "-C", probe, "rev-parse", "--show-toplevel"], capture_output=True, text=True)
    return result.stdout.strip() if result.returncode == 0 else None


def common_dir_of(toplevel):
    out = git(toplevel, "rev-parse", "--path-format=absolute", "--git-common-dir").strip()
    return os.path.realpath(out)


def open_repo(path):
    toplevel = find_toplevel(path)
    if toplevel is None:
        return None
    common = common_dir_of(toplevel)
    worktrees = _worktrees(toplevel)
    main = worktrees[0]
    target = git(main.path, "config", "--get", "merge-check.target", check=False).strip() or main.branch \
        or _default_branch(main.path)
    ignore = git(main.path, "config", "--get-all", "merge-check.ignore", check=False).split()
    return Repo(common, main.path, target, worktrees, ignore)


def _default_branch(path):
    """The branch origin/HEAD names, for a main worktree on a detached HEAD (a submodule)."""
    head = git(path, "symbolic-ref", "-q", "--short", "refs/remotes/origin/HEAD", check=False).strip()
    if not head:
        raise RuntimeError(f"the main worktree {path} is detached, origin/HEAD is not set and merge-check.target "
                           f"is not set (git -C {path} config merge-check.target <branch>)")
    return head.removeprefix("origin/")


def _worktrees(cwd):
    result = []
    entry = {}
    for line in git(cwd, "worktree", "list", "--porcelain").splitlines() + [""]:
        if line:
            key, _, value = line.partition(" ")
            entry[key] = value
            continue
        if entry:
            path = entry["worktree"]
            branch = entry.get("branch")
            wt = Worktree(
                path=path,
                head=entry.get("HEAD", ""),
                branch=branch.removeprefix("refs/heads/") if branch else None,
                main=not result,
                exists=os.path.isdir(path),
            )
            if wt.exists:
                wt.submodules = _submodules(path)
            result.append(wt)
            entry = {}
    return result


def _submodules(path):
    if not os.path.isfile(os.path.join(path, ".gitmodules")):
        return []
    out = git(path, "config", "-f", ".gitmodules", "--get-regexp", r"^submodule\..*\.path$", check=False)
    return [os.path.join(path, line.split(" ", 1)[1]) for line in out.splitlines() if " " in line]


def branches(repo):
    out = git(repo.root, "for-each-ref", "--format=%(refname:short)", "refs/heads")
    return [b for b in out.splitlines() if b != repo.target]


def unique_commits(repo, ref):
    """Commits of ref whose patch is not in the target (a rebase or a cherry-pick counts as merged)."""
    out = git(repo.root, "cherry", "-v", repo.target, ref, check=False)
    return [line[2:12] + line[42:] for line in out.splitlines() if line.startswith("+ ")]


def behind(repo, ref):
    return int(git(repo.root, "rev-list", "--count", f"{ref}..{repo.target}").strip() or 0)


def last_commit_time(repo, ref):
    return int(git(repo.root, "log", "-1", "--format=%ct", ref).strip())


def on_any_branch(repo, sha):
    """A commit a local or a remote branch holds is not lost (a submodule sits on a pushed commit)."""
    return bool(git(repo.root, "for-each-ref", "--contains", sha, "--format=x", "refs/heads", "refs/remotes").strip())


def dirty_files(worktree):
    """Absolute paths of the changed and untracked files of a worktree (submodule pointers left out)."""
    out = git(worktree.path, "status", "--porcelain=v1", "-z", "--untracked-files=all", "--ignore-submodules=all")
    files = []
    parts = out.split("\0")
    i = 0
    while i < len(parts):
        item = parts[i]
        i += 1
        if len(item) < 4:
            continue
        if item[0] in "RC":
            i += 1  # the source path of a rename follows
        files.append(os.path.join(worktree.path, item[3:]))
    return files


def wip_refs(repo):
    out = git(repo.root, "for-each-ref", "--format=%(refname)", "refs/copies", check=False)
    return out.splitlines()
