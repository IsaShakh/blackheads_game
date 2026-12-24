"""Shared units: Blender local millimetres. All meshes are indexed triangles."""

from pathlib import Path
import numpy as np
import json
import igl

root = Path(__file__).resolve().parent
cache = root / "cache"
reports = root / "reports"
art = root / "review"
art.mkdir(exist_ok=True)
zones = ("nose", "left-cheek", "right-cheek")


def report(name, data):
    (reports / (name + ".json")).write_text(
        json.dumps(data, ensure_ascii=False, indent=2, allow_nan=False, default=lambda x: x.tolist()) + "\n",
        encoding="utf8",
    )


def load(name):
    with np.load(cache / (name + ".npz")) as a:
        return a["v"].astype(float), a["t"].astype(np.int32)


def dot(a, b):
    return np.einsum("...i,...i->...", a, b)


def norm(a):
    return np.sqrt(dot(a, a))


def unit(a):
    return a / np.maximum(norm(a)[..., None], 1e-20)


def smooth(x, a, b):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def areas(v, t):
    a, b, c = v[t.T]
    return np.cross(b - a, c - a)


def normals(v, t):
    return igl.per_vertex_normals(v, t.astype(np.int64))


def edges(t):
    return np.vstack([np.column_stack([a[a < b], b[a < b]]) for a, b in zip(t.T, t[:, [1, 2, 0]].T)])


def metrics(v, t):
    e = edges(t)
    lengths = norm(v[e[:, 1]] - v[e[:, 0]])
    a, b, c = v[t.T]
    L = np.stack([norm(a - b), norm(b - c), norm(c - a)], axis=1)
    area = norm(np.cross(b - a, c - a))
    q = 2 * np.sqrt(3) * area / dot(L, L)
    angles = np.rad2deg(np.arcsin(np.clip(area * L.min(1) / L.prod(1), 0, 1)))
    return dict(
        vertices=len(v),
        triangles=len(t),
        edge_mm=np.percentile(lengths, [0, 5, 50, 95, 100]),
        quality=np.percentile(q, [0, 1, 50]),
        minAngleDeg=np.percentile(angles, [0, 1, 50]),
        MiB=(48 * len(v) + (2 if len(v) < 65536 else 4) * t.size) / 2**20,
    )


def regions(p):
    x, y, z = p.T
    u = abs(x)
    front = y < 47
    nasal = (y < 6) & (z >= -11) & (z <= 28) & (u <= 18 - 10 * np.clip((z - 6) / 17, 0, 1))
    out = {
        "nose": nasal,
        "forehead": front & (z > 49) & (z < 103) & (u < 56),
        "chin": front & (z < -43) & (z > -70) & (u < 30),
        "lids": front & (abs(u - 29) < 19) & (abs(z - 35) < 11),
        "lips": front & (u < 25) & (abs(z + 30) < 12),
        "ears": (u > 62) & (abs(y - 93) < 25) & (abs(z - 14) < 36),
    }
    for s, k in [(1, "L"), (-1, "R")]:
        band = front & (x * s > 0)
        out["wing" + k] = band & (u > 7) & (u < 16) & (abs(z + 1) < 7) & (y < 0)
        out["fold" + k] = band & (u >= 15) & (u < 19) & (abs(z + 2) < 7) & (y < 6)
        out["join" + k] = band & (u >= 19) & (u < 26) & (abs(z) < 12)
        out["cheek" + k] = band & (u >= 26) & (u < 59) & (abs(z) < 21)
    out["other"] = ~np.logical_or.reduce(list(out.values()))
    return out


class Tree:
    def __init__(self, v, t):
        self.v, self.t = np.ascontiguousarray(v, float), np.ascontiguousarray(t, np.int64)
        self.tree = igl.AABB()
        self.tree.init(self.v, self.t)

    def query(self, p):
        d, i, q = self.tree.squared_distance(self.v, self.t, np.ascontiguousarray(p, float))
        return np.sqrt(d), i, q


def bary(v, t, q):
    a, b, c = v[t.T]
    e, f, p = b - a, c - a, q - a
    l, m, r = dot(e, e), dot(e, f), dot(f, f)
    u, w = dot(e, p), dot(f, p)
    det = l * r - m * m
    x, y = (r * u - m * w) / det, (l * w - m * u) / det
    weights = np.maximum(0, np.stack([1 - x - y, x, y], axis=-1))
    return weights / weights.sum(1, keepdims=True)


def interp(a, w):
    return np.einsum("nij,ni->nj", a, w)
