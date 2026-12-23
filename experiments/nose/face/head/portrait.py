"""Cycles portrait study. The optional saved copy is separate from the sculpt."""
from pathlib import Path
import bpy
import numpy as np
from forms import EYE_X, EYE_Z, lip_lines, margins, ramp, g


def color_layer(mesh, label, values):
    data = mesh.color_attributes.new(name=label, type='FLOAT_COLOR', domain='POINT')
    data.data.foreach_set('color', np.asarray(values, 'f').ravel())


def tint(mesh):
    xyz = np.empty((len(mesh.vertices), 3), 'f')
    mesh.vertices.foreach_get('co', xyz.ravel())
    x, y, z = xyz.T
    u = np.abs(x)
    front = ramp(y, 65, 24)
    base = np.full((len(x), 4), (.495, .258, .16, 1), 'f')

    def stain(mask, rgb):
        base[:, :3] += (np.array(rgb, 'f')-base[:, :3])*mask[:, None]

    # Pigment, capillaries and colder shadows across the orbital and muzzle planes.
    blush = g((u-36)/22)*g((z-6)/19)
    nose = g((u/16)**2)*g(z/15)
    stain(.54*front*(blush+nose), (.55, .19, .134))
    stain(.52*g((y-95)/23)*g((z-14)/27)*ramp(u, 55, 69), (.53, .163, .11))
    stain(.53*front*g((u-23)/13)*g((z-25)/7), (.294, .113, .082))
    stain(.43*front*g((u-31)/22)*g((z-37)/10), (.315, .126, .078))
    stain(.45*front*g((u-12)/4)*g((z+4)/4), (.39, .125, .09))
    stain(.57*front*g((u-21.7)/3)*g((z+30)/3), (.25, .079, .044))
    stain(.31*front*g(u/24)*g((z+15)/5.8), (.31, .178, .112))
    part, edge, bottom = lip_lines(x)
    h = z-part
    red = ramp(h-edge, 1.42, -1.48)*ramp(h+bottom, -1.45, 1.75)*ramp(u, 23.88, 20.86)*front
    stain(.97*red, (.328, .103, .091))
    stain(.51*red*ramp(h, -.1, 3.78), (.203, .061, .054))
    stain(.34*red*g((h+4)/3.4), (.511, .143, .143))
    stain(.35*red*g(h/.64), (.119, .012, .009))
    t, top, low = margins(x)
    edge_dist = np.minimum(abs(z-EYE_Z-top), abs(z-EYE_Z-low))
    lid = ramp(t, -.05, .09)*ramp(t, 1.085, .94)*front
    tear = g((u-17.7)/2.33)*g((z-30)/1.77)*front
    stain(.79*lid*g(edge_dist/1.63), (.378, .126, .106))
    stain(.32*lid*g((z-EYE_Z-low+3.06-.095*(u-EYE_X))/.46), (.29, .124, .096))
    stain(.94*lid*g((z-EYE_Z-top-.35)/.91), (.082, .026, .016))
    stain(.93*tear, (.453, .093, .074))
    stain(.77*front*g((u-42)/5.7)*g((z-34)/2.75), (.129, .042, .027))
    stain(.54*front*g((u-32)/16)*g((z-51)/3.45), (.194, .101, .081))
    wet = np.clip(tear+lid*g(edge_dist/.796), 0, 1)
    # A small number of irregular pigment marks with a fixed seed.
    rng = np.random.default_rng(4112)
    region = (y < 43) & (abs(z-10) < 70)
    indices = np.flatnonzero(region)
    xx, zz = x[indices], z[indices]
    flecks = np.zeros_like(x)
    for _ in range(110):
        cx = rng.uniform(-52, 52)
        cz = rng.normal(3, 18)
        if abs(cx) < 20 and cz < -11:
            continue
        r = rng.uniform(.26, .68)
        pick = (abs(xx-cx) < r*3) & (abs(zz-cz) < r*3)
        idx = indices[pick]
        flecks[idx] = rng.uniform(.09, .27)*g((x[idx]-cx)/r)*g((z[idx]-cz)/(r*1.1))
    stain(flecks, (.118, .031, .014))
    color_layer(mesh, 'Pigment', base)
    properties = np.stack((red, wet, nose*front, np.ones_like(x)), axis=1)
    color_layer(mesh, 'Zones', properties)


class Shader:
    def __init__(self, name):
        self.mat = bpy.data.materials.new(name)
        self.tree = self.mat.node_tree
        self.bsdf = self.tree.nodes['Principled BSDF']
        self.xyz = self.node('TexCoord').outputs['Object']

    def node(self, kind, **inputs):
        n = self.tree.nodes.new('ShaderNode'+kind)
        for key, value in inputs.items():
            self.attach(n, key, value)
        return n

    def attach(self, node, key, value):
        if isinstance(value, bpy.types.NodeSocket):
            self.tree.links.new(value, node.inputs[key])
        else:
            node.inputs[key].default_value = value

    def math(self, op, a, b=0.):
        n = self.node('Math')
        n.operation = op
        self.attach(n, 0, a)
        self.attach(n, 1, b)
        return n.outputs[0]

    def product(self, a, b):
        return self.math('MULTIPLY', a, b)

    def add(self, *args):
        val = args[0]
        for x in args[1:]:
            val = self.math('ADD', val, x)
        return val

    def field(self, freq, detail, distortion=0., coord=None):
        n = self.node('TexNoise', Vector=self.xyz if coord is None else coord,
                      Scale=freq, Detail=detail, Roughness=.61, Distortion=distortion)
        return self.add(n.outputs['Fac'], -.5)

    def attr(self, name):
        n = self.node('VertexColor')
        n.layer_name = name
        return n.outputs['Color']

    def rgb(self, r, g, b):
        return self.node('CombineXYZ', X=r, Y=g, Z=b).outputs[0]

    def set(self, **args):
        for key, value in args.items():
            self.attach(self.bsdf, key.replace('_', ' '), value)
        return self.mat


def complexion():
    s = Shader('Portrait • complexion')
    mul, add = s.product, s.add
    lip, tear, nose = s.node('SeparateXYZ', Vector=s.attr('Zones')).outputs
    patches = s.field(.112, 4, .31)
    grain = s.field(1.61, 2, .5)
    fine = s.field(4.29, 1.7, .39)
    cells = s.node('TexVoronoi', Vector=s.xyz, Scale=1.77)
    d = cells.outputs['Distance']
    pits = s.math('MAXIMUM', 0., add(.41, mul(d, -1.42)))
    uneven = s.field(.62, 3., .4)
    pits = mul(pits, add(.81, mul(lip, -.77), mul(uneven, .48)))
    # Broad colour changes, fine relief and directional striations on the lips.
    variation = add(mul(patches, .32), mul(uneven, .36), mul(fine, .24), mul(pits, -.72))
    warmth = s.field(.26, 3.5, .47)
    mult = s.rgb(add(1., variation), add(1., variation, mul(warmth, .46)),
                 add(1., variation, mul(warmth, .53)))
    color = s.node('VectorMath')
    color.operation = 'MULTIPLY'
    s.attach(color, 0, s.attr('Pigment'))
    s.attach(color, 1, mult)
    x, y, z = s.node('SeparateXYZ', Vector=s.xyz).outputs
    lines = s.field(1.1, 3, .48, s.rgb(add(x, mul(grain, .26)), mul(y, .145), mul(z, .17)))
    relief = add(mul(grain, .49), mul(fine, .19), mul(pits, -.71),
                 mul(lip, mul(lines, 2.36)))
    bump = s.node('Bump', Height=relief, Strength=.74, Distance=.236)
    rough = add(.391, mul(uneven, .24), mul(patches, .21), mul(lip, -.045),
                mul(tear, -.15), mul(nose, -.045))
    s.bsdf.subsurface_method = 'RANDOM_WALK'
    return s.set(Base_Color=color.outputs[0], Normal=bump.outputs[0], Roughness=rough,
                 Specular_IOR_Level=.548, IOR=1.44, Subsurface_Weight=.47,
                 Subsurface_Radius=(1., .42, .24), Subsurface_Scale=1.32,
                 Coat_Normal=bump.outputs[0], Coat_Weight=add(mul(tear, .52), mul(lip, .061)),
                 Coat_Roughness=.23)


def ocular(side):
    # Analytic pigment in object space, beneath the glossy corneal highlight.
    s = Shader('Portrait • iris '+str(side))
    mul, add = s.product, s.add
    x, y, z = s.node('SeparateXYZ', Vector=s.xyz).outputs
    a, b = add(x, -side*EYE_X), add(z, -EYE_Z+.12)
    r = s.math('SQRT', add(mul(a, a), mul(b, b)))
    radial = s.math('DIVIDE', 1., s.math('MAXIMUM', .1, r))
    rays = s.rgb(mul(a, radial), mul(b, radial), add(mul(r, .036), side*4))
    strands = add(mul(s.field(19., 3., .29, rays), .84), mul(s.field(45., 2., .21, rays), .49))
    iris = add(.65, mul(strands, 1.49), mul(s.field(1.9, 3), .66))
    sclera = add(.545, mul(s.field(1.76, 2, .5), .16))
    band = s.node('ValToRGB', Fac=mul(add(r, mul(strands, .19)), 1/15))
    stops = band.color_ramp.elements
    stops.remove(stops[1])
    stops[0].color = (.0015, .0009, .0006, 1)
    for radius, c in [
        (2.18, (.002, .0011, .001)), (2.34, (.024, .009, .004)),
        (2.98, (.078, .032, .011)), (3.48, (.067, .026, .009)),
        (4.38, (.053, .023, .009)), (5.04, (.023, .012, .008)),
        (5.37, (.024, .015, .014)), (5.56, (.086, .066, .062)),
        (5.93, (.248, .218, .212)), (6.65, (.474, .421, .39)),
        (8.92, (.522, .421, .373)), (12.6, (.405, .199, .16))]:
        stops.new(radius/15).color = (*c, 1)
    fac = s.math('MINIMUM', 1., s.math('MAXIMUM', 0., mul(add(6.11, mul(r, -1.)), 1.53)))
    shade = s.math('MINIMUM', 1., s.math('MAXIMUM', .16, add(.78, mul(b, -.148), mul(a, side*.019))))
    tint = mul(shade, add(mul(iris, fac), mul(sclera, s.math('SUBTRACT', 1, fac))))
    n = s.node('VectorMath')
    n.operation = 'SCALE'
    s.attach(n, 0, band.outputs[0])
    s.attach(n, 'Scale', tint)
    # Small irregular vessels toward the corners of the sclera.
    waviness = s.field(.56, 3., .26)
    coords = s.rgb(mul(a, .28), mul(y, .07), add(b, mul(waviness, .95)))
    web = s.node('TexVoronoi', Vector=coords, Scale=.82)
    web.feature = 'DISTANCE_TO_EDGE'
    line = s.math('MAXIMUM', 0., add(1., mul(web.outputs[0], -28)))
    outer = s.math('MINIMUM', 1., s.math('MAXIMUM', 0., mul(add(r, -6.8), .18)))
    veins = s.node('MixRGB')
    s.attach(veins, 0, mul(.29, mul(line, outer)))
    s.attach(veins, 1, n.outputs[0])
    s.attach(veins, 2, (.37, .054, .038, 1))
    return s.set(Base_Color=veins.outputs[0], IOR=1.376, Roughness=.123,
                 Coat_Weight=.21, Coat_Roughness=.051, Specular_IOR_Level=.355)


def dress(scene):
    face = bpy.data.objects['Head']
    from groom import groom
    groom(face)
    tint(face.data)
    face.data.materials[0] = complexion()
    for side, label in ((1, 'L'), (-1, 'R')):
        obj = bpy.data.objects['Globe.'+label]
        mat = ocular(side)
        for idx in range(len(obj.data.materials)):
            obj.data.materials[idx] = mat

    # A portrait key and broad fill, with a neutral seamless background.
    bg = scene.world.node_tree.nodes['Background']
    ray = scene.world.node_tree.nodes.new('ShaderNodeLightPath')
    mix = scene.world.node_tree.nodes.new('ShaderNodeMixRGB')
    mix.inputs[1].default_value = (.211, .22, .257, 1)
    mix.inputs[2].default_value = (1.04, 1.01, 1.065, 1)
    scene.world.node_tree.links.new(ray.outputs['Is Camera Ray'], mix.inputs[0])
    scene.world.node_tree.links.new(mix.outputs[0], bg.inputs['Color'])
    bg.inputs['Strength'].default_value = 1
    scene.view_settings.exposure = -1.02
    scene.view_settings.look = 'AgX - Medium High Contrast'
    scene.cycles.max_bounces = 5
    scene.cycles.transparent_max_bounces = 8
    for name, pos, size, power in [
            ('Softbox', (-85, -400, 268), 240, 5720000),
            ('Fill', (252, -262, 99), 325, 1660000),
            ('Bounce', (-54, -215, -162), 203, 414000),
            ('Rim', (189, 249, 218), 227, 750000),
            ('Strip', (-256, 150, 93), 213, 780000)]:
        obj = bpy.data.objects[name]
        obj.visible_glossy = name not in {'Bounce', 'Fill'}
        obj.location = pos
        obj.rotation_euler = (-obj.location).to_track_quat('-Z', 'Y').to_euler()
        obj.data.size, obj.data.energy = size, power
        if name == 'Softbox':
            obj.data.shape = 'RECTANGLE'
            obj.data.size_y = 154


def save_portrait(scene, path):
    """Make the lighting and generated strands explorable with F12."""
    def layout(tree):
        # Shared inputs must be to the left of every consumer.
        depths = {}
        def visit(node, level):
            if depths.get(node, -1) >= level:
                return
            depths[node] = level
            for sock in node.inputs:
                for link in sock.links:
                    visit(link.from_node, level+1)
        for node in tree.nodes:
            if node.type in {'OUTPUT_MATERIAL', 'OUTPUT_WORLD'}:
                visit(node, 0)
        rows = {}
        for node in tree.nodes:
            level = depths.get(node, 0)
            node.location = (420-345*level, rows.get(level, 0))
            rows[level] = node.location.y - (810 if node.type == 'BSDF_PRINCIPLED' else 490)

    layout(scene.world.node_tree)
    for mat in bpy.data.materials:
        if mat.users:
            layout(mat.node_tree)
            if mat.name == 'Portrait • complexion':
                mat.diffuse_color = (.495, .258, .16, 1)
            elif mat.name in {'Espresso', 'Brow', 'Lash'}:
                mat.diffuse_color = (.012, .008, .005, 1)
    scene.frame_set(2)
    scene.render.filepath = '//views/portrait/'
    scene.render.resolution_x, scene.render.resolution_y = 1440, 1800
    scene.cycles.samples = 64
    bpy.context.preferences.filepaths.save_version = 0
    assert path.resolve() != Path(bpy.data.filepath).resolve()
    assert 'FINISHED' in bpy.ops.wm.save_as_mainfile(filepath=str(path), compress=True, copy=True)
