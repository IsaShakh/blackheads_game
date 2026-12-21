"""Audit event counts, publish frame measurements and the calibration sweep."""
import csv
import gzip
import shutil
from pathlib import Path

here = Path(__file__).resolve().parent
cache = here.parents[3]/"Game/Logs/A22"


def table(path):
    with path.open(newline="") as src:
        return list(csv.DictReader(src))


def events(path, output):
    rows = table(path)
    fps = int(path.stem.split("-")[-1])
    ids = set()
    seen = set()
    for i, row in enumerate(rows):
        assert (int(row["frame"]),int(row["id"])) == (i//3,i%3+1)
        assert row["score"] == row["sounds"] == row["haptics"]
        assert row["visible"] == str(row["cloth"]=="True" or float(row["blend"])<1)
        if row["state"] == "OnTissue":
            ids.add(row["id"])
        if row["state"] == "Loose":
            seen.add(row["id"])
        if i%3 == 2:
            assert len(ids)==int(row["pickups"]) and len(seen)==int(row["score"])
    assert rows[-1]["cloth"] == "False"
    for id in sorted(seen):
        s = [r for r in rows if r["id"]==id and r["state"] in ("Loose","OnTissue")]
        def first(test):
            return next((r for r in s if test(r)),{})
        loose = first(lambda r:r["tracked"]=="True")
        hit = first(lambda r:r["state"]=="OnTissue")
        press = first(lambda r:float(r["blend"])>0 and r["cloth"]=="True")
        held = first(lambda r:r["blend"]=="1" and r["cloth"]=="True")
        assert int(loose["frame"])-int(s[0]["frame"])==14*fps//60
        assert bool(held)==bool(hit)
        if hit:
            assert all((r["u"],r["v"],r["tri"])==(hit["u"],hit["v"],hit["tri"])
                       for r in s if r["state"]=="OnTissue")
        fixed = next((r for r in reversed(s) if r["cloth"]=="True" and r["blend"]=="1"),{})
        output.writerow([path.stem,id,fps,s[0]["frame"],loose["frame"],loose["supportError"],
            hit.get("frame"),press.get("frame"),held.get("frame"),hit.get("u"),hit.get("v"),
            press.get("dist"),press.get("skinGap"),press.get("preGap"),held.get("tri"),
            *[fixed.get(c) for c in ("ax","ay","az")],s[-1]["score"],s[-1]["pickups"]])
    return len(rows)//3


with gzip.open(cache/"frames.csv.gz","rt") as source:
    frames = list(csv.DictReader(source))
keys = sorted({r["take"] for r in frames})
assert len(keys)==36
assert all(float(r["skinMin"])>=0 and int(r["overlaps"])==int(r["waxPairs"])==int(r["skinPairs"])==0 for r in frames)
for key in ("size","blender","drift","anchor","uv"):
    assert max(float(r[key]) for r in frames) < .00002, key
for row in frames:
    if row["cloth"]=="True":
        assert float(row["clothMin"])>0, row
    if row["blend"]=="1" and not row["take"].startswith("stack"):
        assert float(row["clothMin"])<.04 and float(row["clothToe"])<.25, row
    if int(row["step"])>=14 and row["blend"]=="0":
        assert max(float(row[k]) for k in ("skinToe","skinCap"))<.001
for name, paths in (("events",[cache/(key+".csv") for key in keys]),
                    ("calibration",sorted(cache.glob("cal-*.csv")))):
    with (here/(name+".csv")).open("w",newline="") as dst:
        writer = csv.writer(dst,lineterminator="\n")
        writer.writerow("take,id,fps,detach,registered,supportErrorMm,collected,visualStart,attached,uMm,vMm,visualDistanceMm,skinGapMm,preGapMm,triangle,lastXmm,lastYmm,lastZmm,score,pickups".split(","))
        count = sum(events(p,writer) for p in paths)
        print(name,len(paths),"takes",count,"frames")
    if name == "events":
        with gzip.open(here/"timeline.csv.gz","wt",newline="") as dst:
            writer = csv.writer(dst)
            for index,path in enumerate(paths):
                rows = table(path)
                if index == 0:
                    writer.writerow(["take",*rows[0].keys()])
                for row in rows:
                    writer.writerow([path.stem,*row.values()])
shutil.copyfile(cache/"frames.csv.gz",here/"frames.csv.gz")
print("PASS",len(frames),"visible plug samples")
