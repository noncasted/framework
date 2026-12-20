"""Unit tests for universal WebGL player hardening (storage SecurityError and WebAudio decode guards)."""

import hashlib
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from harden import (
    AUDIO_DECODE_SAFE,
    AUDIO_DECODE_TARGET,
    STORAGE_CACHES_SAFE,
    STORAGE_CACHES_TARGET,
    STORAGE_IDB_SAFE,
    STORAGE_IDB_TARGET,
    guard_audio_decode,
    guard_storage,
    harden_build,
)
from player import MARKER, read, sha


class HardenTests(unittest.TestCase):
    def test_guard_storage_is_idempotent_and_safe_when_getters_throw(self):
        loader = (
            "function createUnityInstance(c,cfg){"
            f"var {STORAGE_IDB_TARGET};"
            f"var noCache={STORAGE_CACHES_TARGET};"
            "return {b, noCache};}"
        )
        guarded, changed = guard_storage(loader)
        self.assertTrue(changed)
        self.assertIn(STORAGE_IDB_SAFE, guarded)
        self.assertIn(STORAGE_CACHES_SAFE, guarded)
        self.assertNotIn(STORAGE_IDB_TARGET, guarded)

        again, changed2 = guard_storage(guarded)
        self.assertFalse(changed2)
        self.assertEqual(again, guarded)

        # Execute the guarded loader in Node with throwing indexedDB and caches getters.
        out = subprocess.check_output(
            [
                "node",
                "-e",
                f"""
                globalThis.window = {{}};
                Object.defineProperty(globalThis.window, 'indexedDB', {{ get() {{ throw new Error('SecurityError'); }} }});
                Object.defineProperty(globalThis.window, 'caches', {{ get() {{ throw new Error('SecurityError'); }} }});
                {guarded}
                console.log(JSON.stringify(createUnityInstance()));
                """,
            ],
            text=True,
        )
        self.assertEqual(json.loads(out), {"b": None, "noCache": True})

    def test_guard_audio_decode_swallows_rejection_and_substitutes_silent_buffer(self):
        fw = b"var fn=function(WEBAudio,audioData,soundClip){" + AUDIO_DECODE_TARGET + b";};"
        guarded, changed = guard_audio_decode(fw)
        self.assertTrue(changed)
        self.assertIn(AUDIO_DECODE_SAFE, guarded)
        self.assertNotIn(AUDIO_DECODE_TARGET, guarded)

        again, changed2 = guard_audio_decode(guarded)
        self.assertFalse(changed2)
        self.assertEqual(again, guarded)

        out = subprocess.check_output(
            [
                "node",
                "-e",
                f"""
                process.on('unhandledRejection', (e) => {{ console.error('UNHANDLED', e); process.exit(2); }});
                {guarded.decode('utf-8')}
                const clip = {{ error: false, buffer: null }};
                const WEBAudio = {{
                    audioContext: {{
                        createBuffer(ch, len, rate) {{ return {{ ch, len, rate }}; }},
                        decodeAudioData(_d, _ok, onErr) {{
                            onErr('EncodingError');
                            return Promise.reject(new Error('EncodingError'));
                        }},
                    }},
                }};
                fn(WEBAudio, new ArrayBuffer(4), clip);
                setTimeout(() => console.log(JSON.stringify(clip)), 20);
                """,
            ],
            text=True,
        )
        parsed = json.loads(out.strip().splitlines()[-1])
        self.assertEqual(parsed, {"error": False, "buffer": {"ch": 1, "len": 1, "rate": 22050}})

    def test_harden_build_rewrites_hashed_loader_index_framework_and_manifest(self):
        with tempfile.TemporaryDirectory() as work:
            root = Path(work) / "cand"
            (root / "Build").mkdir(parents=True)
            loader_src = f"function createUnityInstance(){{var {STORAGE_IDB_TARGET};if({STORAGE_CACHES_TARGET})return 1;}}"
            old_loader_name = hashlib.md5(loader_src.encode()).hexdigest() + ".loader.js"
            (root / "Build" / old_loader_name).write_text(loader_src, encoding="utf-8")

            fw_src = b"var x=1;" + AUDIO_DECODE_TARGET + b";"
            fw_br = subprocess.check_output(["brotli", "-c", "-q", "4", "-C", MARKER], input=fw_src)
            fw_name = "b" * 32 + ".framework.js.br"
            (root / "Build" / fw_name).write_bytes(fw_br)

            (root / "index.html").write_text(
                f'<script src="Build/{old_loader_name}"></script><script>"{fw_name}"</script>',
                encoding="utf-8",
            )
            manifest = Path(str(root) + ".json")
            manifest.write_text(json.dumps({"kind": "bare", "framework": sha(fw_src)}) + "\n", encoding="utf-8")

            res = harden_build(root, window=18)
            self.assertEqual(
                res,
                {
                    "storageGuarded": True,
                    "audioDecodeGuarded": True,
                    "loaderChanged": True,
                    "frameworkChanged": True,
                },
            )
            self.assertFalse((root / "Build" / old_loader_name).exists())
            loaders = list((root / "Build").glob("*.loader.js"))
            self.assertEqual(len(loaders), 1)
            self.assertIn(loaders[0].name, (root / "index.html").read_text(encoding="utf-8"))
            self.assertIn(AUDIO_DECODE_SAFE, read(root, ".framework.js.br"))
            updated_manifest = json.loads(manifest.read_text(encoding="utf-8"))
            self.assertEqual(updated_manifest["framework"], sha(read(root, ".framework.js.br")))
            self.assertEqual(updated_manifest["hardening"], res)

            # Second pass is a pure idempotent no-op.
            res2 = harden_build(root, window=18)
            self.assertFalse(res2["loaderChanged"])
            self.assertFalse(res2["frameworkChanged"])
            self.assertTrue(res2["storageGuarded"])
            self.assertTrue(res2["audioDecodeGuarded"])


if __name__ == "__main__":
    unittest.main()
