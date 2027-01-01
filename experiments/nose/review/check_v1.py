"""Compare V1 fact streams. Never assign a PNG from Nose to a different recording."""

import argparse
import csv
import json
import shutil
from decimal import Decimal
from pathlib import Path

from capture import digest
from journal import FACT, audit, match, read

TOUCH_FIELDS = (
    "touchId",
    "phase",
    "tool",
    "normalizedAt",
    "px",
    "gain",
    "offsetPx",
    "rect",
    "safeArea",
    "view",
    "projection",
    "headToWorld",
)


def differences(a, b, fields):
    if len(a) != len(b):
        return {"length": [len(a), len(b)]}
    return {
        key: sum(x.get(key) != y.get(key) for x, y in zip(a, b))
        for key in fields
        if any(x.get(key) != y.get(key) for x, y in zip(a, b))
    }


def inspect(root, source, layout, cases):
    local = f"journals/{layout}.jsonl"
    ours = read(root / local)
    series = json.loads(
        (root / f"episodes/{layout}.json").read_text(encoding="utf-8-sig")
    )
    _, _, _, problems = match(series, ours, cases)
    if problems or "sourceRun" not in ours[0]:
        raise ValueError(f"{layout} needs an intact extended K8 capture: {problems}")
    case = ours[0]["caseId"]
    if case != "V1-" + layout:
        raise ValueError(case)
    expected = [r for r in ours if r["type"] == "transition"]
    inputs = [r for r in ours if r["type"] == "touch"]
    # The second pass over an empty site only checks the tray's visibility.
    if layout == "direct-blade":
        inputs = inputs[: len(series["inputs"][0]["touches"])]
    for rate in (30, 60):
        for mode in ("normal", "skip"):
            name = f"{case}-{rate}-{mode}.jsonl"
            path = source / name
            target = root / "official" / name
            target.parent.mkdir(exist_ok=True)
            if target.exists():
                if digest(target) != digest(path):
                    raise FileExistsError(target)
            else:
                shutil.copyfile(path, target)
            rows = read(target)
            _, _, marks, errors = audit(rows, cases=cases)
            headers = [r for r in rows if r["type"] == "header"]
            if len(headers) != 1 or any(
                h["caseId"] != case
                or h["SHA"] != ours[0]["SHA"]
                or h.get("fps") != rate
                or h.get("profile") != ours[0]["profile"]
                for h in headers
            ):
                errors.append("version or recording mismatch")
            if any(r["type"] == "skip-display" for r in marks) != (mode == "skip"):
                errors.append("display marker")
            actual = [r for r in rows if r["type"] == "transition"]
            touches = [r for r in rows if r["type"] == "touch"]
            fields = differences(inputs, touches, TOUCH_FIELDS)
            facts = differences(expected, actual, FACT[2:])
            if facts:
                errors.append(f"ordered facts differ {facts}")
            # A time delta is meaningful only if the ordered facts agree.
            deltas = []
            if not errors:
                for a, b in zip(expected, actual):
                    dt = Decimal(str(a["normalizedAt"])) - Decimal(
                        str(b["normalizedAt"])
                    )
                    deltas.append(
                        {
                            "captureSequence": a["Sequence"],
                            "referenceSequence": b["Sequence"],
                            "event": a["Event"],
                            "id": a["id"],
                            "part": a["part"],
                            "captureAt": a["At"],
                            "referenceAt": b["At"],
                            "deltaNs": int(dt * 10**9),
                        }
                    )
            peak = max((abs(r["deltaNs"]) for r in deltas), default=None)
            yield {
                "layout": layout,
                "SHA": ours[0]["SHA"],
                "caseId": case,
                "journal": local,
                "captureDigest": digest(root / local),
                "run": ours[0]["run"],
                "file": "official/" + name,
                "digest": digest(target),
                "fps": rate,
                "mode": mode,
                "officialRun": headers[0]["run"] if headers else None,
                "sourceRun": headers[0].get("sourceRun") if headers else None,
                "transitions": len(actual),
                "touches": len(touches),
                "poses": sum(r["type"] == "pose" for r in rows),
                "skipped": sum(r["type"] == "skip-display" for r in marks),
                "errors": errors,
                "differentInputs": fields,
                "times": deltas,
                "maxAbsNs": peak,
                "status": "error"
                if errors
                else "different"
                if fields or peak
                else "same",
            }


def compare_v1(root, source):
    cases = json.loads(
        (root / "sources/SkinCases.json").read_text(encoding="utf-8-sig")
    )
    return [
        r
        for layout in ("mixed", "08-both", "direct-blade")
        for r in inspect(root, source, layout, cases)
    ]


def check(root, source):
    report = compare_v1(root, source)
    out = root / "validation"
    out.mkdir(exist_ok=True)
    (out / "v1.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    with (out / "v1.csv").open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=report[0].keys())
        writer.writeheader()
        for row in report:
            writer.writerow(
                {
                    k: json.dumps(v) if isinstance(v, (list, dict)) else v
                    for k, v in row.items()
                }
            )
    for row in report:
        print(
            row["file"],
            row["status"],
            row["errors"],
            row["differentInputs"],
            row["maxAbsNs"],
            "ns",
        )
    # Distinguish invalid inputs from a valid comparison that found differences.
    if any(row["errors"] for row in report):
        return 1
    return 2 if any(row["status"] != "same" for row in report) else 0


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    parser.add_argument("journals", type=Path)
    args = parser.parse_args()
    raise SystemExit(check(args.out, args.journals))
