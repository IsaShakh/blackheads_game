"""Verify the reopened scene against both approved files and an independent build."""
from hashlib import sha256
from pathlib import Path
import json
import sys
import bpy
import numpy as np

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.dont_write_bytecode = True
from render import HEAD, NOSE, setup
from compare_studio import studio
from fields import LAYERS, read
from check import array, geometry, compare_builds, audit_portrait

EXPECTED = 'c674b92ee01f76f5d6857b4909dfce8d986646db7fc28c9e89f0b1e96e8b5954'


def graph(tree):
    def value(inp):
        if not hasattr(inp, 'default_value'):
            return None
        v = inp.default_value
        return list(v) if hasattr(v, '__iter__') or hasattr(v, '__len__') else v

    nodes = [(n.name, n.bl_idname, [getattr(n, key, None) for key in
              ('operation', 'feature', 'layer_name', 'subsurface_method', 'noise_dimensions')],
              [(i.identifier, value(i)) for i in n.inputs if not i.is_linked]) for n in tree.nodes]
    links = sorted((l.from_node.name, l.from_socket.identifier, l.to_node.name, l.to_socket.identifier)
                   for l in tree.links)
    assert all(l.is_valid for l in tree.links)
    return sha256(json.dumps([sorted(nodes), links]).encode()).hexdigest()


def snapshot(path):
    assert 'FINISHED' in bpy.ops.wm.open_mainfile(filepath=str(path))
    scene = bpy.context.scene
    audit_portrait(scene)
    assert not bpy.data.libraries and not bpy.data.images.get('Albedo.png')
    hashes = {}
    for o in scene.objects:
        if o.type not in ('MESH', 'CURVES'):
            continue
        data = o.data
        digest = sha256()
        if o.type == 'MESH':
            assert not o.modifiers and not data.shape_keys
            for block in (*geometry(data), array(data.polygons, 'loop_start')):
                digest.update(block)
            if o.name == 'Head':
                assert digest.hexdigest() == EXPECTED
            digest.update(array(data.polygons, 'material_index'))
        else:
            digest.update(array(data.attributes['position'].data, 'vector', 3, 'f'))
            digest.update(array(data.attributes['radius'].data, 'value', 1, 'f'))
            digest.update(array(data.curve_offset_data, 'value'))
        digest.update(np.asarray(o.matrix_world, 'f').tobytes())
        hashes[o.name] = digest.hexdigest()
    mesh = scene.objects['Head'].data
    for name in ['Zones', 'Pigment', 'Relief']:
        hashes[name] = sha256(read(mesh, name)).hexdigest()
    # Compare the actual portrait series after applying the same sampling
    # overrides as render.py, including the animated studio for every marker.
    first = scene.frame_current
    setup(scene)
    scene.cycles.samples = 96
    settings = studio(scene)
    scene.frame_set(first)
    hashes['portrait_studio'] = sha256(json.dumps(settings, sort_keys=True).encode()).hexdigest()
    if path == HEAD/'portrait.blend':
        return hashes, None
    mat = scene.objects['Head'].active_material
    group = mat.node_tree.nodes['Skin'].node_tree
    assert {l.from_socket.name for l in group.links if l.from_node.type == 'TEX_COORD'} == {'Object'}
    assert not any(n.type in {'TEX_IMAGE', 'CAMERA', 'UVMAP', 'LIGHT_PATH'} for n in group.nodes)
    return hashes, [graph(mat.node_tree), graph(group)] + [sha256(read(mesh, k)).hexdigest() for k in LAYERS]


def inspect(mesh):
    ranges = {}
    for name, keys in LAYERS.items():
        data = read(mesh, name)
        assert np.isfinite(data).all() and data.min() >= 0 and data.max() <= 1.00001
        ranges[name] = {k: [round(float(c.min()), 5), round(float(c.max()), 5)]
                        for k, c in zip(keys, data.T)}
    mask = read(mesh, 'Margin')
    follicle = read(mesh, 'Follicle')
    film = read(mesh, 'Film')
    exclusion = {}
    for channel, label in enumerate(LAYERS['Margin'][:3]):
        ids = mask[:, channel] == 1
        assert ids.any() and not follicle[ids, 1:].any() and not film[ids, 1].any()
        exclusion[label] = int(ids.sum())

    xyz = geometry(mesh)[0]
    x, y, z = xyz.T
    result = {}
    for sign, side in [(-1, 'right'), (1, 'left')]:
        # Follow a row of exposed skin just above the nostril rim.
        path = []
        for u in range(0, 57, 2):
            hit, p, _, index = bpy.context.scene.objects['Head'].ray_cast((u*sign, -60, 4), (0, 1, 0))
            assert hit
            ids = list(mesh.polygons[index].vertices)
            row = np.r_[follicle[ids].mean(axis=0), film[ids].mean(axis=0)]
            path.append([u]+[round(float(v), 4) for v in row])
        track = np.array(path)
        for col in [1, 2, 3, 4, 6]:
            assert track[0, col] > track[16, col] > track[-1, col], (side, col, track[:, col])
        result[side] = path

    a, b = array(mesh.edges, 'vertices', 2).T
    band = (abs(x) < 57) & (y < 39) & (z > 0) & (z < 12) & (mask[:, 3] == 1)
    ids = band[a] & band[b]
    a, b = a[ids], b[ids]
    values = np.c_[follicle, film]
    jumps = np.abs(values[a]-values[b])
    maxima = jumps.max(axis=0)
    assert np.max(maxima) < .1, maxima
    return dict(extrema=ranges, excluded_vertices=exclusion,
                transition_edges=len(a), max_edge_change=maxima.astype(float).round(5).tolist(),
                columns=['abs_x_mm', *LAYERS['Follicle'], *LAYERS['Film']], profiles=result)


def tip_samples(head):
    # A grid of actual front hits also visible at both oblique angles on the tip.
    offsets = np.arange(-380, 381, 5)
    y = np.empty((len(offsets), len(offsets)), 'f')
    for j, v in enumerate(offsets):
        for i, u in enumerate(offsets):
            ok, pos, normal, _ = head.ray_cast((u*7.6/900, -65, 1-v*7.6/900), (0, 1, 0))
            assert ok and normal.y < -.65
            y[j, i] = pos.y
    return y


def turn_points():
    """Reproject skin landmarks for the decoded turn. Cull silhouettes and occlusions."""
    from motion import pose, CLIPS
    from render import fixed
    scene = bpy.context.scene
    fixed(scene)
    cam = scene.camera
    head = scene.objects['Head']
    n, w, h, _ = CLIPS['turn']
    points = []
    for sign in (-1, 1):
        for x in range(10, 56, 2):
            for z in range(-4, 20, 2):
                ok, pos, _, _ = head.ray_cast((sign*x, -60, z), (0, 1, 0))
                assert ok
                points.append(pos)
    pixels = np.full((n, len(points), 2), -1, 'f')
    for i in range(n):
        pose(cam, 'turn', i, None)
        bpy.context.view_layer.update()
        matrix = cam.matrix_world.inverted()
        for j, p in enumerate(points):
            ray = p-cam.location
            ok, pos, normal, _ = head.ray_cast(cam.location, ray.normalized())
            if not ok or (pos-p).length > .03 or normal.dot(ray.normalized()) > -.35:
                continue
            local = matrix @ p
            scale = w*cam.data.lens/(-local.z*cam.data.sensor_width)
            pixels[i, j] = (.5*w-.5+scale*local.x, .5*h-.5-scale*local.y)
    np.savez_compressed(HERE/'tracking.npz', points=np.asarray(points), pixels=pixels, tip_y=tip_samples(head))


def main():
    hashes = json.loads((HEAD.parent/'cheeks'/'audit.json').read_text(encoding='utf8'))['sha256']
    assert all(sha256((HEAD/name).read_bytes()).hexdigest() == h for name, h in hashes.items())
    original, _ = snapshot(HEAD/'portrait.blend')
    repeat, other = snapshot(HERE/'cache'/'repeat.blend')
    current, shaders = snapshot(HERE/'skin.blend')
    assert current == original == repeat and shaders == other
    compare_builds(HEAD/'head.blend')
    report = inspect(bpy.context.scene.objects['Head'].data)
    report.update(source=hashes, geometry=EXPECTED, geometry_and_attributes=current,
                  repeated_graph_and_fields=shaders, renderer=bpy.app.version_string)
    maps = {}
    for p in sorted((NOSE/'Maps').glob('*.png')):
        other = NOSE.parents[1]/'Game/Assets/Blackheads/Face/Maps'/p.name
        assert other.read_bytes() == p.read_bytes()
        maps[p.name] = sha256(p.read_bytes()).hexdigest()
    assert len(maps) == 5
    report['A2.3'] = maps
    turn_points()
    (HERE/'audit.json').write_text(json.dumps(report, indent=2)+'\n', encoding='utf8')
    print('RESULT PASS geometry, curves, attributes, fields and graph')


if __name__ == '__main__':
    main()
