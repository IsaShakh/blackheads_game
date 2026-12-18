"""Check a delivered FBX against the open nose.blend with Blender's native importer."""
import argparse
import hashlib
import json
from pathlib import Path
import sys

import bpy
import numpy as np
from mathutils import Matrix

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from check_scene import TARGETS, coordinates
from check_skin import sample

FACE = HERE.parents[1] / "Game/Assets/Blackheads/Face"
# FBX is right-handed Y-up. Blender's native reader restores Z-up.
# Undo the half turn around Z used for Unity's FBX X-axis conversion.
RESTORE = Matrix.Diagonal((-1000., -1000., 1000., 1.))


def corners(mesh):
    indices = np.empty(len(mesh.loops), dtype=np.int32)
    mesh.loops.foreach_get("vertex_index", indices)
    uv = np.empty((len(indices), 2), dtype="f")
    mesh.uv_layers.active.uv.foreach_get("vector", uv.ravel())
    normals = np.empty((len(indices), 3), dtype="f")
    mesh.corner_normals.foreach_get("vector", normals.ravel())
    return indices, uv, normals


def check_units(fbx):
    from io_scene_fbx import parse_fbx
    root, _ = parse_fbx.parse(str(fbx))
    settings = next(e for e in root.elems if e.id == b"GlobalSettings")
    props = next(e for e in settings.elems if e.id == b"Properties70")
    values = {e.props[0]: e.props[-1] for e in props.elems}
    # FBX expresses a file unit in centimetres. 100 means one metre.
    assert values[b"UnitScaleFactor"] == 100
    assert values[b"UpAxis"] == 1 and values[b"UpAxisSign"] == 1
    assert values[b"CoordAxis"] == 0 and values[b"CoordAxisSign"] == 1
    assert values[b"FrontAxis"] == 2 and values[b"FrontAxisSign"] == 1


def compare(folder):
    source = bpy.context.scene
    original = source.objects["Nose_Game"]
    mesh = original.data
    data = json.loads((folder / "Anchors.json").read_text(encoding="utf-8"))
    assert data["mesh"] == original.name and data["meshVersion"] == original["geometry_sha256"]
    assert data["units"] == "m" and data["space"] == "head-local"
    assert (data["right"], data["up"], data["outward"]) == ("+X", "+Y", "-Z")
    assert [a["name"] for a in data["anchors"]] == list(TARGETS)
    for name in ("Albedo", "Normal", "Surface", "Zones", "MicroHeight"):
        path = Path("Maps", name + ".png")
        assert (folder / path).read_bytes() == (Path(bpy.data.filepath).parent / path).read_bytes(), name

    # Import in isolation, keeping the original mesh for per-corner comparisons.
    temp = bpy.data.scenes.new("FBX check")
    bpy.context.window.scene = temp
    expected = {"Nose_Game", "ScaleA", "ScaleB", *TARGETS, *("Plug_" + n for n in TARGETS)}
    for name in expected:
        if name in source.objects:
            source.objects[name].name = "Source." + name
    fbx = folder / "Nose.fbx"
    check_units(fbx)
    assert bpy.data.filepath.encode() not in fbx.read_bytes(), "Local path in FBX"
    assert "FINISHED" in bpy.ops.wm.fbx_import(filepath=str(fbx), use_anim=False, import_colors="LINEAR")
    bpy.context.view_layer.update()
    objects = temp.objects
    assert set(objects.keys()) == expected, list(objects.keys())
    marker = objects["ScaleB"].matrix_world.translation - objects["ScaleA"].matrix_world.translation
    print(f"FBX markers {marker.length:.9f} m")
    assert abs(marker.length - .01) < .00001 and marker.x < 0
    imported = objects["Nose_Game"]
    restored = imported.data
    assert not restored.shape_keys and len(restored.vertices) == len(mesh.vertices) == 24613
    assert len(restored.polygons) == len(mesh.polygons) == 48638
    restored.transform(RESTORE @ imported.matrix_world)
    imported.matrix_world = Matrix.Identity(4)
    restored.update()
    bpy.context.view_layer.update()
    before = coordinates(mesh)
    after = coordinates(restored)
    ids, uv, normals = corners(mesh)
    ids2, uv2, normals2 = corners(restored)
    assert np.array_equal(ids, ids2), "Triangle order changed"
    error = np.linalg.norm(before - after, axis=1).max()
    drift = np.linalg.norm(uv - uv2, axis=1).max() * 2048
    dot = (normals * normals2).sum(axis=1).min()
    print(f"Max delta {error:.8f} mm, UV {drift:.6f} px, min normal dot {dot:.8f}")
    assert error < .001 and drift < .02 and dot > .9999
    parts = [(original, imported)]
    for a in data["anchors"]:
        name = a["name"]
        identifier, x, z = TARGETS[name]
        assert a["id"] == identifier
        pos, hit_uv = sample(imported, (x, -50, z), (0, 1, 0))
        normal = source.objects["Source." + name].matrix_world.to_3x3().col[2]
        np.testing.assert_allclose([a["position"][k] for k in "xyz"], [pos.x/1000, pos.z/1000, pos.y/1000], atol=1e-8)
        np.testing.assert_allclose([a["normal"][k] for k in "xyz"], [normal.x, normal.z, normal.y], atol=1e-6)
        np.testing.assert_allclose([a["uv"][k] for k in "xy"], hit_uv[:2], atol=1e-6)
        assert (RESTORE @ objects[name].matrix_world.translation - pos).length < .001, name
        plug = objects["Plug_" + name]
        assert len(plug.data.color_attributes) and not plug.data.shape_keys
        basis = source.objects["Plug." + name]
        pigment = basis.data.color_attributes["Pigment"].data
        imported_colors = plug.data.color_attributes["Pigment"].data
        expected = np.array([pigment[loop.vertex_index].color[:] for loop in plug.data.loops])
        colors = np.array([item.color[:] for item in imported_colors])
        # Native FBX import quantizes the per-corner values to byte colors.
        np.testing.assert_allclose(colors, expected, atol=.005)
        plug.data.transform(basis.matrix_world.inverted() @ RESTORE @ plug.matrix_world)
        plug.matrix_world = basis.matrix_world
        np.testing.assert_allclose(coordinates(basis.data), coordinates(plug.data), atol=.0001)
        parts.append((basis, plug))
    print("PASS: Blender FBX round trip, anchors and five maps, SHA256", hashlib.sha256(fbx.read_bytes()).hexdigest())
    return source, parts


def render_fbx(source, parts, folder, optix):
    """Reapply reference materials in memory to isolate changes in shape and UV."""
    from build import ANGLES, use_optix
    from review import render
    bpy.context.window.scene = source
    if optix:
        use_optix(source)
    for basis, imported in parts:
        source.collection.objects.link(imported)
        basis.animation_data_clear()
        basis.hide_render = True
        imported.data.materials.append(basis.active_material)
    folder.mkdir(parents=True, exist_ok=True)
    for frame, angle in enumerate(ANGLES, 1):
        source.frame_set(frame)
        render(folder / f"fbx-{angle:02d}.png")


if __name__ == "__main__":
    if not bpy.app.background or not bpy.data.filepath:
        raise RuntimeError("Run in background with nose.blend")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--face", type=Path, default=FACE)
    parser.add_argument("--views", type=Path, help="Render the imported FBX with the original Blender materials")
    parser.add_argument("--optix", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    scene, pairs = compare(args.face.resolve())
    if args.views:
        render_fbx(scene, pairs, args.views.resolve(), args.optix)
