"""Render selected review views from the saved model."""
import sys
import argparse
from pathlib import Path
import bpy

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE))
from studio import VIEWS


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--optix', action='store_true')
    parser.add_argument('--size', type=int, default=1500)
    parser.add_argument('--samples', type=int, default=32)
    parser.add_argument('--preview', action='store_true')
    parser.add_argument('views', nargs='*')
    args = parser.parse_args(sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else [])
    scene = bpy.context.scene
    dest = HERE/('preview' if args.preview else 'views')
    dest.mkdir(exist_ok=True)
    if args.optix:
        prefs = bpy.context.preferences.addons['cycles'].preferences
        prefs.compute_device_type = 'OPTIX'
        devices = prefs.get_devices_for_type('OPTIX')
        assert any(d.type == 'OPTIX' for d in devices)
        for device in devices:
            device.use = device.type == 'OPTIX'
        scene.cycles.device = 'GPU'
    scene.cycles.samples = args.samples
    scene.render.use_persistent_data = True
    def still(label):
        scene.render.filepath = str(dest/(label+'.png'))
        bpy.ops.render.render(write_still=True)

    for name in args.views or VIEWS:
        scene.frame_set(list(VIEWS).index(name)+1)
        assert scene.camera.name == name
        w, h = (4, 5) if VIEWS[name][3] > 600 else (1, 1)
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
