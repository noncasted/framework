import os
import tempfile
import unittest
from unittest.mock import patch

import tickets
from agent_hook import hook, marker
from lightbox import main
from session import Session
from window import App


class PickerTests(unittest.TestCase):
    @patch("session.find_terminal", return_value=(42, "1", 0))
    def test_threads_in_same_window_are_independent(self, _):
        with patch.dict(os.environ, CODEX_THREAD_ID="a"):
            first = Session().socket
        with patch.dict(os.environ, CODEX_THREAD_ID="b"):
            self.assertNotEqual(first, Session().socket)

    def test_second_pick_does_not_replace_first(self):
        app = App.__new__(App)
        app.picks = {1: {"reply": self.fail}}
        replies = []
        app.start_pick({}, replies.append)
        self.assertIn("error", replies[0])
        self.assertIn(1, app.picks)


class AnswerTests(unittest.TestCase):
    def setUp(self):
        cache = tempfile.TemporaryDirectory()
        self.addCleanup(cache.cleanup)
        self.enterContext(patch.dict(os.environ, XDG_RUNTIME_DIR=cache.name, CODEX_THREAD_ID="chat"))
        self.ticket = tickets.create()
        marker("chat").write_text(self.ticket)

    def test_recover_json_after_caller_exit(self):
        answer = {"selected": ["B", "D"], "note": "рамка A"}
        tickets.finish(self.ticket, answer)
        self.assertEqual(tickets.wait(self.ticket), answer)
        self.assertEqual(tickets.wait(self.ticket), answer)

    def test_stop_until_agent_acknowledges_answer(self):
        event = {"session_id": "chat"}
        self.assertEqual(hook(event)["decision"], "block")
        self.assertEqual(hook({"session_id": "other"}), {})
        with patch("sys.argv", ["lightbox", "pick", "--ack", self.ticket]):
            with self.assertRaisesRegex(SystemExit, "still waiting"):
                main()
            tickets.finish(self.ticket, {"selected": [], "note": "ещё"})
            self.assertIn(self.ticket, hook(event)["reason"])
            main()
        self.assertEqual(hook(event), {})

    def test_new_request_cannot_hide_unread_answer(self):
        tickets.finish(self.ticket, {"selected": ["A"], "note": ""})
        with patch("sys.argv", ["lightbox", "pick", "--from", "test", "--title", "Test", "a.png"]):
            with self.assertRaisesRegex(SystemExit, "--wait " + self.ticket):
                main()

    def test_antigravity_hooks(self):
        event = {"conversationId": "chat", "hookEventName": "SessionStart"}
        self.assertIn("LIGHTBOX_SESSION=chat", str(hook(event)))
        event.update(hookEventName="Stop", terminationReason="USER_CANCELED")
        self.assertEqual(hook(event)["decision"], "stop")
        event.update(terminationReason="NO_TOOL_CALL")
        self.assertEqual(hook(event)["decision"], "continue")
        self.assertEqual(hook(dict(event, continuationActive=True))["decision"], "stop")

    def test_cancel_exit_status(self):
        tickets.finish(self.ticket, {"cancelled": "window closed"})
        with patch("sys.argv", ["lightbox", "pick", "--wait", self.ticket]), patch("builtins.print"):
            with self.assertRaises(SystemExit) as result:
                main()
        self.assertEqual(result.exception.code, 3)

    def test_viewer_rejects_accidental_comparison(self):
        with patch("sys.argv", ["lightbox", "show", "--from", "test", "a.png", "b.png"]):
            with self.assertRaisesRegex(SystemExit, "lightbox-pick"):
                main()
