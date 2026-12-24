"""Measure rendered macro, sample original pits through UV0 and test mask mips."""

import cv2
import hashlib
import importlib.util
import igl.embree as em
from common import np, cache, report, root, norm, zones
from draw import View, sheet, Image
from layout import samples, shoot
from textures import clean

skin = root.parent / "skin"
spec = importlib.util.spec_from_file_location("reference", skin / "measure.py")
ref = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ref)


def repeat():
    records = {}
    for path in sorted((root / "source").glob("*.png")):
        a, b = [cache / k / path.name for k in ("bake", "rebake")]
        da, db = cv2.imread(str(a), -1), cv2.imread(str(b), -1)
        diff = cv2.absdiff(da, db)
        assert not diff.any()
        assert clean(a) == clean(b) == path.read_bytes()
        valid = da[:, :, 3] > 0
        assert np.all(da[:, :, 3][valid] == 65535)
        low, high = da[valid, :3].min(0), da[valid, :3].max(0)
        rec = dict(
            raw=[hashlib.file_digest(p.open("rb"), "sha256").hexdigest() for p in (a, b, path)],
            maxDelta16=int(diff.max()),
            validTexels=int(valid.sum()),
            minRGB=low[::-1],
            maxRGB=high[::-1],
        )
        if path.stem == "Normal":
            length = norm(da[valid, :3].astype("f") * (2 / 65535) - 1)
            rec["lengthRange"] = [length.min(), length.max()]
            assert np.max(abs(length - 1)) < 0.04
        print(path.name, rec["validTexels"], flush=True)
        records[path.stem] = rec
    assert len(records) == 10
    report("rebake", records)


def check_masks():
    data = np.load(cache / "mask.npz")
    t = data["index"]
    ids = data["mask"]
    flags = np.where(t >= 0, ids[t], 0)
    for i, zone in enumerate((*zones, "Exclude")):
        a = cv2.imread(str(root / "maps" / (zone + ".png")), 0)
        assert np.array_equal(a == 255, flags == ((i + 1) % 4))
    A = cv2.imread(str(root / "maps/Zones.png"))[:, :, 2]
    assert np.array_equal(A >= 128, flags > 0)
    owner, tags = np.fromfile(root / "export/Eligibility.bytes", dtype="uint8").reshape(2, -1)
    assert np.array_equal(owner, ids) and np.array_equal(tags, data["tags"])
    uv = np.load(cache / "mesh.npz")["uv"].astype(float)
    u = uv.mean(1)
    # Samples just inside each corner expose disagreement even with Point at LOD 0.
    probes = uv * 0.95 + u[:, None] * 0.05
    x = np.floor(probes[:, :, 0] * 4096).astype(int)
    y = 4095 - np.floor(probes[:, :, 1] * 4096).astype(int)
    painted = np.zeros_like(x)
    for i, name in enumerate(zones, 1):
        painted[cv2.imread(str(root / "maps" / (name + ".png")), 0)[y, x] > 127] = i
    outside = cv2.imread(str(root / "maps/Exclude.png"), 0)[y, x] > 127
    assert np.array_equal(painted == 0, outside) and np.array_equal(A[y, x] >= 128, ~outside)
    accepted = (painted == owner[:, None]) & ~outside & (tags[:, None] == 0)
    unsafe = (ids[:, None] != painted) | (ids[:, None] == 0) | data["lumen"][:, None]
    assert not (accepted & unsafe).any()
    report(
        "boundaries",
        dict(
            samples=x.size,
            falseAllowedFaces=int(((ids == 0) & (~outside).any(1)).sum()),
            rejectedFaces=int(((ids > 0) & outside.any(1)).sum()),
            wrongOwnerFaces=int(((ids > 0) & ((painted != ids[:, None]) & ~outside).any(1)).sum()),
            acceptedSamples=int(accepted.sum()),
            invalidAcceptedSamples=int((accepted & unsafe).sum()),
        ),
    )
    u = uv.astype("f").mean(1)
    u = np.pad(u, ((0, -len(u) % 32), (0, 0)), mode="edge")
    result = []
    lumen = data["lumen"]
    for mip in range(10):
        size = 4096 >> mip
        a = cv2.resize(A, (size, size), interpolation=cv2.INTER_AREA)
        for interp in (cv2.INTER_NEAREST, cv2.INTER_LINEAR):
            b = (
                cv2.remap(
                    a,
                    (u[:, 0] * size - 0.5).reshape(32, -1),
                    ((1 - u[:, 1]) * size - 0.5).reshape(32, -1),
                    interp,
                    borderMode=cv2.BORDER_REPLICATE,
                ).ravel()[: len(ids)]
                >= 128
            )
            forbidden = (ids == 0) & b
            result.append(
                dict(
                    mip=mip,
                    filter="nearest" if not interp else "bilinear",
                    falsePositive=int(forbidden.sum()),
                    missed=int((~b & (ids > 0)).sum()),
                    lining=int((lumen & b).sum()),
                    acceptedLining=int((b & (owner > 0) & lumen).sum()),
                )
            )
            if mip < 4:
                assert not (lumen & b).any()
    report("filtering", result)


def detail():
    v, t = np.load(cache / "mesh.npz")["v"], np.load(cache / "mesh.npz")["t"]
    scene = em.EmbreeIntersector()
    scene.init(v, t)
    uv = np.load(cache / "mesh.npz")["uv"]
    pits = {}
    for name in ("Relief", "Macro", "Central", "EdgeR", "EdgeL"):
        pits[name] = cv2.imread(str(root / "source" / (name + ".png")), -1)[:, :, 1].copy()
    patches = []
    results = {}
    for name, x, z, _ in samples():
        source = skin / "layers/pits" / (name[0].lower() + name[1:] + ".png")
        if not source.exists():
            continue
        name = source.stem
        if name.startswith("wing"):
            x = np.sign(x) * 13
        i, w = shoot(scene, x, z)
        angle = next(
            (
                yaw
                for tag, yaw in [("wing", 35), ("fold", 43), ("join", 32), ("cheek", 22), ("side", 53)]
                if name.startswith(tag)
            ),
            0,
        )
        a = np.radians(angle * np.sign(x))
        q = View(v, t, w @ v[t[i]], [np.sin(a), -np.cos(a), 0], 7.6, (900, 900))
        assert q.inside.all()
        u = q.sample(uv, True).reshape(900, 900, 2).astype("f")

        def field(name, origin, scale, fall):
            tex = pits[name]
            uu, vv = ((u - np.float32(origin)) / np.float32(scale)).transpose(2, 0, 1)
            val = cv2.remap(
                tex,
                uu * tex.shape[1] - 0.5,
                (1 - vv) * tex.shape[0] - 0.5,
                cv2.INTER_CUBIC,
                borderMode=cv2.BORDER_REPLICATE,
            )
            return (val.astype("f") / 65535 - 0.2) / 7.5, np.clip(
                fall * np.minimum.reduce([uu, 1 - uu, vv, 1 - vv]), 0, 1
            )

        base, _ = field("Relief", [0, 0], [1, 1], 1)
        h = base.copy()
        for tag, org, scale, fall in [
            ("EdgeR", [0.06, 0.28], [0.07, 0.28], 16),
            ("EdgeL", [0.62, 0.28], [0.07, 0.28], 16),
            ("Macro", [0.1, 0.28], [0.56, 0.28], 24),
            ("Central", [0.30, 0.375], [0.15, 0.15], 12),
        ]:
            f, weight = field(tag, org, scale, fall)
            h += weight * (f - h)
        old = ref.pits(source)

        def contrast(folder):
            color = cv2.imread(str(folder / (name + ".png"))).astype("f")
            gray = cv2.cvtColor(color, cv2.COLOR_BGR2GRAY)
            return dict(
                meanRGB=color.mean((0, 1))[::-1],
                rmsHighPass=(gray - cv2.GaussianBlur(gray, (0, 0), 3)).std(),
                peak=float(np.percentile(gray, 99)),
            )

        corrs = [np.corrcoef(val.ravel(), old.ravel())[0, 1] for val in (base, h)]
        results[name] = dict(
            source=ref.measure(old),
            baked=ref.measure(h),
            correlation4K=corrs[0],
            correlationLocal=corrs[1],
            maeMm=abs(old - h).mean(),
            original=contrast(skin / "views"),
            game=contrast(root / "views"),
        )
        if name in ("tip", "wingL", "foldR", "cheekL", "sideR"):
            for tag, val in [("А4.1.4", old), ("Один атлас 4K", base), ("С локальными картами", h)]:
                im = Image.fromarray(np.uint8(np.clip(val * 9700, 0, 255))).convert("RGB")
                patches.append((name + "   /   " + tag, im.crop((180, 180, 720, 520))))
        print(name, corrs, flush=True)
    assert len(results) == 12
    sheet(
        "pits",
        "Положение фоновых пор   /   фрагменты 100 %",
        "Светлый центр — углубление   ·   исходное поле Pits mm и его проекция из UV0   ·   118,4 пикселя на мм",
        patches,
        3,
        540,
        340,
    )
    report("pores", results)


if __name__ == "__main__":
    check_masks()
    detail()
    repeat()
