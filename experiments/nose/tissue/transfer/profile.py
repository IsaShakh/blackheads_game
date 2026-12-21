"""Cross sections at the moving contact centre, in head space. Run in Blender."""
import struct
from pathlib import Path
import numpy as np

HERE = Path(__file__).resolve().parent
cache = HERE.parents[3]/"Game/Logs/A22/contour"
sheet = HERE.parents[3]/"Game/Assets/Blackheads/Face/Tissue/Sheet.bytes"
with sheet.open("rb") as f:
    _, n, *_ = struct.unpack("<4siii2f",f.read(24))
    raw = np.fromfile(f,"<f4",14*n).reshape(-1,14)
    origin = np.linalg.norm(raw[:,:3],axis=1).argmin()

# 1 mm cells, equal physical scale in both axes.
width,height = 720,432
scale = 14
base = np.full((height,width,3),(20,28,37),dtype=np.uint8)
for step,value in [(1,(26,35,45)),(5,(38,47,58))]:
    base[42%(step*scale)::step*scale,:,:] = value
    base[:,318%(step*scale)::step*scale,:] = value


def mesh(f):
    count, = struct.unpack("<i",f.read(4))
    points = np.fromfile(f,"<f4",3*count).reshape(-1,3)*1000
    size, = struct.unpack("<i",f.read(4))
    return points,np.fromfile(f,"<i4",size).reshape(-1,3)


def cut(image, points, faces, y, colour, thickness):
    # Crossing edges of each triangle provide two endpoints on the XZ plane.
    high = (points[:,1]>y)[faces]
    mask = high.any(axis=1) & ~high.all(axis=1)
    a = faces[mask]
    b = np.roll(a,1,axis=1)
    select = high[mask]!=np.roll(high[mask],1,axis=1)
    p,q = points[a[select]],points[b[select]]
    d = q-p
    segment = (p+d*((y-p[:,1])/d[:,1])[:,None])[:,::2].reshape(-1,2,2)
    if not len(segment):
        return
    segment = segment*scale + (318,462)
    lengths = np.linalg.norm(segment[:,1]-segment[:,0],axis=1)
    steps = max(2,int(lengths.max()*2+1))
    xy = np.rint(np.linspace(segment[:,0],segment[:,1],steps)).astype(int).reshape(-1,2)
    for dx,dy in thickness:
        x,z = (xy+(dx,dy)).T
        ok = (x>=0)&(x<width)&(z>=0)&(z<height)
        image[z[ok],x[ok]] = colour


for version in ["before","after"]:
    with (cache/(version+"-0-60.bin")).open("rb") as f:
        nose,skin = mesh(f)
        _,triangles = mesh(f)
        other = sum(len(mesh(f)[0]) for _ in range(3))
        rows = np.fromfile(f,dtype=[("k","<i4"),("visible","?"),("xyz","<f4",(n,3)),("other","<f4",(other,3))])
    assert len(rows)==360 and rows["visible"].all()
    with (cache/(version+".rgb")).open("wb") as target:
        for row in rows:
            points = row["xyz"]*1000
            y = points[origin,1]
            image = base.copy()
            cut(image,nose,skin,y,(255,155,113),[(0,0),(0,1),(0,-1),(-1,0),(1,0)])
            cut(image,points,triangles,y,(224,242,250),[(0,0),(0,1)])
            target.write(image.tobytes())
    print(version,len(rows))
