"""Cycles portrait study. The saved colour scene is separate from the sculpt."""
from pathlib import Path
import bpy
import numpy as np
from sculpt import anatomy
from forms import EYE_X, EYE_Z, ORBIT_ADVANCE, lip_lines, margins, ramp, g


def color_layer(mesh, label, values):
    data = mesh.color_attributes.new(name=label, type='FLOAT_COLOR', domain='POINT')
    data.data.foreach_set('color', np.asarray(values, 'f').ravel())


def tint(mesh):
    xyz = np.empty((len(mesh.vertices), 3), 'f')
    mesh.vertices.foreach_get('co', xyz.ravel())
    x, y, z = xyz.T
    u = np.abs(x)
    front = ramp(y, 65, 24)
    base = np.full((len(x), 4), (.538, .298, .189, 1), 'f')

    def stain(mask, rgb):
        base[:, :3] += (np.array(rgb, 'f')-base[:, :3])*mask[:, None]

    # Pigment, capillaries and colder shadows across the orbital and muzzle planes.
    blush = g((u-37)/23)*g((z-5-.32*(u-31))/21)
    nose = g((u/16)**2)*g(z/15)
    stain(.58*front*(blush+.97*nose), (.566, .213, .154))
    # Redder cartilage and cooler shadows in the conchal bowl.
    q = y-93.45-.29*(z-16.5)
    stain(.82*g((q+1.3)/8.5)*g((z-15)/10.3)*ramp(u, 55, 64), (.092, .031, .014))
    stain(.39*g((y-95)/23)*g((z-14)/27)*ramp(u, 55, 69), (.53, .163, .11))
    # Spread the orbital pigment under the brow, with a warmer lid roll.
    # Fade out before the steep wall below the medial canthus.
    rim = ramp(u, 5, 15)*ramp(z, 19, 34)
    stain(.62*front*ramp(u, 8, 18)*g((u-26)/17.7)*g((z-25-.142*(u-25))/9.52), (.173, .068, .059))
    stain(.84*front*rim*g((u-31)/23)*g((z-37)/11.9), (.226, .099, .058))
    stain(.81*front*g((u-13.37)/10.59)*g((z-38.4)/10.1), (.216, .111, .063))
    stain(.57*front*g((u-9.34)/3.54)*g((z-25.47)/4.67), (.726, .456, .301))
    stain(.39*front*g((u-6.29)/3.27)*g((z-30)/9.41), (.244, .094, .066))
    stain(.68*front*g(u/2.91)*g((z-29.18)/10.93), (.796, .499, .376))
    stain(.195*front*g((u-46)/16.7)*g((z+9.4-.47*(u-40))/15.8), (.268, .138, .081))
    stain(.26*front*g((u-42)/16.8)*g((z-10-.4*(u-40))/16.2), (.745, .361, .241))
    stain(.45*front*g((u-12)/4)*g((z+4)/4), (.39, .125, .09))
    stain(.23*front*g(u/24)*g((z+15)/5.8), (.31, .178, .112))
    # The vestibule carries no facial follicles or glossy T-zone mask.
    nasal = (u < 19) & (y < 3) & (abs(z) < 14)
    lumen = np.zeros_like(x)
    lumen[nasal], _, _ = anatomy(x[nasal], -y[nasal], z[nasal], masks=True)
    lumen = np.minimum(1, 2.4*lumen)
    stain(lumen, (.042, .01, .006))
    part, edge, bottom = lip_lines(x)
    h = z-part
    # Follow the commissure, including its lateral downturn.
    stain(.78*front*g((u-21.4)/4.3)*g(h/2.52), (.079, .02, .014))
    red = ramp(h-edge, 1.42, -1.48)*ramp(h+bottom, -1.45, 1.75)*ramp(u, 23.88, 20.86)*front
    stain(.87*red, (.334, .106, .09))
    stain(.28*red*ramp(h, -.1, 3.78), (.226, .068, .058))
    stain(.23*red*g((h+5)/4.21), (.47, .12, .123))
    stain(.41*red*g((u-18)/6.5), (.241, .081, .069))
    stain(.145*red*g(h/.57), (.119, .012, .009))
    t, top, low = margins(x)
    edge_dist = np.minimum(abs(z-EYE_Z-top), abs(z-EYE_Z-low))
    lid = ramp(t, -.05, .09)*ramp(t, 1.085, .94)*front
    tear = g((u-17.7)/2.33)*g((z-30)/1.77)*front
    stain(.77*lid*g(edge_dist/1.49), (.337, .136, .111))
    stain(.25*lid*g((z-EYE_Z-low+3.26-.075*(u-EYE_X))/.73), (.293, .132, .096))
    stain(.99*lid*g((z-EYE_Z-top-.29)/1.43), (.056, .027, .018))
    # Trace the low crease under the fold, fading into the epicanthus.
    groove = z-EYE_Z-top-1.65-.67*g((u-EYE_X-4)/7.6)-.21*np.sign(x)
    stain(.47*lid*g(groove/.46)*g((u-31)/10), (.067, .031, .021))
    stain(.74*lid*g((z-EYE_Z-low+3.57-.076*(u-EYE_X))/4.24)*g((u-27.5)/14.9),
          (.317, .146, .12))
    stain(.91*tear, (.117, .045, .037))
    stain(.8*front*g((u-43.58)/5.07)*g((z-33.32+.19*(u-42))/2.52), (.182, .081, .048))
    stain(.42*front*g((u-32)/17)*g((z-51.2)/3.65), (.08, .054, .05))
    wet = np.clip(.61*tear+lid*g(edge_dist/.65)*ramp(t, -.03, .17), 0, 1)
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
        flecks[idx] = rng.uniform(.12, .307)*g((x[idx]-cx)/r)*g((z[idx]-cz)/(r*1.1))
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
    crease += .33*front*g((a-15.41)/3.25)*g((z-33.35+.23*(a-14)+p)/.37)
    crease += .21*front*g((a-15.64)/3.81)*g((z-31.05+.51*(a-14)+p)/.39)
    oil = (nose*.93 + .97*g((z-74)/23)*g(u/39) +
           1.46*g((u-41)/17.41)*g((z-14.9-.36*(u-41))/12.63) + .31*g(u/20)*g((z+52)/14) +
           1.08*g(u/4.42)*g((z-30)/18.7))
    oil = np.clip(oil*front*(1-red)*(1-lumen), 0, 1)
    # A matte upper fold and warmer lower lid separate the wet margin
    # from the rest of the orbital skin.
    oil -= 1.04*front*g((u-28)/15.1)*g((z-37)/10)*(1-wet)
    oil += .63*lid*g((under-2.1)/2.66)*g((a-.36)/11.48)
    oil -= .82*front*g((u-29)/13.47)*g((z-21.42-.16*(u-29))/3.79)
    oil -= .54*front*g((u-51.2)/9.3)*g((z-35)/10.46)
    oil += .15*front*g((a+3.2)/12)*g((z-37.3)/6.7)
    oil += .09*front*g(u/3.1)*g((z-33)/12.2)
    oil -= .98*front*g(u/5.81)*g((z-41)/6.94)
    oil -= .73*g((y-97)/27)*g((z-16)/33)*ramp(u, 54, 68)
    detail = (.51 + .786*front*ramp(z, -79, -47) + .39*blush*front)
    detail *= 1-.26*front*g(u/21)*g((z-42)/18.62)
    detail *= (1-lumen)*(1-.946*red)*(1-.9*wet)*(1-.44*lid*g(edge_dist/5.1))
    # A wider reflection over the malar fat pad than on the wet lid.
    cheek = front*g((u-40.8)/15.13)*g((z-12.6-.41*(u-39))/12.1)
    color_layer(mesh, 'Relief', np.stack((detail, oil, crease, cheek), axis=1))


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
    relief_data = s.node('VertexColor')
    relief_data.layer_name = 'Relief'
    cheek = relief_data.outputs['Alpha']
    detail, oil, crease = s.node('SeparateXYZ', Vector=relief_data.outputs['Color']).outputs
    x, y, z = s.node('SeparateXYZ', Vector=s.xyz).outputs

    # Warp the field on two scales before sampling follicles. Fine relief
    # follows the skin and is independent of the pigment variation.
    patches = s.field(.117, 3.8, .39)
    grain = s.field(1.48, 2.6, .39)
    fine = s.field(4.85, 1.8, .29)
    uneven = s.field(.61, 3., .43)
    coords = s.rgb(add(x, mul(uneven, .66)), add(y, mul(grain, .29)),
                   add(z, mul(patches, 1.4), mul(grain, .23)))
    cells = s.node('TexVoronoi', Vector=coords, Scale=1.31)
    d = cells.outputs['Distance']
    pits = s.math('MAXIMUM', 0., add(.36, mul(d, -1.26)))
    pits = mul(pits, mul(detail, add(.85, mul(uneven, .58), mul(nose, .38))))
    small = s.node('TexVoronoi', Vector=coords, Scale=2.49)
    pits = add(pits, mul(detail, s.math('MAXIMUM', 0., add(.177, mul(small.outputs[0], -.83)))))
    # An interrupted network of oblique furrows on the forehead and cheeks.
    flow = s.field(.62, 2.83, .67)
    stratum = s.rgb(add(mul(x, .76), mul(flow, .94)), mul(y, .67),
                    add(mul(z, 1.21), mul(uneven, .66), mul(x, .29)))
    micro = s.node('TexVoronoi', Vector=stratum, Scale=.94)
    micro.feature = 'DISTANCE_TO_EDGE'
    # Break up the cell boundaries with a second, differently scaled field.
    # Continuous Voronoi edges would look like a cracked surface at 1:1.
    local = s.math('MAXIMUM', 0., add(.47, mul(s.field(.88, 2.2, .47), 2.84)))
    furrows = mul(local, s.math('MAXIMUM', 0., add(.122, mul(micro.outputs[0], -1.37))))
    texture = s.field(.68, 2.73, .45, s.rgb(x, y, add(mul(z, 1.53), mul(grain, .27), mul(uneven, .53))))

    # The lip vermilion has vertical compression lines and no follicles.
    warped = s.rgb(add(x, mul(grain, .15), mul(uneven, .29),
                       mul(s.field(.205, 2.), .91)), mul(y, .144), mul(z, .247))
    lines = s.field(1.19, 3.1, .32, warped)
    fine_lines = s.field(2.78, 2.35, .29, warped)
    splits = s.node('TexVoronoi', Vector=warped, Scale=.53)
    splits.feature = 'DISTANCE_TO_EDGE'
    fissures = mul(lip, s.math('MAXIMUM', 0., add(.117, mul(splits.outputs[0], -1.18))))
    variation = add(mul(patches, .229), mul(uneven, .26), mul(fine, .146),
                    mul(pits, -.84), mul(crease, -.269), mul(fissures, -.75))
    warmth = s.field(.256, 3., .44)
    mult = s.rgb(add(1., variation), add(1., variation, mul(warmth, .396)),
                 add(1., variation, mul(warmth, .44)))
    color = s.node('VectorMath')
    color.operation = 'MULTIPLY'
    s.attach(color, 0, s.attr('Pigment'))
    s.attach(color, 1, mult)
    pattern = add(mul(grain, .503), mul(fine, .18), mul(furrows, -2.04),
                  mul(texture, .44), mul(uneven, .6))
    relief = add(mul(pattern, mul(detail, .88)), mul(pits, -1.11), mul(crease, -1.37),
                 mul(lip, add(mul(lines, 1.26), mul(fine_lines, .412))), mul(fissures, -3.72))
    bump = s.node('Bump', Height=relief, Strength=.82, Distance=.247)
    upper = s.math('MINIMUM', 1., s.math('MAXIMUM', 0., add(10.47, mul(z, .34))))
    rough = add(.409, mul(s.field(.78, 3.2, .31), .237), mul(patches, .166),
                mul(lip, add(.019, mul(upper, .085))), mul(tear, -.164), mul(oil, -.151), mul(crease, .038))
    # A thin film on the nasal dorsum has a broader lobe than the tear line.
    tzone = s.math('EXPONENT', mul(-1., add(mul(x, mul(x, .083)),
                                             mul(add(z, -29.), mul(add(z, -29.), .012)),
                                             mul(y, mul(y, .0011)))))
    s.bsdf.subsurface_method = 'RANDOM_WALK'
    return s.set(Base_Color=color.outputs[0], Normal=bump.outputs[0], Roughness=rough,
                 Specular_IOR_Level=.617, IOR=1.44, Subsurface_Weight=.38,
                 Subsurface_Radius=(1., .42, .24), Subsurface_Scale=1.26,
                 Coat_Normal=bump.outputs[0], Coat_Weight=add(mul(cheek, .78), mul(tzone, .8), mul(tear, .42), mul(lip, .059), mul(s.math('MAXIMUM', 0., oil), .066)),
                 Coat_Roughness=add(.223, mul(tzone, .192), mul(cheek, .223)))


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
    depth = add(3.58-ORBIT_ADVANCE, mul(a, side*.155), mul(y, -1.))
    travel = s.math('DIVIDE', depth, s.math('MAXIMUM', .25, add(dy, mul(dx, -side*.155))))
    actual = s.math('SQRT', add(mul(a, a), mul(b, b)))
    limit = s.math('MINIMUM', 1., s.math('MAXIMUM', 0., add(6.7, mul(actual, -.94))))
    offset = mul(s.math('MINIMUM', 3.6, s.math('MAXIMUM', 0., travel)), limit)
    px, pz = add(a, mul(offset, dx)), add(b, mul(offset, dz))
    r = mul(1.012, s.math('SQRT', add(mul(px, px), mul(pz, pz))))
    radial = s.math('DIVIDE', 1., s.math('MAXIMUM', .1, r))
    rays = s.rgb(mul(px, radial), mul(pz, radial), add(mul(r, .036), side*4))
    strands = add(mul(s.field(19., 3., .29, rays), .84), mul(s.field(45., 2., .21, rays), .49))
    iris = add(.986, mul(strands, 1.64), mul(s.field(1.9, 3), .66))
    sclera = add(.49, mul(s.field(1.76, 2, .5), .16))
    band = s.node('ValToRGB', Fac=mul(add(r, mul(strands, .19)), 1/15))
    stops = band.color_ramp.elements
    stops.remove(stops[1])
    stops[0].color = (.0015, .0009, .0006, 1)
    for radius, c in [
        (1.48, (.005, .004, .0039)), (1.79, (.023, .013, .008)),
        (2.56, (.068, .031, .016)), (3.12, (.056, .028, .017)),
        (4.1, (.051, .025, .015)), (4.72, (.036, .026, .023)),
        (5.03, (.03, .027, .028)), (5.46, (.11, .084, .081)),
        (5.91, (.248, .218, .212)), (6.65, (.474, .421, .39)),
        (8.38, (.525, .442, .408)), (11.8, (.258, .169, .157))]:
        stops.new(radius/15).color = (*c, 1)
    fac = s.math('MINIMUM', 1., s.math('MAXIMUM', 0., mul(add(6.11, mul(r, -1.)), 1.53)))
    shade = s.math('MINIMUM', 1., s.math('MAXIMUM', .16, add(.81, mul(b, -.096), mul(a, -side*.003))))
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
    return s.set(Base_Color=veins.outputs[0], IOR=1.376, Roughness=.107,
                 Coat_Weight=.215, Coat_Roughness=.063, Specular_IOR_Level=.31)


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

    lighting(scene)


def lighting(scene):
    """The same studio can also illuminate the archived portrait."""
    # A portrait key and broad fill, with a neutral seamless background.
    bg = scene.world.node_tree.nodes['Background']
    for node in list(scene.world.node_tree.nodes):
        if node.type in {'LIGHT_PATH', 'MIX_RGB'}:
            scene.world.node_tree.nodes.remove(node)
    ray = scene.world.node_tree.nodes.new('ShaderNodeLightPath')
    mix = scene.world.node_tree.nodes.new('ShaderNodeMixRGB')
    mix.inputs[1].default_value = (.31, .346, .394, 1)
    mix.inputs[2].default_value = (1.04, 1.01, 1.065, 1)
    scene.world.node_tree.links.new(ray.outputs['Is Camera Ray'], mix.inputs[0])
    scene.world.node_tree.links.new(mix.outputs[0], bg.inputs['Color'])
    bg.inputs['Strength'].default_value = 1
    scene.view_settings.exposure = -.92
    scene.view_settings.look = 'AgX - Medium High Contrast'
    scene.cycles.max_bounces = 5
    scene.cycles.transparent_max_bounces = 8
    # Keep the portrait lighting close to the camera axis as in a turntable
    # session. Timeline keys also work in the independently saved scene.
    from studio import VIEWS
    from math import radians
    from mathutils import Vector
    rig = scene.objects.get('Portrait lights')
    if rig is None:
        rig = bpy.data.objects.new('Portrait lights', None)
        scene.collection.objects.link(rig)
        rig.location = (0, 40, 0)
        panel = bpy.data.objects['Softbox'].copy()
        panel.data = panel.data.copy()
        panel.name = 'Window'
        scene.collection.objects.link(panel)
    for name, pos, size, power, color in [
            ('Softbox', (-109, -397, 203), 121, 2510000, (1., .967, .932)),
            ('Window', (36, -417, 207), 123, 2140000, (.92, .966, 1.)),
            ('Fill', (294, -236, 132), 356, 1320000, (.91, .94, 1.)),
            ('Bounce', (22, -231, -168), 274, 272000, (1., .943, .887)),
            ('Rim', (167, 193, 349), 195, 1410000, (.86, .9, 1.)),
            ('Strip', (-264, 103, 169), 208, 858000, (.89, .93, 1.))]:
        obj = bpy.data.objects[name]
        obj.parent = rig
        obj.visible_glossy = name in {'Softbox', 'Window', 'Rim'}
        obj.location = Vector(pos)-rig.location
        obj.rotation_euler = (-obj.location).to_track_quat('-Z', 'Y').to_euler()
        obj.data.size, obj.data.energy, obj.data.color = size, power, color
        if name in {'Softbox', 'Window'}:
            obj.data.shape = 'RECTANGLE'
            obj.data.size_y = 131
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
