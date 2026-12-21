"""Blender background audit of the rigid, post-clearance part of the continuous take."""
import csv
import struct
from pathlib import Path
import bpy
import numpy as np
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
GAME = HERE.parents[2] / "Game"
DATA = GAME / "Logs/A23"
print("Blender", bpy.app.version_string)
with (GAME / "Assets/Blackheads/Face/Tissue/Sheet.bytes").open("rb") as f:
    _, count, faces, *_ = struct.unpack("<4siii2f", f.read(24))
    raw = np.fromfile(f, "<f4", count*14).reshape(-1, 14)
    fabric = np.fromfile(f, "<u2", faces*3).reshape(-1, 3)
working = raw[fabric, -1].min(axis=1) > 0


def read(f, n):
    return np.fromfile(f, "<f4", n*3).reshape(-1, 3).astype(float)*1000


def integer(f):
    return struct.unpack("<i", f.read(4))[0]


def mesh(f):
    v = read(f, integer(f))
    return v, np.fromfile(f, "<i4", integer(f)).reshape(-1, 3)


def tree(v, t):
    ix, flat = np.unique(t, return_inverse=True)
    return BVHTree.FromPolygons(v[ix].tolist(), flat.reshape(-1, 3).tolist(), all_triangles=True)


def gap(bvh, v):
    hits = [bvh.find_nearest(p) for p in v.tolist()]
    x, n, _, d = zip(*hits)
    return np.where(((v-np.array(x))*n).sum(axis=1) < 0, -np.array(d), d)


rows = list(csv.DictReader((DATA / "play.csv").open()))
prior = {}
errors = np.zeros(3, dtype=int)
with (DATA / "play.bin").open("rb") as f, (DATA / "geometry.csv").open("w", newline="") as out:
    w = csv.writer(out)
    w.writerow("frame id blend skinTail skinHead clothTail clothHead skinPairs fabricPairs waxPairs stepMm shapeErrorMm".split())
    skin = tree(*mesh(f))
    assert np.array_equal(mesh(f)[1], fabric)
    wax, tris = mesh(f)
    for k in range(len(rows)//2):
        frame, visible = struct.unpack("<i?", f.read(5))
        assert k == frame
        sheet = read(f, count) if visible else None
        bodies = []
        for j in range(2):
            row = rows[2*k+j]
            if not f.read(1)[0]:
                continue
            root = integer(f)
            v = read(f, len(wax))
            body = tree(v, tris)
            tail = np.linalg.norm(v-v[root], axis=1) < .7
            d = gap(skin, v)
            g = np.full(len(v), 100.)
            overlap = 0
            if visible:
                near = np.sum((sheet-v.mean(axis=0))**2, axis=1) < 16
                patch = near[fabric].any(axis=1)
                if patch.any():
                    overlap = len(body.overlap(tree(sheet, fabric[patch])))
                if (patch & working).any():
                    g = gap(tree(sheet, fabric[patch & working]), v)
            other = sum(len(b.overlap(body)) for b in bodies)
            bodies.append(body)
            pairs = len(body.overlap(skin)), overlap, other
            errors += pairs
            radius = np.linalg.norm(v-v.mean(axis=0), axis=1)
            previous, original = prior.get(j, (v, radius))
            prior[j] = v, original
            w.writerow([frame, row["id"], row["blend"], d[tail].min(), d[~tail].min(),
                        g[tail].min(), g[~tail].min(), *pairs,
                        np.linalg.norm(v-previous, axis=1).max(), abs(radius-original).max()])
    assert not f.read(1)
print("RESULT", len(rows)//2, "frames, intersecting triangle pairs (skin, sheet, wax)", errors)
