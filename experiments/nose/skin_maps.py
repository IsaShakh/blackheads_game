"""Deterministic skin fields. No interactive targets or plug colours are baked."""
import numpy as np

import sculpt


def smooth(a, b, x):
    t = np.clip((x-a)/(b-a), 0, 1)
    return t*t*(3-2*t)


def noise(rng, size, wavelength):
    """Periodic value noise with a smooth derivative at every cell boundary."""
    n = max(3, round(size / wavelength))
    grid = rng.normal(size=(n, n)).astype("f")
    q = np.arange(size, dtype="f") * (n / size)
    i = q.astype(int)
    j = (i+1) % n
    t = smooth(0, 1, q-i).astype("f")
    tmp = grid[i] * (1-t[:, None]) + grid[j] * t[:, None]
    return tmp[:, i] * (1-t) + tmp[:, j] * t


def micro_height():
    """512 px repeating height tile with shallow furrows, follicles and rims."""
    rng = np.random.default_rng(1405)
    size = 512
    y, x = np.indices((size, size), dtype="f")
    h = .60 + .034*noise(rng, size, 6) + .019*noise(rng, size, 2.4)
    h += .009*noise(rng, size, 1)
    for count, depth in ((28, .10), (61, .047)):
        # Warped Voronoi boundaries form a continuous network of fine lines.
        qx = (x + 1.6*noise(rng, size, 13))*count/size
        qy = (y + 1.6*noise(rng, size, 13))*count/size
        i, j = np.floor(qx).astype(int), np.floor(qy).astype(int)
        points = rng.uniform(.06, .94, (count, count, 2)).astype("f")
        distances = []
        for u in (-1, 0, 1):
            for v in (-1, 0, 1):
                dx, dy = points[(j+v) % count, (i+u) % count].transpose(2, 0, 1)
                distances.append(np.hypot(i+u+dx-qx, j+v+dy-qy))
        a, b = np.partition(distances, 1, axis=0)[:2]
        h -= depth * np.exp(-((b-a)*size/count/1.5)**2)
    # Irregular, gently elliptical pores. Wrap the footprint as well as the centre.
    v, u = np.mgrid[-11:12, -11:12]
    for _ in range(580):
        x0, y0 = rng.integers(0, size, 2)
        theta = rng.uniform(-np.pi, np.pi)
        c, s = np.cos(theta), np.sin(theta)
        r = rng.uniform(1.05, 2.8)
        d = np.hypot((c*u+s*v)/r, (c*v-s*u)/(r*rng.uniform(.66, 1.12)))
        h[(v+y0) % size, (u+x0) % size] += rng.uniform(.45, 1) * (
            .11*np.exp(-((d-1.42)/.55)**2) - .56*np.exp(-d*d))
    return np.clip(h, 0, 1)


def vertex_fields(mesh):
    xyz = np.empty((len(mesh.vertices), 3), dtype="f")
    normal = np.empty_like(xyz)
    mesh.vertices.foreach_get("co", xyz.ravel())
    mesh.vertices.foreach_get("normal", normal.ravel())
    x, y, z = xyz.T
    lumen, oil, flush = sculpt.anatomy(x, -y, z, masks=True)
    # Exclude the underside, the deep crease, the nostril lining and the border.
    width = np.abs(x)
    work = smooth(-3.2, -.8, z) * smooth(34, 28, z) * smooth(21, 16, width)
    work *= smooth(.08, .38, -normal[:, 1]) * smooth(5, 9, -y)
    work *= (lumen < .001) & (normal[:, 2] > -.65)
    soft = .3 + .44*smooth(4, 21, width) + .18*smooth(15, 2, z)
    soft *= 1-lumen
    oil *= 1-lumen
    # Signed mean curvature proxy, corrected for non-uniform edge spacing.
    edges = np.empty((len(mesh.edges), 2), dtype=np.int32)
    mesh.edges.foreach_get("vertices", edges.ravel())
    i, j = edges.T
    delta = xyz[i]-xyz[j]
    slope = np.sum((normal[i]-normal[j])*delta, axis=1)/np.sum(delta*delta, axis=1)
    curvature = np.bincount(edges.ravel(), np.repeat(slope, 2)) / np.bincount(edges.ravel())
    return np.column_stack((work, soft, oil, flush, .5 + curvature*.85)).astype("f")


def raster(mesh, size):
    """Interpolate surface fields at texel centres, in bounded batches."""
    idx = np.empty(len(mesh.loops), dtype=np.int32)
    mesh.loops.foreach_get("vertex_index", idx)
    fields = vertex_fields(mesh)[idx].reshape(-1, 3, 5)
    uv = np.empty((len(idx), 2), dtype="f")
    mesh.uv_layers.active.uv.foreach_get("vector", uv.ravel())
    triangles = uv.astype(float).reshape(-1, 3, 2)*size - .5
    image = np.zeros((size, size, 5), dtype="f")
    coverage = np.zeros((size, size), dtype=np.uint8)
    for start in range(0, len(triangles), 512):
        t = triangles[start:start+512]
        lo = np.ceil(t.min(axis=1)).astype(int)
        dim = np.floor(t.max(axis=1)).astype(int) - lo + 1
        n = dim.prod(axis=1)
        ids = np.repeat(np.arange(len(n)), n)
        k = np.arange(len(ids)) - (n.cumsum()-n)[ids]
        x = lo[ids, 0] + k % dim[ids, 0]
        y = lo[ids, 1] + k // dim[ids, 0]
        a, b, c = t.transpose(1, 0, 2)
        inv = np.linalg.inv(np.stack((b-a, c-a), axis=1))
        w = np.einsum("ni,nij->nj", np.column_stack((x, y))-a[ids], inv[ids])
        w = np.column_stack((1-w.sum(axis=1), w))
        hit = (w >= 0).all(axis=1)
        x, y = x[hit], y[hit]
        np.add.at(coverage, (y, x), 1)
        image[y, x] = np.einsum("ni,nij->nj", w[hit], fields[start+ids[hit]])
    if coverage.max() != 1:
        raise ValueError("Overlapping UV faces or empty atlas")
    # Dilate data outside UV borders for mipmaps. Do not extend playable areas.
    filled = coverage.astype(bool)
    for _ in range(size//256):
        for axis, step in ((0, 1), (0, -1), (1, 1), (1, -1)):
            y, x = np.nonzero(np.roll(filled, step, axis) & ~filled)
            image[y, x] = image[y-step*(axis == 0), x-step*(axis == 1)]
            filled[y, x] = True
    image[:, :, 0] *= coverage
    return image, coverage.astype(bool)


def pigment(fields):
    """Unlit albedo (sRGB floats) and linear roughness, independent of the camera."""
    rng = np.random.default_rng(702)
    size = fields.shape[0]
    oil, flush = fields[..., 2], fields[..., 3]
    def layer(period):
        return noise(rng, size, period*size/2048)
    mottling = .48*layer(55) + .53*layer(20) + .32*layer(7) + .17*layer(2.6)
    grain = layer(3.2)
    pigment = .38*layer(105) + .41*layer(23) + .28*layer(9) + .18*grain
    freckles = smooth(1.28, 2.55, layer(4) + .28*layer(1.6) + .21*layer(18))
    redness = flush + .34*mottling
    value = .029*pigment + .009*grain - .068*freckles
    color = np.stack((.759 + .051*redness + value,
                      .535 - .057*redness + value,
                      .419 - .032*redness + value*.94), axis=2)
    roughness = .56 - .22*oil + .033*grain + .035*mottling
    return np.clip(color, .12, .95), np.clip(roughness, .245, .67)
