"""Run in a fresh copy. Only a new output directory is accepted."""

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
GAME = ROOT / "Game"
ASSETS = GAME / "Assets/Blackheads"
TOOLS = {
    "mixed": ("Loop", "VidalNeedle", "Fingers"),
    "08-both": ("Tweezers",),
    "direct-blade": ("Spatula",),
}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def diagnostic_support():
    # EpisodeRig.Prepare(true) uses Character.asset, distinct from ToolsProfile
    # even when both headers say Face02. Read the versioned Support.bytes header.
    raw = (ASSETS / "Face/Variant02/Support.bytes").read_bytes()
    if (
        raw[:4] != (2).to_bytes(4, "little")
        or len(raw) < 231
        or hashlib.sha256(raw[:-32]).digest() != raw[-32:]
    ):
        raise ValueError("Check diagnostic Support.bytes format, hash and Git LFS")
    versions = {"supportHash": raw[-32:].hex()}
    for key, offset in zip(
        ("meshVersion", "masksVersion", "controlPointsVersion"), (4, 69, 134)
    ):
        if raw[offset] != 64:
            raise ValueError("Unexpected Support.bytes header")
        versions[key] = raw[offset + 1 : offset + 65].decode("ascii")
    return versions


def sources(dest):
    cases = ASSETS / "Input/Resources/SkinCases.json"
    cfg = json.loads(cases.read_text(encoding="utf-8-sig"))
    if (cfg["version"], cfg["seed"]) != (1, 731):
        raise ValueError("Check SkinCases version and seed")
    for key, path in (
        ("shapesHash", "Variant02/SkinShapes.json"),
        ("sheetHash", "Tissue/Sheet.bytes"),
    ):
        if cfg[key] != digest(ASSETS / "Face" / path):
            raise ValueError(path + " has changed. Check Git LFS.")
    folder = dest / "sources"
    folder.mkdir()
    episodes = ASSETS / "Input/Resources/SkinEpisodes.json"
    contract = json.loads(episodes.read_text(encoding="utf-8-sig"))
    if (contract["version"], contract["diagnosticSeed"], contract["meshVersion"]) != (
        1,
        cfg["seed"],
        cfg["meshVersion"],
    ):
        raise ValueError("Check SkinEpisodes version, seed and mesh")
    support = diagnostic_support()
    if support["meshVersion"] != contract["meshVersion"]:
        raise ValueError("Check diagnostic mesh version")
    (folder / "diagnostic.json").write_text(
        json.dumps(support, indent=2), encoding="utf-8"
    )
    shutil.copyfile(episodes, folder / "SkinEpisodes.json")
    shutil.copyfile(cases, folder / "SkinCases.json")
    shutil.copyfile(ROOT / "docs/tasks/examples/k8-r5a.jsonl", folder / "k8-r5a.jsonl")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    parser.add_argument("--unity", required=True, type=Path)
    parser.add_argument(
        "--scratch", type=Path, help="Short parent path for a temporary Unity copy"
    )
    parser.add_argument(
        "--checks",
        action="store_true",
        help="Include the three extra scene, menu and journal tests",
    )
    parser.add_argument("--cases", nargs="+", choices=TOOLS)
    parser.add_argument("--tool", choices=sum(TOOLS.values(), ()))
    parser.add_argument("--fps", default=30, type=int, choices=(30, 60))
    parser.add_argument("--angles", nargs="+", type=int, choices=(-60, -45, 0, 45, 60))
    parser.add_argument("--lights", nargs="+", choices=("portrait", "grey", "rake"))
    parser.add_argument("--levels", nargs="+", choices=("low", "high"))
    parser.add_argument("--spans", nargs="+", choices=("7.6", "46"))
    args = parser.parse_args()
    names = [
        name
        for name in (args.cases or TOOLS)
        if not args.tool or args.tool in TOOLS[name]
    ]
    if not names or args.out.resolve().is_relative_to(ROOT):
        parser.error("Choose compatible tools/cases and a new folder outside the repo")
    out = args.out.resolve()
    editor = args.unity.resolve(strict=True)
    env = {
        k: v
        for k, v in os.environ.items()
        if not k.startswith("A723_")
        and k
        not in {
            "BLACKHEADS_EPISODES",
            "BLACKHEADS_TEST_SHA",
            "F10_CAPTURE",
            "F10_HAIR",
            "A722_OUT",
        }
    }
    sha = subprocess.check_output(
        ["git", "rev-parse", "HEAD"], cwd=ROOT, text=True
    ).strip()
    if subprocess.check_output(
        ["git", "status", "--porcelain", "--", "Game"], cwd=ROOT
    ):
        parser.error("Commit Game changes before recording a SHA")
    for name in ("angles", "lights", "levels", "spans"):
        values = getattr(args, name)
        if values:
            env["A723_" + name.upper()] = ",".join(map(str, dict.fromkeys(values)))
    env.update(
        A723_OUT=str(out),
        A723_SHA=sha,
        A723_FPS=str(args.fps),
        A723_CASES=",".join(names),
    )
    if args.tool:
        env["A723_TOOL"] = args.tool
    out.mkdir(parents=True)
    sources(out)
    (out / "sources/selection.json").write_text(
        json.dumps({"tool": args.tool, "cases": names, "fps": args.fps}, indent=2),
        encoding="utf-8",
    )
    tests = out / "tests"
    tests.mkdir()
    xml = tests / "capture.xml"
    with tempfile.TemporaryDirectory(dir=args.scratch, prefix="face02-") as temp:
        game = Path(temp).resolve() / "Game"
        for folder in ("Assets", "Packages", "ProjectSettings"):
            shutil.copytree(GAME / folder, game / folder)
        command = [
            str(editor),
            "-batchmode",
            "-projectPath",
            str(game),
            "-runTests",
            "-testPlatform",
            "PlayMode",
            "-testFilter",
            "ToolFrameTests" if args.checks else "ToolFrameTests.MatchKeysAcrossViews",
            "-testResults",
            str(xml),
            "-logFile",
            str(tests / "capture.log"),
        ]
        if os.name == "nt":
            command.append("-force-d3d11")
        subprocess.run(command, env=env, check=True)
    expected = len(set(names)) + (3 if args.checks else 0)
    if int(ET.parse(xml).getroot().get("passed")) != expected:
        raise ValueError(xml)
    for name in names:
        if not (out / "episodes" / (name + ".json")).is_file():
            raise ValueError(name)
    print("Capture complete", out)


if __name__ == "__main__":
    main()
