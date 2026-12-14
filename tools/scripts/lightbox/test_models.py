"""Run with python -m unittest discover -s tools/scripts/lightbox."""
import json
import shutil
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from lightbox import parse_variant
from models import MODEL_SUFFIXES, prepare_models
from store import Store


class ModelTests(unittest.TestCase):
    def setUp(self):
        cache = tempfile.TemporaryDirectory()
        self.addCleanup(cache.cleanup)
        self.folder = Path(cache.name)
        self.store = Store(self.folder)

    def test_variant_paths(self):
        for suffix in MODEL_SUFFIXES:
            path = self.folder / ("model with spaces" + suffix.upper())
            path.touch()
            self.assertEqual(parse_variant(0, f"B={path}:blue"),
                             {"label": "B", "path": str(path), "caption": "blue"})

    def test_images_and_frame_folders_do_not_require_blender(self):
        frames = self.folder / "frames.obj"
        frames.mkdir()
        image = frames / "a.png"
        image.touch()
        items = [{"path": str(path)} for path in [image, frames]]
        with patch("models.subprocess.run") as run:
            prepare_models(items, self.folder)
            run.assert_not_called()
        self.assertEqual([self.store.media(item, 0.1)["kind"] for item in items], ["image", "frames"])

    @unittest.skipUnless(shutil.which("blender"), "Blender required")
    def test_history_contains_standalone_model(self):
        path = self.folder / "triangle.obj"
        path.write_text("v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n")
        items = [{"path": str(path), "from": "test"}]
        prepare_models(items, self.folder)
        self.store.add_shown(items)
        path.unlink()
        reopened = Store(self.folder)
        media = reopened.history[0]["media"]
        self.assertEqual(media, {"kind": "model", "src": "cv://ui/models/1.glb"})
        data, mime = reopened.read("1.glb")
        self.assertEqual(mime, "model/gltf-binary")
        self.assertEqual(data[:4], b"glTF")
        self.assertEqual(len(json.loads(data[20:20 + int.from_bytes(data[12:16], "little")])["meshes"]), 1)

    @unittest.skipUnless(shutil.which("blender"), "Blender required")
    def test_bad_input_reports_source(self):
        path = self.folder / "broken.blend"
        path.write_text("invalid")
        with self.assertRaisesRegex(RuntimeError, "broken.blend"):
            prepare_models([{"path": str(path)}], self.folder)
