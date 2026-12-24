"""Reopen game.blend, validate its payload, export twice, then read in a blank Blender."""

import hashlib
import json
from pathlib import Path
import shutil
import sys
import bpy
import numpy as np
from mathutils import Matrix

root = Path(__file__).resolve().parent
sys.path[:0] = [str(root), str(root.parents[1])]
sys.dont_write_bytecode = True
from mesh import buffers, cache
from export_face import TO_FBX, write_fbx
from check_export import RESTORE, check_units

out = root / "export"
cache.mkdir(exist_ok=True)
anchors = json.loads((out / "Anchors.json").read_text())
maps = json.loads((root / "reports/maps.json").read_text())


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def validate(o):
    assert o.matrix_world == Matrix.Identity(4) and not o.modifiers and not o.data.shape_keys
    assert o.name == "Head" and o.data.name == "Face02"
    assert o.type == "MESH" and len(o.data.polygons) == 208652 and len(o.data.uv_layers) == 1
    a = buffers(o.data)
    version = hashlib.sha256()
    for key in ("v", "t", "uv", "n"):
        assert np.isfinite(a[key]).all()
        version.update(a[key].tobytes())
    assert o["meshVersion"] == anchors["meshVersion"] == version.hexdigest()
    assert a["sign"].min() == 1 and abs(np.linalg.norm(a["tangent"], axis=2) - 1).max() < 1e-5
    ids = {q["id"] for q in anchors["anchors"]}
    assert len(ids) == len(anchors["anchors"]) == 24 and min(ids) > 0
    assert len(maps) == 13
    for p in anchors["anchors"]:
        i = p["triangle"]
        w = np.array([p["weights"][c] for c in "xyz"])
        assert 0 <= i < len(a["t"]) and w.min() >= 0 and abs(w.sum() - 1) < 1e-7
        pos = w @ a["v"][a["t"][i]]
        assert np.linalg.norm(pos[[0, 2, 1]] * 0.001 - [p["position"][c] for c in "xyz"]) < 1e-7
        assert np.linalg.norm(w @ a["uv"][i] - [p["uv"][c] for c in "xy"]) < 1e-6
        normal = (w @ a["n"][i])[[0, 2, 1]]
        normal /= np.linalg.norm(normal)
        assert np.linalg.norm(normal - [p["normal"][c] for c in "xyz"]) < 1e-6
    assert not [
        im.name
        for im in bpy.data.images
        if im.source == "FILE" and im.users and not Path(bpy.path.abspath(im.filepath)).exists()
    ]
    for name, r in maps.items():
        assert digest(root / "maps" / (name + ".png")) == r["sha256"]
    eligible = (out / "Eligibility.bytes").read_bytes()
    assert len(eligible) == len(a["t"]) * 2
    assert hashlib.sha256(eligible + a["uv"].tobytes()).hexdigest() == anchors["masksVersion"]
    assert (
        hashlib.sha256(json.dumps(anchors["anchors"], sort_keys=True).encode()).hexdigest()
        == anchors["controlPointsVersion"]
    )
    return a


def generate(folder, scene_file=root / "game.blend"):
    bpy.ops.wm.open_mainfile(filepath=str(scene_file), load_ui=False)
    s = bpy.context.scene
    o = s.objects["Head"]
    assert abs(s.unit_settings.scale_length - 0.001) < 1e-9
    a = validate(o)
    folder.mkdir(exist_ok=True)
    stage = bpy.data.scenes.new("Export")
    stage.unit_settings.system = "METRIC"
    stage.unit_settings.scale_length = 1
    bpy.context.window.scene = stage
    m = o.data.copy()
    o.data.name = "Review"
    m.name = "Face02"
    m.materials.clear()
    m.transform(TO_FBX)
    m.update()
    for name, mesh, x in [("ScaleA", None, 0), ("ScaleB", None, 10), ("Face02", m, 0)]:
        obj = bpy.data.objects.new(name, mesh)
        stage.collection.objects.link(obj)
        obj.location = TO_FBX @ __import__("mathutils").Vector((x, 0, 0))
        obj.select_set(True)
    bpy.context.view_layer.update()
    write_fbx(folder / "Face02.fbx")
    (folder / "Anchors.json").write_text(json.dumps(anchors, indent=2) + "\n", newline="\n")
    return a


def check(path, a):
    check_units(path)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    assert "FINISHED" in bpy.ops.wm.fbx_import(filepath=str(path), use_anim=False)
    bpy.context.view_layer.update()
    s = bpy.context.scene
    assert set(s.objects.keys()) == {"ScaleA", "ScaleB", "Face02"}
    marker = s.objects["ScaleB"].matrix_world.translation - s.objects["ScaleA"].matrix_world.translation
    assert abs(marker.length - 0.01) < 0.00001 and marker.x < 0
    o = s.objects["Face02"]
    assert np.max(abs(np.array(o.scale) - 1)) < 1e-6
    m = o.data
    m.transform(RESTORE @ o.matrix_world)
    o.matrix_world = Matrix.Identity(4)
    m.update()
    b = buffers(m)
    assert np.array_equal(a["t"], b["t"]) and np.array_equal(a["sign"], b["sign"])
    pos = np.linalg.norm(a["v"] - b["v"], axis=1).max()
    duv = np.linalg.norm(a["uv"] - b["uv"], axis=2).max()
    n, tan = [(a[k] * b[k]).sum(axis=2).min() for k in ("n", "tangent")]
    print("FBX", pos, duv, n, tan, marker.length, flush=True)
    assert pos < 0.001 and duv < 1e-6 and n > 0.9999 and tan > 0.999
    np.savez(cache / "round.npz", **b)
    return dict(
        vertices=len(b["v"]),
        triangles=len(b["t"]),
        scaleM=marker.length,
        maxMm=float(pos),
        maxUV=float(duv),
        minNormalDot=float(n),
        minTangentDot=float(tan),
    )


if __name__ == "__main__":
    folders = [cache / "first", cache / "next"]
    first, second = map(generate, folders)
    for k in first:
        assert np.array_equal(first[k], second[k]), (k, np.max(abs(first[k] - second[k])))
    for name in ("Face02.fbx", "Anchors.json"):
        assert digest(folders[0] / name) == digest(folders[1] / name)
    path = folders[0] / "Face02.fbx"
    result = check(path, first)
    np.savez(cache / "mesh.npz", **first)
    result.update(
        fbx=digest(path),
        bytes=path.stat().st_size,
        anchors=digest(folders[0] / "Anchors.json"),
        exact=["indices", "tangentSign", "repeated FBX", "repeated JSON", "reopened buffers"],
    )
    shutil.copyfile(path, out / path.name)
    (root / "reports/export.json").write_text(json.dumps(result, indent=2) + "\n")
    print("RESULT PASS", result)
