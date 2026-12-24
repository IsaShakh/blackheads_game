"""Final cross-check of the reviewed package against Unity, including the test runner XML."""

import json
import hashlib
from xml.etree import ElementTree
from common import np, root, report, zones

game = root.parents[3] / "Game"
target = game / "Assets/Blackheads/Face/Variant02"
out = root / "export"


def read(path):
    return json.loads((root / (path + ".json")).read_text(encoding="utf8"))


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def check():
    anchors = read("export/Anchors")
    profile = read("export/Bindings")
    fbx = read("reports/export")
    unity = read("reports/unity")
    assert digest(out / "Face02.fbx") == fbx["fbx"] == read("reports/rebuild")["fbx"]
    assert digest(out / "Anchors.json") == fbx["anchors"]
    assert unity["hash"] == profile["unityMeshSha256"]
    assert "A415 PASS " + unity["hash"] in (game / "Logs/A415.log").read_text(encoding="utf8")
    assert unity["vertices"] == read("reports/uv")["splits"] == 106137 and unity["winding"] == 21
    assert unity["triangles"] == fbx["triangles"] == 208652 and abs(unity["scaleM"] - 0.01) < 1e-5
    assert unity["maxSeamGap"] == 0 and unity["passSamples"] == 484
    assert unity["rejectedRim"] == ["AfterL"]
    assert profile["schemaVersion"] == 1 and len(profile["zones"]) == 3
    for k in ["meshVersion", "masksVersion", "controlPointsVersion"]:
        assert anchors[k] == profile[k]
    pts = {p["id"]: p for p in anchors["anchors"]}
    assert len(pts) == unity["controls"] == 24 and min(pts) > 0
    owner, tags = np.fromfile(out / "Eligibility.bytes", dtype="uint8").reshape(2, unity["triangles"])
    assert (owner <= 3).all() and (tags <= 3).all() and np.array_equal(owner == 0, tags > 0)
    for i, zone in enumerate(profile["zones"]):
        assert zone["id"] == zones[i] and zone["maskIndex"] == i and zone["targets"] == []
        for control in zone["controlPoints"]:
            p = pts.pop(control["id"])
            t = control["triangle"]
            assert 0 <= t < len(owner) and p["triangle"] == t and p["zone"] == zones[i]
            assert owner[t] == (i + 1 if p["available"] else 0)
            assert p["name"] not in unity["rejectedRim"] or not p["available"]
            w = np.array([control["weights"][c] for c in "xyz"])
            assert w.min() >= 0 and abs(w.sum() - 1) < 1e-6
            assert np.max(abs(w - [p["weights"][c] for c in "xzy"])) < 1e-6
    assert not pts
    maps = read("reports/maps")
    sources = read("reports/rebake")
    assert len(maps) == 13 and len(sources) == 10
    for name, row in maps.items():
        assert digest(root / "maps" / (name + ".png")) == row["sha256"]
    for name, row in sources.items():
        assert row["maxDelta16"] == 0 and digest(root / "source" / (name + ".png")) == row["raw"][2]
    for path in [*out.iterdir(), *(root / "maps").glob("*.png")]:
        copy = target / path.name
        assert (target / (path.name + ".meta")).is_file()
        if path.suffix == ".json":
            assert path.read_text() == copy.read_text()
        else:
            assert digest(path) == digest(copy), path
    tests = {}
    for mode, expected in [("EditMode", 16), ("PlayMode", 8)]:
        xml = ElementTree.parse(game / ("Logs/A415-" + mode + ".xml")).getroot()
        cases = list(xml.iter("test-case"))
        assert xml.get("result") == "Passed" and int(xml.get("passed")) == len(cases) == expected
        assert all(c.get("result") == "Passed" for c in cases)
        tests[mode] = [c.get("fullname") for c in cases]
    assert sum(r["frames"] for r in read("reports/motion").values()) == 652
    report(
        "checks",
        dict(
            tests=tests,
            unity=unity["unity"],
            hash=unity["hash"],
            maps=len(maps),
            sources=len(sources),
            controls=unity["controls"],
            faces=len(owner),
            fbx=fbx["fbx"],
            eligibility=digest(out / "Eligibility.bytes"),
            bindings=digest(out / "Bindings.json"),
        ),
    )
    print("PASS package, imported bindings, masks, sources, tests")


if __name__ == "__main__":
    check()
