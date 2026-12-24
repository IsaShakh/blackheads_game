"""Symmetric samples, oriented manifold checks, eye clearance and A0.2 regression."""

from common import (
    np,
    igl,
    cache,
    load,
    report,
    norm,
    dot,
    unit,
    regions,
    areas,
    edges,
    Tree,
    interp,
    bary,
    metrics,
)
from igl.copyleft.cgal import intersect_other, remesh_self_intersections


def stats(d):
    return dict(
        mean=float(d.mean()),
        median=float(np.median(d)),
        p95=float(np.percentile(d, 95)),
        p99=float(np.percentile(d, 99)),
        maximum=float(d.max()),
    )


def shading_normals(name, v, t):
    if name != "final":
        return np.load(cache / (name + ".npz"))["n"]
    m = np.load(cache / "mesh.npz")
    assert np.array_equal(m["v"], v) and np.array_equal(m["t"], t)
    result = np.empty_like(v)
    result[t] = m["n"]
    assert np.array_equal(result[t], m["n"])
    return result


def compare(src, dst, key, region=None):
    v, t = load(src)
    w, f = load(dst)
    tree = Tree(w, f)
    n = shading_normals(src, v, t)
    N = shading_normals(dst, w, f)
    pts = [v, v[t].mean(1)]
    dirs = [n, unit(n[t].mean(1))]
    if src == "final":
        e = edges(t)
        pts.append(v[e].mean(1))
        dirs.append(unit(n[e].mean(1)))
    P, D = np.vstack(pts), np.vstack(dirs)
    if region:
        m = regions(P)[region]
        P, D = P[m], D[m]
    d, idx, q = tree.query(P)
    angle = np.empty(len(P))
    for j in range(0, len(P), 200000):
        z = slice(j, j + 200000)
        tri = f[idx[z]]
        oth = unit(interp(N[tri], bary(w, tri, q[z])))
        angle[z] = np.rad2deg(np.arccos(np.clip(dot(oth, unit(D[z].astype(float))), -1, 1)))
    if key == "gameToHigh":
        np.savez(
            cache / "error.npz",
            mm=d[: len(v)],
            angles=angle[: len(v)],
            centers=d[len(v) : len(v) + len(t)],
            direction=angle[len(v) : len(v) + len(t)],
        )
    if key == "highToGame":
        err = np.zeros(len(f))
        np.maximum.at(err, idx, d)
        np.save(cache / "peaks.npy", err)
    masks = regions(P) if not region else {}
    masks["all"] = np.ones(len(P), bool)
    result = {}
    for k, i in masks.items():
        result[k] = dict(
            count=int(i.sum()),
            mm=stats(d[i]),
            degrees=stats(angle[i]),
            worstMmXYZ=P[i][d[i].argmax()],
            worstNormalXYZ=P[i][angle[i].argmax()],
        )
    print(key, result["all"], flush=True)
    return result


def topology(v, t):
    e = edges(t)
    a, b, c = v[t.T]
    A = areas(v, t)
    volume = dot(a, A).sum() / 6
    assert volume > 0 and norm(A).min() > 1e-6 and np.isfinite(v).all()
    assert len(v) - len(e) + len(t) == 2 and len(np.unique(v, axis=0)) == len(v)
    assert igl.is_edge_manifold(t)[0] and igl.is_vertex_manifold(t).all()
    assert igl.facet_components(t)[0] == 1
    directed = np.vstack((t[:, :2], t[:, 1:], t[:, [2, 0]]))
    assert np.array_equal(
        np.sort(directed[:, 0].astype("int64") * len(v) + directed[:, 1]),
        np.sort(directed[:, 1].astype("int64") * len(v) + directed[:, 0]),
    )
    assert len(remesh_self_intersections(v, t, True)[2]) == 0
    tree = Tree(v, t)
    eyes = {}
    for side in "LR":
        eye, faces = load("Globe." + side)
        assert not len(intersect_other(v, t, eye, faces, True)[0])
        clearance = tree.query(eye)[0].min()
        assert clearance > 0.12
        eyes[side] = clearance
    return dict(
        volumeMm3=volume,
        components=1,
        euler=2,
        intersectionPairs=0,
        minAreaMm2=norm(A).min() / 2,
        minEyeVertexGapMm=eyes,
    )


def options():
    V, T = load("Head")
    result = {}
    # Shared sample set on every alternative. Do not penalize the open A0.5
    # patch for the missing skull: its figures are for the nasal window only.
    for name in ["Nose_Game", "lean", "base", "fine", "final"]:
        v, t = load(name)
        tr = Tree(v, t)
        d = tr.query(V)[0]
        e = edges(t)
        L = norm(v[e[:, 1]] - v[e[:, 0]])
        data = metrics(v, t)
        data["zones"] = {}
        m = regions(v[e].mean(1))
        for k, r in regions(V).items():
            if name == "Nose_Game" and k != "nose":
                continue
            data["zones"][k] = dict(mm=stats(d[r]), edges=int(m[k].sum()), edgeMm=stats(L[m[k]]))
        if name != "Nose_Game":
            data["all"] = stats(d)
        print(name, data["zones"]["nose"], flush=True)
        result[name] = data
    report("density", result)


if __name__ == "__main__":
    options()
    result = topology(*load("final"))
    for src, dst, key, reg in [
        ("final", "Head", "gameToHigh", None),
        ("Head", "final", "highToGame", None),
        ("Nose", "final", "A02ToGame", "nose"),
        ("final", "Nose", "gameToA02", "nose"),
    ]:
        result[key] = compare(src, dst, key, reg)
    for way in ("gameToHigh", "highToGame"):
        for k, r in result[way].items():
            if k.startswith(("nose", "wing", "fold", "join", "cheek")):
                assert r["mm"]["p95"] < 0.015 and r["mm"]["maximum"] < 0.03, (k, r)
            assert r["mm"]["maximum"] < 0.16, (k, r)
    report("geometry", result)
