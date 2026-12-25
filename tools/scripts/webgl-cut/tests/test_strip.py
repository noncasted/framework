import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import json
import struct
import subprocess
import tempfile
import unittest
from pathlib import Path

from player import sha
from strip import (
    BIN,
    FEATURES,
    GUFA_PASSES,
    PASSES,
    batch_ids,
    build,
    encode,
    exported_functions,
    rewrite,
    verify_bare_exports,
    verify_boundaries,
)
from traces import calls
from wasm_binary import Module, sleb


class TrapTests(unittest.TestCase):
    def test_batch_is_bound_to_original(self):
        with tempfile.TemporaryDirectory() as work:
            path = Path(work) / "batch.json"
            original = sha(b"original")
            for ids in ([1, 1], [True], [0], [-1], ["1"], None):
                path.write_text(json.dumps(dict(original=original, remove=ids)))
                with self.assertRaises(ValueError):
                    batch_ids(path, original)
            path.write_text(json.dumps(dict(original=original, remove=[3])))
            self.assertEqual(batch_ids(path, original), {3})
            with self.assertRaisesRegex(ValueError, "SHA-256 mismatch"):
                batch_ids(path, sha(b"other"))

    def test_batch_is_exact_or_rejected(self):
        with tempfile.TemporaryDirectory() as work:
            src = Path(work) / "test.wat"
            wasm = src.with_suffix(".wasm")
            src.write_text("""(module
              (import "test" "fn" (func))
              (memory (export "memory") 1)
              (global (mut i32) (i32.const 0))
              (func (export "hit"))
              (func (export "first"))
              (func (export "second")))""")
            subprocess.run(
                [BIN / "wasm-as", src, "--all-features", "-o", wasm], check=True
            )
            data = wasm.read_bytes()
            coverage = struct.pack("<QIII", 0, 1, 0, 0)
            self.assertEqual(rewrite(data, coverage, 0, batch=set())[1], [])
            self.assertEqual(rewrite(data, coverage, 0, batch={3})[1], [3])
            for index in (1, 2, 4):
                with self.assertRaisesRegex(ValueError, "indices"):
                    rewrite(data, coverage, 0, retained={2}, batch={3, index})
            for options in (dict(force=1), dict(indexed=False)):
                with self.assertRaises(ValueError):
                    rewrite(data, coverage, 0, batch={3}, **options)
            with self.assertRaises(ValueError):
                rewrite(data, coverage, 1, batch={3})

    def test_hash_mismatch_writes_nothing(self):
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            (folder / "Build").mkdir()
            filename = "0" * 32 + ".wasm.br"
            (folder / "index.html").write_text(filename)
            (folder / "Build" / filename).write_bytes(
                subprocess.check_output(["brotli", "-c"], input=b"first")
            )
            profile = folder / "training"
            profile.write_bytes(b"coverage")
            target = folder / "candidate"
            for module, data in [(b"second", b"coverage"), (b"first", b"damaged")]:
                (folder / "training.json").write_text(
                    json.dumps({"original": sha(module), "profile": sha(data)})
                )
                with self.assertRaisesRegex(ValueError, "SHA-256 mismatch"):
                    build(folder, target, profile, 300)
                self.assertFalse(target.exists())

    def test_index_encoding(self):
        for i in [1, 63, 64, 127, 128, 8191, 8192, 65535]:
            self.assertEqual(sleb(encode(i, True), 0)[0], i)

    def test_observed_trap_retains_a_body_missing_in_the_replay(self):
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            src, wasm = folder / "test.wat", folder / "test.wasm"
            src.write_text("""(module
              (import "test" "fn" (func))
              (memory (export "memory") 1)
              (global (mut i32) (i32.const 0))
              (func (export "hit"))
              (func (export "miss")))""")
            subprocess.run(
                [BIN / "wasm-as", src, "--all-features", "-o", wasm], check=True
            )
            data = wasm.read_bytes()
            coverage = struct.pack("<QII", 0, 1, 0)
            self.assertEqual(rewrite(data, coverage, 1)[1], [2])
            diagnostic, removed = rewrite(data, coverage, 0)
            self.assertEqual(removed, [2])
            self.assertIn(b"__cold_id", diagnostic)
            # Later callbacks overwrite the trap global. A stack can still prove an earlier hit.
            index, _, end = Module(diagnostic).bodies()[-1]
            frame = f"RuntimeError: unreachable\n    at https://localhost/a.wasm.br:wasm-function[{index}]:0x{end - 2:x}"
            self.assertEqual(
                list(calls(diagnostic, "a.wasm.br", frame)), [(2, index, end - 2)]
            )
            self.assertEqual(list(calls(diagnostic, "b.wasm.br", frame)), [])
            self.assertEqual(list(calls(diagnostic, "a.wasm.br", frame + "1")), [])
            bare, removed = rewrite(data, coverage, 0, indexed=False)
            self.assertEqual(removed, [2])
            self.assertNotIn(b"__cold_id", bare)
            self.assertTrue(bare.endswith(bytes([3, 0, 0, 11])))
            self.assertEqual(rewrite(data, coverage, 1, retained={2})[1], [])

    def test_optimized_trap_and_recovery(self):
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            src, wasm = folder / "test.wat", folder / "test.wasm"
            src.write_text("""(module
              (import "test" "fn" (func))
              (memory (export "memory") 1)
              (global (mut i32) (i32.const 0))
              (func (export "play") (result i32) (i32.const 42)))""")
            subprocess.run(
                [BIN / "wasm-as", src, "--all-features", "-o", wasm], check=True
            )
            data = wasm.read_bytes()
            for force in [1, None]:
                changed, removed = rewrite(data, struct.pack("<QI", 0, 1), 300, force)
                self.assertEqual(removed, [1] if force else [])
                wasm.write_bytes(changed)
                subprocess.run(
                    [BIN / "wasm-opt", wasm, *PASSES, "-o", wasm], check=True
                )
                subprocess.run(
                    [BIN / "wasm-opt", wasm, *FEATURES, *GUFA_PASSES, "-o", wasm],
                    check=True,
                )
                result = subprocess.check_output(
                    [
                        "node",
                        "-e",
                        """
                    const mod = new WebAssembly.Module(require('fs').readFileSync(0));
                    const e = new WebAssembly.Instance(mod,{test:{fn(){}}}).exports;
                    try {console.log(e.play())}
                    catch(err) {
                        if (!(err instanceof WebAssembly.RuntimeError)) throw err;
                        console.log('trap',e.__cold_id.value)
                    }
                """,
                    ],
                    input=wasm.read_bytes(),
                )
                self.assertEqual(result.strip(), b"trap 1" if force else b"42")

    def test_exported_functions_are_extracted_and_retained_by_build(self):
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            src, wasm = folder / "test.wat", folder / "test.wasm"
            src.write_text("""(module
              (import "test" "fn" (func))
              (memory (export "memory") 1)
              (global (mut i32) (i32.const 0))
              (func (export "hit"))
              (func (export "cold_export") (result i32) (i32.const 7))
              (func (result i32) (i32.const 9)))""")
            subprocess.run(
                [BIN / "wasm-as", src, "--all-features", "-o", wasm], check=True
            )
            data = wasm.read_bytes()
            self.assertEqual(exported_functions(Module(data)), {1, 2})

            # Instrument and execute only hit() so cold_export (2) and internal (3) are unobserved.
            inst = folder / "inst.wasm"
            subprocess.run(
                [BIN / "wasm-split", "--instrument", "--all-features", wasm, "-o", inst],
                check=True,
            )
            coverage = subprocess.check_output(
                [
                    "node",
                    "-e",
                    """
                const mod = new WebAssembly.Module(require('fs').readFileSync(0));
                const e = new WebAssembly.Instance(mod,{test:{fn(){}}}).exports;
                e.hit();
                const size = e.__write_profile(0, 0);
                e.__write_profile(0, size);
                process.stdout.write(Buffer.from(new Uint8Array(e.memory.buffer, 0, size)));
                """,
                ],
                input=inst.read_bytes(),
            )
            src_build = folder / "src"
            (src_build / "Build").mkdir(parents=True)
            wasm_name = "0" * 32 + ".wasm.br"
            (src_build / "index.html").write_text(wasm_name)
            (src_build / "Build" / wasm_name).write_bytes(
                subprocess.check_output(["brotli", "-c"], input=data)
            )
            profile = folder / "training"
            profile.write_bytes(coverage)
            (folder / "training.json").write_text(
                json.dumps({"original": sha(data), "profile": sha(coverage)})
            )
            target = folder / "out"
            build(src_build, target, profile, 0, strip_scope="legacy")
            manifest = json.loads(Path(str(target) + ".json").read_text())
            self.assertIn(2, manifest["retained"])
            self.assertNotIn(2, manifest["removed"])
            self.assertIn(3, manifest["removed"])

    def test_verify_boundaries_catches_stripped_exports_sendmessage_and_cleanup(self):
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            src, wasm = folder / "test.wat", folder / "test.wasm"
            src.write_text("""(module
              (import "test" "fn" (func))
              (memory (export "memory") 1)
              (global (mut i32) (i32.const 0))
              (func (export "hit"))
              (func (export "cold_export") (result i32) (i32.const 7))
              (func (result i32) (i32.const 9))
              (func (result i32) (i32.const 11)))""")
            subprocess.run([BIN / "wasm-as", src, "--all-features", "-o", wasm], check=True)
            data = wasm.read_bytes()
            smap = {
                "functions": {
                    "1": {"name": "hit", "category": "game", "signature": "System.Void Game::Hit()", "key": "managed:Game::Hit"},
                    "2": {"name": "cold_export", "category": "emscripten", "signature": None, "key": "native:cold_export"},
                    "3": {"name": "cb", "category": "framework", "signature": "System.Void CrazySDK::JSLibCallback_Init()", "key": "managed:CrazyGames.SDK::JSLibCallback_Init"},
                    "4": {"name": "AudioSource::MainThreadCleanup()", "category": "native", "signature": None, "key": "native:AudioSource::MainThreadCleanup()"},
                },
                "edges": {"1": [3]},
            }
            policy = {
                "scopes": {
                    "engine-bcl-1hop": {
                        "protectedCategories": ["game", "framework", "emscripten", "il2cpp"],
                        "closureDepth": 1,
                        "closureDepthByCategory": {"game": -1, "framework": -1},
                    }
                }
            }
            fw_js = 'SendMessage("CrazySDKSingleton", "JSLibCallback_Init");'
            self.assertEqual(
                verify_boundaries(data, [], symbol_map=smap, framework_js=fw_js, policy=policy, scope="engine-bcl-1hop"),
                [],
            )
            violations = verify_boundaries(
                data, [2, 3, 4], symbol_map=smap, framework_js=fw_js, policy=policy, scope="engine-bcl-1hop"
            )
            joined = "\n".join(violations)
            self.assertIn("Stripped WASM exports", joined)
            self.assertIn("JSLibCallback_Init", joined)
            self.assertIn("Protected", joined)
            self.assertIn("AudioSource::MainThreadCleanup()", joined)

            # Verify 2-hop export callees, SendMessage 1-hop callees, coroutine hooks, and bare export checks.
            smap_deep = {
                "functions": {
                    "1": {"name": "hit", "category": "emscripten", "signature": None, "key": "native:hit"},
                    "2": {"name": "exp_mid", "category": "native", "signature": None, "key": "native:exp_mid"},
                    "3": {"name": "exp_leaf", "category": "native", "signature": None, "key": "native:exp_leaf"},
                    "4": {"name": "MonoBehaviour_CUSTOM_StartCoroutineManaged2", "category": "native", "signature": None, "key": "native:MonoBehaviour_CUSTOM_StartCoroutineManaged2"},
                },
                "edges": {"1": [2], "2": [3]},
            }
            v2 = verify_boundaries(data, [3, 4], symbol_map=smap_deep, framework_js="", policy=policy, scope="engine-bcl-1hop")
            joined2 = "\n".join(v2)
            self.assertIn("within 2 hops", joined2)
            self.assertIn("StartCoroutineManaged2", joined2)

            coverage = struct.pack("<QIIII", 0, 1, 1, 1, 0)
            diag_wasm, _ = rewrite(data, coverage, 0, indexed=True)
            bare_wasm, _ = rewrite(data, coverage, 0, indexed=False)
            self.assertEqual(verify_bare_exports(diag_wasm), ["__cold_id"])
            self.assertEqual(verify_bare_exports(bare_wasm), [])

    def test_batch_build_retains_exports_and_verifies_boundaries(self):
        with tempfile.TemporaryDirectory() as work:
            folder = Path(work)
            src, wasm = folder / "test.wat", folder / "test.wasm"
            src.write_text("""(module
              (import "test" "fn" (func))
              (memory (export "memory") 1)
              (global (mut i32) (i32.const 0))
              (func (export "hit"))
              (func (export "cold_export") (result i32) (i32.const 7))
              (func $cold_internal (result i32) (i32.const 9)))""")
            subprocess.run([BIN / "wasm-as", src, "--all-features", "-o", wasm], check=True)
            inst = folder / "inst.wasm"
            subprocess.run([BIN / "wasm-split", "--instrument", "--all-features", wasm, "-o", inst], check=True)
            coverage = subprocess.check_output(
                [
                    "node",
                    "-e",
                    """
                    const mod = new WebAssembly.Module(require('fs').readFileSync(0));
                    const e = new WebAssembly.Instance(mod, { test: { fn() {} } }).exports;
                    e.hit();
                    const size = e.__write_profile(0, 0);
                    e.__write_profile(0, size);
                    process.stdout.write(Buffer.from(new Uint8Array(e.memory.buffer, 0, size)));
                    """,
                ],
                input=inst.read_bytes(),
            )
            data = wasm.read_bytes()

            src_build = folder / "src"
            (src_build / "Build").mkdir(parents=True)
            wasm_name = "0" * 32 + ".wasm.br"
            (src_build / "index.html").write_text(wasm_name)
            (src_build / "Build" / wasm_name).write_bytes(
                subprocess.check_output(["brotli", "-c"], input=data)
            )
            profile = folder / "training"
            profile.write_bytes(coverage)
            (folder / "training.json").write_text(
                json.dumps({"original": sha(data), "profile": sha(coverage)})
            )

            # Batch naming an exported cold function (2) must be rejected.
            bad_batch = folder / "bad.batch.json"
            bad_batch.write_text(json.dumps({"original": sha(data), "remove": [2]}))
            with self.assertRaisesRegex(ValueError, "Unknown, observed or retained indices"):
                build(src_build, folder / "out-bad", profile, 0, batch=bad_batch, strip_scope="legacy")

            # Batch naming a non-exported cold function (3) succeeds when boundaries are clean.
            ok_batch = folder / "ok.batch.json"
            ok_batch.write_text(json.dumps({"original": sha(data), "remove": [3]}))
            build(src_build, folder / "out-ok", profile, 0, batch=ok_batch, strip_scope="legacy")
            manifest = json.loads((folder / "out-ok.json").read_text())
            self.assertEqual(manifest["removed"], [3])
            self.assertIn(2, manifest["retained"])

            # Batch violating verify_boundaries (stripping a SendMessage target in legacy scope) must fail.
            (src_build / "Build" / ("0" * 32 + ".framework.js")).write_text(
                'SendMessage("Obj", "HostCallback");'
            )
            Path(str(src_build) + ".symbols.json").write_text(
                json.dumps({
                    "version": 1,
                    "original": sha(data),
                    "imports": 1,
                    "count": 3,
                    "namedCount": 3,
                    "functions": {
                        "1": {"name": "hit", "category": "game", "assembly": "Game", "signature": "System.Void Game::Hit()", "key": "managed:Game::Hit", "size": 4},
                        "2": {"name": "cold_export", "category": "emscripten", "assembly": None, "signature": None, "key": "native:cold_export", "size": 4},
                        "3": {"name": "cb", "category": "game", "assembly": "Game", "signature": "System.Void Game::HostCallback()", "key": "managed:Game::HostCallback", "size": 4},
                    },
                    "edges": {},
                })
            )
            with self.assertRaisesRegex(ValueError, "Boundary verification failed"):
                build(src_build, folder / "out-boundary", profile, 0, batch=ok_batch, strip_scope="legacy")


if __name__ == "__main__":
    unittest.main()
