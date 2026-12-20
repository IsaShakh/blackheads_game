"""Build the three Blender shots from the approved, read-only nose."""
import argparse
import json
from math import cos, radians, sin
from pathlib import Path
import sys

import bpy
from mathutils import Vector

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from flight import (NOSE, NAMES, FPS, TAKE, DETACH, JOIN, TOUCH, REST, WIDTH, HEIGHT,
                    hold, ease, rim, animate, base_surface, action_curves)


def camera(scene, anchor, offset, target):
    data = bpy.data.cameras.new("Macro."+anchor.name)
    cam = bpy.data.objects.new(data.name, data)
    scene.collection.objects.link(cam)
    data.type = "ORTHO"
    data.clip_start, data.clip_end = .1, 200
    data.display_size = 1
    scene.timeline_markers.new(anchor.name, frame=offset).camera = cam
    for f in range(TAKE):
        pan = ease(41, 81, f)
        turn = ease(84, 127, f)
        end = ease(132, 193, f)
        angle = radians(45*(1-turn)+60*end)
        eye = Vector((sin(angle), -cos(angle), 0))
        centre = anchor.location.lerp(target, .13+.37*pan)
        follow = {"Bridge": .28, "Tip": .95, "Wing": .13}[anchor.name]
        shift = follow*ease(44, 61, f)*(1-ease(63, 80, f))
        cam.location = centre+eye*65 - shift*Vector((cos(angle), sin(angle), 0))
        cam.rotation_euler = (-eye).to_track_quat("-Z", "Y").to_euler()
        data.ortho_scale = 8.6+1.6*ease(46, 62, f)-1.4*ease(76, 120, f)
        for field in ("location", "rotation_euler"):
            cam.keyframe_insert(field, frame=offset+f)
        data.keyframe_insert("ortho_scale", frame=offset+f)
    return cam


def build(folder, cancel):
    bpy.ops.wm.open_mainfile(filepath=str(NOSE/"nose.blend"))
    scene = bpy.context.scene
    scene.timeline_markers.clear()
    scene.frame_start, scene.frame_end = 0, TAKE*len(NAMES)-1
    scene.render.fps = FPS
    scene.render.resolution_x, scene.render.resolution_y = WIDTH, HEIGHT
    scene.render.resolution_percentage = 100
    scene.render.filepath = "//preview/"
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 32
    scene.cycles.use_animated_seed = False
    scene["cancel"] = cancel or 0
    bpy.context.preferences.filepaths.save_version = 0
    # The hidden high-poly sculpt is only used for baking the source maps.
    bpy.data.objects.remove(scene.objects["Nose"], do_unlink=True)
    steel = bpy.data.materials.new("Steel")
    bsdf = steel.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (.58, .61, .65, 1)
    bsdf.inputs["Metallic"].default_value = .88
    bsdf.inputs["Roughness"].default_value = .25
    skin = scene.objects["Nose_Game"]
    controls = scene.objects["Pores"]
    surface = base_surface(skin.data)
    phases = list(hold(cancel))
    assert [i for i, row in enumerate(phases) if row[2]] == ([] if cancel else [DETACH])
    for i, name in enumerate(NAMES):
        offset = i*TAKE
        anchor = scene.objects[name]
        obj = scene.objects["Plug."+name]
        wire, press = rim(scene, anchor, surface, steel)
        indent = skin.data.shape_keys.key_blocks[name]
        indent.driver_remove("value")
        end = cancel or 73
        for f, (phase, depth, _) in enumerate(phases):
            controls[name] = phase
            controls.keyframe_insert(f'["{name}"]', frame=offset+f)
            if f <= end+12:
                for key in (indent, press):
                    key.value = depth
                    key.keyframe_insert("value", frame=offset+f)
                wire.location = (anchor.matrix_world.to_3x3() @ Vector((6, -13, 6))) * ease(end, end+12, f)
                wire.keyframe_insert("location", frame=offset+f)
        for f, hidden in [(-1, True), (0, False), (end+12, True)]:
            for field in ("hide_viewport", "hide_render"):
                setattr(wire, field, hidden)
                wire.keyframe_insert(field, frame=offset+f)
        target = anchor.location if cancel else animate(obj, surface, offset, phases)
        cam = camera(scene, anchor, offset, target)
        if i == 0:
            scene.camera = cam
        marks = [(cancel, "Отмена")] if cancel else [
            (DETACH, "Отрыв"), (JOIN, "Полёт"), (TOUCH, "Касание"), (REST, "Покой")]
        for f, title in marks+[(127, "0°"), (193, "60°")]:
            scene.timeline_markers.new(name+" · "+title, frame=offset+f)
    for curve in action_curves():
        if curve.data_path not in ("hide_render", "hide_viewport"):
            for pt in curve.keyframe_points:
                pt.interpolation = "LINEAR"
    scene.frame_set(TAKE+55)
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type == "VIEW_3D":
                space = area.spaces.active
                space.overlay.show_overlays = False
                space.region_3d.view_perspective = "CAMERA"
                space.shading.color_type = "VERTEX"
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / ("plug.blend" if not cancel else f"cancel-{cancel}.blend")
    bpy.ops.wm.save_as_mainfile(filepath=str(path), copy=True, relative_remap=True, compress=True)
    print("RESULT", json.dumps(dict(path=str(path), frames=scene.frame_end+1)))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--cancel", type=int, choices=range(1, DETACH))
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not bpy.app.background:
        raise RuntimeError("Run in background mode")
    build(args.output.resolve(), args.cancel)
