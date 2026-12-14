"""Prepare self-contained snapshots off the GTK thread. Blender is only needed for model requests."""
import subprocess
from pathlib import Path

MODEL_SUFFIXES = {".blend", ".glb", ".gltf", ".fbx", ".obj", ".stl", ".ply"}


def prepare_models(items, folder):
    script = Path(__file__).with_name("export_model.py")
    for index, item in enumerate(items):
        source = Path(item["path"])
        if source.is_dir() or source.suffix.lower() not in MODEL_SUFFIXES:
            continue
        target = Path(folder) / f"{index}.glb"
        result = subprocess.run(
            ["blender", "--background", "--factory-startup", "--disable-autoexec", "--python-exit-code", "1",
             "--python", str(script), "--", str(source), str(target)],
            capture_output=True, text=True, errors="replace")
        if result.returncode or not target.is_file():
            raise RuntimeError(f"{source}: Blender export failed\n{result.stdout[-1500:]}\n{result.stderr[-500:]}")
        item["model"] = target
