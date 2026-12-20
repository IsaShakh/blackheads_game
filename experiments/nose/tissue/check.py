"""Audit one or compare two independently saved tissue.blend files with Blender -b."""
import argparse
import hashlib
from math import cos, radians
from pathlib import Path
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def check_surface(mesh):
    bm = bmesh.new()
    try:
        bm.from_mesh(mesh)
        bm.faces.ensure_lookup_table()
        if not all(e.is_contiguous for e in bm.edges) or not all(v.is_manifold for v in bm.verts):
            raise ValueError("Open, non-manifold or inconsistently wound tissue")
        if bm.calc_volume(signed=True) <= 0:
            raise ValueError("Inverted shell")
        tree = BVHTree.FromBMesh(bm)
        crossings = [(a, b) for a, b in tree.overlap(tree)
                     if a < b and set(bm.faces[a].verts).isdisjoint(bm.faces[b].verts)]
        if crossings:
            raise ValueError(f"{len(crossings)} intersecting face pairs, e.g. {crossings[:8]}")
    finally:
        bm.free()
    if any(t.area <= 0 for t in mesh.loop_triangles):
        raise ValueError("Degenerate triangle")


def inspect(path):
    if not path.is_file() or "FINISHED" not in bpy.ops.wm.open_mainfile(filepath=str(path)):
        raise ValueError(f"Cannot read {path}")
    scene = bpy.context.scene
    bpy.context.view_layer.update()
    units = scene.unit_settings
    if units.system != "METRIC" or abs(units.scale_length - 0.001) > 1e-9:
        raise ValueError("Expected millimetres")
    for frame, angle in enumerate((0, 45, 60), 1):
        scene.frame_set(frame)
        direction = scene.camera.matrix_world.to_3x3() @ Vector((0, 0, 1))
        if abs(direction.y + cos(radians(angle))) > 1e-6:
            raise ValueError(f"Unexpected camera angle at frame {frame}")
    obj = scene.objects["Tissue"]
    mesh = obj.data
    if obj.modifiers or not obj.matrix_world.is_identity:
        raise ValueError("Expected a mesh with applied transforms and no modifiers")
    if any(len(p.vertices) != 4 for p in mesh.polygons):
        raise ValueError("Expected all quads")
    check_surface(mesh)

    def members(name):
        index = obj.vertex_groups[name].index
        return [v.index for v in mesh.vertices if any(g.group == index and g.weight > 0 for g in v.groups)]

    centre, = members("Contact")
    working = members("WorkingFace")
    marker = scene.objects["Contact"]
    point = marker.matrix_world.translation
    axis = marker.matrix_world.to_3x3() @ Vector((0, 0, 1))
    if (centre not in working or point.length > 1e-6
            or (mesh.vertices[centre].co - point).length > 1e-6
            or axis.y > -0.99999 or mesh.vertices[centre].normal.dot(axis) < 0.999):
        raise ValueError("Contact must point out of the working face at the origin")
    hit, opposite, _, _ = obj.ray_cast(point - axis*0.001, -axis)
    if not hit or abs((opposite-point).length - obj["sheet_thickness_mm"]) > 1e-4:
        raise ValueError("Unexpected thickness at Contact")
    print(f"Thickness at Contact {(opposite-point).length:.5f} mm")
    xyz = np.empty((len(mesh.vertices), 3), dtype="<f4")
    mesh.vertices.foreach_get("co", xyz.ravel())
    if not np.isfinite(xyz).all() or xyz[:, 1].min() < -1e-6:
        raise ValueError(f"Invalid contact plane, minimum Y at {xyz[xyz[:, 1].argmin()]}")
    faces = np.empty((len(mesh.polygons), 4), dtype="<i4")
    mesh.loops.foreach_get("vertex_index", faces.ravel())
    uv = np.empty((len(mesh.loops), 2), dtype="<f4")
    mesh.uv_layers["Sheet"].uv.foreach_get("vector", uv.ravel())
    if not np.all((uv >= 0) & (uv <= 1)):
        raise ValueError("Sheet UVs outside the unit square")
    digest = hashlib.sha256(xyz.tobytes())
    digest.update(faces.tobytes())
    print(path, len(xyz), "vertices,", len(faces), "quads, geometry SHA256", digest.hexdigest())
    print("XYZ mm", tuple(obj.dimensions), "contact", centre, tuple(point))
    return dict(geometry=digest.hexdigest(), uv=hashlib.sha256(uv.tobytes()).hexdigest(),
                dimensions=tuple(obj.dimensions),
                centre=(centre, tuple(point), tuple(axis)), working=working)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("first", type=Path)
    parser.add_argument("second", type=Path, nargs="?")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background:
        parser.error("Use Blender in background mode")
    first = inspect(args.first.resolve())
    if args.second:
        if args.first.samefile(args.second):
            raise ValueError("Provide two different files")
        second = inspect(args.second.resolve())
        for key in first:
            if first[key] != second[key]:
                raise ValueError(f"Mismatch in {key}")
    print("RESULT PASS", "two matching builds" if args.second else "single build")


if __name__ == "__main__":
    main()
