"""Exercise the controls on the reopened material, without saving any changes."""
from pathlib import Path
import sys
import bpy
import numpy as np

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from render import fixed, setup, shot, still


def main():
    scene = bpy.context.scene
    setup(scene)
    fixed(scene)
    shot(scene, 'tip')
    scene.cycles.use_denoising = False
    scene.view_settings.exposure = 0
    scene.view_settings.look = 'None'
    scene.view_settings.view_transform = 'Raw'
    scene.render.dither_intensity = 0
    scene.render.image_settings.color_depth = '16'
    for obj in scene.objects:
        if obj != scene.objects['Head'] and obj.type in {'MESH', 'CURVES', 'LIGHT'}:
            obj.hide_render = True
    mat = scene.objects['Head'].active_material
    mat.cycles.emission_sampling = 'NONE'
    tree = mat.node_tree
    group = tree.nodes['Skin']
    em = tree.nodes.new('ShaderNodeEmission')
    tree.links.new(em.outputs[0], tree.nodes['Material Output'].inputs['Surface'])
    level = tree.nodes.new('ShaderNodeMath')
    level.operation = 'MULTIPLY_ADD'
    level.inputs[1].default_value = -7.5
    level.inputs[2].default_value = .2
    tree.links.new(level.outputs[0], em.inputs[0])

    for control, output in [('Density', 'Pits mm'), ('Pore depth', 'Pits mm'),
                            ('Micro relief', 'Micro mm'), ('Broad weight', 'Broad'),
                            ('Oil weight', 'Coat')]:
        tree.links.new(group.outputs[output], level.inputs[0])
        if output in ('Broad', 'Coat'):
            level.inputs[1].default_value = .7
        knob = group.inputs[control]
        assert knob.default_value == 1.
        for value in [1., 0.]:
            knob.default_value = value
            path = HERE/'cache'/'controls'/(control.replace(' ', '_')+str(int(value)))
            still(scene, path, 192, 192, 2)
            image = bpy.data.images.load(str(path.with_suffix('.png')), check_existing=False)
            image.colorspace_settings.name = 'Non-Color'
            pixels = np.empty(192*192*4, 'f')
            image.pixels.foreach_get(pixels)
            bpy.data.images.remove(image)
            error = float(np.max(np.abs(pixels[::4]-.2)))
            assert (error > .001 if value else error < .00004), (control, value, error)
            print('PASS', control, value, output, error)
        knob.default_value = 1.
    print('RESULT PASS controls')


if __name__ == '__main__':
    main()
