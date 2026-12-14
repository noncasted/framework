"""Run inside Blender: freeze the visible model at the current frame with its materials and textures."""
import sys
from pathlib import Path

import bpy

source, target = sys.argv[sys.argv.index("--") + 1:]
suffix = Path(source).suffix.lower()
if suffix == ".blend":
    bpy.ops.wm.open_mainfile(filepath=source, load_ui=False, use_scripts=False)
else:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    importer = {
        ".gltf": bpy.ops.import_scene.gltf,
        ".glb": bpy.ops.import_scene.gltf,
        ".fbx": bpy.ops.import_scene.fbx,
        ".obj": bpy.ops.wm.obj_import,
        ".stl": bpy.ops.wm.stl_import,
        ".ply": bpy.ops.wm.ply_import,
    }[suffix]
    if "FINISHED" not in importer(filepath=source):
        raise RuntimeError(f"Cannot import {source}")

if "FINISHED" not in bpy.ops.export_scene.gltf(
        filepath=target, export_format="GLB", use_visible=True, use_active_scene=True,
        export_apply=True, export_animations=False, export_current_frame=True):
    raise RuntimeError(f"Cannot export {source}")
