"""Audit one complete PlayMode report and the K8 files of the same Game version."""
import argparse
from collections import Counter
import json
from pathlib import Path
import xml.etree.ElementTree as ET

GAME = Path(__file__).resolve().parents[1]
INDEX = GAME / "Assets/Blackheads/Input/Resources/SkinEpisodes.json"
FIELDS = "normalizedAt Event id part tool Before After CarrierId Score CollectedCount RemainingCount".split()


def require(value, message):
    if not value:
        raise ValueError(message)


def verify_sources(report, index):
    root = ET.parse(report).getroot()
    require(root.get("result") == "Passed", report)
    methods = set()
    cells = set()
    articles_run = set()
    for test in root.iter("test-case"):
        require(test.get("result") == "Passed", test.get("fullname"))
        methods.add(test.get("classname").split(".")[-1] + "." + test.get("methodname"))
        if test.get("methodname") == "EverySkinCell":
            cells.add(test.get("name"))
        if test.get("methodname") == "ArticleScenario":
            articles_run.add(test.get("name"))
    require(cells == {f"EverySkinCell({i},{j})" for i in range(1,9) for j in range(1,13)}, "96 cells")
    articles = GAME.parent / "docs/technical/tools"
    seen = set()
    for file in sorted(articles.glob("0*.md")):
        section = file.read_text(encoding="utf-8").split("## 15.")[1].split("## 16.")[0]
        rows = [line for line in section.splitlines() if line.startswith("|") and not line.startswith("|-")][1:]
        specs = [s for s in index["sources"] if s["file"] == file.name]
        for n, spec in enumerate(specs, 1):
            key = (file.name, n)
            values = [s.strip() for s in rows[n-1].split("|")[1:-1]]
            require((spec["row"], spec["input"], spec["expected"]) == (n, values[0], " / ".join(values[1:])), key)
            require(spec["regression"] in methods, (key, spec["regression"]))
            if "viewRegression" in spec:
                require(spec["viewRegression"] in methods, (key, spec["viewRegression"]))
            if spec["regression"] == "EpisodeReplayTests.ArticleScenario":
                code = f"{file.name[:2]}-{n:02}"
                require(spec["article"] == "S" + code and f'ArticleScenario("{code}")' in articles_run, key)
            seen.add(key)
        if len(rows) > len(specs):
            require([line.strip(" |") for line in rows[len(specs)+1:]] == specs[0]["timing"], file)
    require(len(seen) == len(index["sources"]) == 108, "§15")


def streams(index):
    episodes = [item["id"] for item in index["episodes"]]
    for name in episodes + ["V1-" + item for item in ("mixed", "08-both", "direct-blade", "collect", "background")]:
        yield name, ("normal", "skip")
    for name in episodes:
        yield name, ("gap",)
    for i in range(1,9):
        for j in range(1,13):
            yield f"T{i:02}-{j:02}", ("normal",)
            yield f"reverse-{j:02}-{i}", ("skip",)
    for spec in index["sources"]:
        if "article" in spec:
            yield spec["article"], ("normal",)


def trace(path, name, rate, mode, sha, counts):
    events = []
    header = None
    local = Counter()
    with path.open(encoding="utf-8") as lines:
        for i, line in enumerate(lines, 1):
            row = json.loads(line)
            kind = row["type"]
            local[kind] += 1
            where = (path.name, i)
            require(row["caseId"] == name and kind != "incomplete", where)
            if kind == "header":
                header = row
                require(row["SHA"] == sha and row["fps"] == rate and row["seed"], where)
                require(row["build"] and row["device"] and row["supportHash"], where)
                require(row["meshVersion"] and row["masksVersion"] and row["controlPointsVersion"], where)
                events.append((row["sourceRun"], row["parameters"]))
                sequence = 0
                pose_index = 0
            require(header and row["run"] == header["run"], where)
            require(row["frame"] >= row["At"] * rate - 1e-8, where)
            require(abs(row["normalizedAt"] - row["At"]) <= 5.01e-10, where)
            if kind == "transition":
                require(row["Sequence"] > sequence, where)
                sequence = row["Sequence"]
                events.append(tuple(row[k] for k in FIELDS))
            elif kind == "pose":
                pose_index += 1
                require(row["poseIndex"] == pose_index, where)
            elif kind == "touch":
                require(row["touchId"] == row["id"] and row["inputAt"] == row["At"], where)
            elif kind == "blade":
                require("reason" in row and "centerCrossed" in row and "edgeReachable" in row, where)
    require(header, path)
    if mode == "skip":
        require(local["skip-display"], path)
    if mode == "gap":
        require(local["gap"], path)
    counts.update(local)
    return events


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("play_xml", type=Path)
    parser.add_argument("journals", type=Path)
    parser.add_argument("sha")
    args = parser.parse_args()
    index = json.loads(INDEX.read_text(encoding="utf-8"))
    verify_sources(args.play_xml, index)
    counts = Counter()
    files = set()
    forward = {}
    for name, modes in streams(index):
        reference = None
        for mode in modes:
            for rate in (30,60):
                path = args.journals / f"{name}-{rate}-{mode}.jsonl"
                result = trace(path, name, rate, mode, args.sha, counts)
                if reference is None:
                    reference = result
                require(reference == result, f"Source run or transition mismatch in {path}")
                files.add(path)
        # A reversed column is a separate NUnit invocation with its own source
        # run. Compare its scenario labels and ordered transitions to the row.
        if name.startswith(("T", "reverse-")):
            facts = [e if len(e) > 2 else e[1] for e in reference]
            if name.startswith("T"):
                forward[name] = facts
            else:
                _, column, tool = name.split("-")
                require(facts == forward[f"T{int(tool):02}-{column}"], name)
    require(files == set(args.journals.glob("*.jsonl")), "Unexpected JSONL files")
    print(args.sha, len(files), "files, 96 cells, 108 source rows")
    print(dict(sorted(counts.items())))


if __name__ == "__main__":
    main()
