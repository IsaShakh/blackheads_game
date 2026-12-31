"""Contract tests. All enhanced rows below are fixtures, not a V2 recording."""

import json
import tempfile
import unittest
from copy import deepcopy
from pathlib import Path

from capture import ROOT
from index import import_log
from journal import VERSIONS, audit, match, normalized, r5a, read


class BindingTest(unittest.TestCase):
    def setUp(self):
        rows = read(ROOT / "docs/tasks/examples/k8-r5a.jsonl")
        self.rows = deepcopy(rows)
        h = rows[0]
        self.cases = {k: h[k] for k in VERSIONS + ["seed"]}
        facts = rows[-2:]
        self.frame = {
            "sample": 0,
            "run": 78,
            "at": 0.09,
            "lastSequence": 2,
            "remaining": 1,
            "score": 1,
            "collected": 1,
            "pieces": [
                {
                    "id": p["id"],
                    "part": p["part"],
                    "owner": p["Owner"],
                    "accessB": p["AccessB"],
                    "linked": p["Linked"],
                }
                for p in facts[-1]["snapshot"]["Parts"]
            ],
            "shots": [
                {
                    "angle": a,
                    "detail": "high",
                    "light": "portrait",
                    "camera": "macro",
                    "png": str(a) + ".png",
                }
                for a in (0, -60, 60)
            ],
            "keys": facts,
            "events": [1, 2],
        }
        self.series = {
            "layout": "R5a",
            "run": 78,
            "seed": h["seed"],
            "sha": h["SHA"],
            "inputs": [],
            "fps": 30,
            "frames": [self.frame],
        }
        for r in self.rows:
            r["caseId"] = "V1-R5a"

    def errors(self):
        return match(self.series, self.rows, self.cases)[-1]

    def test_synthetic_decisions_and_group(self):
        rows = read(ROOT / "docs/tasks/examples/k8-r5a.jsonl")
        self.assertEqual([], r5a(rows))
        self.assertNotEqual(
            rows[-2]["CollectedCount"], rows[-2]["snapshot"]["CollectedCount"]
        )
        self.assertEqual([], self.errors())
        rows[2]["id"] = 10
        self.assertTrue(r5a(rows))

    def test_two_views_are_not_duplicate_records(self):
        self.assertEqual([], self.errors())
        self.frame["shots"].append(self.frame["shots"][0])
        self.assertIn("duplicate image", str(self.errors()))

    def test_missing_image(self):
        self.frame["shots"] = []
        self.assertIn("missing frame", str(self.errors()))

    def test_missing_transition(self):
        self.rows.pop()
        self.assertIn("missing record", str(self.errors()))

    def test_duplicate_transition(self):
        self.rows.append(self.rows[-1])
        self.assertIn("duplicate transition", str(self.errors()))

    def test_missing_key(self):
        self.frame["keys"].pop()
        self.assertIn("missing key", str(self.errors()))

    def test_parts_and_timestamp_are_exact(self):
        self.rows[-1]["part"] = 1
        self.assertIn("part", str(self.errors()))
        self.rows[-1]["At"] += 1e-12
        self.assertIn("At", str(self.errors()))

    def test_stale_session(self):
        self.rows[-1]["run"] = 79
        self.assertIn("outside header", str(self.errors()))

    def test_versions(self):
        for k in ["SHA", *VERSIONS]:
            old = self.rows[0][k]
            self.rows[0][k] = "wrong"
            self.assertIn("version " + k, str(self.errors()))
            self.rows[0][k] = old

    def test_restart_and_shared_source_run(self):
        other = deepcopy(self.rows)
        for row in other:
            row["run"] = 123
        self.rows[0]["sourceRun"] = other[0]["sourceRun"] = 8
        facts, _, _, errors = audit(self.rows + other)
        self.assertFalse(errors)
        self.assertEqual(4, len(facts))

    def test_enhanced_pose_and_gap(self):
        self.rows[0].update(sourceRun=5, fps=30)
        self.frame.update(poseAt=0.0900000005, poseIndex=1)
        self.assertIn("missing pose", str(self.errors()))

        def extra(kind):
            return {
                "type": kind,
                "At": 0.0900000005,
                "normalizedAt": 0.090000001,
                "caseId": "V1-R5a",
                "run": 78,
                "frame": 3,
            }

        self.rows.append(dict(extra("pose"), id=0, poseIndex=1))
        self.assertEqual([], self.errors())
        self.rows[-1]["normalizedAt"] = 0.09
        self.assertIn("time", str(self.errors()))
        self.rows[-1]["normalizedAt"] = normalized(self.rows[-1]["At"])
        self.rows.extend([extra("skip-display"), extra("gap"), extra("incomplete")])
        self.assertEqual(3, len(audit(self.rows)[2]))
        self.assertIn("incomplete", str(self.errors()))

    def test_touch_loss(self):
        self.series["inputs"] = [
            {"touches": [{"id": 8, "phase": "Began", "px": {"x": 1, "y": 2}, "at": 0}]}
        ]
        self.assertIn("input loss", str(self.errors()))
        self.rows.insert(
            1,
            {
                "type": "touch",
                "run": 78,
                "caseId": "V1-R5a",
                "frame": 0,
                "At": 0,
                "inputAt": 0,
                "id": 8,
                "touchId": 8,
                "phase": "Began",
                "px": {"x": 1, "y": 2},
            },
        )
        self.assertEqual([], self.errors())

    def test_distinct_face_profiles(self):
        diagnostic = {k: "support-" + k for k in VERSIONS}
        head = dict(self.rows[0], **diagnostic, profile="Face02", caseId="R5a")

        def check(head):
            return audit([head], cases=self.cases, diagnostic=diagnostic)[-1]

        self.assertFalse(check(head))
        self.assertTrue(check(dict(head, supportHash="other")))
        self.assertTrue(check(dict(head, caseId="V1-mixed")))
        self.assertFalse(check(dict(head, **self.cases, caseId="V1-mixed")))

    def test_external_log_never_claims_images(self):
        for profile, seed in [("K7-plane", "42"), ("Face02", "731")]:
            for mode in ("normal", "skip", "gap"):
                with (
                    self.subTest(profile=profile, mode=mode),
                    tempfile.TemporaryDirectory() as temp,
                ):
                    root = Path(temp)
                    header = dict(
                        self.rows[0],
                        sourceRun=55,
                        profile=profile,
                        fps=60,
                        seed=seed,
                        caseId="variant",
                        frame=0,
                        normalizedAt=0,
                    )
                    pose = {
                        "type": "pose",
                        "caseId": "variant",
                        "run": 78,
                        "frame": 6,
                        "At": 0.1,
                        "normalizedAt": 0.1,
                        "poseIndex": 1,
                        "id": 0,
                    }
                    lines = [header, pose]
                    if mode != "normal":
                        lines.append(
                            dict(pose, type="gap" if mode == "gap" else "skip-display")
                        )
                    path = root / ("variant-60-" + mode + ".jsonl")
                    table, albums = [], []
                    path.write_text(
                        "".join(json.dumps(line) + "\n" for line in lines),
                        encoding="utf-8",
                    )
                    import_log(
                        path,
                        root,
                        table,
                        albums,
                        header["SHA"],
                        dict(self.cases, seed=731),
                    )
                    self.assertFalse(albums[0]["errors"])
                    self.assertTrue(all(r["status"] == "unverified" for r in table))
                    self.assertEqual(
                        (55, 78, 0.1, 1),
                        (
                            table[0]["sourceRun"],
                            table[0]["run"],
                            table[0]["At"],
                            table[0]["poseIndex"],
                        ),
                    )

    def test_wrong_seed_or_case(self):
        self.rows[0]["seed"] = "42"
        self.assertIn("version seed", str(self.errors()))
        self.series["caseId"] = "other"
        self.assertIn("version caseId", str(self.errors()))

    def test_duplicate_pose_and_sample(self):
        pose = {
            "type": "pose",
            "caseId": "V1-R5a",
            "run": 78,
            "frame": 6,
            "At": 0.1,
            "normalizedAt": 0.1,
            "poseIndex": 1,
            "id": 0,
        }
        self.rows.extend([pose, pose])
        self.assertIn("poseIndex", str(self.errors()))
        self.series["frames"].append(self.frame)
        self.assertIn("duplicate sample", str(self.errors()))

    def test_missing_journal(self):
        with tempfile.TemporaryDirectory() as temp:
            self.rows = read(Path(temp) / "missing")
            self.assertIn("missing header", str(self.errors()))


if __name__ == "__main__":
    unittest.main()
