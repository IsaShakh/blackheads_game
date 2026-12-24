"""Surface fields in millimetres. Generated group exposes unlit outputs."""
import bpy
from portrait import Shader


class Source(Shader):
    def __init__(self):
        self.tree = bpy.data.node_groups.new('02 • Skin sources', 'ShaderNodeTree')
        self.controls = self.tree.nodes.new('NodeGroupInput')
        self.result = self.tree.nodes.new('NodeGroupOutput')
        self.xyz = self.node('TexCoord').outputs['Object']

    def control(self, name, default=1., lo=0., hi=2.):
        socket = self.tree.interface.new_socket(name=name, in_out='INPUT', socket_type='NodeSocketFloat')
        socket.min_value, socket.max_value, socket.default_value = lo, hi, default
        return self.controls.outputs[name]

    def publish(self, name, value, kind='Float'):
        self.tree.interface.new_socket(name=name, in_out='OUTPUT', socket_type='NodeSocket'+kind)
        self.attach(self.result, name, value)

    def channels(self, layer):
        data = self.node('VertexColor')
        data.layer_name = data.label = layer
        return (*self.node('SeparateXYZ', Vector=data.outputs['Color']).outputs, data.outputs['Alpha'])

    def limit(self, value, lo=0., hi=1.):
        return self.math('MINIMUM', hi, self.math('MAXIMUM', lo, value))

    def bell(self, x):
        return self.math('EXPONENT', self.product(-1., self.product(x, x)))

    def pore(self, vector, frequency, size, density, patch, grain):
        # Slice a volume, not a projected grid. A bell with a broken, low rim
        # replaces the hard cone. Size has no effect on follicle positions.
        add, mul = self.add, self.product
        cells = self.node('TexVoronoi', Vector=vector, Scale=frequency)
        cells.label = 'Follicles / %.2f per mm' % frequency
        jitter = self.field(frequency*.68, 1.4, .18, vector)
        width = mul(size, self.limit(add(.97, mul(jitter, .89), mul(patch, .44)), .63, 1.37))
        radius = self.math('DIVIDE', cells.outputs['Distance'], width)
        hollow = self.bell(radius)
        mask = self.limit(add(mul(density, 1.35), mul(patch, 2.45), mul(jitter, 1.57), -.32))
        rim = self.bell(mul(add(radius, -1.6), 1.65))
        roll = self.limit(add(.32, mul(grain, 3.28), mul(jitter, .7)))
        return mul(mask, add(hollow, mul(mul(rim, roll), -.155)))

    def build(self):
        add, mul = self.add, self.product
        tone = self.control('Pigment gain', 1, .6, 1.4)
        diameter = self.control('Pore size', 1, .5, 1.5)
        depth = self.control('Pore depth')
        coverage = self.control('Density')
        strength = self.control('Micro relief')
        bias = self.control('Roughness offset', 0., -.15, .15)
        wide = self.control('Broad weight')
        narrow = self.control('Oil weight')
        scatter = self.control('Scatter scale', 1., .4, 1.6)

        lip, wet, nose, _ = self.channels('Zones')
        _, _, crease, _ = self.channels('Relief')
        margin = self.node('VertexColor')
        margin.layer_name = margin.label = 'Margin'
        ordinary = margin.outputs['Alpha']
        scale, power, density, grain = self.channels('Follicle')
        broad, oil, rough, soft = self.channels('Film')
        x, y, z = self.node('SeparateXYZ', Vector=self.xyz).outputs

        patches = self.field(.117, 3.8, .39)
        warmth = self.field(.256, 3., .44)
        uneven = self.field(.61, 3., .43)
        medium = self.field(1.48, 2.6, .39)
        fine = self.field(4.85, 1.8, .29)
        grainy = self.field(10.3, 1.5, .15)
        # Mild tangential shear. Frequency is constant across the whole face.
        drift = self.field(.83, 2., .21)
        vector = self.rgb(add(x, mul(uneven, .24), mul(fine, .046)),
                          add(y, mul(medium, .083), mul(patches, .6)),
                          add(mul(z, .89), mul(drift, .27), mul(medium, .066),
                              mul(self.math('ABSOLUTE', x), -.19)))
        size = mul(scale, diameter)
        active = mul(density, coverage)
        primary = self.pore(vector, 2.05, mul(.211, size), active, uneven, fine)
        secondary = self.pore(vector, 3.45, mul(.188, size), active, drift, fine)
        pits = mul(mul(mul(depth, power), self.limit(coverage)), add(mul(primary, -.083), mul(secondary, -.029)))
        cavity = mul(self.limit(mul(pits, -49.)), self.limit(add(.11, mul(oil, 1.09))))

        # Break short meandering lines at different depths and orientations.
        shear = self.rgb(mul(x, .68), mul(y, .85),
                         add(mul(z, 1.33), mul(uneven, .49), mul(medium, .16),
                             mul(self.math('ABSOLUTE', x), -.27)))
        fold = self.bell(mul(self.field(1.07, 1.35, .29, shear), 19.))
        broken = mul(fold, self.limit(add(.37, mul(drift, 2.53))))
        furrow = self.bell(mul(self.field(2.94, 1.27, .32, vector), 12.))
        lines = add(mul(broken, -.024), mul(furrow, -.0054))
        relief = add(mul(uneven, .151), mul(medium, .102), mul(fine, .027),
                     mul(grainy, .009), mul(self.field(.66, 2.4, .39, shear), .12), lines)
        relief = mul(mul(strength, grain), relief)

        # The approved lip shader has its own vertical folds.
        warped = self.rgb(add(x, mul(medium, .15), mul(uneven, .29), mul(self.field(.205, 2.), .91)),
                          mul(y, .144), mul(z, .247))
        splits = self.node('TexVoronoi', Vector=warped, Scale=.53)
        splits.feature = 'DISTANCE_TO_EDGE'
        fissures = mul(lip, self.math('MAXIMUM', 0., add(.117, mul(splits.outputs[0], -1.18))))
        vermilion = add(mul(self.field(1.19, 3.1, .32, warped), 1.38),
                        mul(self.field(2.78, 2.35, .29, warped), .488), mul(uneven, .59))
        special = mul(.247, add(mul(lip, vermilion), mul(fissures, -4.13), mul(crease, -1.37)))
        height = add(pits, relief, special)

        variation = add(1., mul(patches, .214), mul(uneven, .32),
                        mul(ordinary, add(mul(fine, .165), mul(drift, .18))), mul(fissures, -.75))
        pigment = self.node('VectorMath')
        pigment.operation = 'MULTIPLY'
        self.attach(pigment, 0, self.attr('Tint'))
        self.attach(pigment, 1, self.rgb(mul(tone, variation),
                                         mul(tone, add(variation, mul(warmth, .406))),
                                         mul(tone, add(variation, mul(warmth, .484)))))
        upper = self.limit(add(10.47, mul(z, .34)))
        roughness = self.limit(add(rough, bias, mul(cavity, .087), mul(oil, .018),
                                   mul(self.field(.78, 3.2, .31), .154),
                                   mul(patches, .154), mul(medium, .061), mul(wet, -.246),
                                   mul(lip, add(-.09, mul(upper, .122))), mul(crease, .038)), .165, .62)
        surface_oil = mul(mul(oil, .175), add(1., mul(cavity, -.94)))
        film = self.limit(add(mul(narrow, surface_oil), mul(wet, .35),
                              mul(lip, add(.172, mul(upper, -.161)))))
        self.publish('Base color', pigment.outputs[0], 'Color')
        self.publish('Height mm', height)
        self.publish('Roughness', roughness)
        self.publish('Broad', self.limit(mul(mul(wide, broad), add(1., mul(cavity, -.42)))))
        self.publish('Coat', film)
        coat_rough = add(.246, mul(oil, -.043), mul(fine, .06), mul(cavity, .12))
        self.publish('Coat roughness', self.limit(coat_rough, .15, .32))
        self.publish('Scatter mm', mul(scatter, add(1.34, mul(lip, .28), mul(wet, -.52), mul(nose, -.13))))
        self.publish('Pits mm', pits)
        self.publish('Micro mm', relief)
        self.publish('Oil', oil)
        self.publish('Softness', soft)
        self.layout()

    def layout(self):
        levels = {}

        def visit(n, level):
            if levels.get(n, -1) >= level:
                return
            levels[n] = level
            for inp in n.inputs:
                for link in inp.links:
                    visit(link.from_node, level+1)
        visit(self.result, 0)
        rows = {}
        for node in self.tree.nodes:
            column = levels[node]
            node.location = (-column*260, rows.get(column, 0))
            node.hide = node.type in {'MATH', 'COMBXYZ', 'SEPXYZ'}
            rows[column] = node.location.y - (96 if node.hide else 540)
        assert all(link.is_valid for link in self.tree.links)


def create():
    source = Source()
    source.build()
    mat = bpy.data.materials.new('Portrait • Skin 02')
    mat.diffuse_color = (.495, .258, .16, 1)
    tree = mat.node_tree
    group = tree.nodes.new('ShaderNodeGroup')
    group.node_tree, group.name = source.tree, 'Skin'
    group.width, group.location = 250, (-720, 340)
    bsdf = tree.nodes['Principled BSDF']
    bsdf.subsurface_method = 'RANDOM_WALK'
    bsdf.inputs['IOR'].default_value = 1.44
    bsdf.inputs['Subsurface Weight'].default_value = .463
    bsdf.inputs['Subsurface Radius'].default_value = (1, .42, .24)
    bsdf.location = (0, 340)
    tree.nodes['Material Output'].location = (420, 340)
    for name, socket in [('Base color', 'Base Color'), ('Roughness', 'Roughness'),
                         ('Broad', 'Specular IOR Level'), ('Coat', 'Coat Weight'),
                         ('Coat roughness', 'Coat Roughness'), ('Scatter mm', 'Subsurface Scale')]:
        tree.links.new(group.outputs[name], bsdf.inputs[socket])
    bump = tree.nodes.new('ShaderNodeBump')
    bump.location = (-355, -160)
    bump.inputs['Strength'].default_value = .82
    bump.inputs['Distance'].default_value = 1
    tree.links.new(group.outputs['Height mm'], bump.inputs['Height'])
    for name in ['Normal', 'Coat Normal']:
        tree.links.new(bump.outputs[0], bsdf.inputs[name])
    assert all(link.is_valid for link in tree.links)
    return mat
