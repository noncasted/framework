import io
import json
import os
import subprocess
import sys
import tempfile
import time
import unittest
from contextlib import redirect_stdout
from unittest import mock

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, HERE)

import gitrepo  # noqa: E402
import scan  # noqa: E402
import transcripts  # noqa: E402

TOOL = os.path.join(HERE, "merge-check")


def git(cwd, *args):
    return subprocess.run(["git", "-C", cwd, *args], check=True, capture_output=True, text=True).stdout


def stamp(epoch):
    return time.strftime("%Y-%m-%dT%H:%M:%S.000Z", time.gmtime(epoch))


class Fixture(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.repo = os.path.join(self.tmp, "proj", "game")
        os.makedirs(self.repo)
        git(self.repo, "init", "-q", "-b", "main")
        git(self.repo, "config", "user.email", "t@t")
        git(self.repo, "config", "user.name", "t")
        self.write("a.txt", "a\n")
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "init")
        self.claude = os.path.join(self.tmp, "claude")
        os.makedirs(os.path.join(self.claude, "projects", "p"))
        os.makedirs(os.path.join(self.claude, "sessions"))
        patches = [mock.patch.object(transcripts, "CLAUDE_DIR", self.claude),
                   mock.patch.object(transcripts, "CACHE_DIR", os.path.join(self.tmp, "cache"))]
        for p in patches:
            p.start()
            self.addCleanup(p.stop)
        self.env = dict(os.environ, MERGE_CHECK_CLAUDE_DIR=self.claude, MERGE_CHECK_CACHE_DIR=os.path.join(self.tmp, "cache"))

    def tearDown(self):
        subprocess.run(["rm", "-rf", self.tmp], check=True)

    def write(self, rel, text, root=None):
        path = os.path.join(root or self.repo, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w") as f:
            f.write(text)
        return path

    def commit_on(self, root, rel, text, message):
        self.write(rel, text, root)
        git(root, "add", "-A")
        git(root, "commit", "-q", "-m", message)

    def transcript(self, session_id, cwd, branch="main", edits=(), bash=(), start=None, end=None, title="t", age=3600):
        """A transcript written `age` seconds ago, so the session counts as closed unless registered as live."""
        end = end or time.time() - age
        start = start or end - 600
        lines = [{"type": "ai-title", "aiTitle": title, "sessionId": session_id},
                 {"type": "user", "timestamp": stamp(start), "cwd": cwd, "gitBranch": branch, "sessionId": session_id,
                  "message": {"role": "user", "content": "do it"}}]
        content = [{"type": "tool_use", "name": "Edit", "input": {"file_path": p}} for p in edits]
        content += [{"type": "tool_use", "name": "Bash", "input": {"command": c}} for c in bash]
        lines.append({"type": "assistant", "timestamp": stamp(end), "message": {"content": content}, "cwd": cwd,
                      "gitBranch": branch, "sessionId": session_id})
        lines.append({"type": "last-prompt", "lastPrompt": "last words", "sessionId": session_id})
        path = os.path.join(self.claude, "projects", "p", session_id + ".jsonl")
        with open(path, "a") as f:
            for line in lines:
                f.write(json.dumps(line, separators=(",", ":")) + "\n")
        os.utime(path, (end, end))
        return path

    def scan(self):
        repo = gitrepo.open_repo(self.repo)
        return repo, scan.scan(repo, transcripts.load_sessions(14))

    def worktree(self, name, branch):
        path = os.path.join(self.repo, ".claude", "worktrees", name)
        git(self.repo, "worktree", "add", "-q", "-b", branch, path)
        with open(os.path.join(self.repo, ".git", "info", "exclude"), "a") as f:
            f.write(".claude/worktrees/\n")
        return path


class ScanTests(Fixture):
    def test_branch_of_a_closed_session_in_a_worktree(self):
        wt = self.worktree("feature", "feature")
        self.commit_on(wt, "b.txt", "b\n", "feature work")
        self.transcript("s1", wt, branch="feature")
        _, items = self.scan()
        [item] = items
        self.assertEqual(("branch", "feature", "closed"), (item.kind, item.ref, item.state))
        self.assertEqual(["s1"], [s.id for s in item.sessions])
        self.assertEqual(1, len(item.commits))

    def test_cherry_picked_branch_counts_as_merged(self):
        wt = self.worktree("feature", "feature")
        self.commit_on(wt, "b.txt", "b\n", "feature work")
        git(self.repo, "cherry-pick", "feature")
        self.transcript("s1", wt, branch="feature")
        _, items = self.scan()
        self.assertEqual([], items)

    def test_ignored_branch_is_skipped(self):
        git(self.repo, "branch", "deploy")
        self.commit_on(self.repo, "c.txt", "c\n", "main moves")
        git(self.repo, "checkout", "-q", "deploy")
        self.commit_on(self.repo, "d.txt", "d\n", "deploy mirror")
        git(self.repo, "checkout", "-q", "main")
        git(self.repo, "config", "--add", "merge-check.ignore", "dep*")
        _, items = self.scan()
        self.assertEqual([], items)

    def test_branch_without_a_session_is_old(self):
        git(self.repo, "branch", "side")
        git(self.repo, "checkout", "-q", "side")
        self.commit_on(self.repo, "d.txt", "d\n", "side")
        git(self.repo, "checkout", "-q", "main")
        _, items = self.scan()
        self.assertEqual(["old"], [i.state for i in items])

    def test_live_session_is_live(self):
        wt = self.worktree("feature", "feature")
        self.commit_on(wt, "b.txt", "b\n", "feature work")
        self.transcript("s1", wt, branch="feature")
        with open(os.path.join(self.claude, "sessions", "1.json"), "w") as f:
            json.dump({"pid": os.getpid(), "sessionId": "s1", "name": "alive"}, f)
        _, [item] = self.scan()
        self.assertEqual("live", item.state)

    def test_dirty_file_goes_to_the_session_active_at_its_change(self):
        now = time.time()
        path = self.write("a.txt", "changed\n")
        os.utime(path, (now - 1000, now - 1000))
        self.transcript("writer", self.repo, edits=[path], start=now - 1200, end=now - 900)
        self.transcript("later", self.repo, bash=[f"cd {os.path.dirname(path)} && sed -i s/a/b/ a.txt"],
                        start=now - 500, end=now - 400)
        _, items = self.scan()
        [item] = items
        self.assertEqual((["writer"], [path], []), ([s.id for s in item.sessions], item.files, item.probable))

    def test_bash_write_makes_a_probable_owner(self):
        now = time.time()
        path = self.write("tools/x.py", "x\n")
        os.utime(path, (now - 1000, now - 1000))
        self.transcript("s1", self.repo, bash=[f"cd {os.path.dirname(path)} && python3 - <<'EOF'\nopen('x.py','w')\nEOF"],
                        start=now - 1200, end=now - 900)
        _, [item] = self.scan()
        self.assertEqual(([], [path]), (item.files, item.probable))

    def test_unowned_dirty_file_is_old(self):
        self.write("a.txt", "changed\n")
        _, [item] = self.scan()
        self.assertEqual(("files", "old"), (item.kind, item.state))

    def test_detached_head_with_commits_on_no_branch(self):
        path = os.path.join(self.repo, ".claude", "worktrees", "det")
        git(self.repo, "worktree", "add", "-q", "--detach", path)
        with open(os.path.join(self.repo, ".git", "info", "exclude"), "a") as f:
            f.write(".claude/worktrees/\n")
        self.commit_on(path, "e.txt", "e\n", "lost commit")
        self.transcript("s1", path, branch="HEAD")
        _, items = self.scan()
        self.assertEqual([("detached", "closed")], [(i.kind, i.state) for i in items])

    def clone_detached(self):
        """A clone on a detached HEAD, like a submodule: origin/HEAD names the default branch."""
        clone = os.path.join(self.tmp, "proj", "sub")
        git(self.tmp, "clone", "-q", self.repo, clone)
        git(clone, "checkout", "-q", "--detach")
        return clone

    def test_detached_main_worktree_targets_the_default_branch(self):
        clone = self.clone_detached()
        self.assertEqual("main", gitrepo.open_repo(clone).target)

    def test_detached_main_worktree_on_a_pushed_commit_is_clean(self):
        clone = self.clone_detached()
        self.commit_on(self.repo, "f.txt", "f\n", "upstream")
        git(clone, "fetch", "-q")
        git(clone, "checkout", "-q", "--detach", "origin/main")  # local main stays behind, like a moved submodule pointer
        _, items = scan.scan_path(clone, 7)
        self.assertEqual([], items)

    def test_transcript_is_read_incrementally(self):
        now = time.time()
        first = self.write("a.txt", "x\n")
        transcript = self.transcript("s1", self.repo, edits=[first], start=now - 900, end=now - 800)
        self.assertEqual([first], transcripts.parse_file(transcript)["edited"])
        second = self.write("n.txt", "n\n")
        self.transcript("s1", self.repo, edits=[second], start=now - 700, end=now - 600)
        self.assertEqual(sorted([first, second]), transcripts.parse_file(transcript)["edited"])


class HookTests(Fixture):
    def run_tool(self, *args, stdin):
        result = subprocess.run([TOOL, *args], input=json.dumps(stdin), capture_output=True, text=True, env=self.env)
        self.assertEqual(0, result.returncode, result.stderr)
        return json.loads(result.stdout) if result.stdout.strip() else None

    def test_stop_warns_about_own_branch_and_files(self):
        wt = self.worktree("feature", "feature")
        self.commit_on(wt, "b.txt", "b\n", "feature work")
        path = self.write("c.txt", "c\n", wt)
        transcript = self.transcript("s1", wt, branch="feature", edits=[path], age=0)
        out = self.run_tool("hook", "stop", stdin={"session_id": "s1", "transcript_path": transcript, "cwd": wt})
        self.assertIn("ветка feature +1", out["systemMessage"])
        self.assertIn("1 файлов не закоммичено", out["systemMessage"])

    def test_stop_is_silent_when_merged(self):
        wt = self.worktree("feature", "feature")
        self.commit_on(wt, "b.txt", "b\n", "feature work")
        git(self.repo, "merge", "-q", "feature")
        transcript = self.transcript("s1", wt, branch="feature", age=0)
        self.assertIsNone(self.run_tool("hook", "stop", stdin={"session_id": "s1", "transcript_path": transcript, "cwd": wt}))

    def test_start_lists_work_of_closed_sessions(self):
        wt = self.worktree("feature", "feature")
        self.commit_on(wt, "b.txt", "b\n", "feature work")
        self.transcript("s1", wt, branch="feature")
        out = self.run_tool("hook", "start", stdin={"session_id": "new", "cwd": self.repo})
        self.assertIn("feature +1", out["systemMessage"])

    def test_start_outside_git_is_silent(self):
        self.assertIsNone(self.run_tool("hook", "start", stdin={"session_id": "new", "cwd": self.tmp}))

    def test_scan_json(self):
        wt = self.worktree("feature", "feature")
        self.commit_on(wt, "b.txt", "b\n", "feature work")
        self.transcript("s1", wt, branch="feature")
        result = subprocess.run([TOOL, "scan", "--repo", self.repo, "--json"], capture_output=True, text=True, env=self.env)
        data = json.loads(result.stdout)
        self.assertEqual(("main", "feature", "s1"), (data["target"], data["items"][0]["ref"], data["items"][0]["sessions"][0]["id"]))


if __name__ == "__main__":
    unittest.main()
