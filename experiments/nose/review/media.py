"""Check and encode the real, fixed-rate Unity stream. Never synthesize missing frames."""

import argparse
import csv
import json
import re
import subprocess
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import imageio_ffmpeg as ffmpeg
from PIL import Image, ImageChops

from capture import digest
from index import safe


def picture(item):
    path, w, h = item
    with Image.open(path) as im:
        im.verify()
    with Image.open(path) as im:
        extrema = im.convert("RGB").getextrema()
        if im.size != (w, h) or w >= h or all(a == b for a, b in extrema):
            raise ValueError(f"{path} empty or wrong resolution")
        r, g, b = im.convert("RGB").split()
        if ImageChops.subtract(ImageChops.darker(r, b), g).getextrema()[1] > 240:
            raise ValueError(f"{path} magenta")
    return digest(path)


def video(root, s, encode):
    name, fps = s["layout"], s["fps"]
    frames = [f for f in s["frames"] if f["movie"] >= 0]
    for i, f in enumerate(frames):
        expected = f"motion/{name}/{i:05}.png"
        if (
            f["movie"] != i
            or f["at"] != i / fps
            and abs(f["at"] - i / fps) > 1e-9
            or not any(p["png"] == expected for p in f["shots"])
        ):
            raise ValueError(f"discontinuous stream {expected}")
    dest = safe(root, f"videos/{name}.mp4")
    dest.parent.mkdir(exist_ok=True)
    exe = ffmpeg.get_ffmpeg_exe()
    if encode:
        subprocess.run(
            [
                exe,
                "-nostdin",
                "-loglevel",
                "error",
                "-n",
                "-framerate",
                str(fps),
                "-start_number",
                "0",
                "-i",
                str(root / "motion" / name / "%05d.png"),
                "-frames:v",
                str(len(frames)),
                "-an",
                "-c:v",
                "libx264",
                "-crf",
                "15",
                "-pix_fmt",
                "yuv420p",
                "-movflags",
                "+faststart",
                "-threads",
                "4",
                str(dest),
            ],
            check=True,
        )
    probe = subprocess.run(
        [
            exe,
            "-nostdin",
            "-hide_banner",
            "-xerror",
            "-i",
            str(dest),
            "-an",
            "-f",
            "null",
            "-",
        ],
        check=True,
        capture_output=True,
        encoding="utf-8",
        errors="replace",
    ).stderr
    (root / "validation" / (name + ".txt")).write_text(probe, encoding="utf-8")
    n = int(re.findall(r"frame=\s*(\d+)", probe)[-1])
    metadata = next(ffmpeg.read_frames(str(dest)))
    if (
        metadata["size"] != (540, 960)
        or n != len(frames)
        or metadata["fps"] != fps
        or "Audio:" in probe
        or abs(metadata["duration"] - n / fps) > 0.00501
    ):
        raise ValueError(probe)
    return {
        "name": name,
        "frames": n,
        "fps": fps,
        "duration": n / fps,
        "reported": metadata["duration"],
        "resolution": metadata["size"],
        "codec": metadata["codec"],
        "audio": False,
        "sha256": digest(dest),
    }


def check(root, encode=False):
    root = root.resolve(strict=True)
    report = root / "validation"
    report.mkdir(exist_ok=True)
    videos, items = [], []
    for path in sorted((root / "episodes").glob("*.json")):
        s = json.loads(path.read_text(encoding="utf-8-sig"))
        items.extend(
            (safe(root, p["png"]), p["width"], p["height"])
            for f in s["frames"]
            for p in f["shots"]
        )
        videos.append(video(root, s, encode))
    if not videos or not items or len({i[0] for i in items}) != len(items):
        raise ValueError("Missing or repeated media")
    with (
        ThreadPoolExecutor(4) as pool,
        (report / "png.csv").open("w", encoding="utf-8", newline="") as out,
    ):
        writer = csv.writer(out)
        writer.writerow(["path", "width", "height", "sha256"])
        for (path, w, h), sha in zip(items, pool.map(picture, items)):
            writer.writerow([path.relative_to(root).as_posix(), w, h, sha])
    result = {
        "ffmpeg": ffmpeg.get_ffmpeg_version(),
        "png": len(items),
        "videos": videos,
    }
    (report / "media.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(result)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("out", type=Path)
    p.add_argument("--encode", action="store_true")
    args = p.parse_args()
    check(args.out, args.encode)
