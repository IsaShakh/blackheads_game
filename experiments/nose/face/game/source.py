"""Blender, read-only inventory and immutable sampling reference."""

from pathlib import Path
import bpy
import hashlib
import json
import numpy as np

ROOT = Path(__file__).resolve().parent
cache = ROOT / "cache"
cache.mkdir(exist_ok=True)
report = {}
assert bpy.app.background and bpy.app.version == (5, 2, 6)


def read(seq, key, width, dtype="f"):
    a = np.empty((len(seq), width), dtype)
    seq.foreach_get(key, a.ravel())
    return a


def arrays(m):
    return dict(
        v=read(m.vertices, "co", 3),
        n=read(m.vertices, "normal", 3),
        t=read(m.loop_triangles, "vertices", 3, "i"),
    )


for file in ["../../nose", "../head/head", "../head/portrait", "../skin/skin"]:
    path = (ROOT / (file + ".blend")).resolve()
    bpy.ops.wm.open_mainfile(filepath=str(path), load_ui=False)
    s = bpy.context.scene
    info = report[path.stem] = dict(unit=s.unit_settings.scale_length, meshes={}, curves=0)
    for o in s.objects:
        if o.type == "CURVES":
            info["curves"] += len(o.data.curves)
        if o.type != "MESH":
            continue
        m = o.data
        info["meshes"][o.name] = [len(m.vertices), len(m.polygons)]
        if o.name not in ("Head", "Nose", "Nose_Game") and not file.endswith("skin"):
            continue
        print(o.name, o.matrix_world, [a.name for a in m.color_attributes], flush=True)
        a = arrays(m)
        if o.name == "Head":
            info["sha"] = hashlib.sha256(a["v"].tobytes() + a["t"].tobytes()).hexdigest()
            if file.endswith("skin"):
                for layer in m.color_attributes:
                    a[layer.name] = read(layer.data, "color", 4)
                info["fields"] = list(a)
                info["sources"] = [p.name for p in o.active_material.node_tree.nodes["Skin"].outputs]
        if file.endswith(("skin", "nose")):
            np.savez(cache / (o.name + ".npz"), **a)
assert len({r["sha"] for r in report.values() if "sha" in r}) == 1
(ROOT / "reports").mkdir(exist_ok=True)
(ROOT / "reports/source.json").write_text(json.dumps(report, indent=2) + "\n")
print(report, flush=True)
