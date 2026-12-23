"""Transient, seeded strands for the Blender portrait. Units are millimetres."""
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
            t = rng.beta(1.55, 1.41)
            x = 10.55+39.69*t
            k = rng.uniform(-1, 1)
            def arch(u):
                return 47.96 + 5.05*g((u-35)/16.5) - 1.8*ramp(u, 44., 53.) + side*.33
            z = arch(x) + k*(3.34-1.98*t**2)+rng.normal(0, .48)
            dx = rng.normal(7.21, 1.27)*(.36+.64*ramp(t, 0, .38))
            dz = 1.6-2.67*k+2.44*g(t/.22)-3.47*t*t + rng.normal(0, .96)
            bend = rng.normal(1.1, .34)
            path = []
            for v in np.linspace(0, 1, 8):
                a = side*(x+dx*v*(.59+.41*v))
                b = z+v*dz+.93*sin(v*pi)
                path.append((a, depth(a, b)+.23-bend*sin(v*2.15), b))
            brows.append(path)
            rb.append(rng.uniform(.028, .062)*(.99-.88*np.linspace(0, 1, 8)**1.39))
        for upper in (True, False):
            for i in range(224 if upper else 67):
                t = rng.uniform(.099 if upper else .17, .995)
                x = side*(15.67+27.63*t)
                _, top, low = margins(x)
                z = EYE_Z + (top if upper else low) + (1 if upper else -1)*rng.uniform(.34, .87)
                y = depth(x, z)
                size = (.27+.73*sin(pi*t*.71)) * rng.normal(7.9 if upper else 3.64, 1.11)
                sweep = (t-.34)*.91+rng.normal(0, .1)
                lift = rng.normal(.401, .096) if upper else rng.normal(-.52, .12)
                v = np.linspace(0, 1, 8)
                lashes.append(np.stack((x+side*size*sweep*v,
                                        y+.58-size*v*(1-.39*v),
                                        z+size*v*(lift*v-.25)), axis=1))
                rl.append((.064 if upper else .035)*rng.uniform(.78, 1.17)*(1-.96*v**1.4))
    strands('Brows', brows, rb, fibre('Brow', (.0087, .0087, .0096), .347))
    strands('Lashes', lashes, rl, fibre('Lash', (.005, .003, .002), .407))


def groom(face):
    bpy.context.view_layer.update()
    rng = np.random.default_rng(4702)
    facial(face, rng)
    crown(face, rng)

def crown(face, rng):
    # Polar chart centred in the vault. Measure the actual inner intersection
    # once, then interpolate radii across tens of thousands of fibres.
    origin = np.array((0, 76, 57))
    def ray(f, t):
        return np.stack((67*np.sin(f)*np.sin(t), -85*np.cos(f),
                         79*np.sin(f)*np.cos(t)), axis=-1)

    ff, tt = np.mgrid[.3:3.14:160j, 0:2.6:138j]
    chart = ray(ff, tt)
    radii = []
    for delta in chart.reshape(-1, 3):
        hit, p, _, _ = face.ray_cast(origin, delta)
        assert hit
        radii.append(np.linalg.norm(np.array(p)-origin))
    factors = np.reshape(radii, ff.shape)/np.linalg.norm(chart, axis=-1)
    def surface(f, t):
        i = np.clip((f-.3)*(159/2.84), 0, 158.999)
        j = np.clip(t*(137/2.6), 0, 136.999)
        a, b = i.astype(int), j.astype(int)
        u, v = i-a, j-b
        result = (1-v)*((1-u)*factors[a, b]+u*factors[a+1, b])
        return result + v*((1-u)*factors[a, b+1]+u*factors[a+1, b+1])

    # Keep fibres on the scalp rather than projecting them to the pinna.
    factors = np.minimum(factors, 1.019 + .07*ramp(ff, 2.03, 2.55))
    dark = fibre('Espresso', (.0048, .0036, .0034), .357)
    for side in (-1, 1):
        count = 14400
        jitter = lambda scale: rng.normal(0, scale, (count, 1))
        v = rng.uniform(0, 1, (count, 1))
        u = np.linspace(0, 1, 56)[None, :]
        from_part = np.maximum(0, (.4-v)/.4)
        t0 = np.maximum(0, (v-.4)/.6)*1.963 + jitter(.038)
        f0 = (.532+1.62*from_part+.81*(np.abs(t0)/1.94)**1.86
              +.053*g((t0-1.42)/.23)-.047*g((t0-.58)/.25)+jitter(.057))
        # A few escaped hairs on each side break the precise hairline.
        fly = (rng.random((count, 1)) < .036)
        f0 -= fly*rng.uniform(.022, .094, (count, 1))
        phase = rng.uniform(0, 2*pi, (count, 1))
        f = f0 + (2.976-f0)*u + .016*np.sin(7*u+phase)*np.sin(pi*u)
        curve = .77*g((v-.39)/.25) + .28*g((v-.78)/.19)
        t = t0 + curve*np.sin(pi*u**.881)
        t -= .18*ramp(f, 1.29, 1.68)*ramp(f, 2.31, 1.98)*ramp(t, 1.45, 1.97)
        t *= 1-.085*ramp(f, 1.28, 1.63)*ramp(f, 2.26, 1.96)*ramp(t, 1.33, 2.03)
        t += .014*np.sin(12*u+phase)+.013*np.sin(46*v+8*u)
        # Thin the centre part towards the crown and vary it strand by strand.
        line = (.014+.007*np.sin(21*f)+.003*side)*ramp(f, 1.49, .85)
        t = np.maximum(line+.012*np.sin(phase*7+u*5)-.019*ramp(f, .88, 1.41), t)
        t += fly*.025*np.sin(10*u+phase)
        # Comb towards the nape, staying above the ears.
        t += (1.19+1.32*v-t)*ramp(f, 1.93, 2.96)
        expansion = ramp(u, 0., .034+.054*ramp(v, .34, .58)+jitter(.004))
        lift = (6.31+5.05*np.sin(2.82*u)+1.36*np.sin(33*v+3*u)+jitter(1.47))
        lift *= 1-.41*ramp(v, .58, .92)
        lift += .82*np.sin(94*v+5*u)+.67*np.sin(14*u+phase)
        lift += fly*(4.42+3.1*np.sin(8*u+phase))
        lift -= 3.85*ramp(t, 1.46, 1.9)*ramp(f, 1.37, 1.68)*ramp(f, 2.25, 2.07)
        lift += 5.2*g((v-.68)/.17)*g((u-.22)/.23)
        lift *= 1-.64*ramp(u, .125, 0.)*ramp(v, .53, .24)
        radius = surface(f, t) + (lift*expansion-.46)/77.
        points = origin + ray(f, side*t)*radius[:, :, None]
        tail = ramp(f, 2.21, 2.98)[:, :, None]
        anchor = np.hstack((jitter(6.7), 158+jitter(5.1), -22+jitter(7.5)))
        points = (1-tail)*points + tail*anchor[:, None, :]
        # Relax the tangent changes at the part and over the helix.
        blend = (.025+.205*np.maximum(ramp(v, .35, .7), fly))[:, :, None]
        for _ in range(5):
            points[:, 1:-1] += blend*(points[:, :-2]+points[:, 2:]-2*points[:, 1:-1])
        width = (.052+jitter(.009))*(1-.46*u**3)*(.29+.71*ramp(u, 0, .068))
        strands('Part '+str(side), points, width, dark)

        # Fine flyaways in front of the ear follow gravity rather than the tie.
        count = 105
        u = np.linspace(0, 1, 21)[None, :]
        f = rng.uniform(1.118, 1.379, (count, 1))
        t = 1.71 + jitter(.076)
        start = origin + ray(f, side*t)*surface(f, t)[:, :, None]
        length = rng.uniform(12., 39., (count, 1))
        length[:16] += 34.
        phase = rng.uniform(0, 5, (count, 1))
        x = start[:, :, 0] + side*(3.3 + .2*length*np.sin(u*pi) +
                                    2.3*np.sin(phase+u*5)-u*length*.097)
        y = start[:, :, 1] + u*(jitter(8.)+8.) + 2.3*np.sin(phase+u*5)
        z = start[:, :, 2] - u*length
        strands('Temple '+str(side), np.stack((x, y, z), axis=2), .039*(1-.92*u**2), dark)

        # Fine fringe lays across the front contour with some shorter strands.
        count = 1900
        u = np.linspace(0, 1, 15)[None, :]
        t0 = rng.uniform(.019, 1.64, (count, 1))
        f0 = (.547+.81*(np.abs(t0)/1.94)**1.86+.053*g((t0-1.42)/.23)
              -.047*g((t0-.58)/.25)+jitter(.043))
        phase = rng.uniform(0, 2*pi, (count, 1))
        f = f0+u*(.068+jitter(.097))+.034*np.sin(phase+u*3)
        t = t0+u*(.21+jitter(.125))+.032*np.sin(phase+u*4.5)
        height = surface(f, t)+(.029+jitter(.013))*np.sin(u*2.7)
        points = origin + ray(f, side*t)*height[:, :, None]
        strands('Fringe '+str(side), points, .029*(1-.96*u**2), dark)

    count = 7700
    u = np.linspace(0, 1, 35)[None, :]
    phase = rng.uniform(0, 2*pi, (count, 1))
    w = rng.uniform(0, 1, (count, 1))**.45
    spread = 17 + 13*np.sin(pi*u)**.7 + 4*np.sin(2*pi*u)
    r = spread*w + 1.36*np.sin(10*u+phase*6) + jitter(1.15)
    x = r*np.sin(phase+.3*np.sin(4*u)) - 37*ramp(u, .02, .76)
    y = 148+28*np.sin(pi*u*.89)+r*np.cos(phase)
    z = 2+jitter(7)-u*(144+jitter(5))
    strands('Ponytail', np.stack((x, y, z), axis=2), .069*(1-.68*u**3), dark)
