"""Offline test for a hard pressure edge on the rest surface, not a target layout."""

import numpy as np
from scipy.spatial import cKDTree
from common import report, norm, unit, dot
from draw import View, sheet
from contact import mask, m, v, t, n, fit, shoot, scene, higher_probes
from layout import samples

# The dot threshold can cut through a long edge even when every ray of the
# 2.12 mm rim is valid. Check a neighbourhood of the actual contact point.
triangles = v[t]
centres = triangles.mean(1)
radii = norm(triangles - centres[:, None]).max(1)
index = cKDTree(centres)
largest = radii.max()
normals = n[t]


def risk(p, axis):
    """Bound pressure at the angular gate on a triangle in the contact footprint.

    Interpolated unit normals lie in the cone of their corners. A positive
    lower bound on the length of the interpolant is given by its projection
    on the mean normal. Test a containing ball around each triangle and
    bound the bell by its closest possible distance to the ring.
    """
    group = np.asarray(index.query_ball_point(p, 4 + largest))
    d = centres[group] - p
    a = norm(d)
    R = radii[group]
    local = a < 4 + R
    group, d, R = group[local], d[local], R[local]
    N = normals[group]
    along = N @ axis
    floor = (N * unit(N.mean(1))[:, None]).sum(2).min(1)
    crossing = (along.min(1) < 0.7) & (along.max(1) >= 0.7 * floor)
    if not crossing.any():
        return 0.0
    delta = d[crossing]
    r = norm(delta - dot(delta, axis)[:, None] * axis)
    return float(0.32 * np.exp(-((np.maximum(0, abs(r - 2.12) - R[crossing]) / 0.91) ** 2)).max())


def run():
    poses = {}
    for name, x, z, _ in list(samples()) + list(higher_probes()):
        i, w = shoot(scene, x, z)
        p = w @ triangles[i]
        axis = unit(w @ m["n"][i])
        bound = risk(p, axis)
        fitted = fit(p, axis) >= 0.7
        poses[name] = dict(
            allowed=bool(mask[i]),
            fit=fitted,
            pressureBoundMm=bound,
            passesAngularScreen=bool(mask[i] and fitted and bound < 0.02),
        )
        if "High" in name:
            assert poses[name]["passesAngularScreen"]
        print(name, round(bound, 5), poses[name]["passesAngularScreen"], flush=True)
    tested = np.flatnonzero(mask)
    values = np.zeros(len(t))
    for j in tested:
        values[j] = risk(centres[j], unit(normals[j].mean(0)))
    assert np.isfinite(values).all()
    result = {}
    for i, zone in enumerate(("nose", "left-cheek", "right-cheek"), 1):
        ids = mask == i
        result[zone] = dict(tested=int(ids.sum()), review=int((values[ids] >= 0.02).sum()))
    report("seating", dict(poses=poses, centroids=result, screenMm=0.02))
    items = []
    for axis in ([0, -1, 0], [0, -1, -0.8]):
        q = View(v, t, [0, -11, 0], axis, 55, (910, 555))
        gray = q.gray(m["n"])
        visible = mask[q.idx] > 0
        needs = values[q.idx] >= 0.02
        rgb = np.where(
            visible[:, None], np.where(needs[:, None], [255, 151, 73], [83, 202, 177]), [94, 106, 119]
        )
        items.append(("Анфас" if axis[2] == 0 else "Снизу", q.image(0.6 * rgb + 0.4 * gray)))
    sheet(
        "seating",
        "Угловая отсечка обода   /   центры разрешённых граней",
        "Оранжевый — нужна проверка перепада от 0,02 мм   ·   зелёный — ниже порога   ·   серый — нет допуска   ·   посадку Fit проверять отдельно",
        items,
        2,
        910,
        555,
    )


if __name__ == "__main__":
    run()
