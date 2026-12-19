"""Synchronized comparison of two unmodified Unity takes of TipHold.csv."""
from pathlib import Path
import sys

import bpy

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from review_loop import LOGS, canvas, place, render

OUT = LOGS.parent / "A121"
BEFORE = OUT / "before"
TAKES = (("2-60", "Кончик", 60), ("1-45", "Переносица", 45), ("3-00", "Крыло", 0))
VERSIONS = ((BEFORE, "До   /   А1.2"), (LOGS, "После   /   А1.2.1"))
MINT = (.45, .94, .82, 1)
MUTED = (.76, .80, .86, 1)


def capture(folder, take, frame):
    return folder / f"{take}-{frame:03d}.tga"


def validate():
    # Identical framing, scene and post-release animation. No interleaving or
    # timing changes between the two cameras on the comparison sheet.
    for take, _, _ in TAKES:
        changed = []
        last = None
        for frame in range(196):
            before = capture(BEFORE, take, frame).read_bytes()
            after = capture(LOGS, take, frame).read_bytes()
            if before != after:
                changed.append(frame)
            if 12 <= frame <= 56 and last == after:
                raise ValueError(f"{take} stalled at {frame}/60 s")
            last = after
        if not changed or min(changed) < 1 or max(changed) >= 56 or not {18, 24, 36, 48} <= set(changed):
            raise ValueError(f"Unexpected comparison for {take}: {changed}")
        print(f"PASS {take}: changed {len(changed)} frames, range {min(changed)}..{max(changed)}")


def layout(width, height, duration):
    scene, label, panel = canvas(width, height, duration)
    strips = scene.sequence_editor.strips

    def title(text, x, y, size, channel, start=1, length=duration, color=None, anchor="LEFT"):
        label(text, x, y, size, channel, start, length)
        strip = strips[-1]
        strip.anchor_x = anchor
        if color:
            strip.color = color

    return scene, title, panel


def sheet():
    scene, title, panel = layout(1760, 984, 1)
    title("Кончик  60°", 24, 50, 31, 1)
    for col, frame in enumerate((18, 24, 36, 48)):
        x = 278 + col * 370
        title(f"{frame/60:.2f} с".replace(".", ","), x + 180, 50, 33, col+2, anchor="CENTER")
        for row, (folder, name) in enumerate(VERSIONS):
            y = 96 + row * 370
            if col == 0:
                label, version = name.split("   /   ")
                title(label, 24, y+153, 35, row+7, color=MINT if row else MUTED)
                title(version, 24, y+203, 26, row+12, color=MUTED)
            place(panel, capture(folder, "2-60", frame), x, y, 360, 2+col+4*row)
    title("Одинаковое нажатие в Unity   /   Время от начала контакта", 24, 904, 31, 10, color=MUTED)
    title("Отрыв   0,933 с", 1730, 904, 31, 11, color=MINT, anchor="RIGHT")
    scene.frame_set(1)
    render(OUT / "press.png")


def movie(slow):
    # At 1x show each 60 Hz sample once at 60 fps. At 1/4x show it twice
    # at 30 fps. No interpolation. Freeze only the rest pose between takes.
    fps, repeat, end = (30, 2, 90) if slow else (60, 1, 195)
    intro = fps // 2
    length = intro + end * repeat
    duration = length * len(TAKES)
    scene, title, panel = layout(1440, 900, duration)
    scene.render.fps = fps
    title("Замедление  ×0,25" if slow else "Обычная скорость  ×1",
          1414, 39, 31, 1, color=MUTED, anchor="RIGHT")
    for col, (_, name) in enumerate(VERSIONS):
        title(name, 26 + col * 710, 103, 32, 2+col, color=MINT if col else MUTED)
    for i, (take, name, angle) in enumerate(TAKES):
        start = 1 + length * i
        title(f"0{i+1}   {name}   /   {angle}°", 26, 39, 33, 5, start, length)
        for frame in range(end+1):
            first = start if frame == 0 else start + intro + (frame-1) * repeat
            count = intro if frame == 0 else repeat
            for col, (folder, _) in enumerate(VERSIONS):
                place(panel, capture(folder, take, frame), 20 + col*710, 136, 690, 2+col, first, count)
            title(f"{frame/60:.2f} с".replace(".", ","), 1414, 863, 31, 6, first, count,
                  color=MINT, anchor="RIGHT")
        stages = ((0, "Покой"), (1, "Нажатие"), (56, "Отрыв"), (66, "Пора открыта"),
                  (73, "Петля снята"), (98, "Сужение поры"))
        for j, (frame, text) in enumerate(stages):
            if frame > end:
                break
            first = 0 if frame == 0 else intro + (frame-1) * repeat
            stop = min(length, intro + (stages[j+1][0]-1)*repeat) if j+1 < len(stages) else length
            title(text, 26, 863, 31, 7, start+first, stop-first)
    scene.render.image_settings.media_type = "VIDEO"
    scene.render.ffmpeg.format = "MPEG4"
    scene.render.ffmpeg.codec = "H264"
    scene.render.ffmpeg.constant_rate_factor = "HIGH"
    scene.render.use_file_extension = False
    render(OUT / ("press-slow.mp4" if slow else "press-normal.mp4"), movie=True)


if __name__ == "__main__":
    if not bpy.app.background or bpy.data.filepath:
        raise RuntimeError("Run with -b --factory-startup and no .blend")
    validate()
    sheet()
    if "--movie" in sys.argv:
        movie(False)
        movie(True)
    print("PASS: synchronized Unity comparison", OUT)
