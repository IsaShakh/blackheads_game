"""Paired frames from existing cameras. No image registration or relighting."""

from PIL import Image
import numpy as np
from common import root, art
from draw import sheet


def stills():
    skin = root.parent / "skin/views"
    here = root / "views"
    concept = root.parent / "concept"
    labels = ["Анфас", "Три четверти L", "Профиль L", "Три четверти R", "Профиль R"]
    names = ["front", "left45", "left90", "right45", "right90"]

    def frames(folder, tag):
        return [(label + "   /   " + tag, folder / (name + ".png")) for name, label in zip(names, labels)]

    base = frames(skin, "А4.1.4")
    final = frames(here, "А4.1.5")
    refs = [("Вариант №2", concept / (p + ".png")) for p in ["front", "three-quarter", "profile"]]
    sheet(
        "identity",
        "Вариант №2   /   портрет",
        "Концепт для сверки внешности   ·   исходная голова и игровая сетка сняты одинаковыми камерами",
        sum([list(v) for v in zip(refs, base, final)], []),
        3,
        535,
        650,
    )
    sheet(
        "studio",
        "Пять ракурсов   /   портретное освещение",
        "Верхний ряд — А4.1.4   ·   нижний — А4.1.5 с теми же глазами и волосами   ·   исходные PNG 2160 × 2700",
        base + final,
        5,
        486,
        608,
    )

    def paired(path, title, names, folders, w=900, h=900):
        items = [
            (name + "   /   " + label, folder / (name + ".png"))
            for name in names.split()
            for label, folder in folders
        ]
        sheet(
            path,
            title,
            "Одинаковые камеры и свет   ·   сравнение по строкам слева направо",
            items,
            len(folders),
            w,
            h,
        )

    pair = [("А4.1.4", skin), ("А4.1.5", here)]
    paired(
        "nose",
        "Нос   /   поле 7,6 мм",
        "tip bridge wingL wingR",
        [("А2.3 в студии", skin.parent / "a23")] + pair,
    )
    paired("folds", "Переходы   /   поле 7,6 мм", "foldL joinL foldR joinR", pair)
    paired("cheeks", "Щёки   /   поле 7,6 мм", "cheekL sideL cheekR sideR", pair)
    paired(
        "light",
        "Скользящий свет   /   50 мм",
        "rakeL-pathL rakeR-pathL rakeL-pathR rakeR-pathR",
        pair,
        690,
        690,
    )
    paired("close", "Нейтральное освещение", "pathL pathR underL underR malarL malarR", pair, 604, 604)
    paired("detail", "Нейтральное освещение", "forehead chin lips lining", pair, 660, 660)
    paired(
        "resolution",
        "Выбор разрешения рельефа   /   поле 7,6 мм",
        "tip wingL cheekL sideR",
        [pair[0], ("Только высота 4K", art / "coarse"), pair[1]],
    )
    sheet(
        "edges",
        "Края щёк   /   поле 7,6 мм",
        "Центры X = ±59 мм, Z = 4 мм   ·   вид под углом 58°   ·   одинаковый игровой свет",
        [
            (side + "   /   " + title, art / "edge" / (prefix + side + ".png"))
            for side in "LR"
            for prefix, title in [
                ("source", "А4.1.4"),
                ("before", "До расширения"),
                ("game", "А4.1.5 с Edges"),
            ]
        ],
        3,
        900,
        900,
    )
    if (art / "import/tip.png").exists():
        paired(
            "roundtrip",
            "Обратный импорт с теми же картами   /   7,6 мм",
            "tip cheekL",
            pair + [("Из FBX", art / "import")],
        )


def channels():
    items = []
    for name in ["Albedo", "Normal", "Surface", "Film", "Zones", "MicroHeight", "Macro", "Central", "Edges"]:
        with Image.open(root / "maps" / (name + ".png")) as im:
            if im.mode.startswith("I"):
                arr = np.array(im, dtype="f") / 65535.0
                im = Image.fromarray(np.uint8(np.clip((arr - 0.5) * 8 + 0.5, 0, 1) * 255))
            im = im.convert("RGB")
            im.thumbnail((680, 680))
            items.append((name + ("  /  RGB" if name == "Film" else ""), im))
            if name == "Surface":
                items.append(("Шероховатость", im.getchannel("G")))
    sheet(
        "channels",
        "Карты материала   /   без освещения",
        "sRGB только для Albedo   ·   высота для просмотра усилена в восемь раз относительно середины шкалы",
        items,
        3,
        595,
        595,
    )


if __name__ == "__main__":
    stills()
    channels()
