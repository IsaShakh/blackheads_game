"""Visual diagnostics from actual positions, imported triangles, masks and UV0."""

from PIL import Image, ImageDraw
import json
import cv2
import igl
from common import np, cache, root, art, load, normals, report
from draw import View, sheet, heat, label
from layout import zones

m = dict(np.load(cache / "mesh.npz"))
v, t = m["v"], m["t"]
mask = dict(np.load(cache / "mask.npz"))
atlas = dict(np.load(cache / "atlas.npz"))
error = np.load(cache / "peaks.npy")
source = json.loads((root / "export/Anchors.json").read_text())
colors = np.array([[68, 76, 82], [252, 174, 76], [58, 199, 177], [104, 155, 241]], float)


def outline():
    # Match the orthographic frame in all columns, no automatic recentering.
    rows = []
    measurements = {}
    basis = [("Head", "Исходник"), ("final", "Игровая"), ("round", "FBX")]
    for angle in (-90, -45, 0, 45, 90):
        a = np.radians(angle)
        targets = []
        for key, title in basis:
            p, f = load(key)
            n = np.load(cache / (("mesh" if key == "final" else key) + ".npz"))["n"]
            q = View(p, f, [0, 69, 12], [np.sin(a), -np.cos(a), 0], 211, (1550, 1920))
            im = q.image(q.gray(n))
            rows.append((str(angle) + "°   " + title, im.resize((410, 508), Image.Resampling.LANCZOS)))
            targets.append(q.inside.astype("uint8"))
        a, b, c = targets
        img = np.zeros((*a.shape, 3), np.uint8)
        img[a > 0] = [71, 84, 95]
        edges = [cv2.morphologyEx(x, cv2.MORPH_GRADIENT, np.ones((3, 3), "uint8")) for x in (a, b)]
        img[edges[0] > 0] = [235, 231, 211]
        img[cv2.dilate(cv2.absdiff(a, b), np.ones((7, 7), "uint8")) > 0] = [251, 112, 81]
        drift = max(
            cv2.distanceTransform(1 - s, cv2.DIST_L2, 5)[r > 0].max() for r, s in (edges, edges[::-1])
        )
        measurements[angle] = dict(
            changed=int((a != b).sum()), boundaryMaxPx=drift, importedVsGame=int((b != c).sum())
        )
        rows.append(("Расхождение  /  ×7 для метки", Image.fromarray(img).resize((410, 508))))
        print(angle, measurements[angle], flush=True)
    sheet(
        "shape",
        "Одна камера и серый материал   /   поверхность кожи",
        "Ортографическая ширина 211 мм   ·   контуры измерены на 1550 × 1920   ·   красный показывает пиксели различий",
        rows,
        4,
        410,
        508,
    )
    report("silhouette", measurements)


def masks():
    values = mask["mask"]
    flags = mask["tags"]
    charts = []
    for axis, center, width in [([0, -1, 0], [0, 0, 1], 136), ([0, -1, -1.23], [0, -9, -5], 44)]:
        q = View(v, t, center, axis, width, (1460, 696))
        gray = q.gray(m["n"])
        idx = q.idx
        rgb = gray * 0.26 + colors[values[idx]] * 0.75
        block = np.array([[76, 175, 148], [69, 82, 94], [254, 175, 78], [240, 72, 81]])
        base = q.image(rgb)
        charts.extend([("Все зоны", base), ("Ограничения", q.image(0.25 * gray + 0.78 * block[flags[idx]]))])
        if width > 100:
            pts = base.copy()
            pen = ImageDraw.Draw(pts)
            for p in source["anchors"]:
                x, z, y = np.array(list(p["position"].values())) * 1000
                u, w, _ = q.project(np.array([x, y, z]))
                pen.ellipse((u - 6, w - 6, u + 6, w + 6), fill="white", outline="black", width=2)
                sign = -1 if x < 0 else 1
                offset = {"Wing": (-27, -36), "Before": (-20, 48), "Fold": (8, 78), "After": (42, 44)}
                dx, dy = offset.get(p["name"][:-1], (21, -23))
                a, b = u + dx * sign, w + dy
                pen.line([(u, w), (a, b)], fill="#EAEDED", width=2)
                pen.ellipse((a - 14, b - 14, a + 14, b + 14), fill="#192833")
                label(pts, str(p["id"]), (a - 5 * len(str(p["id"])), b - 10), 17, "#FFFFFF", True)
            pts.save(art / "anchors.png")
            separate = []
            for j, name in enumerate(zones, 1):
                separate.append((name, q.image(np.where((values[idx] == j)[:, None], rgb, gray * 0.6))))
            u = q.sample(m["uv"], True)
            tex = cv2.imread(str(root / "maps/Zones.png"))
            oil, soft, _ = tex[
                np.clip(((1 - u[:, 1]) * 4096).astype(int), 0, 4095),
                np.clip((u[:, 0] * 4096).astype(int), 0, 4095),
            ].T
            separate.extend(
                [
                    ("Softness", q.image(heat(soft, 0, 255))),
                    ("Oil", q.image(heat(oil, 0, 255))),
                    ("Зазор  /  0–5 мм", q.image(heat(mask["clearance"][idx], 0, 5))),
                ]
            )
            sheet(
                "zones",
                "Карта размещения и материал",
                "Порог Zones.R ≥ 0,5   ·   статистика по номеру треугольника   ·   мягкость и жирность показаны отдельно",
                separate,
                2,
                810,
                386,
            )
    sheet(
        "masks",
        "Расположение целей   /   вид спереди и снизу",
        "Слева — нос и щёки   ·   справа — разрешено зелёным, отступ янтарным, стенки ноздрей красным, вне зон серым",
        charts,
        2,
        920,
        439,
    )


def topology():
    items = []
    for name in ("lean", "base", "fine", "final"):
        p, f = load(name)
        q = View(p, f, [17, -8, 1], [0.48, -1, 0], 26, (720, 500))
        items.append(
            (
                name + "   /   " + f"{len(f):,}".replace(",", " ") + " треугольников",
                q.image(q.wire(q.gray(normals(p, f)))),
            )
        )
    sheet(
        "density",
        "Крыло, складка и щека   /   одна проекция",
        "Расслабление по касательной и возврат на поверхность   ·   справа внизу выбранный вариант",
        items,
        2,
        720,
        500,
    )
    items = []
    for axis, center, width in [
        ([0, -1, 0], [0, 0, 15], 174),
        ([1, 0, 0], [0, 76, 15], 210),
        ([0, -1, -0.7], [0, -11, -4], 43),
        ([0.58, -1, 0], [25, 0, 5], 74),
        ([0, -1, 0], [20, 5, 33], 28),
        ([0.8, 1, -0.9], [0, 100, -77], 171),
    ]:
        q = View(v, t, center, axis, width, (605, 586))
        items.extend(
            [
                ("Поверхность", q.image(q.gray(m["n"]))),
                ("Максимум по треугольнику", q.image(heat(error[q.idx], 0, 0.04 if width < 100 else 0.14))),
                (
                    "Отклонение нормалей",
                    q.image(heat(np.load(cache / "error.npz")["direction"][q.idx], 0, 5)),
                ),
            ]
        )
    sheet(
        "deviation",
        "Расстояние от скульптуры   /   локальные отклонения",
        "Синий → красный   ·   до 0,14 мм на общих планах, до 0,04 мм на деталях   ·   угол в центре грани от 0° до 5°",
        items,
        3,
        595,
        575,
    )


def uv_review():
    ids = mask["index"]
    empty = ids < 0
    img = np.zeros((4096, 4096, 3), "uint8")
    img[~empty] = [215, 229, 224]
    polys = np.rint(m["uv"] * [4096, -4096] + [0, 4096]).astype("i")
    cv2.polylines(img, list(polys), True, (30, 47, 63), 1, cv2.LINE_AA)
    cv2.imwrite(str(art / "uv.png"), img[:, :, ::-1])
    items = []
    z = colors[mask["mask"][ids]].astype("uint8")
    z[empty] = 0
    items.append(("Треугольники", Image.fromarray(img)))
    items.append(("Игровые области", Image.fromarray(z)))
    for field, name, a, b in [
        ("density", "Плотность  /  0…20 текселей на мм", 0, 20),
        ("stretch", "Отношение масштабов  /  1…3", 1, 3),
    ]:
        tex = heat(atlas[field], a, b)[ids]
        tex[empty] = 0
        items.append((name, Image.fromarray(tex)))
    sheet(
        "atlas",
        "UV0   /   12 островов",
        "Резерв 20 px по краям ячеек   ·   от синего к красному   ·   шкала для 4096²",
        items,
        2,
        780,
        780,
    )
    items = []
    adj = igl.triangle_triangle_adjacency(t)[0]
    seam = (atlas["label"][adj] != atlas["label"][:, None]).any(1)
    for axis in ([0, -1, 0], [0.8, -1, 0], [1, 0, 0], [0, -1, -1.4]):
        underside = axis[-1] != 0
        q = View(v, t, [0, -9, -5] if underside else [0, 62, 18], axis, 40 if underside else 201, (580, 665))
        gray = q.gray(m["n"])
        uv = q.sample(m["uv"], True)
        checker = np.floor(uv * 64).sum(1) % 2
        items.extend(
            [
                ("Контрольный рисунок", q.image(gray * (0.45 + 0.56 * checker[:, None]))),
                ("Разрезы", q.image(np.where(seam[q.idx, None], [250, 77, 62], gray))),
                ("Нормали", q.image(q.sample(m["n"], True) * 127 + 128)),
            ]
        )
    sheet(
        "checker",
        "Швы и направления нормалей",
        "UV0   ·   сетка 64 × 64   ·   красные грани касаются разреза   ·   нормали в Blender XYZ",
        items,
        3,
        545,
        625,
    )


if __name__ == "__main__":
    masks()
    topology()
    uv_review()
    outline()
