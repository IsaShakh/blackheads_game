"""Blender 5.2.6 -b --factory-startup --python-exit-code 1 -P finger_pads.py

Bake the rounded pad meridian, in mm. Both hands use the same material
coordinates. Unity seats the rings on the actual 24-point contact contour.
"""
import json
import math
from pathlib import Path

import bpy
import bmesh

destination = Path(__file__).resolve().parents[4] / "Game/Assets/Blackheads/Face/Variant02"
assert bpy.app.background and bpy.app.version == (5, 2, 6)
bpy.context.scene.unit_settings.scale_length = .001

# Radius along and across the pair, height, distance out towards the knuckle.
# The terminal ring is tucked into the back, outside the central window.
rings = [(2*r, 1.5*r, .54*r*r, 0) for r in (0, .1, .2, .3, .4, .5, .6, .7, .8, .9, 1)]
rings.extend([
    (2.12, 1.68, .69, .045), (2.24, 1.91, .90, .14),
    (2.40, 2.19, 1.18, .32), (2.62, 2.47, 1.54, .62),
    (2.91, 2.75, 1.96, 1.02), (3.25, 3.12, 2.43, 1.60),
    (3.91, 3.52, 2.99, 2.58), (4.72, 3.94, 3.58, 3.83),
    (5.71, 4.29, 4.20, 5.38), (6.88, 4.60, 4.88, 7.24),
    (8.19, 4.88, 5.60, 9.38), (9.48, 5.10, 6.35, 11.68),
    (10.62, 5.28, 7.10, 14.02), (11.32, 5.38, 7.84, 16.12),
    (11.56, 5.40, 8.55, 17.94), (11.30, 5.26, 9.25, 19.53),
    (10.48, 4.93, 9.94, 20.86), (9.19, 4.45, 10.58, 21.93),
    (7.41, 3.81, 11.16, 22.74), (5.21, 2.85, 11.64, 23.31),
    (2.76, 1.58, 11.95, 23.65), (0, 0, 12.06, 23.76),
])

for side in (-1, 1):
    mesh = bmesh.new()
    previous = []
    for rx, ry, h, dx in rings:
        ring = []
        for j in range(48 if rx else 1):
            t = math.tau*j/48
            ring.append(mesh.verts.new((side*dx+rx*math.cos(t), ry*math.sin(t), h)))
        if previous:
            for j in range(48):
                face = [previous[j % len(previous)], previous[(j+1) % len(previous)],
                        ring[(j+1) % len(ring)], ring[j % len(ring)]]
                mesh.faces.new(list(dict.fromkeys(face)))
        previous = ring
        assert dx - rx >= -2.11
    mesh.normal_update()
    assert all(v.is_manifold for v in mesh.verts)
    assert mesh.calc_volume(signed=True) > 0
    print(side, len(mesh.verts), "vertices", mesh.calc_volume(), "mm3")
    mesh.free()

data = dict(rings=[dict(x=round(x, 6), y=round(y, 6), z=round(h, 6), w=d) for x, y, h, d in rings])
(destination / "FingerPads.json").write_bytes((json.dumps(data, indent=2)+"\n").encode())
