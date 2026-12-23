"""Audit the saved head in Blender. All comparisons use local millimetres."""
from hashlib import sha256
from pathlib import Path
import sys
import bpy
import numpy as np
from mathutils import Matrix
from mathutils.bvhtree import BVHTree

HERE = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(HERE))


def array(collection, name, size=1, dtype='i'):
    result = np.empty((len(collection), size), dtype)
    collection.foreach_get(name, result.ravel())
    return result if size != 1 else result.ravel()


def geometry(mesh):
    return array(mesh.vertices, 'co', 3, 'f'), array(mesh.loops, 'vertex_index')


def curvature(mesh, xyz, edge_ids):
    """Report changes in face normals across each manifold edge."""
    normals = array(mesh.polygons, 'normal', 3, 'f')
    assert np.isfinite(normals).all()
    assert np.all(np.linalg.norm(normals, axis=1) > .999)
    # ||n1 + n2||^2 = 2 + 2 cos(theta). Each edge occurs exactly twice.
    square = np.zeros(len(mesh.edges))
    for component in normals.T:
        square += np.bincount(edge_ids, np.repeat(component, 4))**2
    angles = np.rad2deg(np.arccos(np.clip(.5*square-1, -1, 1)))
    ends = array(mesh.edges, 'vertices', 2)
    mid = .5*(xyz[ends[:, 0]] + xyz[ends[:, 1]])
    x, y, z = mid.T
    for name, mask in [('Head', np.ones(len(mid), bool)),
                       ('Pinna', (abs(x) > 60) & (abs(y-94) < 27) & (abs(z-16) < 32)),
                       ('Jaw', (z < -43) & (y < 58) & (z > -88))]:
        a = angles[mask]
        print('Dihedral p99/max (deg)', name, np.percentile(a, 99).round(3),
              round(float(a.max()), 3), 'at', mid[mask][a.argmax()].round(2),
              'over 90', int((a > 90).sum()), flush=True)
    assert angles.max() < 90., 'Fold in the continuous head surface'


def audit(obj):
    m = obj.data
    xyz, corners = geometry(m)
    starts = array(m.polygons, 'loop_start')
    digest = sha256(xyz.tobytes()+corners.tobytes()+starts.tobytes())
    print(obj.name, len(xyz), len(m.polygons), digest.hexdigest(), flush=True)
    assert obj.matrix_world == Matrix.Identity(4) and not obj.modifiers
    assert np.isfinite(xyz).all() and np.bincount(corners, minlength=len(xyz)).min() >= 3
    assert len(xyz)-len(m.edges)+len(starts) == 2, 'Euler characteristic'
    assert m.calc_smooth_groups()[1] == 1, 'Disconnected skin or hard edges'
    ids = array(m.loops, 'edge_index')
    assert np.all(np.bincount(ids, minlength=len(m.edges)) == 2), 'Open or nonmanifold edges'
    if obj.name == 'Head':
        assert np.all(np.diff(np.r_[starts, len(corners)]) == 4)
        curvature(m, xyz, ids)
    nxt = np.roll(corners, -1)
    nxt[np.roll(starts, -1)-1] = corners[starts]
    assert np.all(np.bincount(ids, weights=np.sign(nxt-corners)) == 0), 'Winding'
    tris = array(m.loop_triangles, 'vertices', 3)
    volume = 0.
    for block in np.array_split(tris, 32):
        a, b, c = xyz[block].astype('d').transpose(1, 0, 2)
        cross = np.cross(b-a, c-a)
        assert np.min(np.linalg.norm(cross, axis=1)) > 1e-8, 'Degenerate triangle'
        volume += np.sum(a*cross)/6
    assert volume > 0, 'Inverted shell'
    tree = BVHTree.FromObject(obj, bpy.context.evaluated_depsgraph_get())
    end = np.r_[starts[1:], len(corners)]
    for i, j in tree.overlap(tree):
        if i < j:
            assert not set(corners[starts[i]:end[i]]).isdisjoint(corners[starts[j]:end[j]]), (i, j)
    print('PASS closed, winding, volume, intersections', obj.name, round(volume, 2), flush=True)
    return tree


def compare(tree, points, name):
    distances = np.array([tree.find_nearest(p)[3] for p in points])
    print(name, len(points), 'mean/p95/max (mm)', np.mean(distances),
          np.percentile(distances, 95), np.max(distances), 'at', points[distances.argmax()])
    return distances.max()


def nose(head, tree):
    with bpy.data.libraries.load(str(HERE.parents[1]/'nose.blend'), link=False) as (_, data):
        data.objects = ['Nose']
    src = data.objects[0]
    assert src.matrix_world == Matrix.Identity(4)
    bpy.context.scene.collection.objects.link(src)
    bpy.context.view_layer.update()
    ref = BVHTree.FromObject(src, bpy.context.evaluated_depsgraph_get())
    for name, x, z in [('Bridge', 0, 16), ('Tip', 0, 1), ('Wing+', 12, 0),
                       ('Wing-', -12, 0), ('Columella', 0, -8)]:
        before, after = [t.ray_cast((x, -40, z), (0, 1, 0))[0] for t in (ref, tree)]
        print(name, tuple(round(v, 7) for v in before), tuple(round(v, 7) for v in after),
              'delta', (after-before).length, flush=True)
        assert (after-before).length == 0

    def region(v):
        x, y, z = v.T
        return (y < 6) & (z >= -11) & (z <= 28) & (
            abs(x) <= 18-10*np.clip((z-6)/17, 0, 1))

    for obj, target in [(src, tree), (head, ref)]:
        xyz, _ = geometry(obj.data)
        ids = array(obj.data.loop_triangles, 'vertices', 3)
        domain = region(xyz)
        samples = xyz[ids[domain[ids].all(axis=1)]].mean(axis=1)
        error = compare(target, np.vstack([xyz[domain], samples]), obj.name)
        assert domain.sum()+len(samples) == (325498 if obj == src else 335424)
        assert error <= .004771, 'Excessive deviation'
    bpy.data.objects.remove(src, do_unlink=True)


def compare_builds(path):
    """Compare coordinates, facet loops and material assignments on disk."""
    objects = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    assert path.resolve() != Path(bpy.data.filepath).resolve()
    with bpy.data.libraries.load(str(path.resolve())) as (_, data):
        data.meshes = [o.data.name for o in objects]
    for obj, other in zip(objects, data.meshes, strict=True):
        assert other is not None
        for a, b in zip(geometry(obj.data), geometry(other), strict=True):
            assert np.array_equal(a, b), obj.name
        for prop in ['loop_start', 'material_index']:
            assert np.array_equal(array(obj.data.polygons, prop), array(other.polygons, prop)), prop
        print('PASS independent builds', obj.name)


def audit_portrait(scene):
    """Verify that the saved portrait still has its lighting, colour and hair."""
    for label in ('Head', 'Globe.L', 'Globe.R'):
        for mat in scene.objects[label].data.materials:
            assert mat.name.startswith('Portrait •')
            assert mat.node_tree.nodes['Principled BSDF'].inputs['Base Color'].is_linked
    for label in ('Pigment', 'Zones', 'Relief'):
        values = scene.objects['Head'].data.color_attributes[label].data
        rgba = array(values, 'color', 4, 'f')
        assert np.isfinite(rgba).all() and np.ptp(rgba[:, 0]) > .1
    expected = {'Brows', 'Lashes', 'Ponytail', 'Vellus', 'Elastic'}
    expected.update(f'{area} {side}' for area in ('Temple', 'Part', 'Fringe', 'Nape', 'Down') for side in (-1, 1))
    hair = [o for o in scene.objects if o.type == 'CURVES']
    assert {o.name for o in hair} == expected
    for obj in hair:
        attrs = obj.data.attributes
        assert np.isfinite(array(attrs['position'].data, 'vector', 3, 'f')).all()
        width = array(attrs['radius'].data, 'value', 1, 'f')
        assert np.isfinite(width).all() and width.min() > 0
        mat = obj.active_material
        assert mat and mat.node_tree.nodes['Material Output'].inputs['Surface'].is_linked
    assert scene.objects['Softbox'].data.energy > 0 and scene.camera.name == 'match'
    rig = scene.objects['Portrait lights']
    for name in ('Softbox', 'Window', 'Fill', 'Bounce', 'Rim', 'Strip'):
        assert scene.objects[name].parent == rig and scene.objects[name].data.energy > 0
    start = scene.frame_current
    angle = rig.rotation_euler.z
    scene.frame_set(7)
    assert scene.camera.name == 'left90' and rig.rotation_euler.z > angle + .5
    scene.frame_set(start)
    print('PASS portrait attributes, lights and strands', sum(len(o.data.curves) for o in hair))


def framing(scene):
    """Measure all control points in the five uncropped diagnostic views."""
    points = []
    for obj in scene.objects:
        if obj.type == 'CURVES':
            assert obj.matrix_world == Matrix.Identity(4)
            points.append(array(obj.data.attributes['position'].data, 'vector', 3, 'f'))
        elif obj.type == 'MESH':
            points.append(array(obj.data.vertices, 'co', 3, 'f'))
    points = np.vstack(points)
    for label in ('rear', 'rear_left', 'rear_right', 'overhead', 'full_profile'):
        camera = scene.objects[label]
        transform = np.array(camera.matrix_world.inverted(), 'f')
        a, b, d = (points @ transform[:3, :3].T + transform[:3, 3]).T
        assert -d.max() > camera.data.clip_start and -d.min() < camera.data.clip_end
        aspect = 1. if label == 'overhead' else .8
        k = camera.data.lens/camera.data.sensor_width
        assert not camera.data.shift_x and not camera.data.shift_y
        margin = .5-k*max(np.max(abs(a/d))/aspect, np.max(abs(b/d)))
        print(label, 'minimum frame margin (%)', round(float(100*margin), 2), flush=True)
        assert margin > 0, 'Clipped hair or head'


def repeat_groom(scene, path):
    """Rebuild the colour scene in memory and compare to the saved fibres."""
    sys.path.insert(0, str(HERE.parents[1]))
    from portrait import dress
    dress(scene)
    objects = [o for o in scene.objects if o.type == 'CURVES']
    with bpy.data.libraries.load(str(path.resolve())) as (_, data):
        data.objects = [o.name for o in objects]
    for obj, saved in zip(objects, data.objects, strict=True):
        assert saved and len(obj.data.curves) == len(saved.data.curves)
        for key, prop, size in [('position', 'vector', 3), ('radius', 'value', 1)]:
            a, b = [array(o.data.attributes[key].data, prop, size, 'f') for o in (obj, saved)]
            assert np.array_equal(a, b), obj.name
    print('PASS repeated fibre positions and radii', len(objects), flush=True)


def main():
    scene = bpy.context.scene
    assert abs(scene.unit_settings.scale_length-.001) < 1e-9
    assert {o.name for o in scene.objects if o.type == 'MESH'} == {'Head', 'Globe.L', 'Globe.R'}
    head = scene.objects['Head']
    if '--portrait' in sys.argv:
        audit_portrait(scene)
        framing(scene)
    tree = audit(head)
    for side in 'LR':
        globe = scene.objects['Globe.'+side]
        other = audit(globe)
        assert not tree.overlap(other), 'Globe cuts lid'
        print('Minimum globe vertex clearance (mm)',
              min(tree.find_nearest(p.co)[3] for p in globe.data.vertices))
    if '--portrait' in sys.argv:
        from clearance import hair_report
        hair_report(tree)
    nose(head, tree)
    if '--rebuild' in sys.argv:
        sys.path.insert(0, str(HERE.parents[1]))
        from surface import skin
        pts, faces = skin()
        xyz, ids = geometry(head.data)
        assert np.array_equal(pts, xyz) and np.array_equal(ids, faces.ravel())
        print('PASS repeated skin generation')
    if '--compare' in sys.argv:
        compare_builds(Path(sys.argv[sys.argv.index('--compare')+1]))
    if '--repeat-groom' in sys.argv:
        assert '--portrait' not in sys.argv
        repeat_groom(scene, Path(sys.argv[sys.argv.index('--repeat-groom')+1]))
    print('RESULT PASS')


if __name__ == '__main__':
    main()
