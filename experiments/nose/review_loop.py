"""Layout only. All live frames come from the saved Unity scene via ContactReview."""
from pathlib import Path
import sys

import bpy

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from review import ANGLES, VIDEO, canvas, render

LOGS = HERE.parents[1] / "Game/Logs/A12"
NAMES = ("Переносица", "Кончик", "Крыло")
COLUMNS = ((0, "Покой"), (24, "Давление"), (54, "Корень в поре"),
           (59, "После отрыва"), (106, "Открытая пора"), (195, "После сужения"))


def place(panel, path, x, y, side, layer, start=1, length=1, source=768):
    if not path.is_file():
        raise FileNotFoundError(path)
    panel(path, x, y, layer, start, length, (side, side))
    strip = bpy.context.scene.sequence_editor.strips[-1]
    if strip.channel != layer:
        raise RuntimeError(f"Unexpected strip at {start}, channel {layer}")
    strip.transform.scale_x = strip.transform.scale_y = side / source


def comparison():
    scene, label, panel = canvas(1600, 1192, 1)
    for row, title in enumerate(("Blender   /   Эталон", "Unity   /   Nose.unity")):
        for i, angle in enumerate(ANGLES):
            x, y = 16 + i * 528, row * 588
            layer = 2 + row * 3 + i
            label(title, x + 5, y + 39, 28, layer, accent=bool(row))
            label(f"{angle}°", x + 438, y + 39, 28, layer + 6)
            path = LOGS / f"nose-{angle:02d}.tga" if row else HERE / f"views/pores-{angle:02d}.png"
            place(panel, path, x, y + 76, 512, layer, source=768 if row else 1024)
    scene.frame_set(1)
    render(LOGS / "loop-comparison.png")


def sheet(angle):
    scene, label, panel = canvas(2164, 1152, 1)
    label(f"Unity {angle}°", 20, 42, 26, 1, accent=True)
    for j, (frame, title) in enumerate(COLUMNS):
        x = 186 + j * 328
        label(title, x + 4, 42, 30, j + 2)
        for i, name in enumerate(NAMES):
            y = 84 + 328 * i
            if j == 0:
                label(name, 19, y + 160, 25, i + 8)
            place(panel, LOGS / f"{i+1}-{angle:02d}-{frame:03d}.tga", x, y, 320, 2 + 6*i + j)
    label("Nose.unity    /    Три отдельных нажатия при максимальном увеличении", 20, 1108, 27, 11)
    label("Отрыв через 0,933 с   ·   Удержание 1,20 с", 1410, 1108, 26, 12, accent=True)
    scene.frame_set(1)
    render(LOGS / f"loop-{angle:02d}.png")


def movie():
    # Keep every sample from the 60 Hz simulation. Extra holds only at the ends.
    intro, duration = 18, 234
    scene, label, panel = canvas(1600, 680, duration)
    scene.render.fps = 30
    for i, (name, angle) in enumerate(VIDEO.items()):
        x = 16 + 528 * i
        label(f"{name} / {NAMES[i]}", x + 7, 42, 29, 2+i)
        label(f"{angle}°", x + 431, 42, 31, 5+i, accent=True)
        for frame in range(196):
            start = 1 if not frame else intro + 1 + frame
            end = duration + 1 if frame == 195 else intro + 2 + frame
            path = LOGS / f"{i+1}-{angle:02d}-{frame:03d}.tga"
            place(panel, path, x, 82, 512, 2+i, start, end-start)
    stages = ((-intro, "Покой"), (1, "Давление"), (31, "Выход пробки"),
              (48, "Корень в поре"), (56, "Отрыв"), (66, "Пора открыта"),
              (73, "Петля снята"), (98, "Сужение"), (195, "Кожа в покое"), (duration-intro, ""))
    for (a, text), (b, _) in zip(stages, stages[1:]):
        label(text, 24, 636, 33, 8, intro+1+a, b-a, accent=True)
    label("Unity   /   Три отдельных жеста   ·   Скорость ×0,5", 666, 636, 28, 9)
    scene.render.image_settings.media_type = "VIDEO"
    scene.render.ffmpeg.format = "MPEG4"
    scene.render.ffmpeg.codec = "H264"
    scene.render.ffmpeg.constant_rate_factor = "HIGH"
    scene.render.use_file_extension = False
    render(LOGS / "loop.mp4", movie=True)


if __name__ == "__main__":
    if not bpy.app.background or bpy.data.filepath:
        raise RuntimeError("Run with -b --factory-startup and no .blend")
    comparison()
    for angle in ANGLES:
        sheet(angle)
    if "--movie" in sys.argv:
        movie()
    print("PASS: Unity sheets", LOGS)
