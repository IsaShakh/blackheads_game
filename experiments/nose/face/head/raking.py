"""Surface inspection under fixed oblique light. Never save the input scene."""
import argparse
from pathlib import Path
import sys
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent


def scan(head):
    """Measure changes in slope using equally spaced samples on the skin."""
    tree = BVHTree.FromObject(head, bpy.context.evaluated_depsgraph_get())
    probes = [(8, 39), (12, 35), (17, 24), (28, 5), (35, 8), (41, 12), (47, -8),
              (44, 16), (47, 21), (48, 34), (52, 38), (56, 27)]
    for x, z in probes:
        depths = [tree.ray_cast((side*x, -60, z), (0, 1, 0))[0].y for side in (-1, 1)]
        print('Depth at |X|, Z', (x, z), 'mean -Y in mm', round(-sum(depths)/2, 3))
    for name, lo, hi, bottom, top in [
            ('cheek', 22, 53, -18, 19), ('root', -14, 14, 31, 55),
            ('temple', 45, 57, 18, 45)]:
        for side in ([1, -1] if lo > 0 else [1]):
            grid = [[tree.ray_cast((side*x, -60, z), (0, 1, 0))[0].y
                     for x in range(lo, hi+1)] for z in range(bottom, top+1)]
            y = np.array(grid)
            dz, dx = np.gradient(y)
            normal = np.stack((dx, -np.ones_like(dx), dz), axis=-1)
            normal /= np.linalg.norm(normal, axis=-1, keepdims=True)
            a = normal[1:-1, 1:-1]
            angles = []
            for b in (normal[2:, 1:-1], normal[1:-1, 2:]):
                angles.append(np.rad2deg(np.arccos(np.clip(np.sum(a*b, axis=-1), -1, 1))))
            print(name, side, 'change of normal per mm, degrees p50/p95/maximum',
                  np.percentile(angles, (50, 95, 100)).round(2), flush=True)


def inspect():
    parser = argparse.ArgumentParser()
    parser.add_argument('--optix', action='store_true')
    parser.add_argument('--set', choices=['before', 'after', 'trial'], default='after')
    parser.add_argument('--size', type=int, default=1280)
    args = parser.parse_args(sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else [])
    scene = bpy.context.scene
    scan(scene.objects['Head'])
    dest = HERE/'preview'/'raking'/args.set
    dest.mkdir(parents=True, exist_ok=True)
    if args.optix:
        prefs = bpy.context.preferences.addons['cycles'].preferences
        prefs.compute_device_type = 'OPTIX'
        devices = prefs.get_devices_for_type('OPTIX')
        assert any(d.type == 'OPTIX' for d in devices)
        for device in devices:
            device.use = device.type == 'OPTIX'
        scene.cycles.device = 'GPU'
    scene.render.resolution_x = args.size
    scene.render.resolution_y = args.size*3//4
    scene.cycles.samples = 24
    scene.render.use_persistent_data = True
    for ob in scene.objects:
        if ob.type == 'LIGHT':
            ob.hide_render = ob.name not in {'Softbox', 'Fill'}
    fill = scene.objects['Fill']
    fill.location = (-305, -270, 83)
    fill.rotation_euler = (Vector((0, 0, 17))-fill.location).to_track_quat('-Z', 'Y').to_euler()
    fill.data.energy = 1020000
    key = scene.objects['Softbox']
    key.data.size = 176
    key.data.energy = 3910000
    key.location = (315, -176, 159)
    key.rotation_euler = (Vector((0, 0, 17))-key.location).to_track_quat('-Z', 'Y').to_euler()
    scene.world.node_tree.nodes['Background'].inputs['Strength'].default_value = 1.65
    for frame in (1, 20):
        scene.frame_set(frame)
        cam = scene.camera
        cam.data.lens = 145
        cam.data.shift_y = .036
        cam.data.shift_x = .026 if frame == 20 else 0
        scene.render.filepath = str(dest/(cam.name+'.png'))
        assert 'FINISHED' in bpy.ops.render.render(write_still=True)


if __name__ == '__main__':
    inspect()
