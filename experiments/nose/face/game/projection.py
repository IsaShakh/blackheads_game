"""Sample the immutable high mesh on a temporary 4x subdivision, never in the FBX."""

from common import np, igl, cache, load, Tree, report, interp, bary, dot, unit, edges
from numba import njit


@njit(cache=True)
def zbuffer(p, t, size):
    depth = np.full((size, size), -1e4, np.float32)
    for a, b, c in t:
        x, y, z = p[a]
        u, w, h = p[b] - p[a]
        r, s, d = p[c] - p[a]
        det = u * s - r * w
        if det <= 1e-10:
            continue
        for j in range(max(0, int(np.ceil(y + min(0.0, w, s)))), min(size, int(y + max(0.0, w, s)) + 1)):
            for i in range(max(0, int(np.ceil(x + min(0.0, u, r)))), min(size, int(x + max(0.0, u, r)) + 1)):
                l = ((i - x) * s - (j - y) * r) / det
                m = ((j - y) * u - (i - x) * w) / det
                if min(l, m, 1 - l - m) >= 0:
                    depth[j, i] = max(depth[j, i], z + h * l + d * m)
    return depth


def occlusion(v, t, n, count=144):
    # Fixed hemisphere quadrature on the final skin, independent of the portrait lights.
    acc = np.zeros((len(v), 2))
    for k in range(count):
        z = 2 * (k + 0.5) / count - 1
        a = k * 2.39996323
        axis = np.array([np.sqrt(1 - z * z) * np.cos(a), np.sqrt(1 - z * z) * np.sin(a), z])
        right = unit(np.cross([0, 0, 1], axis))
        p = (v - [0, 74, 10]) @ np.stack([right, np.cross(axis, right), axis]).T
        p[:, :2] = p[:, :2] * 7 + 1280
        assert p[:, :2].min() > 0 and p[:, :2].max() < 2559
        depth = zbuffer(p, t, 2560)
        x, y = p[:, :2].round().astype(int).T
        wt = np.maximum(n @ axis, 0)
        acc[:, 0] += wt * (depth[y, x] < p[:, 2] + 0.12 / np.maximum(wt, 0.1))
        acc[:, 1] += wt
    return acc[:, 0] / acc[:, 1]


def main():
    m = np.load(cache / "mesh.npz")
    V, T = load("Head")
    src = np.load(cache / "Head.npz")
    tree = Tree(V, T)
    v, t = m["v"].astype(float), m["t"]
    n = np.empty_like(v)
    n[t] = m["n"]
    ao = occlusion(v, t, n)
    e = edges(t)
    a, b = e.T
    dv = v[b] - v[a]
    k = dot(n[b] - n[a], dv) / dot(dv, dv)
    curve = (np.bincount(a, k, len(v)) + np.bincount(b, k, len(v))) / np.bincount(e.ravel())
    curve = np.clip(0.5 + curve * 0.85, 0, 1)
    # Split by UV, matching the MikkTSpace tangent used in the material.
    _, first, inv = np.unique(
        np.column_stack([t.ravel(), m["uv"].reshape(-1, 2)]), axis=0, return_index=True, return_inverse=True
    )
    ids = t.ravel()[first]
    work = np.column_stack(
        [
            v[ids],
            m["uv"].reshape(-1, 2)[first],
            n[ids],
            m["tangent"].reshape(-1, 3)[first],
            ao[ids],
            curve[ids],
        ]
    )
    work, f = igl.upsample(work, inv.reshape(-1, 3), 2)
    d, i, p = tree.query(work[:, :3])
    print("projection", len(work), d.max(), flush=True)
    tri = T[i]
    w = bary(V, tri, p)
    N = unit(interp(src["n"][tri], w))
    z = unit(work[:, 5:8])
    x = unit(work[:, 8:11] - z * dot(z, work[:, 8:11])[:, None])
    tangent = np.stack([dot(x, N), dot(np.cross(z, x), N), dot(z, N)], 1)
    print("facing", tangent[:, 2].min(), flush=True)
    assert np.isfinite(work).all() and d.max() < 0.18 and tangent[:, 2].min() > 0.4
    result = dict(
        v=work[:, 3:5].astype("f"),
        t=f.astype("i"),
        Rest=p.astype("f"),
        Detail=(tangent * 0.5 + 0.5).astype("f"),
        Shape=work[:, 11:13].astype("f"),
    )
    for field in ("Zones", "Relief", "Margin", "Follicle", "Film", "Tint"):
        result[field] = interp(src[field][tri], w).astype("f")
    np.savez(cache / "projection.npz", **result)
    report(
        "projection",
        dict(
            count=len(work),
            distanceMm=np.percentile(d, [50, 95, 99, 100]),
            worst=work[d.argmax(), :3],
            normalDot=np.percentile(tangent[:, 2], [0, 1, 50]),
            ao=[ao.min(), ao.max()],
        ),
    )


if __name__ == "__main__":
    main()
