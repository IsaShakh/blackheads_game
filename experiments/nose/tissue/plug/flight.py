"""One uninterrupted take per pore. Head space is in Blender millimetres."""
import csv
from math import cos, pi, radians, sin, sqrt
from pathlib import Path

import bpy
from mathutils import Quaternion, Vector
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
NOSE = HERE.parents[1]
GAME = NOSE.parents[1] / "Game" / "Assets" / "Blackheads"
NAMES = ("Bridge", "Tip", "Wing")
FPS, TAKE = 60, 204
DETACH, JOIN, TOUCH, REST = 56, 58, 66, 70
LIFT = DETACH+1
WIDTH, HEIGHT = 620, 720
Z = Vector((0, 0, 1))


def ease(a, b, x):
    u = min(1., max(0., (x-a)/(b-a)))
    return u*u*(3-2*u)


def hold(cancel=None, fps=FPS):
    """Replay the recorded input, including the first Advance on the detach step."""
    with (GAME / "Tests/EditMode/Session/TipHold.csv").open() as src:
        rows = list(csv.DictReader(src))[FPS//fps-1::FPS//fps]
    dt = 1/fps
    load = travel = effort = pressure = 0.
    event = None
    scale = 1.
    yield 0., 0., False
    for frame in range(1, TAKE*fps//FPS):
        row = rows[frame-1] if frame <= len(rows) else None
        cancelled = cancel and frame*FPS >= cancel*fps
        # Lift the tool on the first step AFTER the one-shot detach event.
        # Let the skin rebound with LoopView's normal 0.16 s release.
        if row and row["released"] == "0" and not cancelled and event is None:
            align, force = float(row["alignment"]), float(row["pressure"])
            effort += align*force*dt
            pressure = min(force, pressure+dt/.43)
            if not travel:
                load = min(pressure*align, load+dt/.4)
            travel = min(1., max(0., (effort-.23)/.5))
            progress = travel*(.7+.3*travel)
            scale = 1-.6*(1-progress)*align
            if travel == 1 and event is None:
                event = frame
        else:
            pressure = 0. if cancelled else max(0., pressure-dt/.16)
            if not travel:
                load = max(0., load-dt/.16)
        phase = .32*sqrt(load)
        if travel:
            phase += (.74-phase)*progress
        if event:
            elapsed = (frame-event+1)*dt
            phase = min(.85, .74+.5*elapsed)+.15*min(1., max(0., (elapsed-.68)/1.6))
        yield phase, pressure*scale, event == frame


def action_curves():
    for action in bpy.data.actions:
        for layer in action.layers:
            for strip in layer.strips:
                for bag in strip.channelbags:
                    yield from bag.fcurves


def base_surface(mesh):
    return BVHTree.FromPolygons([v.co for v in mesh.vertices],
                               [p.vertices[:] for p in mesh.polygons], all_triangles=True)


def rim(scene, anchor, surface, steel):
    """LoopRim.Fit, with 96 sections on the nose and the same 0.135 mm wire."""
    mesh = scene.objects["Nose_Game"].data
    axis = anchor.matrix_world.to_3x3() @ Z
    handle = anchor.matrix_world.to_3x3() @ Vector((.46, -1, 0)).normalized()
    across = axis.cross(handle)
    vertices, pressed, faces = [], [], []

    def section(center, side, up, r, normal):
        for j in range(16):
            t = j*pi/8
            p = center + r*(cos(t)*side+sin(t)*up)
            vertices.append(p)
            pressed.append(p-.32*normal)

    for i in range(96):
        a = i*pi/48
        radial = cos(a)*handle+sin(a)*across
        p, _, index, _ = surface.ray_cast(anchor.location+2.12*radial+3*axis, -axis, 6)
        vs = [mesh.vertices[k] for k in mesh.polygons[index].vertices]
        n = bpy_normal(p, vs)
        assert n.dot(axis) >= .7
        side = (radial-radial.dot(n)*n).normalized()
        section(p+.135*n, side, n, .135, n)
        if i == 0:
            foot, normal = p+.135*n, n
    stem = ((handle-handle.dot(normal)*normal).normalized()+.6*normal).normalized()
    outward = across.cross(stem).normalized()
    for distance, radius in [(0, .13), (.52, .18), (1.4, .25), (1.55, .31),
                             (3.2, .4), (3.35, .55), (48, .55)]:
        section(foot+distance*stem, across, outward, radius, normal)
    for i in range(102):
        k = 0 if i == 95 else i+1
        for j in range(16):
            b = (j+1)%16
            faces.append((16*i+j, 16*k+j, 16*k+b, 16*i+b))
    faces.extend([tuple(range(96*16, 97*16)), tuple(reversed(range(102*16, 103*16)))])
    data = bpy.data.meshes.new("Rim."+anchor.name)
    data.from_pydata(vertices, [], faces)
    data.update()
    data.shade_smooth()
    data.materials.append(steel)
    obj = bpy.data.objects.new(data.name, data)
    scene.collection.objects.link(obj)
    obj.shape_key_add(name="Basis")
    key = obj.shape_key_add(name="Pressure", from_mix=False)
    for v, p in zip(key.data, pressed):
        v.co = p
    return obj, key


def bpy_normal(point, vertices):
    from mathutils.geometry import barycentric_transform
    return barycentric_transform(point, *(v.co for v in vertices),
                                 *(v.normal for v in vertices)).normalized()


# Tangent heading, roll (degrees) and offset of the narrow pole (mm).
# The pole covers part of the opening. The next rings bear on the lip.
LIP = {"Bridge": (150, 0, .150), "Tip": (120, 0, .193), "Wing": (132, 25, .230)}


def landing(anchor, surface, points):
    heading, roll, distance = LIP[anchor.name]
    m = anchor.matrix_world
    axis = m.to_3x3() @ Z
    sweep = Vector((cos(radians(heading)), sin(radians(heading)), 0))
    tilt = Z.cross(sweep)
    flat = Quaternion(sweep, radians(roll)) @ (points[-1]-points[0]).rotation_difference(sweep)
    root = distance*sweep

    def pose(pitch):
        q = Quaternion(tilt, pitch) @ flat
        heights = []
        for v in points:
            pos = m @ (root+q @ (v-points[0]))
            _, _, _, depth = surface.ray_cast(pos+6*axis, -axis, 12)
            heights.append(6-depth)
        # Mesh order from pores.plug_mesh: root, 15 rings of 32, tip.
        return q, max(heights), max(heights[:129])-max(heights[193:])

    low, high = -.95, .95
    for _ in range(22):
        pitch = (low+high)*.5
        final, height, balance = pose(pitch)
        if balance > 0:
            low = pitch
        else:
            high = pitch
    assert abs(balance) < 1e-5
    root.z = height+.00055

    def gap(i):
        p = m @ (root+final @ (points[i]-points[0]))
        return surface.find_nearest(p)[3]

    # Keep the heavy end planted through the last few degrees of settling.
    pivot = min(range(289, len(points)), key=gap)
    assert gap(pivot) < .0006 and min(map(gap, range(129))) < .0006
    impact = Quaternion(tilt, pitch+radians(4)) @ flat
    return final, root, impact, points[pivot]-points[0]


def animate(obj, surface, offset, phases):
    anchor = obj.parent
    for field in ("hide_render", "hide_viewport"):
        obj.driver_remove(field)
        setattr(obj, field, False)
    keys = obj.data.shape_keys
    for name in ("Release", "ClearLip"):
        data = keys.key_blocks[name]
        data.driver_remove("value")
        lo, hi = (.76, .82) if name == "Release" else (.735, .785)
        for f in range(DETACH-1, JOIN+1):
            data.value = ease(lo, hi, phases[f][0])
            data.keyframe_insert("value", frame=offset+f)
    bpy.context.scene.frame_set(offset+JOIN)
    dg = bpy.context.evaluated_depsgraph_get()
    points = [v.co.copy() for v in obj.evaluated_get(dg).data.vertices]
    final, root, impact, arm = landing(anchor, surface, points)
    obj.rotation_mode = "QUATERNION"
    # Stop the previous lateral ejection. The tip pivots close to the pore,
    # retaining just the residual lift of the root as it clears the rim.
    contact = root+final @ arm
    start = points[0]
    end = contact-impact @ arm
    print(anchor.name, "start", start, "contact", contact, "root", root)
    for step in range(4*(REST-JOIN)+1):
        f = JOIN+step/4
        if f < TOUCH:
            u = (f-JOIN)/(TOUCH-JOIN)
            q = Quaternion().slerp(impact, ease(0, 1, u))
            p = start.lerp(end, 1-(1-u)**3)
            p.z = start.z+(end.z-start.z)*ease(0, 1, u)+.70*u*(1-u)**5
        else:
            u = (f-TOUCH)/(REST-TOUCH)
            q = impact.slerp(final, 1-(1-u)**3)
            p = contact-q @ arm
        obj.rotation_quaternion = q
        obj.location = p-q @ start
        for field in ("location", "rotation_quaternion"):
            obj.keyframe_insert(field, frame=offset+f)
    return anchor.matrix_world @ ((root+contact)*.5)
