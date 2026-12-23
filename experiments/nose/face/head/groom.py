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
            t = rng.beta(1.41, 1.37)
            x = 10.74+40.18*t
            k = rng.uniform(-1, 1)
            def arch(u):
                return 47.19 + 5.32*g((u-34.6)/16.7) - 1.8*ramp(u, 44., 53.) + side*.33
            z = arch(x) + k*(3.49-1.92*t**2)+rng.normal(0, .575)
            dx = rng.normal(7.31, 1.63)*(.42+.58*ramp(t, 0, .38))
            dz = 1.63-2.31*k+2.17*g(t/.22)-3.76*t*t + rng.normal(0, 1.04)
            bend = rng.normal(.98, .29)
            path = []
            for v in np.linspace(0, 1, 8):
                a = side*(x+dx*v*(.47+.53*v))
                b = z+v*dz+.93*sin(v*pi)
                path.append((a, depth(a, b)+.23-bend*sin(v*2.15), b))
            brows.append(path)
            rb.append(rng.uniform(.028, .062)*(.82-.76*np.linspace(0, 1, 8)**1.72))
        for upper in (True, False):
            for i in range(224 if upper else 67):
                t = rng.uniform(.099 if upper else .17, .995)
                x = side*(15.67+27.63*t)
                _, top, low = margins(x)
                z = EYE_Z + (top if upper else low) + (1 if upper else -1)*rng.uniform(.34, .87)
                y = depth(x, z)
                size = (.22+.78*sin(pi*t*.715)) * rng.normal(7.9 if upper else 3.44, 1.11)
                sweep = (t-.34)*.91-.143*sin(115*t)+rng.normal(0, .117)
                lift = rng.normal(.363, .121) if upper else rng.normal(-.52, .12)
                v = np.linspace(0, 1, 8)
                lashes.append(np.stack((x+side*size*sweep*v,
                                        y+.58-size*v*(1-.39*v),
                                        z+size*v*(lift*v-.25)), axis=1))
                rl.append((.061 if upper else .033)*rng.uniform(.78, 1.17)*(1-.96*v**1.4))
    strands('Brows', brows, rb, fibre('Brow', (.0096, .0099, .0128), .362))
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
    strands('Vellus', points, widths, fibre('Fine facial hair', (.275, .156, .091), .56))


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
    # Restrict the cap to rays that can actually hit an ear. Elsewhere
    # follow the measured forehead, crown and occipital radius directly.
    over_ear = ramp(ff, 1.23, 1.58)*ramp(ff, 2.24, 1.96)*ramp(tt, 1.4, 1.64)
    factors = np.minimum(factors, 1.32-.288*over_ear)
    dark = fibre('Espresso', (.0048, .0036, .0034), .357)
    for side in (-1, 1):
        count = 14400
        jitter = lambda scale: rng.normal(0, scale, (count, 1))
        v = rng.uniform(0, 1, (count, 1))
        u = np.linspace(0, 1, 56)[None, :]
        from_part = np.maximum(0, (.4-v)/.4)
        t0 = np.maximum(0, (v-.4)/.6)*1.963 + jitter(.038)
        f0 = (.643+1.57*from_part+.735*(np.abs(t0)/1.94)**1.86
              +.041*g((t0-1.42)/.23)-.043*g((t0-.58)/.25)+jitter(.057))
        # A few escaped hairs on each side break the precise hairline.
        fly = (rng.random((count, 1)) < .031)
        f0 -= fly*rng.uniform(.022, .094, (count, 1))
        phase = rng.uniform(0, 2*pi, (count, 1))
        f = f0 + (2.976-f0)*u + .016*np.sin(7*u+phase)*np.sin(pi*u)
        curve = 1.09*g((v-.39)/.25) + .28*g((v-.78)/.19)
        t = t0 + curve*np.sin(pi*u**.881)
        t -= .18*ramp(f, 1.29, 1.68)*ramp(f, 2.31, 1.98)*ramp(t, 1.45, 1.97)
        t *= 1-.085*ramp(f, 1.28, 1.63)*ramp(f, 2.26, 1.96)*ramp(t, 1.33, 2.03)
        t += .018*np.sin(12*u+phase)+.018*np.sin(46*v+8*u)
        # Thin the centre part towards the crown and vary it strand by strand.
        line = (.006+.009*np.sin(21*f)+.004*side)*ramp(f, 1.49, .85)
        t = np.maximum(line+.024*np.sin(phase*7+u*5)-.019*ramp(f, .88, 1.41), t)
        t += fly*.041*np.sin(10*u+phase)
        t += .014*np.sin(107*v+side*2+10*u)*np.sin(pi*u)**.5
        # Comb towards the nape, staying above the ears.
        t += (1.19+1.32*v-t)*ramp(f, 1.93, 2.96)
        expansion = ramp(u, 0., .034+.054*ramp(v, .34, .58)+jitter(.004))
        lift = (5.21+5.12*np.sin(2.82*u)+1.21*np.sin(33*v+3*u+side*.86)+jitter(1.47))
        lift *= 1-.41*ramp(v, .58, .92)
        lift += .82*np.sin(94*v+5*u)+.67*np.sin(14*u+phase)
        lift += fly*(4.7+3.18*np.sin(8*u+phase))
        lift -= 3.85*ramp(t, 1.46, 1.9)*ramp(f, 1.37, 1.68)*ramp(f, 2.25, 2.07)
        lift += 4.1*g((v-.68)/.17)*g((u-.22)/.23)
        lift *= 1-.64*ramp(u, .125, 0.)*ramp(v, .53, .24)
        radius = surface(f, t) + (lift*expansion-.46)/77.
        points = origin + ray(f, side*t)*radius[:, :, None]
        tail = ramp(f, 2.21, 2.98)[:, :, None]
        anchor = np.hstack((jitter(6.7), 169+jitter(5.1), -22+jitter(7.5)))
        points = (1-tail)*points + tail*anchor[:, None, :]
        # Relax the tangent changes at the part and over the helix.
        blend = (.021+.203*np.maximum(ramp(v, .34, .695), fly))[:, :, None]
        for _ in range(5):
            points[:, 1:-1] += blend*(points[:, :-2]+points[:, 2:]-2*points[:, 1:-1])
        width = np.clip(.047+jitter(.009), .015, .068)*(1-.46*u**3)*(.29+.71*ramp(u, 0, .068))
        strands('Part '+str(side), points, width, dark)

        # Fine flyaways in front of the ear follow gravity rather than the tie.
        count = 169
        u = np.linspace(0, 1, 21)[None, :]
        f = rng.uniform(1.17, 1.387, (count, 1))
        t = 1.723 + jitter(.106)
        start = origin + ray(f, side*t)*surface(f, t)[:, :, None]
        length = rng.uniform(12., 39., (count, 1))
        length[:13] += 29.
        phase = rng.uniform(0, 5, (count, 1))
        x = start[:, :, 0] + side*(3.1 + .26*length*np.sin(u*pi) +
                                    2.3*np.sin(phase+u*5)-u*length*.097)
        y = start[:, :, 1] + u*(jitter(7.)+6.) + 3.2*np.sin(phase+u*5.9) + 1.4*u*np.sin(phase*4+u*11)
        z = start[:, :, 2] - u*length
        # A few long wisps fall loosely past the ears. Bring the roots
        # through the same scalp patch, then allow small bends on descent.
        n = 17
        k = phase[:n]
        drop = 65 + 16*np.cos(k*11) + 20*np.sin(k*7)
        drift = 6*np.cos(4*k)+4*side*np.sin(8*k)
        curl = np.sin(u*6+k) + .36*np.sin(13*u+2*k)
        long_x = side*(73 + (drift+3.1*curl)*np.sin(pi*u) - 13*u**2)
        long_y = 68 + 7*np.sin(2*k+u*3) + 5.2*curl - 23*u**1.65
        follow = ramp(u, 0, .34)
        x[:n] += (long_x-x[:n])*follow
        y[:n] += (long_y-y[:n])*follow
        z[:n] = start[:n, :, 2] - u*drop
        strands('Temple '+str(side), np.stack((x, y, z), axis=2), .037*(1-.92*u**2), dark)

        # Fine fringe lays across the front contour with some shorter strands.
        count = 1900
        u = np.linspace(0, 1, 15)[None, :]
        t0 = rng.uniform(.019, 1.64, (count, 1))
        f0 = (.627+.735*(np.abs(t0)/1.94)**1.86+.053*g((t0-1.42)/.23)
              -.047*g((t0-.58)/.25)+jitter(.054))
        phase = rng.uniform(0, 2*pi, (count, 1))
        f = f0+u*(.068+jitter(.097))+.034*np.sin(phase+u*3)
        t = t0+u*(.21+jitter(.125))+.032*np.sin(phase+u*4.5)
        height = surface(f, t)+(.036+jitter(.016))*np.sin(u*2.7)
        points = origin + ray(f, side*t)*height[:, :, None]
        strands('Fringe '+str(side), points, .029*(1-.96*u**2), dark)

    count = 7700
    u = np.linspace(0, 1, 35)[None, :]
    phase = rng.uniform(0, 2*pi, (count, 1))
    w = rng.uniform(0, 1, (count, 1))**.45
    spread = 17 + 13*np.sin(pi*u)**.7 + 4*np.sin(2*pi*u)
    r = spread*w + 1.36*np.sin(10*u+phase*6) + jitter(1.15)
    x = r*np.sin(phase+.3*np.sin(4*u)) - 37*ramp(u, .02, .76)
    y = 159+28*np.sin(pi*u*.89)+r*np.cos(phase)
    z = 2+jitter(7)-u*(144+jitter(5))
    strands('Ponytail', np.stack((x, y, z), axis=2), .069*(1-.68*u**3), dark)
