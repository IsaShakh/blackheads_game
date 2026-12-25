"""Only the visible band of the approved five-point vellus curves, in local metres."""
from pathlib import Path
import bpy
import numpy as np
from mathutils import Matrix

here = Path(__file__).resolve().parent
bpy.ops.wm.open_mainfile(filepath=str(here.parent / "skin/skin.blend"), load_ui=False)
obj = bpy.context.scene.objects["Vellus"]
assert obj.matrix_world == Matrix.Identity(4)
hair = obj.data
n = len(hair.curves)
assert n == 29000 and len(hair.points) == n * 5
p = np.empty((n, 5, 3), "f")
w = np.empty((n, 5), "f")
hair.attributes["position"].data.foreach_get("vector", p.ravel())
hair.attributes["radius"].data.foreach_get("value", w.ravel())
x, y, z = p[:, 0].T
active = (y < 49) & (np.abs(x) < 65) & (z > -25) & (z < 26)
data = np.concatenate((p[active][:, :, [0,2,1]], w[active,:,None]), axis=2)
assert np.isfinite(data).all() and (data[:,:,3]>0).all()
cache = here.parents[3] / "Game/Logs/A416"
cache.mkdir(parents=True, exist_ok=True)
(data*.001).astype("<f4").tofile(cache / "vellus.bin")
print("Local curves",len(data))
