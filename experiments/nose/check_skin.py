"""Blender background checks for the saved skin asset, without modifying it."""
from pathlib import Path
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.geometry import barycentric_transform
from mathutils.bvhtree import BVHTree

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.dont_write_bytecode = True
import sculpt


def check_geometry(mesh):
    bm = bmesh.new()
    bm.from_mesh(mesh)
    assert all(len(f.verts) == 3 and f.calc_area() > 0 for f in bm.faces)
    assert all(e.is_boundary or (e.is_contiguous and e.is_manifold) for e in bm.edges)
    assert len(bm.verts) - len(bm.edges) + len(bm.faces) == 1
    tree = BVHTree.FromBMesh(bm)
    bm.faces.ensure_lookup_table()
    for i, j in tree.overlap(tree):
        if i < j:
            assert not set(bm.faces[i].verts).isdisjoint(bm.faces[j].verts), (i, j)
    bm.free()

    bpy.ops.object.mode_set(mode="EDIT")
    try:
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.select_overlap(extend=False)
    finally:
        bpy.ops.object.mode_set(mode="OBJECT")
    assert not any(face.select for face in mesh.polygons), "Overlapping UV triangles"


def load_pixels(name):
    image = bpy.data.images[name + ".png"]
    path = Path(bpy.path.abspath(image.filepath))
    assert image.filepath.startswith("//") and path.parent.name == "Maps" and path.is_file()
    assert image.colorspace_settings.name == ("sRGB" if name == "Albedo" else "Non-Color")
    size = 512 if name == "MicroHeight" else 2048
    assert tuple(image.size) == (size, size)
    pixels = np.empty((size, size, 4), dtype="f")
    image.pixels.foreach_get(pixels.ravel())
    assert np.isfinite(pixels).all() and np.ptp(pixels[:, :, 0]) > .05
    return pixels


def sample(obj, origin, direction):
    hit, p, _, index = obj.ray_cast(origin, direction)
    assert hit
    face = obj.data.polygons[index]
    tri = [obj.data.vertices[i].co for i in face.vertices]
    uvs = [obj.data.uv_layers.active.uv[i].vector.to_3d() for i in face.loop_indices]
    return p, barycentric_transform(p, *tri, *uvs)


def check_skin():
    scene = bpy.context.scene
    obj = scene.objects["Nose_Game"]
    assert scene.objects["Nose"].hide_render and not obj.hide_render
    assert abs(scene.unit_settings.scale_length - .001) < 1e-8
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    mesh = obj.data
    check_geometry(mesh)
    load_pixels("MicroHeight")
    load_pixels("Surface")
    assert load_pixels("Normal")[:, :, 2].min() >= .5, "Inverted normals"
    assert load_pixels("Albedo")[:, :, :3].min() > .005, "Black in clean skin"
    mask = load_pixels("Zones")[:, :, 0]

    # Sample the inner walls, including both sides of the head.
    centres = np.array([face.center[:] for face in mesh.polygons])
    x, y, z = centres.T
    inner = sculpt.anatomy(x, -y, z, masks=True)[0] > .3
    uv = np.empty((len(mesh.loops), 2), dtype="f")
    mesh.uv_layers.active.uv.foreach_get("vector", uv.ravel())
    pixels = (uv.reshape(-1, 3, 2).mean(axis=1)[inner]*2048).astype(int)
    assert inner.any() and mask[pixels[:, 1], pixels[:, 0]].max() < .5

    # Compare UV hits under each camera at fixed surface points (millimetres).
    for x, z in ((0, 16), (0, 1), (12, 0)):
        p, uv0 = sample(obj, (x, -50, z), (0, 1, 0))
        allowed = mask[int(uv0.y*2048), int(uv0.x*2048)]
        errors = []
        for frame in (1, 2, 3):
            scene.frame_set(frame)
            camera = scene.camera.location
            q, uv1 = sample(obj, camera, (p-camera).normalized())
            assert (p-q).length < .001, "Occluded sample"
            errors.append((uv0-uv1).length * 2048)
        print(f"({x}, {z}) mask {allowed:.3f}, max UV drift {max(errors):.5f} px")
        assert allowed > .5 and max(errors) < .02
    print(f"PASS: {len(mesh.polygons)} triangles, {inner.sum()} inner wall samples")


if __name__ == "__main__":
    check_skin()
