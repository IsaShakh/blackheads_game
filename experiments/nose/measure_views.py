"""Estimate screen-space agreement, separately from the geometric import tests."""
import argparse
from pathlib import Path
import sys

import bpy
from bpy_extras.object_utils import world_to_camera_view
import numpy as np

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from build import ANGLES
from check_scene import TARGETS


def read(path):
    image = bpy.data.images.load(str(path), check_existing=False)
    try:
        image.colorspace_settings.name = "Non-Color"
        if tuple(image.size) != (1024, 1024):
            raise ValueError(f"Expected 1024 × 1024 at {path}")
        data = np.empty(1024 * 1024 * 4, dtype=np.float32)
        image.pixels.foreach_get(data)
        return data.reshape(1024, 1024, 4)[:, :, :3]
    finally:
        bpy.data.images.remove(image)


def cap_center(image, point):
    # Pixels and camera projections both start at the lower left. Use the dark
    # cap's local contrast, since the studio lighting differs between engines.
    x, y = np.floor(point).astype(int)
    patch = image[y-14:y+15, x-14:x+15, 0]
    dark, skin = np.percentile(patch, (2, 50))
    if skin - dark < .08:
        return None
    v, u = np.nonzero(patch < (dark + skin) / 2)
    return np.array([x-14 + u.mean() + .5, y-14 + v.mean() + .5])


def left_edge(image):
    foreground = np.max(np.abs(image - image[0, 0]), axis=-1) > 5/255
    return foreground.argmax(axis=1)


def measure(scene, folder):
    for frame, angle in enumerate(ANGLES, 1):
        scene.frame_set(frame)
        reference = read(HERE / f"views/pores-{angle:02d}.png")
        unity = read(folder / f"unity-{angle:02d}.tga")
        if angle:  # Only side views have a background to the left.
            diff = np.abs(left_edge(reference) - left_edge(unity))
            print(f"{angle}° left outline, max {diff.max()} px")
        for name in TARGETS:
            p = scene.objects[name].matrix_world.translation
            point = np.array(world_to_camera_view(scene, scene.camera, p))[:2] * 1024
            a, b = cap_center(reference, point), cap_center(unity, point)
            delta = "unresolved" if a is None or b is None else f"{np.linalg.norm(a-b):.3f} px"
            print(f"{angle}° {name} estimated center shift {delta}")


if __name__ == "__main__":
    if not bpy.app.background or not bpy.data.filepath:
        raise RuntimeError("Run in background with nose.blend")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--views", type=Path, default=HERE.parents[1] / "Game/Logs/A05")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    measure(bpy.context.scene, args.views.resolve())
