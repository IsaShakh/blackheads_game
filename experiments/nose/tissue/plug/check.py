"""Validate the saved shots against Blender drivers and the exported skin, in mm."""
import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE))
from flight import (NAMES, NOSE, FPS, TAKE, DETACH, JOIN, TOUCH, REST, WIDTH, HEIGHT,
                    Z, base_surface, hold)
from build import build
sys.path.append(str(NOSE))
from check_export import compare, FACE
from check_scene import coordinates
from pores import PORES


def read(path):
    assert "FINISHED" in bpy.ops.wm.open_mainfile(filepath=str(path))
    return bpy.context.scene


def world(obj):
    m = np.array(obj.matrix_world)
    return coordinates(obj.data) @ m[:3, :3].T + m[:3, 3]


def signature(obj):
    """Check all base vertices, shape targets, topology, pigment and shader inputs."""
    mesh = obj.data
    pigment = np.empty((len(mesh.vertices), 4), dtype="f")
    mesh.color_attributes["Pigment"].data.foreach_get("color", pigment.ravel())
    h = hashlib.sha256(pigment.tobytes())
    for key in mesh.shape_keys.key_blocks:
        xyz = np.empty((len(mesh.vertices), 3), dtype="f")
        key.data.foreach_get("co", xyz.ravel())
        h.update(xyz.tobytes())
    h.update(coordinates(mesh).tobytes())
    h.update(np.array([v.vertex_index for v in mesh.loops], np.int32).tobytes())
    mat = obj.active_material
    assert mat.name == "Sebum"
    for node in mat.node_tree.nodes:
        for socket in node.inputs:
            if hasattr(socket, "default_value"):
                value = socket.default_value
                if hasattr(value, "__iter__") or hasattr(value, "to_tuple"):
                    value = tuple(value)
                h.update(str((node.name, socket.identifier, value)).encode())
        if node.type == "VERTEX_COLOR":
            assert node.layer_name == "Pigment"
    for link in mat.node_tree.links:
        h.update(str((link.from_node.name, link.from_socket.identifier,
                      link.to_node.name, link.to_socket.identifier)).encode())
    return h.digest()


def reference():
    scene = read(NOSE/"nose.blend")
    plugs = [scene.objects["Plug."+n] for n in NAMES]
    signatures = list(map(signature, plugs))
    controls = scene.objects["Pores"]
    expected = []
    for phase, _, _ in list(hold())[:JOIN+1]:
        for name in NAMES:
            controls[name] = phase
        controls.update_tag()
        graph = bpy.context.evaluated_depsgraph_get()
        expected.append([world(p.evaluated_get(graph)) for p in plugs])
    for name in NAMES:
        controls[name] = 0.
    controls.update_tag()
    bpy.context.view_layer.update()
    # Existing A0.5 verification, including the axis conversion and topology.
    _, pairs = compare(FACE)
    return signatures, np.array(expected), base_surface(pairs[0][1].data)


def samples():
    # Normal playback, 120 Hz for the slow version, 240 Hz across the splice.
    for f in range(TAKE):
        steps = 4 if DETACH-1 <= f < REST else 2 if f < 90 else 1
        for j in range(steps):
            yield f+j/steps


def contact(collider, pts):
    # The supporting point near the thick end must also be on the static FBX.
    p, _, _, gap = min((collider.find_nearest(v) for v in pts[289:]), key=lambda hit: hit[3])
    assert gap < .001, gap
    xyz = tuple(f"{a/1000:.9f}" for a in (p.x, p.z, p.y))
    x, y, z = (float(a)*1000 for a in xyz)
    return xyz, Vector((x, z, y))


def inspect(path, ref, write):
    signatures, expected, collider = ref
    scene = read(path)
    assert (scene.frame_start, scene.frame_end, scene.render.fps) == (0, 3*TAKE-1, FPS)
    assert abs(scene.unit_settings.scale_length-.001) < 1e-9
    assert all(Path(bpy.path.abspath(i.filepath)).is_file() for i in bpy.data.images
               if i.source == "FILE")
    metadata = json.loads((FACE/"Anchors.json").read_text())
    skin = scene.objects["Nose_Game"]
    assert skin["geometry_sha256"] == metadata["meshVersion"] and skin.matrix_world.is_identity
    plugs = [scene.objects["Plug."+name] for name in NAMES]
    assert list(map(signature, plugs)) == signatures
    assert {o.name for o in scene.objects if o.type == "MESH"} == {
        "Nose_Game", *("Plug."+n for n in NAMES), *("Rim."+n for n in NAMES)}
    phases = list(hold())
    rows, results = [], {}
    digest = hashlib.sha256()
    frozen = {}
    for i, (name, plug) in enumerate(zip(NAMES, plugs)):
        anchor = scene.objects[name]
        assert metadata["anchors"][i]["name"] == name
        assert metadata["anchors"][i]["id"] == anchor["pore_id"] == i+1
        assert plug.parent == anchor and len(plug.data.vertices) == 482
        triangles = [t.vertices[:] for t in plug.data.loop_triangles]
        rendered = []
        gaps, tip_gaps, offsets = [], [], []
        local = anchor.matrix_world.inverted()
        radius = PORES[name][3]
        margin = 1e6
        ray_error = source_error = shape_error = drift = 0.
        for f in samples():
            scene.frame_set(i*TAKE+int(f), subframe=f-int(f))
            graph = bpy.context.evaluated_depsgraph_get()
            active = plug.evaluated_get(graph)
            xyz = world(active)
            digest.update(xyz.tobytes())
            assert np.isfinite(xyz).all() and len(xyz) == 482
            assert all(p.visible_get() and not p.hide_render for p in plugs)
            for k, rest in frozen.items():
                points = world(plugs[k].evaluated_get(graph))
                drift = max(drift, np.linalg.norm(points-rest, axis=1).max())
                assert drift < 1e-6, (name, f, "sliding", drift)
            if f.is_integer():
                frame = int(f)
                rendered.append(xyz)
                assert abs(scene.objects["Pores"][name]-phases[frame][0]) < 1e-6
                key = skin.data.shape_keys.key_blocks[name]
                assert abs(key.value-phases[frame][1]) < 1e-6
                if f <= JOIN:
                    delta = np.linalg.norm(xyz-expected[frame, i], axis=1)
                    source_error = max(source_error, delta.max())
                    assert source_error < .00002, (name, f, source_error)
            camera = scene.camera
            assert camera.name == "Macro."+name
            view = np.array(camera.matrix_world.inverted())
            projected = xyz @ view[:3, :3].T + view[:3, 3]
            pixels = projected[:, :2]*(HEIGHT/camera.data.ortho_scale)
            margin = min(margin, (np.array([WIDTH, HEIGHT])/2-abs(pixels)).min())
            assert margin > 0 and np.all((-projected[:, 2] > camera.data.clip_start) &
                                        (-projected[:, 2] < camera.data.clip_end))
            if f < DETACH:
                continue
            if f == JOIN:
                emerged = coordinates(active.data)
            if f >= JOIN:
                # The full set of vertices in plug-local space must remain identical.
                error = np.linalg.norm(coordinates(active.data)-emerged, axis=1).max()
                shape_error = max(shape_error, error)
                assert shape_error < 1e-5 and (active.scale-Vector((1, 1, 1))).length < 1e-6
            tree = BVHTree.FromPolygons(xyz, triangles, all_triangles=True)
            visible_skin = BVHTree.FromObject(skin, graph)
            assert not tree.overlap(visible_skin), (name, f, "skin crossing")
            # An entirely buried component would not cross the surface either.
            cap = Vector(xyz[-1])
            near, normal, _, _ = visible_skin.find_nearest(cap)
            assert (cap-near).dot(normal) > 0, (name, f, "buried")
            if f >= DETACH+1:
                assert not tree.overlap(collider), (name, f, "static skin crossing")
            wire = scene.objects["Rim."+name]
            if not wire.hide_render:
                rim = wire.evaluated_get(graph)
                metal = BVHTree.FromPolygons(world(rim), [p.vertices[:] for p in rim.data.polygons])
                assert not tree.overlap(metal), (name, f, "wire crossing")
            # The narrow pole stays over the opening throughout the fall.
            offsets.append((local @ Vector(xyz[0])).xy.length)
            assert offsets[-1] < radius, (name, f, offsets[-1])
            gap = min(visible_skin.find_nearest(v)[3] for v in xyz)
            if f < TOUCH:
                assert gap > .001, (name, f, "premature contact", gap)
            else:
                gaps.append(gap)
                assert gap < .001, (name, f, "floating", gap)
                if f == TOUCH:
                    assert min(visible_skin.find_nearest(v)[3] for v in xyz[:129]) > .05
            if f >= REST:
                assert offsets[-1] < .48*radius
                assert min(collider.find_nearest(v)[3] for v in xyz[:129]) < .001
                taper, v = min((visible_skin.find_nearest(v)[3], j) for j, v in enumerate(xyz[:129]))
                tip_gaps.append(taper)
                assert taper < .001, (name, f, "taper gap", taper)
            if f == REST:
                bearing = (local @ Vector(xyz[v])).xy.length
                assert .85*radius < bearing < 1.10*radius, (name, f, "lip", bearing)
                point, support = contact(collider, xyz)
                frozen[i] = xyz
                rows.append([i+1, name, *point])
            if f >= REST:
                eye = camera.matrix_world.to_3x3() @ Z
                first, _, _, _ = collider.ray_cast(support+65*eye, -eye)
                assert first is not None
                ray_error = max(ray_error, (first-support).length)
                assert ray_error < .05, (name, f, "occluded support", ray_error)
                assert collider.find_nearest(support)[3] < .00001
                assert visible_skin.find_nearest(support)[3] < .001
        steps = np.diff(np.array(rendered), axis=0)
        step = np.linalg.norm(steps, axis=2).max()
        accel = np.linalg.norm(np.diff(steps, axis=0), axis=2).max()
        assert step < .6 and accel < .35, (name, step, accel)
        assert np.all(np.diff(np.linalg.norm(steps[TOUCH:REST], axis=2).max(axis=1)) <= 0)
        assert np.allclose(rendered[REST:], rendered[REST], atol=1e-6, rtol=0)
        results[name] = {k: round(float(v), 9) for k, v in dict(
            source=source_error, shape=shape_error, drift=drift, step=step, accel=accel,
            min_gap=min(gaps), max_gap=max(gaps), taper=max(tip_gaps),
            pole=offsets[-1], farthest=max(offsets), bearing=bearing,
            ray=ray_error, margin_px=margin).items()}
        print(name, results[name], rows[-1], flush=True)
    stream = io.StringIO()
    table = csv.writer(stream, lineterminator="\n")
    table.writerow(["id", "pore", "x_m", "y_m", "z_m"])
    table.writerows(rows)
    dest = path.with_name("supports.csv")
    if write:
        dest.write_text(stream.getvalue(), encoding="utf-8", newline="")
    else:
        assert dest.read_text() == stream.getvalue(), "Wrong support coordinates"
    return dict(results=results, samples=3*len(list(samples())), sha256=digest.hexdigest())


def cancellation(cache, cancel, expected):
    build(cache, cancel)
    scene = read(cache/f"cancel-{cancel}.blend")
    states = list(hold(cancel))
    assert not any(event for _, _, event in states)
    for i, name in enumerate(NAMES):
        plug = scene.objects["Plug."+name]
        for frame, (phase, pressure, _) in enumerate(states):
            scene.frame_set(i*TAKE+frame)
            assert abs(scene.objects["Pores"][name]-phase) < 1e-6
            assert plug.visible_get() and not plug.hide_render and plug.matrix_basis.is_identity
            assert abs(scene.objects["Nose_Game"].data.shape_keys.key_blocks[name].value-pressure) < 1e-6
            pose = world(plug.evaluated_get(bpy.context.evaluated_depsgraph_get()))
            if frame < cancel:
                original = expected[frame, i]
            else:
                assert pressure == 0 and phase < .74
                if cancel == 18 and frame < cancel+10:
                    continue
                original = expected[0 if cancel == 18 else cancel-1, i]
            assert np.linalg.norm(pose-original, axis=1).max() < .00002, (name, frame)
    print("Cancel", cancel, "OK", states[-1], flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--folder", type=Path, default=HERE)
    parser.add_argument("--cache", type=Path, required=True)
    parser.add_argument("--write-table", action="store_true")
    parser.add_argument("--repeat", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    folder, cache = args.folder.resolve(), args.cache.resolve()
    if not bpy.app.background or cache == folder:
        parser.error("Use Blender -b and a separate temporary cache")
    for fps in (30, 60):
        events = [f for f, row in enumerate(hold(fps=fps)) if row[2]]
        assert events == [DETACH*fps//FPS], (fps, events)
    ref = reference()
    result = inspect(folder/"plug.blend", ref, args.write_table)
    if args.repeat:
        build(cache, None)
        assert inspect(cache/"plug.blend", ref, True) == result
        assert (cache/"supports.csv").read_text() == (folder/"supports.csv").read_text()
    for cancel in (18, 54):
        cancellation(cache, cancel, ref[1])
    print("RESULT", json.dumps(result))


if __name__ == "__main__":
    main()
