"""Regional checks supplement head/check.py. Read the actual MP4 in display space."""
from hashlib import sha256
import json
from pathlib import Path
import subprocess
import sys

import bpy
import numpy as np
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
HEAD = HERE.parent/'head'
sys.dont_write_bytecode = True
sys.path[:0] = [str(HERE), str(HEAD)]
from render import DISTANCE, LAST, STEP, TARGET
from check import array
from fit import report
from raking import scan


def local_surface(mesh):
    """Check all triangle fans, including neighbours excluded by the BVH test."""
    assert not mesh.has_custom_normals and mesh.calc_smooth_groups()[1] == 1
    xyz = array(mesh.vertices, 'co', 3, 'f').astype(float)
    normals = array(mesh.vertices, 'normal', 3, 'f').astype(float)
    triangles = array(mesh.loop_triangles, 'vertices', 3)
    x, y, z = xyz.T
    region = (abs(x) >= 13) & (abs(x) <= 64) & (y < 65) & (z >= -21) & (z <= 22)
    region |= (abs(x) >= 6) & (abs(x) < 14) & (y < 4) & (z > 9) & (z <= 31)
    triangles = triangles[region[triangles].any(axis=1)]
    turns = np.zeros(len(xyz))
    for indices in (triangles, np.roll(triangles, 1, 1), np.roll(triangles, 2, 1)):
        i, j, k = indices[region[indices[:, 0]]].T
        n = normals[i]
        a, b = xyz[j]-xyz[i], xyz[k]-xyz[i]
        # Signed angle of two successive rays projected into the tangent plane.
        cross = np.sum(n*np.cross(a, b), axis=1)
        dot = np.sum(a*b, axis=1) - np.sum(a*n, axis=1)*np.sum(b*n, axis=1)
        assert np.all(cross > 0), 'Folded or collapsed triangle fan'
        np.add.at(turns, i, np.arctan2(cross, dot))
    assert np.allclose(turns[region], 2*np.pi, rtol=0, atol=1e-5), 'Non-unit winding'

    # Compare polygon normals across the actual shared edge, not screen pixels.
    edges = array(mesh.edges, 'vertices', 2)
    mids = xyz[edges].mean(axis=1)
    x, y, z = mids.T
    ids = array(mesh.loops, 'edge_index')
    face_normals = array(mesh.polygons, 'normal', 3, 'f')
    square = sum(np.bincount(ids, np.repeat(v, 4))**2 for v in face_normals.T)
    angles = np.rad2deg(np.arccos(np.clip(square/2-1, -1, 1)))
    stats = {'vertex_fans': int(region.sum())}
    for side, sign in [('right', -1), ('left', 1)]:
        u = sign*x
        stats[side] = {}
        for name, mask in [
            ('alar', (u >= 14) & (u < 21) & (y < 1) & (z >= -15) & (z <= 9)),
            ('sidewall', (u >= 9) & (u < 21) & (y < 4) & (z > 9) & (z <= 21)),
            ('upper_bridge', (u >= 6) & (u < 14) & (y < 4) & (z > 21) & (z <= 31)),
            ('cheek', (u >= 21) & (u <= 55) & (y < 32) & (abs(z) <= 18)),
            ('lateral', (u > 48) & (y >= 32) & (y < 65) & (abs(z) <= 18)),
        ]:
            values = angles[mask]
            stats[side][name] = {
                'edges': len(values),
                'degrees_p95_max': np.percentile(values, [95, 100]).round(3).tolist(),
                'max_at_mm': mids[mask][values.argmax()].round(3).tolist(),
            }
    return stats


def landmarks(tree):
    """Paired frontal rays for asymmetry. Add oblique probes inside both grooves."""
    points = []
    for side in (-1, 1):
        for z in range(-14, 17, 2):
            for x in range(14, 51):
                p = tree.ray_cast((side*x, -60, z), (0, 1, 0))[0]
                assert p is not None
                points.append(tuple(p))
            for u in np.arange(4, 17, .5):
                # Parallel view from 45 degrees. u is lateral screen distance in mm.
                p = tree.ray_cast((side*(60+u*np.sqrt(2)), -60, z), (-side, 1, 0))[0]
                assert p is not None
                points.append(tuple(p))
    depth = {}
    for x, z in ((20, -8), (28, 5), (41, 12), (47, -8)):
        depth[f'{x},{z}'] = [round(-tree.ray_cast((sign*x, -60, z), (0, 1, 0))[0].y, 4)
                            for sign in (-1, 1)]
    return np.array(points), depth


def project(points, frame):
    a = np.radians(-90 + STEP*frame)
    forward = np.array([-np.sin(a), np.cos(a), 0])
    right = np.array([np.cos(a), np.sin(a), 0])
    camera = np.array(TARGET) - DISTANCE*forward
    rays = points-camera
    scale = (1440*90/36)/(rays@forward)
    x = np.rint(719.5 + scale*(rays@right)).astype(int)
    y = np.rint(419.5 - scale*rays[:, 2]).astype(int)
    return camera, forward, right, rays, x, y


def foreground(tree, point, frame):
    """Count pixels in a 3x3 window that hit skin >1 mm nearer than the probe."""
    camera, forward, right, rays, x, y = project(point[None, :], frame)
    distances = []
    for dx in (-1, 0, 1):
        for dy in (-1, 0, 1):
            direction = 3600*forward + (x[0]+dx-719.5)*right
            direction[2] += 419.5-y[0]-dy
            hit = tree.ray_cast(camera, direction)[3]
            if hit is not None:
                distances.append(hit)
    return int(np.sum(np.array(distances) < np.linalg.norm(rays[0])-1))


def sample(tree, points, frame, image):
    """Track fixed surface points only while visible from the orbit camera."""
    h, w = image.shape
    camera, _, _, rays, x, y = project(points, frame)
    result = np.full(len(points), np.nan)
    for i in np.flatnonzero((x >= 1) & (x < w-1) & (y >= 1) & (y < h-1)):
        hit, normal, _, distance = tree.ray_cast(camera, rays[i])
        if hit is None or np.linalg.norm(points[i]-hit) > .02:
            continue
        if np.dot(normal, rays[i]) > -.2*distance:
            continue  # avoid uncertain samples at a grazing angle
        result[i] = image[y[i]-1:y[i]+2, x[i]-1:x[i]+2].mean()
    return result


def playback(tree, ffmpeg):
    points, depth = landmarks(tree)
    source = HERE/'turn.mp4'
    stills = {40: 'right60', 60: 'right45', 120: 'front', 180: 'left45', 200: 'left60'}
    errors = {}
    command = [ffmpeg, '-v', 'error', '-xerror', '-i', str(source), '-fps_mode', 'passthrough',
               '-f', 'rawvideo', '-pix_fmt', 'gray', '-']
    values = []
    previous = None
    with subprocess.Popen(command, stdout=subprocess.PIPE) as stream:
        for i in range(LAST+1):
            data = stream.stdout.read(1440*840)
            assert len(data) == 1440*840 and data != previous, ('Missing/duplicate frame', i)
            previous = data
            image = np.frombuffer(data, 'u1').reshape(840, 1440)
            if i in stills:
                # Check that the animation actually passes the five named cameras.
                path = HERE/'views'/(stills[i]+'.png')
                still = subprocess.check_output([ffmpeg, '-v', 'error', '-i', str(path),
                    '-vf', 'scale=1440:840', '-f', 'rawvideo', '-pix_fmt', 'gray', '-'])
                ref = np.frombuffer(still, 'u1').reshape(image.shape)
                mae = np.abs(image.astype(float)-ref).mean()
                assert mae < 3, ('Camera or lighting mismatch', i, mae)
                errors[stills[i]] = round(float(mae), 3)
            values.append(sample(tree, points, i, image))
        assert not stream.stdout.read(1) and stream.wait() == 0
    values = np.array(values)
    assert np.isfinite(values).any(axis=1).all()
    stats = {'frames': len(values), 'depth_mm_right_left': depth, 'still_mae': errors}
    x, y, z = points.T
    for side, sign in [('right', -1), ('left', 1)]:
        u = sign*x
        stats[side] = {}
        for name, mask in [('alar', (u >= 15) & (u <= 22) & (z >= -12) & (z <= 6)),
                           ('cheek', (u >= 23) & (u <= 50))]:
            delta = np.abs(np.diff(values[:, mask], axis=0))
            i, j = np.unravel_index(np.nanargmax(delta), delta.shape)
            # Report the near side separately: on the far side the 3x3 window
            # can straddle the nose silhouette even if its centre is visible.
            angles = -90 + STEP*(np.arange(LAST)+.5)
            near = delta[(sign*angles > 0) & (sign*angles < 60)]
            stats[side][name] = {
                'visible_pairs': int(np.isfinite(delta).sum()),
                'delta_p95_p99_max': np.nanpercentile(delta, [95, 99, 100]).round(2).tolist(),
                'near_0_to_60_p95_p99_max': np.nanpercentile(near, [95, 99, 100]).round(2).tolist(),
                'max_at_mm': points[mask][j].round(3).tolist(),
                'max_between_frames': [int(i), int(i+1)],
                'foreground_pixels_at_max': [foreground(tree, points[mask][j], k) for k in (i, i+1)],
            }
    return stats


def main():
    hashes = {}
    for name in ('head.blend', 'portrait.blend'):
        hashes[name] = sha256((HEAD/name).read_bytes()).hexdigest()
    assert hashes['head.blend'] == '8567ae9a1da77b2bd8167180a4e2d766db632f5277266764826ac6f874033095'
    assert hashes['portrait.blend'] == '1f2c1be2deabaf3d54c60ea7699365b6ae4a1cad8c231edf3c79b89d4ef21d98'
    assert Path(bpy.data.filepath).resolve() == HEAD/'head.blend'
    objects = bpy.context.scene.objects
    geometry = local_surface(objects['Head'].data)
    fit = report(*(objects[n].data for n in ('Head', 'Globe.L', 'Globe.R')))
    scan(objects['Head'])
    tree = BVHTree.FromObject(objects['Head'], bpy.context.evaluated_depsgraph_get())
    metrics = dict(sha256=hashes, surface=geometry,
                   arch_mae_px=fit['front']['scores']['arch']['mae'],
                   far_cheek_mae_px=fit['aligned']['scores']['far']['mae'],
                   motion=playback(tree, sys.argv[sys.argv.index('--')+1]))
    data = json.dumps(metrics, ensure_ascii=False, indent=2, allow_nan=False)
    (HERE/'cache').mkdir(exist_ok=True)
    (HERE/'cache'/'audit.json').write_text(data+'\n', encoding='utf-8', newline='\n')
    print(data)
    print('RESULT PASS')


if __name__ == '__main__':
    main()
