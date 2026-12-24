"""Package linear bake sources and mip-ready working maps. No lighting in Albedo."""

import hashlib
import struct
import cv2
import numpy as np
from common import root, cache, report, zones


def clean(path):
    buf = path.read_bytes()
    chunks = bytearray(buf[:8])
    i = 8
    while i < len(buf):
        n = struct.unpack(">I", buf[i : i + 4])[0] + 12
        if buf[i + 4 : i + 8] in (b"IHDR", b"IDAT", b"IEND"):
            chunks.extend(buf[i : i + n])
        i += n
    return bytes(chunks)


maps = root / "maps"
masters = root / "source"
maps.mkdir(exist_ok=True)
masters.mkdir(exist_ok=True)
stats = {}


def write(name, data):
    if data.ndim == 3:
        data = data[:, :, [2, 1, 0, 3] if data.shape[2] == 4 else [2, 1, 0]]
    p = maps / (name + ".png")
    assert cv2.imwrite(str(p), data, [cv2.IMWRITE_PNG_COMPRESSION, 4])
    stats[name] = dict(
        shape=data.shape,
        dtype=str(data.dtype),
        bytes=p.stat().st_size,
        sha256=hashlib.sha256(p.read_bytes()).hexdigest(),
    )


def byte(a):
    return np.round(np.clip(a, 0, 1) * 255).astype("uint8")


def small(a):
    return cv2.resize(a, (2048, 2048), interpolation=cv2.INTER_AREA)


def pad_lookup(occupied, pad):
    border = (
        cv2.dilate(occupied.astype("uint8"), np.ones((2 * pad + 1, 2 * pad + 1), "uint8")) > 0
    ) & ~occupied
    ij = np.where(border)
    # Nearest valid texel, never carry colour through a narrow channel into another island.
    _, labels = cv2.distanceTransformWithLabels(
        (~occupied).astype("uint8"), cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL
    )
    src = np.flatnonzero(occupied)[labels[ij] - 1]
    return ij, np.unravel_index(src, occupied.shape)


def extend(data, valid):
    # Fill unused space *outside* existing gutters for coarse mips.
    # Preserve interior samples and the original 16 px fringe exactly.
    _, idx = cv2.distanceTransformWithLabels(
        (~valid).astype("uint8"), cv2.DIST_L2, 5, labelType=cv2.DIST_LABEL_PIXEL
    )
    data[~valid] = data[valid][idx[~valid] - 1]
    return data


def run():
    data = np.load(cache / "mask.npz")
    ids, owner = data["index"], data["mask"]
    flags = np.where(ids >= 0, owner[ids], 0)
    for i, name in enumerate(zones):
        write(name, (flags == i + 1).astype("uint8") * 255)
    write("Exclude", (flags == 0).astype("uint8") * 255)
    source = cache / "rebake"
    previous = None
    strips = []
    for name in [
        "Albedo",
        "Normal",
        "Surface",
        "Zones",
        "Film",
        "Relief",
        "Macro",
        "Central",
        "EdgeR",
        "EdgeL",
    ]:
        p = source / (name + ".png")
        (masters / p.name).write_bytes(clean(p))
        raw = cv2.imread(str(p), -1)
        assert raw.dtype == np.uint16 and raw.shape[2] == 4
        valid = raw[:, :, 3] > 0
        if name in ("Macro", "Central", "EdgeR", "EdgeL") or previous is None:
            dest, src = pad_lookup(valid, 64 if name == "Macro" else 16)
            previous = valid
        else:
            assert np.array_equal(previous, valid)
        raw[dest] = raw[src]
        if name in ("Macro", "Central", "Relief", "EdgeR", "EdgeL"):
            h = raw[:, :, 2].copy()
            h[raw[:, :, 3] == 0] = 32768
            if name != "Relief":
                # Modest inverse of the cubic lookup's high frequency roll-off.
                blur = cv2.GaussianBlur(h, (5, 5), 0.85)
                h = cv2.addWeighted(h, 1.66, blur, -0.66, 0)
                assert h.min() > 0 and h.max() < 65535
            if name.startswith("Edge"):
                strips.append(h)
            else:
                write("MicroHeight" if name == "Relief" else name, h)
        else:
            a = raw[:, :, 2::-1].astype("f") / 65535.0
            if name in ("Albedo", "Surface", "Film", "Zones"):
                a = extend(a, raw[:, :, 3] > 0)
            if name == "Albedo":
                assert a[valid].min() > 0
                write(name, byte(np.where(a < 0.0031308, 12.92 * a, 1.055 * a ** (1 / 2.4) - 0.055)))
            elif name == "Normal":
                assert (a[:, :, 2][valid] > 0.9).all()
                a[raw[:, :, 3] == 0] = (0.5, 0.5, 1.0)
                write(name, byte(a))
            elif name == "Zones":
                scatter = small(a[:, :, 0])
                a[:, :, 0] = flags > 0
                write(name, byte(a))
            elif name == "Film":
                write(name, byte(np.dstack([small(a), scatter])))
            else:
                write(name, byte(small(a)))
            del a
        print(name, flush=True)
        del raw
    write("Edges", np.hstack(strips))
    report("maps", stats)


if __name__ == "__main__":
    run()
