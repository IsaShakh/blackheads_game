"""One triangulated UV patch fitted to the accepted sculpt, in millimetres."""
import hashlib

import bmesh
import bpy
import numpy as np
from mathutils.bvhtree import BVHTree

import sculpt


def make_game_mesh(scene, high):
    tree = BVHTree.FromObject(high, bpy.context.evaluated_depsgraph_get())
    # Keep both alar rims, the crease and the bridge dense. Trim only the
    # periphery outside the three cameras so projection stays on the sculpt.
    vertices, faces = sculpt.surface(.76, 2.8, (69, 44, 64))
    points = np.array([tree.find_nearest(v)[0][:] for v in vertices], dtype="f")
    mesh = bpy.data.meshes.new("Nose_Game")
    mesh.from_pydata(points.tolist(), [], faces.tolist())
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.triangulate(bm, faces=list(bm.faces), quad_method="BEAUTY")
    if any(not e.is_boundary and not (e.is_manifold and e.is_contiguous) for e in bm.edges):
        raise ValueError("Invalid edges on the game surface")
    # Only cut inside the two vestibules. The crease and the entire visible
    # cheek share the same island, including the underside of each wing.
    bm.faces.index_update()
    centres = np.array([face.calc_center_median()[:] for face in bm.faces])
    x, y, z = centres.T
    inside = sculpt.anatomy(x, -y, z, masks=True)[0] > .29
    for edge in bm.edges:
        if len(edge.link_faces) == 2:
            a, b = edge.link_faces
            edge.seam = bool(inside[a.index] != inside[b.index])
    bm.to_mesh(mesh)
    bm.free()
    mesh.shade_smooth()
    mesh.update()
    if mesh.validate() or len(mesh.loops) != 3 * len(mesh.polygons):
        raise ValueError("Invalid triangulation")

    obj = bpy.data.objects.new(mesh.name, mesh)
    scene.collection.objects.link(obj)
    bpy.ops.object.select_all(action="DESELECT")
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    mesh.uv_layers.new(name="Surface")
    bpy.ops.object.mode_set(mode="EDIT")
    try:
        bpy.ops.mesh.select_all(action="SELECT")
        result = bpy.ops.uv.unwrap(method="ANGLE_BASED", fill_holes=True,
                                   margin_method="FRACTION", margin=.005)
        if "FINISHED" not in result:
            raise RuntimeError("Cannot unwrap the game mesh")
    finally:
        bpy.ops.object.mode_set(mode="OBJECT")

    index = np.empty(len(mesh.loops), dtype=np.int32)
    mesh.loops.foreach_get("vertex_index", index)
    uv = np.empty((len(index), 2), dtype="f")
    mesh.uv_layers.active.uv.foreach_get("vector", uv.ravel())
    # Mild radial expansion around the tip before packing redistributes
    # texels from the outside of the cheek to the working area.
    pivot = uv[points[index, 1].argmin()].copy()
    uv -= pivot
    uv /= 1 + .76 * np.linalg.norm(uv, axis=1, keepdims=True)
    uv -= uv.min(axis=0)
    uv *= .98 / uv.max()
    uv += .5 * (1 - uv.max(axis=0))
    mesh.uv_layers.active.uv.foreach_set("vector", uv.ravel())
    mesh.update()
    a, b, c = uv.reshape(-1, 3, 2).transpose(1, 0, 2)
    area = ((b-a)[:, 0]*(c-a)[:, 1] - (b-a)[:, 1]*(c-a)[:, 0]) / 2
    if not np.isfinite(uv).all() or uv.min() < 0 or uv.max() > 1 or np.any(area <= 0):
        raise ValueError("Invalid, folded or empty UV triangle")
    centres = points[index].reshape(-1, 3, 3).mean(axis=1)
    error = [tree.find_nearest(p)[3] for p in centres]
    print(f"Game: {len(points)} vertices, {len(area)} tris, UV {area.sum():.1%}, "
          f"centre error p95 {np.percentile(error, 95):.4f} mm, max {max(error):.4f} mm", flush=True)
    obj["geometry_sha256"] = hashlib.sha256(points.tobytes() + index.tobytes()).hexdigest()
    return obj
