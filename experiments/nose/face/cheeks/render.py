"""А4.1.3. Orbit the saved sculpture, keeping the lights fixed in world space."""
import argparse
from math import cos, radians, sin
from pathlib import Path
import sys

import bpy
from mathutils import Vector

HERE = Path(__file__).resolve().parent
TARGET = Vector((0, 26, 6))
DISTANCE = 360
STEP = .75
LAST = 240


def aim(obj, pos):
    obj.location = pos
    obj.rotation_euler = (TARGET - obj.location).to_track_quat('-Z', 'Y').to_euler()


def configure(scene):
    assert bpy.app.version == (5, 2, 6)
    assert scene.render.engine == 'CYCLES' and scene.objects['Head'].type == 'MESH'
    prefs = bpy.context.preferences.addons['cycles'].preferences
    prefs.compute_device_type = 'OPTIX'
    devices = prefs.get_devices_for_type('OPTIX')
    for device in devices:
        device.use = device.type == 'OPTIX'
    active = [d.name for d in devices if d.use]
    assert active, 'OptiX device required'
    print('Cycles OPTIX', active, flush=True)
    scene.cycles.device = 'GPU'
    scene.cycles.use_adaptive_sampling = False
    scene.cycles.use_denoising = True
    scene.cycles.denoising_input_passes = 'RGB_ALBEDO_NORMAL'
    scene.cycles.seed = 0
    scene.cycles.use_animated_seed = False
    scene.render.use_persistent_data = True
    scene.render.image_settings.color_mode = 'RGB'
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.compression = 15
    scene.timeline_markers.clear()
    scene.camera = scene.objects['front']
    scene.camera.data.lens = 90
    scene.camera.data.sensor_width = 36
    scene.camera.data.sensor_fit = 'HORIZONTAL'
    scene.camera.data.dof.use_dof = False
    scene.view_settings.exposure = -1.08
    # A single constant BSDF also removes the iris and pupil value studies.
    grey = bpy.data.materials.new('Inspection grey')
    inputs = grey.node_tree.nodes['Principled BSDF'].inputs
    inputs['Base Color'].default_value = (.31, .31, .31, 1)
    inputs['Roughness'].default_value = .33
    bpy.context.view_layer.material_override = grey


def lighting(scene, rake=0):
    for obj in scene.objects:
        if obj.type == 'LIGHT':
            obj.hide_render = True

    def box(name, pos, width, height, power):
        obj = scene.objects[name]
        obj.hide_render = False
        obj.data.shape = 'RECTANGLE'
        obj.data.size, obj.data.size_y, obj.data.energy = width, height, power
        aim(obj, pos)

    if rake:
        box('Softbox', (rake*360, -70, 95), 85, 290, 3850000)
        box('Fill', (-rake*240, -265, 100), 355, 355, 940000)
    else:
        for sign, label in ((-1, 'Softbox'), (1, 'Fill')):
            box(label, (sign*218, -305, 83), 82, 272, 1650000)
        box('Bounce', (0, -180, 370), 340, 260, 1820000)
        box('Rim', (0, 313, 210), 315, 145, 2450000)
        box('Strip', (0, -312, -125), 226, 79, 310000)


def shot(scene, angle, width, samples, path):
    a = radians(angle)
    aim(scene.camera, TARGET + DISTANCE * Vector((sin(a), -cos(a), 0)))
    bpy.context.view_layer.update()
    scene.render.resolution_x, scene.render.resolution_y = width, width*7//12
    scene.cycles.samples = samples
    path.parent.mkdir(parents=True, exist_ok=True)
    scene.render.filepath = str(path)
    if 'FINISHED' not in bpy.ops.render.render(write_still=True):
        raise RuntimeError(path)
    print('Saved', angle, path.name, flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['stills', 'turn', 'preview'])
    options = parser.parse_args(sys.argv[sys.argv.index('--')+1:])
    scene = bpy.context.scene
    configure(scene)
    lighting(scene)
    if options.mode == 'turn':
        def orbit(scene, depsgraph):
            a = radians(-90 + STEP*scene.frame_current)
            aim(scene.camera, TARGET + DISTANCE * Vector((sin(a), -cos(a), 0)))

        scene.frame_start, scene.frame_end = 0, LAST
        scene.render.resolution_x, scene.render.resolution_y = 1440, 840
        scene.render.fps = 30
        scene.cycles.samples = 20
        dest = HERE/'cache'/'frames'
        dest.mkdir(parents=True, exist_ok=True)
        scene.render.filepath = str(dest/'###')
        bpy.app.handlers.frame_change_pre.append(orbit)
        try:
            if 'FINISHED' not in bpy.ops.render.render(animation=True):
                raise RuntimeError('Incomplete turn')
        finally:
            bpy.app.handlers.frame_change_pre.remove(orbit)
    elif options.mode == 'preview':
        for a in (0, 30, 45, 60, 90):
            shot(scene, a, 960, 8, HERE/'cache'/f'preview{a}.png')
        lighting(scene, 1)
        shot(scene, 0, 960, 8, HERE/'cache'/'rake.png')
    else:
        for label, angle in [('front', 0), ('right45', -45), ('left45', 45),
                             ('right60', -60), ('left60', 60)]:
            shot(scene, angle, 2304, 48, HERE/'views'/f'{label}.png')
        for side, direction in [('right', -1), ('left', 1)]:
            lighting(scene, direction)
            for angle in (-30, 0, 30):
                shot(scene, angle, 1728, 40, HERE/'views'/f'rake-{side}{angle:+}.png')
    print('RESULT PASS', options.mode)


if __name__ == '__main__':
    main()
