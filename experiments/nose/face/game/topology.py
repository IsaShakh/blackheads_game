"""Variable metric contractions on the closed surface, then projected relaxation."""

import sys
import numba as nb
from common import np, load, cache, edges, norm, dot, smooth, areas, metrics, Tree, unit, normals


def spacing(v, t, n, factor):
    x, y, z = v.T
    u = abs(x)
    front = smooth(y, 68, 35) * smooth(z, -86, -59) * smooth(z, 126, 98)
    head = 2.85 - 1.77 * front
    eye = smooth(abs(u - 29), 23, 16) * smooth(abs(z - 35), 15, 7)
    lip = smooth(abs(z + 30), 15, 8) * smooth(u, 29, 20)
    core = smooth(u, 28, 16) * smooth(z, 43, 22) * smooth(z, -22, -9)
    cheek = smooth(u, 68, 52) * smooth(abs(z), 39, 16)
    brow = smooth(u, 58, 43) * smooth(z, 103, 84) * smooth(z, 34, 48)
    chin = smooth(u, 36, 21) * smooth(abs(z + 52), 19, 11)
    budget = np.minimum.reduce(
        [
            1.08 - 0.54 * core,
            1.08 - 0.40 * cheek,
            1.08 - 0.31 * brow,
            1.08 - 0.39 * chin,
            1.08 - 0.47 * eye,
            1.08 - 0.48 * lip,
        ]
    )
    head -= front * (1.08 - budget)
    ear = smooth(u, 58, 68) * smooth(abs(y - 94), 30, 18) * smooth(abs(z - 15), 43, 30)
    head = np.minimum(head, 2.85 - 1.82 * ear)
    # Estimate maximum directional curvature. Sagitta of a chord is k L² / 8.
    e = edges(t)
    a, b = e.T
    k = np.zeros(len(v))
    deriv = norm(n[a] - n[b]) / np.maximum(0.05, norm(v[a] - v[b]))
    for j in (a, b):
        np.maximum.at(k, j, deriv)
    tol = 0.067 - 0.056 * front - 0.039 * ear * (1 - front)
    h = np.minimum(head, np.sqrt(8 * np.maximum(0.006, tol) / (k + 0.001)))
    h = np.maximum(0.235, h) * factor
    for _ in range(4):
        old = h.copy()
        np.minimum.at(h, a, old[b] * 1.17 + 0.025)
        np.minimum.at(h, b, old[a] * 1.17 + 0.025)
    return h


@nb.njit(cache=True)
def shrink(v, t, links, nv, order, e, h):
    # Each vertex stores a ring of incident triangles. A legal edge must have
    # precisely the two incident faces and just two common neighbours.
    mark = np.full(len(v), -1, np.int32)
    seen = np.full(len(v), -1, np.int32)
    count = 0
    for i in order:
        a, b = e[i]
        if nv[a] == 0 or nv[b] == 0 or nv[a] + nv[b] > 18:
            continue
        x = (v[a, 0] + v[b, 0]) * 0.5
        y = (v[a, 1] + v[b, 1]) * 0.5
        z = (v[a, 2] + v[b, 2]) * 0.5
        shared, common = 0, 0
        ok = True
        for p in (a, b):
            for j in range(nv[p]):
                index = links[p, j]
                tri = t[index]
                for r in range(3):
                    other = tri[r]
                    if p == a:
                        if other != a and other != b:
                            mark[other] = i
                    elif mark[other] == i and seen[other] != i:
                        seen[other] = i
                        common += 1
                    if other == p:
                        m = tri[(r + 1) % 3]
                        k = tri[(r + 2) % 3]
                if m == a or k == a or m == b or k == b:
                    shared += 1
                    continue
                dx, dy, dz = v[k, 0] - v[m, 0], v[k, 1] - v[m, 1], v[k, 2] - v[m, 2]
                ex, ey, ez = x - v[m, 0], y - v[m, 1], z - v[m, 2]
                ux, uy, uz = v[p, 0] - v[m, 0], v[p, 1] - v[m, 1], v[p, 2] - v[m, 2]
                l = dx * dx + dy * dy + dz * dz
                length = ex * ex + ey * ey + ez * ez
                q = dx * ex + dy * ey + dz * ez
                area2 = l * length - q * q
                cos = l * (ex * ux + ey * uy + ez * uz) - q * (dx * ux + dy * uy + dz * uz)
                before = l * (ux * ux + uy * uy + uz * uz) - (dx * ux + dy * uy + dz * uz) ** 2
                if area2 < 0.022 * (l + length - q) ** 2 or cos <= 0 or cos * cos < 0.84 * before * area2:
                    ok = False
                    break
            if not ok:
                break
        if not ok or common != 2 or shared != 4:
            continue
        j = 0
        while j < nv[b]:
            idx = links[b, j]
            tri = t[idx]
            if tri[0] == a or tri[1] == a or tri[2] == a:
                for r in range(3):
                    p = tri[r]
                    for s in range(nv[p]):
                        if links[p, s] == idx:
                            nv[p] -= 1
                            links[p, s] = links[p, nv[p]]
                            break
                t[idx, 0] = -1
            else:
                for r in range(3):
                    if tri[r] == b:
                        tri[r] = a
                links[a, nv[a]] = idx
                nv[a] += 1
                j += 1
        nv[b] = 0
        v[a, 0], v[a, 1], v[a, 2] = x, y, z
        h[a] = 0.5 * (h[a] + h[b])
        count += 1
    return count


@nb.njit(cache=True)
def rings(t, N):
    links = np.zeros((N, 32), np.int32)
    nv = np.zeros(N, np.int32)
    for i in range(len(t)):
        for p in t[i]:
            assert nv[p] < 32
            links[p, nv[p]] = i
            nv[p] += 1
    return links, nv


def contract(v, t, h):
    for iteration in range(20):
        e = edges(t)
        a, b = e.T
        rel = 2 * norm(v[a] - v[b]) / (h[a] + h[b])
        ids = np.where(rel < 0.76)[0]
        if len(ids) == 0:
            break
        order = ids[np.argsort(rel[ids], kind="stable")]
        links, nv = rings(t, len(v))
        count = shrink(v, t, links, nv, order, e, h)
        keep = nv > 0
        v, h = v[keep], h[keep]
        t = (np.cumsum(keep, dtype="i") - 1)[t[t[:, 0] != -1]]
        print("contractions", count, len(v), flush=True)
        if count <= 2:
            break
    return v, t, h


def flip(v, t):
    # Flip only convex diagonals which improve the worse triangle of the pair.
    E = np.vstack([t, t[:, [1, 2, 0]], t[:, [2, 0, 1]]])
    a, b, _ = E.T
    i, j = np.where(a < b)[0], np.where(a > b)[0]
    key = a.astype(np.int64) * len(v) + b
    i, j = i[np.argsort(key[i])], j[np.argsort(b[j].astype(np.int64) * len(v) + a[j])]
    a, b, c = E[i].T
    d = E[j, 2]
    assert np.array_equal(a, E[j, 1]) and np.array_equal(b, E[j, 0])

    def quality(m, n, k):
        x, y = v[n] - v[m], v[k] - v[m]
        area = np.cross(x, y)
        return norm(area) / (dot(x, x) + dot(y, y) - dot(x, y)), unit(area)

    p, u = quality(a, b, c)
    q, w = quality(b, a, d)
    r, l = quality(c, d, b)
    s, g = quality(d, c, a)
    gain = np.minimum(r, s) - np.minimum(p, q)
    k = np.where(
        (gain > 0.005) & (dot(u, w) > 0.89) & (dot(l, g) > 0.89) & (dot(u, l) > 0.9) & (dot(w, g) > 0.9)
    )[0]
    order = k[np.argsort(-gain[k], kind="stable")]
    taken = np.zeros(len(t), bool)
    for f in order:
        m, n = i[f] % len(t), j[f] % len(t)
        if taken[m] or taken[n]:
            continue
        t[m], t[n] = (c[f], d[f], b[f]), (d[f], c[f], a[f])
        taken[m] = taken[n] = True


def relax(tree, v, t, h, iters):
    for it in range(iters):
        if it % 2 == 0:
            flip(v, t)
        e = edges(t)
        a, b = e.T
        # The target is a weighted one-ring centroid, constrained to the source.
        wt = 1 / (h[a] + h[b]) ** 2
        w = np.bincount(a, wt, len(v)) + np.bincount(b, wt, len(v))
        center = np.stack(
            [(np.bincount(a, wt * x[b], len(v)) + np.bincount(b, wt * x[a], len(v))) / w for x in v.T], axis=1
        )
        n = normals(v, t)
        move = center - v
        move -= n * dot(move, n)[:, None]
        candidate = tree.query(v + 0.59 * move)[2]
        before = areas(v, t)
        for _ in range(10):
            after = areas(candidate, t)
            bad = dot(before, after) < 0.34 * dot(before, before)
            if not bad.any():
                break
            candidate[t[bad]] = v[t[bad]]
        v = candidate
    return v, t


def make(name, factor, tree, V, T, N):
    h = spacing(V, T, N, factor)
    v, t, h = contract(V.copy(), T.copy(), h)
    v, t = relax(tree, v, t, h, 6)
    v, t, h = contract(v, t, h * 0.84)
    v, t = relax(tree, v, t, h, 8)
    print(name, metrics(v, t), flush=True)
    np.savez(cache / (name + ".npz"), v=v.astype("f"), t=t)


if __name__ == "__main__":
    V, T = load("Head")
    N = np.load(cache / "Head.npz")["n"].astype(float)
    tree = Tree(V, T)
    for name in sys.argv[1:] or ["base", "lean", "fine"]:
        make(name, dict(lean=1.38, base=1.0, fine=0.78, repeat=1.0)[name], tree, V, T, N)
