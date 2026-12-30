"""Unit tests for tools/wasm_cut.py."""
import os
import struct
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dead_data  # noqa: E402
import wasm_binary as wb  # noqa: E402
import wasm_cut  # noqa: E402


def _sec(tag, payload):
    return bytes([tag]) + wasm_cut.encode_uleb(len(payload)) + payload


def _build_wasm(bodies, names=None, data_segments=None, extra_name_sub9=False):
    # Single type () -> ()
    type_sec = _sec(1, b'\x01\x60\x00\x00')
    # One imported function: env.imp
    import_sec = _sec(2, b'\x01\x03env\x03imp\x00\x00')
    func_sec = _sec(3, wasm_cut.encode_uleb(len(bodies)) + bytes([0] * len(bodies)))
    global_sec = _sec(6, b'\x00')
    export_sec = _sec(7, b'\x00')
    code_payload = bytearray(wasm_cut.encode_uleb(len(bodies)))
    for body in bodies:
        code_payload += wasm_cut.encode_uleb(len(body)) + body
    code_sec = _sec(10, bytes(code_payload))
    out = b'\x00asm\x01\x00\x00\x00' + type_sec + import_sec + func_sec + global_sec + export_sec + code_sec
    if data_segments:
        dp = bytearray(wasm_cut.encode_uleb(len(data_segments)))
        for addr, raw_bytes in data_segments:
            dp += b'\x00\x41' + wasm_cut.encode_sleb_nonneg(addr) + b'\x0b'
            dp += wasm_cut.encode_uleb(len(raw_bytes)) + raw_bytes
        out += _sec(11, bytes(dp))
    if names is not None:
        sub1 = bytearray(wasm_cut.encode_uleb(len(names)))
        for idx, nm in sorted(names.items()):
            enc = nm.encode()
            sub1 += wasm_cut.encode_uleb(idx) + wasm_cut.encode_uleb(len(enc)) + enc
        name_payload = b'\x04name' + b'\x01' + wasm_cut.encode_uleb(len(sub1)) + bytes(sub1)
        if extra_name_sub9:
            sub9 = b'\x01\x00\x04seg0'
            name_payload += b'\x09' + wasm_cut.encode_uleb(len(sub9)) + sub9
        out += _sec(0, name_payload)
    return out


class WasmCutTests(unittest.TestCase):
    def test_indirect_etc2_decoders_survive_custom_policy_and_cold_profile(self):
        names = ['EACBlock<WriteChannelRGBA8888<3u>>', 'ETC2Block<AlphaMode, WriteRGB888>',
                 'DecompressETC2<4u>', 'DecompressETC2Dispatch<4u>', 'Get64BitBlock',
                 'Get128BitBlockStart', 'Get128BitBlockEnd', 'ReadNoBlock', 'DecompressNoBlock']
        functions = {str(i): dict(name='(anonymous namespace)::' + name + '()', category='native', size=1)
                     for i, name in enumerate(names + ['First', 'Second', 'Cold'], 1)}
        symbols = dict(functions=functions, edges={'1': [10], '10': [11]})
        for policy in (wasm_cut.load_policy(), {'scopes': {'engine-bcl-1hop': {'closureDepth': 0}}}):
            result = wasm_cut.evaluate_policy(symbols, set(), scope='engine-bcl-1hop', policy=policy)
            self.assertEqual(result['keep'], set(range(1, 12)))

    def test_encode_sleb_nonneg_boundaries(self):
        for value in (0, 1, 63, 64, 127, 128, 16383, 16384, 57215):
            encoded = wasm_cut.encode_sleb_nonneg(value)
            decoded, pos = wb.sleb(encoded, 0)
            self.assertEqual(decoded, value)
            self.assertEqual(pos, len(encoded))

    def test_keep_function_names_only_drops_subsection9(self):
        raw = _build_wasm(
            [b'\x00\x0b'],
            names={1: 'Game_Update'},
            extra_name_sub9=True,
        )
        cleaned = wasm_cut.keep_function_names_only(raw)
        self.assertEqual(wb.Module(cleaned).function_names(), {1: 'Game_Update'})
        pos, end = wb.Module(cleaned).custom_payload('name')
        kinds = []
        while pos < end:
            kinds.append(cleaned[pos])
            sz, body = wb.uleb(cleaned, pos + 1)
            pos = body + sz
        self.assertEqual(kinds, [1])

    def test_call_graph_and_bounded_closure(self):
        # idx 1 -> calls 2, idx 2 -> calls 3, idx 3 -> nop
        bodies = [
            b'\x00\x10\x02\x0b',
            b'\x00\x10\x03\x0b',
            b'\x00\x0b',
        ]
        raw = _build_wasm(bodies)
        edges = wasm_cut.extract_call_graph(raw)
        self.assertEqual(edges, {1: [2], 2: [3]})
        self.assertEqual(wasm_cut.compute_closure({1}, edges, max_depth=0), {1})
        self.assertEqual(wasm_cut.compute_closure({1}, edges, max_depth=1), {1, 2})
        self.assertEqual(wasm_cut.compute_closure({1}, edges, max_depth=-1), {1, 2, 3})

    def test_classify_and_evaluate_scopes(self):
        policy = wasm_cut.load_policy()
        method_map = {
            'Meas_Run': ('Measurement.Runtime', 'System.Void Measurement.MeasurementRun::Run()'),
            'Fw_Tick': ('Framework.Common', 'System.Void Internal.Lifetime::Terminate()'),
            'Unity_Log': ('UnityEngine.CoreModule', 'System.Void UnityEngine.Debug::Log(System.Object)'),
            'Bcl_Fmt': ('System.Private.CoreLib', 'System.String System.Int32::ToString()'),
        }
        self.assertEqual(wasm_cut.classify_function('Meas_Run', method_map, policy)['category'], 'game')
        self.assertEqual(wasm_cut.classify_function('Fw_Tick', method_map, policy)['category'], 'framework')
        self.assertEqual(wasm_cut.classify_function('Unity_Log', method_map, policy)['category'], 'unity')
        self.assertEqual(wasm_cut.classify_function('Bcl_Fmt', method_map, policy)['category'], 'bcl')
        self.assertEqual(wasm_cut.classify_function('RuntimeInvoker_Void', method_map, policy)['category'], 'il2cpp')
        self.assertEqual(wasm_cut.classify_function('emscripten_webgl_create', method_map, policy)['category'], 'emscripten')

        # Graph: 1 (game) -> 3 (unity) -> 4 (bcl); 2 (framework) isolated; 5 (il2cpp) isolated;
        #        6 (emscripten) -> 7 (native) -> 8 (native)
        bodies = [
            b'\x00\x10\x03\x0b',
            b'\x00\x0b',
            b'\x00\x10\x04\x0b',
            b'\x00\x0b',
            b'\x00\x0b',
            b'\x00\x10\x07\x0b',
            b'\x00\x10\x08\x0b',
            b'\x00\x0b',
        ]
        names = {
            1: 'Meas_Run',
            2: 'Fw_Tick',
            3: 'Unity_Log',
            4: 'Bcl_Fmt',
            5: 'RuntimeInvoker_Void',
            6: 'emscripten_webgl_create',
            7: 'NativeHelper1',
            8: 'NativeHelper2',
        }
        named = _build_wasm(bodies, names=names)
        stripped = _build_wasm(bodies, names=None)
        with tempfile.TemporaryDirectory() as work:
            mmap_path = Path(work) / 'MethodMap.tsv'
            mmap_path.write_text(
                '\n'.join(f'{fn}\t{sig}\t{asm}' for fn, (asm, sig) in method_map.items()) + '\n'
            )
            smap = wasm_cut.extract_symbol_map(named, stripped, method_map_path=mmap_path, policy=policy)

        res_unbounded = wasm_cut.evaluate_policy(smap, observed=set(), scope='engine-bcl', policy=policy)
        self.assertEqual(res_unbounded['keep'], {1, 2, 3, 4, 5, 6, 7, 8})

        # engine-bcl-1hop: unbounded closure from game(1) keeps 3 -> 4, while emscripten(6) stays 1-hop -> keeps 7, drops 8!
        res_1hop = wasm_cut.evaluate_policy(smap, observed=set(), scope='engine-bcl-1hop', policy=policy)
        self.assertEqual(res_1hop['keep'], {1, 2, 3, 4, 5, 6, 7})

        res_game = wasm_cut.evaluate_policy(smap, observed=set(), scope='game-only', policy=policy)
        self.assertEqual(res_game['keep'], {1, 3, 6, 7})

        res_all = wasm_cut.evaluate_policy(smap, observed={1}, scope='all', policy=policy)
        self.assertEqual(res_all['keep'], {1, 3, 6, 7})

    def test_signature_pattern_protection_and_exported_functions(self):
        policy = wasm_cut.load_policy()
        smap = {
            'version': 1,
            'original': '0' * 64,
            'imports': 1,
            'count': 4,
            'namedCount': 4,
            'functions': {
                '1': {'name': 'm1', 'category': 'bcl', 'assembly': 'System.Private.CoreLib', 'signature': 'System.Reflection.MethodInfo[] System.RuntimeType::GetMethods(System.Reflection.BindingFlags)', 'key': 'managed:CoreLib::GetMethods', 'size': 40},
                '2': {'name': 'm2', 'category': 'bcl', 'assembly': 'System.Private.CoreLib', 'signature': 'System.Void UnityEngine.Networking.UnityWebRequest::Finalize()', 'key': 'managed:UWR::Finalize', 'size': 40},
                '3': {'name': 'm3', 'category': 'bcl', 'assembly': 'System.Private.CoreLib', 'signature': 'System.Boolean System.Number::TryParseInt32<System.Int32,IBinaryIntegerParseAndFormatInfo>()', 'key': 'managed:CoreLib::Parse', 'size': 40},
                '4': {'name': 'm4', 'category': 'bcl', 'assembly': 'System.Xml', 'signature': 'System.Void System.Xml.Unused::Read()', 'key': 'managed:Xml::Read', 'size': 40},
            },
            'edges': {},
        }
        res = wasm_cut.evaluate_policy(smap, observed=set(), scope='engine-bcl-1hop', policy=policy)
        self.assertEqual(res['keep'], {1, 2, 3})

        # Verify exported_functions and exported_names parse Export section properly.
        raw = _build_wasm([b'\x00\x0b', b'\x00\x0b'])
        raw_with_exp, _ = wasm_cut.extend_section(raw, 7, b'\x04play\x00\x01')
        self.assertEqual(wasm_cut.exported_functions(raw_with_exp), {1})
        self.assertEqual(wasm_cut.exported_names(raw_with_exp), ['play'])

    def test_unbounded_native_patterns_cover_serialization_and_ugui_depth2(self):
        policy = wasm_cut.load_policy()
        smap = {
            'version': 1,
            'original': '0' * 64,
            'imports': 1,
            'count': 5,
            'namedCount': 5,
            'functions': {
                '1': {'name': 'void Transfer_String<StreamedBinaryWrite, true>(void const*, RuntimeSerializationCommandInfo&)', 'category': 'native', 'assembly': None, 'signature': None, 'key': 'native:Transfer_String', 'size': 40},
                '2': {'name': 'HelperDepth1', 'category': 'native', 'assembly': None, 'signature': None, 'key': 'native:HelperDepth1', 'size': 20},
                '3': {'name': 'HelperDepth2', 'category': 'native', 'assembly': None, 'signature': None, 'key': 'native:HelperDepth2', 'size': 20},
                '4': {'name': 'Selectable_OnApplicationFocus', 'category': 'unity', 'assembly': 'UnityEngine.UI', 'signature': 'System.Void UnityEngine.UI.Selectable::OnApplicationFocus(System.Boolean)', 'key': 'managed:UnityEngine.UI::Selectable::OnApplicationFocus', 'size': 40},
                '5': {'name': 'UnusedNative', 'category': 'native', 'assembly': None, 'signature': None, 'key': 'native:UnusedNative', 'size': 40},
            },
            'edges': {'1': [2], '2': [3]},
        }
        res = wasm_cut.evaluate_policy(smap, observed=set(), scope='engine-bcl-1hop', policy=policy)
        self.assertEqual(res['keep'], {1, 2, 3, 4})

        # Verify protectedAssemblies protects UnityEngine.UI with unbounded closure in engine-bcl-1hop,
        # while still respecting aggressive 'game-only' scope.
        smap_ui = {
            'version': 1,
            'original': '0' * 64,
            'imports': 1,
            'count': 3,
            'namedCount': 3,
            'functions': {
                '1': {'name': 'Layout_Set', 'category': 'unity', 'assembly': 'UnityEngine.UI', 'signature': 'System.Void UnityEngine.UI.HorizontalOrVerticalLayoutGroup::SetChildrenAlongAxis(System.Int32,System.Boolean)', 'key': 'managed:UnityEngine.UI::Layout', 'size': 40},
                '2': {'name': 'BclHelper1', 'category': 'bcl', 'assembly': 'System.Private.CoreLib', 'signature': 'System.Void System.Helper1::Run()', 'key': 'managed:CoreLib::H1', 'size': 20},
                '3': {'name': 'BclHelper2', 'category': 'bcl', 'assembly': 'System.Private.CoreLib', 'signature': 'System.Void System.Helper2::Run()', 'key': 'managed:CoreLib::H2', 'size': 20},
            },
            'edges': {'1': [2], '2': [3]},
        }
        self.assertEqual(wasm_cut.evaluate_policy(smap_ui, observed=set(), scope='engine-bcl-1hop', policy=policy)['keep'], {1, 2, 3})
        self.assertEqual(wasm_cut.evaluate_policy(smap_ui, observed=set(), scope='game-only', policy=policy)['keep'], set())

    def test_rewrite_wasm_indexed_and_bare(self):
        raw = _build_wasm([b'\x00\x01\x0b', b'\x00\x01\x01\x0b'])
        idx_wasm, removed = wasm_cut.rewrite_wasm(raw, keep_set={1}, indexed=True)
        self.assertEqual(removed, [2])
        self.assertIn(b'__cold_id', idx_wasm)

        bare_wasm, removed_bare = wasm_cut.rewrite_wasm(raw, keep_set={1}, indexed=False)
        self.assertEqual(removed_bare, [2])
        self.assertNotIn(b'__cold_id', bare_wasm)
        bodies = wb.Module(bare_wasm).bodies()
        _, s2, e2 = bodies[1]
        self.assertEqual(bare_wasm[s2:e2], b'\x00\x00\x0b')

    def test_check_layout_allowing_zeroed(self):
        base = wb.Module(_build_wasm([b'\x00\x0b'], data_segments=[(0, b'ABCD'), (4, b'EFGH'), (8, b'\x00\x00')]))
        final_ok = wb.Module(_build_wasm([b'\x00\x0b'], data_segments=[(0, b'A\x00CD'), (4, b'\x00FGH')]))
        image = wasm_cut.check_layout_allowing_zeroed(base, final_ok, 8)
        self.assertEqual(bytes(image), b'A\x00CD\x00FGH')

        final_bad = wb.Module(_build_wasm([b'\x00\x0b'], data_segments=[(0, b'AXCD')]))
        with self.assertRaises(dead_data.DeadDataError):
            wasm_cut.check_layout_allowing_zeroed(base, final_bad, 8)

    def test_extract_symbol_map_rejects_missing_empty_or_unmatched_method_map(self):
        policy = wasm_cut.load_policy()
        bodies = [b'\x00\x0b']
        named = _build_wasm(bodies, names={1: 'Meas_Run'})
        stripped = _build_wasm(bodies, names=None)
        with tempfile.TemporaryDirectory() as work:
            w = Path(work)
            with self.assertRaisesRegex(wasm_cut.WasmCutError, 'Missing IL2CPP MethodMap.tsv'):
                wasm_cut.extract_symbol_map(named, stripped, method_map_path=None, policy=policy)
            with self.assertRaisesRegex(wasm_cut.WasmCutError, 'Missing IL2CPP MethodMap.tsv'):
                wasm_cut.extract_symbol_map(named, stripped, method_map_path=w / 'absent.tsv', policy=policy)

            empty = w / 'empty.tsv'
            empty.write_text('')
            with self.assertRaisesRegex(wasm_cut.WasmCutError, 'Empty or invalid IL2CPP MethodMap.tsv'):
                wasm_cut.extract_symbol_map(named, stripped, method_map_path=empty, policy=policy)

            unmatched = w / 'unmatched.tsv'
            unmatched.write_text('Other_Func\tSystem.Void Other::Run()\tOther.Asm\n')
            with self.assertRaisesRegex(wasm_cut.WasmCutError, 'matched 0 of 1 named WASM functions'):
                wasm_cut.extract_symbol_map(named, stripped, method_map_path=unmatched, policy=policy)

    def test_cut_build_invalidates_stale_pre_cut_cache_and_reuses_valid_cache(self):
        with tempfile.TemporaryDirectory() as work:
            w = Path(work)
            project = w / 'proj'
            output = project / 'Build-WebGL'
            (output / 'Build').mkdir(parents=True)
            mmap = project / 'Library/Bee/artifacts/WebGL/il2cppOutput/wasm/cpp/Symbols/MethodMap.tsv'
            mmap.parent.mkdir(parents=True)
            mmap.write_text(
                'Meas_Run\tSystem.Void Measurement.Run::Go()\tMeasurement.Runtime\n'
                'Bcl_Unused\tSystem.Void System.Xml.Reader::Read()\tSystem.Xml\n'
            )

            def make_pair(extra_nop_count):
                bodies = [b'\x00' + (b'\x01' * extra_nop_count) + b'\x0b', b'\x00\x01\x01\x0b']
                names = {1: 'Meas_Run', 2: 'Bcl_Unused'}
                return _build_wasm(bodies, names=names), _build_wasm(bodies, names=None)

            named_v1, stripped_v1 = make_pair(0)
            named_v2, stripped_v2 = make_pair(2)
            shipped = output / 'Build' / 'app.wasm.br'
            shipped.write_bytes(subprocess.run(['brotli', '-c', '-q', '1'], input=named_v1, stdout=subprocess.PIPE, check=True).stdout)

            train_calls = []

            def fake_strip_debug_names(raw, _binaryen):
                return stripped_v1 if raw == named_v1 else stripped_v2

            def fake_run_smoke(_build_dir, _screenshot, wasm_profile=None):
                if wasm_profile is not None:
                    train_calls.append(Path(wasm_profile))
                    Path(wasm_profile).write_bytes(struct.pack('<QII', 0, 1, 0))
                return {'status': 'ready', 'coldId': 0, 'errors': []}

            real_subproc = subprocess.run

            def fake_subproc(cmd, *args, **kwargs):
                if isinstance(cmd, list) and cmd and str(cmd[0]).endswith('wasm-split'):
                    out_idx = cmd.index('-o') + 1
                    Path(cmd[out_idx]).write_bytes(Path(cmd[-3]).read_bytes())
                    return subprocess.CompletedProcess(cmd, 0)
                return real_subproc(cmd, *args, **kwargs)

            cfg = {'scope': 'engine-bcl-1hop', 'gufa': False, 'postDeadData': False, 'bare': True}
            with (
                mock.patch.object(wasm_cut, 'strip_debug_names', side_effect=fake_strip_debug_names),
                mock.patch.object(wasm_cut, 'optimize_cut', side_effect=lambda raw, _b, gufa=True: raw),
                mock.patch.object(wasm_cut, 'run_smoke', side_effect=fake_run_smoke),
                mock.patch.object(wasm_cut.subprocess, 'run', side_effect=fake_subproc),
            ):
                # 1. Measure run (overwrite_output=True) populates Cut/ cache and overwrites shipped wasm.
                stats1 = wasm_cut.cut_build('/fake/Editor/Unity', str(project), str(output), cfg, overwrite_output=True)
                self.assertEqual(stats1['preCutWasmRaw'], len(stripped_v1))
                self.assertEqual(len(train_calls), 1)

                # 2. Follow-up standalone run (overwrite_output=False) recognizes post-cut shipped wasm and reuses cache.
                stats2 = wasm_cut.cut_build('/fake/Editor/Unity', str(project), str(output), cfg, overwrite_output=False)
                self.assertEqual(stats2['preCutWasmRaw'], len(stripped_v1))
                self.assertEqual(len(train_calls), 1)

                # 3. Unity rebuild replaces Build-WebGL/Build/*.wasm.br -> overwrite_output=False must refresh cache & retrain!
                shipped.write_bytes(subprocess.run(['brotli', '-c', '-q', '1'], input=named_v2, stdout=subprocess.PIPE, check=True).stdout)
                stats3 = wasm_cut.cut_build('/fake/Editor/Unity', str(project), str(output), cfg, overwrite_output=False)
                self.assertEqual(stats3['preCutWasmRaw'], len(stripped_v2))
                self.assertEqual(len(train_calls), 2)
                self.assertEqual((project / 'Cut' / 'pre_cut.named.wasm').read_bytes(), named_v2)


if __name__ == '__main__':
    unittest.main()
