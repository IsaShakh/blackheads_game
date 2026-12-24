"""Cross-check relief coverage over all eligible triangles and the two new cheek poses."""

import cv2
import numpy as np
from common import root, cache, report, art


def luma(im):
    x = cv2.cvtColor(im.astype("f"), cv2.COLOR_BGR2GRAY)
    return x, x - cv2.GaussianBlur(x, (0, 0), 3)


def contrast(folder, names, crop=None):
    raw = [cv2.imread(str(folder / (name + ".png"))) for name in names]
    pairs = [luma(im[crop] if crop else im) for im in raw]
    ref, hp = pairs[0]
    return {
        name: dict(
            meanError=float(abs(y - ref).mean()),
            contrastRatio=float(h.std() / hp.std()),
            correlation=np.corrcoef(hp.ravel(), h.ravel())[0, 1],
        )
        for name, (y, h) in zip(names, pairs)
    }


def sample(texture, uv):
    xy = uv.astype("f") * [texture.shape[1], -texture.shape[0]] + [-0.5, texture.shape[0] - 0.5]
    return cv2.remap(
        texture, xy.reshape(-1, 1, 2).astype("f"), None, cv2.INTER_CUBIC, borderMode=cv2.BORDER_REPLICATE
    ).ravel().astype(float) * (0.8 / 65535)


def weights(uv, k):
    return np.clip(np.minimum(uv, 1 - uv).min(-1) * k, 0, 1)


def run():
    uv = np.load(cache / "mesh.npz")["uv"].astype(float)
    owner = np.fromfile(root / "export/Eligibility.bytes", dtype="uint8")[: len(uv)]
    original = cv2.imread(str(root / "maps/Macro.png"), -1)
    extension = cv2.imread(str(root / "maps/Edges.png"), -1)
    stats = {}
    for side, k, origin, col in [("R", 3, 0.06, 0), ("L", 2, 0.62, 1)]:
        group = uv[owner == k]
        a = (group - [0.1, 0.28]) / [0.56, 0.28]
        b = (group - [origin, 0.28]) / [0.07, 0.28]
        wa, wb = weights(a, 24), weights(b, 16)
        # In this V band both full-weight windows share a contiguous U interval.
        # Its convexity guarantees containment of the entire triangle.
        assert np.all((b[:, :, 1] >= 1 / 16) & (b[:, :, 1] <= 1 - 1 / 16))
        assert max(origin + 0.07 / 16, 0.10 + 0.56 / 24) <= min(origin + 0.07 - 0.07 / 16, 0.66 - 0.56 / 24)
        covered = np.maximum(wa, wb).min(1) == 1
        assert covered.all()
        use = (wa > 0) & (wa < 1)
        p = sample(original, a[use])
        q = sample(extension, b[use] * [0.5, 1] + [0.5 * col, 0])
        delta = abs(p - q)
        assert np.percentile(delta, 95) < 0.0005
        photos = contrast(art / "edge", [prefix + side for prefix in ["source", "before", "game"]])
        assert 0.90 < photos["game" + side]["contrastRatio"] < 1.10
        stats[side] = dict(
            triangles=len(group),
            beforePartialOrMissing=int((wa.min(1) < 1).sum()),
            fullyCovered=int(covered.sum()),
            overlapCorners=len(p),
            correlation=np.corrcoef(p, q)[0, 1],
            p95HeightDifferenceMm=np.percentile(delta, 95),
            poses=photos,
        )
    nose = uv[owner == 1]
    assert np.min(weights((nose - [0.1, 0.28]) / [0.56, 0.28], 24)) == 1
    stats["noseTriangles"] = len(nose)
    for name in ["forehead", "chin"]:
        a, b = [
            cv2.imread(str(folder / (name + ".png")))[240:660, 240:660]
            for folder in (root.parent / "skin/views", root / "views")
        ]
        stats[name + "Central420Ratio"] = float(luma(b)[1].std() / luma(a)[1].std())
    report("coverage", stats)
    print(stats)


if __name__ == "__main__":
    run()
