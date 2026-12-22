"""Exercise the command in a disposable Git repo, substituting only the Unity CLI."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


UNITY = '''#!/usr/bin/env python3
import json
import os
from pathlib import Path
import sys
import zipfile

args = sys.argv
def arg(name):
    return args[args.index(name) + 1]

stage = args[1]
settings = json.loads(Path("Game/Assets/Blackheads/Input/Resources/BlackheadsPerformance.json").read_text())
if stage == "build" and os.environ.get("EXPECTED_FPS"):
    assert settings == {"targetFps": int(os.environ["EXPECTED_FPS"]), "gitSha": os.environ["EXPECTED_SHA"]}
else:
    assert settings == {}
if stage == "test":
    stage = arg("--mode")
with open(os.environ["CALLS"], "a") as log:
    print(stage, file=log)
failure = os.environ.get("FAIL")
if stage == "projects":
    assert "verify" in args and "--strict" in args
    if failure == "verify":
        sys.exit("META_MISSING")
elif stage in ("EditMode", "PlayMode"):
    assert Path("experiments/nose/Maps/Albedo.png").read_bytes() == b"source"
    if os.environ.get("CHECK_SUPPORTS"):
        supports = Path("experiments/nose/tissue/plug/supports.csv")
        assert supports.is_file(), "Reference flight supports absent from archive"
        assert supports.read_text() == "accepted support"
    if failure == stage:
        xml = '<test-run result="Failed" total="1" passed="0"><test-case result="Failed" name="BadTest"/></test-run>'
    elif failure == "empty":
        xml = '<test-run result="Passed" total="0" passed="0"/>'
    else:
        xml = '<test-run result="Passed" total="1" passed="1"><test-case result="Passed"/></test-run>'
    Path(arg("--output")).write_text(xml)
    if failure == "EditMode":
        sys.exit(8)
elif stage == "build":
    assert os.environ["BLACKHEADS_SCENE"] == "Assets/Other Scene.unity"
    assert arg("--execute-method") == "Blackheads.Builds.MobileBuild.BuildSelectedScene"
    if failure == "no_output":
        sys.exit(0)
    out = Path(arg("--output"))
    if arg("--target") == "Android":
        out.parent.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(out, "w") as apk:
            apk.writestr("AndroidManifest.xml", "manifest")
            apk.writestr("lib/arm64-v8a/libunity.so", "unity")
    else:
        project = out / "Unity-iPhone.xcodeproj"
        project.mkdir(parents=True)
        (project / "project.pbxproj").write_text("Unity-iPhone")
else:
    sys.exit("Unexpected command")
'''


class MobileBuildTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.root = Path(work.name)
        self.game = self.root / "Game"
        self.script = self.game / "Tools/build_mobile.py"
        self.script.parent.mkdir(parents=True)
        shutil.copyfile(Path(__file__).with_name("build_mobile.py"), self.script)
        self.scene = "Assets/Other Scene.unity"
        (self.game / "Assets").mkdir()
        self.settings = self.game / "Assets/Blackheads/Input/Resources/BlackheadsPerformance.json"
        self.settings.parent.mkdir(parents=True)
        self.settings.write_text("{}")
        (self.game / self.scene).write_text("scene")
        (self.game / (self.scene + ".meta")).write_text("guid: 123")
        maps = self.root / "experiments/nose/Maps"
        maps.mkdir(parents=True)
        (maps / "Albedo.png").write_bytes(b"source")
        self.supports = self.root / "experiments/nose/tissue/plug/supports.csv"
        self.supports.parent.mkdir(parents=True)
        self.supports.write_text("accepted support")
        (self.root / ".gitignore").write_text("/Game/Builds/\n")
        unity = self.root / "unity"
        unity.write_text(UNITY)
        unity.chmod(0o755)
        self.calls = self.root / "calls"
        self.git("init", "-q")
        self.git("add", ".")
        self.git("-c", "user.name=Test", "-c", "user.email=test@example.com",
                 "commit", "-qm", "fixture")

    def git(self, *args):
        return subprocess.check_output(["git", *args], cwd=self.root, text=True).strip()

    def invoke(self, failure="", scene=None, fps=None, check_supports=False):
        env = dict(os.environ, PATH=str(self.root) + os.pathsep + os.environ["PATH"],
                   CALLS=str(self.calls), FAIL=failure)
        if check_supports:
            env["CHECK_SUPPORTS"] = "1"
        extra = []
        if fps is not None:
            extra = ["--performance-fps", str(fps)]
            env.update(EXPECTED_FPS=str(fps), EXPECTED_SHA=self.git("rev-parse", "HEAD"))
        return subprocess.run([sys.executable, self.script, "--scene", scene or self.scene, *extra],
                              cwd=self.root, env=env, capture_output=True, text=True)

    def test_performance_only_in_requested_exports(self):
        for fps in (30, 60):
            result = self.invoke(fps=fps)
            self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(self.settings.read_text(), "{}")
        runs = (self.game / "Builds/Mobile").glob("*/run.json")
        self.assertCountEqual([json.loads(p.read_text())["performanceFps"] for p in runs], [30, 60])
        self.assertEqual(self.calls.read_text().splitlines().count("build"), 4)

    def test_invalid_performance_rate_stops_before_unity(self):
        self.assertNotEqual(self.invoke(fps=45).returncode, 0)
        self.assertFalse(self.calls.exists())

    def test_missing_scene_stops_before_unity(self):
        result = self.invoke(scene="Assets/Missing.unity")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("Assets/Missing.unity", result.stderr)
        self.assertFalse(self.calls.exists())

    def test_failed_resource_check_or_tests_never_start_build(self):
        for failure, message in [("verify", "META_MISSING"), ("EditMode", "BadTest"),
                                 ("PlayMode", "BadTest"), ("empty", "EditMode")]:
            with self.subTest(failure=failure):
                result = self.invoke(failure)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(message, result.stderr)
                self.assertNotIn("build", self.calls.read_text())

    def test_zero_exit_without_output_is_an_error(self):
        result = self.invoke("no_output")
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("build", self.calls.read_text())

    def test_two_runs_keep_both_exports_and_commit(self):
        for _ in range(2):
            result = self.invoke()
            self.assertEqual(result.returncode, 0, result.stderr)
        runs = list((self.game / "Builds/Mobile").glob("*/run.json"))
        self.assertEqual(len(runs), 2)
        for path in runs:
            report = json.loads(path.read_text())
            self.assertEqual(report["sha"], self.git("rev-parse", "HEAD"))
            self.assertEqual(report["scene"], self.scene)
            self.assertEqual(report["status"], "passed")
            self.assertTrue((path.parent / "Android/Blackheads.apk").is_file())
            self.assertTrue((path.parent / "iOS/Unity-iPhone.xcodeproj/project.pbxproj").is_file())
            self.assertTrue(list((path.parent / "logs").glob("*PlayMode.xml")))
        before_build = self.calls.read_text().split("build")[0]
        self.assertIn("EditMode", before_build)
        self.assertIn("PlayMode", before_build)

    def test_clean_checkout_contains_reference_flight_supports(self):
        result = self.invoke(check_supports=True)
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_dirty_reference_flight_supports_are_not_attributed_to_head(self):
        self.supports.write_text("uncommitted support")
        self.assertNotEqual(self.invoke().returncode, 0)
        self.assertFalse(self.calls.exists())

    def test_dirty_game_is_not_attributed_to_head(self):
        (self.game / self.scene).write_text("local change")
        self.assertNotEqual(self.invoke().returncode, 0)
        self.assertFalse(self.calls.exists())
