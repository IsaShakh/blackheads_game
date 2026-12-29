"""Publish stage 4 masks from the approved rest mesh. Never regenerate the v1 assets.

python -B experiments/nose/face/game/tool_zones.py --stage 4
Use game/requirements.txt and Blender 5.2.6 (BLENDER may point to blender.exe).
Finish the release in Unity with Blackheads.Face.Editor.ToolZoneBake.Stage4.
"""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parent
variant = root.parents[3] / "Game/Assets/Blackheads/Face/Variant02"
output = variant / "Tools"
# The largest round contact here is the tissue pad. The vacuum rim (3 mm),
# wall (0.4 mm) and the corners of its circumscribed 96-gon also fit.
guard = 3.5
hair_step = 0.5


def extract(path):
    """Blender subprocess. Read the actual ordered corners and the hair in millimetres."""
    import bpy
    import numpy as np
    from mathutils import Matrix

    sys.dont_write_bytecode = True
    sys.path.insert(0, str(root))
    from export import validate
    from mesh import array

    bpy.ops.wm.open_mainfile(filepath=str(root / "game.blend"), load_ui=False)
    scene = bpy.context.scene
    assert bpy.app.background and bpy.app.version == (5, 2, 6)
    assert abs(scene.unit_settings.scale_length - .001) < 1e-9
    mesh = validate(scene.objects["Head"])
    # Bound every hair segment near the forehead by balls at most hair_step apart.
    # Vellus is the fine fuzz on playable skin. Brows, lashes and fringe are obstacles.
    samples, radius = [], 0
    for obj in scene.objects:
        if obj.type != "CURVES" or obj.name == "Vellus":
            continue
        assert obj.matrix_world == Matrix.Identity(4)
        data = obj.data
        points = array(data.attributes["position"].data, "vector", 3)
        strands = points.reshape(len(data.curves), -1, 3)
        a, b = strands[:, :-1], strands[:, 1:]
        near = ((np.minimum(a, b) < [55, 33, 100]) & (np.maximum(a, b) > [-55, -22, 43])).all(2)
        if not near.any():
            continue
        radius = max(radius, float(array(data.attributes["radius"].data, "value", 1).max()))
        a, b = a[near], b[near]
        count = np.maximum(1, np.ceil(np.linalg.norm(b - a, axis=1) / hair_step)).astype(int)
        for k in np.unique(count):
            keep = count == k
            w = np.linspace(0, 1, k + 1, dtype="f")
            samples.append((a[keep, None] + w[None, :, None] * (b - a)[keep, None]).reshape(-1, 3))
    np.savez(path, **mesh, hair=np.concatenate(samples), radius=radius)


def read_rest():
    blender = os.getenv("BLENDER") or shutil.which("blender") or "D:/apps/Blender 5.2/blender.exe"
    (root / "cache").mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=root / "cache") as tmp:
        path = Path(tmp) / "rest.npz"
        subprocess.run(
            [blender, "-b", "--factory-startup", "--disable-autoexec", "--python-exit-code", "1",
             "-t", "1", "-P", str(Path(__file__).resolve()), "--", str(path)], check=True,
        )
        with np.load(path) as arrays:
            return dict(arrays)


def visible(scene, face, tri, normal):
    """Probe the centre and each corner just inside the face, looking for occluding folds."""
    mid = tri.mean(0)
    points = np.vstack([mid, .95 * tri + .05 * mid])
    x = unit(np.cross([0, 0, 1], normal))
    for axis in ([0, -1, 0], normal, normal - x, normal + x, normal - np.sqrt(3)*x, normal + np.sqrt(3)*x):
        eye = mid + unit(np.array(axis)) * 116
        for p in points:
            hit = scene.intersectRay_first(np.float32(eye), np.float32(p - eye))
            if hit[0] != face:
                return False
    return True


def forehead(mesh, scene, owner, reason):
    import igl
    from scipy import sparse
    from scipy.spatial import cKDTree

    v, t = mesh["v"], mesh["t"]
    tri = v[t].astype(float)
    p = tri.mean(1)
    n = unit(mesh["n"].mean(1))
    # A rounded envelope above the glabella, below the part, before either temple.
    # Only open previously out-of-scope skin. Never reclaim a mucosal or margin veto.
    x, y, z = p.T
    region = (x / 42)**4 + ((z - 72) / 16)**4 < 1
    candidate = region & (y < 16) & (n[:, 1] < -.7) & (owner == 0) & (reason == 1)
    for i in np.flatnonzero(candidate):
        candidate[i] = visible(scene, i, tri[i], n[i])

    # The distance to the nearest obstacle is 1-Lipschitz. Subtract the entire
    # triangle radius, including on the far side of the projected tool contour.
    ids = np.flatnonzero(candidate)
    dist = Tree(v, t[~candidate]).query(p[ids])[0]
    hair = cKDTree(mesh["hair"]).query(p[ids])[0] - hair_step / 2 - mesh["radius"]
    clearance = np.minimum(hair, dist) - norm(tri[ids] - p[ids, None]).max(1)
    safe = ids[clearance >= guard]
    reason[ids] = 2
    reason[safe] = 0
    owner[safe] = 4
    neighbours = igl.triangle_triangle_adjacency(t)[0][safe]
    assert (neighbours >= 0).all()
    graph = sparse.csr_matrix((np.ones(neighbours.size), (np.repeat(safe, 3), neighbours.ravel())),
                              shape=(len(t), len(t)))
    assert sparse.csgraph.connected_components(graph[safe, :][:, safe], return_labels=False) == 1
    # A new seam here would need checking on both islands before publishing.
    corners_uv = np.column_stack((t[safe].ravel(), mesh["uv"][safe].reshape(-1, 2)))
    assert len(np.unique(corners_uv, axis=0)) == len(np.unique(t[safe]))
    corners = tri[safe].reshape(-1, 3)
    print("Forehead", len(safe), "faces, min clearance", clearance[clearance >= guard].min(),
          "mm, bounds XYZ (Unity mm)", corners.min(0)[[0, 2, 1]], corners.max(0)[[0, 2, 1]])


def write_maps(uv, previous, owner):
    import cv2

    def read(name):
        return cv2.imdecode(np.frombuffer(files[name], np.uint8), cv2.IMREAD_UNCHANGED)

    def encode(data):
        ok, png = cv2.imencode(".png", data, [cv2.IMWRITE_PNG_COMPRESSION, 4])
        if not ok:
            raise OSError("PNG encoding failed")
        return png.tobytes()

    files = {name: (variant / name).read_bytes() for name in
             [z + ".png" for z in zones] + ["Zones.png", "Exclude.png"]}
    indices = raster(uv.astype(float), 4096)
    old = np.where(indices >= 0, previous[indices], 0)
    for i, zone in enumerate(zones):
        assert np.array_equal(read(zone + ".png"), (old == i + 1) * 255)
    rgb = read("Zones.png")
    assert np.array_equal(rgb[:, :, 2], (old > 0) * 255)  # OpenCV BGR
    assert np.array_equal(read("Exclude.png"), (old == 0) * 255)
    new = (indices >= 0) & (owner[indices] == 4)
    assert not old[new].any()
    rgb[new, 2] = 255
    files["Zones.png"] = encode(rgb)
    files["Exclude.png"] = encode((255 - rgb[:, :, 2]))
    files["forehead.png"] = encode(new.astype("uint8") * 255)
    print("Forehead", new.sum(), "texels")
    return files


def build_zones(stage: int) -> None:
    if stage != 4:
        raise ValueError("Only stage 4 (forehead) is available")
    if not __debug__:
        raise RuntimeError("Run with geometry validation enabled")
    for folder, names in [
        ("export", ("Face02.fbx", "Eligibility.bytes", "Anchors.json", "Bindings.json")),
        ("maps", [z + ".png" for z in zones] + ["Zones.png", "Exclude.png"]),
    ]:
        for name in names:
            if (root / folder / name).read_bytes() != (variant / name).read_bytes():
                raise ValueError("v1 mismatch: " + name)
    mesh = read_rest()
    scene = em.EmbreeIntersector()
    scene.init(mesh["v"], mesh["t"])
    source = json.loads((variant / "Anchors.json").read_bytes())
    owner, reason = np.fromfile(variant / "Eligibility.bytes", "uint8").reshape(2, len(mesh["t"]))
    previous = owner.copy()
    forehead(mesh, scene, owner, reason)
    forbidden = Tree(mesh["v"], mesh["t"][owner != 4])
    files = write_maps(mesh["uv"], previous, owner)
    files["Eligibility.bytes"] = owner.tobytes() + reason.tobytes()
    source["masksVersion"] = sha(owner, reason, mesh["uv"])
    for name, x, z, available in [
        ("Forehead", 0, 69, True),
        ("ForeheadL", 6, 69, True), ("ForeheadR", -6, 69, True),
        ("ForeheadLower", 0, 65, True), ("ForeheadUpper", 0, 73, True),
        ("BrowLimit", 0, 56, False), ("HairLimit", 0, 85, False),
    ]:
        tri, weights = shoot(scene, x, z)
        assert owner[tri] == (4 if available else 0)
        if available:
            p = weights @ mesh["v"][mesh["t"][tri]]
            assert forbidden.query(p[None, :])[0][0] > guard
        anchor = dict(id=len(source["anchors"]) + 1, name=name, zone="forehead",
                      available=available, **record(mesh, tri, weights))
        source["anchors"].append(anchor)
        print(name, anchor["id"], tri, owner[tri], reason[tri], anchor["position"])
    source["controlPointsVersion"] = hashlib.sha256(
        json.dumps(source["anchors"], sort_keys=True).encode()
    ).hexdigest()
    files["Anchors.json"] = (json.dumps(source, indent=2) + "\n").encode()
    output.mkdir(exist_ok=True)
    for name, data in files.items():
        path = output / name
        if not path.exists() or path.read_bytes() != data:
            path.write_bytes(data)
        print(name, hashlib.sha256(data).hexdigest())
    print("masksVersion", source["masksVersion"])
    print("controlPointsVersion", source["controlPointsVersion"])


if __name__ == "__main__" and "bpy" in sys.modules:
    extract(Path(sys.argv[sys.argv.index("--") + 1]))
else:
    sys.path.insert(0, str(root / "cache/lib"))
    import numpy as np
    import igl.embree as em
    from common import Tree, norm, unit, zones
    from layout import raster, record, sha, shoot

    if __name__ == "__main__":
        parser = argparse.ArgumentParser(description=__doc__)
        parser.add_argument("--stage", type=int, required=True, choices=[4])
        build_zones(parser.parse_args().stage)
