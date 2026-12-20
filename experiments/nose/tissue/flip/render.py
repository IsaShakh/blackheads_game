"""Blender -b. Render one continuous shot and three synchronized detail views."""
import argparse
from math import pi
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

import bpy
from mathutils import Matrix, Vector

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path[:0] = [str(HERE), str(HERE.parent)]
from flip import WIDTH, HEIGHT, FPS, LAST, HOLD
from deform.render import canvas, render
from fabric import use_optix

STAGES = ((85, "Подъём"), (104, "Переворот"), (HOLD, "Рабочая сторона"))


def details(scene, cache):
    # Only for the lower row. The inspection camera is rigid in Tissue space.
    # It does not track the ink. Remove the cap from this line of sight.
    scene.objects["Cap"].hide_render = True
    obj = scene.objects["Tissue"]
    camera = bpy.data.objects.new("Detail", bpy.data.cameras.new("Detail"))
    scene.collection.objects.link(camera)
    camera.data.type = "ORTHO"
    camera.data.ortho_scale = 18
    scene.camera = camera
    camera.parent = obj
    camera.location = (4, -95, 1.5)
    camera.rotation_euler.x = pi/2
    for name in ("Key", "Fill", "Rim"):
        light = scene.objects[name]
        # Fixed grazing light relative to the sheet for comparing the creases.
        light.parent = obj
        light.location = Matrix.Rotation(pi/2, 3, 'X') @ light.location
        light.rotation_euler = (Vector((4, 0, 1.5))-light.location).to_track_quat("-Z", "Y").to_euler()
    for frame, _ in STAGES:
        scene.frame_set(frame)
        render(scene, cache / f"detail-{frame:04d}.png")


def sheet(scene, cache, views):
    w, h, bar, gap = WIDTH//2, HEIGHT//2, 58, 4
    width = 3*w + 2*gap
    label, panel = canvas(scene, width, 2*(h+bar), 1)
    for i, (frame, title) in enumerate(STAGES):
        x = w/2 + i*(w+gap)
        label(f"{title}  ·  {frame}", x, bar/2, i+1, 31)
        panel(cache, "take", frame, x, bar + h/2, 2+i, 0.5)
        panel(cache, "detail", frame, x, 2*bar + 1.5*h, 5+i, 0.5)
    label("Метка на рабочей стороне  ·  вид со стороны контакта", width/2,
          h+1.5*bar, 4, 28, True)
    scene.frame_set(1)
    render(scene, views / "flip.png")


def video(scene, cache, views):
    scene.sequence_editor_clear()
    strips = scene.sequence_editor_create().strips
    scene.render.resolution_x, scene.render.resolution_y = WIDTH, HEIGHT
    scene.frame_start, scene.frame_end = 1, LAST
    scene.render.fps = FPS
    scene.view_settings.view_transform = "Standard"
    strip = strips.new_image("Take", str(cache / "take-0001.png"), 1, 1)
    for frame in range(2, LAST+1):
        strip.elements.append(f"take-{frame:04d}.png")
    strip.duration = LAST
    scene.render.image_settings.media_type = "VIDEO"
    scene.render.ffmpeg.format = "MPEG4"
    scene.render.ffmpeg.codec = "H264"
    scene.render.ffmpeg.constant_rate_factor = "PERC_LOSSLESS"
    scene.render.use_file_extension = False
    output = views / "flip.mp4"
    render(scene, output, movie=True)
    scene.sequence_editor_clear()
    clip = scene.sequence_editor_create().strips.new_movie("Proof", str(output), 1, 1)
    if clip.duration != LAST or abs(clip.fps-FPS) > 0.001:
        raise RuntimeError("Unexpected video duration")
    print("RESULT", output, clip.duration, "frames at", clip.fps, "fps")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--folder", type=Path, default=HERE)
    parser.add_argument("--cache", type=Path)
    parser.add_argument("--compose-only", action="store_true")
    parser.add_argument("--optix", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background or (args.compose_only and not args.cache):
        parser.error("Use Blender -b and provide --cache with --compose-only")
    folder = args.folder.resolve()
    views = folder / "views"
    views.mkdir(exist_ok=True)
    with TemporaryDirectory() as temp:
        cache = args.cache.resolve() if args.cache else Path(temp)
        cache.mkdir(parents=True, exist_ok=True)
        if not args.compose_only:
            if "FINISHED" not in bpy.ops.wm.open_mainfile(filepath=str(folder / "flip.blend")):
                raise RuntimeError("Cannot load flip.blend")
            scene = bpy.context.scene
            if args.optix:
                use_optix(scene)
            scene.cycles.samples = 40
            scene.render.use_persistent_data = True
            scene.render.image_settings.file_format = "PNG"
            render(scene, cache / "take-", movie=True)
            details(scene, cache)
        for frame in range(1, LAST+1):
            path = cache / f"take-{frame:04d}.png"
            if not path.is_file():
                raise FileNotFoundError(path)
        bpy.ops.wm.read_factory_settings(use_empty=True)
        scene = bpy.context.scene
        sheet(scene, cache, views)
        video(scene, cache, views)


if __name__ == "__main__":
    main()
