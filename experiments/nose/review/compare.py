"""Compare captures without rounding. Preserve independent run numbers and wall timestamps."""

import argparse
import csv
import json
import re
import shutil
from pathlib import Path

from PIL import Image, ImageChops

from capture import digest
from journal import read


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def csv_rows(file):
    with file.open(encoding="utf-8-sig", newline="") as src:
        return list(csv.DictReader(src))


def portable(name):
    return re.sub(r"/r[0-9]+-f", "/r-f", name)


def same_index(root):
    for row in csv_rows(root / "frames.csv"):
        # A K8 blade decision is embedded and also compared in full in replay().
        if row.get("decisions"):
            details = json.loads(row["decisions"])
            for item in details:
                if str(item.pop("run")) != row["run"]:
                    raise ValueError("stale blade decision")
                if not row.get("sourceRun"):
                    item.pop("frame", None)
            row["decisions"] = details
        if row.get("layout"):
            if row["run"] != row["captureRun"]:
                raise ValueError("crossed session")
            if not row.get("sourceRun"):
                row.pop("frame", None)
            elif row["sourceRun"] == row["run"]:
                row["sourceRun"] = "self"
            for k in ("run", "captureRun"):
                row.pop(k, None)
        row["png"] = portable(row.get("png", ""))
        yield row


def replay(root, name):
    s = load(root / "episodes" / (name + ".json"))
    rows = read(root / "journals" / (name + ".jsonl"))
    run = s.pop("run")
    for f in s["frames"]:
        if f.pop("run") != run:
            raise ValueError(f"{name} crossed session")
        for p in f["shots"]:
            p["png"] = portable(p["png"])
    legacy = not rows or "sourceRun" not in rows[0]
    for row in rows:
        if row.pop("run") != run:
            raise ValueError(f"{name} stale journal")
        if row.get("sourceRun") == run:
            row["sourceRun"] = "self"
        row.pop("arrival", None)
        if legacy:
            row.pop("frame", None)  # legacy K8 writes Time.frameCount of the editor
    return run, s, rows


def compare(first, second, dest):
    dest.mkdir(parents=True, exist_ok=True)
    stats = {"index": list(same_index(first)) == list(same_index(second)), "series": []}
    differences = []
    with (dest / "images.csv").open("w", encoding="utf-8", newline="") as out:
        writer = csv.writer(out)
        writer.writerow(["first", "second", "sha256", "repeatSha256", "identical"])
        for src in sorted((first / "episodes").glob("*.json")):
            name = src.stem
            run, a, journal = replay(first, name)
            other, b, again = replay(second, name)
            summary = {
                "layout": name,
                "run": run,
                "secondRun": other,
                "samples": len(a["frames"]),
                "inputs": a["inputs"] == b["inputs"],
                "journal": journal == again,
                "rows": len(journal),
                "statesAndCameras": a == b,
                "png": 0,
                "identical": 0,
                "video": digest(first / "videos" / (name + ".mp4"))
                == digest(second / "videos" / (name + ".mp4")),
            }
            stats["series"].append(summary)
            for f in a["frames"]:
                for s in f["shots"]:
                    left = s["png"].replace("/r-f", f"/r{run}-f")
                    right = s["png"].replace("/r-f", f"/r{other}-f")
                    x, y = first / left, second / right
                    dx, dy = digest(x), digest(y)
                    summary["png"] += 1
                    summary["identical"] += int(dx == dy)
                    writer.writerow([left, right, dx, dy, dx == dy])
                    if dx != dy:
                        folder = dest / name / x.stem
                        folder.mkdir(parents=True, exist_ok=True)
                        shutil.copyfile(x, folder / "first.png")
                        shutil.copyfile(y, folder / "repeat.png")
                        with Image.open(x) as one, Image.open(y) as two:
                            diff = ImageChops.difference(one, two)
                            diff.save(folder / "difference.png")
                            differences.append(
                                {
                                    "file": left,
                                    "extrema": diff.getextrema(),
                                    "bounds": diff.getbbox(),
                                }
                            )
    stats["differences"] = differences
    (dest / "repeat.json").write_text(json.dumps(stats, indent=2), encoding="utf-8")
    print(stats["series"], stats["index"], len(differences))
    return (
        stats["index"]
        and not differences
        and all(
            s["inputs"] and s["journal"] and s["statesAndCameras"] and s["video"]
            for s in stats["series"]
        )
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("first", type=Path)
    parser.add_argument("second", type=Path)
    args = parser.parse_args()
    raise SystemExit(not compare(args.first, args.second, args.first / "comparisons"))
