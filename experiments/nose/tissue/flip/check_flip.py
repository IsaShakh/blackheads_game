"""Blender -b. Check the saved flip against the original stroke on every frame."""
import argparse
from hashlib import sha256
from pathlib import Path
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE))
from flip import SOURCE, FREE, FPS, HOLD, LAST, WIDTH, HEIGHT, MARK, INK_RADIUS, shell_indices
from motion import RADIUS
from check import check_surface
from check_motion import members, require


def read(path):
    if "FINISHED" not in bpy.ops.wm.open_mainfile(filepath=str(path)):
        raise ValueError(f"Cannot load {path}")
    return bpy.context.scene


def array(collection, prop, size, dtype=np.float32):
    data = np.empty((len(collection), size), dtype)
    collection.foreach_get(prop, data.ravel())
    return data


def maps(mesh):
    indices = array(mesh.loops, "vertex_index", 1, np.int32).ravel()
    uv = array(mesh.uv_layers["Sheet"].uv, "vector", 2)
    rest = array(mesh.attributes["RestMM"].data, "vector", 3)
    return indices, uv, rest


def fabric(obj):
    nodes = obj.active_material.node_tree.nodes
    image = nodes["Image Texture"].image
    require(nodes["Attribute"].attribute_name == "RestMM" and image.packed_file,
            "Missing rest coordinates or packed fibre map")
    return sha256(image.packed_file.data).hexdigest()


def positions(tissue):
    local = array(tissue.data.vertices, "co", 3)
    m = np.array(tissue.matrix_world)
    world = local @ m[:3, :3].T + m[:3, 3]
    return local, world


def reference():
    scene = read(SOURCE)
    obj = scene.objects["Tissue"]
    frames = []
    for frame in range(1, FREE+1):
        scene.frame_set(frame)
        tissue = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
        frames.append(positions(tissue)[1])
    return maps(obj.data), fabric(obj), frames


def ink_coordinates(obj):
    """Trace the rendered Base Color back to Sheet, including the actual ink radius."""
    nodes = obj.active_material.node_tree.nodes
    tint = nodes["Principled BSDF"].inputs["Base Color"].links[0].from_node
    mask = tint.inputs[0].links[0].from_node
    distance = mask.inputs["Fac"].links[0].from_node
    sheet = distance.inputs[0].links[0].from_node
    require(tint.blend_type == "MULTIPLY" and distance.operation == "DISTANCE"
            and sheet.uv_map == "Sheet" and not distance.inputs[1].is_linked
            and distance.inputs[1].default_value[2] == 0, "Ink must be driven by Sheet")
    centre = np.array(distance.inputs[1].default_value[:2])
    ramp = mask.color_ramp
    radius = ramp.elements[-1].position
    require(abs(radius-INK_RADIUS) < 1e-7 and ramp.interpolation == "CONSTANT"
            and [e.color[0] for e in ramp.elements] == [1, 0, 1, 0], "Invalid target")
    return centre


def ink_binding(obj, indices, uv):
    centre = ink_coordinates(obj)
    require(np.array_equal(members(obj, "InkCentre"), [MARK])
            and np.array_equal(np.unique(indices[np.all(uv == centre, axis=1)]), [MARK])
            and np.all(uv[indices == MARK] == centre), "Ink centre moved or split")
    # Conservative UV boxes cover every quad the ink could reach, including
    # those with no vertex inside the ring. Exclude all other layers and the rim.
    quads = uv.reshape(-1, 4, 2)
    near = np.all((quads.min(1) <= centre+INK_RADIUS)
                  & (quads.max(1) >= centre-INK_RADIUS), axis=1)
    patch = np.unique(indices.reshape(-1, 4)[near])
    require(np.isin(patch, members(obj, "WorkingFace")).all(), "Ink on a different layer")
    return centre, len(patch)


def inspect(path):
    (indices, uv, rest), texture, stroke = reference()
    scene = read(path)
    obj, cap = scene.objects["Tissue"], scene.objects["Cap"]
    require((scene.frame_start, scene.frame_end, scene.render.fps) == (1, LAST, FPS),
            "Wrong timing")
    require(abs(scene.unit_settings.scale_length-0.001) < 1e-9 and cap["radius_mm"] == RADIUS,
            "Unit or support changed")
    require(fabric(obj) == texture and "Cotton" in bpy.data.materials, "Fabric changed")
    require((scene.render.resolution_x, scene.render.resolution_y,
             scene.render.resolution_percentage) == (WIDTH, HEIGHT, 100), "Wrong framing")
    require(np.array_equal(array(obj.data.vertices, "co", 3), rest), "Basis changed")
    centre, patch = ink_binding(obj, indices, uv)
    count, rim = shell_indices()
    print("Ink", MARK, "Sheet", centre, "WorkingFace patch", patch, "vertices")
    minimum, free_gap, margin = np.inf, np.inf, np.inf
    thickness_min, thickness_max = np.inf, 0.
    previous = velocity = None
    error = drift = edge_error = flex = 0.
    step, accel = np.zeros(2), np.zeros(2)
    visible = []
    digest = sha256()

    for frame in range(1, LAST+1):
        scene.frame_set(frame)
        graph = bpy.context.evaluated_depsgraph_get()
        tissue = obj.evaluated_get(graph)
        mesh, matrix = tissue.data, tissue.matrix_world
        local, world = positions(tissue)
        require(np.isfinite(world).all() and np.allclose(matrix.to_scale(), 1), "Invalid scale")
        require(all(np.array_equal(a, b) for a, b in zip(maps(mesh), (indices, uv, rest))),
                "Changed topology, UV or RestMM")
        digest.update(world.tobytes())
        if frame <= FREE:
            error = max(error, np.linalg.norm(world-stroke[frame-1], axis=1).max())
            require(error < 1e-5, "Original stroke changed")
        else:
            thickness = np.linalg.norm(local[:count]-local[count:2*count], axis=1)
            thickness_min = min(thickness_min, thickness.min())
            thickness_max = max(thickness_max, thickness.max())
            mid = (local[rim] + local[rim+count])/2
            rings = local[2*count:].reshape(3, len(rim), 3)
            edge_error = max(edge_error, abs(np.linalg.norm(rings-mid, axis=2)-0.11).max())
            require(abs(thickness-0.22).max() < 5e-5 and edge_error < 5e-5, "Rim stretched")
            flex = max(flex, np.linalg.norm(local[rim]-rest[rim], axis=1).max())

        check_surface(mesh)
        inverse = matrix.inverted()
        tree = BVHTree.FromObject(obj, graph)
        # Bound the entire inscribed cap, including where a triangle straddles the apex.
        gap = tree.find_nearest(inverse @ cap.matrix_world.translation)[3] - RADIUS
        minimum = min(minimum, gap)
        require(gap >= -1e-5, f"Hit cap by {-gap} mm")
        if frame > FREE:
            free_gap = min(free_gap, gap)
            require(gap > 4, "Insufficient clearance")

        # The ink is part of the actual mesh shader. The same UV must still
        # resolve to the original vertex, accessible from the working side.
        require(np.array_equal(ink_coordinates(tissue), centre), "Sliding ink")
        point, normal = mesh.vertices[MARK].co, mesh.vertices[MARK].normal
        hit, outward, face, _ = tree.ray_cast(point + 0.05*normal, -normal)
        require(hit is not None and MARK in mesh.polygons[face].vertices
                and outward.dot(normal) > 0.9, "Ink behind the working face")
        drift = max(drift, (hit-point).length)
        require(drift < 1e-5, "Ink off the surface")

        camera = scene.camera
        require(camera.data.type == "ORTHO", "Expected an orthographic camera")
        view = np.array(camera.matrix_world.inverted())
        projected = world @ view[:3, :3].T + view[:3, 3]
        pixels = projected[:, :2] * (WIDTH/camera.data.ortho_scale)
        margin = min(margin, (np.array([WIDTH, HEIGHT])/2 - abs(pixels)).min())
        require(margin > 0 and -projected[:, 2].min() < camera.data.clip_end
                and -projected[:, 2].max() > camera.data.clip_start, "Camera clipping")
        eye = (inverse @ camera.matrix_world).to_3x3() @ Vector((0, 0, 1))
        # Rays point towards the orthographic camera. Also exclude the support.
        radial = matrix @ point - cap.matrix_world.translation
        direction = camera.matrix_world.to_3x3() @ Vector((0, 0, 1))
        clear = radial.dot(direction) > 0 or radial.cross(direction).length > RADIUS
        if clear and normal.dot(eye) > 0 and tree.ray_cast(point + eye*0.001, eye)[0] is None:
            visible.append(frame)
        if frame >= HOLD:
            require(frame in visible and normal.dot(eye) > 0.7, "Target hidden at rest")

        pose = np.stack((local, world))
        if previous is not None:
            delta = pose - previous
            step = np.maximum(step, np.linalg.norm(delta, axis=2).max(1))
            if velocity is not None:
                accel = np.maximum(accel, np.linalg.norm(delta-velocity, axis=2).max(1))
            require(np.all(step < [1.8, 4]) and np.all(accel < [0.4, 0.7]), "Motion jump")
            if frame > HOLD:
                require(abs(delta).max() < 1e-6, "Unstable ending")
            velocity = delta
        previous = pose
        if frame % 24 == 0:
            print("Checked", frame, flush=True)

    require(flex > 4, "Rigid turn")
    require(visible[0] > FREE and visible == list(range(visible[0], LAST+1)),
            "The target disappeared after the reveal")
    print(f"Stroke error {error:.8f} mm, ink ray error {drift:.8f} mm")
    print(f"Min clearance {minimum:.8f} mm, after release {free_gap:.6f} mm")
    print(f"Thickness {thickness_min:.8f}..{thickness_max:.8f} mm, rim error {edge_error:.8f} mm")
    print(f"Maximum rim travel in tissue space {flex:.5f} mm")
    print(f"Step (local/world) {step}, second difference {accel}")
    print(f"Margin {margin:.3f} px, target visible from {visible[0]} ({len(visible)} frames)")
    print("RESULT PASS", LAST, "frames", digest.hexdigest())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--folder", type=Path, default=HERE)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background:
        parser.error("Use Blender -b")
    inspect(args.folder.resolve() / "flip.blend")
