"""Encode exact Unity frames, then decode and check the whole output stream."""
import csv
import json
from pathlib import Path
import subprocess
import sys
import cv2
import imageio_ffmpeg
import numpy as np

here = Path(__file__).resolve().parent
work = here.parents[3] / "Game/Logs/A416"
out = here / "video"
out.mkdir(exist_ok=True)
clips = ["tour", "nose", "left", "right", "full", "local", "hard", "soft", "pad"]

def check(key):
    path = out / (key+".mp4")
    with (here / "reports" / (key+".csv")).open() as f:
        trace = list(csv.DictReader(f))
    if "--check" not in sys.argv:
        subprocess.run([imageio_ffmpeg.get_ffmpeg_exe(), "-loglevel", "error", "-y",
            "-framerate", "30", "-start_number", "0", "-i", str(work / key / "%04d.tga"),
            "-frames:v", str(len(trace)), "-an", "-c:v", "libx264", "-threads", "6",
            "-preset", "fast", "-crf", "14", "-pix_fmt", "yuv420p", "-movflags", "+faststart", str(path)],check=True)
    movie = cv2.VideoCapture(str(path))
    assert movie.get(5) == 30
    prev = None
    diff = []
    means = []
    pink = 0
    count = 0
    while True:
        ok, image = movie.read()
        if not ok:
            break
        assert image.shape == (1600,900,3)
        count += 1
        gray = cv2.cvtColor(image,cv2.COLOR_BGR2GRAY)
        means.append(float(gray.mean()))
        pink = max(pink,int(cv2.countNonZero(cv2.inRange(image,(225,0,225),(255,22,255)))))
        if prev is not None:
            diff.append(float(cv2.absdiff(gray,prev).mean()))
        prev = gray
    movie.release()
    assert count == len(trace) and min(means)>25 and max(means)<250 and pink==0
    if key=="tour":
        widths = np.array([float(row["width"]) for row in trace])
        assert abs(np.diff(np.log(widths))).max()<.03
    if key in ("nose","left","right"):
        assert int(trace[-1]["collected"])==int(trace[0]["collected"])+1
        assert int(trace[-1]["score"])==int(trace[0]["score"])+1
    stats = dict(frames=count, seconds=count/30, resolution=[900,1600], fps=30,
                 deltaP50P95Max=np.percentile(diff,[50,95,100]).tolist(),
                 jumpsEndFrame=(np.argsort(diff)[-6:][::-1]+1).tolist(),
                 range=[min(means),max(means)],pink=pink,
                 withRim=sum(r["rim"]=="True" for r in trace),score=int(trace[-1]["score"]),
                 collected=int(trace[-1]["collected"]))
    print(key,stats,flush=True)
    return stats

if __name__=="__main__":
    selection = [s for s in sys.argv[1:] if s in clips] or clips
    result = {k:check(k) for k in selection}
    if selection==clips:
        (here/"reports/video.json").write_text(json.dumps(result,indent=2)+"\n")
