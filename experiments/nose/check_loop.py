"""Compare Unity display vertices with the saved Blender drivers at the same phase."""
from pathlib import Path
import struct

import bpy
import numpy as np
from mathutils.kdtree import KDTree


def frames(path):
    with path.open("rb") as file:
        while header := file.read(12):
            frame, phase, count = struct.unpack("<ifi", header)
            xyz = np.fromfile(file, dtype="<f4", count=count * 3).reshape(count, 3)
            yield frame, phase, xyz[:, [0, 2, 1]] * 1000


def check(scene, name, path):
    control = scene.objects["Pores"]
    graph = bpy.context.evaluated_depsgraph_get()
    indices = None
    worst, visible, hidden = 0., 0, 0
    for frame, phase, actual in frames(path):
        control[name] = phase
        control.update_tag()
        bpy.context.view_layer.update()
        plug = scene.objects["Plug." + name].evaluated_get(graph)
        assert bool(plug.hide_render) == (len(actual) == 0), (name, frame, "visibility")
        if not len(actual):
            hidden += 1
            continue
        visible += 1
        reference = np.array([plug.matrix_world @ v.co for v in plug.data.vertices])
        if indices is None:
            # Account for the imported vertex order once, before any motion.
            assert frame == 0 and phase == 0
            tree = KDTree(len(reference))
            for i, p in enumerate(reference):
                tree.insert(p, i)
            tree.balance()
            indices = [tree.find(p)[1] for p in actual]
            assert len(set(indices)) == len(reference), (name, "missing vertices")
        gap = np.linalg.norm(actual - reference[indices], axis=1).max()
        assert gap < .001, (name, frame, phase, gap, "mm")
        worst = max(worst, gap)
    assert visible >= 8 and hidden >= 4 and phase == 1, (name, "incomplete capture")
    control[name] = 0.
    control.update_tag()
    bpy.context.view_layer.update()
    print(f"PASS: {name} visible {visible}, hidden {hidden}, max vertex error {worst:.8f} mm")


if __name__ == "__main__":
    if not bpy.app.background or not bpy.data.filepath:
        raise RuntimeError("Run in background mode with nose.blend")
    logs = Path(__file__).resolve().parents[2] / "Game/Logs/A12"
    for i, name in enumerate(("Bridge", "Tip", "Wing"), 1):
        check(bpy.context.scene, name, logs / f"plug-{i}.bin")
