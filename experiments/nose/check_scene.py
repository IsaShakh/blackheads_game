"""Exercise the actual saved Blender drivers and evaluated meshes without saving."""
import hashlib
from itertools import combinations
from pathlib import Path
import sys

import bpy
import numpy as np
from mathutils import Matrix, Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.dont_write_bytecode = True
from check_skin import load_pixels, sample

TARGETS = {"Bridge": (1, 0, 16), "Tip": (2, 0, 1), "Wing": (3, 12, 0)}


def coordinates(mesh):
    xyz = np.empty((len(mesh.vertices), 3), dtype="f")
    mesh.vertices.foreach_get("co", xyz.ravel())
    return xyz


def check_anchors(scene, skin, controls):
    assert scene.unit_settings.system == "METRIC"
    assert abs(scene.unit_settings.scale_length - .001) < 1e-8, "Expected mm"
    assert skin.matrix_world.is_identity and not skin.hide_render
    mesh = skin.data
    xyz = coordinates(mesh)
    indices = np.empty(len(mesh.loops), dtype=np.int32)
    mesh.loops.foreach_get("vertex_index", indices)
    assert len(mesh.polygons) == 48638
    digest = hashlib.sha256(xyz.tobytes() + indices.tobytes()).hexdigest()
    print("Nose_Game geometry SHA256:", digest)
    assert digest == skin["geometry_sha256"], "Saved mesh differs from the generated mesh"
    mask = load_pixels("Zones")[:, :, 0]
    for a, b in combinations(TARGETS, 2):
        assert (scene.objects[a].location-scene.objects[b].location).length > 9, (a, b)
    for name, (identifier, x, z) in TARGETS.items():
        anchor = scene.objects[name]
        assert anchor["pore_id"] == identifier and name in controls
        ui = controls.id_properties_ui(name).as_dict()
        assert ui["min"] == 0 and ui["max"] == 1
        p, uv = sample(skin, (x, -50, z), (0, 1, 0))
        assert (anchor.matrix_world.translation - p).length < .001, name
        assert mask[int(uv.y*2048), int(uv.x*2048)] > .5, name
        normal = anchor.matrix_world.to_3x3().col[2]
        assert abs(normal.length - 1) < 1e-5
        for frame in (1, 2, 3):
            scene.frame_set(frame)
            camera = scene.camera.location
            hit, q, n, _ = skin.ray_cast(camera, (p-camera).normalized())
            assert hit and (q-p).length < .001 and normal.dot(n) > .98, (name, frame)
        print(f"{name} = {identifier}, mm {tuple(p)}, normal {tuple(normal)}")
    return xyz


def snapshot(scene, skin, controls, values):
    for name, value in values.items():
        controls[name] = float(value)
    controls.update_tag()
    graph = bpy.context.evaluated_depsgraph_get()
    surface = skin.evaluated_get(graph)
    xyz = coordinates(surface.data)
    nodes = surface.active_material.node_tree.nodes
    plugs = {}
    for name in TARGETS:
        anchor = scene.objects[name]
        cavity = surface.modifiers["Cavity." + name]
        assert cavity.show_render == cavity.show_viewport == (.36 < controls[name] < 1), (
            name, "Inconsistent cavity visibility")
        plug = scene.objects["Plug." + name].evaluated_get(graph)
        transform = anchor.matrix_world.inverted() @ plug.matrix_world
        local = coordinates(plug.data) @ np.array(transform.to_3x3()).T + transform.translation[:]
        assert np.isfinite(local).all()
        normal = anchor.matrix_world.to_3x3().col[2]
        hit, p, _, _ = surface.ray_cast(anchor.location + normal, -normal)
        assert hit, (name, "Missing skin at root")
        depth = (anchor.location - p).dot(normal)
        if controls[name] <= .36:
            assert abs(depth) < .01, (name, "Skin shifted at root")
        if controls[name] <= .60:
            point = plug.matrix_world.inverted() @ anchor.location
            direction = plug.matrix_world.to_3x3().inverted() @ normal
            # The skin contact must be inside the plug, with an exit on each side.
            for ray in (direction, -direction):
                hit, _, face_normal, _ = plug.ray_cast(point, ray)
                assert hit and face_normal.dot(ray) > 0, (name, "Off-centre root")
        rim = nodes["Rim." + name].inputs[1].default_value
        radius = nodes["Size." + name].inputs[1].default_value
        flush = nodes["Flush." + name].inputs[0].default_value
        plugs[name] = (plug.hide_render, plug.hide_viewport, (rim, radius, flush, depth), local)
    return xyz, plugs


def check_scene():
    scene = bpy.context.scene
    skin = scene.objects.get("Nose_Game")
    assert skin is not None and skin.type == "MESH", "Missing Nose_Game"
    controls = scene.objects.get("Pores")
    assert controls is not None and all(n in scene.objects for n in TARGETS), "Missing controls"
    initial = {name: controls[name] for name in TARGETS}
    frame = scene.frame_current
    try:
        exercise(scene, skin, controls)
    finally:
        for name, value in initial.items():
            controls[name] = value
        controls.update_tag()
        scene.frame_set(frame)


def outside(points, centre, radius):
    # Local subdivision can change vertex order. Compare coordinate sets.
    region = points[np.linalg.norm(points - centre[:], axis=1) > radius]
    return region[np.lexsort(region.T)]


def cross_section(obj, origin, axes, depth):
    """Measure both diameters at the same depth in the plug and the vacant pore."""
    at = origin - axes.col[2] * depth
    widths = []
    for axis in (axes.col[0], axes.col[1]):
        width = 0.
        for direction in (axis, -axis):
            hit, point, _, _ = obj.ray_cast(at, direction, distance=1.0)
            assert hit, (obj.name, "No side wall", depth)
            width += (point-at).length
        widths.append(width)
    return np.array(widths)


def visible_wall(scene, skin, name, radius):
    """Fraction of mouth samples that see a wall beyond the lip, clear of the root."""
    graph = bpy.context.evaluated_depsgraph_get()
    surface = skin.evaluated_get(graph)
    plug = scene.objects["Plug." + name].evaluated_get(graph)
    anchor = scene.objects[name].matrix_world
    axis, side, up = anchor.to_3x3().col
    origin = anchor.translation
    angle = {"Bridge": 45, "Tip": 60, "Wing": 0}[name]
    camera = scene.objects[f"View {angle:02d}"]
    eye = origin + camera.rotation_euler.to_matrix().col[2]*19
    inverse = plug.matrix_world.inverted()
    seen = total = 0
    for i in range(-8, 9):
        for j in range(-8, 9):
            if i*i + j*j > 64:
                continue
            total += 1
            target = origin - .08*up + (i*axis + j*side)*(radius/8)
            ray = (target-eye).normalized()
            hit, point, _, _ = surface.ray_cast(eye, ray)
            if not hit or (origin-point).dot(up) < .16:
                continue
            blocked, _, _, _ = plug.ray_cast(inverse @ eye, inverse.to_3x3() @ ray,
                                            distance=(point-eye).length)
            seen += not blocked
    return seen / total


def exercise(scene, skin, controls):
    rest = dict.fromkeys(TARGETS, 0.)
    xyz, plugs = snapshot(scene, skin, controls, rest)
    base = check_anchors(scene, skin, controls)
    assert np.array_equal(xyz, base), "Rest changed the accepted mesh"
    # Test each control both alone and with the other two in different states.
    sizes = []
    open_depths = {}
    for name in TARGETS:
        others = [n for n in TARGETS if n != name]
        centre = scene.objects[name].location
        axes = scene.objects[name].matrix_world.to_3x3()
        # Measure the pressure ring outside the pocket, even when the centre
        # has been subdivided and the evaluated vertex indices have changed.
        index = np.argmin(np.abs(np.linalg.norm(base - centre[:], axis=1) - 2.12))
        sample_vertex = skin.data.vertices[int(index)]
        top = plugs[name][3][:, 2].max()
        assert .015 < top < .25, (name, top)
        plug_radius = np.linalg.norm(plugs[name][3][:, :2], axis=1).max()
        length = -plugs[name][3][:, 2].min()
        snapshot(scene, skin, controls, rest)
        plug = scene.objects["Plug." + name].evaluated_get(bpy.context.evaluated_depsgraph_get())
        levels = (length * .18, length * .5, length * .80)
        widths = np.array([cross_section(plug, Vector(), Matrix.Identity(3), d) for d in levels])
        reference = None
        for start in (rest, {name: 0., others[0]: .5, others[1]: .85},
                      {name: 0., others[0]: 1., others[1]: .5}):
            before, neighbours = snapshot(scene, skin, controls, start)
            remote = outside(before, centre, 4)
            relaxed = outside(before, centre, 2.5)
            recovery = []
            emerging = []
            root_path = []
            for value in (0., .25, .40, .45, .5, .55, .60, .65, .70, .74, .75, .76, .78,
                          .85, .89, .93, .97, 1., 0.):
                after, current = snapshot(scene, skin, controls, {name: value})
                assert np.array_equal(outside(after, centre, 4), remote), name
                for other in others:
                    a, b = neighbours[other], current[other]
                    assert a[:3] == b[:3] and np.array_equal(a[3], b[3]), (name, other, value)
                render_off, view_off, profile, points = current[name]
                rim, radius, flush, hollow = profile
                if value <= .74:
                    assert not render_off and not view_off, (name, value)
                    assert points[:, 2].min() < 0 < points[:, 2].max(), "Lost contact"
                    assert rim > 0, (name, "Unexpected rim before release")
                if .40 <= value <= .70:
                    emerging.append(hollow)
                if value == .70:
                    assert all(a < b for a, b in zip(emerging, emerging[1:])), (name, emerging)
                    assert max(np.diff(emerging)) < .28*length, (name, "Abrupt opening", emerging)
                if start is rest and value in (.65, .70, .74):
                    visible = visible_wall(scene, skin, name, radius)
                    print(f"{name}: visible wall at {value:.2f} = {visible:.1%}")
                    minimum = .10 if value == .65 else .25
                    assert visible > minimum, (name, "Wall occluded until release", value, visible)
                if .70 <= value <= .78:
                    assert hollow > .9*length, (name, "Opening collapsed at release")
                if .5 <= value <= .76:
                    root = points[points[:, 2].argmin()]
                    root_path.append(root[2])
                    assert np.linalg.norm(root[:2]) < .8*radius, (name, "Root outside mouth", value)
                if value == .76:
                    assert min(np.diff(root_path)) > 0, (name, "Root reversed", root_path)
                    assert root[2] > .02 and np.linalg.norm(root[:2]) < .3*radius, (name, root)
                if value == .78:
                    assert not render_off and not view_off and points[:, 2].min() > 0, "Failed release"
                    assert hollow > .85 * length, (name, "Late opening")
                if value == .5:
                    surface = skin.evaluated_get(bpy.context.evaluated_depsgraph_get())
                    point, normal = sample_vertex.co, sample_vertex.normal
                    hit, q, _, _ = surface.ray_cast(point + normal, -normal)
                    assert hit, (name, "Missing pressure ring")
                    depth = (point-q).dot(normal)
                    assert .15 < depth < .8, (name, "pressure", depth, start)
                    assert points[:, 2].max() > top + .5, (name, "height", points[:, 2].max(), start)
                if value >= .85:
                    assert render_off and view_off, (name, "Plug still visible")
                    assert np.array_equal(relaxed, outside(after, centre, 2.5)), "Pressure remains"
                    assert rim > 0 and .003 < hollow < 1.1 * length, (name, "Empty pore depth", hollow)
                    if value == .85:
                        assert .95 < hollow / length < 1.05, (name, "Depth vs plug", hollow, length)
                        surface = skin.evaluated_get(bpy.context.evaluated_depsgraph_get())
                        opening = np.array([cross_section(surface, centre, axes, d) for d in levels])
                        assert np.all(np.abs(opening / widths - 1) < .08), (
                            name, "Widths vs plug", opening, widths)
                    if value == 1:
                        assert hollow < .05, (name, "Permanent crater", hollow)
                    if recovery:
                        assert all(a > b for a, b in zip(recovery[-1], profile)), (
                            name, "Non-decreasing rim, radius, flush or depth", value, recovery[-1], profile)
                    recovery.append(profile)
                if value == 0:
                    assert np.array_equal(before, after) and profile == plugs[name][2]
                    assert np.array_equal(points, plugs[name][3]), "Reset failed"
            assert .75 < recovery[0][1] / plug_radius < 1.15, (name, "Opening does not fit plug")
            assert .3 < recovery[-1][1] / recovery[0][1] < .7
            assert recovery[0][2] > 0 and recovery[-1][2] == 0
            if reference is None:
                reference = recovery
            assert reference == recovery, (name, "Recovery depends on neighbours")
        sizes.append((plug_radius, recovery[0][1], recovery[-1][1]))
        open_depths[name] = recovery[0][3]
        print(f"{name}: hole {recovery[0][3]:.3f} mm vs plug {length:.3f} mm, "
              f"width ratio {(opening/widths).round(2).tolist()}, pressure {depth:.3f} mm, "
              f"open to settled radius {recovery[0][1]:.3f} -> {recovery[-1][1]:.3f} mm")
    assert np.all(np.diff(np.array(sizes), axis=0) > 0), "Pore sizes must follow plug sizes"
    # Stacking all three local modifiers must preserve their individual depths.
    _, active = snapshot(scene, skin, controls, dict.fromkeys(TARGETS, .85))
    for name in TARGETS:
        assert abs(active[name][2][3] - open_depths[name]) < 1e-5, name
    settled, _ = snapshot(scene, skin, controls, dict.fromkeys(TARGETS, 1.))
    assert settled.shape == base.shape, "Temporary subdivisions remain after settling"
    print("PASS: three independent pores, single and mixed states")


if __name__ == "__main__":
    check_scene()
