"""Publish tool masks from the approved rest mesh. Never regenerate the v1 assets.

python -B experiments/nose/face/game/tool_zones.py --stage 7
python -B experiments/nose/face/game/tool_zones.py --stage 5 --output Game/Assets/Stage5
python -B experiments/nose/face/game/tool_zones.py --stage 4 --output Game/Assets/Stage4
Use game/requirements.txt and Blender 5.2.6 (BLENDER may point to blender.exe).
Finish with Blackheads.Face.Editor.ToolZoneBake.Stage7 or Build(5, "Assets/Stage5/").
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
# Tissue radius. Passing this clearance does not grant vacuum access to the glabella.
guard = 3.5
hair_step = 0.5
controls = {
    "forehead": [
        ("Forehead", 0, 69, True),
        ("ForeheadL", 6, 69, True), ("ForeheadR", -6, 69, True),
        ("ForeheadLower", 0, 65, True), ("ForeheadUpper", 0, 73, True),
        ("BrowLimit", 0, 56, False), ("HairLimit", 0, 85, False),
    ],
    "glabella": [
        ("Glabella", 0, 43, True),
        ("GlabellaL", 1.5, 43, True), ("GlabellaR", -1.5, 43, True),
        ("GlabellaUpper", 0, 46, True),
        ("BrowL", 10, 48, False), ("BrowR", -10, 48, False),
        ("EyeL", 14, 35, False), ("EyeR", -14, 35, False),
        ("RadixLimit", 0, 33, False), ("GlabellaLimit", 0, 53, False),
    ],
    "chin": [
        ("Chin", 0, -57, True),
        ("ChinL", 4, -57, True), ("ChinR", -4, -57, True),
        ("LowerLip", 0, -37, False), ("ChinCrease", 0, -46, False),
        ("ChinUpperLimit", 0, -51, False), ("ChinLowerLimit", 0, -63, False),
        ("ChinUnder", 0, -68, False),
        ("ChinLimitL", 16, -57, False), ("ChinLimitR", -16, -57, False),
    ],
    "jaw": [
        ("Jaw" + side + label, sign*x, z, valid)
        for side, sign in [("L", 1), ("R", -1)]
        for label, x, z, valid in [
            ("", 32, -38, True), ("Inner", 28, -40, True), ("Outer", 36, -36, True),
            ("Turn", 32, -55, False), ("Limit", 48, -32, False),
        ]
    ],
}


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
    for side in "LR":
        eye = scene.objects["Globe." + side]
        assert eye.matrix_world == Matrix.Identity(4)
        eye.data.calc_loop_triangles()
        mesh["eye_v" + side] = array(eye.data.vertices, "co", 3)
        mesh["eye_t" + side] = array(eye.data.loop_triangles, "vertices", 3, "i")
    # Bound every nearby hair segment by balls at most hair_step apart.
    # Vellus is the fine fuzz on playable skin. Brows, lashes and fringe are obstacles.
    # Keep the stage 4 envelope separate: lashes have a different maximum radius.
    for zone, lower, upper in [
        ("forehead", [-55, -22, 43], [55, 33, 100]),
        ("glabella", [-22, -22, 20], [22, 33, 67]),
        ("chin", [-28, -22, -78], [28, 33, -33]),
        ("jaw", [-64, -22, -72], [64, 48, -10]),
    ]:
        samples, radius = [], 0
        for obj in scene.objects:
            if obj.type != "CURVES" or obj.name == "Vellus":
                continue
            assert obj.matrix_world == Matrix.Identity(4)
            data = obj.data
            points = array(data.attributes["position"].data, "vector", 3)
            strands = points.reshape(len(data.curves), -1, 3)
            a, b = strands[:, :-1], strands[:, 1:]
            near = ((np.minimum(a, b) < upper) & (np.maximum(a, b) > lower)).all(2)
            if not near.any():
                continue
            radius = max(radius, float(array(data.attributes["radius"].data, "value", 1).max()))
            a, b = a[near], b[near]
            count = np.maximum(1, np.ceil(np.linalg.norm(b - a, axis=1) / hair_step)).astype(int)
            for k in np.unique(count):
                keep = count == k
                w = np.linspace(0, 1, k + 1, dtype="f")
                samples.append((a[keep, None] + w[None, :, None] * (b - a)[keep, None]).reshape(-1, 3))
        # No coarse hair crosses Face02's chin envelope. An empty tree returns +inf.
        assert samples or zone in ("chin", "jaw")
        mesh[zone + "_hair"] = np.concatenate(samples) if samples else np.empty((0, 3))
        mesh[zone + "_radius"] = radius
    np.savez(path, **mesh)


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


def visible(scene, face, tri, normal, vertical=False):
    """Probe the centre and each corner just inside the face, looking for occluding folds."""
    mid = tri.mean(0)
    points = np.vstack([mid, .95 * tri + .05 * mid])
    x = unit(np.cross([0, 0, 1], normal))
    axes = [[0, -1, 0], normal, normal - x, normal + x, normal - np.sqrt(3)*x, normal + np.sqrt(3)*x]
    if vertical:
        # Probe both sides of the lower turn and the occlusion under the lip.
        up = unit(np.cross(normal, x))
        axes.extend((normal - up, normal + up))
    for axis in axes:
        eye = mid + unit(np.array(axis)) * 116
        for p in points:
            hit = scene.intersectRay_first(np.float32(eye), np.float32(p - eye))
            if hit[0] != face:
                return False
    return True


def extend(mesh, scene, owner, reason, zone, code):
    import igl
    from scipy import sparse
    from scipy.spatial import cKDTree

    v, t = mesh["v"], mesh["t"]
    tri = v[t].astype(float)
    p = tri.mean(1)
    n = unit(mesh["n"].mean(1))
    # Only open previously out-of-scope skin. Never reclaim a mucosal or margin veto.
    x, y, z = p.T
    if zone == "forehead":
        region = (x / 42)**4 + ((z - 72) / 16)**4 < 1
    elif zone == "glabella":
        # Face02 brow heads start at |x| ~10 mm. Stay above the steep radix
        # and below the published BrowLimit (z=56). Erode the full envelope below.
        region = (x / 10)**4 + ((z - 44) / 11)**4 < 1
    elif zone == "chin":
        # In the sagittal section the crease is at -46 mm and the lower
        # slope reaches cos = .7 near -65 mm. Only the central bulge belongs here.
        region = (x / 18)**4 + ((z + 55.5) / 9.5)**4 < 1
    else:
        # Follow the ascending border. Stop before the normal turns down towards the neck.
        dx = np.abs(x) - 32
        region = (dx / 16)**4 + ((z + 38 - .44*dx) / 13)**4 < 1
        region &= (n[:, 2] > -.50) & (n[:, 0]*np.sign(x) > .25)
    facing = (y < 32) & (n[:, 1] < -.5) if zone == "jaw" else (y < 16) & (n[:, 1] < -.7)
    candidate = region & facing & (owner == 0) & (reason == 1)
    for i in np.flatnonzero(candidate):
        candidate[i] = visible(scene, i, tri[i], n[i], vertical=zone in ("chin", "jaw"))

    # The distance to the nearest obstacle is 1-Lipschitz. Subtract the entire
    # triangle radius, including on the far side of the projected tool contour.
    ids = np.flatnonzero(candidate)
    dist = Tree(v, t[~candidate]).query(p[ids])[0]
    hair = cKDTree(mesh[zone + "_hair"]).query(p[ids])[0] - hair_step / 2 - mesh[zone + "_radius"]
    extent = norm(tri[ids] - p[ids, None]).max(1)
    clearance = np.minimum(hair, dist) - extent
    if zone == "glabella":
        for side in "LR":
            eye = Tree(mesh["eye_v" + side], mesh["eye_t" + side]).query(p[ids])[0] - extent
            clearance = np.minimum(clearance, eye)
            print("Globe", side, "minimum over all candidates", eye.min(), "mm")
    # Since stage 5 all excluded triangles outside the new mask keep their reason.
    if zone == "forehead":
        reason[ids] = 2
    safe = ids[clearance >= guard]
    reason[safe] = 0
    owner[safe] = code
    neighbours = igl.triangle_triangle_adjacency(t)[0][safe]
    assert (neighbours >= 0).all()
    graph = sparse.csr_matrix((np.ones(neighbours.size), (np.repeat(safe, 3), neighbours.ravel())),
                              shape=(len(t), len(t)))
    assert sparse.csgraph.connected_components(graph[safe, :][:, safe], return_labels=False) == (2 if zone == "jaw" else 1)
    # A new seam here would need checking on both islands before publishing.
    corners_uv = np.column_stack((t[safe].ravel(), mesh["uv"][safe].reshape(-1, 2)))
    assert len(np.unique(corners_uv, axis=0)) == len(np.unique(t[safe]))
    corners = tri[safe].reshape(-1, 3)
    hair_gap = (hair - extent)[clearance >= guard].min()
    print(zone, len(ids), "visible candidates,", len(safe), "faces, min clearance", clearance[clearance >= guard].min(),
          "mm, min hair clearance", f"{hair_gap} mm" if np.isfinite(hair_gap) else "no strands in envelope",
          "bounds XYZ (Unity mm)", corners.min(0)[[0, 2, 1]], corners.max(0)[[0, 2, 1]])


def write_maps(uv, previous, owner, stage):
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
    for code, zone in enumerate(controls, 4):
        if code > stage:
            break
        new = (indices >= 0) & (owner[indices] == code)
        assert not rgb[new, 2].any()
        rgb[new, 2] = 255
        files[zone + ".png"] = encode(new.astype("uint8") * 255)
        print(zone, new.sum(), "texels")
    files["Zones.png"] = encode(rgb)
    files["Exclude.png"] = encode((255 - rgb[:, :, 2]))
    return files


def build_zones(stage: int, destination=output) -> None:
    if stage not in (4, 5, 6, 7):
        raise ValueError("Expected stage 4 (forehead), 5 (glabella), 6 (chin) or 7 (jaw)")
    if destination.resolve() in (variant, root / "export", root / "maps"):
        raise ValueError("Refusing to overwrite v1")
    if any((destination / (name + ".png")).exists() for name in list(controls)[stage-3:]):
        raise ValueError(f"Use --output with a separate directory to reproduce stage {stage}")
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
    for code, (zone, points) in enumerate(controls.items(), 4):
        extend(mesh, scene, owner, reason, zone, code)
        forbidden = Tree(mesh["v"], mesh["t"][owner != code])
        for name, x, z, available in points:
            tri, weights = shoot(scene, x, z)
            assert owner[tri] == (code if available else 0)
            if available:
                p = weights @ mesh["v"][mesh["t"][tri]]
                assert forbidden.query(p[None, :])[0][0] > guard
            anchor = dict(id=len(source["anchors"]) + 1, name=name, zone=zone,
                          available=available, **record(mesh, tri, weights))
            source["anchors"].append(anchor)
            print(name, anchor["id"], tri, owner[tri], reason[tri], anchor["position"])
        source["masksVersion"] = sha(owner, reason, mesh["uv"])
        source["controlPointsVersion"] = hashlib.sha256(
            json.dumps(source["anchors"], sort_keys=True).encode()
        ).hexdigest()
        anchors = (json.dumps(source, indent=2) + "\n").encode()
        if code == 4:
            assert hashlib.sha256(anchors).hexdigest() == "74a4392785471a3960f27b90fc8c0806729bb24e429bde4a3adb643a169a6689"
        if code == 5:
            assert hashlib.sha256(anchors).hexdigest() == "e2cbe0b2a5aa077319b01a8943ca8a83b44cc18ea907475bd8c306c9408d5e05"
        if code == 6:
            assert hashlib.sha256(anchors).hexdigest() == "92630e33ea93e23b0f416918bcd634eda2a2736f50621dc6b2a52c25654541ce"
        if code == stage:
            break
    files = write_maps(mesh["uv"], previous, owner, stage)
    files["Eligibility.bytes"] = owner.tobytes() + reason.tobytes()
    files["Anchors.json"] = anchors
    destination.mkdir(parents=True, exist_ok=True)
    for name, data in files.items():
        path = destination / name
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
        parser.add_argument("--stage", type=int, required=True, choices=[4, 5, 6, 7])
        parser.add_argument("--output", type=Path, default=output)
        args = parser.parse_args()
        build_zones(args.stage, args.output)
