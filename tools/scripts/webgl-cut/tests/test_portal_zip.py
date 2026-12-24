import hashlib
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from pipeline import dir_hashes
from player import sha
from portal_zip import package


class PortalZipTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.run_dir = root = Path(temp.name)
        ship = root / "ship"
        (ship / "Build").mkdir(parents=True)
        (ship / "StreamingAssets").mkdir()
        (ship / "StreamingAssets/content").write_bytes(b"content")
        wasm = b"\0asm\1\0\0\0\x07\x01\x00"
        names = []
        for suffix, raw in [(".data.br", b"data"), (".loader.js", b"loader"),
                            (".framework.js.br", b"glue"), (".wasm.br", wasm)]:
            data = subprocess.check_output(["brotli", "-c"], input=raw) if suffix.endswith(".br") else raw
            name = hashlib.md5(data).hexdigest() + suffix
            (ship / "Build" / name).write_bytes(data)
            names.append(name)
        (ship / "index.html").write_text(" ".join(names))
        (root / "ship.sha256").write_text("".join(f"{h}  {n}\n" for n, h in dir_hashes(ship).items()))
        summary = dict(passed=1, total=1, failed=0, traps=0, audioFailed=False)
        self.report = dict(status="PASS", releaseBare=True, reproducible=True, negativeCheck={"ok": True},
                           bareDiagnosticExports=[], validationSummary=summary, bareValidationSummary=summary)
        (root / "report.json").write_text(json.dumps(self.report))
        (root / "validate-bare").mkdir()
        (root / "validate-bare/suite-report.json").write_text(json.dumps(
            dict(wasm=sha(wasm), framework=sha(b"glue"), summary=summary)))

    def test_only_portal_files_and_stable_bytes(self):
        a, b = self.run_dir / "a.zip", self.run_dir / "b.zip"
        self.assertEqual(package(self.run_dir, a), 5)
        package(self.run_dir, b)
        self.assertEqual(a.read_bytes(), b.read_bytes())
        with ZipFile(a) as archive:
            self.assertNotIn("index.html", archive.namelist())
            self.assertEqual(archive.read("StreamingAssets/content"), b"content")

    def test_refuses_unverified_or_modified_players(self):
        root = self.run_dir
        output = root / "invalid.zip"
        for change in [dict(negativeCheck=None), dict(bareDiagnosticExports=["__cold_id"]),
                       dict(bareValidationSummary=None), dict(releaseBare=False), {}]:
            (root / "report.json").write_text(json.dumps(self.report | change))
            if not change:
                (root / "ship/StreamingAssets/content").write_bytes(b"changed")
            with self.assertRaises(ValueError):
                package(root, output)
            self.assertFalse(output.exists())
