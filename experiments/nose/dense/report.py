"""Summarise the actual Editor captures and Windows Player logs. Python 3.10+."""
import csv
import gzip
import math
import statistics
import xml.etree.ElementTree as ET
from pathlib import Path

here = Path(__file__).resolve().parent
cache = here.parents[2] / "Game/Logs/A23"
player = cache / "player"
out = here / "metrics"
out.mkdir(exist_ok=True)


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))


def write(name, columns, rows):
    with (out / (name+".csv")).open("w", encoding="utf-8", newline="") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow(columns.split())
        writer.writerows(rows)


def archive(name, text):
    data = text.replace("\r\n","\n").encode()
    (out / (name+".csv.gz")).write_bytes(gzip.compress(data, mtime=0))


def stats(series):
    a = sorted(series)
    return [round(x,6) for x in (statistics.median(a), a[math.ceil(.95*len(a))-1],
                                 a[math.ceil(.99*len(a))-1], a[-1])]


def performance():
    result = []
    raw = []
    for path in sorted(player.glob("*-*.csv")):
        variant, case = path.stem.split("-")
        rows = read(path)
        if not raw:
            raw.append("variant,case,"+",".join(rows[0]))
        raw.extend(variant+","+case+","+",".join(r.values()) for r in rows)
        data = {k: [float(r[k]) for r in rows] for k in rows[0]}
        frame = data["frameMs"]
        counters = "draws batches passes tris frameGC allocated gfx denseBytes"
        result.append([variant,case,len(frame),*stats(frame),sum(t>1000/60 for t in frame),
                       sum(t>1000/30 for t in frame),*stats(data["cpuMs"]),*stats(data["updateMs"]),
                       int(sum(data["updateGC"])),*[int(statistics.median(data[k])) for k in counters.split()],
                       int(data["allocated"][-1]-data["allocated"][0]),int(max(data["allocated"])),
                       int(max(data["gfx"])),max(data["gpuMs"]) if max(data["gpuMs"]) > 0 else "NA"])
    archive("player","\n".join(raw)+"\n")
    write("performance","variant case n frame50 frame95 frame99 frameMax over16_67 over33_33 "
          "main50 main95 main99 mainMax update50 update95 update99 updateMax updateGcSum "
          +counters+" allocatedDelta peakAllocated peakGfx maxReportedGpuMs",result)
    log = [line for path in sorted(player.glob("*.log")) for line in path.read_text(
           encoding="utf-8-sig",errors="replace").splitlines() if line.startswith("A23 ")]
    (out/"player.txt").write_text("\n".join(log)+"\n",encoding="utf-8",newline="\n")
    rows = read(cache/"costs.csv")
    write("one","case n ms50 ms95 ms99 msMax gcSum",
          [[k,len(rows),*stats(float(r[k+"Ms"]) for r in rows),sum(int(r[k+"GC"]) for r in rows)]
           for k in ("solve","hide","show")])


def tests():
    results = []
    for name in ("EditMode","PlayMode"):
        root = ET.parse(cache/(name+".xml")).getroot()
        print(name,root.get("passed"),"/",root.get("total"))
        assert root.get("result") == "Passed"
        results.extend([name,e.get("fullname"),e.get("result"),e.get("duration").replace(",",".")]
                       for e in root.iter("test-case"))
    write("tests","suite test result seconds",results)


def compare():
    rows = []
    for case, path, first, second in (("draw",player,"instances","combined"),("cap",cache,"macro","m1")):
        a,b = [(path/(s+".rgb")).read_bytes() for s in (first,second)]
        assert len(a) == len(b)
        count = changed = total = peak = 0
        for i in range(0,len(a),3):
            if case == "cap" and (i//3%100-50)**2 + (i//300-50)**2 > 48**2:
                continue
            d = [abs(x-y) for x,y in zip(a[i:i+3],b[i:i+3])]
            count += 1
            changed += int(any(d))
            total += sum(d)
            peak = max(peak,*d)
        rows.append([case,first,second,count,changed,peak,round(total/(count*3),9)])
    write("pixels","case first second pixels changed maxChannel meanAbsChannel",rows)


def centres():
    points = read(cache/"points.csv")
    assert len({p["id"] for p in points}) == len(points) == 430
    def xyz(p):
        return [float(p[k]) for k in "xyz"]
    neighbours = []
    for p in points:
        q = sorted((math.dist(xyz(p),xyz(r)),int(r["id"]),float(r["radius"])) for r in points if p != r)
        bound = min(d-(radius+float(p["radius"]))*1.038*.965 for d,_,radius in q)
        neighbours.append([int(p["id"]),q[0][1],round(q[0][0],8),round(q[5][0],8),round(bound,8)])
    write("neighbours","id closest distanceMm sixthMm openingMarginMm",neighbours)
    print("Closest, densest, minimum lip margin",*[min(neighbours,key=lambda r:r[k]) for k in (2,3,4)])


def survey():
    events = []
    report = []
    for rate in (60,30):
        data = read(cache/f"survey-{rate}.csv")
        collect = read(cache/f"collect-{rate}.csv")
        assert int(collect[-1]["collected"]) == int(collect[-1]["score"]) == 430
        assert int(collect[-1]["remaining"]) == 0
        assert all(float(r["otherProgress"]) == 0 and
                   int(r["tracked"]) == (int(r["step"]) == 14) for r in data)
        for k in range(0,15,60//rate):
            samples = [r for r in data if int(r["step"]) == k]
            assert len(samples) == len({r["id"] for r in samples}) == 430
            def values(key):
                return [float(r[key]) for r in samples if float(r[key]) != 100]
            def gaps(key):
                a = values(key)
                if k >= 2:
                    assert len(a) == 430 and min(a) >= 0
                return [min(a),round(statistics.median(a),7),max(a)] if a else [""]*3
            report.append([rate,k,len(samples),min(values("seconds")),max(values("seconds")),
                           *gaps("headMm"),*gaps("tailMm"),max(values("supportMm"),default=""),
                           max(values("tilt")),max(values("stepMm")),sum(values("tracked"))])
    write("flight","fps step n minSeconds maxSeconds headMin head50 headMax tailMin tail50 tailMax "
          "maxSupportErrorMm maxStepDegrees maxStepMm registered",report)
    for name in ("play","switch","density","profile","crease","last","contour"):
        rows = read(cache/(name+".csv"))
        if name == "play":
            assert rows[-1]["score"] == rows[-1]["pickups"] == "2"
            assert rows[-1]["remaining"] == "428"
        previous = {}
        for r in rows:
            state = [r[key] for key in ("selected","score","remaining","pickups","tracked","carried","visible")]
            if state != previous.get(r["id"]):
                events.append([name,r["frame"],r["id"],r["progress"],*state,r["caps"],r["bodies"]])
            previous[r["id"]] = state
    write("events","take frame id progress selected score remaining pickups tracked carried visible caps bodies",events)
    rows = read(cache/"geometry.csv")
    drape = read(cache/"drape.csv")
    for key in ("skinPairs","fabricPairs","waxPairs"):
        assert not any(int(r[key]) for r in rows)
    print("Geometry",len(rows),*[min(float(r[k]) for k in pair for r in rows)
          for pair in (("skinHead","skinTail"),("clothHead","clothTail"))],
          *[max(float(r[k]) for r in rows) for k in ("stepMm","shapeErrorMm")])
    print("Drape",len(drape),max(float(r["maxVertexErrorMm"]) for r in drape))
    shots = read(cache/"portrait.csv")
    print("Portrait",len(shots),sum(int(r["lodSamples"]) for r in shots),sum(int(r["changed"]) for r in shots))
    for k in ("initialDiameterPx","macroDiameterPx"):
        a = [float(r[k]) for r in shots]
        print(k,min(a),max(a))


def silhouettes():
    # The camera is stationary from 260 to 440. These apertures contain
    # untouched dark caps. The retreating rim briefly occludes them at 320–323.
    records = []
    anchors = {}
    for k in range(260,441):
        data = (cache/f"play/frame-{k:04d}.tga").read_bytes()
        assert data[16:18] == bytes((24,0)) and len(data) == 18+900*1200*3
        for key,x,y in (("right",610,590),("left",315,566)):
            if key == "left" and k >= 363:
                continue
            count = sx = sy = brightness = 0
            for v in range(y-48,y+48):
                i = 18+((1199-v)*900+x-46)*3
                for u in range(x-46,x+46):
                    if data[i+2] < 136 and data[i+1] < 115 and data[i] < 113:
                        count += 1
                        sx += u
                        sy += v
                        brightness += .2126*data[i+2]+.7152*data[i+1]+.0722*data[i]
                    i += 3
            assert count > 1000
            point = (sx/count,sy/count)
            start,area = anchors.setdefault(key,(point,count))
            records.append([k,key,*(round(q,3) for q in point),round(math.dist(point,start),3),count,
                            round(count/area,4),round(brightness/count,2)])
    write("silhouettes","frame region x y deltaPx darkPixels areaRatio meanLuma",records)


silhouettes()
performance()
compare()
centres()
survey()
tests()
occupancy = read(cache/"occupancy.csv")
buckets = []
for count in sorted({int(r["count"]) for r in occupancy}):
    samples = [r for r in occupancy if int(r["count"]) == count]
    buckets.append([count,len(samples),samples[0]["depthMm"],*stats(float(r["milliseconds"]) for r in samples),
                    sum(int(r["bytes"]) for r in samples)])
write("saturation","collected n depthMm ms50 ms95 ms99 msMax gcSum",buckets)
for path in cache.glob("*.csv"):
    text = path.read_text(encoding="utf-8-sig")
    if path.stem in ("portrait","points","remaining","collect-30","collect-60"):
        (out/path.name).write_text(text,encoding="utf-8",newline="\n")
    elif path.stem in ("survey-60","survey-30","play","switch","last","density","profile",
                       "crease","contour","geometry","drape","costs","occupancy"):
        archive(path.stem,text)
