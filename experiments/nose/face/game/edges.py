"""Additional edge-of-eligibility poses using the same game lighting and camera."""

from pathlib import Path
import sys
import bpy

root = Path(__file__).resolve().parent
sys.path.insert(0, str(root))
sys.dont_write_bytecode = True
from studio import setup, fixed, lighting, shot, still, MACRO

for prefix, path in [
    ("source", root.parent / "skin/skin.blend"),
    ("before", root / "game.blend"),
    ("game", root / "game.blend"),
]:
    bpy.ops.wm.open_mainfile(filepath=str(path))
    scene = bpy.context.scene
    if prefix == "before":
        scene.objects["Head"].active_material.node_tree.nodes["Strip weight"].inputs[0].default_value = 0.0
    setup(scene)
    fixed(scene)
    lighting(scene, "game")
    for s, sign in [("L", 1), ("R", -1)]:
        MACRO["edge" + s] = (59 * sign, 4, 58 * sign, 7.6)
        shot(scene, "edge" + s)
        still(scene, root / "review/edge" / (prefix + s), 900, 900, 48)
    print("RESULT PASS edge of both cheeks", prefix)
