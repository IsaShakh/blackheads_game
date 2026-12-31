"""Generate a portable album and a long-form (sample × view × event) CSV."""

import argparse
import csv
import json
import re
import shutil
import xml.etree.ElementTree as ET
from collections import Counter
from pathlib import Path

from capture import digest
from check_v1 import compare_v1
from journal import FACT, VERSIONS, audit, match, r5a, read

HERE = Path(__file__).parent
LAYOUTS = ("mixed", "08-both", "direct-blade")
HEADER = [
    "SHA",
    "build",
    "buildGuid",
    "profile",
    "device",
    "parameters",
    "seed",
    "sourceRun",
    "run",
    "caseId",
] + VERSIONS


def subset(obj, keys):
    return {k: obj[k] for k in keys if k in obj}


def encode(v):
    return json.dumps(v, ensure_ascii=False, separators=(",", ":"))


def safe(root, rel):
    path = (root / rel).resolve()
    if not path.is_relative_to(root) or not re.fullmatch(r"[a-zA-Z0-9._/-]+", rel):
        raise ValueError(rel)
    return path


def row_base(name, header, journal, mode):
    return dict(
        schema=1,
        **subset(header, HEADER),
        layout=name,
        journal=journal,
        logFps=header.get("fps"),
        mode=mode,
        reconstructed=False,
    )


def log_only(header, row, file, reason, mode, errors):
    check = subset(row, FACT + ["type", "frame", "normalizedAt", "reason", "poseIndex"])
    if check.get("type") == "touch":
        check.pop("id", None)
        check["touchId"] = row["id"]
    return dict(
        **row_base("", header, file, mode),
        **check,
        provenance="journal",
        status="unverified",
        issue=" | ".join(errors),
        missing=reason,
    )


def menu_evidence(root):
    path = root / "tests/capture.xml"
    if not path.is_file():
        return []
    for case in ET.parse(path).iter("test-case"):
        if (
            case.get("methodname") == "MenuKeepsOriginalPoolAndRejectedDraft"
            and case.get("result") == "Passed"
        ):
            return [
                line
                for line in (case.findtext("output") or "").splitlines()
                if line.startswith(("Density ", "Layout refusal,"))
            ]
    return []


def import_log(path, root, csvrows, albums, sha, cases, synthetic=False):
    rel = path.relative_to(root).as_posix()
    rows = read(path)
    support = root / "sources/diagnostic.json"
    diagnostic = (
        json.loads(support.read_text(encoding="utf-8")) if support.is_file() else None
    )
    _, _, _, errors = audit(
        rows, cases=None if synthetic else cases, diagnostic=diagnostic
    )
    if synthetic:
        errors.extend(r5a(rows))
    header = {}
    mode = path.stem.rsplit("-", 1)[-1] if not synthetic else "synthetic"
    if not synthetic:
        for r in rows:
            if r.get("type") != "header":
                continue
            if r.get("SHA") != sha:
                errors.append(f"version SHA {r.get('SHA')} != {sha}")
            if r.get("fps") not in (30, 60):
                errors.append("version fps")
            if (
                mode in ("normal", "skip", "gap")
                and path.stem != f"{r.get('caseId')}-{r.get('fps')}-{mode}"
            ):
                errors.append(f"version filename {path.name}")
        if mode in ("skip", "gap") and not any(
            r["type"] == {"skip": "skip-display", "gap": "gap"}[mode] for r in rows
        ):
            errors.append(f"missing marker {mode}")
    for r in rows:
        kind = r["type"]
        if kind == "header":
            header = r
        elif kind in (
            "blade",
            "transition",
            "skip-display",
            "gap",
            "incomplete",
            "pose",
        ) or (kind == "drive" and r.get("reason")):
            reason = {
                "skip-display": "display omitted",
                "gap": "input lost",
                "incomplete": "incomplete",
            }.get(
                kind,
                "synthetic K8" if synthetic else "external recording without frame map",
            )
            csvrows.append(log_only(header, r, rel, reason, mode, errors))
    albums.append(
        {
            "file": rel,
            "name": path.name,
            "errors": errors,
            "synthetic": synthetic,
            "types": Counter(r["type"] for r in rows),
            "events": [
                subset(
                    r,
                    FACT
                    + [
                        "type",
                        "frame",
                        "run",
                        "caseId",
                        "reason",
                        "normalizedAt",
                        "poseIndex",
                    ],
                )
                for r in rows
                if r["type"]
                in ("transition", "blade", "gap", "skip-display", "incomplete")
                or r["type"] == "drive"
                and r.get("reason")
            ],
        }
    )


def episode(root, src, cases, case_hash, csvrows, tool=None):
    data = json.loads(src.read_text(encoding="utf-8-sig"))
    name = data["layout"]
    if name != src.stem:
        raise ValueError("filename/layout mismatch")
    log = f"journals/{name}.jsonl"
    rows = read(safe(root, log))
    header = rows[0] if rows and rows[0].get("type") == "header" else {}
    facts, checks, marks, errors = match(data, rows, cases)
    if data.get("casesHash") != case_hash:
        errors.append("version SkinCases")
    contract = root / "sources/SkinEpisodes.json"
    if "episodesHash" in data and (
        not contract.is_file() or digest(contract) != data["episodesHash"]
    ):
        errors.append("version SkinEpisodes")
    movie = f"videos/{name}.mp4"
    if not safe(root, movie).is_file():
        errors.append("missing video " + movie)
    base = row_base(name, header, log, data.get("mode", "normal"))
    base.update(
        subset(
            data,
            [
                "unity",
                "platform",
                "gpu",
                "fps",
                "shapesHash",
                "sheetHash",
                "casesHash",
                "episodesHash",
            ],
        )
    )
    base.update(
        source="SkinCases.json / PreparedSession.Proofs / Nose",
        provenance="staged",
        basis="V1",
        binding="observed from transitions",
        series=src.relative_to(root).as_posix(),
        video=movie,
        gameSHA=data["sha"],
        captureRun=data["run"],
    )
    samples, attached, missing = [], set(), set()
    bound_checks = set()
    for f in data["frames"]:
        # A filtered tool still plays the complete proof and the entire motion stream.
        # Off-grid steps of other tools have no requested control view.
        if (
            tool
            and f["tool"] != tool
            and f["movie"] < 0
            and not f["shots"]
            and not f["keys"]
        ):
            continue
        if not f["id"] and f["zone"] in ("left-cheek", "right-cheek"):
            f["side"] = f["zone"].split("-")[0]
        sample = f["sample"]
        events = []
        for key in f["keys"]:
            identity = (data.get("caseId", "V1-" + name), f["run"], key["Sequence"])
            event = facts.get(identity)
            if event and all(key[k] == event.get(k) for k in FACT):
                events.append(subset(event, FACT + ["frame", "normalizedAt", "type"]))
                attached.add(identity)
            else:
                events.append(dict(key, missing="missing or mismatched journal record"))
        decisions = []
        for i, decision in enumerate(checks):
            # A passed blade decision can share a PNG with several consecutive facts.
            if (decision["caseId"], decision["run"]) != (
                header.get("caseId"),
                f["run"],
            ):
                continue
            if any(
                (e["id"], e["part"], e["At"])
                == (decision["id"], decision["part"], decision["At"])
                for e in events
            ) and not decision.get("reason"):
                decisions.append(decision)
                bound_checks.add(i)
        focus = next(
            (p for p in f["pieces"] if (p["id"], p["part"]) == (f["id"], f["part"])), {}
        )
        state = {
            "sample": sample,
            "shotAt": f["at"],
            "snapshotAt": f["snapshotAt"],
            "lastSequence": f["lastSequence"],
            "poseIndex": f["poseIndex"] or None,
            "poseAt": f.get("poseAt") if f["poseIndex"] else None,
            "validPose": f["validPose"],
            "stage": f["stage"],
            "tool": f["tool"],
            "id": f["id"] or None,
            "part": f["part"] if f["id"] else None,
            "kind": f"{f['kind']:02}",
            "zone": f["zone"],
            "side": f["side"],
            "site": f["site"],
            "displayedScore": f["score"],
            "displayedRemaining": f["remaining"],
            "displayedCollected": f["collected"],
            "landings": f["landings"],
            "head": f["head"],
            "normal": f["normal"],
            "focus": f["focus"],
            "movieFrame": f["movie"] if f["movie"] >= 0 else None,
            "videoAt": f["at"],
        }
        if focus:
            state["partRotation"] = focus["rotation"]
        if decisions:
            state["decisions"] = decisions
        state.update(
            subset(
                focus,
                [
                    "linked",
                    "phase",
                    "accessB",
                    "visible",
                    "representation",
                    "owner",
                    "attachment",
                    "local",
                    "path",
                    "preload",
                    "volume",
                    "carrier",
                ],
            )
        )
        # Snapshot values carry more precision than Unity's readable mount description.
        for event in events:
            fact = facts.get((header.get("caseId"), f["run"], event["Sequence"]))
            if not fact or fact.get("run") != header.get("run") or event.get("missing"):
                continue
            for key, field in (("Mounts", "mount"), ("Landings", "landing")):
                for value in (fact.get("snapshot") or {}).get(key, []):
                    if (value.get("id"), value.get("part")) == (f["id"], f["part"]):
                        event[field] = value
        shots = []
        for shot in f["shots"] or [{}]:
            png = shot.get("png", "")
            issue = ""
            if not png or not safe(root, png).is_file():
                issue = "missing frame " + (png or str(sample))
                missing.add(issue)
            else:
                shots.append(
                    subset(
                        shot,
                        [
                            "png",
                            "angle",
                            "camera",
                            "light",
                            "detail",
                            "pxPerMm",
                            "width",
                            "height",
                            "spanMm",
                        ],
                    )
                )
            for event in events or [{}]:
                why = issue or event.get("missing", "")
                csvrows.append(
                    {
                        **base,
                        **state,
                        **shot,
                        **event,
                        "missing": why,
                        "provenance": "missing" if issue else "staged",
                        "status": "missing"
                        if why
                        else "mismatch"
                        if errors
                        else "linked"
                        if event
                        else "observation",
                        "issue": " | ".join(errors),
                    }
                )
        samples.append(
            dict(
                **subset(
                    f,
                    [
                        "sample",
                        "stage",
                        "id",
                        "part",
                        "site",
                        "tool",
                        "kind",
                        "zone",
                        "side",
                        "at",
                        "run",
                        "movie",
                        "score",
                        "collected",
                        "remaining",
                        "landings",
                        "poseIndex",
                        "validPose",
                        "pieces",
                    ],
                ),
                shots=shots,
                events=events,
                missing=len(shots) != len(f["shots"]) or not shots,
            )
        )
    errors.extend(sorted(missing))
    orphaned = [facts[k] for k in sorted(facts.keys() - attached)]
    for k in sorted(facts.keys() - attached):
        csvrows.append(
            log_only(
                header, facts[k], log, "missing or ambiguous frame", "normal", errors
            )
        )
    for r in marks + [v for i, v in enumerate(checks) if i not in bound_checks]:
        csvrows.append(log_only(header, r, log, r["type"], "normal", errors))
    return {
        "name": name,
        "header": subset(header, HEADER),
        "captureRun": data["run"],
        "fps": data["fps"],
        "journal": log if rows else None,
        "video": movie if safe(root, movie).is_file() else None,
        "frames": samples,
        "errors": errors,
        "checks": checks,
        "marks": marks,
        "orphaned": orphaned,
        "linked": len(attached) if not errors else 0,
        "events": len(facts),
        "types": Counter(r["type"] for r in rows),
    }


def reference_checks(root, table, problems):
    # Recompute comparisons before publishing. A stale report must not attach
    # to another recording, even when caseId, fps and layout look right.
    path = root / "validation/v1.json"
    if not path.exists():
        return []
    try:
        refs = json.loads(path.read_text(encoding="utf-8"))
        if refs != compare_v1(root, root / "official"):
            raise ValueError("version or recording changed")
        rel = "validation/v1.csv"
        with safe(root, rel).open(encoding="utf-8-sig", newline="") as src:
            if list(csv.DictReader(src)) != [
                {
                    k: json.dumps(v)
                    if isinstance(v, (list, dict))
                    else str(v)
                    if v is not None
                    else ""
                    for k, v in ref.items()
                }
                for ref in refs
            ]:
                raise ValueError("CSV differs from JSON")
    except (ValueError, KeyError, IndexError, OSError, TypeError) as error:
        problems.append(f"V1 · {error}")
        for row in table:
            if row["layout"]:
                row["v1Status"] = "error"
        return []
    for name in LAYOUTS:
        statuses = {ref["status"] for ref in refs if ref["layout"] == name}
        status = (
            "error"
            if "error" in statuses
            else "different"
            if "different" in statuses
            else "same"
        )
        if status == "error":
            problems.append(f"V1 · {name} · invalid reference")
        for row in table:
            if row["layout"] == name:
                row.update(v1Status=status, v1Comparison=rel)
    return refs


def generate(root, imports=()):
    root = root.resolve(strict=True)
    table, logs = [], []
    path = root / "sources/SkinCases.json"
    cases = json.loads(path.read_text(encoding="utf-8-sig"))
    files = sorted(
        (root / "episodes").glob("*.json"),
        key=lambda p: LAYOUTS.index(p.stem) if p.stem in LAYOUTS else 99,
    )
    selection = root / "sources/selection.json"
    cfg = (
        json.loads(selection.read_text(encoding="utf-8")) if selection.exists() else {}
    )
    series = [
        episode(root, p, cases, digest(path), table, cfg.get("tool")) for p in files
    ]
    if not series:
        raise ValueError("No episode metadata")
    sha = table[0]["gameSHA"]
    import_log(root / "sources/k8-r5a.jsonl", root, table, logs, sha, cases, True)
    for path in imports:
        if not path.is_file() or not re.fullmatch(r"[a-zA-Z0-9._-]+\.jsonl", path.name):
            raise ValueError(path.name)
        target = root / "external" / path.name
        target.parent.mkdir(exist_ok=True)
        if target.exists():
            if digest(target) != digest(path):
                raise FileExistsError(target)
        else:
            shutil.copyfile(path, target)
    for path in sorted((root / "external").glob("*.jsonl")):
        import_log(
            safe(root, path.relative_to(root).as_posix()), root, table, logs, sha, cases
        )
    problems = [f"{s['name']} · {e}" for s in series + logs for e in s["errors"]]
    if any(row.get("gameSHA", sha) != sha for row in table):
        problems.append("version mixed SHA")
    v1 = reference_checks(root, table, problems)
    columns = list(
        dict.fromkeys(
            ["schema", *HEADER, "normalizedAt", *(k for row in table for k in row)]
        )
    )
    with (root / "frames.csv").open("w", encoding="utf-8-sig", newline="") as out:
        writer = csv.DictWriter(out, columns)
        writer.writeheader()
        for row in table:
            writer.writerow(
                {
                    k: encode(v) if isinstance(v, (list, dict)) else v
                    for k, v in row.items()
                }
            )
    stats = {
        "episodes": len(series),
        "png": sum(len(f["shots"]) for s in series for f in s["frames"]),
        "videos": sum(bool(s["video"]) for s in series),
        "events": sum(s["events"] for s in series),
        "linked": sum(s["linked"] for s in series),
        "reconstructed": 0,
        "missing": sum("missing" in p for p in problems)
        + sum(len(s["marks"]) for s in series)
        + sum(
            sum(s["types"].get(k, 0) for k in ("skip-display", "gap", "incomplete"))
            for s in logs
        ),
        "duplicates": sum("duplicate" in p for p in problems),
        "versions": sum("version" in p for p in problems),
        "unverified": sum(row["status"] == "unverified" for row in table),
        "rows": len(table),
    }
    validation = root / "validation"
    validation.mkdir(exist_ok=True)
    report = {
        "stats": stats,
        "problems": problems,
        "sha": sha,
        "v1Status": Counter(r["status"] for r in v1),
    }
    (validation / "index.json").write_text(
        json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8"
    )
    bundle = encode(
        dict(**report, series=series, logs=logs, v1=v1, menu=menu_evidence(root))
    ).replace("<", "\\u003c")
    html = (
        (HERE / "album.html")
        .read_text(encoding="utf-8")
        .replace("/*SCRIPT*/", (HERE / "album.js").read_text(encoding="utf-8"))
    )
    (root / "index.html").write_text(html.replace("/*DATA*/", bundle), encoding="utf-8")
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    parser.add_argument("--logs", nargs="*", type=Path, default=[])
    args = parser.parse_args()
    result = generate(args.out, args.logs)
    print(result)
    raise SystemExit(bool(result["problems"]))
