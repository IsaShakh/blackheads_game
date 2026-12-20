"""Blender -b. Render synchronized profile and 60-degree views and a proof sheet."""
import argparse
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

import bpy

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path[:0] = [str(HERE), str(HERE.parent / "material")]
from motion import FPS, LAST, START, STOP, TOUCH
from fabric import use_optix

CAMERAS = ("Profile", "Oblique")
WIDTH, HEIGHT = 900, 540


def render(scene, path, movie=False):
    scene.render.filepath = str(path)
    if "FINISHED" not in bpy.ops.render.render(animation=movie, write_still=not movie):
        raise RuntimeError(f"Cannot render {path}")


def shoot(scene, cache, optix):
    if optix:
        use_optix(scene)
    scene.cycles.samples = 32
    scene.render.use_persistent_data = True
    scene.render.resolution_x, scene.render.resolution_y = WIDTH, HEIGHT
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    for camera in CAMERAS:
        scene.camera = scene.objects[camera]
        render(scene, cache / f"{camera}-", movie=True)


def canvas(scene, width, height, length):
    scene.sequence_editor_clear()
    strips = scene.sequence_editor_create().strips
    scene.render.resolution_x, scene.render.resolution_y = width, height
    scene.render.use_sequencer = True
    scene.view_settings.view_transform = "Standard"
    scene.frame_start, scene.frame_end = 1, length
    scene.render.fps = FPS
    bg = strips.new_effect("Background", "COLOR", 1, 1, length=length)
    bg.color = (0.014, 0.026, 0.044)

    def label(text, x, y, channel, size, accent=False, start=1, duration=length):
        strip = strips.new_effect(text, "TEXT", channel+10, start, length=duration)
        strip.text, strip.font_size = text, size
        strip.color = (1, 0.62, 0.4, 1) if accent else (0.94, 0.97, 1, 1)
        strip.location = x/width, 1-y/height
        strip.anchor_x = "CENTER"
        strip.anchor_y = "CENTER"
        strip.use_shadow = False
        strip.blend_type = "ALPHA_OVER"

    def panel(cache, camera, frame, x, y, channel, scale=1):
        path = cache / f"{camera}-{frame:04d}.png"
        strip = strips.new_image(path.name, str(path), channel, 1)
        for i in range(2, length+1):
            strip.elements.append(f"{camera}-{i:04d}.png")
        strip.duration = length
        strip.transform.scale_x = strip.transform.scale_y = scale
        strip.transform.offset_x = x - width/2
        strip.transform.offset_y = height/2 - y
        strip.blend_type = "ALPHA_OVER"

    return label, panel


def sheet(scene, cache, views):
    w, h, gap, bar = 540, 324, 4, 52
    label, panel = canvas(scene, 3*w+2*gap, 2*h+gap+bar, 1)
    for i, (frame, title) in enumerate(((START, "Нажатие"), (36, "Мазок"), (64, "Отрыв"))):
        x = w/2 + (w+gap)*i
        label(title, x, bar/2, i+1, 32)
        for j, camera in enumerate(CAMERAS):
            y = bar + h/2 + j*(h+gap)
            panel(cache, camera, frame, x, y, 2+3*j+i, w/WIDTH)
    label("Профиль", 74, bar+28, 4, 24, True)
    label("60°", 36, bar+h+gap+28, 5, 24, True)
    scene.frame_set(1)
    render(scene, views / "contact.png")


def video(scene, cache, views):
    bar, gap = 64, 4
    label, panel = canvas(scene, WIDTH, 2*HEIGHT+gap+bar, LAST)
    phases = [(1, "Подвод"), (TOUCH, "Нажатие"), (START, "Мазок"),
              (STOP, "Отрыв"), (LAST+1, "")]
    for (first, text), (end, _) in zip(phases, phases[1:]):
        label(text, WIDTH/2, bar/2, 1, 38, start=first, duration=end-first)
    for i, (camera, name) in enumerate(zip(CAMERAS, ("Профиль", "60°"))):
        top = bar + i*(HEIGHT+gap)
        panel(cache, camera, 1, WIDTH/2, top+HEIGHT/2, 2+i)
        label(name, 86 if i == 0 else 45, top+32, 2+i, 28, True)
    scene.render.image_settings.media_type = "VIDEO"
    scene.render.ffmpeg.format = "MPEG4"
    scene.render.ffmpeg.codec = "H264"
    scene.render.ffmpeg.constant_rate_factor = "HIGH"
    scene.render.use_file_extension = False
    output = views / "stroke.mp4"
    render(scene, output, movie=True)
    scene.sequence_editor_clear()
    clip = scene.sequence_editor_create().strips.new_movie("Proof", str(output), 1, 1)
    if clip.duration != LAST or abs(clip.fps-FPS) > 0.001:
        raise RuntimeError("Unexpected video duration")
    print("RESULT", output, clip.duration, "frames at", clip.fps, "fps")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--folder", type=Path, default=HERE)
    parser.add_argument("--optix", action="store_true")
    parser.add_argument("--cache", type=Path)
    parser.add_argument("--compose-only", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background or (args.compose_only and not args.cache):
        parser.error("Use Blender -b and provide --cache with --compose-only")
    folder = args.folder.resolve()
    views = folder / "views"
    views.mkdir(exist_ok=True)
    with TemporaryDirectory() as temp:
        cache = args.cache.resolve() if args.cache else Path(temp)
        if not args.compose_only:
            if "FINISHED" not in bpy.ops.wm.open_mainfile(filepath=str(folder / "stroke.blend")):
                raise RuntimeError("Cannot load stroke.blend")
            shoot(bpy.context.scene, cache, args.optix)
        for camera in CAMERAS:
            for frame in range(1, LAST+1):
                path = cache / f"{camera}-{frame:04d}.png"
                if not path.is_file():
                    raise FileNotFoundError(path)
        # Discard Cycles data before composing the already colour-managed PNGs.
        bpy.ops.wm.read_factory_settings(use_empty=True)
        scene = bpy.context.scene
        sheet(scene, cache, views)
        video(scene, cache, views)


if __name__ == "__main__":
    main()
