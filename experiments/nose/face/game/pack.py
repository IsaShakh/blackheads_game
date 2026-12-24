"""Reserve most of UV0 for the unbroken expression and contact surface."""

from common import np, igl, cache, load, report, norm, dot, regions
from unwrap import signed
import shapely
import sys

# Packing boxes in 4K pixels. 20 px gutter on EACH side.
boxes = [
    (0, 0, 3100, 4096),
    (3100, 0, 4096, 1270),
    (3100, 1270, 4096, 2260),
    (3100, 2260, 3580, 2510),
    (3580, 2260, 4096, 2510),
    (3100, 2510, 3600, 2890),
    (3100, 2890, 4096, 3490),
    (3100, 3490, 4096, 4096),
    (3600, 2510, 3840, 2700),
    (3840, 2510, 4096, 2700),
    (3600, 2700, 3840, 2890),
    (3840, 2700, 4096, 2890),
]


def principal(v, uv):
    a, b, c = v.transpose(1, 0, 2)
    u, w, r = uv.transpose(1, 0, 2)
    dx, dy = b - a, c - a
    l = norm(dx)
    h = dot(dx, dy) / l
    m = norm(np.cross(dx, dy)) / l
    x = (w - u) / l[:, None]
    y = (r - u - h[:, None] * x) / m[:, None]
    return np.linalg.svd(np.stack([x, y], 1), compute_uv=False)


def pack(repeat):
    v, t = load("second" if repeat else "final")
    uv = np.zeros((len(t), 3, 2), "f")
    label = np.full(len(t), -1)
    polys = []
    for j, (x, y, X, Y) in enumerate(boxes):
        a = np.load(cache / (("copy" if repeat else "chart") + str(j) + ".npz"))
        u, f, ids = a["uv"], a["tri"], a["ids"]
        if (X - x > Y - y) != (np.ptp(u[:, 0]) > np.ptp(u[:, 1])):
            u = u[:, [1, 0]] * [-1, 1]
        scale = np.min((np.array([X - x, Y - y]) - 40) / np.ptp(u, axis=0))
        u = ((u - (u.max(0) + u.min(0)) / 2) * scale + np.array([(X + x) / 2, (Y + y) / 2])) / 4096
        u = u.astype("f")
        loops = sorted(igl.boundary_loop_all(f), key=len, reverse=True)
        poly = shapely.Polygon(u[loops[0]], [u[h] for h in loops[1:]])
        assert poly.is_valid and all(poly.distance(b) * 4096 >= 39.99 for b in polys)
        polys.append(poly)
        assert np.min(signed(u, f)) > 0
        assert abs(poly.area - signed(u, f).sum() / 2) < 1e-6
        uv[ids] = u[f]
        assert (label[ids] == -1).all()
        label[ids] = j
    assert (label >= 0).all() and uv.min() > 0 and uv.max() < 1
    sv = principal(v[t], uv.astype(float) * 4096)
    density = np.sqrt(sv.prod(1))
    result = dict(
        islands=len(polys),
        fill=sum(g.area for g in polys),
        gutterPx=min(g.distance(b) * 4096 for j, g in enumerate(polys) for b in polys[:j]),
        splits=sum(len(np.unique(t[label == j])) for j in range(len(polys))),
        percentiles=[0, 5, 50, 95, 100],
        zones={},
    )
    for key, m in regions(v[t].mean(1)).items():
        result["zones"][key] = dict(
            pxPerMm=np.percentile(density[m], result["percentiles"]),
            stretch=np.percentile(sv[m, 0] / sv[m, 1], result["percentiles"]),
        )
    if repeat:
        baseline = np.load(cache / "atlas.npz")
        for k, r in dict(v=v.astype("f"), t=t, uv=uv, label=label).items():
            assert np.array_equal(baseline[k], r), k
        print("Rebuild: exact vertices, triangles, UV and islands")
    else:
        report("uv", result)
        np.savez(
            cache / "atlas.npz",
            v=v.astype("f"),
            t=t,
            uv=uv,
            label=label,
            density=density,
            stretch=sv[:, 0] / sv[:, 1],
        )
    print(result["fill"], result["splits"], result["zones"]["nose"])


if __name__ == "__main__":
    pack("repeat" in sys.argv)
