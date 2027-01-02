"""Check the index, frames.csv, media manifest and the exact local paths of a review."""

import argparse
import csv
import json
from collections import Counter
from pathlib import Path

from index import safe
from journal import read


def verify(root):
    root = root.resolve(strict=True)
    links = Counter()

    def require(rel):
        target = safe(root, rel)
        if not target.is_file() or not target.stat().st_size:
            raise FileNotFoundError(rel)
        links[rel] += 1
        return target

    def rows(rel):
        with require(rel).open(encoding="utf-8-sig", newline="") as src:
            return list(csv.DictReader(src))

    report = json.loads(require("validation/index.json").read_text(encoding="utf-8"))
    media = json.loads(require("validation/media.json").read_text(encoding="utf-8"))
    require("index.html")
    movies = {v["name"]: v for v in media["videos"]}
    expected = {p["path"] for p in rows("validation/png.csv")}
    files = set()
    bindings = {}
    events = {}
    referenced = {}
    for path in sorted((root / "journals").glob("*.jsonl")):
        for record in read(path):
            if record["type"] == "transition":
                identity = (path.stem, str(record["run"]), str(record["Sequence"]))
                if identity in events:
                    raise ValueError(f"duplicate transition {identity}")
                events[identity] = record
    table = rows("frames.csv")
    if report.get("v1Status"):
        refs = json.loads(require("validation/v1.json").read_text(encoding="utf-8"))
        for ref in refs:
            require(ref["file"])
    for row in table:
        for key in ("journal", "series", "png", "video", "v1Comparison"):
            if row.get(key):
                require(row[key])
        if not row.get("png"):
            if row["status"] != "unverified":
                raise ValueError(row["missing"])
            continue
        png = row["png"]
        files.add(png)
        movie = movies[row["layout"]]
        time = float(row["videoAt"])
        if not 0 <= time < movie["duration"] or time != float(row["shotAt"]):
            raise ValueError(f"video time {png}")
        if (
            row.get("movieFrame")
            and abs(time - int(row["movieFrame"]) / movie["fps"]) > 1e-9
        ):
            raise ValueError(f"movie frame {png}")
        if not row.get("Sequence"):
            continue
        identity = (row["layout"], row["run"], row["Sequence"])
        key = (identity, png)
        if key in bindings:
            raise ValueError(f"duplicate binding {key}")
        bindings[key] = row["sample"]
        event = events[identity]
        if (
            row["status"] != "linked"
            or event["At"] != float(row["At"])
            or not 0 <= time - event["At"] <= 1 / movie["fps"]
            or row["Event"] != event["Event"]
            or row["caseId"] != event["caseId"]
        ):
            raise ValueError(f"unmatched transition {identity}")
        if referenced.setdefault(identity, row["sample"]) != row["sample"]:
            raise ValueError(f"multiple samples for one event {identity}")
    if (
        files != expected
        or len(files) != media["png"]
        or referenced.keys() != events.keys()
        or report["problems"]
    ):
        raise ValueError(
            (
                expected - files,
                files - expected,
                events.keys() - referenced.keys(),
                report["problems"],
            )
        )
    summary = {
        "rows": len(table),
        "links": sum(links.values()),
        "paths": len(links),
        "png": len(files),
        "transitions": len(events),
        "eventImagePairs": len(bindings),
        "videos": len(movies),
        "broken": [],
    }
    (root / "validation/links.json").write_text(
        json.dumps(summary, indent=2), encoding="utf-8"
    )
    print(summary)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    verify(parser.parse_args().out)
