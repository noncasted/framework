import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

CONTROL = Path(__file__).resolve().parents[1] / "control"


class EditorGraphicsTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.driver = self.root / "test driver.json"
        self.driver.write_text("{}")
        self.config = self.root / "claude-control/editor.json"
        self.config.parent.mkdir()
        self.config.write_text(json.dumps({"vulkan_driver": str(self.driver)}))
        self.env = {"PATH": os.environ["PATH"], "XDG_CONFIG_HOME": str(self.root), "HOME": str(self.root)}
        self.probe = self.root / "probe.py"
        self.probe.write_text('import os, sys, json\nprint(json.dumps([os.getenv("VK_DRIVER_FILES"), sys.argv[1:]]))\n')

    def launch(self, *args, success=True):
        result = subprocess.run([CONTROL, "unity", "--", sys.executable, self.probe, *args],
                                env=self.env, cwd=self.root, capture_output=True, text=True)
        if success:
            self.assertEqual(result.returncode, 0, result.stderr)
            return json.loads(result.stdout)
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(result.stdout, "")
        return json.loads(result.stderr)["error"]

    def test_batch_uses_local_driver_and_preserves_args(self):
        self.env["VK_DRIVER_FILES"] = "other"
        self.assertEqual(self.launch("-batchmode", "-projectPath", "my project"),
                         [str(self.driver), ["-batchmode", "-projectPath", "my project", "-force-vulkan"]])

    def test_without_config_preserves_command(self):
        self.config.unlink()
        self.assertEqual(self.launch("-batchmode"), [None, ["-batchmode"]])

    def test_no_graphics_stays_headless(self):
        self.assertEqual(self.launch("-batchmode", "-nographics"), [str(self.driver), ["-batchmode", "-nographics"]])

    def test_force_once(self):
        self.assertEqual(self.launch("-force-vulkan"), [str(self.driver), ["-force-vulkan"]])

    def test_conflicting_backend_is_reported(self):
        self.assertIn("-force-glcore", self.launch("-force-glcore", success=False))

    def test_missing_manifest_is_reported(self):
        self.driver.unlink()
        self.assertIn("vulkan_driver", self.launch("-batchmode", success=False))

    def test_reuse_checks_flags_and_driver_without_stopping_the_editor(self):
        sys.path.insert(0, str(CONTROL.parent))
        self.addCleanup(sys.path.pop, 0)
        from editor_graphics import check_graphics
        status = {"pid": 42, "state": "ready", "graphics": {"mode": "default", "vulkan_driver": str(self.driver)}}
        self.assertIn("error", check_graphics(status, self.env))
        status["graphics"] = {"mode": "force-vulkan", "vulkan_driver": "different.json"}
        self.assertIn("error", check_graphics(status, self.env))
        status["graphics"]["vulkan_driver"] = str(self.driver)
        self.assertEqual(status, check_graphics(status, self.env))
        status["graphics"] = {"mode": "nographics"}
        self.assertEqual(status, check_graphics(status, self.env))
        self.config.unlink()
        status["graphics"] = {"mode": "default"}
        self.assertEqual(status, check_graphics(status, self.env))

    def test_start_and_restart_reject_a_live_foreign_configuration(self):
        subprocess.run(["git", "init", "-q", self.root], check=True)
        args = ["Unity", "-c", "import time; time.sleep(20)", "-projectPath", str(self.root / "client")]
        child = subprocess.Popen(args, executable=sys.executable, env=self.env)
        try:
            for action in ["start", "restart"]:
                result = subprocess.run([CONTROL, "editor", action, "--timeout", "1"],
                                        env=self.env, cwd=self.root, capture_output=True, text=True, timeout=6)
                data = json.loads(result.stdout)
                self.assertEqual(result.returncode, 1)
                self.assertEqual(data["pid"], child.pid)
                self.assertTrue(data["graphics_error"])
                self.assertIsNone(child.poll())
        finally:
            child.terminate()
            child.wait(timeout=3)

    def test_managed_launch_selects_stdio_when_bootstrap_is_installed(self):
        from unittest.mock import patch
        sys.path.insert(0, str(CONTROL.parent))
        self.addCleanup(sys.path.pop, 0)
        import editor
        client = self.root / "client"
        packages = client / "Packages"
        packages.mkdir(parents=True)
        dependency = {"com.coplaydev.unity-mcp": "file:../../bridge"}
        (packages / "manifest.json").write_text(json.dumps({"dependencies": dependency}))
        with patch.dict(os.environ, self.env, clear=True), patch.object(editor, "unity_binary", return_value="/Editor/Unity"), \
                patch.object(editor, "spawn_detached") as spawn:
            editor.launch(None, client, False)
            args, _, _, env = spawn.call_args.args
            self.assertNotIn("-executeMethod", args)
            self.assertEqual(env["CONTROL_HIDE_WINDOWS"], "1")
            bootstrap = self.root / "bridge/Editor/McpCiBoot.cs"
            bootstrap.parent.mkdir(parents=True)
            bootstrap.touch()
            for headless in (True, False):
                editor.launch(None, client, headless)
                args, _, _, env = spawn.call_args.args
                self.assertEqual(args[args.index("-executeMethod") + 1], "MCPForUnity.Editor.McpCiBoot.StartStdioForCi")
                self.assertEqual("-batchmode" in args, headless)
                self.assertIn("-force-vulkan", args)
                self.assertEqual(env["VK_DRIVER_FILES"], str(self.driver))
