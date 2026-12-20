"""Check the packed material, studio and registration against the accepted tissue."""
import argparse
import hashlib
from math import radians
from pathlib import Path
import sys
import tempfile

import bpy
import numpy as np
from mathutils import Matrix

HERE = Path(__file__).resolve().parent
sys.path[:0] = [str(HERE), str(HERE.parent)]
sys.dont_write_bytecode = True
from check import inspect
from fabric import SOURCE, SIDE, render


def studio():
    scene = bpy.context.scene
    result = {}
    for obj in scene.objects:
        if obj.type == "LIGHT":
            data = obj.data
            result[obj.name] = (obj.matrix_world.copy(), data.type, data.energy, data.size,
                                data.shape, tuple(data.color))
        if obj.type == "CAMERA" and obj.name != "Fold":
            data = obj.data
            result[obj.name] = (obj.matrix_world.copy(), data.lens, data.sensor_width,
                                data.shift_x, data.shift_y)
    bg = scene.world.node_tree.nodes["Background"]
    result["World"] = (tuple(bg.inputs["Color"].default_value), bg.inputs["Strength"].default_value,
                       scene.view_settings.view_transform, scene.view_settings.exposure)
    return result


def registration(obj, path):
    """Turn camera and cloth together. The unlit fibre pattern must stay in register."""
    scene = bpy.context.scene
    scene.timeline_markers.clear()
    scene.camera = scene.objects["Fold"]
    cam = scene.camera
    start = cam.matrix_world.copy()
    scene.render.resolution_x = scene.render.resolution_y = 320
    scene.cycles.samples = 8
    scene.cycles.use_denoising = False
    scene.view_settings.view_transform = "Raw"
    scene.render.dither_intensity = 0

    # Bypass lighting in memory, keeping the actual material's texture projection.
    nodes = obj.active_material.node_tree
    tex = next(n for n in nodes.nodes if n.type == "TEX_IMAGE")
    output = next(n for n in nodes.nodes if n.type == "OUTPUT_MATERIAL")
    unlit = nodes.nodes.new("ShaderNodeEmission")
    nodes.links.new(tex.outputs["Color"], unlit.inputs["Color"])
    nodes.links.new(unlit.outputs[0], output.inputs["Surface"])

    def snapshot(degrees):
        rotation = Matrix.Rotation(radians(degrees), 4, "Z")
        obj.matrix_world = rotation
        cam.matrix_world = rotation @ start
        bpy.context.view_layer.update()
        render(scene, path)
        image = bpy.data.images.load(str(path), check_existing=False)
        image.colorspace_settings.name = "Non-Color"
        rgba = np.empty(320*320*4, np.float32)
        image.pixels.foreach_get(rgba)
        bpy.data.images.remove(image)
        # Exclude the silhouette and studio background. G is fibre density.
        return rgba.reshape(320, 320, 4)[80:240, 110:270, 1]

    reference = snapshot(0)
    if reference.std() < 0.02:
        raise ValueError("No visible fibre contrast")
    for degrees in (-14, 14):
        test = snapshot(degrees)
        correlation = np.corrcoef(reference.ravel(), test.ravel())[0, 1]
        print(f"Fibre correlation at {degrees:+} degrees: {correlation:.6f}")
        if not correlation > 0.99:
            raise ValueError("Fibre pattern changed with rigid rotation")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--folder", type=Path, default=HERE)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background:
        parser.error("Use Blender -b")
    baseline = inspect(SOURCE)
    original_studio = studio()
    actual = inspect(args.folder.resolve() / "tissue-fabric.blend")
    if baseline != actual or studio() != original_studio:
        raise ValueError("The model or original studio changed")
    obj = bpy.context.scene.objects["Tissue"]
    rest = np.empty(len(obj.data.vertices)*3, np.float32)
    obj.data.attributes["RestMM"].data.foreach_get("vector", rest)
    xyz = np.empty_like(rest)
    obj.data.vertices.foreach_get("co", xyz)
    if not np.array_equal(rest, xyz):
        raise ValueError("RestMM must match every point on the neutral model")
    image = bpy.data.images["Nonwoven"]
    if not image.packed_file or tuple(image.size) != (SIDE, SIDE) or not image.colorspace_settings.is_data:
        raise ValueError("Missing or invalid fibre texture")
    print("Packed map SHA256", hashlib.sha256(image.packed_file.data).hexdigest())
    with tempfile.TemporaryDirectory() as directory:
        registration(obj, Path(directory) / "fibres.png")
    print("RESULT PASS material, studio, mesh and rigid rotation")


if __name__ == "__main__":
    main()
