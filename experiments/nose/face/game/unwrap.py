"""Anatomical cuts in mm. Positive disk maps followed by bounded free relaxation."""

import sys
import scipy.sparse as sp
from scipy.sparse.csgraph import connected_components
from scipy.sparse.linalg import spsolve
import shapely
from common import np, igl, root, cache, load, norm, areas, Tree

sys.path.insert(0, str(root.parents[1]))
from sculpt import anatomy


def cuts(v, t):
    p = v[t].mean(1)
    x, y, z = p.T
    lab = np.where(y < 52, 0, np.where(x < 0, 1, 2))
    lab[z < -79] = 3 + (x[z < -79] > 0).astype(int)
    lab[z < -114] = 5
    lab[(abs(x) > 66) & (abs(y - 93) < 25) & (abs(z - 14) < 36)] = 6
    around = (abs(x) < 20) & (y < 4) & (abs(z) < 15)
    lab[np.where(around)[0][anatomy(x[around], -y[around], z[around], True)[0] > 0.25]] = 7
    for side, sign in [("L", 1), ("R", -1)]:
        near = (abs(x - sign * 29) < 18) & (abs(z - 35) < 15) & (y < 36)
        dist = Tree(*load("Globe." + side)).query(p[near])[0]
        lab[np.where(near)[0][dist < 0.62]] = 8
    adj = igl.triangle_triangle_adjacency(t)[0]
    for _ in range(8):
        a, b, c = lab[adj.T]
        lab = np.where(a == b, a, np.where(a == c, a, np.where(c == b, b, lab)))
    # Remove tiny islands and single-vertex bridges at the cuts.
    for _ in range(16):
        i, j = np.where(lab[adj] == lab[:, None])
        _, parts = connected_components(
            sp.coo_matrix((np.ones(len(i)), (i, adj[i, j])), shape=(len(t), len(t)))
        )
        small = np.bincount(parts)[parts] < 15
        lab[small] = lab[adj[small, 0]]
        changed = small.sum()
        for k in np.unique(parts):
            ids = np.where(parts == k)[0]
            cut = parts[adj[ids]] != k
            r, s = np.where(cut)
            nodes = t[ids[r], s]
            bad, count = np.unique(nodes, return_counts=True)
            for u in bad[count > 1]:
                h = np.where((t == u).any(1))[0]
                lab[h] = np.bincount(lab[h]).argmax()
                changed += 1
        if not changed:
            break
    assert not changed, changed
    return sorted(
        [(int(lab[parts == k][0]), np.where(parts == k)[0]) for k in np.unique(parts)],
        key=lambda a: (a[0], a[1][0]),
    )


def signed(uv, t):
    a, b, c = uv[t.T]
    x, y = (b - a).T
    u, w = (c - a).T
    return x * w - u * y


def planar(p, t, kind):
    loops = sorted([np.array(l) for l in igl.boundary_loop_all(t)], key=len, reverse=True)
    b = loops[0]
    assert len(set(np.concatenate(loops))) == sum(map(len, loops))
    # Cap inner boundary components with a virtual fan during initialization.
    tris = [t]
    for i, h in enumerate(loops[1:]):
        tris.append(np.stack([np.roll(h, -1), h, h * 0 + len(p) + i], 1))
    A = igl.adjacency_matrix(np.vstack(tris)).astype(float)
    L = sp.csgraph.laplacian(A).tocsc()
    inner = np.setdiff1d(np.arange(A.shape[0]), b)
    angle = np.cumsum(norm(p[b] - p[np.roll(b, 1)]))
    angle *= 2 * np.pi / angle[-1]
    uv = np.zeros((len(p) + len(loops) - 1, 2))
    area = norm(areas(p, t)).sum() / 2
    uv[b] = np.stack([np.cos(angle), np.sin(angle)], 1) * np.sqrt(area / np.pi)
    uv[inner] = spsolve(L[inner, :][:, inner], -L[inner, :][:, b] @ uv[b])
    fans = uv.copy()
    uv = uv[: len(p)]
    print("chart", kind, len(p), list(map(len, loops)), signed(uv, t).min(), flush=True)
    assert signed(uv, t).min() > 0
    points, mesh, initial = p, t, uv
    if kind == 0 and "cap" in sys.argv:
        points = np.vstack([p] + [p[h].mean(0) for h in loops[1:]])
        mesh = np.vstack(tris)
        initial = np.vstack([uv] + [uv[h].mean(0) for h in loops[1:]])
        print("fan", signed(initial, mesh).min())
    data = igl.slim_precompute(
        np.asfortranarray(points),
        np.asfortranarray(mesh, "i"),
        np.asfortranarray(initial),
        igl.MappingEnergyType.SYMMETRIC_DIRICHLET,
        np.zeros(0, "i"),
        np.empty((0, 2)),
        0,
    )
    good = uv.copy()
    for _ in range(4):
        uv = igl.slim_solve(data, 3)[: len(p)]
        ok = shapely.Polygon(uv[b], [uv[h] for h in loops[1:]]).is_valid

        if ok and signed(uv, t).min() > 0:
            good = uv.copy()
        print(
            "  stretch",
            np.round(np.percentile(signed(uv, t) / norm(areas(p, t)), [0, 5, 50, 95, 100]), 3),
            ok,
            flush=True,
        )
    if kind == 0:
        # Give the four inner loops a simple boundary. Parameterize it by
        # physical arc length and match its phase to the free solution.
        pins, targets = [], []
        for h in loops[1:]:
            q = uv[h]
            _, _, axes = np.linalg.svd(q - q.mean(0), full_matrices=False)
            if np.linalg.det(axes) < 0:
                axes[1] *= -1
            arc = np.cumsum(norm(p[h] - p[np.roll(h, 1)]))
            a = arc * (-2 * np.pi / arc[-1])
            r = (12, 3.8) if len(h) > 180 else (5.8, 2.7)

            def ellipse(phi):
                return np.stack([r[0] * np.cos(a + phi), r[1] * np.sin(a + phi)], 1) @ axes + q.mean(0)

            goal = min(
                [ellipse(phi) for phi in np.linspace(0, 2 * np.pi, 257)], key=lambda x: ((x - q) ** 2).sum()
            )
            pins.extend(h)
            targets.extend(goal)
        data = igl.slim_precompute(
            np.asfortranarray(p),
            np.asfortranarray(t, "i"),
            np.asfortranarray(fans[: len(p)]),
            igl.MappingEnergyType.SYMMETRIC_DIRICHLET,
            np.array(pins, "i"),
            np.asfortranarray(targets),
            1800.0,
        )
        solved = False
        for _ in range(8):
            uv = igl.slim_solve(data, 3)
            ok = shapely.Polygon(uv[b], [uv[h] for h in loops[1:]]).is_valid
            scale = signed(uv, t) / norm(areas(p, t))
            print("pins", np.percentile(scale, [0, 1, 50, 99, 100]), ok, flush=True)
            if ok and scale.min() > 0 and scale.min() > 0.025:
                good = uv.copy()
                solved = True
        assert solved
        # Orthogonal Procrustes, no reflection. Face photographed head-on.
        a, _, c = np.linalg.svd((good - good.mean(0)).T @ (p[:, [0, 2]] - p[:, [0, 2]].mean(0)))
        assert np.linalg.det(a @ c) > 0
        good = good @ a @ c
    return good


if __name__ == "__main__":
    repeat = "repeat" in sys.argv
    v, t = load("second" if repeat else "final")
    charts = cuts(v, t)
    print([(k, len(f)) for k, f in charts], flush=True)
    for j, (kind, ids) in enumerate(charts):
        if "face" in sys.argv and kind:
            continue
        idx, t0 = np.unique(t[ids], return_inverse=True)
        tri = t0.reshape(-1, 3)
        uv = planar(v[idx], tri, kind)
        np.savez(
            cache / (("copy" if repeat else "chart") + str(j) + ".npz"), uv=uv, tri=tri, ids=ids, kind=kind
        )
