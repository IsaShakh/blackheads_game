"""Compare original pixels at native resolution. No retouch or resampling."""
from pathlib import Path
import cv2
import json
import numpy as np

here = Path(__file__).resolve().parent
game = here.parent/"game"
skin = here.parent/"skin"

def stats(path):
    x = cv2.imread(str(path),0).astype(float)
    return dict(shape=list(x.shape),mean=x.mean(),highpassRms=(x-cv2.GaussianBlur(x,(0,0),3)).std())

pairs = {}
for path in sorted((here/"macro").glob("*.png")):
    game_path = game/"views"/path.name
    skin_path = skin/"views"/path.name
    if path.stem.startswith("edge"):
        game_path = game/"review/edge"/("game"+path.name[4:])
        skin_path = game/"review/edge"/("source"+path.name[4:])
    # The larger under-eye, malar and nostril plates have a different field in Cycles.
    if path.stem.startswith(("under","malar","lining")):
        continue
    if game_path.exists() and skin_path.exists():
        a,b,c = stats(skin_path),stats(game_path),stats(path)
        assert b["shape"]==c["shape"]
        pairs[path.stem] = dict(skin=a,game=b,unity=c,rmsRatio=c["highpassRms"]/b["highpassRms"])

quality = {}
for path in sorted((here/"local").glob("*.png")):
    a = cv2.imread(str(path))
    b = cv2.imread(str(here/"full"/path.name))
    assert a.shape==b.shape==(1600,900,3)
    d = cv2.absdiff(a,b)
    quality[path.stem] = dict(mae=d.mean(),p99=float(np.percentile(d,99)),maximum=int(d.max()))
for path in here.glob("*/*.png"):
    x = cv2.imread(str(path))
    assert x is not None and x.std()>1, path
    # The signed gradient debug view intentionally spans magenta.
    if path.stem!="relief":
        assert not cv2.countNonZero(cv2.inRange(x,(225,0,225),(255,22,255))),path
print(len(pairs),"matched views",quality)
(here/"reports/quality.json").write_text(json.dumps(dict(macro=pairs,fullLocal=quality),indent=2)+"\n")
