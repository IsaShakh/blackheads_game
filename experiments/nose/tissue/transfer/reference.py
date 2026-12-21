"""Run in Blender. Read accepted scenes and extract rigid poses, never save a scene."""
from pathlib import Path
import csv
import json
import bpy
import numpy as np
from mathutils import Matrix

source = Path(__file__).resolve().parents[1]
game = source.parents[2] / "Game"
logs = game / "Logs/A22"
logs.mkdir(exist_ok=True, parents=True)
for path in ("tissue.blend", "material/tissue-fabric.blend", "deform/stroke.blend", "flip/flip.blend",
             "plug/plug.blend"):
    bpy.ops.wm.open_mainfile(filepath=str(source/path))
    scene = bpy.context.scene
    assert scene.unit_settings.scale_length < .00101
    if "Tissue" in scene.objects:
        tissue = scene.objects["Tissue"]
        assert len(tissue.data.vertices) == 78466 and "WorkingFace" in tissue.vertex_groups
        print(path, len(tissue.data.vertices), scene.frame_end, list(tissue.data.materials.keys()))

skin = scene.objects["Nose_Game"]
anchors = json.loads((game/"Assets/Blackheads/Face/Anchors.json").read_text())
assert skin["geometry_sha256"] == anchors["meshVersion"]
axes = Matrix(((1,0,0),(0,0,1),(0,1,0)))
for row in csv.DictReader((source/"plug/supports.csv").open()):
    i = int(row["id"])
    obj = scene.objects["Plug."+row["pore"]]
    frames = []
    for frame in range(56, 71):
        scene.frame_set(204*(i-1)+frame)
        active = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
        m = active.matrix_world.copy()
        p = np.array([axes @ (m @ v.co) for v in active.data.vertices])
        assert p.shape == (482,3)
        frames.append(p)
        if frame == 58:
            start = m.to_3x3()
        if frame in (66,70):
            q = (axes @ m.to_3x3() @ start.inverted() @ axes).to_quaternion()
            print(i, frame, "rotation", *(round(x,9) for x in (q.x,q.y,q.z,q.w)))
    ref = np.array(frames)
    support = np.array([float(row[c])*1000 for c in ("x_m","y_m","z_m")])
    pivot = np.linalg.norm(ref[-1]-support,axis=1).argmin()
    assert pivot >= 289 and np.linalg.norm(ref[-1,pivot]-support) < .001
    print(i,"clear root",ref[2,0],"final root",ref[-1,0],"pivot",ref[-1,pivot],"pole",ref[-1,-1])
    np.save(logs/f"reference-{i}.npy",ref)
print("RESULT PASS", anchors["meshVersion"])
