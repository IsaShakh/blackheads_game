"""Exercise the actual saved Blender drivers and evaluated meshes without saving."""
import hashlib
from itertools import combinations
from pathlib import Path
import sys

import bpy
import numpy as np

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
    rims = {node.label: node.inputs[1].default_value
            for node in surface.active_material.node_tree.nodes if node.label.startswith("Rim.")}
    plugs = {}
    for name in TARGETS:
        anchor = scene.objects[name]
        plug = scene.objects["Plug." + name].evaluated_get(graph)
        transform = anchor.matrix_world.inverted() @ plug.matrix_world
        local = coordinates(plug.data) @ np.array(transform.to_3x3()).T + transform.translation[:]
        assert np.isfinite(local).all()
        if controls[name] <= .7:
            normal = anchor.matrix_world.to_3x3().col[2]
            hit, p, _, _ = surface.ray_cast(anchor.location + normal, -normal)
            assert hit and (p-anchor.location).length < .01, (name, "Skin shifted at root")
            point = plug.matrix_world.inverted() @ p
            direction = plug.matrix_world.to_3x3().inverted() @ normal
            # The skin contact must be inside the plug, with an exit on each side.
            for ray in (direction, -direction):
                hit, _, face_normal, _ = plug.ray_cast(point, ray)
                assert hit and face_normal.dot(ray) > 0, (name, "Off-centre root")
        plugs[name] = (plug.hide_render, plug.hide_viewport, rims["Rim." + name], local)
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


def exercise(scene, skin, controls):
    rest = dict.fromkeys(TARGETS, 0.)
    xyz, plugs = snapshot(scene, skin, controls, rest)
    base = check_anchors(scene, skin, controls)
    assert np.array_equal(xyz, base), "Rest changed the accepted mesh"
    # Test each control both alone and with the other two in different states.
    for name in TARGETS:
        others = [n for n in TARGETS if n != name]
        centre = scene.objects[name].location
        distance = np.linalg.norm(base - centre[:], axis=1)
        normal = scene.objects[name].matrix_world.to_3x3().col[2]
        top = plugs[name][3][:, 2].max()
        assert .015 < top < .25, (name, top)
        for start in (rest, {name: 0., others[0]: .5, others[1]: 1.}):
            before, neighbours = snapshot(scene, skin, controls, start)
            for value in (0., .25, .5, .7, .85, 1., 0.):
                after, current = snapshot(scene, skin, controls, {name: value})
                assert np.array_equal(after[distance > 4], before[distance > 4]), name
                for other in others:
                    a, b = neighbours[other], current[other]
                    assert a[:3] == b[:3] and np.array_equal(a[3], b[3]), (name, other, value)
                render_off, view_off, rim, points = current[name]
                if value <= .7:
                    assert not render_off and not view_off, (name, value)
                    assert points[:, 2].min() < 0 < points[:, 2].max(), "Lost contact"
                    assert rim > 0, (name, "Missing rim")
                if value == .5:
                    depth = -((after-before) @ normal[:]).min()
                    assert .15 < depth < .8, (name, "pressure", depth, start)
                    assert points[:, 2].max() > top + .5, (name, "height", points[:, 2].max(), start)
                if value == 1:
                    assert render_off and view_off and rim == 0, "Plug or rim still visible"
                if value in (0., 1.):
                    assert np.array_equal(before, after), "Residual deformation"
                if value == 0:
                    assert np.array_equal(points, plugs[name][3]), "Reset failed"
        print(f"{name}: rest {top:.3f} mm, pressure depth {depth:.3f} mm, clean and reset OK")
    print("PASS: three independent pores, single and mixed states")


if __name__ == "__main__":
    check_scene()
