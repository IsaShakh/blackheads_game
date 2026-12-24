"""Camera projections for inspection only. No UVs, no bake."""
from pathlib import Path
import sys
import bpy

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from render import setup, fixed, shot, still, lighting, aim, MACRO

OUT = HERE/'layers'


def isolate(scene, mat):
    # Isolate each reflection on a black substrate under the same neutral light.
    tree = mat.node_tree
    bsdf = tree.nodes['Principled BSDF']
    group = tree.nodes['Skin']

    def unlink(name, value):
        inp = bsdf.inputs[name]
        for link in list(inp.links):
            tree.links.remove(link)
        inp.default_value = value

    shot(scene, 'pathL')
    still(scene, OUT/'final', 1100, 1100, 48)
    for obj in scene.objects:
        if obj.type == 'CURVES':
            obj.hide_render = True
    unlink('Subsurface Weight', 0)
    unlink('Base Color', (0, 0, 0, 1))
    unlink('Coat Weight', 0)
    scene.view_settings.exposure += 2
    still(scene, OUT/'broad', 1100, 1100, 32)
    unlink('Specular IOR Level', 0)
    tree.links.new(group.outputs['Coat'], bsdf.inputs['Coat Weight'])
    still(scene, OUT/'narrow', 1100, 1100, 32)


def projections(scene, mat, angles_only=False):
    tree = mat.node_tree
    group = tree.nodes['Skin']
    em = tree.nodes.new('ShaderNodeEmission')
    tree.links.new(em.outputs[0], tree.nodes['Material Output'].inputs['Surface'])
    mat.cycles.emission_sampling = 'NONE'
    scene.view_settings.exposure = 0
    scene.view_settings.look = 'None'
    scene.view_settings.view_transform = 'Raw'
    scene.render.image_settings.color_depth = '16'
    scene.render.film_transparent = True
    scene.cycles.use_denoising = False
    for obj in scene.objects:
        if obj != scene.objects['Head'] and obj.type in {'MESH', 'CURVES', 'LIGHT'}:
            obj.hide_render = True

    def show(name, socket, width, gain=1., offset=0., directory=OUT):
        if gain != 1. or offset:
            op = tree.nodes.new('ShaderNodeMath')
            op.operation = 'MULTIPLY_ADD'
            tree.links.new(socket, op.inputs[0])
            op.inputs[1].default_value, op.inputs[2].default_value = gain, offset
            socket = op.outputs[0]
        tree.links.new(socket, em.inputs['Color'])
        still(scene, directory/name, width, width, 4)

    def layer(key):
        vertex = tree.nodes.new('ShaderNodeVertexColor')
        vertex.layer_name = key
        return vertex.outputs

    head = scene.objects['Head']
    ok, p, _, _ = head.ray_cast((0, -65, 1), (0, 1, 0))
    assert ok
    for angle, label in [(-32, 'tiltR'), (32, 'tiltL')]:
        aim(scene.camera, p, angle, 7.6)
        show(label, group.outputs['Pits mm'], 900, -7.5, .2)
    if angles_only:
        return

    shot(scene, 'pathL')
    scene.view_settings.view_transform = 'Standard'
    show('base', group.outputs['Base color'], 1100)
    scene.view_settings.view_transform = 'Raw'
    show('height', group.outputs['Height mm'], 1100, 14., .5)
    show('roughness', group.outputs['Roughness'], 1100)
    show('influence', layer('Region')[0], 1100)
    aim(scene.camera, (0, 0, 9), 0, 165)
    scene.view_settings.view_transform = 'Standard'
    show('face', group.outputs['Base color'], 1500)
    scene.view_settings.view_transform = 'Raw'
    for key in ['Region', 'Lower', 'Margin', 'Follicle', 'Film', 'Zones', 'Relief']:
        rgb, alpha = layer(key)
        show(key, rgb, 900)
        show(key+'A', alpha, 900)
    show('scatter', group.outputs['Scatter mm'], 900, .5)
    aim(scene.camera, (0, 20, -23), 47, 220)
    show('neck', layer('Lower')[1], 900)
    shot(scene, 'lining')
    show('protected', layer('Margin')[0], 900)
    for name in MACRO:
        shot(scene, name)
        show(name, group.outputs['Pits mm'], 900, -7.5, .2, OUT/'pits')
    shot(scene, 'tip')
    show('detail', group.outputs['Micro mm'], 900, 16., .5)
    # Pixel-locked paired observation from different distances (orthographic).
    scene.camera.location.y += 72
    show('repeat', group.outputs['Pits mm'], 900, -7.5, .2)


def main():
    scene = bpy.context.scene
    setup(scene)
    fixed(scene)
    lighting(scene, 'neutral')
    mat = scene.objects['Head'].active_material
    isolate(scene, mat)
    projections(scene, mat, 'reflections' in sys.argv)
    print('RESULT PASS layers')


if __name__ == '__main__':
    main()
