"""Bake the sculpt in the final tangent basis. All distances are millimetres."""
import bpy
import numpy as np

import skin_maps


def bake(scene, high, low, kind, size, samples):
    # The 0.27 mm cage includes the 0.205 mm largest measured centre error.
    # Limit the ray to the near surface, especially around the nostril lip.
    scene.cycles.samples = samples
    selected = kind == "NORMAL"
    high.hide_render = not selected
    bpy.ops.object.select_all(action="DESELECT")
    high.select_set(selected)
    low.select_set(True)
    bpy.context.view_layer.objects.active = low
    nodes = low.active_material.node_tree.nodes
    target = nodes.new("ShaderNodeTexImage")
    image = bpy.data.images.new(kind, size, size, float_buffer=True, alpha=False)
    image.colorspace_settings.name = "Non-Color"
    target.image = image
    target.select = True
    nodes.active = target
    result = bpy.ops.object.bake(type=kind, target="IMAGE_TEXTURES", use_clear=True,
                                 use_selected_to_active=selected, normal_space="TANGENT",
                                 cage_extrusion=.27, max_ray_distance=.56,
                                 margin=12, margin_type="EXTEND")
    if "FINISHED" not in result:
        raise RuntimeError(f"Could not bake {kind}")
    pixels = np.empty((size, size, 4), dtype="f")
    image.pixels.foreach_get(pixels.ravel())
    nodes.remove(target)
    bpy.data.images.remove(image)
    return pixels[:, :, :3]


def write_map(folder, name, rgb, precise=False):
    # Store channel values verbatim, including already encoded sRGB albedo.
    size = rgb.shape[0]
    image = bpy.data.images.new(name, size, size, alpha=False, float_buffer=precise)
    image.colorspace_settings.name = "Non-Color"
    pixels = np.ones((size, size, 4), dtype="f")
    pixels[:, :, :3] = np.clip(rgb, 0, 1)
    image.pixels.foreach_set(pixels.ravel())
    image.file_format = "PNG"
    image.filepath_raw = str(folder / (name + ".png"))
    image.save()
    bpy.data.images.remove(image)


def make_maps(scene, high, low, folder):
    size = 2048
    folder.mkdir(exist_ok=True, parents=True)
    fields, covered = skin_maps.raster(low.data, size)
    color, roughness = skin_maps.pigment(fields)
    write_map(folder, "Albedo", color)
    write_map(folder, "Zones", fields[..., :3])
    write_map(folder, "MicroHeight", skin_maps.micro_height()[..., None], precise=True)
    print("Baking tangent normals", flush=True)
    samples = scene.cycles.samples
    normals = bake(scene, high, low, "NORMAL", size, 16)
    n = 2*normals[covered]-1
    inverted = np.mean(n[:, 2] < 0)
    flat = np.mean(np.all(n == [0, 0, 1], axis=1))
    print(f"Normal bake: inverted {inverted:.4%}, exactly flat {flat:.4%}", flush=True)
    if not np.isfinite(n).all() or inverted > .002 or flat > .02:
        raise ValueError("Check normal projection on the nostrils")
    write_map(folder, "Normal", normals, precise=True)
    print("Baking occlusion", flush=True)
    scene.world.light_settings.distance = 5
    ao = bake(scene, high, low, "AO", size, 32)[:, :, 0]
    scene.cycles.samples = samples
    if np.ptp(ao[covered]) < .1:
        raise ValueError("Empty occlusion bake")
    for axis in (0, 1, 0, 1):
        ao = .25 * (np.roll(ao, 1, axis) + 2*ao + np.roll(ao, -1, axis))
    write_map(folder, "Surface", np.stack((ao, roughness, fields[..., 4]), axis=2))
    high.hide_render = True
    high.hide_set(True)
