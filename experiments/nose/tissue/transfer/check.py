"""Blender background audit of Unity's actual render vertices, in mm."""
import csv
import gzip
import struct
import sys
from pathlib import Path
import numpy as np
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
game = HERE.parents[3]/"Game"
cache = game/"Logs/A22"
with (game/"Assets/Blackheads/Face/Tissue/Sheet.bytes").open("rb") as f:
    _, n, m, *_ = struct.unpack("<4siii2f", f.read(24))
    raw = np.fromfile(f, "<f4", n*14).reshape(-1, 14)
    uv = raw[:, :3:2].astype(float)
    cloth_faces = np.fromfile(f, "<u2", m*3).reshape(-1,3)
work = raw[cloth_faces, -1].min(axis=1)>0
supports = np.loadtxt(HERE.parent/"plug/supports.csv", delimiter=",", skiprows=1, usecols=(2,3,4))*1000
anchors = __import__("json").loads((game/"Assets/Blackheads/Face/Anchors.json").read_text())["anchors"]


def vertices(file, size):
    return np.fromfile(file, "<f4", size*3).reshape(-1,3).astype(float)*1000


def mesh(file):
    points = vertices(file, struct.unpack("<i",file.read(4))[0])
    faces = np.fromfile(file,"<i4",struct.unpack("<i",file.read(4))[0]).reshape(-1,3)
    return points, faces


def tree(p, faces):
    return BVHTree.FromPolygons(p.tolist(), faces.tolist(), all_triangles=True)


def signed(bvh, points):
    hits = [bvh.find_nearest(v) for v in points.tolist()]
    positions, normals, _, distances = zip(*hits)
    return np.where(((points-np.array(positions))*np.array(normals)).sum(axis=1) < 0,
                    -np.array(distances), distances)


def bind(t, u, v):
    assert work[t]
    a,b,c = uv[cloth_faces[t]]
    y,z = np.linalg.solve(np.array([b-a,c-a]).T, [u,v]-a)
    w = np.array([1-y-z,y,z])
    assert min(w)>-2e-5
    return w


def audit(key, writer):
    fps = int(key.split("-")[-1])
    f = (cache/(key+".bin")).open("rb")
    nose, faces = mesh(f)
    skin = tree(nose, faces)
    assert np.abs(signed(skin,supports)).max() < .0001
    assert np.array_equal(mesh(f)[1],cloth_faces)
    plugs = [mesh(f) for _ in range(3)]
    refs = [np.load(cache/f"reference-{i}.npy") for i in range(1,4)]
    history = {}
    rows = list(csv.DictReader((cache/(key+".csv")).open()))
    stats = []
    for frame in range(len(rows)//3):
        k, visible = struct.unpack("<i?",f.read(5))
        assert k == frame
        fabric = vertices(f,n) if visible else None
        volumes = []
        for index,(rest,faces) in enumerate(plugs):
            p = vertices(f,len(rest))
            row = rows[3*k+index]
            if row["state"] not in ("Loose","OnTissue") or row["visible"] != "True":
                continue
            assert row["score"] == row["sounds"] == row["haptics"]
            blend = float(row["blend"])
            r = refs[index]
            q = np.array([float(row["q"+a]) for a in "xyzw"])
            q /= np.linalg.norm(q)
            if index not in history:
                # Match FBX order only once at the fully emerged shape, independently of Unity indices.
                axis = np.array(list(anchors[index]["normal"].values()))
                toe = rest@axis < (rest@axis).max() - (.73*[1.65,1.95,2.15][index])
                history[index] = [k,p,q,None,None,toe,k]
            first,prev,last,order,length,toe,previous_frame = history[index]
            step = 60*(k-first)//fps
            assert row["tracked"] == str(row["state"] == "Loose" and step >= 14)
            shift = np.linalg.norm(p-prev,axis=1).max()
            turn = np.degrees(2*np.arccos(np.clip(abs(q@last),0,1)))
            if k-previous_frame > 1:
                # Tool hidden and later reopened at a different location.
                shift = turn = 0.
            match = size = drift = 0.
            if step == 2:
                order = np.linalg.norm(p[:,None]-r[2],axis=2).argmin(axis=1)
                assert len(set(order)) == 482
                length = np.linalg.norm(p-p.mean(axis=0),axis=1)
            if step >= 2:
                size = np.max(np.abs(np.linalg.norm(p-p.mean(axis=0),axis=1)-length))
                if step <= 14:
                    match = np.linalg.norm(p-r[step,order],axis=1).max()
                if step > 14 and blend == 0:
                    drift = shift
            history[index] = [first,p,q,order,length,toe,k]
            skin_min = end_skin = head_skin = gmin = end = head = anchor = offset = crossing = 0
            skin_crossing = 0
            body = tree(p,faces)
            if step >= 2:
                d = signed(skin,p)
                skin_min = d.min()
                end_skin,head_skin = d[toe].min(),d[~toe].min()
                skin_crossing = len(body.overlap(skin))
            if visible:
                # Select all triangles near the volume, including back layers.
                near = np.sum((fabric-p.mean(axis=0))**2,axis=1) < 16
                nearby = near[cloth_faces].any(axis=1)
                if nearby.any():
                    group = cloth_faces[nearby]
                    idx, reduced = np.unique(group,return_inverse=True)
                    bvh = tree(fabric[idx],reduced.reshape(-1,3))
                    crossing = len(body.overlap(bvh))
                    panel = cloth_faces[nearby & work]
                    if len(panel):
                        idx,reduced = np.unique(panel,return_inverse=True)
                        d = signed(tree(fabric[idx],reduced.reshape(-1,3)),p)
                        gmin, end, head = d.min(),d[toe].min(),d[~toe].min()
                    else:
                        gmin = 100
                else:
                    gmin = 100
                if blend > 0:
                    t = int(row["tri"])
                    w = bind(t,float(row["u"]),float(row["v"]))
                    a = w@fabric[cloth_faces[t]]
                    anchor = np.linalg.norm(a-np.array([float(row["a"+s]) for s in "xyz"]))
                    offset = np.linalg.norm(w@uv[cloth_faces[t]]-[float(row["u"]),float(row["v"])])
            contact = 0
            if visible and step >= 14:
                contact = sum(len(other.overlap(body)) for other in volumes)
                volumes.append(body)
            values = [shift,turn,skin_min,end_skin,head_skin,gmin,end,head,crossing,match,size,drift,anchor,offset,contact]
            writer.writerow([key,*row.values(),step,*[round(x,7) for x in values],skin_crossing])
            stats.append([k,step,blend,*values])
    assert f.read() == b""
    f.close()
    s = np.array(stats)
    after = s[s[:,1]>=2]
    seated = s[(s[:,1]>=14)&(s[:,2]==0)]
    held = s[s[:,2]==1]
    near = s[(s[:,1]>=2)&(s[:,2]<1)]
    if not len(held):
        print(key,"miss",len(s),s[:,11].sum(),s[:,-1].sum(),flush=True)
        return
    print(key, len(s), "skin, cloth, pairs",round(after[:,5].min(),5),round(held[:,8].min(),5),
          int(s[:,11].sum()), "toe/head",held[:,9:11].max(axis=0).round(5),
          "rest",seated[:,6:8].max(axis=0).round(5), "reference, size, drift, anchor, uv",
          s[:,12:].max(axis=0).round(7), "motion",s[:,3:5].max(axis=0).round(3),
          "near",round(near[:,8].min(),5),flush=True)


keys = sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else []
if not keys:
    keys = [p.stem for p in sorted(cache.glob("*-??.bin"))]
with gzip.open(cache/"frames.csv.gz","wt",newline="") as out:
    writer = csv.writer(out)
    fields = (cache/(keys[0]+".csv")).read_text().splitlines()[0].split(",")
    writer.writerow(["take",*fields,"step","maxStep","degrees","skinMin","skinToe","skinCap",
                     "clothMin","clothToe","clothCap","overlaps","blender","size","drift","anchor","uv","waxPairs","skinPairs"])
    for key in keys:
        audit(key,writer)
print("RESULT",len(keys))
