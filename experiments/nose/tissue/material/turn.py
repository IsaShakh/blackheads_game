"""Show a rigid turn about the centre of the Fold shot. Never save the animation rig."""
import argparse
from math import radians
from pathlib import Path
import sys

import bpy
from mathutils import Vector

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from fabric import use_optix


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--folder", type=Path, default=HERE)
    parser.add_argument("--optix", action="store_true")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    if not bpy.app.background:
        parser.error("Use Blender -b")
    folder = args.folder.resolve()
    bpy.ops.wm.open_mainfile(filepath=str(folder / "tissue-fabric.blend"))
    scene = bpy.context.scene
    if args.optix:
        use_optix(scene)
    scene.timeline_markers.clear()
    scene.camera = scene.objects["Fold"]
    cam = scene.camera
    tissue = scene.objects["Tissue"]
    bpy.context.view_layer.update()
    # The camera is shifted. Its centre ray does not coincide with local -Z.
    centre = sum(cam.data.view_frame(scene=scene), Vector()) / 4
    direction = cam.matrix_world.to_3x3() @ centre
    hit, pivot, _, _ = tissue.ray_cast(cam.location, direction.normalized())
    if not hit:
        raise RuntimeError("The fold must be visible at frame centre")
    axis = bpy.data.objects.new("Fold pivot", None)
    scene.collection.objects.link(axis)
    axis.location = pivot
    tissue.parent = axis
    tissue.location = -pivot
    scene.frame_start, scene.frame_end = 1, 49
    for frame, degrees in ((1, -14), (49, 14)):
        axis.rotation_euler.z = radians(degrees)
        axis.keyframe_insert(data_path="rotation_euler", index=2, frame=frame)

    # Check the locked point and clearance from the studio background on every frame.
    for frame in range(1, 50):
        scene.frame_set(frame)
        if (tissue.matrix_world @ pivot - pivot).length > 1e-5:
            raise RuntimeError(f"Pivot moved on frame {frame}")
        if max((tissue.matrix_world @ Vector(c)).y for c in tissue.bound_box) >= 16:
            raise RuntimeError(f"Tissue can touch the backdrop on frame {frame}")
    output = folder / "views" / "turn.mp4"
    output.parent.mkdir(exist_ok=True)
    scene.cycles.samples = 32
    scene.render.fps = 24
    scene.render.resolution_x = scene.render.resolution_y = 720
    scene.render.use_persistent_data = True
    scene.render.image_settings.media_type = "VIDEO"
    scene.render.ffmpeg.format = "MPEG4"
    scene.render.ffmpeg.codec = "H264"
    scene.render.ffmpeg.constant_rate_factor = "HIGH"
    scene.render.use_file_extension = False
    scene.render.filepath = str(output)
    if "FINISHED" not in bpy.ops.render.render(animation=True):
        raise RuntimeError("Turn render failed")
    print("RESULT", output, "pivot mm", tuple(pivot))


if __name__ == "__main__":
    main()
