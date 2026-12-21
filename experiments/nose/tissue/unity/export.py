"""Blender 5.2, read-only inputs. Export one closed folded sheet, in millimetres."""
from pathlib import Path
import argparse
import struct
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

SOURCE = Path(__file__).resolve().parents[1]
OUT = SOURCE.parents[2] / "Game/Assets/Blackheads/Face/Tissue"
ROWS, COLS = 85, 443
N = ROWS * COLS


def rim(g):
    return np.concatenate((g[:-1, 0], g[-1, :-1], g[:0:-1, -1], g[0, :0:-1]))


def sample():
    # Keep both ends of each arc, the contact and all three folded spines.
    grid = np.arange(N).reshape(ROWS, COLS)
    cols = []
    for panel in range(4):
        base = panel * 114
        cols.extend(base + np.arange(0, 100, 2 if not panel else 3))
        if panel < 3:
            cols.extend(base + np.arange(100, 114, 2))
    cols.append(COLS-1)
    keep = grid[::2, cols]
    old = {v: i for i, v in enumerate(rim(grid))}
    lip = np.array([old[v] for v in rim(keep)]) + 2*N + len(old)
    ids = np.concatenate((keep.ravel(), keep.ravel()+N, lip))
    g = np.arange(keep.size).reshape(keep.shape)
    front = np.stack((g[:-1, :-1], g[1:, :-1], g[1:, 1:], g[:-1, 1:]), -1).reshape(-1, 4)
    quads = [front, front[:, [0, 3, 2, 1]]+g.size]
    r = rim(g)
    mid = 2*g.size + np.arange(len(r))
    for a, b in ((r, mid), (mid, r+g.size)):
        quads.append(np.stack((a, b, np.roll(b, -1), np.roll(a, -1)), 1))
    q = np.concatenate(quads)
    triangles = q[:, (0, 1, 2, 0, 2, 3)].reshape(-1, 3)
    return ids, triangles, (keep.ravel() % COLS <= 100)


def coords(seq, prop="co"):
    xyz = np.empty((len(seq), 3), np.float32)
    seq.foreach_get(prop, xyz.ravel())
    return xyz


def load(path):
    bpy.ops.wm.open_mainfile(filepath=str(SOURCE / path), load_ui=False)
    return bpy.data.objects["Tissue"].data


def occlusion(mesh, ids):
    # Cosine-weighted hemisphere, baked at rest. The air gaps need near occlusion.
    tree = BVHTree.FromPolygons(coords(mesh.vertices).tolist(), [p.vertices[:] for p in mesh.polygons])
    angle = np.arange(48) * 2.39996323
    r = np.sqrt((np.arange(len(angle))+.5)/len(angle))
    rays = [Vector(v) for v in zip(r*np.cos(angle), r*np.sin(angle), np.sqrt(1-r*r))]
    ao = []
    for i in ids:
        v = mesh.vertices[int(i)]
        rot = v.normal.to_track_quat('Z', 'Y')
        start = v.co + .006*v.normal
        vis = 0
        for direction in rays:
            d = tree.ray_cast(start, rot @ direction, 4)[3]
            vis += 1 if d is None else d/4
        ao.append(vis / len(rays))
    return np.array(ao)


def validate(points, tris, toolkit):
    mesh = bpy.data.meshes.new("Mobile")
    mesh.from_pydata(points.tolist(), [], tris.tolist())
    mesh.update()
    assert not mesh.validate()
    obj = bpy.data.objects.new("Mobile", mesh)
    bpy.context.scene.collection.objects.link(obj)
    tree = BVHTree.FromPolygons(points.tolist(), tris.tolist(), all_triangles=True)
    for i, j in tree.overlap(tree):
        if not set(tris[i]).intersection(tris[j]):
            raise ValueError(f"Crossing triangles {i}, {j}")
    if toolkit:
        sys.path.insert(0, str(toolkit))
        import bx_audit
        report = bx_audit.deliverable([obj], profile="game")
        print("Audit", report["errors"], report["warnings"])
        assert report["pass"]


def export(folder, toolkit):
    ids, tris, working = sample()
    base = coords(load("tissue.blend").vertices)
    fabric = load("material/tissue-fabric.blend")
    rest = coords(fabric.attributes["RestMM"].data, "vector")
    assert np.array_equal(rest, base)
    image = bpy.data.images["Nonwoven"]
    assert tuple(image.size) == (1024, 1024)
    packed = bytes(image.packed_file.data)
    assert packed[:4] == b"\x89PNG"
    stroke = load("deform/stroke.blend")
    keys = stroke.shape_keys.key_blocks
    assert np.array_equal(coords(keys["Basis"].data), base)
    points = rest[ids]
    press, drag, peel = [coords(keys[name].data)[ids] - points for name in ("Press", "Drag", "Peel")]
    # Remove the old sphere's sag. Keep compression, creases, raised edges and arc shortening.
    r = np.linalg.norm(points[:, ::2], axis=1)
    press[:, 1] += np.maximum(0, 24*(1-np.cos(r/24))-.003)
    mesh = load("flip/flip.blend")
    keys = mesh.shape_keys.key_blocks
    assert np.array_equal(coords(keys["Basis"].data), base)
    mark = next(v for v in mesh.vertices if any(
        g.group == bpy.data.objects["Tissue"].vertex_groups["InkCentre"].index for g in v.groups))
    modes = [key for key in keys if key.name.startswith("Bend ")]
    delta = np.stack([(coords(k.data)[ids]-points)[:, :2] for k in modes])
    weights = []
    for frame in range(73, 146):
        bpy.context.scene.frame_set(frame)
        weights.append([k.value for k in modes])
    weights = np.array(weights)
    # Quantize each native key separately. Stop at a maximum error of 2 microns.
    scale = np.abs(delta).max(axis=(1, 2))/32767
    quantized = np.rint(delta/scale[:, None, None]).astype("<i2")
    expected = weights @ delta.reshape(len(delta), -1)
    for count in range(1, len(delta)+1):
        factors = weights[:, :count] * scale[:count]
        error = np.abs(expected - factors @ quantized[:count].reshape(count, -1)).max()
        if error < .002:
            break
    assert error < .002
    validate(points, tris, toolkit)
    ao = occlusion(mesh, ids)
    mask = np.zeros(len(ids))
    mask[:len(working)] = working
    normals = coords(mesh.vertices, "normal")[ids]
    data = np.column_stack((points, press, drag[:, :2], peel[:, 1], normals, ao, mask))
    assert np.isfinite(data).all() and len(ids) < 65536
    folder.mkdir(exist_ok=True, parents=True)
    (folder/"Nonwoven.png").write_bytes(packed)
    with (folder/"Sheet.bytes").open("wb") as stream:
        stream.write(struct.pack("<4siii2f", b"BH21", len(ids), len(tris), count, mark.co.x, mark.co.z))
        stream.write(data.astype("<f4").tobytes())
        stream.write(tris.astype("<u2").tobytes())
        stream.write(factors.astype("<f4").tobytes())
        stream.write(quantized[:count].tobytes())
    print("RESULT", len(ids), "vertices", len(tris), "triangles", np.ptp(points, axis=0),
          count, "modes, peak mm", error, "marker", tuple(mark.co), folder)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, default=OUT)
    parser.add_argument("--audit", type=Path, help="optional bx_audit scripts directory")
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:] if "--" in sys.argv else [])
    export(args.out.resolve(), args.audit)
