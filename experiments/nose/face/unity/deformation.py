"""Evaluate Contact.hlsl in mm on the actual Unity display and recorded ray hits.
Numerical cross-check, not GPU readback or a substitute for the recordings.
"""
import csv
import json
from pathlib import Path
import numpy as np
from scipy.spatial import cKDTree
from scipy.interpolate import CubicHermiteSpline

here = Path(__file__).resolve().parent
report = here / "reports"
root = here.parents[3] / "Game"
with (root/"Logs/A416/display.bin").open("rb") as f:
    count, indices = np.fromfile(f,"<i4",2)
    data = np.fromfile(f,"<f4",count*10).reshape(-1,10).astype(float)
    tri = np.fromfile(f,"<i4",indices).reshape(-1,3)
v,n = data[:,:3],data[:,3:6]
tree = cKDTree(v)
centres = cKDTree(v[tri].mean(1))
pairs = tree.query_pairs(0,output_type="ndarray")
result = dict(vertices=len(v),triangles=len(tri),seamPairs=len(pairs),
              maxSplitNormal=float(abs(n[pairs[:,0]]-n[pairs[:,1]]).max()),
              maxSplitProfile=float(abs(data[pairs[:,0],6:]-data[pairs[:,1],6:]).max()))
assert result["maxSplitNormal"] < 1e-5 and result["maxSplitProfile"] < 1e-5

def table(key):
    with (report/(key+".csv")).open() as f:
        return list(csv.DictReader(f))

def vec(row,keys):
    return np.array([float(row[k]) for k in keys.split()])

def smooth(x,a,b):
    t = np.clip((x-a)/(b-a),0,1)
    return t*t*(3-2*t)

def dot(a,b):
    return np.einsum("...i,...i->...",a,b)

def area(q):
    return np.cross(q[:,1]-q[:,0],q[:,2]-q[:,0])

def press(ids,p,axis,soft):
    d = v[ids]-p
    distance = dot(d,d)
    facing = dot(n[ids],axis)
    r = np.sqrt(np.maximum(0,distance-dot(d,axis)**2))
    dent = .32*np.exp(-((r-2.12)/.91)**2)*smooth(r,.85,1.50)*(1-smooth(r,3.35,4))
    if soft:
        return dent*smooth(facing,.22,.7)*(1-smooth(distance,10.24,16))
    return dent*(facing>=.7)*(distance<16)

def patch(p):
    faces = tri[centres.query_ball_point(p,5)]
    ids,t = np.unique(faces.ravel(),return_inverse=True)
    return ids,t.reshape(-1,3)

def check(p,axis,soft):
    ids,t = patch(p)
    h = press(ids,p,axis,soft)
    a = area(v[ids][t])
    b = area((v[ids]-n[ids]*h[:,None])[t])
    mask = (dot(n[ids],axis)<.7)[t]
    crossing = mask.any(1) & ~mask.all(1)
    ratio = dot(a,b)/dot(a,a)
    return dict(maxMm=float(h.max()),minAreaRatio=float(ratio.min()),flips=int(sum(ratio<=0)),
                gateStepMm=float(np.ptp(h[t[crossing]],axis=1).max(initial=0)))

anchors = json.loads((root/"Assets/Blackheads/Face/Variant02/Anchors.json").read_text())["anchors"]
result["anchors"] = {}
for row in anchors:
    p,ax = [vec(row[key],"x y z") for key in ["position","normal"]]
    result["anchors"][row["name"]] = {k:check(1000*p,ax,k=="feather") for k in ["hard","feather"]}

seats = table("seating")
result["routes"] = {}
for side in ("1","-1"):
    for y in (8,6,4,2,0,-2):
        rows = [r for r in seats if r["group"]==f"path{y}_1" and r["side"]==side]
        points = np.array([vec(r,"x y z") for r in rows])
        ids = np.unique(np.concatenate(tree.query_ball_point(points,4)))
        record = dict(allowed=sum(int(r["owner"])>0 for r in rows),
                      centreStep=max(float(r["stepMm"]) for r in rows),
                      rimStep=max(float(r["rimStepMm"]) for r in rows))
        for test,key in [("fit","nx ny nz"),("feather","nx ny nz"),("seat","ax ay az")]:
            accepted = np.array([r["fit" if test!="seat" else "seat"]=="True" and int(r["owner"])>0 for r in rows])
            depth = np.array([press(ids,p,vec(r,key),test!="fit") for p,r in zip(points,rows)])
            changes = abs(np.diff(depth,axis=0))*(accepted[1:]&accepted[:-1])[:,None]
            record[test] = dict(valid=int(sum(accepted)),maxDepthChangeMm=float(changes.max()),
                                fromX=float(points[changes.max(1).argmax(),0]),at14_2=float(changes[12].max()))
        result["routes"][str((int(side),y))] = record
        if y in (6,8):
            assert record["seat"]["valid"]==121
            assert record["seat"]["maxDepthChangeMm"]<.1

knots = np.array([(0,1,0),(.32,.922,-.52),(.665,.675,-.76),(.76,.60,-1.03),(.837,.48,-2.36),
                  (.935,.145,-3.35),(.983,.022,-1.85),(1,0,0)])
curve = CubicHermiteSpline(*knots.T)
targets = {r["id"]:r for r in table("targets")}
result["pores"] = {}
for row in table("profiles"):
    key = row["id"]
    target = targets[key]
    p,z,axis = vec(target,"xMm yMm zMm"),vec(target,"nx ny nz"),vec(row,"ax ay az")
    radius,length = vec(row,"radius length")
    ids,t = patch(p)
    depth = press(ids,p,axis,True)
    base = v[ids]-n[ids]*depth[:,None]
    profile = data[ids,8]
    slot = data[ids,9]==int(row["slot"])
    centre = np.linalg.norm(v[ids][t].mean(1)-p,axis=1)<1.1
    faces = t[centre]
    ref = dot(area(v[ids][faces]),z)
    ratios = []
    heights = []
    for phase in (.32,.55,.74,.85,.925,1.):
        amount,rec = smooth(phase,.36,.68),smooth(phase,.85,1)
        r = profile/(1-.52*rec)
        dist = profile*.965*radius
        wall = curve(np.clip(r,0,1))*length*.955*amount*(1-rec)**2
        lip = .64*(.018+.022*amount)*(1-.82*rec)*np.exp(-((r-1.11)/.24)**2)
        hollow = .33*radius*np.exp(-(dist/(.34+.8*radius))**2)*amount*(1-.76*rec)*(1-smooth(r,.97,1.42))
        pit = .045*rec*np.exp(-(r/1.18)**2)
        h = slot*(wall+(hollow-lip)*(1-smooth(phase,.765,.831667))+pit)
        heights.append([float(h.min()),float(h.max())])
        # Projection on the pore plane distinguishes a steep wall from a foldover.
        moved = base-z*h[:,None]
        ratios.append(float((dot(area(moved[faces]),z)/ref).min()))
    result["pores"][key] = dict(press=check(p,axis,True),minProjectedArea=min(ratios),heightMm=heights)
    assert min(ratios)>0 and result["pores"][key]["press"]["flips"]==0
(report/"deformation.json").write_text(json.dumps(result,indent=2)+"\n")
print(result["routes"]["(-1, 6)"])
for key in ("WingL","BeforeL","AfterR"):
    print(key,result["anchors"][key])
