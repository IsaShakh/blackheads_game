"""Build the skin study (or the accepted clay reference) in Blender 5.2 LTS."""
import argparse
import hashlib
from math import cos, radians, sin
from pathlib import Path
import sys

import bpy
import numpy as np
from mathutils import Vector

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
import sculpt
from bake import make_maps
from game_mesh import make_game_mesh
from pores import make_pores
from skin import skin_material

ANGLES = (0, 45, 60)
TARGET = Vector((0, -11, 7))


def make_nose(scene):
    vertices, faces = sculpt.surface()
    if not np.isfinite(vertices).all():
        raise ValueError("Non-finite coordinates in the surface")
    mesh = bpy.data.meshes.new("Nose and cheek")
    mesh.from_pydata(vertices.tolist(), [], faces.tolist())
    if mesh.validate(verbose=True):
        raise ValueError("Blender had to repair the generated mesh")
    mesh.shade_smooth()
    mesh.update()
    # A saddle in the sampled surface can put four faces on one edge.
    # The outer border of the cheek patch is intentionally open.
    edge_ids = np.empty(len(mesh.loops), dtype=np.int32)
    mesh.loops.foreach_get("edge_index", edge_ids)
    incidence = np.bincount(edge_ids, minlength=len(mesh.edges))
    if np.any((incidence == 0) | (incidence > 2)):
        raise ValueError("Invalid edge incidence, check the voxel spacing at the nostril rim")
    nose = bpy.data.objects.new("Nose", mesh)
    scene.collection.objects.link(nose)
    clay = bpy.data.materials.new("Matte grey")
    shader = clay.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Base Color"].default_value = (0.36, 0.36, 0.36, 1)
    shader.inputs["Roughness"].default_value = 0.68
    mesh.materials.append(clay)
    digest = hashlib.sha256(vertices.astype("<f4").tobytes())
    digest.update(faces.astype("<i4").tobytes())
    print(f"Nose: {len(vertices)} vertices, {len(faces)} quads, SHA256 {digest.hexdigest()}", flush=True)
    return nose


def place(scene, data, location):
    obj = bpy.data.objects.new(data.name, data)
    scene.collection.objects.link(obj)
    obj.location = location
    obj.rotation_euler = (TARGET - obj.location).to_track_quat("-Z", "Y").to_euler()
    return obj


def studio(scene, size, samples):
    # All coordinates including light sizes and camera distance are in millimetres.
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 0.001
    scene.unit_settings.length_unit = "MILLIMETERS"
    scene.render.engine = "CYCLES"
    scene.cycles.samples = samples
    scene.cycles.seed = 0
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 3
    scene.render.resolution_x = scene.render.resolution_y = size
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.exposure = 0
    scene.world = bpy.data.worlds.new("Studio")
    scene.world.color = (0.09, 0.105, 0.13)
    for name, pos, power, diameter in (
        ("Key", (-82, -70, 105), 570000, 84),
        ("Fill", (102, -70, 50), 145000, 88),
        ("Bounce", (0, -66, -65), 12500, 115),
        ("Rim", (70, 32, 80), 380000, 70),
    ):
        light = bpy.data.lights.new(name, "AREA")
        light.shape = "DISK"
        light.size = diameter
        light.energy = power
        place(scene, light, pos)

    scene.frame_start, scene.frame_end = 1, len(ANGLES)
    for frame, angle in enumerate(ANGLES, 1):
        camera = bpy.data.cameras.new(f"View {angle:02d}")
        camera.lens = 90
        camera.clip_start, camera.clip_end = 1, 1000
        camera.display_size = 8
        az = radians(angle)
        position = TARGET + Vector((sin(az), -cos(az), -0.11)).normalized() * 146
        obj = place(scene, camera, position)
        scene.timeline_markers.new(obj.name, frame=frame).camera = obj
    scene.frame_set(1)


def use_optix(scene):
    prefs = bpy.context.preferences.addons["cycles"].preferences
    prefs.compute_device_type = "OPTIX"
    devices = prefs.get_devices_for_type("OPTIX")
    if not any(d.type == "OPTIX" for d in devices):
        raise RuntimeError("No OptiX GPU available. Run without --optix for CPU rendering.")
    for device in devices:
        device.use = device.type == "OPTIX"
    scene.cycles.device = "GPU"


def build(output, size, samples, clay, optix):
    if not bpy.app.background:
        raise RuntimeError("Run in background mode (-b) to preserve the open workspace")
    if size < 4 or samples < 1:
        raise ValueError("Expected a size of at least 4 px and at least one sample")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    studio(scene, size, samples)
    nose = make_nose(scene)
    if not clay:
        high = nose
        nose = make_game_mesh(scene, high)
        material = bpy.data.materials.new("Skin")
        nose.data.materials.append(material)
        make_maps(scene, high, nose, output / "Maps")
        skin_material(material, output / "Maps")
        for image in bpy.data.images:
            if image.source == "FILE" and image.filepath:
                image.filepath = "//Maps/" + Path(image.filepath).name
        make_pores(scene, nose)
    else:
        bpy.context.view_layer.objects.active = nose
    for area in bpy.context.screen.areas:
        if area.type == "VIEW_3D":
            view = area.spaces.active
            view.region_3d.view_location = TARGET
            view.region_3d.view_distance = 85
            view.region_3d.view_perspective = "CAMERA"
            view.overlay.show_overlays = False
            if not clay:
                view.shading.type = "MATERIAL"

    views = output / "views"
    views.mkdir(parents=True, exist_ok=True)
    scene.render.filepath = "//views/"
    filename = "clay.blend" if clay else "nose.blend"
    result = bpy.ops.wm.save_as_mainfile(filepath=str(output / filename), compress=True,
                                         relative_remap=False)
    if "FINISHED" not in result:
        raise RuntimeError("Could not save nose.blend")
    if optix:
        use_optix(scene)
    prefix = "nose" if clay else "pores"
    for frame, angle in enumerate(ANGLES, 1):
        scene.frame_set(frame)
        if scene.camera.name != f"View {angle:02d}":
            raise RuntimeError(f"Wrong active camera at frame {frame}")
        scene.render.filepath = str(views / f"{prefix}-{angle:02d}.png")
        if "FINISHED" not in bpy.ops.render.render(write_still=True):
            raise RuntimeError(f"Failed to render {angle} degrees")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=HERE)
    parser.add_argument("--size", type=int, default=1024)
    parser.add_argument("--samples", type=int, default=48)
    parser.add_argument("--optix", action="store_true", help="Render stills on an NVIDIA GPU")
    parser.add_argument("--clay", action="store_true", help="Only rebuild the grey A0.2 reference")
    parser.add_argument("--face", type=Path, help="Also export the rest mesh and maps to this directory")
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    if args.clay and args.face:
        parser.error("--face requires the game mesh, omit --clay")
    build(args.output.resolve(), args.size, args.samples, args.clay, args.optix)
    if args.face:
        from export_face import export_face
        export_face(args.face.resolve())
