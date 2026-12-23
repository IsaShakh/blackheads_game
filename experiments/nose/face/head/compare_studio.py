"""Compare the studio actually saved in two Cycles files, camera by camera."""
import json
from pathlib import Path
import sys

import bpy


def studio(scene):
    values = {}
    lights = sorted((o for o in scene.objects if o.type == 'LIGHT'), key=lambda o: o.name)
    view = scene.view_settings
    for frame in (1, 2, 4, 7, 10, 20, 30, 31):
        scene.frame_set(frame)
        cam = scene.camera
        lens = cam.data
        shot = {
            'camera': [cam.name, lens.type, lens.lens, lens.sensor_width, lens.sensor_height,
                       lens.sensor_fit, lens.shift_x, lens.shift_y, lens.dof.use_dof,
                       *[list(row) for row in cam.matrix_world]],
            'view': [view.view_transform, view.exposure, view.look, view.gamma],
        }
        for lamp in lights:
            data = lamp.data
            shot[lamp.name] = [data.type, data.shape, data.size, data.size_y, data.energy,
                               list(data.color), lamp.hide_render, lamp.visible_glossy,
                               *[list(row) for row in lamp.matrix_world]]
        values[str(frame)] = shot
    return values


def main():
    path = Path(__file__).parent/'preview'/'studio.json'
    mode, = sys.argv[sys.argv.index('--')+1:]
    current = studio(bpy.context.scene)
    if mode == 'before':
        path.parent.mkdir(exist_ok=True)
        path.write_text(json.dumps(current), encoding='utf8')
    elif mode == 'after':
        previous = json.loads(path.read_text(encoding='utf8'))
        assert previous.keys() == current.keys()
        for frame, shot in current.items():
            other = previous[frame]
            assert shot.keys() == other.keys(), frame
            for key, value in shot.items():
                assert value == other[key], (frame, key, value, other[key])
        print('PASS matching cameras, lamps and view settings', len(current), 'frames')
    else:
        raise ValueError('Specify before or after')


if __name__ == '__main__':
    main()
