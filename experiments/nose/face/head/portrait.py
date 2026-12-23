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
    base = np.full((len(x), 4), (.489, .271, .168, 1), 'f')

    def stain(mask, rgb):
        base[:, :3] += (np.array(rgb, 'f')-base[:, :3])*mask[:, None]

    # Pigment, capillaries and colder shadows across the orbital and muzzle planes.
    blush = g((u-36)/22)*g((z-6)/19)
    nose = g((u/16)**2)*g(z/15)
    stain(.556*front*(blush+1.16*nose), (.555, .198, .148))
    stain(.52*g((y-95)/23)*g((z-14)/27)*ramp(u, 55, 69), (.53, .163, .11))
    stain(.89*front*g((u-25)/15.4)*g((z-25)/7.6), (.236, .112, .09))
    stain(.74*front*g((u-31)/22)*g((z-37)/9), (.28, .12, .077))
    stain(.45*front*g((u-12)/4)*g((z+4)/4), (.39, .125, .09))
    stain(.75*front*g((u-21.7)/3.36)*g((z+30)/3.41), (.17, .058, .042))
    stain(.31*front*g(u/24)*g((z+15)/5.8), (.31, .178, .112))
    part, edge, bottom = lip_lines(x)
    h = z-part
    red = ramp(h-edge, 1.42, -1.48)*ramp(h+bottom, -1.45, 1.75)*ramp(u, 23.88, 20.86)*front
    stain(.97*red, (.274, .103, .091))
    stain(.415*red*ramp(h, -.1, 3.78), (.194, .064, .052))
    stain(.34*red*g((h+4)/3.4), (.51, .104, .134))
    stain(.34*red*g((u-18)/6.7), (.241, .081, .069))
    stain(.21*red*g(h/.64), (.119, .012, .009))
    t, top, low = margins(x)
    edge_dist = np.minimum(abs(z-EYE_Z-top), abs(z-EYE_Z-low))
    lid = ramp(t, -.05, .09)*ramp(t, 1.085, .94)*front
    tear = g((u-17.7)/2.33)*g((z-30)/1.77)*front
    stain(.79*lid*g(edge_dist/1.63), (.358, .152, .131))
    stain(.43*lid*g((z-EYE_Z-low+3.06-.095*(u-EYE_X))/.513), (.243, .103, .077))
    stain(.94*lid*g((z-EYE_Z-top-.35)/.91), (.082, .026, .016))
    stain(.93*tear, (.302, .092, .074))
    stain(.81*front*g((u-42)/6.7)*g((z-34)/3.35), (.129, .042, .027))
    stain(.54*front*g((u-32)/16)*g((z-51)/3.45), (.194, .101, .081))
    wet = np.clip(tear+lid*g(edge_dist/.674), 0, 1)
    # A small number of irregular pigment marks with a fixed seed.
    rng = np.random.default_rng(4112)
    region = (y < 43) & (abs(z-10) < 70)
    indices = np.flatnonzero(region)
    xx, zz = x[indices], z[indices]
    flecks = np.zeros_like(x)
    for _ in range(190):
        cx = rng.uniform(-52, 52)
        cz = rng.normal(3, 18)
        if abs(cx) < 20 and cz < -11:
            continue
        r = rng.uniform(.26, .68)
        pick = (abs(xx-cx) < r*3) & (abs(zz-cz) < r*3)
        idx = indices[pick]
        flecks[idx] = rng.uniform(.072, .219)*g((x[idx]-cx)/r)*g((z[idx]-cz)/(r*1.1))
    stain(flecks, (.118, .031, .014))
    color_layer(mesh, 'Pigment', base)
    properties = np.stack((red, wet, nose*front, np.ones_like(x)), axis=1)
    color_layer(mesh, 'Zones', properties)
    # Regional roughness, oil and fine folds in object space. Wrinkles under
    # the lids follow the canthal line and fade before the inner corner.
    a = u-EYE_X
    under = EYE_Z+low-z
    p = .107*np.sin(.89*x+.5*z)+.046*np.sin(1.74*x)
    crease = lid*(.52*g((under-1.6-.062*a+p)/.32)*g((a-1)/8.3) +
                  .41*g((under-3.75-.1*a+.2*np.sign(x)+p)/.38)*g((a-4)/8.6) +
                  .35*g((under-5.77-.186*a+p)/.45)*g((a+2)/7.6))
    crease += .47*front*g((a-15.69)/3.96)*g((z-34+.23*(a-14)+p)/.37)
    crease += .36*front*g((a-15.64)/4.21)*g((z-32.1+.51*(a-14)+p)/.39)
    oil = (nose*.93 + .97*g((z-74)/23)*g(u/39) +
           .89*g((u-34)/16)*g((z-12)/17) + .59*g(u/20)*g((z+52)/14) +
           .61*g(u/7.8)*g((z-21)/14))
    oil = np.clip(oil*front*(1-red), 0, 1)
    detail = (.47 + .75*front*ramp(z, -79, -47) + .26*blush*front)
    detail *= (1-.926*red)*(1-.9*wet)*(1-.44*lid*g(edge_dist/5.1))
    color_layer(mesh, 'Relief', np.stack((detail, oil, crease, np.ones_like(x)), axis=1))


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
    detail, oil, crease = s.node('SeparateXYZ', Vector=s.attr('Relief')).outputs
    x, y, z = s.node('SeparateXYZ', Vector=s.xyz).outputs

    # Warp the field on two scales before sampling follicles. Fine relief
    # follows the skin and is independent of the pigment variation.
    patches = s.field(.117, 3.8, .39)
    grain = s.field(1.48, 2.6, .39)
    fine = s.field(4.85, 1.8, .29)
    uneven = s.field(.61, 3., .43)
    coords = s.rgb(add(x, mul(uneven, .66)), add(y, mul(grain, .29)),
                   add(z, mul(patches, 1.4), mul(grain, .23)))
    cells = s.node('TexVoronoi', Vector=coords, Scale=1.48)
    d = cells.outputs['Distance']
    pits = s.math('MAXIMUM', 0., add(.418, mul(d, -1.57)))
    pits = mul(pits, mul(detail, add(.85, mul(uneven, .58), mul(nose, .38))))
    micro = s.node('TexVoronoi', Vector=coords, Scale=1.52)
    micro.feature = 'DISTANCE_TO_EDGE'
    # Break up the cell boundaries with a second, differently scaled field.
    # Continuous Voronoi edges would look like a cracked surface at 1:1.
    local = s.math('MAXIMUM', 0., add(.61, mul(s.field(.88, 2.2, .47), 2.63)))
    furrows = mul(local, s.math('MAXIMUM', 0., add(.109, mul(micro.outputs[0], -1.2))))
    texture = s.field(1.09, 2.35, .29, s.rgb(x, y, add(mul(z, 1.57), mul(grain, .4))))

    # The lip vermilion has vertical compression lines and no follicles.
    warped = s.rgb(add(x, mul(grain, .15), mul(uneven, .29),
                       mul(s.field(.205, 2.), .91)), mul(y, .144), mul(z, .247))
    lines = s.field(1.19, 3.1, .32, warped)
    fine_lines = s.field(2.78, 2.35, .29, warped)
    splits = s.node('TexVoronoi', Vector=warped, Scale=.53)
    splits.feature = 'DISTANCE_TO_EDGE'
    fissures = mul(lip, s.math('MAXIMUM', 0., add(.117, mul(splits.outputs[0], -1.18))))
    variation = add(mul(patches, .217), mul(uneven, .271), mul(fine, .24),
                    mul(pits, -.65), mul(crease, -.269), mul(fissures, -.75))
    warmth = s.field(.256, 3., .44)
    mult = s.rgb(add(1., variation), add(1., variation, mul(warmth, .396)),
                 add(1., variation, mul(warmth, .44)))
    color = s.node('VectorMath')
    color.operation = 'MULTIPLY'
    s.attach(color, 0, s.attr('Pigment'))
    s.attach(color, 1, mult)
    pattern = add(mul(grain, .615), mul(fine, .236), mul(furrows, -1.27),
                  mul(texture, .365), mul(uneven, .441))
    relief = add(mul(pattern, mul(detail, .88)), mul(pits, -.91), mul(crease, -1.37),
                 mul(lip, add(mul(lines, 2.26), mul(fine_lines, .55))), mul(fissures, -2.61))
    bump = s.node('Bump', Height=relief, Strength=.86, Distance=.247)
    rough = add(.399, mul(s.field(.88, 3.2, .31), .294), mul(patches, .115),
                mul(lip, -.054), mul(tear, -.192), mul(oil, -.119), mul(crease, .038))
    s.bsdf.subsurface_method = 'RANDOM_WALK'
    return s.set(Base_Color=color.outputs[0], Normal=bump.outputs[0], Roughness=rough,
                 Specular_IOR_Level=.684, IOR=1.44, Subsurface_Weight=.422,
                 Subsurface_Radius=(1., .42, .24), Subsurface_Scale=1.23,
                 Coat_Normal=bump.outputs[0], Coat_Weight=add(mul(tear, .64), mul(lip, .077), mul(oil, .078)),
                 Coat_Roughness=.223)


def ocular(side):
    # Analytic pigment in object space, beneath the glossy corneal highlight.
    s = Shader('Portrait • iris '+str(side))
    mul, add = s.product, s.add
    x, y, z = s.node('SeparateXYZ', Vector=s.xyz).outputs
    a, b = add(x, -side*EYE_X), add(z, -EYE_Z+.12)
    # Refract the view ray at the cornea. Intersect the ray with a slightly
    # tilted iris plane, fading back to globe coordinates outside the limbus.
    geo = s.node('NewGeometry')
    incident = s.node('VectorMath')
    incident.operation = 'SCALE'
    s.attach(incident, 0, geo.outputs['Incoming'])
    s.attach(incident, 'Scale', -1.)
    refracted = s.node('VectorMath')
    refracted.operation = 'REFRACT'
    s.attach(refracted, 0, incident.outputs[0])
    s.attach(refracted, 1, geo.outputs['Normal'])
    s.attach(refracted, 'Scale', 1/1.376)
    dx, dy, dz = s.node('SeparateXYZ', Vector=refracted.outputs[0]).outputs
    depth = add(3.58, mul(a, side*.155), mul(y, -1.))
    travel = s.math('DIVIDE', depth, s.math('MAXIMUM', .25, add(dy, mul(dx, -side*.155))))
    actual = s.math('SQRT', add(mul(a, a), mul(b, b)))
    limit = s.math('MINIMUM', 1., s.math('MAXIMUM', 0., add(6.7, mul(actual, -.94))))
    offset = mul(s.math('MINIMUM', 3.6, s.math('MAXIMUM', 0., travel)), limit)
    px, pz = add(a, mul(offset, dx)), add(b, mul(offset, dz))
    r = s.math('SQRT', add(mul(px, px), mul(pz, pz)))
    radial = s.math('DIVIDE', 1., s.math('MAXIMUM', .1, r))
    rays = s.rgb(mul(px, radial), mul(pz, radial), add(mul(r, .036), side*4))
    strands = add(mul(s.field(19., 3., .29, rays), .84), mul(s.field(45., 2., .21, rays), .49))
    iris = add(.77, mul(strands, 1.48), mul(s.field(1.9, 3), .66))
    sclera = add(.547, mul(s.field(1.76, 2, .5), .16))
    band = s.node('ValToRGB', Fac=mul(add(r, mul(strands, .19)), 1/15))
    stops = band.color_ramp.elements
    stops.remove(stops[1])
    stops[0].color = (.0015, .0009, .0006, 1)
    for radius, c in [
        (1.62, (.0028, .0022, .0024)), (1.78, (.017, .008, .006)),
        (2.56, (.071, .036, .02)), (3.12, (.05, .025, .017)),
        (4.1, (.043, .025, .02)), (4.72, (.023, .017, .017)),
        (5.08, (.02, .014, .014)), (5.39, (.086, .066, .062)),
        (5.91, (.248, .218, .212)), (6.65, (.474, .421, .39)),
        (8.92, (.557, .446, .397)), (12.6, (.405, .199, .16))]:
        stops.new(radius/15).color = (*c, 1)
    fac = s.math('MINIMUM', 1., s.math('MAXIMUM', 0., mul(add(6.11, mul(r, -1.)), 1.53)))
    shade = s.math('MINIMUM', 1., s.math('MAXIMUM', .16, add(.78, mul(b, -.098), mul(a, side*.019))))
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
    return s.set(Base_Color=veins.outputs[0], IOR=1.376, Roughness=.093,
                 Coat_Weight=.13, Coat_Roughness=.05, Specular_IOR_Level=.315)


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
    mix.inputs[1].default_value = (.31, .346, .394, 1)
    mix.inputs[2].default_value = (1.04, 1.01, 1.065, 1)
    scene.world.node_tree.links.new(ray.outputs['Is Camera Ray'], mix.inputs[0])
    scene.world.node_tree.links.new(mix.outputs[0], bg.inputs['Color'])
    bg.inputs['Strength'].default_value = 1
    scene.view_settings.exposure = -.96
    scene.view_settings.look = 'AgX - Medium High Contrast'
    scene.cycles.max_bounces = 5
    scene.cycles.transparent_max_bounces = 8
    # Keep the portrait lighting close to the camera axis as in a turntable
    # session. Timeline keys also work in the independently saved scene.
    from studio import VIEWS
    from math import radians
    from mathutils import Vector
    rig = bpy.data.objects.new('Portrait lights', None)
    scene.collection.objects.link(rig)
    rig.location = (0, 40, 0)
    panel = bpy.data.objects['Softbox'].copy()
    panel.data = panel.data.copy()
    panel.name = 'Window'
    scene.collection.objects.link(panel)
    for name, pos, size, power, color in [
            ('Softbox', (-94, -412, 183), 95, 2350000, (1., .967, .932)),
            ('Window', (28, -408, 186), 99, 1920000, (.92, .966, 1.)),
            ('Fill', (294, -236, 132), 356, 1520000, (.91, .94, 1.)),
            ('Bounce', (22, -231, -168), 274, 386000, (1., .943, .887)),
            ('Rim', (189, 249, 218), 227, 1030000, (.86, .9, 1.)),
            ('Strip', (-256, 150, 93), 213, 664000, (.89, .93, 1.))]:
        obj = bpy.data.objects[name]
        obj.parent = rig
        obj.visible_glossy = name in {'Softbox', 'Window', 'Rim'}
        obj.location = Vector(pos)-rig.location
        obj.rotation_euler = (-obj.location).to_track_quat('-Z', 'Y').to_euler()
        obj.data.size, obj.data.energy, obj.data.color = size, power, color
        if name in {'Softbox', 'Window'}:
            obj.data.shape = 'RECTANGLE'
            obj.data.size_y = 146
    for frame, (yaw, *_) in enumerate(VIEWS.values(), 1):
        rig.rotation_euler.z = radians((.49+.255*min(1, abs(yaw)/90))*yaw)
        rig.keyframe_insert(data_path='rotation_euler', index=2, frame=frame)
    scene.frame_set(1)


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
            elif mat.name == 'Fine facial hair':
                mat.diffuse_color = (.275, .156, .091, 1)
            elif mat.name in {'Espresso', 'Brow', 'Lash'}:
                mat.diffuse_color = (.012, .008, .005, 1)
    scene.frame_set(2)
    scene.render.filepath = '//views/portrait/'
    scene.render.resolution_x, scene.render.resolution_y = 1440, 1800
    scene.cycles.samples = 64
    bpy.context.preferences.filepaths.save_version = 0
    assert path.resolve() != Path(bpy.data.filepath).resolve()
    assert 'FINISHED' in bpy.ops.wm.save_as_mainfile(filepath=str(path), compress=True, copy=True)
