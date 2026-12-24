"""Camera moves on a stationary head. The lighting rig is frozen at frame 1."""
from math import cos, radians, sin
from pathlib import Path
import sys
import bpy
from mathutils import Vector

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from render import setup, fixed, aim, lighting, still
from sequences import CLIPS, travel


def pose(cam, label, frame, tip):
    t = frame/(CLIPS[label][0]-1)
    if label == 'turn':
        a = radians(-90+180*t)
        cam.data.type = 'PERSP'
        cam.data.lens = 120
        axis = Vector((sin(a), -cos(a), 0))
        cam.location = Vector((0, 76, 15))+axis*820
        cam.rotation_euler = (-axis).to_track_quat('-Z', 'Y').to_euler()
    elif label == 'zoom':
        # Keep the tip plane at a known horizontal field of view throughout.
        f = t*t*(3-2*t)
        d = 760*(74/760)**f
        width = 195*(7.6/195)**f
        cam.data.type = 'PERSP'
        cam.data.lens = d*cam.data.sensor_width/width
        cam.location = tip + Vector((0, -d, 15*(1-f)))
        cam.rotation_euler = Vector((0, 1, 0)).to_track_quat('-Z', 'Y').to_euler()
    else:
        side = 1 if label == 'left' else -1
        # The constant orthographic axis gives a known pixel shift on ALL depths.
        a = radians(32*side)
        dx, dz = travel(label, frame)
        center = Vector((0, -22.6, 1)) + Vector((cos(a)*dx, sin(a)*dx, dz))/40
        aim(cam, center, 32*side, 21.6)


def record(scene, label, preview):
    count, width, height, samples = CLIPS[label]
    if label in ('left', 'right'):
        lighting(scene, 'neutral')
    folder = HERE/'cache'/('test' if preview else 'frames')/label
    folder.mkdir(parents=True, exist_ok=True)
    tip = scene.objects['Head'].ray_cast((0, -65, 1), (0, 1, 0))[1]
    if preview:
        for i in [0, count//4, count//2, 3*count//4, count-1]:
            pose(scene.camera, label, i, tip)
            still(scene, folder/f'{i:03d}', width, height, samples)
        return

    def change(scene, depsgraph):
        pose(scene.camera, label, scene.frame_current, tip)

    scene.frame_start, scene.frame_end = 0, count-1
    scene.render.fps = 24
    scene.render.resolution_x, scene.render.resolution_y = width, height
    scene.cycles.samples = samples
    scene.render.filepath = str(folder/'###')
    bpy.app.handlers.frame_change_pre.append(change)
    try:
        assert 'FINISHED' in bpy.ops.render.render(animation=True)
    finally:
        bpy.app.handlers.frame_change_pre.remove(change)
    assert all((folder/f'{i:03d}.png').is_file() for i in range(count))


def main():
    tags = sys.argv[sys.argv.index('--')+1:]
    preview = 'test' in tags
    for tag in [i for i in tags if i != 'test'] or CLIPS:
        bpy.ops.wm.open_mainfile(filepath=str(HERE/'skin.blend'))
        scene = bpy.context.scene
        setup(scene)
        fixed(scene)
        record(scene, tag, preview)
        print('RESULT PASS', tag, flush=True)


if __name__ == '__main__':
    main()
