"""Identical views, rim tests and fixed field probes for each density candidate."""

import igl.embree as em
import cv2
from common import np, load, unit, norm, normals, report
from contact import press, samples, shoot
from draw import View, sheet


def outline(key):
    v, t = load(key)
    images = []
    for a in (0, 45, 90, -45, -90):
        h = np.radians(a)
        q = View(v, t, [0, 69, 12], [np.sin(h), -np.cos(h), 0], 211, (1550, 1920))
        images.append(q.inside.astype("uint8"))
    return images


def check(key, source):
    stats = {}
    for a, b, angle in zip(source, outline(key), (0, 45, 90, -45, -90)):
        edges = [cv2.morphologyEx(x, cv2.MORPH_GRADIENT, np.ones((3, 3), "uint8")) for x in (a, b)]
        drift = max(
            cv2.distanceTransform(1 - s, cv2.DIST_L2, 5)[r > 0].max() for r, s in (edges, edges[::-1])
        )
        stats[angle] = dict(changed=int((a != b).sum()), maxPx=drift)
    v, t = load(key)
    n = normals(v, t)
    scene = em.EmbreeIntersector()
    scene.init(v.astype("f"), t)
    probes = {}
    pictures = []
    for label, x, z, _ in samples():
        i, w = shoot(scene, x, z)
        p = w @ v[t[i]]
        axis = unit(w @ n[t[i]])
        faces = t[np.any(norm(v - p)[t] < 4.25, axis=1)]
        ids, u = np.unique(faces, return_inverse=True)
        tri = u.reshape(-1, 3)
        f = v[ids]
        g = n[ids]
        values = press(f, g, p, axis)
        dent = f - values[:, None] * g
        sample = press(f[tri].mean(1), unit(g[tri].mean(1)), p, axis)
        ok = ((g @ axis)[tri].min(1) > 0.7) & (sample > 0.01)
        error = np.abs(values[tri].mean(1) - sample)
        probes[label] = dict(peakMm=values.max(), p95SmoothErrorMm=np.percentile(error[ok], 95))
        if label in ("WingL", "CheekL"):
            q = View(dent, tri, p, axis, 8.2, (450, 450))
            gray = q.gray(normals(dent, tri))
            pictures.extend([(key + "   /   " + label, q.image(gray)), ("Рёбра", q.image(q.wire(gray)))])
    return dict(silhouette=stats, unrefined=probes), pictures


if __name__ == "__main__":
    source = outline("Head")
    results = {}
    items = []
    for key in ("lean", "base", "fine", "final"):
        results[key], pictures = check(key, source)
        items.extend(pictures)
        print(key, results[key]["silhouette"], flush=True)
    sheet(
        "base-pressure",
        "Давление без уточнения вокруг цели",
        "Одинаковая формула 0,32 мм   ·   крыло и щека   ·   базовые сетки до ContactSurface",
        items,
        4,
        430,
        430,
    )
    report("variants", results)
