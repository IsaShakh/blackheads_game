"""A4.1.4 cameras, encoder and tracking references. All video frames are new."""

import sys
import shutil
import cv2
from PIL import Image
from common import root, cache, report
from draw import sheet

skin = root.parent / "skin"
sys.path.insert(0, str(skin))
import encode


def main():
    shutil.copyfile(skin / "tracking.npz", cache / "tracking.npz")
    clips = [s for s in sys.argv if s in encode.CLIPS] or list(encode.CLIPS)
    results = {}
    for tag in clips:
        if "--audit" not in sys.argv:
            encode.ROOT = root
            encode.encode(tag)
        encode.ROOT = cache
        shutil.copyfile(root / (tag + ".mp4"), cache / (tag + ".mp4"))
        results[tag] = encode.audit(tag)
        print(tag, results[tag], flush=True)
        items = []
        for name, folder in [("А4.1.4", skin), ("А4.1.5", root)]:
            v = cv2.VideoCapture(str(folder / (tag + ".mp4")))
            for f in range(0, encode.CLIPS[tag][0], (encode.CLIPS[tag][0] - 1) // 4):
                v.set(cv2.CAP_PROP_POS_FRAMES, f)
                ok, im = v.read()
                assert ok
                items.append((name + "   /   " + str(f), Image.fromarray(im[:, :, ::-1])))
            v.release()
        sheet(
            "motion-" + tag,
            tag + "   /   движение камеры",
            "Одинаковые траектории   ·   каждый кадр декодирован из своего MP4   ·   24 кадра в секунду",
            items,
            5,
            414,
            444 if tag in ("zoom", "turn") else 276,
        )
    if len(clips) == 4:
        report("motion", results)


if __name__ == "__main__":
    main()
