"""Собрать тестовую сцену Blackheads из одного коммита Git на Mac."""
import argparse
import json
import os
from pathlib import Path, PurePosixPath
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile


ROOT = Path(__file__).resolve().parents[2]
METHOD = "Blackheads.Builds.MobileBuild.BuildSelectedScene"
SOURCE_PATHS = ("Game", "experiments/nose/Maps", "experiments/nose/tissue/plug/supports.csv")


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, text=True).strip()


def unity(work, logs, stage, *args, scene=None):
    print(stage, flush=True)
    log = logs / (stage + ".log")
    env = os.environ.copy()
    if scene:
        env["BLACKHEADS_SCENE"] = scene
    with log.open("w") as stream:
        result = subprocess.run(["unity", *args], cwd=work, env=env,
                                stdout=stream, stderr=subprocess.STDOUT)
    if result.returncode:
        detail = log.read_text(errors="replace").strip()[-1000:]
        raise RuntimeError(f"{stage} — Unity CLI {result.returncode}, {log}\n{detail}")


def test(work, logs, target, mode):
    stage = f"{target}-{mode}"
    xml = logs / (stage + ".xml")
    try:
        unity(work, logs, stage, "test", "./Game", "--mode", mode, "--output", xml,
              "--", "-buildTarget", target, "-logFile", logs / (stage + "-editor.log"))
    finally:
        # Unity may report a failing test with either a nonzero exit or an XML verdict.
        if xml.is_file():
            report = ET.parse(xml).getroot()
            cases = list(report.iter("test-case"))
            failed = [t.get("fullname") or t.get("name", "?") for t in cases if t.get("result") != "Passed"]
            if (report.get("result") != "Passed" or not cases or failed or
                    str(len(cases)) != report.get("total") or report.get("passed") != report.get("total")):
                names = ", ".join(failed[:5]) or "нет полного успешного результата"
                raise RuntimeError(f"{stage} — {names}, см. {xml}")
    if not xml.is_file():
        raise RuntimeError(f"{stage} — отсутствует отчёт {xml}")
    print(f"{stage} — прошли {len(cases)} тестов", flush=True)


def build(work, run, target, scene):
    output = run / target
    if target == "Android":
        output /= "Blackheads.apk"
    logs = run / "logs"
    stage = target + "-build"
    unity(work, logs, stage, "build", "./Game", "--target", target, "--execute-method", METHOD,
          "--output", output, "--log-file", logs / (stage + "-editor.log"), "--no-tail", scene=scene)
    if target == "Android":
        with zipfile.ZipFile(output) as apk:
            if "AndroidManifest.xml" not in apk.namelist() or apk.testzip():
                raise RuntimeError(f"Повреждён APK {output}")
    else:
        project = output / "Unity-iPhone.xcodeproj/project.pbxproj"
        if not project.is_file() or not project.stat().st_size:
            raise RuntimeError(f"Не создан проект Xcode {project}")


def pipeline(work, run, sha, scene, targets, performance_fps=None):
    path = PurePosixPath(scene)
    if path.parts[:1] != ("Assets",) or ".." in path.parts or path.suffix != ".unity" or str(path) != scene:
        raise ValueError(f"Нужен путь Assets/…/*.unity, получено {scene!r}")

    # Use tracked files only. Platform importers rewrite project settings even on success.
    # FaceScaleTests and PlugFlightTests read committed reference data outside Game.
    archive = work / "source.tar"
    git("archive", "--output", archive, sha, *SOURCE_PATHS)
    logs = run / "logs"
    for target in targets:
        checkout = work / target
        checkout.mkdir()
        subprocess.run(["tar", "-xf", archive], cwd=checkout, check=True)
        asset = checkout / "Game" / scene
        if not asset.is_file() or not asset.stat().st_size:
            raise RuntimeError(f"Сцена отсутствует или пуста в {sha}: {scene}")
        if not asset.with_suffix(".unity.meta").is_file():
            raise RuntimeError(f"Нет файла {scene}.meta")

    unity(work / targets[0], logs, "verify", "projects", "verify", "./Game", "--strict",
          "--expect-editor", "6000.3.31f1", "--format", "json")
    # Gate all exports, including the first, on all requested platforms.
    for target in targets:
        for mode in ("EditMode", "PlayMode"):
            test(work / target, logs, target, mode)
    for target in targets:
        # Enable recording only in the export, never in the test runner or the working tree.
        if performance_fps:
            settings = work / target / "Game/Assets/Blackheads/Input/Resources/BlackheadsPerformance.json"
            if not settings.is_file():
                raise RuntimeError(f"Нет настроек записи {settings}")
            settings.write_text(json.dumps({"gitSha": sha, "targetFps": performance_fps}) + "\n")
        build(work / target, run, target, scene)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--scene", default="Assets/Blackheads/Input/InputTest.unity",
                        help="Путь от каталога Game, по умолчанию InputTest")
    parser.add_argument("--target", choices=["Android", "iOS", "both"], default="both")
    parser.add_argument("--performance-fps", type=int, choices=[30, 60],
                        help="Записать десятиминутный отчёт в сборке с заданной целью кадров/с")
    args = parser.parse_args()
    if git("status", "--porcelain", "--untracked-files=all", "--", *SOURCE_PATHS):
        raise RuntimeError(f"Есть незакоммиченные изменения. Проверьте git status -- {' '.join(SOURCE_PATHS)}.")
    sha = git("rev-parse", "HEAD")
    targets = ["Android", "iOS"] if args.target == "both" else [args.target]
    parent = ROOT / "Game/Builds/Mobile"
    parent.mkdir(parents=True, exist_ok=True)
    run = Path(tempfile.mkdtemp(dir=parent, prefix=sha[:12] + "-"))
    (run / "logs").mkdir()
    print(f"{sha} | {args.scene} | {run}", flush=True)
    report = {"sha": sha, "scene": args.scene, "targets": targets, "status": "running"}
    if args.performance_fps:
        report["performanceFps"] = args.performance_fps

    def save():
        (run / "run.json").write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n")

    save()
    try:
        with tempfile.TemporaryDirectory(prefix="blackheads-") as work:
            pipeline(Path(work), run, sha, args.scene, targets, args.performance_fps)
        report["status"] = "passed"
        print(f"Готово — {run}")
    except (Exception, KeyboardInterrupt) as error:
        report.update(status="failed", error=str(error) or "Прервано")
        raise
    finally:
        save()


if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, ValueError, OSError, subprocess.CalledProcessError, ET.ParseError, zipfile.BadZipFile) as exc:
        sys.exit(f"Сборка остановлена — {exc}")
