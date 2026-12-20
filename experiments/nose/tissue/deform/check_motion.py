"""Blender -b. Check the stored animation, including triangle interiors."""
import argparse
from math import atan2, cos, radians
from pathlib import Path
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path[:0] = [str(HERE), str(HERE.parent)]
from motion import FPS, LAST, PAD, RADIUS, RELEASE, START, STOP, STROKE, TOUCH
from check import check_surface


def require(ok, message):
    if not ok:
        raise ValueError(f"Frame {bpy.context.scene.frame_current}: {message}")


def members(obj, name):
    group = obj.vertex_groups[name].index
    return np.array([v.index for v in obj.data.vertices
                     if any(g.group == group and g.weight > 0 for g in v.groups)])


def inspect(scene):
    require((scene.frame_start, scene.frame_end, scene.render.fps) == (1, LAST, FPS),
            "Unexpected timeline")
    require(abs(scene.unit_settings.scale_length - 0.001) < 1e-9, "Expected mm")
    obj = scene.objects["Tissue"]
    cap = scene.objects["Cap"]
    require(obj.active_material.name == "Cotton" and cap["radius_mm"] == RADIUS,
            "Unexpected material or radius")
    cameras = []
    for name, angle in (("Oblique", 60), ("Profile", 90)):
        camera = scene.objects[name]
        direction = camera.matrix_world.to_3x3() @ Vector((0, 0, 1))
        require(camera.data.type == "ORTHO" and abs(direction.z - cos(radians(angle))) < 1e-6,
                "Wrong camera type or angle")
        bounds = np.array([v[:] for v in camera.data.view_frame(scene=scene)])[:, :2]
        cameras.append((camera, bounds.min(axis=0), bounds.max(axis=0)))

    centre, = members(obj, "Contact")
    rest = np.empty((len(obj.data.vertices), 3), np.float32)
    obj.data.attributes["RestMM"].data.foreach_get("vector", rest.ravel())
    xyz = np.empty_like(rest)
    working = members(obj, "WorkingFace")
    pad = working[np.hypot(rest[working, 0], rest[working, 2]) <= PAD]
    require(centre in pad and len(pad) > 100, "Missing contact patch")
    cap_tree = BVHTree.FromObject(cap, bpy.context.evaluated_depsgraph_get())

    def cap_gap(radial):
        normal = radial.normalized()
        hit = cap_tree.ray_cast(radial + normal*0.1, -normal)
        require(hit[0] is not None, "Missed test cap")
        return abs(hit[3]-0.1)

    minimum, max_centre, max_pad, step, accel = float("inf"), 0., 0., 0., 0.
    previous = velocity = None
    arc = []
    lift = []
    for frame in range(1, LAST+1):
        scene.frame_set(frame)
        graph = bpy.context.evaluated_depsgraph_get()
        tissue = obj.evaluated_get(graph)
        mesh = tissue.data
        matrix = tissue.matrix_world
        require(np.allclose(matrix.to_scale(), 1.), "Expected rigid transform")
        mesh.vertices.foreach_get("co", xyz.ravel())
        require(np.isfinite(xyz).all(), "Nonfinite position")
        for camera, lower, upper in cameras:
            view = np.array(camera.matrix_world.inverted() @ matrix, dtype=np.float32)
            image = xyz @ view[:2, :3].T + view[:2, 3]
            require(np.all(image > lower) and np.all(image < upper), f"Clipping in {camera.name}")
        if frame in (1, LAST):
            require(np.allclose(xyz, rest, atol=1e-6), "Residual deformation")
        check_surface(mesh)

        # The cap is inscribed in the sphere. The closest point on any triangle
        # bounds penetration even if every vertex clears the support.
        origin = matrix.inverted() @ cap.matrix_world.translation
        tree = BVHTree.FromObject(obj, graph)
        clearance = tree.find_nearest(origin)[3] - RADIUS
        minimum = min(minimum, clearance)
        require(clearance >= -1e-5, f"Penetration {-clearance} mm")
        point = matrix @ mesh.vertices[centre].co
        require((point-scene.objects["Contact"].matrix_world.translation).length < 1e-5,
                "Contact marker drift")
        radial = point - cap.matrix_world.translation
        lift.append(radial.length-RADIUS)
        if TOUCH <= frame <= RELEASE:
            require(abs(radial.length-RADIUS) < 1e-5, "Contact lost")
            max_centre = max(max_centre, cap_gap(radial))
        if START <= frame <= STOP:
            arc.append(RADIUS * atan2(radial.x, radial.z))
            for index in pad:
                v = matrix @ mesh.vertices[index].co - cap.matrix_world.translation
                max_pad = max(max_pad, cap_gap(v))

        if previous is not None:
            delta = xyz - previous
            step = max(step, float(np.linalg.norm(delta, axis=1).max()))
            if velocity is not None:
                accel = max(accel, float(np.linalg.norm(delta-velocity, axis=1).max()))
            velocity = delta
        previous = xyz.copy()

    print(f"{LAST} frames with shell checks, minimum clearance {minimum:.7f} mm")
    print(f"Centre to cap {max_centre:.7f} mm, patch ({len(pad)} vertices) to cap {max_pad:.7f} mm")
    print(f"Arc {arc[-1]-arc[0]:.6f} mm, max deformation step {step:.5f} mm, "
          f"max second difference {accel:.5f} mm")
    require(max_centre < 0.0002 and max_pad < 0.004, "Excessive central gap")
    require(abs(arc[-1]-arc[0]-STROKE) < 1e-4 and min(np.diff(arc)) >= 0
            and max(np.diff(arc)) < 1, "Wrong stroke length, reversal or jump")
    require(max(np.diff(lift[:TOUCH])) < 0 and min(np.diff(lift[RELEASE-1:])) > 0
            and max(abs(np.diff(lift))) < 0.8 and min(lift[0], lift[-1]) > 4,
            "Interrupted approach or release")
    require(step < 1.1 and accel < 0.3, "Deformation jump")
    print("PASS")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--folder", type=Path, default=HERE)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background:
        parser.error("Use Blender -b")
    if "FINISHED" not in bpy.ops.wm.open_mainfile(filepath=str(args.folder.resolve() / "stroke.blend")):
        raise RuntimeError("Cannot load stroke.blend")
    inspect(bpy.context.scene)
