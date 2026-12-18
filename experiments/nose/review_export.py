"""Assemble matched camera views from real Blender and optional Unity captures."""
import argparse
from pathlib import Path
import sys

import bpy

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from review import ANGLES, canvas, render


def sheet(views, output, unity, rebuilt):
    rows = [("Blender   /   Cycles", HERE / "views/pores")]
    if rebuilt:
        rows.append(("Сборка   /   Blender", rebuilt.resolve() / "views/pores"))
    if rebuilt or not unity:
        rows.append(("FBX   /   Blender", views / "fbx"))
    if unity:
        rows.append(("Unity   /   URP Lit", views / "unity"))
    size, pad, title = 480, 12, 62
    width = 3*size + 4*pad
    height = len(rows)*(size + title) + pad
    scene, label, panel = canvas(width, height, 1)
    for row, (caption, prefix) in enumerate(rows):
        y = row * (size + title)
        label(caption, pad+6, y+title/2, 29, row+1, accent=row != 0)
        for col, angle in enumerate(ANGLES):
            extension = "tga" if prefix.name == "unity" else "png"
            file = Path(f"{prefix}-{angle:02d}.{extension}")
            if not file.is_file():
                raise FileNotFoundError(file)
            x = pad + col * (size + pad)
            layer = 5 + row*3 + col
            label(f"{angle}°", x + size - 65, y+title/2, 27, layer)
            panel(file, x, y+title, layer, size=(size, size))
            strip = next(s for s in scene.sequence_editor.strips if s.channel == layer)
            strip.transform.scale_x = strip.transform.scale_y = size / 1024
    scene.frame_set(1)
    render(output)


if __name__ == "__main__":
    if not bpy.app.background:
        raise RuntimeError("Run in background mode")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--views", type=Path, default=HERE.parents[1] / "Game/Logs/A05")
    parser.add_argument("--unity", action="store_true", help="Compare the approved views with three Unity captures")
    parser.add_argument("--rebuilt", type=Path, help="Include the fresh build.py output")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    name = "unity-comparison.png" if args.unity else "fbx-comparison.png"
    sheet(args.views.resolve(), args.views.resolve() / name, args.unity, args.rebuilt)
