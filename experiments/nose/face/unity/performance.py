"""Report Player counters, working set, frame distributions and WDDM running time."""
from pathlib import Path
import numpy as np
import json
import re
import shutil

here = Path(__file__).resolve().parent
work = here.parents[3]/"Game/Logs/A416/player"
report = here/"reports"
raw = report/"player"
raw.mkdir(exist_ok=True)
result = {}
for key in ["legacy","reference","local"]:
    log = (work/(key+".log")).read_text(encoding="utf-8",errors="replace")
    assert f"A416 {key} collected=1 complete" in log and "Shader error" not in log and "Exception:" not in log
    start = re.search("A416 "+key+" loadMs=.+",log)[0]
    info = {k:float(v) for k,v in re.findall(r"(\w+)=([0-9.]+)",start)}
    info["restMeshBytes"] = info.pop("rest")
    loading,peak = map(int,(work/(key+"-peak.txt")).read_text().split(","))
    assert peak>=loading>100*2**20
    info.update(loadingWorkingSet=loading,peakWorkingSet=peak)
    counter = json.loads((work/(key+"-engine.json")).read_text())
    info["engine100ns"] = counter
    result[key] = info
    for phase in ["rest","macro","press","extract","wipe1"]:
        name = f"{key}-{phase}"
        source = work/(name+".csv")
        frames = np.genfromtxt(source,delimiter=",",names=True)
        assert len(frames)==240
        shutil.copyfile(source,raw/source.name)
        row = {k:round(float(frames[k].mean()),6) for k in frames.dtype.names}
        row["p95Ms"] = float(np.percentile(frames["frameMs"],95))
        row["fps"] = float(1000/frames["frameMs"].mean())
        row["maxUpdateGC"] = int(frames["updateGC"].max())
        row["maxFrameGC"] = int(frames["frameGC"].max())
        a,b = [counter[name+"-"+k] for k in ("start","end")]
        row["engine3DMs"] = (b-a)*.0001/260 if b and a and b>a else None
        for field in ("gpuMs","timingGpuMs"):
            if row[field]<=0:
                row[field] = None
        info[phase] = row
        print(name,*[round(row[k] or 0,4) for k in ("frameMs","p95Ms","fps","cpuMs","engine3DMs","updateMs","draws","passes","maxUpdateGC","frameGC")])
(report/"performance.json").write_text(json.dumps(result,indent=2)+"\n")
