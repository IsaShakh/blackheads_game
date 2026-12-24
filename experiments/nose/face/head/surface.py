"""Extend A0.2 surface nets to the closed head, retaining the nasal samples."""
import numpy as np
from sculpt import axis
from forms import section, ramp


def extend(core, intervals):
    out = list(core)
    for end, step in intervals:
        while out[-1] < end:
            out.append(out[-1]+step)
    return np.array(out, 'f')


def axes():
    core = axis(.18, 20, 21, .85)
    x = extend(core[core >= 0], [(49, .28), (83, .285)])
    x = np.r_[-x[:0:-1], x]
    d = axis(.18, 23, 24, .85)
    d = -extend(d[d > -28], [(32, .36), (63, .49), (120, .295), (174, 1.)])[::-1]
    z = axis(.18, 12, 21, .85)
    up = extend(z[z >= 0], [(48, .222), (61, .4), (141, .86)])
    down = extend(-z[(z < 0) & (z > -14)][::-1], [(43, .21), (72, .46), (122, .86)])
    return x, d, np.r_[-down[::-1], up]


def resolve_saddles(vol, z):
    """Four crossings of one voxel facet would give four incident quads.
    Resolve each ambiguity at the corner nearest zero, only on lips/lids.
    The original nasal samples are never candidates for adjustment.
    """
    for _ in range(8):
        changes = 0
        for lo, hi in [(-35, -26), (24, 49)]:
            region = vol[np.searchsorted(z, lo):np.searchsorted(z, hi)]
            for k in range(3):
                slab = np.moveaxis(region, k, 0)
                sign = slab < 0
                flip = sign[:, 1:] != sign[:, :-1]
                saddle = flip[:, :, :-1] & flip[:, :, 1:] & (
                    sign[:, :-1, :-1] != sign[:, :-1, 1:])
                for i, j, l in zip(*np.nonzero(saddle)):
                    tile = slab[i, j:j+2, l:l+2]
                    n = np.argmin(np.abs(tile))
                    tile.flat[n] = np.copysign(.005, tile.flat[3-n]*-1)
                    changes += 1
        if not changes:
            return
    raise RuntimeError('Unresolved saddle')


def fit_bridge(verts):
    """Where the eyelids need more Z samples, settle the new vertices
    onto the original coarse upper bridge. Blend out before the canthi.
    """
    from mathutils.bvhtree import BVHTree
    from sculpt import surface
    v, f = surface()
    mask = (np.abs(v[:, 0]) < 17) & (v[:, 2] > 9) & (v[:, 2] < 41)
    local = f[mask[f].all(axis=1)]
    ids, inv = np.unique(local.ravel(), return_inverse=True)
    ref = BVHTree.FromPolygons(v[ids].astype('f').tolist(), inv.reshape(-1, 4).tolist())
    x, y, z = verts.T
    i = (abs(x) < 14) & (z > 13) & (z < 36) & (y < 7)
    src = verts[i]
    weight = ramp(z[i], 13, 17)*ramp(z[i], 36, 29)*ramp(abs(x[i]), 13, 8.35)
    target = np.array([ref.find_nearest(p)[0][:] for p in src])
    verts[i] += (target-src)*weight[:, None]


def skin():
    coords = axes()
    shape = np.array([len(a) for a in coords])
    assert all((np.diff(a) > .12).all() for a in coords)
    print('Grid', shape, flush=True)
    # Store successive transverse sections contiguously.
    x, d, z = coords
    vol = np.empty((len(z), len(x), len(d)), 'f')
    for i, h in enumerate(z):
        vol[i] = section(x, d, h)
    assert np.isfinite(vol).all()
    assert all((np.take(vol, (0, -1), axis=k) > 0).all() for k in range(3))
    resolve_saddles(vol, z)
    inside = (vol < 0).transpose(1, 2, 0)
    strides = np.array([shape[1]*shape[2], shape[2], 1])
    cells, samples = [], []
    for n in range(3):
        ii, jj = (n+1)%3, (n+2)%3
        idx = np.array(np.nonzero(np.diff(inside, axis=n))).T
        adj = idx.copy()
        adj[:, n] += 1
        v0 = vol.transpose(1, 2, 0)[tuple(idx.T)]
        v1 = vol.transpose(1, 2, 0)[tuple(adj.T)]
        p = np.stack([a[idx[:, k]] for k, a in enumerate(coords)], axis=1)
        p[:, n] += (coords[n][adj[:, n]]-p[:, n])*(v0/(v0-v1))
        q = (idx @ strides)[:, None] - [0, strides[ii], strides[ii]+strides[jj], strides[jj]]
        q[v0 < 0] = q[v0 < 0, ::-1]
        cells.append(q)
        samples.append(p)
    del vol, inside
    _, ids = np.unique(np.concatenate(cells).ravel(), return_inverse=True)
    faces = ids.reshape(-1, 4).astype('i')
    count = np.bincount(ids)
    verts = np.stack([np.bincount(ids, np.repeat(v, 4))/count
                      for v in np.concatenate(samples).T], axis=1)
    # A0.2 averaging order, including the sign change for Blender.
    nei = np.roll(faces, 1, axis=1).ravel()
    for _ in range(6):
        for v in verts.T:
            v += (np.bincount(ids, v[nei])/count-v)*.6
    # Round the small return where the upper and lower margins meet.
    # Limit the support in depth to the anterior wall of the tear lake.
    x, d, z = verts.T
    corner = ramp(abs(abs(x)-17.7), 3.4, 1.23)*ramp(abs(z-29.1), 3.55, 1.33)*ramp(abs(d+5), 3.2, 1.51)
    relax_patch(verts, ids, nei, count, corner, 10)
    relax_ears(verts, faces, ids, nei, count)
    verts[:, 1] *= -1
    fit_bridge(verts)
    # Match the broad front contour after eye/chin registration. Keep the
    # socket and A0.2 fixed. The displacement follows the jaw into the neck.
    x, y, z = verts.T
    low = ramp(z, 19, -25)
    breadth = 4.65 * ramp(z, 122, 57) * (1-.32*ramp(z, -41, -80))
    breadth -= 1.65*np.exp(-((z+49)/13)**2)
    x += np.sign(x)*breadth*ramp(abs(x), 44-18*low, 67-11*low)
    # A subtle difference in height between the two ears. The displacement
    # falls to zero before it reaches the orbital or nasal region.
    z += .63*np.sign(x)*ramp(abs(x), 55, 71)*ramp(abs(y-94), 39, 19)*ramp(abs(z-16), 41, 28)
    from contour import proportions
    proportions(verts)
    verts = verts.astype('f')
    fair_helix(verts, faces)
    from midface import soften_arch
    soften_arch(verts)
    # Distribute residual compression at the fork of the antihelix.
    x, y, z = verts.T
    branch = ramp(abs(x), 58, 71)*ramp(abs(y-96), 22, 12)*ramp(abs(z-24), 19, 9)
    relax_patch(verts, ids, nei, count, branch, 7)
    return verts, faces


def relax_patch(verts, ids, nei, count, w, iterations):
    subset = w > 0
    local = subset[ids]
    own, adjacent = ids[local], nei[local]
    group = np.cumsum(subset)[own]-1
    for _ in range(iterations):
        mean = np.stack([np.bincount(group, v[adjacent])/count[subset]
                         for v in verts.T], axis=1)
        verts[subset] += (mean-verts[subset])*(.55*w[subset, None])


def relax_ears(verts, faces, ids, nei, count):
    # Blend away the stair pattern where the oblique auricular rim crosses
    # the coarser rear grid. Restrict additional relaxation to the ears.
    x, d, z = verts.T
    w = ramp(abs(x), 51, 61)*ramp(abs(d+92), 38, 24)*ramp(abs(z-16), 39, 28)
    relax_patch(verts, ids, nei, count, w, 3)
    subset = w > 0
    # Diffuse residual curvature with a geometric Laplacian. Pure
    # neighbour averaging can bunch vertices where the cell size changes.
    ring = faces[subset[faces].any(axis=1)]
    numbers, rev = np.unique(ring.ravel(), return_inverse=True)
    local = verts[numbers]
    a, b, c, e = rev.reshape(-1, 4).T
    a, b, c = np.r_[a, a], np.r_[b, c], np.r_[c, e]
    src, dst, apex = np.r_[a, b, c], np.r_[b, c, a], np.r_[c, a, b]
    for _ in range(42):
        v = local[src]-local[apex]
        u = local[dst]-local[apex]
        cot = np.sum(u*v, axis=1)/np.maximum(np.linalg.norm(np.cross(u, v), axis=1), 1e-10)
        def total(values):
            return np.bincount(src, values, len(local)) + np.bincount(dst, values, len(local))
        denom = np.maximum(total(abs(cot)), 1e-6)
        for co in local.T:
            delta = cot*(co[dst]-co[src])
            co += (.5*w[numbers]/denom)*(np.bincount(src, delta, len(co)) -
                                         np.bincount(dst, delta, len(co)))
    verts[numbers] = local


def fair_helix(verts, faces):
    """Fit a local quadratic in each tangent plane on the auricular rim.

    A fixed neighbourhood in millimetres avoids the sampling-rate changes
    left by graph smoothing as the rim crosses oblique grid cells.
    """
    from mathutils.kdtree import KDTree
    x, y, z = verts.T
    mask = ramp(abs(x), 58, 68)*ramp(abs(y-94), 33, 22)*ramp(abs(z-15), 35, 26)
    ring = faces[(mask[faces] > 0).any(axis=1)]
    indices, local = np.unique(ring.ravel(), return_inverse=True)
    pts = verts[indices].astype('d')
    a, b, c, d = pts[local.reshape(-1, 4)].transpose(1, 0, 2)
    normals = np.zeros_like(pts)
    np.add.at(normals, local, np.repeat(np.cross(c-a, d-b), 4, axis=0))
    normals /= np.maximum(1e-10, np.linalg.norm(normals, axis=1, keepdims=True))
    tree = KDTree(len(pts))
    for j, p in enumerate(pts):
        tree.insert(p, j)
    tree.balance()
    targets = np.flatnonzero(mask[indices] > 0)
    for ids in np.array_split(targets, 1+len(targets)//1024):
        neighbours = [[j for _, j, _ in tree.find_range(pts[i], 1.56)] for i in ids]
        # Padding with the central point is harmless with zero weight.
        wide = max(map(len, neighbours))
        take = np.broadcast_to(ids[:, None], (len(ids), wide)).copy()
        for row, seq in zip(take, neighbours):
            row[:len(seq)] = seq
        n = normals[ids]
        tangent = np.cross(n, np.eye(3)[np.argmin(abs(n), axis=1)])
        tangent /= np.linalg.norm(tangent, axis=1, keepdims=True)
        basis = np.stack((tangent, np.cross(n, tangent), n), axis=2)
        delta = pts[take]-pts[ids, None]
        u, v, h = (delta @ basis).transpose(2, 0, 1)
        w = np.maximum(0., 1-(u*u+v*v+h*h)/1.56**2)**3
        w *= (take != ids[:, None])
        design = np.stack((np.ones_like(u), u, v, u*u, u*v, v*v), axis=2)
        trans = (design*w[:, :, None]).transpose(0, 2, 1)
        fit = np.linalg.solve(trans @ design + 1e-6*np.eye(6), trans @ h[:, :, None])
        shift = .87*mask[indices[ids]]*np.clip(fit[:, 0, 0], -.036, .036)
        verts[indices[ids]] += shift[:, None]*n
