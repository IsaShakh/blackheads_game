"""Export the approved, undeformed nose, without saving any Blender changes."""
import argparse
from datetime import datetime
import hashlib
import json
from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
from unittest.mock import patch

import bpy
from mathutils import Matrix, Vector

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from check_scene import TARGETS, check_anchors
from check_skin import sample

FACE = HERE.parents[1] / "Game/Assets/Blackheads/Face"
MAPS = ("Albedo", "Normal", "Surface", "Zones", "MicroHeight")
MM = .001
# FBX is right-handed. Unity flips X when reading it, leaving (X, Z, Y).
TO_FBX = Matrix(((-MM, 0, 0, 0), (0, 0, MM, 0), (0, MM, 0, 0), (0, 0, 0, 1)))


def xyz(v):
    return dict(zip("xyz", v))


def manifest(scene, skin):
    anchors = []
    for name in TARGETS:
        obj = scene.objects[name]
        p = obj.matrix_world.translation
        n = obj.matrix_world.to_3x3().col[2].normalized()
        _, uv = sample(skin, (p.x, -50, p.z), (0, 1, 0))
        anchors.append(dict(name=name, id=obj["pore_id"], position=xyz((p.x*MM, p.z*MM, p.y*MM)),
                            normal=xyz((n.x, n.z, n.y)), uv=dict(x=uv.x, y=uv.y)))
    return dict(mesh="Nose_Game", meshVersion=skin["geometry_sha256"], units="m",
                space="head-local", right="+X", up="+Y", outward="-Z",
                sourceAxes="Blender mm (X, Y, Z) -> Unity m (X, Z, Y) / 1000",
                anchors=anchors)


def write_fbx(path):
    # Blender 5.2 writes the absolute .blend path, time and process-randomized
    # hash(key) IDs. Keep overrides local to this one background export.
    from io_scene_fbx import export_fbx_bin, fbx_utils

    def stable_hash(key):
        return int.from_bytes(hashlib.sha256(repr(key).encode()).digest()[:8], "little") >> 1

    write_header = export_fbx_bin.fbx_header_elements

    def header(root, scene_data):
        info = SimpleNamespace(app=bpy.app, data=SimpleNamespace(filepath="nose.blend"))
        with patch.object(export_fbx_bin, "bpy", info):
            write_header(root, scene_data, time=datetime(1970, 1, 1))

    with patch.object(fbx_utils, "hash", stable_hash, create=True), \
            patch.object(export_fbx_bin, "fbx_header_elements", header):
        result = bpy.ops.export_scene.fbx(
            filepath=str(path), use_selection=True, object_types={"MESH", "EMPTY"},
            axis_forward="-Z", axis_up="Y", use_space_transform=False,
            global_scale=1., apply_unit_scale=True, apply_scale_options="FBX_SCALE_ALL",
            use_mesh_modifiers=False, bake_anim=False, colors_type="LINEAR",
            path_mode="STRIP", embed_textures=False, use_custom_props=False)
    if "FINISHED" not in result:
        raise RuntimeError("FBX export failed")


def export_face(folder):
    if not bpy.app.background or not bpy.data.filepath:
        raise RuntimeError("Run in background with nose.blend")
    source = bpy.context.scene
    skin = source.objects["Nose_Game"]
    controls = source.objects["Pores"]
    if any(controls[name] != 0 for name in TARGETS):
        raise ValueError("Expected Bridge, Tip and Wing at rest")
    check_anchors(source, skin, controls)
    data = manifest(source, skin)
    maps = Path(bpy.data.filepath).parent / "Maps"
    files = {f"Maps/{name}.png": (maps / f"{name}.png").read_bytes() for name in MAPS}
    files["Anchors.json"] = (json.dumps(data, indent=2, allow_nan=False) + "\n").encode()

    # Build a separate, metre-based scene from original datablocks. Never sample
    # a subdivision modifier, a driver or an intermediate cavity in the FBX.
    stage = bpy.data.scenes.new("Export")
    stage.unit_settings.system = "METRIC"
    stage.unit_settings.scale_length = 1.
    bpy.context.window.scene = stage

    def add(name, mesh=None):
        obj = bpy.data.objects.new(name, mesh)
        stage.collection.objects.link(obj)
        obj.select_set(True)
        return obj

    for obj in [skin, *(source.objects["Plug." + name] for name in TARGETS)]:
        name = obj.name.replace(".", "_")
        obj.name = "Source." + obj.name
        obj.data.name = "Source." + obj.data.name
        mesh = obj.data.copy()
        mesh.name = name
        mesh.materials.clear()
        part = add(name, mesh)
        part.shape_key_clear()
        mesh.transform(TO_FBX @ obj.matrix_world)
        mesh.update()
    markers = {"ScaleA": Vector((0, 0, 0)), "ScaleB": Vector((10, 0, 0))}
    for name in TARGETS:
        anchor = source.objects[name]
        markers[name] = anchor.matrix_world.translation.copy()
        anchor.name = "Source." + name
    for name, pos in markers.items():
        add(name).location = TO_FBX @ pos
    bpy.context.view_layer.update()
    with tempfile.TemporaryDirectory() as temp:
        path = Path(temp) / "Nose.fbx"
        write_fbx(path)
        files[path.name] = path.read_bytes()
    # Leave existing .meta GUIDs and unchanged assets alone.
    (folder / "Maps").mkdir(parents=True, exist_ok=True)
    for name, contents in files.items():
        target = folder / name
        if not target.is_file() or target.read_bytes() != contents:
            target.write_bytes(contents)
    print("PASS: exported", folder, "FBX SHA256", hashlib.sha256(files["Nose.fbx"]).hexdigest())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--face", type=Path, default=FACE)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    export_face(args.face.resolve())
