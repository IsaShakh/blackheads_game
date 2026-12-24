"""Evaluate corresponding UV seam texels and side light at successive mip levels."""

import cv2
import numpy as np
from common import root, cache, report, unit, dot
from draw import View, sheet


def fetch(im, u):
    shape = u.shape[:-1]
    flat = u.reshape(-1, 2).astype("f")
    a = np.pad(flat, ((0, -len(flat) % 64), (0, 0)), mode="edge").reshape(64, -1, 2)
    sample = cv2.remap(
        im,
        a[:, :, 0] * im.shape[1] - 0.5,
        (1 - a[:, :, 1]) * im.shape[0] - 0.5,
        cv2.INTER_LINEAR,
        borderMode=cv2.BORDER_REPLICATE,
    )
    return sample.reshape(-1, 3)[: len(flat)].reshape(*shape, 3).astype(float) / 255


def run():
    m = np.load(cache / "mesh.npz")
    t, v, uv, n, tan = [m[key] for key in ("t", "v", "uv", "n", "tangent")]
    paired = np.unique(np.column_stack([t.ravel(), uv.reshape(-1, 2)]), axis=0, return_index=True)[1]
    a, b = paired[:-1], paired[1:]
    same = t.ravel()[a] == t.ravel()[b]
    a, b = a[same], b[same]
    assert len(a) == 1809
    f = uv.reshape(-1, 2)
    x, y = f[a], f[b]
    color = cv2.imread(str(root / "maps/Albedo.png"))[:, :, ::-1].copy()
    normal = cv2.imread(str(root / "maps/Normal.png"))[:, :, ::-1].copy()

    def world(index):
        N = n.reshape(-1, 3)[index]
        T = tan.reshape(-1, 3)[index]
        w = fetch(normal, f[index]) * 2 - 1
        return unit(w[:, 0:1] * T + w[:, 1:2] * np.cross(N, T) + w[:, 2:] * N)

    valid = cv2.imread(str(root / "source/Albedo.png"), -1)[:, :, 3].copy() > 0
    before = color.copy()
    before[cv2.dilate(valid.astype("uint8"), np.ones((33, 33), "uint8")) == 0] = 0
    compare = []
    views = []
    data = {}
    for mip in range(7):
        a1, b1 = fetch(color, x), fetch(color, y)
        d = np.max(abs(a1 - b1), 1)
        angle = np.degrees(np.arccos(np.clip(dot(world(a), world(b)), -1, 1)))
        data[mip] = dict(
            percentiles=[50, 95, 100],
            maxChannelDelta=np.percentile(d, [50, 95, 100]),
            normalAngle=np.percentile(angle, [50, 95, 100]),
            black=int((np.minimum(a1[:, 0], b1[:, 0]) < 0.04).sum()),
        )
        if mip in (0, 3, 5):
            for center, axis, span in [
                ([0, -10, -4], [0, -1, -1.3], 39),
                ([32, 4, 30], [0.4, -1, 0], 39),
                ([0, 66, 8], [1, 0, 0], 204),
            ]:
                q = View(v, t, center, axis, span, (550, 485))
                u = q.sample(uv, True)
                N = unit(q.sample(n, True))
                T = q.sample(tan, True)
                T = unit(T - dot(T, N)[:, None] * N)
                w = fetch(normal, u) * 2 - 1
                W = unit(w[:, 0:1] * T + w[:, 1:2] * np.cross(N, T) + w[:, 2:] * N)
                light = unit(np.array([0.92, 0.1, 0.38]))
                shading = 0.36 + 0.92 * np.maximum(0, (W @ q.basis) @ light)
                rgb = fetch(color, u) * shading[:, None]
                views.append(("Mip " + str(mip), q.image(255 * rgb)))
                if span == 204 and mip == 5:
                    compare = [
                        ("Расширение 16 px", q.image(255 * fetch(before, u) * shading[:, None])),
                        ("Заполнен весь зазор", views[-1][1]),
                    ]
        before = cv2.resize(before, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA)
        color = cv2.resize(color, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA)
        normal = cv2.resize(normal, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA)
    sheet(
        "padding",
        "Профиль   /   принудительный mip 5",
        "Альбедо у виска и уха до и после заполнения пустот между островами",
        compare,
        2,
        550,
        485,
    )
    report("seams", data)
    sheet(
        "seams",
        "Боковой свет   /   границы UV0",
        "Альбедо и касательные нормали   ·   уровни 0, 3 и 5 принудительно на всём кадре   ·   без глаз и волос",
        views,
        3,
        550,
        485,
    )


if __name__ == "__main__":
    run()
