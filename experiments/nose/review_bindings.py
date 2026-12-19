"""Lay out unmodified Unity captures and their projected debug overlays for A1.1."""
import csv
from pathlib import Path
import sys

import bpy

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from review import ANGLES, PORES, canvas, render

FOLDER = HERE.parents[1] / "Game/Logs/A11"
SIZE, PAD, BAR = 512, 16, 76


def sheet(detail, points):
    width = 3 * SIZE + 4 * PAD
    height = 2 * (SIZE + BAR) + 82
    scene, label, panel = canvas(width, height, 1)
    strips = scene.sequence_editor.strips
    channel = 0

    def title(text, x, y, size, color=None, box=False):
        nonlocal channel
        channel += 1
        label(text, x, y, size, channel)
        strip = next(s for s in strips if s.channel == 24 + channel)
        if color:
            strip.color = color
        if box:
            strip.use_box = True
            strip.box_color = (.055, .097, .127, .93)
            strip.box_margin = .004
            strip.anchor_x = "CENTER"

    cyan, gold = (.21, .97, .91, 1), (1, .79, .25, 1)
    step = SIZE + BAR
    for col, name in enumerate(PORES):
        key = col + 1
        x = PAD + col * (SIZE + PAD)
        if detail:
            angle, triangle, _, _ = points[key, key]
            stem = f"detail-{key}"
            caption = ("Переносица", "Кончик", "Крыло")[col]
            title(f"{key}  {name} · {caption}", x + 6, 39, 28)
            title(f"{angle}°", x + SIZE - 70, 39, 29, cyan)
            title(f"Треугольник  {triangle}", x + 6, step + 39, 28, cyan)
        else:
            angle = ANGLES[col]
            stem = f"unity-{angle:02d}"
            title("Unity   /   Без меток", x + 6, 39, 29)
            title(f"{angle}°", x + SIZE - 70, 39, 29, cyan)
            title("Привязки после импорта", x + 6, step + 39, 28, cyan)
            title(f"{angle}°", x + SIZE - 70, step + 39, 29)
            for i, pore in enumerate(PORES, 1):
                _, _, u, v = points[0, angle, i]
                y = step + BAR + SIZE - v * SIZE / 1024
                offset = (0, -14, 14)[i - 1]
                title(f"{i}  {pore}", x + u * SIZE / 1024 + offset, y - 46 if i == 1 else y + 48, 23, box=True)
        for row, suffix in enumerate(("", "-marked")):
            file = FOLDER / f"{stem}{suffix}.tga"
            if not file.is_file():
                raise FileNotFoundError(file)
            layer = 2 + col + row * 3
            panel(file, x, row * step + BAR, layer, size=(SIZE, SIZE))
            strip = next(s for s in strips if s.channel == layer)
            strip.transform.scale_x = strip.transform.scale_y = SIZE / 1024

    y = step * 2 + 40
    if detail:
        title("Белая точка — центр поры", 24, y, 28)
        title("Бирюзовый контур — треугольник", 467, y, 28, cyan)
        title("Стрелка — нормаль кожи", 1120, y, 28, gold)
    else:
        title("Сдвиг при повторном импорте FBX", 24, y, 29)
        title("0 пикселей   /   3 поры × 3 ракурса", 630, y, 29, cyan)
        title("Unity 6000.3.31f1", 1303, y, 25)
    scene.frame_set(1)
    render(FOLDER / ("details.png" if detail else "overview.png"))


if __name__ == "__main__":
    if not bpy.app.background:
        raise RuntimeError("Run in background with factory settings")
    points = {}
    with (FOLDER / "projection.csv").open(encoding="utf-8-sig", newline="") as stream:
        for r in csv.DictReader(stream):
            if (r["xBefore"], r["yBefore"]) != (r["xAfter"], r["yAfter"]):
                raise ValueError(f"Projection changed after reimport: {r}")
            detail, angle, pore = (int(r[k]) for k in ("detail", "angle", "id"))
            key = (detail, pore) if detail else (0, angle, pore)
            points[key] = angle, r["triangle"], float(r["xAfter"]), float(r["yAfter"])
    sheet(False, points)
    sheet(True, points)
    print("PASS: Unity binding sheets and unchanged projections")
