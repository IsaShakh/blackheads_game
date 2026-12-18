"""Render close-ups and a three-panel movie with Blender's built-in sequencer."""
import argparse
from pathlib import Path
import sys
import tempfile

import bpy

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.dont_write_bytecode = True
from build import ANGLES, use_optix
from pores import PORES

WIDTH, HEIGHT = 512, 432
DETAIL = (768, 520)
# Choose the clearest side view of each root for the continuous take.
VIDEO = {"Bridge": 45, "Tip": 60, "Wing": 0}
STATES = {0: "Покой", 24: "Давление", 40: "Выход корня", 80: "После отрыва", 148: "После сужения"}
BEFORE = Path(__file__).resolve().parent / "views" / "before"
FPS = 24
# Hold the open state, without rerendering identical frames.
TAKE = (*range(81), *range(109, 149))
CONTACT = (32, 40, 56, 62, 66)
# Half-frame samples for the slow take are rendered directly from the mesh.
SLOW = tuple(f/2 if f % 2 else f//2 for f in range(32, 161))


def progress(frame):
    if frame <= 24:
        return frame / 48
    if frame <= 40:
        return .50 + .20 * (frame-24) / 16
    if frame <= 68:
        return .70 + .07 * (frame-40) / 28
    if frame <= 80:
        return .77 + .08 * (frame-68) / 12
    return .85 + .15 * max(0, frame-108) / 40


def render(path, *, movie=False):
    bpy.context.scene.render.filepath = str(path)
    if "FINISHED" not in bpy.ops.render.render(animation=movie, write_still=not movie):
        raise RuntimeError(f"Render did not finish: {path}")


def closeups(folder, optix, movie):
    scene = bpy.context.scene
    if optix:
        use_optix(scene)
    scene.timeline_markers.clear()
    scene.render.resolution_x = WIDTH
    scene.render.resolution_y = HEIGHT
    scene.render.use_persistent_data = True
    scene.cycles.samples = 32
    controls = scene.objects["Pores"]
    for name in PORES:
        controls[name] = 0.
    for name in PORES:
        for angle in ANGLES:
            cam = scene.objects[f"View {angle:02d}"]
            cam.location = scene.objects[name].location + cam.rotation_euler.to_matrix().col[2]*19
            scene.camera = cam
            frames = TAKE if movie and angle == VIDEO[name] else STATES
            if name == "Tip" and angle == 60:
                frames = sorted(set(frames).union(SLOW if movie else CONTACT))
            for frame in frames:
                controls[name] = progress(frame)
                controls.update_tag()
                bpy.context.view_layer.update()
                render(folder / f"{name}-{angle}-{frame}.png")
        controls[name] = 0.
    print("PASS: close-ups", flush=True)


def detail(folder, optix):
    """Render the contact point at 0.70 with a tighter crop of the 60° camera."""
    scene = bpy.context.scene
    if optix:
        use_optix(scene)
    scene.timeline_markers.clear()
    controls = scene.objects["Pores"]
    for name in PORES:
        controls[name] = .70 if name == "Tip" else 0.
    controls.update_tag()
    cam = scene.objects["View 60"]
    cam.location = scene.objects["Tip"].location + cam.rotation_euler.to_matrix().col[2]*19
    cam.data.lens, cam.data.shift_x = 189, -.20
    scene.camera = cam
    scene.render.resolution_x, scene.render.resolution_y = DETAIL
    scene.cycles.samples = 96
    bpy.context.view_layer.update()
    render(folder / "Tip-detail.png")


def canvas(width, height, duration):
    scene = bpy.context.scene
    scene.sequence_editor_clear()
    strips = scene.sequence_editor_create().strips
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.fps = FPS
    scene.frame_start, scene.frame_end = 1, duration
    # The source PNGs already include AgX. Do not apply a second look.
    scene.view_settings.view_transform = "Standard"
    scene.render.use_sequencer = True
    bg = strips.new_effect("Background", "COLOR", 1, 1, length=duration)
    bg.color = (.092, .104, .122)

    def label(text, x, y, size, channel, start=1, length=duration, accent=False):
        # Keep all text above the image channels, including opaque RGB sources.
        strip = strips.new_effect(text, "TEXT", 24+channel, start, length=length)
        strip.text = text
        strip.font_size = size
        strip.color = (1, .62, .41, 1) if accent else (.95, .95, .94, 1)
        strip.location = x/width, 1-y/height
        strip.anchor_x = "LEFT"
        strip.anchor_y = "CENTER"
        strip.use_shadow = False
        strip.blend_type = "ALPHA_OVER"

    def panel(path, x, y, channel, start=1, length=1, size=(WIDTH, HEIGHT)):
        strip = strips.new_image(path.name, str(path), channel, start)
        strip.duration = length
        strip.transform.offset_x = x + (size[0]-width)/2
        strip.transform.offset_y = (height-size[1])/2 - y
        strip.blend_type = "ALPHA_OVER"

    return scene, label, panel


def sheet(angle, columns, path):
    scene, label, panel = canvas(206 + len(columns)*(WIDTH+6), 1424, 1)
    label(f"{angle}°", 32, 54, 42, 2, accent=True)
    for col, (folder, frame, title) in enumerate(columns):
        x = 180 + col*(WIDTH+6)
        label(title, x, 54, 34, 3+col)
        for row, name in enumerate(PORES):
            y = 96 + row*(HEIGHT+6)
            if col == 0:
                label(name, 32, y+HEIGHT/2, 34, 8+row)
            source = folder / f"{name}-{angle}-{frame}.png"
            if not source.is_file():
                raise FileNotFoundError(source)
            panel(source, x, y, 9+row*len(columns)+col)
    scene.frame_set(1)
    render(path)


def sheets(folder, views):
    columns = [(folder, frame, title) for frame, title in STATES.items()]
    for angle in ANGLES:
        sheet(angle, columns, views / f"states-{angle:02d}.png")
    # Actual cleared frames from eeb2da1 and shallow openings from 6197450.
    sheet(45, [(BEFORE, 72, "Было после очистки"), *columns[-2:]], views / "comparison.png")
    sheet(45, [(BEFORE, 48, "Было после отрыва"),
               (folder, 80, "Стало после отрыва"), columns[-1]], views / "depth.png")
    contact_sheet(folder, views)
    detail_sheet(folder, views)


def detail_sheet(folder, views):
    w, h = DETAIL
    scene, label, panel = canvas(2*w+56, h+112, 1)
    for col, (source, title) in enumerate(((BEFORE, "Было"), (folder, "Стало"))):
        x = 24 + col*(w+8)
        label(title, x, 45, 36, 2+col, accent=bool(col))
        label("Tip   60°", x+w-155, 45, 26, 4+col)
        panel(source / "Tip-detail.png", x, 88, 6+col, size=DETAIL)
    scene.frame_set(1)
    render(views / "contact-detail.png")


def contact_sheet(folder, views):
    # The same control values and 60° camera in b60c493 and the current file.
    scene, label, panel = canvas(206 + len(CONTACT)*(WIDTH+6), 986, 1)
    label("Tip 60°", 26, 54, 32, 2, accent=True)
    for row, (source, title) in enumerate(((BEFORE, "Было"), (folder, "Стало"))):
        y = 96 + row*(HEIGHT+6)
        label(title, 26, y+HEIGHT/2, 34, 3+row, accent=bool(row))
        for col, frame in enumerate(CONTACT):
            x = 180 + col*(WIDTH+6)
            if not row:
                titles = ("Выход пробки", "Корень в поре", "Перед отрывом", "Отрыв", "После отрыва")
                label(titles[col], x, 54, 34, 5+col)
            file = source / f"Tip-60-{frame}.png"
            if not file.is_file():
                raise FileNotFoundError(file)
            panel(file, x, y, 10+row*len(CONTACT)+col)
    scene.frame_set(1)
    render(views / "contact.png")


def video(folder, views, *, slow=False):
    shots = {"Tip": 60} if slow else VIDEO
    step = 7*FPS
    duration = 6*FPS if slow else len(shots)*step
    scene, label, panel = canvas(560 if slow else 1600, 620, duration)
    for col, (name, angle) in enumerate(shots.items()):
        x = 24 + col*(WIDTH+8)
        start = 1 if slow else 11 + col*step
        frames = SLOW if slow else TAKE
        speed = 2 if slow else 1
        def at(frame):
            return start + int((frame-frames[0])*speed)

        title = "Tip   ×0,5" if slow else f"0{col+1}   {name}"
        label(title, x, 48, 36, 2+col)
        label(f"{angle}°", x+444, 48, 30, 5+col, accent=True)
        cuts = [1] + [at(f) for f in frames[1:]] + [duration+1]
        for frame, first, following in zip(frames, cuts, cuts[1:]):
            panel(folder / f"{name}-{angle}-{frame}.png", x, 94, 8+col, first, following-first)
        phases = [(1, "Давление")] if slow else [(1, "Покой"), (start+1, "Давление")]
        phases += [(at(25), "Выход пробки"), (at(40), "Корень в поре"),
                   (at(60), "Отрыв"), (at(76), "Открытая пора")]
        if not slow:
            phases += [(at(109), "Сужение"), (at(148), "Очищено")]
        phases.append((duration+1, ""))
        for (first, text), (end, _) in zip(phases, phases[1:]):
            label(text, x, 570, 32, 11+col, first, end-first, text not in ("Покой", "Очищено"))
    scene.render.image_settings.media_type = "VIDEO"
    scene.render.ffmpeg.format = "MPEG4"
    scene.render.ffmpeg.codec = "H264"
    scene.render.ffmpeg.constant_rate_factor = "HIGH"
    scene.render.use_file_extension = False
    render(views / ("contact.mp4" if slow else "pores.mp4"), movie=True)


if __name__ == "__main__":
    if not bpy.app.background or not bpy.data.filepath:
        raise RuntimeError("Run in background mode with nose.blend")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--optix", action="store_true")
    parser.add_argument("--movie", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    views = Path(bpy.data.filepath).parent / "views"
    views.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory() as tmp:
        closeups(Path(tmp), args.optix, args.movie)
        detail(Path(tmp), args.optix)
        sheets(Path(tmp), views)
        if args.movie:
            video(Path(tmp), views)
            video(Path(tmp), views, slow=True)
    print("PASS: review", views)
