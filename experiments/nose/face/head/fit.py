"""Compare projected contours to the three approved views, without editing them."""
from pathlib import Path
import json
import sys
import bpy
import numpy as np

HERE = Path(__file__).resolve().parent
# Vertical placement by corneal height and menton. Horizontal registration:
# eye midpoint for two visible eyes, nasal tip in the strict profile.
VIEWS = {'front': (561, 590, 1168), 'aligned': (397, 590, 1165),
         'left90': (72, 567, 1121)}
# Manually checked left/right contours on the approved front, 1086 x 1448.
JAW = [(860, 244, 883), (880, 247, 881), (900, 251, 877), (920, 255, 873),
       (940, 262, 866), (960, 270, 858), (980, 280, 848), (1000, 294, 834),
       (1020, 310, 818)]
# Hair and ear overlap the side of the face. The preauricular boundary
# is an approximate guide for width, not the outer edge of the pinna.
ARCH = [(640, 210, 916), (660, 209, 918), (680, 209, 919), (700, 211, 918),
        (720, 212, 914), (740, 216, 908), (760, 220, 902), (780, 225, 896),
        (800, 232, 892), (820, 236, 890)]
# At the far cheek the background is visible. Mark the first skin
# pixel on each row of three-quarter.png (red minus blue above 17).
FAR = [(640, 198), (660, 192), (680, 186), (700, 182), (720, 180),
       (740, 180), (760, 182), (780, 186), (800, 191), (820, 199)]
# Manual points at the tonal border under the chin. X and Y in the
# original unwarped front image. This is separate from row widths.
MENTON = [(340, 1047), (360, 1063), (380, 1084), (400, 1099), (420, 1107),
          (440, 1119), (460, 1139), (480, 1150), (500, 1157), (520, 1164),
          (540, 1168), (560, 1168), (580, 1168), (600, 1166), (620, 1162),
          (640, 1153), (660, 1144), (680, 1129), (700, 1116), (720, 1106),
          (740, 1090), (760, 1071), (780, 1055)]
NECK = [(1100, 325, 800), (1140, 324, 804), (1180, 314, 813), (1220, 289, 832)]


# Skin-to-background boundary of concept/profile.png, in native pixels.
# The hair, brows and eyelashes are excluded. Rows are sampled on the
# left outline and columns in the recess at the underside of the jaw.
PROFILE = {
    'forehead': (240, 20, [234, 221, 210, 200, 192, 185, 179, 174, 170, 167, 165]),
    'brow': (460, 20, [165, 165, 170, 173, 175, 177, 174]),
    'bridge': (600, 20, [168, 157, 146, 133, 119, 103]),
    'tip': (720, 20, [85, 74, 72, 80, 104]),
    'philtrum': (820, 10, [138, 138, 135, 131, 124]),
    'lips': (870, 10, [120, 120, 121, 126, 134, 140, 134, 132, 131, 134, 138, 152]),
    'chin': (990, 10, [161, 164, 164, 161, 158, 156, 156, 157, 159, 163, 168, 176, 189]),
    'throat': (1130, 10, [424, 429, 433, 439, 443, 447, 451, 455, 459, 462, 464, 467, 470, 472, 475]),
    'under': (220, 20, [1120, 1120, 1119, 1116, 1113, 1109, 1105, 1101, 1099, 1103])
}


def profile_scores(px, py, pole):
    scores = {'cornea_x': round(float(pole), 1)}
    for label, (start, step, reference) in PROFILE.items():
        levels = start+np.arange(len(reference))*step
        if label == 'under':
            observed = [float(py[np.abs(px-col) < 1.65].max()) for col in levels]
        else:
            observed = [float(px[np.abs(py-row) < 1.65].min()) for row in levels]
        delta = np.array(observed)-reference
        scores[label] = dict(mae=round(float(abs(delta).mean()), 2),
                             maximum=round(float(abs(delta).max()), 2),
                             measured=np.round(observed, 1).tolist())
    print('Profile errors (px)', {k: v['mae'] for k, v in scores.items() if isinstance(v, dict)})
    return scores


def positions(mesh):
    co = np.empty((len(mesh.vertices), 3), 'f')
    mesh.vertices.foreach_get('co', co.ravel())
    return co


def edges(px, py, region, levels):
    # Front/back samples may be closer than the visible edge. Use extrema
    # of each thin row of projected vertices. Neither side is mirrored.
    out = []
    for y in levels:
        i = region & (np.abs(py-y) < 1.65)
        if i.any():
            out.append((y, round(float(px[i].min()), 2), round(float(px[i].max()), 2)))
    return out


def view(name, face, eyes):
    cx, ey, chin = VIEWS[name]
    camera = bpy.data.objects[name]
    matrix = np.array(camera.matrix_world.inverted(), 'f')
    def project(vertices):
        a, b, d = (vertices @ matrix[:3, :3].T + matrix[:3, 3]).T
        return -a/d, b/d
    x, y, z = face.T
    pu, pv = project(eyes[:1] if name == 'left90' else eyes)
    u, v = project(face)
    chin_zone = (z < -58) & (y < 22) & (abs(x) < 26)
    scale = (chin-ey)/(v[chin_zone].max()-pv.mean())
    origin = pu.mean()
    if name == 'left90':
        origin = u[(z >= -6) & (z <= 7) & (np.abs(x) < 14)].min()
    px = cx + (u-origin)*scale
    py = ey + (v-pv.mean())*scale
    # Deliberately measure skin without hair, with the same masks for both
    # meshes. The anterior envelope separates the chin from the neck.
    jaw = (y < 29+.71*abs(x)) & (z < -10)
    neck = (y > 52) & (z < -51)
    jaw_row = edges(px, py, jaw, [row for row, *_ in JAW])
    neck_row = edges(px, py, neck, [row for row, *_ in NECK])
    print(name, 'crown', round(float(py.min())), 'eyes', (cx + (pu-origin)*scale).round(1))
    scores = profile_scores(px, py, cx+(pu[0]-origin)*scale) if name == 'left90' else {}
    if name == 'front':
        arch_row = edges(px, py, y < 72, [row for row, *_ in ARCH])
        for label, obs, ref in [('jaw', jaw_row, JAW), ('neck', neck_row, NECK),
                                ('arch', arch_row, ARCH)]:
            widths = {row: hi-lo for row, lo, hi in obs}
            errors = np.array([widths[row] - (hi-lo) for row, lo, hi in ref])
            mae = float(abs(errors).mean())
            scores[label] = dict(mae=round(mae, 3), sample=obs, reference=ref)
            print(label, 'delta width', errors.round(1), 'MAE', round(mae, 3))
    if name == 'aligned':
        sample = edges(px, py, y < 72, [row for row, _ in FAR])
        delta = np.array([lo-ref for (_, lo, _), (_, ref) in zip(sample, FAR, strict=True)])
        scores['far'] = dict(mae=round(float(abs(delta).mean()), 3),
                             sample=sample, reference=FAR)
        print('Far cheek delta X', delta.round(1), 'MAE', scores['far']['mae'])
    # Bin by screen coordinate for the contour plot. At this scale ears,
    # neck and mandible can occupy the same image row.
    def outline(a, b, region, lo, hi):
        idx = np.rint(a[region]/5).astype(int)
        col = b[region]
        keep = (idx >= 0) & (idx <= hi//5)
        index = idx[keep]
        first, last = np.full(hi//5+1, np.inf), np.full(hi//5+1, -np.inf)
        np.minimum.at(first, index, col[keep])
        np.maximum.at(last, index, col[keep])
        return [[int(i*5), round(float(first[i]), 1), round(float(last[i]), 1)]
                for i in np.flatnonzero(np.isfinite(first)) if i*5 >= lo]
    full = outline(py, px, np.ones_like(x, bool), 0, 1270)
    # Only the anterior lower border is plotted across the neck. Stop
    # before the ear where the jawline becomes an internal tonal boundary.
    end = {'front': 842, 'aligned': 766, 'left90': 410}[name]
    start = {'front': 280, 'aligned': 295, 'left90': 165}[name]
    region = (z < -21) & (y < 26+.36*abs(x)) if name != 'left90' else z < -21
    under = outline(px, py, region, start, end)
    if name == 'front':
        lower = {i: y for i, _, y in under}
        delta = np.array([lower[i]-y for i, y in MENTON])
        scores['menton'] = dict(mae=round(float(abs(delta).mean()), 3),
                                reference=MENTON, sample=[(i, lower[i]) for i, _ in MENTON])
        print('Lower arc MAE', scores['menton']['mae'], 'maximum', abs(delta).max())
    factor = camera.data.lens/camera.data.sensor_width
    anchor = [.4+float(origin)*factor, .5+float(pv.mean())*factor,
              .5+float(v[chin_zone].max())*factor]
    print('anchor at height 940', np.round(940*np.array(anchor), 1))
    return dict(anchor=anchor, scores=scores, full=full, under=under)


def side_anchor(camera, face, pole):
    """Crop centre, corneal level and menton at the portrait lens settings."""
    matrix = np.array(camera.matrix_world.inverted(), 'f')
    x, y, z = face.T
    chin = (z < -58) & (y < 22) & (abs(x) < 26)
    tip = (z >= -6) & (z <= 7) & (np.abs(x) < 14)
    def project(vertices):
        a, b, d = (vertices @ matrix[:3, :3].T + matrix[:3, 3]).T
        return -a/d, b/d
    factor = (131 if camera.name == 'side85' else 102)/camera.data.sensor_width
    eye = float(project(pole)[1])
    bottom = float(project(face[chin])[1].max())
    nose = float(project(face[tip])[0].min())
    centre = nose + (526-72)*(bottom-eye)/554
    return [round(940*(base+pos*factor), 2)
            for base, pos in ((.4, centre), (.54, eye), (.54, bottom))]


def report(mesh, left, right):
    xyz = positions(mesh)
    poles = np.array([positions(eye)[0] for eye in (left, right)])
    result = {k: view(k, xyz, poles) for k in VIEWS}
    x, y, z = xyz.T
    # In object space, exclude the neck cut from skull height and ears
    # from the temporal measurement. Same section and masks for both heads.
    jaw = (y < 22) & (abs(x) < 26)
    vertex = xyz[z.argmax()]
    metrics = dict(height=z.max()-z[jaw].min(), vertex_y=vertex[1], vertex_z=vertex[2],
                   occiput_y=y[z > 0].max(), temple_width=np.ptp(x[abs(z-58) < .6]),
                   parietal_width=np.ptp(x[abs(z-92) < .6]))
    result['profile_anchors'] = {
        name: side_anchor(bpy.data.objects[name], xyz, poles[0])
        for name in ('near_profile', 'side85', 'left90') if name in bpy.data.objects}
    result['mm'] = {key: round(float(value), 2) for key, value in metrics.items()}
    print('Anatomical sections (mm)', result['mm'])
    return result


def arch_change(new, old):
    """Vertex deltas are meaningful only on the same ordered topology."""
    a, b = positions(new), positions(old)
    if a.shape != b.shape or len(new.loops) != len(old.loops):
        return None
    ids = [np.empty(len(m.loops), 'i') for m in (new, old)]
    for mesh, vertices in zip((new, old), ids):
        mesh.loops.foreach_get('vertex_index', vertices)
    if not np.array_equal(*ids):
        return None
    shift = np.abs(b[:, 0])-np.abs(a[:, 0])
    report = {}
    for sign in (-1, 1):
        peak = int(np.argmax(np.where(sign*b[:, 0] > 0, shift, -np.inf)))
        report[str(sign)] = dict(inward=round(float(shift[peak]), 4),
                                 source=np.round(b[peak].astype(float), 3).tolist())
    print('Lateral setback per side (mm)', report)
    return report


if __name__ == '__main__':
    meshes = [bpy.data.objects[name].data for name in ('Head', 'Globe.L', 'Globe.R')]
    data = {'current': report(*meshes)}
    for option in ('--before', '--arch-before'):
        if option not in sys.argv:
            continue
        src = Path(sys.argv[sys.argv.index(option)+1]).resolve()
        with bpy.data.libraries.load(str(src)) as (lib, items):
            assert all(mesh.name in lib.meshes for mesh in meshes)
            items.meshes = [mesh.name for mesh in meshes]
        print('Previous mesh', src)
        data[option[2:]] = report(*items.meshes)
        if option == '--arch-before':
            data['setback'] = arch_change(meshes[0], items.meshes[0])
    target = HERE/'preview'/'contours.json'
    target.parent.mkdir(exist_ok=True)
    target.write_text(json.dumps(data), encoding='utf-8')
