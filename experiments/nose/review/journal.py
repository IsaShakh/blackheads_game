"""Read the game's JSONL without modifying it. A header starts a new recording."""

import json
from decimal import ROUND_HALF_UP, Decimal

VERSIONS = ["meshVersion", "masksVersion", "controlPointsVersion", "supportHash"]
FACT = [
    "Sequence",
    "At",
    "id",
    "part",
    "tool",
    "Event",
    "Before",
    "After",
    "CarrierId",
    "Score",
    "CollectedCount",
    "RemainingCount",
]


def read(path):
    if not path.is_file():
        return []
    with path.open(encoding="utf-8-sig") as src:
        return [json.loads(line) for line in src if line.strip()]


def normalized(at):
    return float(
        Decimal(str(at)).quantize(Decimal("0.000000001"), rounding=ROUND_HALF_UP)
    )


def audit(rows, expected=None, cases=None, diagnostic=None):
    """Keep row order (look-ahead touches may precede earlier poses). No temporal nearest join."""
    errors, facts, decisions, markers = [], {}, [], []
    header = None
    headers = set()
    for number, row in enumerate(rows, 1):
        kind = row.get("type")
        scope = row.get("caseId"), row.get("run")
        at = row.get("At")
        if kind == "header":
            header = row
            if None in scope:
                errors.append(f"missing header identity line {number}")
            if scope in headers:
                errors.append(f"duplicate header {scope}")
            headers.add(scope)
            sequence = row.get("snapshot", {}).get("Sequence", 0)
            pose = 0
            if expected:
                for key in ("SHA", "caseId", "run"):
                    if row.get(key) != expected[key]:
                        errors.append(
                            f"version {key} {row.get(key)} != {expected[key]}"
                        )
            if cases:
                # The plane fixture has its own support and uses SkinEpisodes.seed.
                # Never pass off its mesh as verified against the Face02 resources.
                versions = (
                    {"seed": 42}
                    if not expected and row.get("profile") == "K7-plane"
                    else {k: cases[k] for k in VERSIONS + ["seed"]}
                )
                if (
                    diagnostic
                    and not expected
                    and row.get("profile") == "Face02"
                    and not str(row.get("caseId")).startswith("V1-")
                ):
                    versions.update({k: diagnostic[k] for k in VERSIONS})
                for key, value in versions.items():
                    if str(row.get(key)) != str(value):
                        errors.append(f"version {key} {row.get(key)} != {value}")
        if not header or scope != (header.get("caseId"), header.get("run")):
            errors.append(f"run/caseId outside header at line {number}")
            continue
        if at is None or (
            "normalizedAt" in row and row["normalizedAt"] != normalized(at)
        ):
            errors.append(f"time line {number}")
        if kind == "transition":
            seq = row.get("Sequence")
            key = (*scope, seq)
            if key in facts:
                errors.append(f"duplicate transition {key}")
            # PartLedger also increments Sequence on non-transition state updates.
            if seq is None or seq <= sequence:
                errors.append(f"sequence {key}, previous {sequence}")
            if seq is None:
                continue
            sequence = seq
            facts.setdefault(key, row)
            if any(k not in row for k in FACT):
                errors.append(f"incomplete transition {key}")
        elif kind == "pose":
            pose += 1
            if row.get("poseIndex") != pose:
                errors.append(f"poseIndex line {number}")
        elif kind == "touch" and (
            "id" not in row
            or row.get("touchId", row["id"]) != row["id"]
            or row.get("inputAt", at) != at
        ):
            errors.append(f"touch line {number}")
        elif kind == "blade" or kind == "drive" and row.get("reason"):
            decisions.append(row)
        elif kind in ("incomplete", "skip-display", "gap"):
            markers.append(row)
            if kind == "incomplete":
                errors.append(f"incomplete line {number}")
    if not headers:
        errors.append("missing header")
    return facts, decisions, markers, errors


def match(series, rows, cases):
    """Match the observer manifest, never the filename, to the actual case and Run."""
    scope = series.get("caseId", "V1-" + series["layout"]), series["run"]
    expect = {"SHA": series["sha"], "caseId": scope[0], "run": scope[1]}
    facts, checks, marks, errors = audit(rows, expect, cases)
    for r in rows:
        if r.get("type") == "header" and r.get("profile") == "K7-plane":
            errors.append("version plane fixture cannot be compared to Face02")
    for k in ("shapesHash", "sheetHash", "seed"):
        if series.get(k) != cases.get(k):
            errors.append("version " + k)
    touches = [
        (t["id"], t["phase"], t["px"], t["at"])
        for step in series["inputs"]
        for t in step["touches"]
    ]
    if touches != [
        (r.get("id"), r.get("phase"), r.get("px"), r.get("At"))
        for r in rows
        if r["type"] == "touch"
    ]:
        errors.append("input loss or changed touch")
    if (
        rows
        and "sourceRun" in rows[0]
        and rows[0].get("fps", 0) > 0
        and rows[0]["fps"] != series["fps"]
    ):
        errors.append("version fps")
    pose_keys = {
        (r["caseId"], r["run"], r["poseIndex"], r["At"])
        for r in rows
        if r["type"] == "pose" and "poseIndex" in r
    }
    linked, paths, samples = {}, set(), set()
    for frame in series["frames"]:
        sample = frame["sample"]
        if sample in samples:
            errors.append(f"duplicate sample {sample}")
        samples.add(sample)
        if frame["run"] != scope[1]:
            errors.append(f"run mismatch {sample}")
        if (
            frame.get("poseAt") is not None
            and frame["poseIndex"] > 0
            and (*scope, frame["poseIndex"], frame["poseAt"]) not in pose_keys
        ):
            errors.append(f"missing pose {sample}")
        if (
            frame.get("poseIndex", 0) > 0
            and frame.get("poseAt") is not None
            and frame["poseAt"] > frame["at"] + 1e-9
        ):
            errors.append(f"future pose {sample}")
        if frame["events"] != [f["Sequence"] for f in frame["keys"]]:
            errors.append(f"missing key {sample}")
        views = set()
        for shot in frame["shots"]:
            view = tuple(shot[k] for k in ("angle", "detail", "light", "camera"))
            path = shot["png"]
            if view in views or path in paths:
                errors.append(f"duplicate image {path}")
            paths.add(path)
            views.add(view)
        for key in frame["keys"]:
            identity = (*scope, key["Sequence"])
            event = facts.get(identity)
            if identity in linked:
                errors.append(f"duplicate binding {identity}")
            if not event:
                errors.append(f"missing record {identity}")
                continue
            if not views:
                errors.append(f"missing frame {identity}")
            different = [k for k in FACT if event.get(k) != key[k]]
            if (
                different
                or event.get("At") is None
                or event["At"] > normalized(frame["at"])
            ):
                errors.append(f"mismatch {identity} {different}")
            snapshot = event.get("snapshot") or {}
            if not snapshot or snapshot.get("Sequence", -1) < key["Sequence"]:
                errors.append(f"incomplete snapshot {identity}")
            if snapshot.get("Sequence") == frame["lastSequence"]:
                for k, local in (
                    ("Score", "score"),
                    ("CollectedCount", "collected"),
                    ("RemainingCount", "remaining"),
                ):
                    if snapshot.get(k) != frame[local]:
                        errors.append(f"snapshot {identity} {k}")
                if {(p["id"], p["part"]) for p in snapshot.get("Parts", [])} != {
                    (p["id"], p["part"]) for p in frame["pieces"]
                }:
                    errors.append(f"snapshot keys {identity}")
                for p in snapshot.get("Parts", []):
                    piece = next(
                        (
                            v
                            for v in frame["pieces"]
                            if (v["id"], v["part"]) == (p["id"], p["part"])
                        ),
                        None,
                    )
                    if not piece or (
                        piece["owner"],
                        piece["linked"],
                        piece["accessB"],
                    ) != (p["Owner"], p["Linked"], p["AccessB"]):
                        errors.append(f"snapshot part {identity} {p['id']}/{p['part']}")
            linked[identity] = sample
    if any(f.get("movie", -1) >= 0 for f in series["frames"]):
        sequence = [f["movie"] for f in series["frames"] if f["movie"] >= 0]
        if sequence != list(range(len(sequence))):
            errors.append("missing or duplicate movie frame")
    for extra in facts.keys() - linked.keys():
        errors.append(f"missing image binding {extra}")
    return facts, checks, marks, errors


def r5a(rows):
    facts, checks, marks, errors = audit(rows)
    blade = [(r["id"], r["At"], r["reason"]) for r in checks if r["type"] == "blade"]
    if blade != [(9, 0.08, "rest"), (10, 0.09, "")]:
        errors.append("R5a decisions")
    if len(facts) != 2 or marks:
        errors.append("R5a count")
    for seq, event in enumerate(("Detached", "Collected"), 1):
        r = facts.get(("R5a", 78, seq), {})
        if [
            r.get(k)
            for k in (
                "frame",
                "At",
                "id",
                "part",
                "Event",
                "After",
                "CarrierId",
                "CollectedCount",
            )
        ] != [3204, 0.09, 10, 0, event, "Tray", 7, seq - 1]:
            errors.append(f"R5a Sequence {seq}")
    return errors
