"""Game eligibility is a conservative test on triangles. UV samples are secondary."""

import sys
import hashlib
import json
from numba import njit
import igl.embree as em
from common import np, cache, report, root, unit, norm, load, Tree, zones

sys.path.insert(0, str(root.parents[1]))
from sculpt import anatomy


@njit(cache=True)
def raster(uv, size):
    dst = np.full((size, size), -1, np.int32)
    for k in range(len(uv)):
        p = uv[k] * size - 0.5
        a, b = p[0]
        u, v = p[1] - p[0]
        x, y = p[2] - p[0]
        det = u * y - v * x
        assert det > 0
        for row in range(int(np.ceil(p[:, 1].min())), int(p[:, 1].max()) + 1):
            for col in range(int(np.ceil(p[:, 0].min())), int(p[:, 0].max()) + 1):
                f = ((col - a) * y - (row - b) * x) / det
                g = ((row - b) * u - (col - a) * v) / det
                if min(f, g, 1.0 - f - g) >= 0:
                    dst[size - 1 - row, col] = k
    return dst


def sha(*arrays):
    s = hashlib.sha256()
    for a in arrays:
        s.update(a.tobytes())
    return s.hexdigest()


def samples():
    yield "Bridge", 0, 17, 0
    yield "Tip", 0, 1, 0
    for side, sign, k in [("L", 1, 1), ("R", -1, 2)]:
        for label, x, z in [
            ("Wing", 12, 0),
            ("Before", 14.7, -2),
            ("Fold", 17, -2),
            ("After", 19.7, -2),
            ("Join", 22, 3),
            ("Mid", 27, 5),
            ("Cheek", 34, 6),
            ("Side", 54, 6),
            ("Malar", 43, 11),
        ]:
            yield label + side, sign * x, z, 0 if x <= 18 else k
    for side, sign, k in [("L", 1, 1), ("R", -1, 2)]:
        yield "PassIn" + side, sign * 14, 8, 0
        yield "PassOut" + side, sign * 22, 8, k


def record(m, tri, weights):
    p = weights @ m["v"][m["t"][tri]]
    n = unit(weights @ m["n"][tri])
    u = weights @ m["uv"][tri]
    return dict(
        triangle=int(tri),
        weights=dict(zip("xyz", weights.tolist())),
        position=dict(zip("xyz", (p[[0, 2, 1]] * 0.001).tolist())),
        normal=dict(zip("xyz", n[[0, 2, 1]].tolist())),
        uv=dict(zip("xy", u.tolist())),
    )


def shoot(obj, x, z):
    tri, d, b, c = obj.intersectRay_first(np.float32([x, -65, z]), np.float32([0, 1, 0]))
    assert tri >= 0 and d > 0
    return tri, np.array([1 - b - c, b, c])


def main():
    m = dict(np.load(cache / "mesh.npz"))
    v, t, uv = m["v"], m["t"], m["uv"]
    scene = em.EmbreeIntersector()
    scene.init(v, t)
    p = v[t].mean(1)
    n = unit(m["n"].mean(1))
    extent = norm(v[t] - p[:, None]).max(1)
    x, y, z = p.T
    u = abs(x)
    nose = (u <= 18) & (z >= -9) & (z < 28 - 0.025 * u * u) & (u < 19 - np.maximum(0, z - 6) * 0.52)
    # Round off towards the malar ridge and lower cheek, leaving a broad
    # connected path below the lid rather than cutting a rectangle.
    pads = (((u - 36) / 24.5) ** 4 + ((z + 0.5 - 0.14 * (u - 36)) / 23) ** 4 < 1) & (
        u > 13 + 0.92 * np.maximum(0, -z - 6)
    )
    front = (y < 34) & (n[:, 1] < -0.015)
    visible = np.zeros(len(t), bool)
    for i in np.where(front & (nose | pads))[0]:
        visible[i] = shoot(scene, x[i], z[i])[0] == i
    candidate = visible & front & (nose | pads)
    lumen = anatomy(x, -y, z, True)[0] > 0.001
    # Guard the entire loop radius plus wire against mucosa and out-of-scope
    # surfaces. Distance to a set is 1-Lipschitz over each triangle.
    V, T = load("Head")
    margin = np.load(cache / "Head.npz")["Margin"]
    forbidden = (margin[:, :3].max(1) > 0.001)[T].any(1)
    dist = Tree(V, T[forbidden]).query(p)[0]
    dist = np.minimum(dist, Tree(v, t[~candidate | lumen]).query(p)[0])
    clearance = dist - extent
    safe = candidate & (clearance >= 2.32)
    owner = np.where(nose | (u <= 18), 1, np.where(x > 0, 2, 3))
    mask = np.where(safe, owner, 0).astype("uint8")
    assert set(mask) == set(range(4)) and not (safe & lumen).any()
    tags = np.select([lumen, ~candidate, ~safe], [3, 1, 2], 0).astype("uint8")
    out = root / "export"
    out.mkdir(exist_ok=True)
    data = dict(
        meshVersion=sha(v, t, uv, m["n"]),
        masksVersion=sha(mask, tags, uv),
        units="m",
        axes="Unity local XYZ",
        sourceOrder="Blender",
        anchors=[],
    )
    for j, (label, x0, z0, k) in enumerate(samples()):
        i, w = shoot(scene, x0, z0)
        anchor = record(m, i, w)
        assert not mask[i] or mask[i] == k + 1
        if label.startswith("Pass"):
            assert mask[i] == k + 1
        data["anchors"].append(dict(id=j + 1, name=label, zone=zones[k], available=bool(mask[i]), **anchor))
        print(label, i, mask[i], clearance[i], flush=True)
    data["controlPointsVersion"] = hashlib.sha256(
        json.dumps(data["anchors"], sort_keys=True).encode()
    ).hexdigest()
    (out / "Anchors.json").write_text(json.dumps(data, indent=2) + "\n", newline="\n")
    (out / "Eligibility.bytes").write_bytes(mask.tobytes() + tags.tobytes())
    index = raster(uv.astype(float), 4096)
    np.savez(cache / "mask.npz", mask=mask, tags=tags, clearance=clearance, index=index, lumen=lumen)
    report(
        "masks",
        dict(
            triangles=len(t),
            allowed=dict(zip(zones, np.bincount(mask)[1:])),
            minClearanceMm=clearance[safe].min(),
            lining=int(lumen.sum()),
            forbidden=int(forbidden.sum()),
            excludedTargets=int((safe & lumen).sum()),
        ),
    )


if __name__ == "__main__":
    main()
