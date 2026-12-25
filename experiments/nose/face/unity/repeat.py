"""Blender -b. Read the accepted file, write only the disposable export and fresh report."""
from pathlib import Path
import sys
import json

sys.dont_write_bytecode = True
here = Path(__file__).resolve().parent
game = here.parent / "game"
sys.path.insert(0, str(game))
import export as previous
import numpy as np

work = here.parents[3] / "Game/Logs/A416"
work.mkdir(parents=True, exist_ok=True)
previous.cache = work
a = previous.generate(work / "a")
b = previous.generate(work / "b")
for key in a:
    assert np.array_equal(a[key], b[key]), key
for name in ("Face02.fbx", "Anchors.json"):
    assert previous.digest(work / "a" / name) == previous.digest(work / "b" / name)
fbx = work / "a/Face02.fbx"
assert previous.digest(fbx) == previous.digest(game / "export/Face02.fbx")
result = previous.check(fbx, a)
result.update(fbx=previous.digest(fbx), identical=True)
stream = np.concatenate([a["v"][a["t"]][:, :, [0, 2, 1]] * 0.001,
                         a["n"][:, :, [0, 2, 1]], a["uv"], a["tangent"][:, :, [0, 2, 1]]], axis=2)
stream.astype("<f4").tofile(work / "corners.bin")
np.savez(work / "mesh.npz", **a)
(here / "reports").mkdir(exist_ok=True)
(here / "reports/export.json").write_text(json.dumps(result, indent=2) + "\n")
print(result)

import bpy
bpy.ops.wm.open_mainfile(filepath=str(here.parent / "skin/skin.blend"), load_ui=False)
head = bpy.context.scene.objects["Head"].data

def field(seq, name, dtype="f"):
    values = np.empty((len(seq), 3), dtype)
    seq.foreach_get(name, values.ravel())
    return values

np.savez(work / "Head.npz", v=field(head.vertices, "co"), n=field(head.vertices, "normal"),
         t=field(head.loop_triangles, "vertices", "i"))
