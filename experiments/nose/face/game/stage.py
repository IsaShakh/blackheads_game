"""Prepare the comparison stream. Optional explicit copy to the isolated Unity folder."""

from pathlib import Path
import numpy as np
import sys
import shutil

root = Path(__file__).resolve().parent
cache = root / "cache"
target = root.parents[3] / "Game/Assets/Blackheads/Face/Variant02"
a = np.load(cache / "mesh.npz")
t = a["t"]


def axis(v):
    return v[:, :, [0, 2, 1]]


stream = np.concatenate([axis(a["v"][t]) * 0.001, axis(a["n"]), a["uv"], axis(a["tangent"])], axis=2)
stream.astype("<f4").tofile(cache / "corners.bin")
if "--copy" in sys.argv:
    target.mkdir(exist_ok=True)
    for f in [
        root / "export/Face02.fbx",
        root / "export/Eligibility.bytes",
        root / "export/Anchors.json",
        *sorted((root / "maps").glob("*.png")),
    ]:
        p = target / f.name
        same = p.exists() and (
            p.read_text() == f.read_text() if f.suffix == ".json" else p.read_bytes() == f.read_bytes()
        )
        if p.exists() and not same and "--update" not in sys.argv:
            raise FileExistsError(p)
        if not same:
            shutil.copyfile(f, p)
