"""Generate new stills and continuous renders with the A4.1.4 rig."""

from pathlib import Path
import sys
import bpy

root = Path(__file__).resolve().parent
sys.path.insert(0, str(root))
sys.dont_write_bytecode = True
from studio import render, setup, fixed
import motion

motion.HERE = root
for tag in sys.argv[sys.argv.index("--") + 1 :]:
    bpy.ops.wm.open_mainfile(filepath=str(root / "game.blend"))
    scene = bpy.context.scene
    if tag in motion.CLIPS:
        setup(scene)
        fixed(scene)
        motion.record(scene, tag, False)
    else:
        render(
            scene,
            [tag]
            + (
                ["pathL", "pathR"]
                if tag.startswith("rake")
                else ["tip", "wingL", "cheekL", "sideR"]
                if tag == "coarse"
                else []
            ),
        )
    print("RESULT PASS", tag, flush=True)
