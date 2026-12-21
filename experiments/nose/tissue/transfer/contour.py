"""Audit the entire folded mesh against the unchanged Unity skin collider."""
import csv
import struct
import sys
from pathlib import Path
import numpy as np
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
game = HERE.parents[3]/"Game"
cache = game/"Logs/A22/contour"
with (game/"Assets/Blackheads/Face/Tissue/Sheet.bytes").open("rb") as f:
    _, n, m, *_ = struct.unpack("<4siii2f", f.read(24))
    raw = np.fromfile(f, "<f4", n*14).reshape(-1,14)
    triangles = np.fromfile(f, "<u2", m*3).reshape(-1,3)
uv = raw[:, :3:2]
radii = np.linalg.norm(uv,axis=1)
band = np.flatnonzero((raw[:,-1]>0) & (radii>=5) & (radii<=12))
panel = triangles[raw[triangles,-1].min(axis=1)>0]
edges = np.concatenate((panel[:,:2],panel[:,1:],panel[:,::2]))
rest = np.linalg.norm(raw[edges[:,1],:3]-raw[edges[:,0],:3],axis=1)
faces = triangles.tolist()


def mesh(f):
    count, = struct.unpack("<i",f.read(4))
    points = np.fromfile(f,"<f4",3*count).reshape(-1,3)*1000
    size, = struct.unpack("<i",f.read(4))
    return points,np.fromfile(f,"<i4",size).reshape(-1,3)


def inspect(path, stride, writer):
    fps = int(path.stem.split("-")[-1])
    with path.open("rb") as f:
        nose, topology = mesh(f)
        skin = BVHTree.FromPolygons(nose.tolist(),topology.tolist(),all_triangles=True)
        assert np.array_equal(mesh(f)[1],triangles)
        count = sum(len(mesh(f)[0]) for _ in range(3))
        rows = np.fromfile(f,dtype=[("k","<i4"),("visible","?"),("xyz","<f4",(n,3)),("other","<f4",(count,3))])
        assert len(rows)==6*fps and rows["visible"].all()
    gaps = []
    collision = cross = 0
    peak = 0
    for row in rows[::stride]:
        k = row["k"]
        points = row["xyz"]*1000
        assert np.isfinite(points).all()
        cloth = BVHTree.FromPolygons(points.tolist(),faces,all_triangles=True)
        pairs = cloth.overlap(skin)
        intersections = [(i,j) for i,j in cloth.overlap(cloth)
                         if i<j and not set(faces[i]).intersection(faces[j])]
        if pairs and not collision:
            print("skin",path.stem,k,pairs[:3],flush=True)
        if intersections and not cross:
            print("fold",path.stem,k,intersections[:3],flush=True)
        collision += bool(pairs)
        cross += bool(intersections)
        lengths = np.linalg.norm(points[edges[:,1]]-points[edges[:,0]],axis=1)
        stretch = np.percentile(lengths/rest,99)
        peak = max(peak,stretch)
        median = tail = fraction = ""
        if .4<=k/fps<5:
            d = [skin.find_nearest(p)[3] for p in points[band].tolist()]
            gaps.extend(d)
            median,tail = np.percentile(d,[50,90]).round(4)
            fraction = round(float(np.mean(np.array(d)<1)),4)
        writer.writerow([path.stem,k,median,tail,fraction,round(float(stretch),4),len(pairs),len(intersections)])
    print(path.stem,"gap median/p90",np.percentile(gaps,[50,90]).round(4),
          "within 1 mm",round(float(np.mean(np.array(gaps)<1)),4),
          "stretch p99",round(float(peak),3),"skin",collision,"fold",cross,flush=True)
    return collision+cross


args = sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else []
stride = int(args[0]) if args else 1
paths = sorted(cache.glob(args[1] if len(args)>1 else "*.bin"))
with (cache/("samples.csv" if args else "contour.csv")).open("w",newline="") as out:
    writer = csv.writer(out,lineterminator="\n")
    writer.writerow(["case","frame","gapMedianMm","gapP90Mm","within1mm","edgeP99","skinPairs","selfPairs"])
    results = [inspect(path,stride,writer) for path in paths]
assert paths and (args or len(paths)==12)
assert not any(results),results
