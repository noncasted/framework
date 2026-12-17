"""Unit tests for framework webgl-cut project configuration loading and command templating."""

import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from pipeline import format_cmd, load_project_config, resolve_project_path


class PipelineConfigTests(unittest.TestCase):
    def test_load_optional_default_and_explicit_config(self):
        with tempfile.TemporaryDirectory() as work:
            root = Path(work)
            self.assertEqual(load_project_config(root), {})
            with self.assertRaises(FileNotFoundError):
                load_project_config(root, root / "missing.json")
            cfg_dir = root / ".claude"
            cfg_dir.mkdir()
            (cfg_dir / "webgl-cut.json").write_text(
                json.dumps({"adapter": "tools/suite.mjs", "budget": 3800000})
            )
            loaded = load_project_config(root)
            self.assertEqual(loaded["adapter"], "tools/suite.mjs")
            self.assertEqual(loaded["budget"], 3800000)

    def test_resolve_project_path_and_format_cmd(self):
        root = Path("/tmp/demo-game")
        self.assertIsNone(resolve_project_path(root, None))
        self.assertEqual(resolve_project_path(root, "tools/a.mjs"), root.resolve() / "tools/a.mjs")
        self.assertEqual(resolve_project_path(root, "/abs/b.mjs"), Path("/abs/b.mjs"))
        cmd = format_cmd(["bash", "build.sh", "{platform}", "{export}"], platform="crazygames", export="/out")
        self.assertEqual(cmd, ["bash", "build.sh", "crazygames", "/out"])


if __name__ == "__main__":
    unittest.main()
