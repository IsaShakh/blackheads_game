"""Spend extra samples on measured surface errors and smooth the density transition."""

import sys
from common import np, Tree, load, cache, edges, norm, dot, metrics, areas, unit
from topology import flip


def tolerance(p):
    x, y, z = p.T
    return np.select(
        [
            (y < 9) & (abs(x) < 23) & (z > -14) & (z < 32),
            (y < 45) & (abs(x) < 60) & (z > -64) & (z < 98),
            (abs(x) > 55) & (abs(y - 93) < 28) & (abs(z - 14) < 36),
        ],
        [0.011, 0.019, 0.055],
        default=0.103,
    )


def refine(v, t, tree):
    for iteration in range(10):
        E = np.vstack([t, t[:, [1, 2, 0]], t[:, [2, 0, 1]]])
        a, b, c = E.T
        i, j = np.where(a < b)[0], np.where(a > b)[0]
        i = i[np.argsort(a[i].astype(np.int64) * len(v) + b[i])]
        j = j[np.argsort(b[j].astype(np.int64) * len(v) + a[j])]
        a, b, c = E[i].T
        d = E[j, 2]
        assert np.array_equal(a, E[j, 1]) and np.array_equal(b, E[j, 0])
        mid = (v[a] + v[b]) * 0.5
        length = norm(v[a] - v[b])
        error, _, p = tree.query(mid)
        x, y, z = mid.T
        limit = np.select(
            [(y < 28) & (abs(x) < 59) & (abs(z) < 23), (y < 32) & (abs(x) < 54) & (z < 94) & (z > -60)],
            [1.0, 1.24],
            default=4.2,
        )
        ratio = np.maximum(error / tolerance(mid), length / limit)
        # Longest first across a patch, then resolve curvature misses.
        cost = np.zeros(len(t))
        for f in (i, j):
            np.maximum.at(cost, f % len(t), ratio)
        priority = np.maximum(cost[i % len(t)], cost[j % len(t)]) * length
        P = np.where((priority > length) & (length > 0.17))[0]
        P = P[np.argsort(-priority[P], kind="stable")]
        q = norm(areas(v, t))
        A, B, C = v[t.T]
        q /= dot(A - B, A - B) + dot(C - B, C - B) + dot(A - C, A - C)
        accepted = np.ones(len(P), bool)
        for f, r, s in [(i, a, c), (j, b, d)]:
            for h in (a, b):
                u = v[h[P]] - p[P]
                w = v[s[P]] - p[P]
                aq = norm(np.cross(u, w)) / (dot(u, u) + dot(w, w) + dot(u - w, u - w))
                accepted &= aq > np.minimum(q[f[P] % len(t)] * 0.82, 0.115)
        done = np.zeros(len(t), bool)
        chosen = []
        for k in P[accepted]:
            r, s = i[k] % len(t), j[k] % len(t)
            if done[r] or done[s]:
                continue
            done[r] = done[s] = True
            chosen.append(k)
        if not chosen:
            break
        k = np.array(chosen)
        g = np.arange(len(v), len(v) + len(k))
        t[i[k] % len(t)] = np.stack([a[k], g, c[k]], 1)
        t[j[k] % len(t)] = np.stack([b[k], g, d[k]], 1)
        t = np.vstack([t, np.stack([g, b[k], c[k]], 1), np.stack([g, a[k], d[k]], 1)]).astype("i")
        v = np.vstack([v, p[k]])
        print(iteration, len(v), len(P), len(k), flush=True)
        for _ in range(2):
            flip(v, t)
        # Laplacian redistribution on added rings, preserve distinctive creases.
        e = edges(t)
        a, b = e.T
        count = np.bincount(e.ravel())
        m = np.stack([(np.bincount(a, z[b], len(v)) + np.bincount(b, z[a], len(v))) / count for z in v.T], 1)
        d, _, candidate = tree.query(0.57 * v + 0.43 * m)
        candidate[d > tolerance(v) * 0.75] = v[d > tolerance(v) * 0.75]
        before = areas(v, t)
        for _ in range(5):
            after = areas(candidate, t)
            bad = (dot(before, after) < 0.57 * dot(before, before)) | (dot(unit(before), unit(after)) < 0.97)
            if not bad.any():
                break
            candidate[t[bad]] = v[t[bad]]
        v = candidate
    return v, t


if __name__ == "__main__":
    v, t = refine(*load("repeat" if "repeat" in sys.argv else "base"), Tree(*load("Head")))
    print(metrics(v, t))
    np.savez(cache / ("second.npz" if "repeat" in sys.argv else "final.npz"), v=v.astype("f"), t=t)
