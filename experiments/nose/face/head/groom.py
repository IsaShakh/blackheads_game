"""Reproducible, seeded strands for the Blender portrait. Units are millimetres."""
from math import sin, pi
import bpy
import numpy as np

from forms import EYE_Z, margins, ramp, g


def fibre(name, color, roughness):
    mat = bpy.data.materials.new(name)
    graph = mat.node_tree
    hair = graph.nodes.new('ShaderNodeBsdfHairPrincipled')
    hair.parametrization = 'COLOR'
    hair.inputs['Color'].default_value = (*color, 1)
    hair.inputs['Roughness'].default_value = roughness
    if name == 'Espresso':
        # The random value is constant along one curve. Keep both pigment
        # and roughness coherent from the root to the end of each lock.
        info = graph.nodes.new('ShaderNodeHairInfo')
        ramp = graph.nodes.new('ShaderNodeValToRGB')
        ramp.color_ramp.elements[0].color = (.0023, .0015, .0013, 1)
        ramp.color_ramp.elements[1].color = (.023, .015, .011, 1)
        ramp.color_ramp.elements.new(.84).color = (*color, 1)
        graph.links.new(info.outputs['Random'], ramp.inputs[0])
        graph.links.new(ramp.outputs[0], hair.inputs['Color'])
        rough = graph.nodes.new('ShaderNodeMapRange')
        rough.inputs['To Min'].default_value = .23
        rough.inputs['To Max'].default_value = .419
        graph.links.new(info.outputs['Random'], rough.inputs['Value'])
        graph.links.new(rough.outputs[0], hair.inputs['Roughness'])
    graph.links.new(hair.outputs[0], graph.nodes['Material Output'].inputs[0])
    return mat


def strands(name, coordinates, radius, mat):
    paths = np.asarray(coordinates, 'f')
    n, count, dim = paths.shape
    assert dim == 3 and np.isfinite(paths).all()
    data = bpy.data.hair_curves.new(name)
    data.add_curves([count]*n)
    data.attributes['position'].data.foreach_set('vector', paths.ravel())
    width = data.attributes.get('radius') or data.attributes.new('radius', 'FLOAT', 'POINT')
    width.data.foreach_set('value', np.broadcast_to(np.asarray(radius, 'f'), (n, count)).flatten())
    data.materials.append(mat)
    obj = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(obj)
    print(name, n, flush=True)


def facial(face, rng):
    def depth(x, z):
        hit, p, _, _ = face.ray_cast((x, -55, z), (0, 1, 0), distance=116)
        assert hit
        return p.y

    brows, lashes, rb, rl = [], [], [], []
    for side in (-1, 1):
        for i in range(650):
            t = rng.beta(1.41, 1.37)
            x = 9.42+41.42*t-1.72*ramp(t, .64, .99)
            k = rng.uniform(-1, 1)
            def arch(u):
                return 45.27 + 5.67*g((u-36.5)/18.31) + .99*g((u-23.7)/11.11) + 1.63*ramp(u, 41., 50.) + side*.22
            z = arch(x) + k*(3.64-1.72*t**2)+rng.normal(0, .36)
            dx = rng.normal(6.34, 1.94)*(.38+.62*ramp(t, .003, .34))
            dz = 1.36-1.33*k+3.46*g(t/.22)-3.67*t*t + rng.normal(0, .84)
            bend = np.clip(rng.normal(.82, .18), .52, 1.57)
            path = []
            for v in np.linspace(0, 1, 8):
                a = side*(x+dx*v*(.47+.53*v))
                b = z+v*dz+.73*sin(v*pi)
                path.append((a, depth(a, b)+.23-bend*sin(v*2.15), b))
            brows.append(path)
            rb.append(rng.uniform(.022, .051)*(.78-.74*np.linspace(0, 1, 8)**1.72))
        for upper in (True, False):
            for i in range(189 if upper else 64):
                t = rng.uniform(.116 if upper else .166, .99)
                x = side*(15.84+26.95*t)
                _, top, low = margins(x)
                z = EYE_Z + (top if upper else low) + (1 if upper else -1)*rng.uniform(.38, .82)
                y = depth(x, z)
                clump = sin(93*t+2.21*side)+.47*sin(153*t)
                size = (.17+.83*sin(pi*t*.66)) * max(1.7, rng.normal(6.94 if upper else 4.59, .93))
                size *= 1+.139*clump
                if upper:
                    size *= 1+.11*g((t-.795)/.176)
                # Short lower lashes start just beneath the wet margin.
                # A deep root here can consume the whole visible shaft.
                root = .51 if upper else .22
                if not upper:
                    size = max(1.32, .85*size*(1-.36*ramp(t, .71, .98))*(1+.141*sin(71*t+side)))
                sweep = (t-.38)*1.06-.132*clump+rng.normal(0, .163)
                if not upper:
                    sweep += .04+.23*sin(49*t+side)
                lift = rng.normal(.373, .101) if upper else rng.normal(.361, .103)
                v = np.linspace(0, 1, 8)
                # Curved shafts collect in loose fans. The lower lash
                # starts downward and turns away from the lid at the tip.
                arc = (.084 if upper else .347)*clump*v*(1-v)
                lashes.append(np.stack((x+side*size*(sweep*v+arc),
                                        y+root-size*v*(1-(.39 if upper else .121)*v),
                                        z+size*v*(lift*v-(.236 if upper else .92))), axis=1))
                rl.append((.043+.017*g((t-.78)/.208) if upper else .021)*rng.uniform(.78, 1.17)*(1-.96*v**1.4))
    strands('Brows', brows, rb, fibre('Brow', (.0035, .0036, .0048), .354))
    # Bend the tips away from the convex lower roll while leaving
    # every root on its original path through the lid.
    float_tips(face, lashes)
    strands('Lashes', lashes, rl, fibre('Lash', (.005, .003, .002), .407))


def groom(face):
    bpy.context.view_layer.update()
    rng = np.random.default_rng(4702)
    facial(face, rng)
    crown(face, rng)
    vellus(face, rng)


def vellus(face, rng):
    # Draw sub-millimetre fibres from small, area-weighted surface patches.
    # Barycentric roots avoid the lattice of the underlying surface nets.
    mesh = face.data
    xyz = np.empty((len(mesh.vertices), 3), 'f')
    mesh.vertices.foreach_get('co', xyz.ravel())
    corners = np.empty((len(mesh.polygons), 4), 'i')
    mesh.loops.foreach_get('vertex_index', corners.ravel())
    x, y, z = xyz[corners[:, 0]].T
    region = (y < 61) & (z > -72) & (z < 98) & (abs(x) < 70)
    corners = corners[region]
    a, b, c, d = (xyz[i] for i in corners.T)
    area = np.cross(c-a, d-b)
    normals = area/np.maximum(np.linalg.norm(area, axis=1, keepdims=True), 1e-8)
    x, y, z = a.T
    u = np.abs(x)
    mask = ramp(u, 11., 39.) + .31*ramp(z, 52., 71.) + .29*ramp(z, -43., -59.)
    mask *= (1-ramp(u, 27, 21)*ramp(abs(z+30), 17, 12))
    mask *= (1-ramp(abs(u-30), 24, 16)*ramp(abs(z-37), 19, 13))
    mask *= 1-ramp(abs(z), 14, 8)*ramp(abs(x), 19, 14)
    mask *= ramp(y, 61., 34.)*ramp(z, 98., 88.)
    weights = mask*np.linalg.norm(area, axis=1)
    n = 29000
    idx = rng.choice(len(a), n, p=weights/weights.sum(dtype='d'))
    u, v = rng.random((2, n, 1))
    root = (1-v)*((1-u)*a[idx]+u*b[idx])+v*((1-u)*d[idx]+u*c[idx])
    normal = normals[idx]
    dry = ramp(abs(root[:, 0]), 30., 62.)
    way = np.stack((np.sign(root[:, 0])*(.21+dry*.33), .55*dry, -np.ones(n)), axis=1)
    way += rng.normal(0., .31, (n, 3))
    way -= normal*np.sum(way*normal, axis=1, keepdims=True)
    way /= np.maximum(np.linalg.norm(way, axis=1, keepdims=True), .001)
    length = rng.uniform(.26, .95, n)*(.67+.65*dry)
    t = np.linspace(0, 1, 5)[None, :, None]
    rise = (.77-.39*t)*t*length[:, None, None]-.041
    points = root[:, None, :] + rise*normal[:, None, :] + way[:, None, :]*t*length[:, None, None]
    widths = rng.uniform(.005, .012, (n, 1))*(1-.96*t[:, :, 0]**1.42)
    # Use a fibre-scale clearance on strongly curved skin, especially
    # where a tangent to the cheek can enter the nasal sulcus.
    float_tips(face, points, clearance=.016)
    strands('Vellus', points, widths, fibre('Fine facial hair', (.275, .156, .091), .56))


# Two angular charts share an origin. The frontal one has a regular
# centre part, the rear one has no singularity where the locks gather.
ORIGIN = np.array([0., 76., 57.])
TIE = np.array([-.8, 165., -19.])
DOWN = np.array([0., .6, -.8])
CROSS = np.array([0., .8, .6])


def polar(f, t):
    return np.stack((67*np.sin(f)*np.sin(t), -85*np.cos(f),
                     79*np.sin(f)*np.cos(t)), axis=-1)


def occipital(a, h):
    return np.stack((np.sin(a)*np.cos(h), np.cos(a)*np.cos(h), np.sin(h)), axis=-1)


def measure(face, directions, start, end):
    """Sample the excised scalp chart against the actual closed Head."""
    i, j = np.mgrid[start[0]:end[0]:241j, start[1]:end[1]:241j]
    chart = directions(i, j)
    radius = []
    for delta in chart.reshape(-1, 3):
        hit, p, _, _ = face.ray_cast(ORIGIN, delta)
        assert hit
        radius.append(np.linalg.norm(np.array(p)-ORIGIN))
    table = np.reshape(radius, i.shape)

    def place(f, t, lift):
        i = np.clip((f-start[0])*240/(end[0]-start[0]), 0, 239.999)
        j = np.clip((t-start[1])*240/(end[1]-start[1]), 0, 239.999)
        a, b = i.astype(int), j.astype(int)
        u, v = i-a, j-b
        r = (1-v)*((1-u)*table[a, b]+u*table[a+1, b])
        r += v*((1-u)*table[a, b+1]+u*table[a+1, b+1])
        vec = directions(f, t)
        return ORIGIN + vec*((r+lift)/np.linalg.norm(vec, axis=-1))[:, :, None]
    return place


def hairline(t):
    return (.609+.761*(np.abs(t)/1.94)**1.91+.071*g((t-1.49)/.29)
            -.048*g((t-.58)/.34)+.008*np.sin(10*t)+.004*np.sin(23*t))


def relax(paths, passes):
    for _ in range(passes):
        paths[:, 1:-1] += .23*(paths[:, :-2]+paths[:, 2:]-2*paths[:, 1:-1])


def clear_back(face):
    # The outer envelope at the occiput. Use the actual Y at (X, Z)
    # so the compressed inner locks cannot cut through a convex skull.
    ys = np.full((145, 221), 72.)
    for i, x in enumerate(np.linspace(-72, 72, len(ys))):
        for j, z in enumerate(range(-116, 105)):
            hit, p, _, _ = face.ray_cast((x, 240, z), (0, -1, 0))
            if hit:
                ys[i, j] = p.y

    def project(path, lift):
        x, y, z = path.transpose(2, 0, 1)
        a, b = np.clip(x+72, 0, 143.99), np.clip(z+116, 2, 219.99)
        i, j = a.astype(int), b.astype(int)
        u, v = a-i, b-j
        back = (1-v)*((1-u)*ys[i, j]+u*ys[i+1, j])
        back += v*((1-u)*ys[i, j+1]+u*ys[i+1, j+1])
        delta = back+lift-y
        y += .5*(delta+np.hypot(delta, 1.65))*ramp(z, 104, 87)*ramp(abs(x), 72, 58)

    return project


def gather(rear, project, rng, side, v, start, rise, phase, nape):
    """Comb to the tie without cutting a chord through the occiput.
    v orders the fibres from the centre part (0) to the lower hairline (1).
    """
    u = np.linspace(0, 1, 28)[None, :]
    a, h = start
    fan = pi*v + rng.normal(0, .057, v.shape)
    r = 11.6*np.sqrt(rng.uniform(.012, 1, v.shape))
    across, along = side*r*np.sin(fan), r*np.cos(fan)
    knot = TIE + np.hstack((across, .8*along, .6*along))
    # Continue over the occiput before lifting off the skin. Above the
    # elastic the fibres already have the direction of the descending tail.
    a1 = .225*np.sin(pi*v)
    z1 = -.56+.24*np.cos(pi*v)
    sweep = u*(.96+.04*u)
    az = a+(a1-a)*sweep
    elev = h+(z1-h)*u*(.87+.13*u)
    wav = .016*np.sin(7*u+phase)+.012*np.sin(63*v+side+u*5)
    az += wav*np.sin(pi*u) - .036*g(v/.11)*np.sin(pi*u)
    elev += .54*wav*np.sin(pi*u)
    layer = 5.94+.9*np.sin(44*v+side+3*u)+1.4*np.sin(9*u+phase)+.72*np.cos(11*phase)
    lift = rise+(layer-rise)*ramp(u, 0, .51)
    if nape:
        lift = -.27+(.55*layer+rise)*ramp(u, 0, .26)
    path = rear(az, elev, lift)
    path[:, :, 0] *= side
    # A smooth departure into the bundle. Keep a finite straight section
    # in the compression region so the elastic follows the same tangent.
    leaving = ramp(u, .51, .937)[:, :, None]
    target = knot[:, None, :] - (1-u[:, :, None])*47*DOWN
    path += leaving*(target-path)
    margin = (layer + .54*rise)*ramp(u, .04, .41)*ramp(u, .97, .66)
    project(path[:, 1:-2], np.maximum(.44, margin[:, 1:-2]))
    return path, across, along


def ponytail(rng, across, along):
    # The tail continues the exact endpoints of the collected strands.
    # Work in the moving cross-section of a falling, slightly twisted lock.
    u = np.linspace(0, 1, 31)[None, :]
    phase = np.arctan2(across, along)
    # Stagger the finer locks in two directions to avoid a parting at
    # the end when the elastic releases the tension in the outer strands.
    wave = .77*across+.42*along
    group = .56*np.sin(7*phase+.41*along)+.44*np.cos(wave)
    length = np.clip(120+13*group+rng.normal(0, 12.6, across.shape), 71, 158)
    s = u*length
    t = s/132
    spread = 1+1.126*ramp(t, .02, .48)-1.17*ramp(t, .588, 1.23)
    twist = .24*np.sin(5.8*t)*ramp(t, 0, .32)
    width = np.hypot(across, along)*spread
    loose = (rng.random(across.shape) < .039)
    scatter = rng.normal(0, 1, across.shape)
    width += ramp(t, .03, .37)*(1.8*group+loose*7.9+1.06*scatter)
    curl = np.sin(12*t+phase*6)+.62*np.cos(17*t+along)
    width += 1.65*curl*ramp(t, .06, .46)
    radial = width*np.cos(phase+twist)
    side = width*np.sin(phase+twist)
    bend = ramp(t, .018, .47)
    release = ramp(t, .23, .95)
    x = TIE[0]+side-9*ramp(t, .035, .83)+7*ramp(t, .73, 1.23)
    x += release*(3.46*np.cos(6.7*t+wave)+2.64*group+1.26*scatter)
    y = TIE[1]+.6*s*(1-bend)+(24+3.52*np.sin(6.34*t))*bend+radial*(.8+.2*bend)
    y += release*(3.93*np.sin(8*t+2.6*group)+2.15*np.cos(across)+1.4*scatter)
    z = TIE[2]-(.8+.17*bend)*s+radial*.6*(1-bend)
    return np.stack((x, y, z), axis=2)


def binding():
    # Three turns of the dark cord, and the finer filaments around it.
    t = np.linspace(0, 2*pi, 128)
    cords, widths = [], []
    for i in (-1, 0, 1):
        for j in range(37):
            a = 34*t + 2*pi*j/36
            k = 1.24 if j else 0
            d = 2.26*i+.56*np.sin(t+i*.73)+k*np.sin(a)
            radius = 12.63+.21*np.sin(3*t+i)+k*np.cos(a)
            path = TIE+np.outer(d, DOWN)+np.outer(radius*np.cos(t), CROSS)
            path[:, 0] += radius*np.sin(t)
            cords.append(path)
            widths.append(.123 if j else 1.29)
    strands('Elastic', cords, np.array(widths)[:, None], fibre('Cord', (.008, .006, .007), .54))


def crown(face, rng):
    project = clear_back(face)
    front = measure(face, polar, (.22, -.26), (2.34, 2.22))
    rear = measure(face, occipital, (-.1, -1.17), (1.45, 1.31))
    dark = fibre('Espresso', (.0064, .0052, .0047), .313)
    tails, widths = [], []
    for side in (-1, 1):
        count = 15400
        def noise(scale):
            return rng.normal(0, scale, (count, 1))
        v = rng.uniform(0, 1, (count, 1))
        u = np.linspace(0, 1, 38)[None, :]
        from_part = np.maximum(0, (.458-v)/.458)
        t0 = np.maximum(0, (v-.458)/.542)*1.906 + noise(.029)
        f0 = hairline(t0)+1.16*from_part+noise(.048)
        fly = rng.random(v.shape) < .022
        f0 -= fly*rng.uniform(.018, .082, v.shape)
        phase = rng.uniform(0, 2*pi, v.shape)
        f = f0 + (2.122-f0)*u + .016*np.sin(7*u+phase)*np.sin(pi*u)
        # Roots leave the part sideways, then turn towards the mastoid.
        comb = .81*g((v-.43)/.27)+.156*g((v-.78)/.19)
        t = t0+comb*np.sin(pi*u**.86)
        t += (1.86*v**.86-.046*g(v/.13)-t)*ramp(u, .31, 1.06)
        t += .016*np.sin(12*u+phase)+.021*np.sin(51*v+side+8*u)
        t += fly*.037*np.sin(10*u+phase)
        part = side*(.006*np.sin(14*f)+.004*np.sin(31*f)+.003)
        t = np.maximum(part+.052*np.sin(phase*7+u*5)-.064*ramp(f, .66, 1.22), t)
        # Sweep above the helix, with enough clearance over the entire rim.
        limit = 1.663+.195*ramp(f, 1.71, 1.27)+.19*ramp(f, 1.85, 2.14)
        limit += .047*g((f-1.583)/.176)+.027*g((f-1.773)/.183)
        limit += (.016*np.sin(phase)+.01*np.sin(72*v+side)+.013)*g((f-1.6)/.215)
        t -= .5*(t-limit+np.hypot(t-limit, .048))
        expansion = ramp(u, 0, .072+.046*ramp(v, .34, .58))
        lift = 4.25+3.17*np.sin(2.74*u)+.73*np.sin(41*v+4*u+side*.86)+noise(1.04)
        lift *= 1-.482*ramp(v, .59, .98)
        lift += 1.28*ramp(v, .55, .91)*ramp(f, 1.17, 1.65)
        lift += .55*np.sin(107*v+5*u)+.82*np.sin(14*u+phase)
        lift += fly*(3.74+3.28*np.sin(7*u+phase))
        lift *= 1-.45*ramp(u, .13, 0)*ramp(v, .53, .24)
        lift = np.maximum(1.03, lift)*expansion-.26
        points = front(f, t, lift)
        dx, dy, dz = (points[:, -1:, :]-ORIGIN).transpose(2, 0, 1)
        start = (np.arctan2(dx, dy), np.arctan2(dz, np.hypot(dx, dy)))
        points[:, :, 0] *= side
        path, ax, ay = gather(rear, project, rng, side, .626*v, start, lift[:, -1:], phase, False)
        curves = np.concatenate((points, path[:, 1:]), axis=1)
        relax(curves, 5)
        gauge = np.clip(.042+noise(.008), .018, .06)
        width = gauge*(.36+.64*ramp(np.linspace(0, 1, curves.shape[1]), 0, .046))
        strands('Part '+str(side), curves, width, dark)
        tails.append(ponytail(rng, ax, ay))
        widths.append(gauge)

        # Nape roots run from behind the helix down to the centre of the
        # neck. Short, lower-density hairs soften this boundary.
        count = 5600
        v = rng.uniform(0, 1, (count, 1))
        phase = rng.uniform(0, 2*pi, v.shape)
        a = 1.11*(1-v**1.7)+noise(.037)
        h = -.121-.85*np.sin(1.53*v**.98)+noise(.039)+.012*np.sin(23*v)
        h = np.maximum(h, -.984+.013*np.sin(27*v)+noise(.013))
        rise = np.clip(noise(1.08), -2.6, 3.8)
        path, ax, ay = gather(rear, project, rng, side, .626+.374*v, (a, h), rise, phase, True)
        relax(path, 3)
        gauge = np.clip(.039+noise(.007), .018, .059)
        strands('Nape '+str(side), path, gauge*(.3+.7*ramp(np.linspace(0, 1, 28), 0, .12)), dark)
        tails.append(ponytail(rng, ax, ay))
        widths.append(gauge)
        wisps(face, front, rear, rng, side, dark)
    u = np.linspace(0, 1, 31)
    tail = np.concatenate(tails)
    project(tail[:, 1:], 4.2)
    relax(tail, 3)
    project(tail[:, 1:], 2.35)
    strands('Ponytail', tail, np.vstack(widths)*(1-.96*u**4), dark)
    binding()


def float_tips(face, points, clearance=.19):
    # Protect the distal portion of soft hairs which can turn into skin
    # or hit the helix. Preserve the buried roots.
    for path in points:
        for i in range(1, len(path)):
            hit, near, normal, _ = face.closest_point_on_mesh(path[i], distance=8)
            if hit:
                d = normal.dot(path[i]-near)
                if d < clearance:
                    path[i] += np.array(normal)*(clearance-d)


def wisps(face, front, rear, rng, side, dark):
    count = 2010
    def noise(scale):
        return rng.normal(0, scale, (count, 1))
    u = np.linspace(0, 1, 15)[None, :]
    t0 = rng.uniform(.002, 1.77, (count, 1))
    f0 = hairline(t0)-.027+noise(.046)
    phase = rng.uniform(0, 2*pi, (count, 1))
    f = f0+u*(.071+noise(.091))+.028*np.sin(phase+u*3)
    t = t0+u*(.155+noise(.142))+.026*np.sin(phase+u*4.5)
    height = (1.57+np.abs(noise(1.24)))*np.sin(u*2.53)-.16
    points = front(f, t, height)
    points[:, :, 0] *= side
    float_tips(face, points)
    strands('Fringe '+str(side), points, .024*(1-.96*u**2), dark)

    count = 240
    u = np.linspace(0, 1, 22)[None, :]
    f0 = rng.uniform(1.263, 1.44, (count, 1))
    t0 = 1.71 + noise(.087)
    start = front(f0, t0, -.2)
    length = rng.uniform(9., 31., (count, 1))
    length[:22] += rng.uniform(17, 34, (22, 1))
    phase = rng.uniform(0, 2*pi, (count, 1))
    curl = np.sin(phase+u*5)-np.sin(phase)
    x = start[:, :, 0]+(3.21+.25*length)*np.sin(u*2.63)+2.57*curl*u
    # Fine temple hairs curve back with the hairline and fall in
    # shorter groups above the ear.
    turn = ramp(np.sin(phase*3.47), -.46, .71)
    length *= 1-.27*turn
    y = start[:, :, 1]+u*(noise(4.22)+2.3+turn*8.15)+2.83*curl*u+u*.88*np.sin(phase*4+u*9)
    z = start[:, :, 2]-u*length
    points = np.stack((side*x, y, z), axis=2)
    # Keep bowed shafts outboard of the helix, including the turn
    # between the last control points.
    points[:, :, 0] += side * 4.26*turn*ramp(u, .52, .94)
    float_tips(face, points, clearance=.51)
    # A thin, partially loose layer runs back along the swept edge.
    # Trace the skull, never a free chord through the upper pinna.
    rng_edge = np.random.default_rng(4110+side)
    size = (426, 1)
    f0 = rng_edge.uniform(1.283, 1.45, size)
    phase = rng_edge.uniform(0, 2*pi, size)
    f = f0+u*rng_edge.uniform(.375, .659, size)
    t = 1.708+.156*ramp(f, 1.72, 1.32)+.031*g((f-1.61)/.18)
    t += .014*np.sin(phase+u*5)+rng_edge.normal(0, .024, size)
    lift = (2.12+.81*np.sin(phase+u*7))*np.sin(u*2.7)-.21
    edge = front(f, t, lift)
    # Keep a continuous arch above the top of the helix. A nearest
    # surface lookup alone can jump from the scalp to the outer ear.
    dz = 42.15+.93*np.sin(phase*3.1)-edge[:, :, 2]
    edge[:, :, 2] += .5*(dz+np.hypot(dz, 1.86))*ramp(f, 1.46, 1.675)
    edge[:, :, 0] *= side
    float_tips(face, edge, clearance=.47)
    radii = np.repeat([.035, .023], [len(points), len(edge)])[:, None]
    strands('Temple '+str(side), np.concatenate((points, edge)), radii*(1-.96*u**2), dark)

    # Fine roots behind the ear and hairs that escape below the nape.
    count = 790
    v = rng.uniform(0, 1, (count, 1))
    a = 1.159*(1-v**1.87)+noise(.044)
    h = -.162-.823*np.sin(1.54*v**.91)+noise(.044)
    h = np.maximum(h, -.997+noise(.014))
    phase = rng.uniform(0, 2*pi, (count, 1))
    a = a+u*(noise(.076)-.204)+.041*np.sin(phase+u*4)
    # The upper root bed must stay on the mastoid side of the helix.
    # An unbounded angular jitter can put a root on the cartilage itself.
    margin = 1.126+.018*np.sin(phase+u*4.3)
    a -= .5*(a-margin+np.hypot(a-margin, .032))
    h = np.maximum(-1.013, h+u*(noise(.068)+.131*v-.019)+.015*np.cos(phase+u*4))
    points = rear(a, h, -.21+(1.13+np.abs(noise(1.46)))*np.sin(2.42*u))
    points[:, :, 0] *= side
    float_tips(face, points)
    strands('Down '+str(side), points, .022*(1-.93*u**1.52), dark)
