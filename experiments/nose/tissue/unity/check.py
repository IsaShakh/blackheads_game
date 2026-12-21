"""Audit Unity's captured head-local mesh, separately from the runtime projection."""
import csv
from pathlib import Path
import struct
import sys
import numpy as np
from mathutils.bvhtree import BVHTree

ROOT = Path(__file__).resolve().parents[4]
CACHE = ROOT/"Game/Logs/A21"
with (ROOT/"Game/Assets/Blackheads/Face/Tissue/Sheet.bytes").open("rb") as f:
    _, count, faces, modes, mx, my = struct.unpack("<4siii2f", f.read(24))
    data = np.fromfile(f, "<f4", count*14).reshape(-1, 14)
    triangles = np.fromfile(f, "<u2", faces*3).reshape(-1, 3)
with (CACHE/"nose.bin").open("rb") as f:
    n, = struct.unpack("<i", f.read(4))
    nose = np.fromfile(f, "<f4", 3*n).reshape(-1, 3)*1000
    skin_faces = np.fromfile(f, "<i4").reshape(-1, 3)
skin = BVHTree.FromPolygons(nose.tolist(), skin_faces.tolist(), all_triangles=True)
polys = triangles.tolist()
working = np.flatnonzero(data[:, -1])
uv = data[:, :3:2]
centre = int(np.argmin(np.linalg.norm(uv, axis=1)))
mask = data[triangles, -1].min(axis=1) > 0
panel = triangles[mask]
a, b, c = uv[panel].transpose(1, 0, 2).astype(float)
basis = np.stack((b-a, c-a), 2)
yz = np.linalg.solve(basis, ([mx, my]-a)[..., None])[..., 0]
weights = np.column_stack((1-yz.sum(axis=1), yz))
index = np.flatnonzero(weights.min(axis=1) >= -1e-6)[0]
mark = panel[index]
w = weights[index]
edges = np.concatenate((panel[:, :2], panel[:, 1:], panel[:, ::2]))
length = np.linalg.norm(np.diff(data[edges, :3], axis=1)[:, 0], axis=1)


def gap(p):
    q, normal, _, distance = skin.find_nearest(p)
    return distance if np.dot(p-q, normal) >= 0 else -distance


def footprint(points, origin):
    # Rays from the actual pose, tracing a contiguous band in the working face.
    # March every 0.1 mm, then report 3D chord, the quantity used by TissueSweep.
    cloth = BVHTree.FromPolygons(points.tolist(), panel.tolist(), all_triangles=True)
    normal = np.array(skin.find_nearest(origin)[1])
    right = np.cross(normal, (0, 1, 0))
    right /= np.linalg.norm(right)
    up = np.cross(right, normal)
    radii = []
    for angle in np.linspace(0, 2*np.pi, 72, endpoint=False):
        direction = np.cos(angle)*right + np.sin(angle)*up
        radius = 0
        for distance in np.arange(0, 8, .1):
            p = origin + direction*distance
            x = skin.ray_cast(p+normal*6, -normal, 12)[0]
            y = cloth.ray_cast(p-normal*6, normal, 12)[0]
            if not x or not y or gap(y) > .10:
                break
            radius = np.linalg.norm(np.array(x)-origin)
        radii.append(radius)
    return np.round([min(radii), np.median(radii), max(radii), *radii[::18]], 3)


def inspect(path, stride):
    label = path.stem
    zone, angle, fps = map(int, label.split("-"))
    frames = np.memmap(path, dtype=[("k","<i4"),("centre","<f4",3),("ink","<f4",3),
                                    ("xyz","<f4",(count, 3))], mode="r")
    lo = float("inf")
    over = cross = 0
    peak = ink = jitter = contact = stretch = 0
    prev = normals = None
    rotation = 0
    minarea = float("inf")
    mask_inner = np.max(np.linalg.norm(uv[edges],axis=2),axis=1) < 3.5
    inner = 0
    worst = at = -1
    end = 3.8 if zone == 4 else 1.8
    for frame in frames:
        k = frame["k"]
        t = k/fps
        xyz = frame["xyz"]*1000
        point = frame["centre"]*1000
        if not np.isfinite(xyz).all():
            raise ValueError((label, k))
        ink = max(ink,np.linalg.norm(w@xyz[mark]-frame["ink"]*1000))
        motion = 0 if prev is None else np.linalg.norm(xyz-prev, axis=1).max()
        if motion > peak:
            peak, at = motion,k
        if .43 <= t <= .54 or end+4.2 < t < end+5:
            jitter = max(jitter,motion)
        if .4 <= t < end:
            centre_gap = gap(xyz[centre])
            if centre_gap > contact:
                contact, worst = centre_gap,k
        if k == round(fps*.5) and zone != 4:
            print("PAD",label,footprint(xyz,point),flush=True)
        if k % stride and stride > 1:
            prev = xyz
            continue
        if motion or prev is None:
            lengths = np.linalg.norm(np.diff(xyz[edges],axis=1)[:,0],axis=1)
            ratios = lengths/length
            stretch = max(stretch,np.percentile(ratios,99))
            inner = max(inner,np.percentile(ratios[mask_inner],99))
            a0, b0, c0 = xyz[triangles].transpose(1,0,2)
            fn = np.cross(b0-a0,c0-a0)
            area = np.linalg.norm(fn,axis=1)
            minarea = min(minarea,area.min()/2)
            fn /= area[:,None]
            if normals is not None:
                dot = (normals*fn).sum(axis=1)
                rotation = max(rotation,np.degrees(np.arccos(np.clip(dot.min(),-1,1))))
            normals = fn
            tree = BVHTree.FromPolygons(xyz.tolist(), polys, all_triangles=True)
            pairs = tree.overlap(skin)
            self_hits = [(i,j) for i,j in tree.overlap(tree)
                         if i < j and not set(polys[i]).intersection(polys[j])]
            if self_hits:
                if not cross: print("SELF",label,k,self_hits[:3],flush=True)
                cross += 1
            if pairs:
                if not over: print("SKIN",label,k,len(pairs),pairs[:3],flush=True)
                over += 1
            ids = np.unique(triangles[[i for i,j in pairs]]) if pairs else []
            depth = min([gap(xyz[i]) for i in ids]+[gap(p) for p in xyz[working[::47]]]+[gap(xyz[centre])])
            lo = min(lo,depth)
        prev = xyz
        writer.writerow((label,k,round(float(motion),6),round(gap(xyz[centre]),6),
                         round(np.linalg.norm(w@xyz[mark]-frame["ink"]*1000),8),len(pairs),len(self_hits),round(depth,6)))
    print("RESULT",label,len(frames),"contact",round(float(contact),4),worst,"depth",lo,
          "SKIN",over,"SELF",cross,"step",peak,at,"static",jitter,"ink",ink,"stretch99",stretch,"inner99",inner,
          "area",minarea,"max_angle",rotation,flush=True)
    return over+cross or ink > .0001 or jitter > .001 or minarea < .000001 or lo < 0


args = sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else []
stride = int(args[0]) if args else 1
pattern = args[1] if len(args) > 1 else "?-??-??.bin"
with (CACHE/("frames.csv" if stride == 1 else "samples.csv")).open("w",newline="") as out:
    writer = csv.writer(out)
    writer.writerow(("case","frame","step_mm","centre_gap_mm","anchor_error_mm","skin_pairs","self_pairs","min_sample_mm"))
    results = [inspect(path,stride) for path in sorted(CACHE.glob(pattern))]
    if not results or any(results):
        raise ValueError("Check geometry report")
