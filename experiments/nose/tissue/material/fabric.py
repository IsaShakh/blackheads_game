"""Blender 5.2 material study on the accepted tissue. Scene coordinates are mm."""
import argparse
from pathlib import Path
import sys

import bpy
import numpy as np

HERE = Path(__file__).resolve().parent
SOURCE = HERE.parent / "tissue.blend"
SIDE = 1024
TILE_MM = 10.24
SEED = 202


def paper():
    """Draw tapered, curved fibres into a periodic field with subpixel sampling."""
    rng = np.random.default_rng(SEED)
    freq = np.fft.fftfreq(SIDE)**2
    radius2 = freq[:, None] + freq[None, :]

    def blur(a, sigma):
        kernel = np.exp(-2*np.pi**2 * sigma**2 * radius2)
        return np.fft.ifft2(np.fft.fft2(a)*kernel).real

    def strands(count, length, width):
        # Dimensions in hundredths of a millimetre. Give each strand a gentle curl.
        def sample(lo, hi):
            return rng.uniform(lo, hi, (count, 1))

        t = np.linspace(-0.5, 0.5, 2*length+1)
        angle = sample(0, 2*np.pi)
        along = t * sample(0.5*length, length)
        bend = sample(-0.87, 0.87)*along*t + sample(0.6, 2.7)*np.sin(8*t + sample(0, 6.28))
        x = sample(0, SIDE) + np.cos(angle)*along - np.sin(angle)*bend
        y = sample(0, SIDE) + np.sin(angle)*along + np.cos(angle)*bend
        strength = sample(0.3, 1.0)*np.cos(np.pi*t)**0.6
        field = np.zeros((SIDE, SIDE))
        # Bilinear splats wrap across the four edges, including corners.
        for dx in (0, 1):
            for dy in (0, 1):
                ix = np.floor(x).astype(int) + dx
                iy = np.floor(y).astype(int) + dy
                weight = strength * (1-abs(x-ix)) * (1-abs(y-iy))
                np.add.at(field, (iy % SIDE, ix % SIDE), weight)
        return blur(field, width)

    def standard(a):
        return (a - a.mean()) / a.std()

    pulp = standard(strands(13800, 54, 0.98))
    threads = standard(strands(3000, 127, 1.28))
    flecks = standard(blur(rng.normal(size=pulp.shape), 4))
    surface = 0.52*pulp + 0.75*threads + 0.39*flecks
    rgba = np.ones((SIDE, SIDE, 4), dtype=np.float32)
    rgba[:, :, 0] = 0.44 + 0.36*np.tanh(surface*0.68)
    rgba[:, :, 1] = 0.48 + 0.39*np.tanh((threads + pulp*0.44)*0.7)
    rgba[:, :, 2] = 0.5 + 0.22*np.tanh(flecks)
    image = bpy.data.images.new("Nonwoven", SIDE, SIDE, alpha=False, is_data=True)
    image.pixels.foreach_set(rgba.ravel())
    image.update()
    image.pack()
    return image


def material(obj):
    """Sample in the undeformed sheet's local space, including across UV cuts."""
    rest = obj.data.attributes.new("RestMM", "FLOAT_VECTOR", "POINT")
    xyz = np.empty(len(obj.data.vertices)*3, np.float32)
    obj.data.vertices.foreach_get("co", xyz)
    rest.data.foreach_set("vector", xyz)
    mat = bpy.data.materials.new("Cotton")
    tree = mat.node_tree
    tree.nodes.clear()

    def node(kind, x, y, label=""):
        n = tree.nodes.new("ShaderNode"+kind)
        n.location = x, y
        n.label = label
        return n

    def link(source, n, socket):
        tree.links.new(source, n.inputs[socket])

    def gain(source, scale, bias, x, y, label):
        n = node("Math", x, y, label)
        n.operation = "MULTIPLY_ADD"
        link(source, n, 0)
        n.inputs[1].default_value = scale
        n.inputs[2].default_value = bias
        return n.outputs[0]

    coords = node("Attribute", -1290, 0, "Rest position in mm")
    coords.attribute_name = rest.name
    tile = node("VectorMath", -1060, 0, "One repeat in mm")
    tile.operation = "SCALE"
    tile.inputs["Scale"].default_value = 1/TILE_MM
    link(coords.outputs["Vector"], tile, 0)
    tex = node("TexImage", -820, 0, "Relief / fibres / density")
    tex.image = paper()
    tex.projection = "BOX"
    tex.projection_blend = 0.95
    link(tile.outputs[0], tex, "Vector")
    channels = node("SeparateColor", -480, 0)
    link(tex.outputs[0], channels, 0)
    # Broader variations in fibre density break up the repeating fine grain.
    noise = node("TexNoise", -820, 430, "Soft pressed clumps")
    noise.inputs["Scale"].default_value = 2.6
    noise.inputs["Detail"].default_value = 3.0
    link(coords.outputs["Vector"], noise, "Vector")
    height = node("Math", -210, -160, "Uncompressed surface")
    height.operation = "MULTIPLY_ADD"
    link(noise.outputs["Fac"], height, 0)
    height.inputs[1].default_value = 1.35
    link(channels.outputs[0], height, 2)
    bump = node("Bump", 60, -150, "Fine relief in mm")
    bump.inputs["Strength"].default_value = 0.7
    bump.inputs["Distance"].default_value = 0.028
    link(height.outputs[0], bump, "Height")
    value = node("Math", -210, 460, "Fibre clusters")
    value.operation = "MULTIPLY_ADD"
    link(noise.outputs["Fac"], value, 0)
    value.inputs[1].default_value = 0.87
    link(channels.outputs[1], value, 2)
    tint = node("VectorMath", 20, 480, "Unbleached white")
    tint.operation = "SCALE"
    tint.inputs[0].default_value = (1, 0.967, 0.89)
    link(gain(value.outputs[0], 0.37, 0.39, -210, 220, "Diffuse level"), tint, "Scale")
    shader = node("BsdfPrincipled", 350, 420, "Nonwoven sheet")
    link(tint.outputs[0], shader, "Base Color")
    link(gain(channels.outputs[2], 0.23, 0.59, 60, 110, "Roughness"), shader, "Roughness")
    link(bump.outputs[0], shader, "Normal")
    shader.inputs["IOR"].default_value = 1.43
    shader.inputs["Sheen Weight"].default_value = 0.44
    shader.inputs["Sheen Roughness"].default_value = 0.68
    shader.inputs["Diffuse Roughness"].default_value = 0.2
    link(shader.outputs[0], node("OutputMaterial", 700, 420), "Surface")
    return mat


def fold_camera(scene):
    """Keep the 45 degree viewpoint, close in on the pleat at the left edge."""
    cam = scene.objects["View 45"]
    obj = cam.copy()
    obj.data = cam.data.copy()
    obj.name = obj.data.name = "Fold"
    obj.data.lens = 285
    obj.data.shift_x, obj.data.shift_y = -0.65, 0.36
    cam.users_collection[0].objects.link(obj)
    obj.hide_set(True)
    scene.frame_end = 5
    scene.timeline_markers.new(obj.name, frame=5).camera = obj


def render(scene, path):
    scene.render.filepath = str(path)
    if "FINISHED" not in bpy.ops.render.render(write_still=True):
        raise RuntimeError(f"Cannot render {path}")


def pairs(scene, views, size):
    """Two columns with identical cameras. The edge reference comes from A2.0.1."""
    side, margin = 650, 6
    step = side + margin
    scene.render.resolution_x = 2*side + margin
    scene.render.resolution_y = 2*side + margin + 80
    scene.render.use_sequencer = True
    scene.view_settings.view_transform = "Standard"
    strips = scene.sequence_editor_create().strips
    base = strips.new_effect("Background", "COLOR", 1, 1, length=1)
    base.color = (0.017, 0.029, 0.047)
    for column, title in enumerate(("Нейтральная модель", "Материал ткани")):
        label = strips.new_effect(title, "TEXT", 6+column, 1, length=1)
        label.text = title
        label.font_size = 34
        label.location = (column+0.5)/2, 1-40/scene.render.resolution_y
        label.anchor_x = "CENTER"
        label.anchor_y = "CENTER"
        label.use_shadow = False
        label.blend_type = "ALPHA_OVER"
    images = [SOURCE.parent / "views" / "tissue-edge.png", views / "fabric-edge.png",
              views / "neutral-fold.png", views / "fabric-fold.png"]
    for i, path in enumerate(images):
        if not path.is_file():
            raise FileNotFoundError(path)
        strip = strips.new_image(path.name, str(path), i+2, 1)
        strip.transform.scale_x = strip.transform.scale_y = side / (1200 if i == 0 else size)
        strip.transform.offset_x = (i%2 - 0.5)*step
        strip.transform.offset_y = (0.5 - i//2)*step - 40
        strip.blend_type = "ALPHA_OVER"
    scene.frame_set(1)
    render(scene, views / "pairs.png")


def use_optix(scene):
    prefs = bpy.context.preferences.addons["cycles"].preferences
    prefs.compute_device_type = "OPTIX"
    devices = prefs.get_devices_for_type("OPTIX")
    if not any(d.type == "OPTIX" for d in devices):
        raise RuntimeError("No OptiX GPU available. Run without --optix for CPU.")
    for device in devices:
        device.use = device.type == "OPTIX"
    scene.cycles.device = "GPU"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=HERE)
    parser.add_argument("--samples", type=int, default=96)
    parser.add_argument("--size", type=int, default=1200)
    parser.add_argument("--optix", action="store_true")
    parser.add_argument("--no-render", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background or args.size < 64 or args.samples < 1:
        parser.error("Use Blender -b, size >= 64, samples >= 1")
    if "FINISHED" not in bpy.ops.wm.open_mainfile(filepath=str(SOURCE)):
        raise RuntimeError("Cannot load the accepted model")
    scene = bpy.context.scene
    tissue = scene.objects["Tissue"]
    neutral = tissue.data.materials[0]
    neutral.use_fake_user = True
    tissue.data.materials[0] = material(tissue)
    fold_camera(scene)
    folder = args.output.resolve()
    folder.mkdir(parents=True, exist_ok=True)
    for area in bpy.context.screen.areas:
        if area.type == "VIEW_3D":
            area.spaces.active.shading.type = "MATERIAL"
            area.spaces.active.overlay.show_overlays = False
    scene.frame_set(4)
    scene.render.filepath = "//views/"
    output = folder / "tissue-fabric.blend"
    result = bpy.ops.wm.save_as_mainfile(filepath=str(output),
                                         compress=True, relative_remap=False)
    if "FINISHED" not in result:
        raise RuntimeError("Failed to save material study")
    if not args.no_render:
        # Render the packed data from disk, including the neutral reference shader.
        bpy.ops.wm.open_mainfile(filepath=str(output))
        scene = bpy.context.scene
        tissue = scene.objects["Tissue"]
        if args.optix:
            use_optix(scene)
        scene.cycles.samples = args.samples
        scene.render.resolution_x = scene.render.resolution_y = args.size
        for frame, suffix in enumerate(("00", "45", "60", "edge", "fold"), 1):
            scene.frame_set(frame)
            render(scene, folder / "views" / f"fabric-{suffix}.png")
        tissue.data.materials[0] = bpy.data.materials["Neutral"]
        render(scene, folder / "views" / "neutral-fold.png")
        pairs(scene, folder / "views", args.size)
    print("RESULT", output)


if __name__ == "__main__":
    main()
