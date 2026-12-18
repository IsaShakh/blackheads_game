"""Draw true-scale central profiles of the evaluated plug and skin in Blender."""
from pathlib import Path
import sys
import tempfile

import bpy
import numpy as np
from mathutils import Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.dont_write_bytecode = True
from review import PORES, canvas, render

# All panels use the same scale along both axes. Sample at twice output size.
SCALE = 168
WIDTH, HEIGHT = 1600, 660
W, H = 252, 440
X = (np.arange(2*W) / 2 + .25 - W/2) / SCALE
Z = (np.arange(2*H) / 2 + .25 - 44) / SCALE


def profiles():
    scene = bpy.context.scene
    controls = scene.objects["Pores"]
    for value in (0., .85):
        for name in PORES:
            controls[name] = value
        controls.update_tag()
        graph = bpy.context.evaluated_depsgraph_get()
        skin = scene.objects["Nose_Game"].evaluated_get(graph)
        for i, name in enumerate(PORES):
            anchor = scene.objects[name].matrix_world
            axis, up = anchor.to_3x3().col[0], anchor.to_3x3().col[2]
            origin = anchor.translation
            depths = []
            for x in X:
                hit, point, _, _ = skin.ray_cast(origin + axis*float(x) + up, -up)
                if not hit:
                    raise ValueError(f"{name}: no skin at {x}")
                depths.append((origin-point).dot(up))
            # The area below the first hit along the inward normal is skin.
            depth = Z[:, None] - np.array(depths)
            rgb = np.zeros((2*H, 2*W, 3))
            rgb[:] = (.092, .104, .122)
            shading = 1 - .34*np.clip(depth/2.5, 0, 1)
            rgb[depth >= 0] = shading[depth >= 0, None] * (.88, .58, .48)
            rgb[(depth >= 0) & (depth < .024)] = (1., .77, .64)
            size = (depths[W-1] + depths[W]) / 2
            if value == 0:
                plug = scene.objects["Plug." + name].evaluated_get(graph)
                size = -min(v.co.z for v in plug.data.vertices)
                # Slice the actual plug with horizontal rays from both sides.
                for row, z in enumerate(Z):
                    left, a, _, _ = plug.ray_cast(Vector((-1, 0, -z)), (1, 0, 0))
                    right, b, _, _ = plug.ray_cast(Vector((1, 0, -z)), (-1, 0, 0))
                    if left and right:
                        dark = np.clip((.25-z/size)/.23, 0, 1)
                        wax = np.array((1., .854, .63))
                        rgb[row, (a.x <= X) & (X <= b.x)] = wax*(1-dark) + dark*np.array((.23, .15, .12))
            yield i, int(value > 0), rgb.reshape(H, 2, W, 2, 3).mean(axis=(1, 3)), size


def draw(folder, views):
    measured = list(profiles())
    scene, label, _ = canvas(WIDTH, HEIGHT, 1)
    plot = np.ones((HEIGHT, WIDTH, 4), dtype="f")
    plot[:, :, :3] = (.092, .104, .122)
    for i, col, rgb, size in measured:
        x = 26 + 520*i + (W+4)*col
        plot[119:119+H, x:x+W, :3] = rgb
        channel = 2 + 5*i
        if not col:
            label(f"0{i+1}   {list(PORES)[i]}", x, 44, 36, channel, accent=True)
        label(("Пробка", "Пустая пора")[col], x, 105, 26, channel+1+col)
        label(f"{size:.2f} мм".replace(".", ","), x, 600, 32, channel+3+col)
    image = bpy.data.images.new("Measured sections", width=WIDTH, height=HEIGHT, alpha=True)
    image.pixels.foreach_set(np.ascontiguousarray(plot[::-1]).ravel())
    image.filepath_raw = str(folder / "plot.png")
    image.file_format = "PNG"
    image.save()
    scene.sequence_editor.strips.new_image("Measured sections", image.filepath_raw, 2, 1)
    scene.frame_set(1)
    render(views / "sections.png")


if __name__ == "__main__":
    if not bpy.app.background or not bpy.data.filepath:
        raise RuntimeError("Run in background mode with nose.blend")
    views = Path(bpy.data.filepath).parent / "views"
    views.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        draw(Path(tmp), views)
    print("PASS: sections", views)
