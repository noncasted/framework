"""Unit tests for framework webgl-cut project configuration loading and command templating."""

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from player import BIN, MARKER, sha
from post_dead_data import find_dead_data_project
from pipeline import (
    build_parser,
    format_cmd,
    load_project_config,
    resolve_bool,
    resolve_out_dir,
    resolve_project_path,
    run_negative_self_test,
)
from symbols import POLICY_PATH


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

    def test_legacy_build_wasm_map_without_dag_is_ignored(self):
        with tempfile.TemporaryDirectory() as work:
            packed = Path(work) / "packed"
            project = Path(work) / "src/client"
            dd = project / "DeadData"
            dd.mkdir(parents=True)
            (dd / "build.wasm").touch()
            (dd / "build.wasm.map").touch()
            self.assertIsNone(find_dead_data_project(packed))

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

    def test_negative_self_test_checks_forced_id_forwards_events_and_supports_suite_fallback(self):
        with tempfile.TemporaryDirectory() as work:
            w = Path(work)
            wat = w / "mod.wat"
            wasm = w / "mod.wasm"
            wat.write_text(
                """(module
                  (import "env" "imp" (func $imp (param i32)))
                  (memory (export "memory") 1)
                  (global (mut i32) (i32.const 0))
                  (func (export "small_hit")
                    (call $imp (i32.const 1)))
                  (func (export "big_hit")
                    (call $imp (i32.const 1))
                    (call $imp (i32.const 2))
                    (call $imp (i32.const 3))
                    (call $imp (i32.const 4)))
                  (func $cold_recovered
                    (call $imp (i32.const 9))))"""
            )
            subprocess.run([BIN / "wasm-as", wat, "--all-features", "-o", wasm], check=True)
            inst = w / "inst.wasm"
            subprocess.run([BIN / "wasm-split", "--instrument", "--all-features", wasm, "-o", inst], check=True)
            profile_bytes = subprocess.check_output(
                [
                    "node",
                    "-e",
                    """
                    const mod = new WebAssembly.Module(require('fs').readFileSync(0));
                    const e = new WebAssembly.Instance(mod, { env: { imp() {} } }).exports;
                    e.small_hit();
                    e.big_hit();
                    const size = e.__write_profile(0, 0);
                    e.__write_profile(0, size);
                    process.stdout.write(Buffer.from(new Uint8Array(e.memory.buffer, 0, size)));
                    """,
                ],
                input=inst.read_bytes(),
            )
            raw = wasm.read_bytes()

            packed = w / "packed"
            (packed / "Build").mkdir(parents=True)
            wasm_name = "0" * 32 + ".wasm.br"
            (packed / "index.html").write_text(wasm_name)
            (packed / "Build" / wasm_name).write_bytes(
                subprocess.check_output(["brotli", "-c", "-q", "4", "-C", MARKER], input=raw)
            )

            profile = w / "observed.profile"
            # Func 1 (small_hit) and Func 2 (big_hit) observed; Func 3 (cold_recovered) unobserved.
            profile.write_bytes(profile_bytes)
            Path(str(profile) + ".json").write_text(
                json.dumps({"original": sha(raw), "profile": sha(profile_bytes)})
            )

            # Recovered trap event for func 3 must be forwarded into the negative build.
            ev_file = w / "r1-event-3.json"
            ev_file.write_text(
                json.dumps({"original": sha(raw), "event": "STRIPPED_FUNCTION_CALLED", "functionIndex": 3})
            )
            work_reg = w / "reg.json"
            work_reg.write_text('{"version": 1, "symbols": {}}\n')

            def make_probe_script(script_path, reported_idx):
                script_path.write_text(
                    "import json, sys\n"
                    "from pathlib import Path\n"
                    "out = Path(sys.argv[1])\n"
                    "out.mkdir(parents=True, exist_ok=True)\n"
                    f"idx = {reported_idx!r}\n"
                    "(out / 'page0.trap.json').write_text(json.dumps({'event': 'STRIPPED_FUNCTION_CALLED', 'functionIndex': idx}))\n"
                    "sys.exit(1)\n"
                )

            # 1. Probe reports forced function (index 2, the largest observed body) -> PASS & retains event 3.
            ok_probe = w / "probe_ok.py"
            make_probe_script(ok_probe, 2)
            out_ok = w / "run-ok"
            out_ok.mkdir()
            res = run_negative_self_test(
                w, w / "unused-adapter.mjs", packed, profile, out_ok, 11, False, "legacy",
                POLICY_PATH, work_reg, 9000,
                negative_probe_cmd=[sys.executable, str(ok_probe), "{out}"],
                events=[ev_file],
            )
            self.assertEqual(res, {"forced": 2, "trapped": 2, "ok": True})
            neg_manifest = json.loads((out_ok / "negative-build.json").read_text())
            self.assertIn(3, neg_manifest["retained"])
            self.assertNotIn(3, neg_manifest["removed"])
            self.assertEqual(neg_manifest["negative"], 2)

            # 2. Probe traps a DIFFERENT function (index 3) -> MUST FAIL.
            wrong_probe = w / "probe_wrong.py"
            make_probe_script(wrong_probe, 3)
            out_wrong = w / "run-wrong"
            out_wrong.mkdir()
            with self.assertRaisesRegex(RuntimeError, "trapped function 3, expected forced 2"):
                run_negative_self_test(
                    w, w / "unused-adapter.mjs", packed, profile, out_wrong, 11, False, "legacy",
                    POLICY_PATH, work_reg, 9000,
                    negative_probe_cmd=[sys.executable, str(wrong_probe), "{out}"],
                )

            # 3. Probe traps with missing index (None) -> MUST FAIL.
            none_probe = w / "probe_none.py"
            make_probe_script(none_probe, None)
            out_none = w / "run-none"
            out_none.mkdir()
            with self.assertRaisesRegex(RuntimeError, "trapped function None, expected forced 2"):
                run_negative_self_test(
                    w, w / "unused-adapter.mjs", packed, profile, out_none, 11, False, "legacy",
                    POLICY_PATH, work_reg, 9000,
                    negative_probe_cmd=[sys.executable, str(none_probe), "{out}"],
                )

            # 4. Suite fallback passes allow_negative=True, accepts forced id, rejects wrong/None id.
            out_suite_ok = w / "run-suite-ok"
            out_suite_ok.mkdir()
            with mock.patch("pipeline.run_suite_cmd", return_value=(1, {"traps": [{"functionIndex": 2}]})) as m:
                res_suite = run_negative_self_test(
                    w, w / "adapter.mjs", packed, profile, out_suite_ok, 11, False, "legacy",
                    POLICY_PATH, work_reg, 9000,
                )
            self.assertEqual(res_suite, {"forced": 2, "trapped": 2, "ok": True})
            self.assertTrue(m.call_args.kwargs.get("allow_negative"))

            out_suite_bad = w / "run-suite-bad"
            out_suite_bad.mkdir()
            with mock.patch("pipeline.run_suite_cmd", return_value=(1, {"traps": [{"functionIndex": None}]})):
                with self.assertRaisesRegex(RuntimeError, "expected only forced 2"):
                    run_negative_self_test(
                        w, w / "adapter.mjs", packed, profile, out_suite_bad, 11, False, "legacy",
                        POLICY_PATH, work_reg, 9000,
                    )


if __name__ == "__main__":
    unittest.main()
