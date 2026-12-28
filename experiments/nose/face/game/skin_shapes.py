"""Face02, F3. Run from the repository root with Blender 5.2:
blender -b --factory-startup --python-exit-code 1 -P experiments/nose/face/game/skin_shapes.py

Author in the game's Blender millimetres. Export metres in the local
(Right, Down, Normal) frame at a rest anchor, never world positions or load.
See docs/technical/imperfections/* §7 and Session's K4/K5 control profiles.
"""

import hashlib
import json
from math import asin, cos, dist, hypot, pi, sin, sqrt, tau
from pathlib import Path
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

root = Path(__file__).resolve().parent
variant = root.parents[3] / "Game/Assets/Blackheads/Face/Variant02"
sys.path[:0] = [str(root), str(root.parents[1])]
sys.dont_write_bytecode = True
from mesh import buffers
from pores import PORES, plug_mesh


def read(path):
    return json.loads(path.read_text(encoding="utf-8"))


def working_copy():
    # Append rather than opening or saving over the artist's scene.
    with bpy.data.libraries.load(str(root / "game.blend"), link=False) as (_, copy):
        copy.scenes = ["Scene"]
    scene = copy.scenes[0]
    head = scene.objects["Head"]
    assert abs(scene.unit_settings.scale_length - .001) < 1e-9
    assert head.matrix_world == Matrix.Identity(4) and head.data.name == "Face02"
    anchors = read(root / "export/Anchors.json")
    bindings = read(variant / "Bindings.json")
    unity = read(root / "reports/unity.json")
    a = buffers(head.data)
    digest = hashlib.sha256()
    for key in ("v", "t", "uv", "n"):
        digest.update(a[key].tobytes())
    assert digest.hexdigest() == head["meshVersion"] == anchors["meshVersion"] == bindings["meshVersion"]
    assert unity["hash"] == bindings["unityMeshSha256"] and abs(unity["scaleM"] - .010) < 1e-5
    assert hashlib.sha256((variant / "Face02.fbx").read_bytes()).hexdigest() == read(root / "reports/export.json")["fbx"]
    # Anchors has Blender corner order. Do not apply the Unity winding again.
    for anchor in anchors["anchors"]:
        i = anchor["triangle"]
        weights = [anchor["weights"][k] for k in "xyz"]
        for field, raw in (("position", a["v"][a["t"][i]]), ("normal", a["n"][i])):
            x, y, z = weights @ raw
            v = Vector((x, z, y))
            v = v * .001 if field == "position" else v.normalized()
            assert dist(v, [anchor[field][k] for k in "xyz"]) < 1e-6
    print("Face02", len(anchors["anchors"]), "anchors, scale", scene.unit_settings.scale_length)
    return scene, bindings


def m(mm):
    return round(mm / 1000, 12)


def point(x, y, z=0):
    return dict(x=m(x), y=m(y), z=m(z))


def axis(x, y, z=0):
    return dict(x=x, y=y, z=z)


def section(u, radius, height, clearance=0):
    return dict(u=u, radiusM=m(radius), heightM=m(height), clearanceM=m(clearance))


def grip(u, center, width, direction=(1, 0, 0), part=0):
    return dict(part=part, u=u, center=point(*center), axis=axis(*direction), widthM=m(width))


def seat(a, b, oval=False):
    # Conservative support in the landing plane. +X is the long axis.
    if not oval:
        return [point(-a, -b), point(a, -b), point(a, b), point(-a, b)]
    scale = 1 / cos(pi / 12)  # circumscribe, never cut into the body
    return [point(a * scale * cos(i * tau / 12), b * scale * sin(i * tau / 12)) for i in range(12)]


def bent_seat(length, radius):
    # Bound a curve from its arc-length midpoint even if it curls sideways.
    extent = length/2 + radius
    return seat(extent, extent, True)


def shape(kind, radius, height, wall, travel, mouth, volume, reach, landing, sections, grips=(), **motion):
    return dict(
        kind=kind, radiusM=m(radius), heightM=m(height), wallDepthM=m(wall), depthM=m(travel),
        mouthDiameterM=m(mouth), volumeM3=volume * 1e-9, exitM=m(reach),
        landingRadiusM=max((hypot(p["x"], p["y"]) for p in landing), default=0), landing=landing,
        axis=axis(1, 0) if kind == 10 else axis(0, 0, 1), sections=sections, grips=list(grips), **motion,
    )


def wax_cut(vertices, triangles, h):
    """Largest centred circle inside this slice and two intersections with Y=0."""
    radius, hits = float("inf"), []
    for corners in triangles:
        cut = []
        for i, j in zip(corners, corners[1:] + corners[:1]):
            a, b = vertices[i], vertices[j]
            if (a.z < h) != (b.z < h):
                cut.append(a.xy.lerp(b.xy, (h - a.z) / (b.z - a.z)))
        if cut:
            a, b = cut
            d = b - a
            t = max(0, min(1, -a.dot(d) / d.length_squared)) if d.length_squared else 0
            radius = min(radius, (a + t*d).length)
            if (a.y < 0) != (b.y < 0):
                hits.append(a.x - a.y*d.x / d.y)
    lo, hi = sorted(hits)
    assert lo < 0 < hi and radius > 0
    return radius, (lo + hi) / 2, hi - lo


def wax(scene):
    # Same Tip as WaxTemplate. Keep the cap's irregular outline, mirror local
    # Up into Down and shear each ring without adding the pressure shape key.
    identifier, _, _, r, length = PORES["Tip"]
    tip = bpy.data.objects.new("F3 Tip", None)
    scene.collection.objects.link(tip)
    tip["pore_id"] = identifier
    mesh = plug_mesh(tip, r, length)
    scene.collection.objects.link(bpy.data.objects.new("F3 Wax", mesh))
    mesh.transform(Matrix.Diagonal((.4 / r, -.4 / r, 1 / length, 1)))
    mesh.flip_normals()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    volume = bm.calc_volume(signed=True)
    bm.free()
    assert volume > 0
    mesh.calc_loop_triangles()
    triangles = [tuple(f.vertices) for f in mesh.loop_triangles]
    rest = [v.co.copy() for v in mesh.vertices]
    shifts = []
    for p in rest:
        t = 1 + p.z
        bend = min(1, max(0, t)) ** 2
        shifts.append(Vector((-.31*t*bend, -.31*.4/r*bend, 1)))
    cuts, grips = [], []
    for i in range(33):
        u = i / 32
        q = u * (.7 + .3*u)
        vertices = [p + q*d for p, d in zip(rest, shifts)]
        radius, center, width = wax_cut(vertices, triangles, q/2)
        cuts.append(section(u, radius, q, q/2))
        if q/2 >= .10:
            grips.append(grip(u, (center, 0, q/2), width))
    # Project the final profile on its side for the landing clearance.
    side = max(hypot(p.x, p.y) for p in vertices)
    cap = max(p.z for p in rest)
    return shape(1, .4, cap, .955, 1, .8, volume, 1 + cap, seat((1 + cap)/2, side),
                 cuts, grips, hardness=.5)


steps = [i/8 for i in range(9)]


def dome(kind, base, height, wall, r, length):
    # Split the ellipse by volume. 03 stores the fraction directly so we
    # invert the same smoothstep that maps 02's distance into volume.
    macro = kind == 3
    cuts, grips = [], []
    motion = dict(hardness=.5, travelSpeed=.002, minDelay=.1, maxDelay=.3)
    if macro:
        motion.update(shoulder=.5, slowdown=2, minShoulderDelay=.2, maxShoulderDelay=.4)
    for u in steps:
        q = u if macro else u*u*(3 - 2*u)
        k = .5 + sin(asin(2*q - 1)/3) if macro and 0 < q < 1 else u
        h = k*length
        # A reciprocal narrowing in Y keeps the broad shoulder's area.
        d = 1 - .18*(1 - k)**2 if macro else 1
        x = r*d*sqrt(k*(2 - k))
        cuts.append(section(u, x, h, h/2))
        if h/2 >= .10:
            lip = height*(1 - q)**(.65 if macro else 1)
            grips.append(grip(u, (0, 0, lip + h/2), 2*x))
    aspect = .81 if macro else .87
    volume = 2*pi*r*r*length*aspect/3
    return shape(kind, base, height, wall, length, 2*r, volume, length,
                 seat(length/2, r, True), cuts, grips, **motion)


def grain():
    a, b, c = .3, .2, .4
    cuts = [section(u, a*sqrt(4*u*(1-u)), 2*c*u) for u in steps]
    return shape(4, .56, .245, .056, 2*c, 2*a, 4*pi*a*b*c/3, 2*c, seat(c, a, True), cuts,
                 canRelease=True, semiAxesM=point(a, b, c), apertureRadiiM=dict(x=m(a), y=m(b)),
                 threshold=.25, delay=.2, travelSeconds=.6)


def drop():
    volume = pi*.45**2*.5/2
    bridge, share = .25, .25
    cuts = []
    # u is normalised time after opening. At 2/3 flow is complete,
    # the remaining third only shrinks the bridge.
    for i in range(13):
        f, neck = min(i/8, 1), max(0, (i-8)/4)
        h = bridge * f**(1/3)
        neck_volume = share * volume * f * (1-neck)
        a = sqrt(neck_volume / (pi*h)) if h else 0
        r = (3*(f*volume - neck_volume)/(4*pi))**(1/3)
        cuts.append(section(i/12, a, h + 2*r))
    return shape(5, 1.2, .5, 0, 0, .9, volume, h + 2*r, seat(r, r, True), cuts,
                 threshold=.25, delay=.2, flowSeconds=.4, neckSeconds=.2,
                 bridgeShare=share, bridgeLengthM=m(bridge))


def funnel():
    # Matched transverse rings of one body. The liner remains after release.
    t = (0, .026, .065, .15, .25, .375, .5, .68, .77, .84, .93, .974, 1, 1.02)
    w = (0, .52, .76, .95, 1, .89, .86, .92, .89, .93, .90, .76, .52, 0)
    length, radius, aspect = 2, .75, .86
    volume = sum((b - a)*(x*x + x*y + y*y) for a, b, x, y in zip(t, t[1:], w, w[1:]))
    volume *= pi*radius**2*aspect*length/3
    cuts = [section(round(1-v, 3), radius*s, length*(1.02-v)) for v, s in zip(t[-2::-1], w[-2::-1])]
    split = 1 - t[5]
    grips = [grip(u, (0, 0, length*(t[6]-1+u)), 2*radius*w[6]) for u in steps if u >= split]
    return shape(6, 1.25, .10, length, length, 2*radius, volume, 1.02*length,
                 seat(.51*length, radius), cuts, grips, threshold=.25, tailThreshold=.6,
                 delay=.2, bodySeconds=.4, tailSeconds=.2, tailStart=split, bodyWidthM=2*m(radius))


def hair():
    # K5 Path is the combined travel. End B must clear before A moves.
    length, hidden_a, hidden_b, span, r = 5, 2, 1, 1.5, .029
    travel = hidden_a + hidden_b
    cuts, grips = [], []
    for i in range(13):
        u = i/12
        a = max(0, travel*u - hidden_b)
        visible = length - travel*(1-u)
        x, z = span + .6*a, .16 if travel*u < hidden_b else .045 + .9*a
        # Solve the rise at the same 32 material intervals as HairParts.
        lo, hi = 0, visible
        for _ in range(32):
            rise = (lo + hi)/2
            arc = []
            for j in range(33):
                t = j/32
                s = sin(pi*t)*(1 + .12*(1-2*t))
                arc.append((x*t, .12*s, z*t + rise*s))
            if sum(map(dist, arc, arc[1:])) < visible:
                lo = rise
            else:
                hi = rise
        assert abs(sum(map(dist, arc, arc[1:])) - visible) < 1e-7
        cuts.append(section(u, r, max(p[2] for p in arc)))
        grips.append(grip(u, arc[16], 2*r, (0, 1, 0)))
    return shape(7, 1.75, .16, .06, travel, .16, pi*r*r*length, max(p[2] for p in arc) + r,
                 bent_seat(length, r), cuts, grips, lengthM=m(length), hiddenAM=m(hidden_a),
                 hiddenBM=m(hidden_b), thresholdA=.25, thresholdB=.5, spanM=m(span), strandRadiusM=m(r))


def bundle():
    lengths = [1, 1.3, 1.4, 1.2, 1.5]
    r, shell, travel = .014, .2, 1
    groups, grips = [], []
    for part, indices in enumerate(([0, 1], [2, 3, 4])):
        groups.append(dict(share=len(indices)/len(lengths), depthM=m(travel), threshold=.25,
                           seconds=(.3, .4)[part], indices=indices))
        # Grip a distinct visible end 0.1 mm along the first splayed segment.
        angle = (indices[1] + .5)*tau/len(lengths)
        x, y = cos(angle), sin(angle)
        center = (.172*x, .172*y, .1*sqrt(1-.22**2))
        grips.append(grip(0, center, 2*r, (-y, x, 0), part))
    tips = []
    for strand, length in enumerate(lengths):
        z = 0
        for j in range(round(10*(length - travel))):
            spread = .22 + .073*min(j, 5)*(1 + .26*sin(2.4*strand))
            z += .1*sqrt(1 - spread**2)
        tips.append(z)
    cuts = [section(u, shell, max(tips) + u*travel) for u in steps]
    # Embedded portions already occupy the shared cylindrical sheath.
    volume = pi*(shell**2*travel + r*r*sum(length - travel for length in lengths))
    return shape(8, .34, 0, .1, travel, 2*shell, volume, max(tips)+travel+r,
                 seat(max(lengths)/2+r, shell+max(lengths)-travel+r), cuts, grips,
                 lengthsM=list(map(m, lengths)), visibleM=m(.1), seamSlackM=m(.2), groups=groups,
                 strandRadiusM=m(r))


def filament():
    length, r = 2, .2
    # Blade contact uses the active portion, not the underlying pore.
    cuts = [section(u, r, length*u) for u in steps]
    # Maximum diameter is reached after the neck vanishes (K5 BodyRadiusM).
    return shape(9, .35, 0, .085, length, .46, pi*r*r*length, length,
                 bent_seat(length, r*sqrt(60)/5), cuts, lengthM=m(length), portionRadiusM=m(r),
                 threshold=.25, flowSeconds=.4, neckSeconds=.8, baseRatio=.5)


def flake():
    length, width, thickness, lift, initial = 1.3, .48, .02, .15, .2

    def ease(a, b, x):
        t = min(1, max(0, (x - a)/(b - a)))
        return t*t*(3 - 2*t)

    def edges(s):
        # Two unequal strips from DropAndFlake's centreline to its ragged edges.
        span = width*(.225 + .275*ease(0, .35, s))*(1 - .4*ease(.71, 1, s))
        wave = 1 - ease(.72, .96, s)
        return span*(.9 + wave*(.08*cos(21*s) + .02*sin(53*s))), span*(.9 + .1*wave*sin(32*s))

    # Integrate the two trapezoids of the flat strip before bending.
    strips = (edges((i+.5)/512) for i in range(512))
    volume = length*thickness*sum(1.83*left + 1.73*right for left, right in strips)/(2*512)
    tip_radius = min(edges(0))
    cuts, grips = [], []
    for u in steps:
        # u=0 means the initially free corner. The material fraction f starts at f0.
        free = length*(initial + (1-initial)*u)
        lo, hi = 0, pi/2
        for _ in range(32):
            angle = (lo + hi)/2
            if free*(1-cos(angle))/angle < lift:
                lo = angle
            else:
                hi = angle
        x = free - length/2 - free*sin(angle)/angle
        normal = sin(angle), 0, cos(angle)
        center = x + thickness*normal[0]/2, 0, lift + thickness*normal[2]/2
        cuts.append(section(u, min(tip_radius, free/2), lift, lift))
        grips.append(grip(u, center, thickness, normal))
    return shape(10, .75, lift, 0, length*(1-initial), 0, volume, lift + thickness,
                 seat(length/2, width/2), cuts, grips, initialFree=initial, resistance=.25,
                 releaseSeconds=.5, lengthM=m(length), widthM=m(width), thicknessM=m(thickness))


def surface(kind, radius, depth, flatten):
    # 11 reports depth magnitude, 12 relief magnitude. u is reversible
    # pressure or stretch, never a release path. Flat 12 overrides H with 0.
    cuts = [section(u, radius, depth*(1 - flatten*u)) for u in steps]
    return shape(kind, radius, 0 if kind == 11 else depth, depth if kind == 11 else 0,
                 0, 2*radius if kind == 11 else 0, 0, 0, [], cuts)


def section_curves(scene, profiles):
    """Keep the gauges inspectable in the in-memory copy, away from Head.

    Rings are the circular sections queried by the tools, not replacement
    geometry for the finished render. Check the scale again after creating
    each spline (Blender stores points as floats).
    """
    for i, profile in enumerate(profiles):
        curve = bpy.data.curves.new(f"F3 {i+1:02d}", "CURVE")
        curve.dimensions = "3D"
        gauge = bpy.data.objects.new(curve.name, curve)
        scene.collection.objects.link(gauge)
        gauge.location = (120 + 4*(i%4), 0, -4*(i//4))
        for s in profile["sections"]:
            r = s["radiusM"] * 1000
            if not r:
                continue
            z = (s["clearanceM"] if i == 0 else s["heightM"]) * 1000
            ring = curve.splines.new("POLY")
            ring.points.add(31)
            for j, p in enumerate(ring.points):
                p.co = (r*cos(tau*j/32), r*sin(tau*j/32), z, 1)
            ring.use_cyclic_u = True
            diameter = (ring.points[0].co - ring.points[16].co).length
            assert abs(diameter*scene.unit_settings.scale_length - 2*s["radiusM"]) < 1e-9


def check(data):
    profiles = data["shapes"]
    assert [s["kind"] for s in profiles] == list(range(1, 13))
    for s in profiles:
        cuts, k = s["sections"], s["kind"]
        assert cuts[0]["u"] == 0 and cuts[-1]["u"] == 1
        assert all(a["u"] < b["u"] for a, b in zip(cuts, cuts[1:]))
        assert all(0 <= c["radiusM"] <= s["radiusM"] for c in cuts)
        assert (s["volumeM3"] > 0) == bool(s["landing"]) == (k <= 10)
        assert bool(s["grips"]) == (k in (1, 2, 3, 6, 7, 8, 10))
        assert all(g["widthM"] > 0 and 0 <= g["u"] <= 1 for g in s["grips"])
    for c in profiles[0]["sections"]:
        u = c["u"]
        assert abs(c["heightM"] - u*(.7 + .3*u)*.001) < 1e-12
        assert abs(c["clearanceM"] - c["heightM"]/2) < 1e-12
    grain = profiles[3]
    for key in ("x", "y"):
        assert grain["apertureRadiiM"][key] >= grain["semiAxesM"][key]
    fan = profiles[7]
    groups = fan["groups"]
    assert sorted(j for g in groups for j in g["indices"]) == list(range(len(fan["lengthsM"])))
    assert abs(sum(g["share"] for g in groups) - 1) < 1e-10
    for group in groups:
        lengths = [fan["lengthsM"][j] for j in group["indices"]]
        assert min(lengths) >= group["depthM"] and max(lengths) >= group["depthM"] + fan["visibleM"]


def export_shapes(path: str) -> None:
    scene, bindings = working_copy()
    shapes = [
        wax(scene), dome(2, .975, .32, .078, .42, 1), dome(3, 1.025, .48, .105, .65, 1.5),
        grain(), drop(), funnel(), hair(), bundle(), filament(), flake(),
        surface(11, .56, .17, .52), surface(12, 1.3, .11, .48),
    ]
    section_curves(scene, shapes)
    data = dict(version=1, meshVersion=bindings["meshVersion"],
                unityMeshSha256=bindings["unityMeshSha256"], shapes=shapes)
    check(data)
    payload = (json.dumps(data, indent=2, allow_nan=False) + "\n").encode()
    output = Path(path)
    output.write_bytes(payload)
    assert read(output) == data
    print("RESULT", json.dumps(dict(kinds=len(shapes), sha256=hashlib.sha256(payload).hexdigest())))


if __name__ == "__main__":
    export_shapes(str(variant / "SkinShapes.json"))
