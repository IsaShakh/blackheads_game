"""Recheck both sampling directions, the actual staged files and mip-zero ownership."""
from pathlib import Path
import sys
import json
import hashlib
import cv2
import numpy as np

here = Path(__file__).resolve().parent
game = here.parent / "game"
sys.path.insert(0, str(game))
import common
import measure

work = here.parents[3] / "Game/Logs/A416"
assets = here.parents[3] / "Game/Assets/Blackheads/Face/Variant02"
common.cache = measure.cache = work
common.reports = here / "reports"
for path in [*game.glob('maps/*.png'), *game.glob('export/*')]:
    assert path.read_bytes() == (assets / path.name).read_bytes(), path
m = np.load(work / "mesh.npz")
np.savez(work / "final.npz", v=m["v"], t=m["t"])
ref = np.load(work / "Head.npz")
sha = hashlib.sha256(ref["v"].tobytes() + ref["t"].tobytes()).hexdigest()
assert sha == json.loads((game / "reports/source.json").read_text())["skin"]["sha"]
r = {"source": sha, "vertices": len(ref["v"])}
for a, b in [("final", "Head"), ("Head", "final")]:
    sample = measure.compare(a, b, a)
    r[a] = {k: v["mm"]["maximum"] for k, v in sample.items()
            if k.startswith(("nose", "wing", "fold", "join", "cheek"))}
    assert max(r[a].values()) < .019
common.report("geometry", r)
owner, reason = np.fromfile(assets / "Eligibility.bytes", np.uint8).reshape(2, -1)
raw = [cv2.imread(str(assets / (n+".png")), 0 if n != "Zones" else 1)
       for n in [*common.zones, "Exclude", "Zones"]]
uv = m["uv"].astype(float)
points = .95 * uv + .05 * uv.mean(1, keepdims=True)
x, y = (points * 4096).astype(int).transpose(2, 0, 1)
samples = np.array([a[4095-y, x] for a in raw[:4]]) >= 128
inside = samples[:3].sum(0) == 1
visible = (raw[4][4095-y,x,2] >= 128) & ~samples[3] & inside
match = (1 + samples[:3].argmax(0)) == owner[:,None]
accepted = visible & match & (owner[:,None] > 0) & (reason[:,None] == 0)
assert not accepted[reason != 0].any()
common.report("boundaries", dict(samples=visible.size, wrongOwner=int((visible & ~match & (owner[:,None]>0)).sum()),
    unsafePngOnly=int((visible & (reason[:,None]>0)).sum()), accepted=int(accepted.sum()),
    unsafeAccepted=int(accepted[reason != 0].sum()), owners=np.bincount(owner)))
