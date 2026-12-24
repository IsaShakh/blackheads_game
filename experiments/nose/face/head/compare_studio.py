"""Compare the studio actually saved in two Cycles files, camera by camera."""
import json
from pathlib import Path
import sys

import bpy


def studio(scene):
    values = {}
    lights = sorted((o for o in scene.objects if o.type == 'LIGHT'), key=lambda o: o.name)
    view = scene.view_settings
    for frame in range(scene.frame_start, scene.frame_end+1):
        scene.frame_set(frame)
        cam = scene.camera
        lens = cam.data
        bg = scene.world.node_tree.nodes['Background']
        environment = [bg.inputs['Strength'].default_value]
        color = bg.inputs['Color']
        if color.is_linked:
            mix = color.links[0].from_node
            ray = mix.inputs[0].links[0]
            environment.extend([mix.type, mix.blend_type, ray.from_node.type,
                                ray.from_socket.name, list(mix.inputs[1].default_value),
                                list(mix.inputs[2].default_value)])
        else:
            environment.append(list(color.default_value))
        shot = {
            'environment': environment,
            'render': [scene.render.engine, scene.cycles.max_bounces, scene.cycles.samples,
                       scene.cycles.use_denoising, scene.cycles.use_adaptive_sampling,
                       scene.cycles.adaptive_threshold, scene.cycles.seed,
                       scene.cycles.denoising_input_passes, scene.cycles.denoiser,
                       scene.render.resolution_percentage, scene.render.filter_size],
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
    name = 'studio.json' if 'Portrait lights' in bpy.context.scene.objects else 'clay-studio.json'
    path = Path(__file__).parent/'preview'/name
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
        print('PASS matching cameras, lamps, environment and view settings', len(current), 'frames')
    else:
        raise ValueError('Specify before or after')


if __name__ == '__main__':
    main()
