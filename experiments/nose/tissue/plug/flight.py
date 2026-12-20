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
DETACH, JOIN, TOUCH, REST = 56, 59, 67, 71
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
        if row and row["released"] == "0" and not cancelled:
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


# In the pore tangent plane, choose a visible patch beyond the annulus and
# the direction in which the dark cap tips. Height and pitch come from the mesh.
PATCH = {"Bridge": (-2.68, 3.87, 130), "Tip": (-3.09, 3.86, 110),
         "Wing": (-3.24, 3.9, 70)}


def landing(anchor, surface, points, centre):
    x, y, heading = PATCH[anchor.name]
    m = anchor.matrix_world
    axis = m.to_3x3() @ Z
    sweep = Vector((cos(radians(heading)), sin(radians(heading)), 0))
    # Make the long axis nearly tangential, then rock about a transverse axis
    # until both the taper and the body are supported by the actual triangles.
    flat = (points[-1]-points[0]).rotation_difference(sweep)
    roll = Z.cross(sweep)

    def pose(pitch):
        q = Quaternion(roll, pitch) @ flat
        offsets = [q @ (p-centre) for p in points]
        heights = []
        for off in offsets:
            p = m @ (Vector((x, y, 0))+off)
            _, _, _, distance = surface.ray_cast(p+8*axis, -axis, 16)
            heights.append(8-distance)
        # Mesh order from pores.plug_mesh: root, 15 rings of 32, tip.
        first = max(heights[:129])
        second = max(heights[193:])
        return q, max(heights), first-second

    lo, hi = -1.05, 1.05
    for _ in range(22):
        mid = (lo+hi)/2
        if pose(mid)[2] > 0:
            lo = mid
        else:
            hi = mid
    rotation, height, balance = pose(mid)
    assert abs(balance) < 1e-5
    # Reserve 0.15 micrometres for rounding of keys and mesh coordinates.
    center = Vector((x, y, height+.00015))
    # A small tilt brings the heavy end down first. The last few degrees
    # turn about the contact, so there is no horizontal settling slide.
    initial = Quaternion(roll, mid+radians(6)) @ flat
    # Pick the bearing vertex on the thick end, including triangle slope.
    def gap(i):
        p = m @ (center+rotation @ (points[i]-centre))
        return surface.find_nearest(p)[3]
    pivot = min(range(193, len(points)), key=gap)
    touch = center+rotation @ (points[pivot]-centre)
    assert gap(pivot) < .0002 and min(map(gap, range(129))) < .0002
    return rotation, center, initial, pivot, touch


def animate(obj, surface, offset, phases):
    anchor = obj.parent
    for field in ("hide_render", "hide_viewport"):
        obj.driver_remove(field)
        setattr(obj, field, False)
    keys = obj.data.shape_keys
    phase = phases[JOIN][0]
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
    centre = sum(points, Vector())/len(points)
    final, target, impact, pivot, contact = landing(anchor, surface, points, centre)
    obj.rotation_mode = "QUATERNION"
    # Derivative in mm/frame of the two translations still active at the splice.
    def speed(name, a, b):
        u = (phase-a)/(b-a)
        delta = keys.key_blocks[name].data[0].co-keys.key_blocks["Basis"].data[0].co
        return delta*(6*u*(1-u)*.5/(FPS*(b-a)))
    velocity = speed("Release", .76, .82)+speed("ClearLip", .735, .785)
    arm = points[pivot]-centre
    end = contact-impact @ arm
    print(anchor.name, "join", centre, velocity, "touch", end, "rest", target, "pivot", pivot)
    for step in range(4*(REST-JOIN)+1):
        f = JOIN+step/4
        if f < TOUCH:
            u = (f-JOIN)/(TOUCH-JOIN)
            # Quadratic arc with the original velocity at lift-off. Slow the
            # tangential component at impact as the plug rolls onto its side.
            tangent = velocity*(TOUCH-JOIN)
            c = centre+tangent*u+(end-centre-tangent)*u*u
            # The first contact absorbs the remaining normal impulse.
            c.z -= (tangent.z-2*(end.z-centre.z))*.70*u**12*(1-u)
            for i in (0, 1):
                c[i] += (2*(end[i]-centre[i])-tangent[i]) * u*u*(1-u)
            q = Quaternion().slerp(impact, u*u*(2-u))
        else:
            u = (f-TOUCH)/(REST-TOUCH)
            q = impact.slerp(final, 1-(1-u)**3)
            c = contact-q @ arm
        obj.rotation_quaternion = q
        obj.location = c-q @ centre
        for field in ("location", "rotation_quaternion"):
            obj.keyframe_insert(field, frame=offset+f)
    return anchor.matrix_world @ target
