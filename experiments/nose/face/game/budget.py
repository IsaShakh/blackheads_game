"""Count bytes from imported formats. No assumptions about driver allocations or timings."""

import json
from common import reports, report


def chain(w, h, count):
    return [(max(w >> i, 1), max(h >> i, 1)) for i in range(count)]


def textures(lines):
    rows = {}
    for line in lines:
        name, fmt, dimensions, count = line.split()
        w, h = map(int, dimensions.split("x"))
        levels = chain(w, h, int(count.split("=")[1]))
        bpp = dict(R8=1, R16=2, RGB24=3, RGBA32=4)[fmt]
        pixels = sum(x * y for x, y in levels)
        blocks = sum(16 * ((x + 5) // 6) * ((y + 5) // 6) for x, y in levels)
        rows[name] = dict(
            level0=w * h * bpp,
            withMips=pixels * bpp,
            widenRGB=pixels * (4 if bpp == 3 else bpp),
            astc6KeepScalar=blocks if bpp >= 3 else pixels * bpp,
            astc6All=blocks,
        )
    totals = {k: sum(r[k] for r in rows.values()) for k in next(iter(rows.values()))}
    return dict(bytes=rows, MiB={k: v / 2**20 for k, v in totals.items()})


def mesh(v, f, element):
    vertex, indices = v * 48, f * 3 * element
    return dict(
        vertex=vertex,
        indices=indices,
        vertexAndIndexMiB=(vertex + indices) / 2**20,
        readablePlusGpuMiB=2 * (vertex + indices) / 2**20,
        positionAndIndicesMiB=(12 * v + indices) / 2**20,
        visibilityBytes=v * 4 + 64,
    )


if __name__ == "__main__":
    u = json.loads((reports / "unity.json").read_text())
    old = [
        name + " " + ("RGBA32" if name == "Normal" else "RGB24") + " 2048x2048 mips=12"
        for name in ["Albedo", "Normal", "Surface", "Zones"]
    ] + ["MicroHeight RGB24 512x512 mips=10"]
    assert u["baseStride"] == 48
    dense = u["denseEmptyVertices"] * u["denseEmptyStride"] + u["denseEmptyTriangles"] * 12
    result = dict(
        denseEmptyMiB=dense / 2**20,
        face=mesh(u["vertices"], u["triangles"], 4),
        maps=textures(u["maps"]),
        noseEstimate=mesh(24740, 48638, 2),
        noseMapsEstimate=textures(old),
    )
    print(result["face"], result["maps"]["MiB"], result["noseEstimate"], result["noseMapsEstimate"]["MiB"])
    report("budget", result)
