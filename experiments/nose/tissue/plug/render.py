"""Render the saved takes with true half-frame poses and assemble with Blender VSE."""
import argparse
from math import cos, radians, sin
from pathlib import Path
import sys

import bpy
from mathutils import Vector

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path[:0] = [str(HERE), str(HERE.parent), str(HERE.parent/"material")]
from flight import NAMES, TAKE, WIDTH, HEIGHT, FPS, REST, action_curves
from deform.render import canvas, render
from fabric import use_optix

SLOW = 90


def load(path, optix):
    bpy.ops.wm.open_mainfile(filepath=str(path))
    scene = bpy.context.scene
    if optix:
        use_optix(scene)
    scene.cycles.samples = 24
    scene.render.use_persistent_data = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.render.image_settings.color_depth = "8"
    scene.render.image_settings.compression = 12
    scene.render.use_overwrite = False
    return scene


def shoot(folder, cache, optix):
    scene = load(folder/"plug.blend", optix)
    scene.timeline_markers.clear()
    # Double key times in this render session only. Odd PNGs sample the
    # actual interpolated transforms and native Blender drivers at 120 Hz.
    for curve in action_curves():
        for key in curve.keyframe_points:
            key.co.x *= 2
        curve.update()
    for i, name in enumerate(NAMES):
        scene.camera = scene.objects["Macro."+name]
        start = 2*i*TAKE
        for first, last, step in [(0, 2*SLOW-1, 1), (2*SLOW, 2*TAKE-2, 2)]:
            scene.frame_end = start+last
            scene.frame_start = start+first
            scene.frame_step = step
            render(scene, cache/"shot-", movie=True)


def details(folder, cache, optix):
    scene = load(folder/"plug.blend", optix)
    scene.timeline_markers.clear()
    scene.cycles.samples = 48
    cam = bpy.data.objects.new("Detail", bpy.data.cameras.new("Detail"))
    scene.collection.objects.link(cam)
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = 3.75
    scene.camera = cam
    for i, name in enumerate(NAMES):
        scene.frame_set(i*TAKE+193)
        obj = scene.objects["Plug."+name].evaluated_get(bpy.context.evaluated_depsgraph_get())
        centre = obj.matrix_world @ (sum((v.co for v in obj.data.vertices), Vector())/len(obj.data.vertices))
        for deg in (0, 45, 60):
            eye = Vector((sin(radians(deg)), -cos(radians(deg)), 0))
            cam.location = centre+eye*65
            cam.rotation_euler = (-eye).to_track_quat("-Z", "Y").to_euler()
            render(scene, cache/f"{name}-{deg:04d}.png")
    for cancel in (18, 54):
        scene = load(cache/f"cancel-{cancel}.blend", optix)
        for i in range(len(NAMES)):
            for f in (cancel-1, 96):
                scene.frame_set(i*TAKE+f)
                render(scene, cache/f"cancel{cancel}-{i*TAKE+f:04d}.png")


def sheet(scene, cache, out, rows):
    scale = .8 if len(rows) == 3 else .65
    w, h = int(WIDTH*scale), int(HEIGHT*scale)
    gap, bar = 4, 52
    width = 3*w+2*gap
    label, panel = canvas(scene, width, bar+(bar+h)*len(rows), 1)
    for col, name in enumerate(NAMES):
        x = w/2+col*(w+gap)
        label(f"{name}   ·   ID {col+1}", x, bar/2, col+10, 32)
        for r, (caption, source, frame) in enumerate(rows):
            top = bar+r*(h+bar)
            if col == 0:
                label(caption, width/2, top+bar/2, r+4, 28, True)
            if source == "macro":
                source = name
            else:
                frame += col*TAKE
                if source == "shot":
                    frame *= 2
            panel(cache, source, frame, x, top+bar+h/2, 2+col+3*r, scale)
    scene.frame_set(1)
    render(scene, out)


def movie(scene, cache, out, slow):
    length = 2*SLOW if slow else TAKE
    gap, bar = 6, 62
    width = WIDTH*3+2*gap
    label, _ = canvas(scene, width, HEIGHT+2*bar, length)
    scene.render.fps = FPS//2 if slow else FPS
    strips = scene.sequence_editor.strips
    for i, name in enumerate(NAMES):
        x = WIDTH/2+i*(WIDTH+gap)
        label(f"{name}   ·   ID {i+1}", x, bar/2, i+1, 35)
        frames = [f"shot-{2*i*TAKE+f*(1 if slow else 2):04d}.png" for f in range(length)]
        strip = strips.new_image(name, str(cache/frames[0]), 2+i, 1)
        for path in frames[1:]:
            strip.elements.append(path)
        strip.duration = length
        strip.transform.offset_x = x-width/2
    phases = [(0, "Нажатие"), (26, "Выход пробки"), (56, "Отрыв и полёт"),
              (67, "Контакт с кожей"), (REST, "Остановка"), (84, "Поворот камеры")]
    if slow:
        phases.pop()
    phases.append((SLOW if slow else TAKE, ""))
    for (first, title), (end, _) in zip(phases, phases[1:]):
        speed = "×0,25" if slow else "×1"
        stride = 2 if slow else 1
        label(f"{speed}     /     {title}", width/2, HEIGHT+1.5*bar, 5, 32, True,
              start=1+stride*first, duration=stride*(end-first))
    scene.render.image_settings.media_type = "VIDEO"
    scene.render.ffmpeg.format = "MPEG4"
    scene.render.ffmpeg.codec = "H264"
    scene.render.ffmpeg.constant_rate_factor = "PERC_LOSSLESS"
    scene.render.use_file_extension = False
    render(scene, out, movie=True)
    scene.sequence_editor_clear()
    clip = scene.sequence_editor_create().strips.new_movie("Decoded", str(out), 1, 1)
    assert clip.duration == length and abs(clip.fps-scene.render.fps)<.001
    print("RESULT", out, length, clip.fps)


def compose(cache, views):
    for i, name in enumerate(NAMES):
        for f in range(2*TAKE):
            if f < 2*SLOW or f%2 == 0:
                assert (cache/f"shot-{2*i*TAKE+f:04d}.png").is_file()
        for deg in (0, 45, 60):
            assert (cache/f"{name}-{deg:04d}.png").is_file()
        for cancel in (18, 54):
            for f in (cancel-1, 96):
                assert (cache/f"cancel{cancel}-{i*TAKE+f:04d}.png").is_file()
    views.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.render.image_settings.color_mode = "RGB"
    sheet(scene, cache, views/"phases.png", [
        ("Перед отрывом   ·   55", "shot", 55),
        ("В полёте   ·   62", "shot", 62),
        ("После посадки   ·   84", "shot", 84)])
    sheet(scene, cache, views/"angles.png", [(f"{d}°", "macro", d) for d in (0, 45, 60)])
    sheet(scene, cache, views/"cancel.png", [
        ("Первое нажатие   ·   17", "cancel18", 17),
        ("Ранняя отмена   ·   возврат в пору", "cancel18", 96),
        ("Частичный выход   ·   53", "cancel54", 53),
        ("Поздняя отмена   ·   корень в поре", "cancel54", 96)])
    movie(scene, cache, views/"landing.mp4", False)
    movie(scene, cache, views/"slow.mp4", True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--folder", type=Path, default=HERE)
    parser.add_argument("--cache", type=Path, required=True)
    parser.add_argument("--optix", action="store_true")
    parser.add_argument("--stage", choices=["shoot", "details", "compose", "all"], default="all")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    folder, cache = args.folder.resolve(), args.cache.resolve()
    cache.mkdir(parents=True, exist_ok=True)
    if args.stage in ("shoot", "all"):
        shoot(folder, cache, args.optix)
    if args.stage in ("details", "all"):
        details(folder, cache, args.optix)
    if args.stage in ("compose", "all"):
        compose(cache, folder/"views")
    print("RESULT", args.stage, folder)


if __name__ == "__main__":
    main()
