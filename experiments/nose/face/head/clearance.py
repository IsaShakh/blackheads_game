"""Audit fibre centre lines against the saved head and inspect the tie."""
import bpy
import numpy as np
from mathutils.bvhtree import BVHTree


def paths(obj):
    co = obj.data.attributes['position'].data
    xyz = np.empty((len(co), 3), 'f')
    co.foreach_get('vector', xyz.ravel())
    return xyz.reshape(len(obj.data.curves), -1, 3)


def penetrations(tree, curves):
    delta = np.diff(curves, axis=1)
    lengths = np.linalg.norm(delta, axis=2)
    cast = tree.ray_cast
    hits = []
    for i, (p, d, length) in enumerate(zip(curves, delta, lengths)):
        for j, dist in enumerate(length):
            if dist < .00001:
                continue
            pos, normal, _, _ = cast(p[j], d[j], float(dist))
            if normal is None:
                continue
            if normal.dot(d[j]) < 0:
                hits.append((i, j, *pos))
            else:
                # A root can emerge and then re-enter within one segment.
                # A reverse ray checks the last hit as well as the first.
                last, n, _, _ = cast(p[j+1], -d[j], float(dist))
                if n is not None and n.dot(d[j]) < 0:
                    hits.append((i, j, *last))
    return np.array(hits)


def signed_distances(tree, points):
    for p in points:
        near, normal, _, dist = tree.find_nearest(p)
        yield dist if normal.dot(p-near) >= 0 else -dist


def check_globe(tree, globe):
    """Test fibres reaching the globe's bounding box, including embedded roots."""
    bounds = np.array(globe.bound_box)
    count = 0
    for obj in bpy.context.scene.objects:
        if obj.type != 'CURVES':
            continue
        co = paths(obj)
        mask = ((co.min(axis=1) <= bounds.max(axis=0)) &
                (co.max(axis=1) >= bounds.min(axis=0))).all(axis=1)
        if not mask.any():
            continue
        nearby = co[mask]
        assert min(signed_distances(tree, nearby[:, 0])) > 0, obj.name
        assert not len(penetrations(tree, nearby)), obj.name
        count += len(nearby)
    print('PASS globe clearance', globe.name, count, 'nearby fibres')


def hair_report(tree, strict=True):
    knots = []
    count, total, buried = 0, 0, 0
    for name in ('Part -1', 'Nape -1', 'Part 1', 'Nape 1', 'Ponytail', 'Elastic',
                 'Down -1', 'Down 1', 'Temple -1', 'Temple 1', 'Fringe -1', 'Fringe 1', 'Brows', 'Lashes', 'Vellus'):
        co = paths(bpy.data.objects[name])
        if name.startswith(('Part', 'Nape')):
            knots.append(co[:, -1])
        if name == 'Ponytail':
            assert np.array_equal(co[:, 0], np.concatenate(knots))
            print('PASS continuous tie', len(co), flush=True)
        if name not in {'Elastic', 'Ponytail'}:
            roots = np.fromiter(signed_distances(tree, co[:, 0]), float)
            print(name, 'root range (mm)', roots.min(), roots.max(),
                  'detached (>1 micron)', (roots > .001).sum(), flush=True)
            if strict:
                assert roots.max() <= .001, (name, 'detached roots')
        tips = np.fromiter(signed_distances(tree, co[:, -1]), float)
        buried += int((tips < -.001).sum())
        if tips.min() < -.001:
            print(name, 'buried ends', (tips < -.001).sum(), 'deepest', tips.min())
        hits = penetrations(tree, co)
        total += len(co)*(co.shape[1]-1)
        if len(hits):
            count += len(hits)
            print(name, len(hits), 'crossings', len(set(hits[:, 0])), 'fibres',
                  'segments', np.unique(hits[:, 1], return_counts=True),
                  'examples', hits[::max(1, len(hits)//3), :].round(1), flush=True)
        else:
            print('PASS clearance', name, flush=True)
    print('Inward crossings / segments', count, total, flush=True)
    print('Buried fibre ends (>1 micron)', buried, flush=True)
    if strict:
        assert not count and not buried


if __name__ == '__main__':
    head = bpy.data.objects['Head']
    hair_report(BVHTree.FromObject(head, bpy.context.evaluated_depsgraph_get()), False)
