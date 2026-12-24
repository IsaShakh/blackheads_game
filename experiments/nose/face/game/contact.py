"""LoopRim.Fit and Contact.hlsl diagnostics in Blender mm. No session state is created."""

import igl.embree as em
from common import np, cache, report, areas, unit, dot, norm, smooth, normals
from layout import samples, shoot
from draw import View, sheet
from math import sqrt

m = dict(np.load(cache / "mesh.npz"))
v, t = m["v"].astype(float), m["t"]
n = np.empty_like(v)
n[t] = m["n"]
scene = em.EmbreeIntersector()
scene.init(v.astype("f"), t)
mask = np.load(cache / "mask.npz")["mask"]


def fit(p, axis):
    right = unit(np.cross([0, 0, 1.0], axis))
    down = np.cross(right, axis)
    handle = unit(down + right * 0.46)
    across = np.cross(handle, axis)
    angle = np.arange(96) * np.pi / 48
    origins = p + 3 * axis + 2.12 * (np.cos(angle[:, None]) * handle + np.sin(angle[:, None]) * across)
    hits = [scene.intersectRay_first(o, (-axis).astype("f"), 0.0, 6.0) for o in origins.astype("f")]
    tri, d, b, c = np.array(hits).T
    if tri.min() < 0:
        return -1.0
    ns = m["n"][tri.astype(int)]
    return float((unit(np.einsum("ijk,ij->ik", ns, np.stack([1 - b - c, b, c], 1))) @ axis).min())


def patch(p):
    cells = t[(norm(v[t] - p).min(1) < 5.4)]
    ids, tri = np.unique(cells, return_inverse=True)
    return v[ids], n[ids], tri.reshape(-1, 3).astype("i")


def refine(V, N, T, p, dense):
    # Same longest-edge recursion and falloff as ContactSurface.Create for one isolated target.
    positions = list(V)
    dirs = list(N)
    midpoint = {}
    result = []

    def measure(a, b):
        x, y, z = positions[a] - positions[b]
        u, w, h = (positions[a] + positions[b]) * 0.5 - p
        d = sqrt(u * u + w * w + h * h)
        if d > 4 and not dense:
            return 0.0
        limit = (
            max(0.115, 0.115 + (min(d, 2.0) - 0.42) * 0.55)
            if dense
            else 0.026
            if d < 0.72
            else 0.065
            if d < 1.2
            else 0.18
        )
        L = x * x + y * y + z * z
        return L if L > limit * limit else 0.0

    def split(a, b, c, depth):
        assert depth <= 24
        x, y, z = measure(a, b), measure(b, c), measure(c, a)
        if not (x or y or z):
            result.append((a, b, c))
            return
        if y > x and y >= z:
            a, b, c = b, c, a
        elif z > x and z > y:
            a, b, c = c, a, b
        key = min(a, b), max(a, b)
        if key not in midpoint:
            midpoint[key] = len(positions)
            positions.append((positions[a] + positions[b]) * 0.5)
            dirs.append(unit(dirs[a] + dirs[b]))
        mid = midpoint[key]
        split(a, mid, c, depth + 1)
        split(mid, b, c, depth + 1)

    for a, b, c in T:
        split(int(a), int(b), int(c), 0)
    return np.array(positions), np.array(dirs), np.array(result, "i")


def press(V, N, p, axis):
    d = V - p
    r = norm(d - dot(d, axis)[:, None] * axis)
    h = 0.32 * np.exp(-(((r - 2.12) / 0.91) ** 2)) * smooth(r, 0.85, 1.50) * (1 - smooth(r, 3.35, 4))
    return np.where((norm(d) < 4) & (dot(N, axis) >= 0.7), h, 0.0)


def opening(V, N, p, axis, phase, dense):
    # Tip dimensions and a deterministic orientation. Analytical wall and narrow raised shoulder.
    right = unit(np.cross([0, 0, 1.0], axis))
    up = np.cross(axis, right)
    d = V - p
    a, b = d @ right, (d @ up) / 0.91
    radius = 0.45
    dist = np.hypot(a, b) / (1 + 0.038 * np.sin(3 * np.arctan2(b, a) + 2 * 2.3))
    profile = dist / (radius * 0.965)
    amount = smooth(phase, 0.36, 0.68)
    rec = smooth(phase, 0.85, 1.0)
    r = profile / (1 - 0.52 * rec)
    wall = np.zeros(len(r))
    knots = [
        (0, 1, 0),
        (0.32, 0.922, -0.52),
        (0.665, 0.675, -0.76),
        (0.76, 0.60, -1.03),
        (0.837, 0.48, -2.36),
        (0.935, 0.145, -3.35),
        (0.983, 0.022, -1.85),
        (1, 0, 0),
    ]
    for (lo, l, dl), (hi, h, dh) in zip(knots, knots[1:]):
        idx = (r >= lo) & (r < hi)
        s = (r[idx] - lo) / (hi - lo)
        c = (h - l) / (hi - lo)
        wall[idx] = l + (hi - lo) * s * (dl + s * (3 * c - 2 * dl - dh + s * (dl + dh - 2 * c)))
    wall *= 1.95 * 0.955 * amount * (1 - rec) ** 2
    lip = (0.018 + 0.022 * amount) * (1 - 0.82 * rec) * np.exp(-(((r - 1.11) / 0.24) ** 2))
    hollow = 0.33 * radius * np.exp(-((dist / (0.34 + 0.8 * radius)) ** 2)) * amount * (1 - 0.76 * rec)
    if dense:
        lip *= 0.64
        hollow *= 1 - smooth(r, 0.97, 1.42)
        wall += 0.045 * rec * np.exp(-((r / 1.18) ** 2))
    height = wall + (hollow - lip) * (1 - smooth(phase, 0.765, 0.831667))
    return np.where((norm(d) <= 1.5) & (N @ axis >= 0.7), height, 0.0)


def trial(name, x, z):
    tri, w = shoot(scene, x, z)
    p = w @ v[t[tri]]
    axis = unit(w @ m["n"][tri])
    base = patch(p)
    q = fit(p, axis)
    result = dict(position=p, ringMinDot=q, fit=q >= 0.7, zone=int(mask[tri]))
    if name.startswith("Pass"):
        assert q >= 0.7 and mask[tri] > 0
    images = []
    for mode in ("base", "dense", "control"):
        V, N, T = base if mode == "base" else refine(*base, p, mode == "dense")
        A = areas(V, T)
        h = press(V, N, p, axis)
        dent = V - h[:, None] * N
        err = abs(h[T].mean(1) - press(V[T].mean(1), unit(N[T].mean(1)), p, axis))
        band = err[h[T].max(1) > 0.01]
        moved = areas(dent, T)
        # Negative dot vs the rest face flags steep walls as well. A true
        # inversion for the cavity is measured in the plane normal to its axis.
        quality = dot(A, moved) / dot(A, A)
        side = dot(N, axis) < 0.7
        assert h[side].sum() == 0
        # Compare interpolation at the ring against the envelope defined in PressureAt.
        # Keep the hard 0.7 cut separate from the smooth part of the estimator.
        inside = (~side[T]).all(1) & (norm(V[T] - p).max(1) < 4) & (h[T].max(1) > 0.01)
        abrupt = side[T].any(1) & (~side[T]).any(1)
        slope = h[T].max(1) - h[T].min(1)
        data = dict(
            vertices=len(V),
            maxDepthMm=h.max(),
            sagMm=np.percentile(band, [50, 95, 100]),
            minProjectedAreaRatio=quality.min(),
            flipped=int((quality <= 0).sum()),
            smoothMaxMm=err[inside].max(),
            gateStepMm=slope[abrupt].max(initial=0),
        )
        if q >= 0.7:
            assert quality.min() > 0 and h.max() > 0.30
        if mode != "base":
            center = norm(V[T].mean(1) - p) < 1.1
            base_area = A[center] @ axis
            ratios = []
            for phase in (0.32, 0.55, 0.74, 0.85, 0.925, 1.0):
                rise = opening(V, N, p, axis, phase, mode == "dense")
                at = dent - rise[:, None] * axis
                ratios.append((areas(at, T[center]) @ axis / base_area).min())
                if phase == 0.74:
                    data["wallMm"] = rise.max()
                    if mode == "control" and name in ("Tip", "CheekL"):
                        oblique = unit(axis + 0.85 * unit(np.cross([0, 0, 1.0], axis)))
                        snap = View(at, T, p, oblique, 2.4, (660, 620))
                        gray = snap.gray(normals(at, T))
                        sheet(
                            "wall" + name,
                            "Край поры   /   " + name,
                            "Проверка формы на локальной копии   ·   фаза 0,74   ·   положение пробки не моделируется",
                            [
                                ("Стенка и валик", snap.image(gray)),
                                ("Уточнение до 0,026 мм", snap.image(snap.wire(gray))),
                            ],
                            2,
                            660,
                            620,
                        )
            data["minWallAreaRatio"] = min(ratios)
            if q >= 0.7:
                assert min(ratios) > 0
        result[mode] = data
        if mode == "control":
            view = View(dent, T, p, axis, 8.2, (395, 395))
            gray = view.gray(normals(dent, T))
            images = [
                (name + "  /  " + ("Fit" if q >= 0.7 else "отказ Fit"), view.image(gray)),
                ("Контрольная сетка", view.image(view.wire(gray, 0.31))),
            ]
    # Visual stress test for a single candidate only. Do not equate Fit with
    # a smooth envelope where PressureAt rejects oblique surface normals.
    result["recommendedForContact"] = bool(
        result["fit"] and result["zone"] and max(result[k]["gateStepMm"] for k in ("dense", "control")) < 0.02
    )
    return result, images


def higher_probes():
    for side, sign in [("L", 1), ("R", -1)]:
        for label, x, z in [("WingHigh", 12, 3), ("BeforeHigh", 14.7, 2.2), ("AfterHigh", 19.7, 5)]:
            yield label + side, x * sign, z, 0


def main():
    data = {}
    panels = []
    tests = list(samples()) + [(k, 0, z, 0) for k, z in [("Brow", 71), ("Glabella", 43), ("Chin", -53)]]
    tests.extend(higher_probes())
    for name, x, z, _ in tests:
        r, images = trial(name, x, z)
        print(name, r["ringMinDot"], r["control"]["flipped"], r["control"]["sagMm"], flush=True)
        if "High" in name:
            assert r["recommendedForContact"], name
        data[name] = r
        panels.extend(images)
    for i in range(0, len(panels), 12):
        sheet(
            "press" + str(i // 12 + 1),
            "Вмятина под ободом   /   8,2 мм",
            "Давление 1   ·   0,32 мм   ·   контрольная копия до открытия поры   ·   отказ Fit показан только как стресс-тест",
            panels[i : i + 12],
            4,
            395,
            395,
        )
    traces = {}
    for side, sign, k in [("L", 1, 2), ("R", -1, 3)]:
        for z in (-2, 2, 4, 6, 8):
            seq = []
            for x in np.linspace(13, 25, 121):
                i, w = shoot(scene, x * sign, z)
                p = w @ v[t[i]]
                axis = unit(w @ m["n"][i])
                seq.append([x * sign, i, int(mask[i]), round(fit(p, axis), 5), *p, *axis])
            a = np.array(seq)
            if z in (2, 4, 6, 8):
                assert set(a[:, 2]) == {1, k}
            if z == 8:
                assert a[:, 3].min() >= 0.7
                reverse = [shoot(scene, sign * x, z)[0] for x in np.linspace(13, 25, 121)[::-1]]
                assert np.array_equal(reverse, a[::-1, 1])
            # Keep full-depth motion for each rest vertex, including both hard
            # cutoffs. Only compare adjacent placements that both pass the rim.
            region = (abs(v[:, 0] - 19 * sign) < 10.1) & (abs(v[:, 2] - z) < 4.1)
            depth = np.array([press(v[region], n[region], row[4:7], row[7:10]) for row in a])
            accepted = (a[:, 2] > 0) & (a[:, 3] >= 0.7)
            changes = abs(np.diff(depth, axis=0)) * (accepted[1:] & accepted[:-1])[:, None]
            j, i = np.unravel_index(np.argmax(changes), changes.shape)
            if z == 8:
                assert changes.max() < 0.06 and norm(np.diff(a[:, 4:7], axis=0)).max() < 0.12
            traces[side + str(z)] = dict(
                maxDepthChangeMm=changes.max(),
                worstPairX=a[j : j + 2, 0],
                vertexXYZ=v[region][i],
                columns="x, triangle, owner, minDot, xyz, normal",
                samples=seq,
                fit=int((a[:, 3] >= 0.7).sum()),
                stepMm=norm(np.diff(a[:, 4:7], axis=0)).max(),
            )
    # Duplicated UV vertices must move by the same amount at a seam.
    flat = t.ravel()
    ids = np.argsort(flat)
    a, b = ids[1:], ids[:-1]
    sel = (flat[a] == flat[b]) & (norm(m["uv"].reshape(-1, 2)[a] - m["uv"].reshape(-1, 2)[b]) > 1e-6)
    sd = norm(m["n"].reshape(-1, 3)[a[sel]] - m["n"].reshape(-1, 3)[b[sel]])
    assert sd.max() < 1e-6
    report(
        "deformation",
        dict(
            points=data,
            seamPairs=len(sd),
            seamNormalDifference=sd.max(),
            releaseSeconds=0.16,
            recovery=np.maximum(0, 1 - np.arange(5) * 0.04 / 0.16),
            traces=traces,
        ),
    )


if __name__ == "__main__":
    main()
