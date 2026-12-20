"""Blender 5.2. Press, wipe along a convex cap, peel away. All lengths are mm."""
import argparse
from math import pi, radians
from pathlib import Path
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parent / "material" / "tissue-fabric.blend"
RADIUS = 24.
STROKE = 12.
PAD = 4.5
FPS = 24
LAST = 73
TOUCH, START, STOP, RELEASE = 12, 24, 48, 55


def smooth(t):
    t = np.clip(t, 0., 1.)
    return t**3 * (10 + t*(-15 + 6*t))


def pose(frame):
    def ramp(a, b):
        return smooth((frame-a)/(b-a))

    lift = 4.5 * (1-ramp(1, TOUCH) + ramp(RELEASE, LAST))
    pressure = ramp(TOUCH, START) * (1-ramp(STOP, 64))
    progress = ramp(START, STOP)
    # Deflection due to sliding peaks with speed. The trailing edge releases first.
    drag = 16*progress**2*(1-progress)**2
    peel = ramp(STOP, 58) * (1-ramp(58, LAST))
    angle = STROKE/RADIUS * (progress-0.5)
    return angle, lift, pressure, drag, peel


def shapes(obj):
    """Project the first layer onto the cap. Move each stack together to preserve gaps."""
    mesh = obj.data
    xyz = np.empty((len(mesh.vertices), 3), np.float32)
    mesh.vertices.foreach_get("co", xyz.ravel())
    x, y, z = xyz.astype(float).T
    r = np.hypot(x, z)
    w = 1 - smooth((r-PAD)/5)
    # In the source mesh -Y faces the skin. Find the fabric surface at each (X,Z).
    tree = BVHTree.FromPolygons(xyz.tolist(), [p.vertices[:] for p in mesh.polygons])
    height = np.zeros_like(y)
    for i in np.flatnonzero(w > 0):
        point, _, _, _ = tree.ray_cast((x[i], -1, z[i]), (0, 1, 0))
        if point is None:
            raise ValueError(f"No working face under vertex {i}")
        height[i] = point.y

    # Map arc length to angle. A 3 micron allowance covers the chord error of
    # the quads. Keep the centre vertex exactly tangent at the local origin.
    theta = r/RADIUS
    scale = np.sinc(theta/np.pi)
    drop = np.maximum(0., RADIUS*(1-np.cos(theta)) - 0.003)
    depth = np.maximum(0., y - w*height) * (1 - 0.17*w)
    # Ease off towards the corners so the cut ends remain free.
    depth += 0.95 * smooth((r-7)/9)
    pressed = np.column_stack((x*scale, depth-drop, z*scale))
    free = smooth((r-5)/6)
    drag = np.zeros_like(pressed)
    drag[:, 0] = 0.35 * free
    drag[:, 1] = free * (0.20 + 1.35*smooth((x-2)/11)) * (1 + 0.15*np.sin(z*0.65))
    peel = np.zeros_like(pressed)
    peel[:, 1] = 2.5 * smooth((-x-1)/12) * (0.9 + 0.1*np.cos(z*0.6))

    obj.shape_key_add(name="Basis", from_mix=False)
    for name, points in (("Press", pressed), ("Drag", xyz+drag), ("Peel", xyz+peel)):
        key = obj.shape_key_add(name=name, from_mix=False)
        key.data.foreach_set("co", points.astype(np.float32).ravel())


def animate(scene, obj):
    axis = bpy.data.objects.new("Stroke", None)
    scene.collection.objects.link(axis)
    axis.location = (0, 0, -RADIUS)
    obj.parent = axis
    obj.rotation_euler.x = pi/2
    keys = obj.data.shape_keys.key_blocks
    for frame in range(1, LAST+1):
        angle, lift, *weights = pose(frame)
        axis.rotation_euler.y = angle
        axis.keyframe_insert("rotation_euler", index=1, frame=frame)
        obj.location.z = RADIUS + lift
        obj.keyframe_insert("location", index=2, frame=frame)
        for name, value in zip(("Press", "Drag", "Peel"), weights):
            key = keys[name]
            key.value = value
            key.keyframe_insert("value", frame=frame)
    scene.frame_start, scene.frame_end = 1, LAST
    scene.render.fps = FPS
    for frame, title in ((1, "Approach"), (TOUCH, "Touch"), (START, "Press"),
                         (36, "Wipe"), (STOP, "Peel"), (RELEASE, "Lift"), (LAST, "Free")):
        scene.timeline_markers.new(title, frame=frame)
    scene.frame_set(36)


def support(scene):
    """Latitude about Y. Increase sampling at the equator under the stroke."""
    # The central band is sampled at 0.25 degrees. The poles stay out of frame.
    angle = np.deg2rad(np.linspace(-100, 100, 801))
    side = np.r_[np.linspace(0, 18, 73), np.linspace(19, 89, 71)]
    lat = np.deg2rad(np.r_[-side[:0:-1], side])[:, None]
    x = RADIUS*np.cos(lat)*np.sin(angle)
    y = np.broadcast_to(RADIUS*np.sin(lat), x.shape)
    z = RADIUS*np.cos(lat)*np.cos(angle)
    coords = np.stack((x, y, z), axis=-1).reshape(-1, 3)
    cols = len(angle)
    a = np.arange(len(coords)).reshape(x.shape)[:-1, :-1].ravel()
    quads = np.stack((a, a+1, a+1+cols, a+cols), axis=1)
    mesh = bpy.data.meshes.new("Cap")
    mesh.from_pydata(coords.tolist(), [], quads.tolist())
    mesh.shade_smooth()
    mesh.update()
    cap = bpy.data.objects.new(mesh.name, mesh)
    scene.collection.objects.link(cap)
    cap.location.z = -RADIUS
    cap["radius_mm"] = RADIUS
    clay = bpy.data.materials.new("Peach clay")
    shader = clay.node_tree.nodes["Principled BSDF"]
    shader.inputs["Base Color"].default_value = (0.62, 0.255, 0.155, 1)
    shader.inputs["Roughness"].default_value = 0.59
    mesh.materials.append(clay)


def studio(scene):
    scene.timeline_markers.clear()
    # Discard only the studio in the in-memory copy, keeping Tissue and its marker.
    for obj in list(bpy.data.collections["Studio"].objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.orphans_purge(do_recursive=True)
    rig = bpy.data.collections["Studio"]
    target = Vector((0.5, 0, 3.5))

    def place(data, location):
        obj = bpy.data.objects.new(data.name, data)
        rig.objects.link(obj)
        obj.location = location
        obj.rotation_euler = (target - obj.location).to_track_quat("-Z", "Y").to_euler()
        obj.hide_set(True)
        return obj

    for name, pos, energy, size in (
        ("Key", (-38, -33, 42), 77000, 32),
        ("Fill", (42, -25, 16), 16100, 46),
        ("Rim", (12, 28, 37), 48500, 32),
    ):
        light = bpy.data.lights.new(name, "AREA")
        light.shape = "DISK"
        light.size, light.energy = size, energy
        place(light, pos)

    for name, angle in (("Profile", 90), ("Oblique", 60)):
        camera = bpy.data.cameras.new(name)
        camera.type = "ORTHO"
        camera.ortho_scale = 53
        camera.clip_start = 0.1
        a = radians(angle)
        centre = place(camera, target + Vector((0, -np.sin(a), np.cos(a))) * 95)
        if name == "Oblique":
            scene.camera = centre
    scene.render.resolution_x, scene.render.resolution_y = 900, 540
    scene.render.filepath = "//views/"
    for area in bpy.context.screen.areas:
        if area.type == "VIEW_3D":
            area.spaces.active.region_3d.view_location = target
            area.spaces.active.region_3d.view_perspective = "CAMERA"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=HERE)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background:
        parser.error("Use Blender -b")
    if "FINISHED" not in bpy.ops.wm.open_mainfile(filepath=str(SOURCE)):
        raise RuntimeError("Cannot load the accepted fabric")
    scene = bpy.context.scene
    tissue = scene.objects["Tissue"]
    studio(scene)
    shapes(tissue)
    animate(scene, tissue)
    support(scene)
    folder = args.output.resolve()
    folder.mkdir(parents=True, exist_ok=True)
    result = bpy.ops.wm.save_as_mainfile(filepath=str(folder / "stroke.blend"),
                                         compress=True, relative_remap=False)
    if "FINISHED" not in result:
        raise RuntimeError("Cannot save the contact study")
    print("RESULT", folder / "stroke.blend")


if __name__ == "__main__":
    main()
