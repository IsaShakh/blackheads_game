"""Dress the actual reimported mesh in the original review scene."""

from pathlib import Path
import sys
import bpy

root = Path(__file__).resolve().parent
sys.path.insert(0, str(root))
sys.dont_write_bytecode = True
from studio import setup, fixed, lighting, shot, still
from check_export import RESTORE

bpy.ops.wm.open_mainfile(filepath=str(root / "game.blend"))
scene = bpy.context.scene
head = scene.objects["Head"]
old = head.data
mat = head.active_material
previous = set(scene.objects)
units = scene.unit_settings.scale_length
scene.unit_settings.scale_length = 1
assert "FINISHED" in bpy.ops.wm.fbx_import(filepath=str(root / "export/Face02.fbx"), use_anim=False)
bpy.context.view_layer.update()
extra = set(scene.objects) - previous
assert {o.name for o in extra} == {"Face02", "ScaleA", "ScaleB"}
obj = scene.objects["Face02"]
m = obj.data
m.transform(RESTORE @ obj.matrix_world)
m.update()
assert max((a.co - b.co).length for a, b in zip(m.vertices, old.vertices, strict=True)) < 0.001
assert len(m.uv_layers) == 1
m.uv_layers[0].name = "Surface"
head.data = m
m.materials.clear()
m.materials.append(mat)
for o in extra:
    bpy.data.objects.remove(o, do_unlink=True)
scene.unit_settings.scale_length = units
setup(scene)
fixed(scene)
lighting(scene, "game")
for name in ["tip", "cheekL"]:
    shot(scene, name)
    still(scene, root / "review/import" / name, 900, 900, 48)
print("RESULT PASS FBX portraits")
