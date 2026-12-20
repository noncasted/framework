"""Unit tests for framework webgl-cut project configuration loading and command templating."""

import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from post_dead_data import find_dead_data_project
from pipeline import (
    build_parser,
    format_cmd,
    load_project_config,
    resolve_bool,
    resolve_out_dir,
    resolve_project_path,
)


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

    def test_cached_relink_needs_a_player_graph(self):
        with tempfile.TemporaryDirectory() as work:
            packed = Path(work) / "packed"
            project = Path(work) / "src/client"
            base = project / "DeadData/tmp/emscripten_temp/emcc-01-base.wasm"
            base.parent.mkdir(parents=True)
            base.touch()
            self.assertIsNone(find_dead_data_project(packed))
            graph = project / "Library/Bee/Player-WebGL.dag.json"
            graph.parent.mkdir(parents=True)
            graph.touch()
            self.assertEqual(find_dead_data_project(packed), project)

    def test_release_defaults_and_opt_outs(self):
        parser = build_parser()
        minimal = parser.parse_args(["--platform", "crazygames"])
        self.assertIsNone(minimal.out)
        self.assertIsNone(minimal.release_bare)
        self.assertIsNone(minimal.persist_registry)
        self.assertIsNone(minimal.negative_check)
        self.assertIsNone(minimal.harden)
        self.assertTrue(resolve_bool(minimal.release_bare, None, True))
        self.assertTrue(resolve_bool(minimal.persist_registry, None, True))
        self.assertTrue(resolve_bool(minimal.negative_check, None, True))
        self.assertTrue(resolve_bool(minimal.harden, None, True))
        self.assertFalse(resolve_bool(minimal.release_bare, False, True))

        opt_out = parser.parse_args(
            ["--platform", "crazygames", "--no-release-bare", "--no-persist-registry", "--no-negative-check", "--no-harden"]
        )
        self.assertFalse(resolve_bool(opt_out.release_bare, True, True))
        self.assertFalse(resolve_bool(opt_out.persist_registry, True, True))
        self.assertFalse(resolve_bool(opt_out.negative_check, True, True))
        self.assertFalse(resolve_bool(opt_out.harden, True, True))

        out_default = resolve_out_dir(Path("/tmp/demo-game"), None, "crazygames", {})
        self.assertEqual(out_default.parent, Path("/tmp/demo-game/builds").resolve())
        self.assertTrue(out_default.name.startswith("crazygames-cut-"))
        out_explicit = resolve_out_dir(Path("/tmp/demo-game"), Path("/tmp/custom"), "crazygames", {})
        self.assertEqual(out_explicit, Path("/tmp/custom").resolve())


if __name__ == "__main__":
    unittest.main()
