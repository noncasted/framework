import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

"""Unit tests for symbol-aware WASM policy, call-graph closure, stripping, and trap recovery."""

import json
import struct
import subprocess
import tempfile
import unittest
from pathlib import Path

from pipeline import recover_round_traps
from player import BIN, MARKER, sha
from profile import record
from strip import build as strip_build
from symbols import (
    summarize_profile,
    classify_function,
    decode_stack,
    evaluate_policy,
    extract_symbol_map,
    load_policy,
    load_symbol_map,
    load_symbol_registry,
    parse_wasm_frames,
    save_symbol_registry,
    sidecar_path,
)
from traces import scan_console


def assemble_wat(wat_text, tmp_dir):
    wat = tmp_dir / "mod.wat"
    named = tmp_dir / "named.wasm"
    stripped = tmp_dir / "stripped.wasm"
    wat.write_text(wat_text)
    subprocess.run([BIN / "wasm-as", wat, "-g", "-o", named], check=True)
    subprocess.run([BIN / "wasm-opt", named, "--strip-debug", "-o", stripped], check=True)
    return named.read_bytes(), stripped.read_bytes()


def write_fake_build(folder, wasm_bytes):
    (folder / "Build").mkdir(parents=True)
    br = subprocess.check_output(
        ["brotli", "-c", "-q", "4", "-C", MARKER], input=wasm_bytes
    )
    name = "a" * 32 + ".wasm.br"
    (folder / "Build" / name).write_bytes(br)
    (folder / "index.html").write_text(
        f'<meta name="neon-dodge-platform" content="website"><script>"{name}"</script>'
    )


SYNTHETIC_WAT = """
(module
  (import "env" "imp" (func $imp (param i32)))
  (global $g (mut i32) (i32.const 0))
  (func $game_hot (export "hot")
    (call $imp (i32.const 1))
  )
  (func $game_cold
    (call $native_helper)
    (call $imp (i32.const 2))
  )
  (func $native_helper
    (call $imp (i32.const 3))
  )
  (func $bcl_dead
    (call $imp (i32.const 4))
    (call $imp (i32.const 5))
    (call $imp (i32.const 6))
  )
  (func $fullscreenChangeEventhandlerFunc
    (call $imp (i32.const 7))
  )
  (func $unity_dead
    (call $imp (i32.const 8))
    (call $imp (i32.const 9))
  )
)
"""


class SymbolsPolicyTests(unittest.TestCase):
    def test_generic_classification_defaults_unknown_managed_to_game(self):
        policy = load_policy()
        mmap = {
            "MyCustomGameFunc": ("BrandNewGameAssembly", "System.Void Board::Tick()"),
            "NetSync": ("Internal.Network", "System.Void Peer::Send()"),
            "UnityLog": ("UnityEngine.CoreModule", "System.Void Debug::Log()"),
            "RegexRun": ("System.Text.RegularExpressions", "System.Boolean Regex::Match()"),
        }
        self.assertEqual(classify_function("MyCustomGameFunc", mmap, policy)["category"], "game")
        self.assertEqual(classify_function("NetSync", mmap, policy)["category"], "framework")
        self.assertEqual(classify_function("UnityLog", mmap, policy)["category"], "unity")
        self.assertEqual(classify_function("RegexRun", mmap, policy)["category"], "bcl")
        self.assertEqual(
            classify_function("fullscreenChangeEventhandlerFunc", mmap, policy)["category"],
            "emscripten",
        )
        self.assertEqual(
            classify_function("RuntimeInvoker_InstVoid_t123", mmap, policy)["category"],
            "il2cpp",
        )
        self.assertEqual(
            classify_function("SpriteUtility::GenerateOutline", mmap, policy)["category"],
            "native",
        )

    def test_extract_policy_closure_and_portable_registry(self):
        with tempfile.TemporaryDirectory() as work:
            w = Path(work)
            named, stripped = assemble_wat(SYNTHETIC_WAT, w)
            mmap = w / "MethodMap.tsv"
            mmap.write_text(
                "game_hot\tSystem.Void Player::Tick()\tGameplay\n"
                "game_cold\tSystem.Void Room::JoinByCode()\tLobby\n"
                "bcl_dead\tSystem.Void System.Xml.Reader::Read()\tSystem.Xml\n"
                "unity_dead\tSystem.Void UnityEngine.Physics::Unused()\tUnityEngine.PhysicsModule\n"
            )
            smap = extract_symbol_map(named, stripped, mmap)
            self.assertEqual(smap["count"], 6)
            self.assertEqual(smap["namedCount"], 6)

            # Only function index 1 (game_hot) is observed in profile.
            res = evaluate_policy(smap, {1}, scope="engine-bcl", registry={"version": 1, "symbols": {}})
            # Expected kept:
            #   1: game_hot (observed + game)
            #   2: game_cold (game -> protected even when unobserved!)
            #   3: native_helper (direct callee of game_cold -> protected by call-graph closure!)
            #   5: fullscreenChangeEventhandlerFunc (emscripten DOM handler -> protected!)
            # Expected strippable:
            #   4: bcl_dead (bcl, unobserved)
            #   6: unity_dead (unity, unobserved)
            self.assertEqual(res["keep"], {1, 2, 3, 5})
            self.assertEqual(res["breakdown"]["game"]["strippable"], 0)
            self.assertEqual(res["breakdown"]["emscripten"]["strippable"], 0)
            self.assertEqual(res["breakdown"]["bcl"]["strippable"], 1)
            self.assertEqual(res["breakdown"]["unity"]["strippable"], 1)

            # Match a previously exercised native or managed function by its project
            # fingerprint, even if it is named and absent from the current profile.
            packed = w / "packed"
            write_fake_build(packed, stripped)
            sidecar_path(packed).write_text(json.dumps(smap))
            summary = summarize_profile(packed, extra_retained={4})
            self.assertEqual(summary["breakdown"]["bcl"]["strippable"], 0)
            self.assertEqual(summary["breakdown"]["unity"]["strippable"], 1)

            # Now record bcl_dead in portable symbol registry -> survives even if indices shift!
            reg_path = w / "retained-symbols.json"
            bcl_key = smap["functions"]["4"]["key"]
            added, total = save_symbol_registry(reg_path, {bcl_key: {"reason": "test", "category": "bcl"}})
            self.assertEqual((added, total), (1, 1))
            res2 = evaluate_policy(
                smap, {1}, scope="engine-bcl", registry=load_symbol_registry(reg_path), extra_retained={6}
            )
            self.assertIn(4, res2["keep"])
            self.assertIn(6, res2["keep"])
            self.assertEqual(res2["registryCount"], 1)
            self.assertEqual(res2["extraRetainedCount"], 1)

            res_no_reg = evaluate_policy(
                smap, {1}, scope="engine-bcl", registry={"version": 1, "symbols": {}}, extra_retained={4, 6}
            )
            self.assertEqual(res_no_reg["registryCount"], 0)
            self.assertEqual(res_no_reg["extraRetainedCount"], 2)

            # In 'all' scope, uncalled game_cold becomes strippable (unless observed/retained)
            res_all = evaluate_policy(smap, {1}, scope="all", registry={"version": 1, "symbols": {}})
            self.assertEqual(res_all["keep"], {1, 5})

    def test_four_scopes_and_one_hop_closure_depth(self):
        # Call chain 1: game_cold(2) -> fw_cold(3) -> hop1_bcl(4) -> hop2_bcl(5)
        # Call chain 2: emscripten(6) -> native_hop1(8) -> native_hop2(9)
        # Plus observed game_hot(1), unused_invoker(7)
        smap = {
            "version": 1,
            "original": "0" * 64,
            "imports": 1,
            "count": 9,
            "namedCount": 9,
            "functions": {
                "1": {"name": "hot", "category": "game", "assembly": "Gameplay", "signature": "A", "key": "managed:Gameplay::A", "size": 50},
                "2": {"name": "cold", "category": "game", "assembly": "Gameplay", "signature": "B", "key": "managed:Gameplay::B", "size": 50},
                "3": {"name": "fw", "category": "framework", "assembly": "Internal", "signature": "C", "key": "managed:Internal::C", "size": 50},
                "4": {"name": "bcl1", "category": "bcl", "assembly": "System.Private.CoreLib", "signature": "D", "key": "managed:System.Private.CoreLib::D", "size": 50},
                "5": {"name": "bcl2", "category": "bcl", "assembly": "System.Private.CoreLib", "signature": "E", "key": "managed:System.Private.CoreLib::E", "size": 50},
                "6": {"name": "fullscreenChangeEventhandlerFunc", "category": "emscripten", "assembly": None, "signature": None, "key": "native:fullscreenChangeEventhandlerFunc", "size": 50},
                "7": {"name": "RuntimeInvoker_Unused", "category": "il2cpp", "assembly": None, "signature": None, "key": "native:RuntimeInvoker_Unused", "size": 50},
                "8": {"name": "NativeHelper1", "category": "native", "assembly": None, "signature": None, "key": "native:NativeHelper1", "size": 50},
                "9": {"name": "NativeHelper2", "category": "native", "assembly": None, "signature": None, "key": "native:NativeHelper2", "size": 50},
            },
            "edges": {"2": [3], "3": [4], "4": [5], "6": [8], "8": [9]},
        }
        empty_reg = {"version": 1, "symbols": {}}
        # 1. engine-bcl: full transitive closure + il2cpp -> keeps all 9
        self.assertEqual(evaluate_policy(smap, {1}, scope="engine-bcl", registry=empty_reg)["keep"], {1, 2, 3, 4, 5, 6, 7, 8, 9})
        # 2. engine-bcl-1hop: unbounded closure from game(1,2) & framework(3) keeps bcl1(4) AND bcl2(5),
        #    while emscripten(6) stays 1-hop -> keeps native_hop1(8), drops native_hop2(9)!
        self.assertEqual(evaluate_policy(smap, {1}, scope="engine-bcl-1hop", registry=empty_reg)["keep"], {1, 2, 3, 4, 5, 6, 7, 8})
        # 3. game-only: keeps game(1,2), emscripten(6) + 1-hop callees (3, 8); drops bcl(4,5), il2cpp(7), native_hop2(9)!
        self.assertEqual(evaluate_policy(smap, {1}, scope="game-only", registry=empty_reg)["keep"], {1, 2, 3, 6, 8})
        # 4. all: keeps observed(1), emscripten(6) + 1-hop callee (8); drops game_cold(2), fw(3), bcl(4,5), il2cpp(7), native_hop2(9)!
        self.assertEqual(evaluate_policy(smap, {1}, scope="all", registry=empty_reg)["keep"], {1, 6, 8})

    def test_post_dead_data_layout_allows_previously_zeroed_bytes(self):
        from post_dead_data import check_layout_allowing_zeroed
        import dead_data

        class FakeMod:
            def __init__(self, payload):
                self.data = payload
            def data_segments(self):
                return [(0, 0, len(self.data))]

        base = FakeMod(b"\x11\x22\x33\x44")
        zeroed_ok = FakeMod(b"\x11\x00\x33\x00")
        corrupted = FakeMod(b"\x11\x99\x33\x44")
        check_layout_allowing_zeroed(base, zeroed_ok, 4)
        with self.assertRaises(dead_data.DeadDataError):
            check_layout_allowing_zeroed(base, corrupted, 4)

    def test_scan_console_and_auto_recover_symbol(self):
        with tempfile.TemporaryDirectory() as work:
            w = Path(work)
            named, stripped = assemble_wat(SYNTHETIC_WAT, w)
            mmap = w / "MethodMap.tsv"
            mmap.write_text(
                "game_hot\tSystem.Void Player::Tick()\tGameplay\n"
                "game_cold\tSystem.Void Room::JoinByCode()\tLobby\n"
                "bcl_dead\tSystem.Void System.Xml.Reader::Read()\tSystem.Xml\n"
                "unity_dead\tSystem.Void UnityEngine.Physics::Unused()\tUnityEngine.PhysicsModule\n"
            )
            packed = w / "packed"
            write_fake_build(packed, stripped)
            smap = extract_symbol_map(named, stripped, mmap)
            sidecar_path(packed).write_text(json.dumps(smap))

            # Build a trap candidate where function 4 (bcl_dead) is replaced with an indexed trap.
            from strip import rewrite

            profile_bytes = b"\0" * 8 + struct.pack("<6I", 1, 0, 0, 0, 0, 0)
            trapped_wasm, removed = rewrite(stripped, profile_bytes, 0, retained={1, 2, 3, 5, 6})
            self.assertEqual(removed, [4])
            cand = w / "cand"
            write_fake_build(cand, trapped_wasm)
            record(
                cand,
                original=sha(stripped),
                wasm=sha(trapped_wasm),
                kind="trap",
                negative=None,
                removed=removed,
            )

            # Find exact offset of the unreachable byte (0x00) inside trapped function 4.
            from wasm_binary import Module

            bodies = {i: (s, e) for i, s, e in Module(trapped_wasm).bodies()}
            start, end = bodies[4]
            unreachable_offset = end - 2  # ... 0x00 0x0b
            wasm_name = "a" * 32 + ".wasm.br"
            console = w / "console.txt"
            console.write_text(
                f"Uncaught RuntimeError: unreachable\n"
                f"    at {wasm_name}:wasm-function[4]:0x{unreachable_offset:x}\n"
            )

            found = scan_console(cand, console, source=packed)
            self.assertEqual(len(found), 1)
            self.assertEqual(found[0]["functionIndex"], 4)
            self.assertEqual(found[0]["symbolKey"], "managed:System.Xml::System.Void System.Xml.Reader::Read()")

            # Verify pipeline auto-recovery writes the portable symbol into the working registry.
            work_reg = w / "work-reg.json"
            report = {"traps": [{"caseId": "case-xml", "trapPath": None, "consolePath": str(console)}]}
            events, new_syms = recover_round_traps(cand, packed, report, w / "traps", 1, work_reg)
            self.assertEqual(len(events), 1)
            self.assertIn("managed:System.Xml::System.Void System.Xml.Reader::Read()", new_syms)
            saved = load_symbol_registry(work_reg)
            self.assertIn("managed:System.Xml::System.Void System.Xml.Reader::Read()", saved["symbols"])

            # Verify Chrome + Safari 18 stack decoding against packed & indexed cut builds.
            mixed_stack = (
                f"RuntimeError: unreachable\n"
                f"    at https://cdn.example/{wasm_name}:wasm-function[4]:0x{unreachable_offset:x}\n"
                f"<?>.wasm-function[4]@[wasm code]\n"
                f"1@wasm-function[1]\n"
            )
            frames = parse_wasm_frames(mixed_stack)
            self.assertEqual([(f[0], f[1]) for f in frames], [(4, unreachable_offset), (4, None), (1, None)])
            decoded = decode_stack(packed, mixed_stack, cut_build=cand)
            self.assertEqual(len(decoded), 3)
            self.assertTrue(decoded[0]["stubTrap"])
            self.assertEqual(decoded[0]["originalIndex"], 4)
            self.assertEqual(decoded[0]["symbol"], "managed:System.Xml::System.Void System.Xml.Reader::Read()")
            self.assertTrue(decoded[1]["stubTrap"])
            self.assertEqual(decoded[1]["originalIndex"], 4)
            self.assertFalse(decoded[2].get("stubTrap", False))

    def test_load_symbol_map_rejects_named_sidecar_without_managed_symbols(self):
        with tempfile.TemporaryDirectory() as work:
            w = Path(work)
            named, stripped = assemble_wat(SYNTHETIC_WAT, w)
            packed = w / "packed"
            write_fake_build(packed, stripped)
            bad_smap = {
                "version": 1,
                "original": sha(stripped),
                "imports": 1,
                "count": 1,
                "namedCount": 1,
                "functions": {
                    "1": {"name": "game_hot", "category": "native", "assembly": None, "signature": None, "key": "native:game_hot", "size": 10}
                },
                "edges": {},
            }
            sidecar_path(packed).write_text(json.dumps(bad_smap))
            with self.assertRaisesRegex(ValueError, "zero managed symbols"):
                load_symbol_map(packed, expected_original=sha(stripped))

    def test_summarize_profile_protects_exports_and_export_callees(self):
        wat = """
        (module
          (import "env" "imp" (func $imp (param i32)))
          (func $exported_bcl (export "host_entry")
            (call $callee_unity))
          (func $callee_unity
            (call $imp (i32.const 1)))
          (func $dead_bcl
            (call $imp (i32.const 2)))
        )
        """
        with tempfile.TemporaryDirectory() as work:
            w = Path(work)
            named, stripped = assemble_wat(wat, w)
            mmap = w / "MethodMap.tsv"
            mmap.write_text(
                "exported_bcl\tSystem.Void System.Xml.Entry::Go()\tSystem.Xml\n"
                "callee_unity\tSystem.Void UnityEngine.Physics::Step()\tUnityEngine.PhysicsModule\n"
                "dead_bcl\tSystem.Void System.Xml.Unused::Drop()\tSystem.Xml\n"
            )
            smap = extract_symbol_map(named, stripped, mmap)
            packed = w / "packed"
            write_fake_build(packed, stripped)
            sidecar_path(packed).write_text(json.dumps(smap))
            summary = summarize_profile(packed, scope="all")
            self.assertEqual(summary["protected"], 2)
            self.assertEqual(summary["strippable"], 1)
            self.assertEqual(summary["breakdown"]["bcl"]["strippable"], 1)
            self.assertEqual(summary["breakdown"]["unity"]["strippable"], 0)


if __name__ == "__main__":
    unittest.main()
