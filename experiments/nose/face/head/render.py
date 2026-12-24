"""Render selected review views from the saved model."""
import sys
import argparse
from pathlib import Path
import bpy

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path[:0] = [str(HERE), str(HERE.parents[1])]
from studio import VIEWS


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--optix', action='store_true')
    parser.add_argument('--size', type=int, default=1500)
    parser.add_argument('--samples', type=int, default=32)
    parser.add_argument('--preview', action='store_true')
    parser.add_argument('--large', action='store_true', help='Save additional full-resolution portraits')
    parser.add_argument('--study', type=str, help='Separate subdirectory within preview/')
    parser.add_argument('--relight', action='store_true', help='Render the previous portrait with current lighting')
    parser.add_argument('--saved', action='store_true', help='Render the saved portrait without regenerating hair')
    parser.add_argument('--portrait', action='store_true', help='Build portrait in memory')
    parser.add_argument('--save-portrait', action='store_true', help='Also write local portrait.blend')
    parser.add_argument('views', nargs='*')
    args = parser.parse_args(sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else [])
    scene = bpy.context.scene
    if args.save_portrait and not args.portrait:
        parser.error('--save-portrait needs --portrait')
    dest = HERE/('preview' if args.preview else 'views')
    if args.study:
        if not args.study.isalnum():
            parser.error('Use a simple alphanumeric study name')
        dest = HERE/'preview'/args.study
    if args.relight or args.saved:
        if args.portrait or not args.views or 'Portrait lights' not in scene.objects:
            parser.error('Specify cameras and load an existing portrait for --relight or --saved')
        if args.relight:
            from portrait import lighting
            # The previous scene predates the rear cameras. Reuse the
            # actual camera objects of this revision, in memory only.
            missing = [v for v in args.views if v not in scene.objects]
            if missing:
                with bpy.data.libraries.load(str(HERE/'portrait.blend')) as (_, incoming):
                    incoming.objects = missing.copy()  # Blender replaces entries on load.
                scene.frame_end = len(VIEWS)
                for name, camera in zip(missing, incoming.objects, strict=True):
                    assert camera and camera.type == 'CAMERA'
                    scene.collection.objects.link(camera)
                    frame = list(VIEWS).index(name)+1
                    scene.timeline_markers.new(name, frame=frame).camera = camera
            lighting(scene)
            dest = HERE/'preview'/'relit'
        else:
            dest = dest/'portrait'
    if args.portrait:
        from portrait import dress, save_portrait
        if not bpy.app.background:
            raise RuntimeError('The appearance study is background-only')
        dress(scene)
        for label, (_, _, _, distance) in VIEWS.items():
            if distance == 728:
                camera = bpy.data.objects[label].data
                camera.lens, camera.shift_y = 102, .04
                # Allow space for the ears while retaining the same optics.
                camera.shift_x = {'match': .026, 'aligned': .026, 'right45': -.035}.get(label, 0.)
        long_lens = bpy.data.objects['portrait31'].data
        long_lens.lens, long_lens.shift_y, long_lens.shift_x = 124, .04, .023
        side = bpy.data.objects['side85'].data
        side.lens, side.shift_y = 131, .04
        if args.save_portrait:
            save_portrait(scene, (dest if args.study else HERE)/'portrait.blend')
        dest = dest/'portrait'
        if not args.views:
            args.views = ['front', 'match', 'left90', 'near_profile', 'aligned', 'right45',
                          'eyes', 'lips', 'cheeks', 'nose00', 'rear', 'rear_left', 'rear_right',
                          'full_profile', 'overhead', 'tie', 'behind_left', 'behind_right', 'portrait31', 'side85']
    if args.large:
        if not args.saved:
            parser.error('--large requires --saved')
        dest = dest/'large'
    dest.mkdir(exist_ok=True, parents=True)
    if args.optix:
        prefs = bpy.context.preferences.addons['cycles'].preferences
        prefs.compute_device_type = 'OPTIX'
        devices = prefs.get_devices_for_type('OPTIX')
        assert any(d.type == 'OPTIX' for d in devices)
        for device in devices:
            device.use = device.type == 'OPTIX'
        scene.cycles.device = 'GPU'
    scene.cycles.samples = args.samples
    if args.large:
        scene.cycles.use_adaptive_sampling = False
        scene.cycles.denoising_input_passes = 'RGB_ALBEDO_NORMAL'
    print('Cycles', scene.cycles.device, 'samples', scene.cycles.samples,
          'adaptive', scene.cycles.use_adaptive_sampling, 'denoise', scene.cycles.use_denoising,
          'size', args.size, flush=True)
    scene.render.use_persistent_data = True
    def still(label):
        scene.render.filepath = str(dest/(label+'.png'))
        result = bpy.ops.render.render(write_still=True)
        assert 'FINISHED' in result and Path(scene.render.filepath).is_file(), label

    for name in args.views or list(VIEWS)[:20] + ['crown', 'rear']:
        scene.frame_set(list(VIEWS).index(name)+1)
        assert scene.camera.name == name
        w, h = (4, 5) if VIEWS[name][3] > 600 else (1, 1)
        if name == 'overhead':
            w, h = 1, 1
        if name == 'eyes':
            w, h = 2, 1
        scene.render.resolution_x = args.size*w//max(w, h)
        scene.render.resolution_y = args.size*h//max(w, h)
        if name == 'clay':
            bpy.context.view_layer.material_override = bpy.data.materials['Neutral clay']
        still(name)
        bpy.context.view_layer.material_override = None
    if not args.views:
        # Comparison plates are rendered in this process only. Neither
        # model on disk changes and the cameras, tonemapping and lights match.
        for obj in scene.objects:
            if obj.type == 'MESH':
                obj.hide_render = True
        with bpy.data.libraries.load(str(HERE.parents[1]/'nose.blend')) as (_, data):
            data.objects = ['Nose']
        nose = data.objects[0]
        scene.collection.objects.link(nose)
        nose.hide_render = False
        nose.hide_viewport = False
        nose.hide_set(False)
        nose.data.materials.clear()
        nose.data.materials.append(bpy.data.materials['Neutral clay'])
        scene.render.resolution_x = scene.render.resolution_y = args.size
        for name in ('nose00', 'nose45', 'nose60'):
            scene.frame_set(list(VIEWS).index(name)+1)
            still('source-'+name)
        bpy.data.objects.remove(nose, do_unlink=True)
        for obj in scene.objects:
            if obj.type == 'MESH':
                obj.hide_render = False
        # Flat emission for true orthographic silhouettes.
        ink = bpy.data.materials.new('Silhouette')
        emission = ink.node_tree.nodes.new('ShaderNodeEmission')
        emission.inputs['Color'].default_value = (0, 0, 0, 1)
        out = ink.node_tree.nodes['Material Output']
        ink.node_tree.links.new(emission.outputs[0], out.inputs[0])
        bpy.context.view_layer.material_override = ink
        bg = scene.world.node_tree.nodes.get('Background')
        bg.inputs['Color'].default_value = (1, 1, 1, 1)
        bg.inputs['Strength'].default_value = 1
        scene.view_settings.view_transform = 'Standard'
        scene.view_settings.look = 'None'
        scene.view_settings.exposure = 0
        scene.cycles.samples = 8
        scene.cycles.use_denoising = False
        scene.render.resolution_x, scene.render.resolution_y = 840, 1050
        for name in ('front', 'left45', 'left90'):
            scene.frame_set(list(VIEWS).index(name)+1)
            scene.camera.data.type = 'ORTHO'
            scene.camera.data.ortho_scale = 278
            still('silhouette-'+name)
    print('RESULT', dest)


if __name__ == '__main__':
    main()
