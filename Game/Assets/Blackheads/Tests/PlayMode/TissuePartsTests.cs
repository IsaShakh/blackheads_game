#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Tool = Blackheads.Session.ToolCode;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Tests
{
    public sealed class TissuePartsTests : RouteFixture
    {
        GestureInput input;
        ToolDriver driver;
        readonly List<PartKey> bound = new();
        readonly List<ToolPose> poses = new();
        LoopSession Session => live.Loop;
        PartKey Key(int part, int id = 4) => new(Session.Current.Run, id, part);
        PartKey[] Picked => Session.Transitions.Where(t => t.Event == EventKind.Collected).Select(t => t.Key).ToArray();

        [SetUp]
        public void CreateInput()
        {
            bound.Clear();
            poses.Clear();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            router = input.Router;
            driver = input.GetComponent<ToolDriver>();
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Tissue);
        }

        [TearDown]
        public void RemoveInput() => Object.DestroyImmediate(input.gameObject);

        bool Bind(PartKey key, Vector2 sheet, out Mount mount)
        {
            bound.Add(key);
            mount = new Mount(key, 17, new V3(sheet.x, sheet.y, 0), System.Numerics.Quaternion.Identity, 9, V3.UnitX);
            return true;
        }

        void Open(Placement site, bool extra = false)
        {
            var sites = new List<Placement> { site };
            if (extra)
                for (int id = 5; id <= 7; id++)
                {
                    float d = (id - 4) * .075f;
                    var a = new Anchor(0, new Vector3(.5f - d, .25f, .25f + d));
                    sites.Add(new Placement(id, "nose", a, id, .0005f, version, Pair,
                        new Route(id, Step(Tool.Strip, at:a), Step(Tool.Tweezers, at:a, part:1))));
                }
            var result = Start(sites.ToArray());
            Assert.That(result.Valid, Is.True, result.Reason);
            driver.Bind(input, live, surface, camera, live.Layout.Support);
            driver.TissueCarrier = Bind;
            driver.Posed += poses.Add;
        }

        void Free(PartKey key, Tool tool = Tool.Tweezers, bool release = true)
        {
            Session.Timeline.Push(.1, new Drive(key, tool, p: Session.ShapeFor(key.Id).Kind == 10 ? 0 : 1,
                t:1, c:1, distanceM:.01, distanceAfterBM:.01, intervalSeconds:2, freeCorner:true));
            if (release) Session.Timeline.Push(2.1, new Drive(key, tool, action:ActionKind.Release));
        }

        void Groups(bool extra = false, bool both = true)
        {
            Open(Target(Pair, Step(Tool.Strip), Step(Tool.Tweezers, part:1)), extra);
            Free(Key(0));
            if (both) Free(Key(1));
            if (extra)
            {
                Free(Key(0, 5));
                Free(Key(0, 6));
                Free(Key(0, 7), release:false);
            }
            driver.AdvanceTo(2.2);
        }

        // Millimetres on the K7 plane, measured from ID 4.
        static Vector3 Point(float x, float y = 0) => new Vector3(x - 10, y - 10, 0) * .001f;
        Vector2 At(float x, float y = 0) => camera.WorldToScreenPoint(Point(x, y));
        void Land(PartKey key, float x, float y = 0, double time = 2.2)
        {
            var p = Point(x,y);
            var position = new V3(p.x, p.y, 0);
            var weights = new V3(.5f - (x+y)/40, .25f + y/40, .25f + x/40);
            Assert.That(driver.Register(new LandingData(key, time, 0, weights, position, -V3.UnitZ, V3.UnitX,
                new[] { position, position + V3.UnitX * .0001f, position + V3.UnitY * .0001f })), Is.True);
        }

        void Touch(Phase phase, double time, float x = 0, float y = 0)
        {
            router.Handle(1, phase, At(x,y), time);
            driver.AdvanceTo(time);
        }

        [TestCase(1, Tool.Loop)]
        [TestCase(2, Tool.Loop)]
        [TestCase(3, Tool.Fingers)]
        [TestCase(4, Tool.Loop)]
        [TestCase(5, Tool.Fingers)]
        [TestCase(6, Tool.Fingers)]
        [TestCase(7, Tool.Tweezers)]
        [TestCase(8, Tool.Tweezers)]
        [TestCase(9, Tool.Loop)]
        [TestCase(10, Tool.Tweezers)]
        public void OnlyOneSilentCollectionAfterLanding(int kind, Tool tool)
        {
            var shape = kind switch
            {
                1 => Plug, 2 => Closed, 3 => Macro,
                4 => Shape.Grain(true, V3.One * .0001f, System.Numerics.Vector2.One * .001f, .1, .1, .3),
                5 => Shape.Drop(.2, .1, .5, .4, .25),
                6 => Shape.Funnel(.002, .1, .3, .1, .4, .4, .5, .001),
                7 => Shape.Hair(.005, .002, .001, .2, .2),
                8 => Pair, 9 => Shape.Filament(.001, .0002, .2, .4, .8, .5),
                _ => Shape.Flake(.2, .1, .8)
            };
            bool closed = kind == 2 || kind == 3;
            Open(closed ? Target(shape, Step(Tool.VidalNeedle), Step(tool)) :
                kind == 8 ? Target(shape, Step(Tool.Strip), Step(tool, part:1)) : Target(shape, Step(tool)));
            if (closed) Session.Timeline.Push(.01, new Drive(Key(0), Tool.VidalNeedle, action:ActionKind.Confirm));
            Free(Key(0), tool);
            driver.AdvanceTo(2.2);
            Assert.That(Session.Current.Parts[0].Owner, Is.EqualTo(Owner.InFlight));
            int score = Session.Score, pulses = 0;
            Session.FeedbackRequested += f => { if (f.Sound || f.Haptic) pulses++; };
            Touch(Phase.Began, 3);
            Assert.That(bound, Is.Empty);
            Land(Key(0), 0, time:3.1);
            Touch(Phase.Moved, 3.2);
            Touch(Phase.Ended, 3.3);
            Touch(Phase.Began, 3.4);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            Assert.That((Session.Score, pulses, Session.LooseCount), Is.EqualTo((score, 0, 0)));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void FastEndOrdersByEntryAcrossDisplayFrames(int fps)
        {
            Groups();
            Land(Key(0), 9);
            Land(Key(1), 5);
            router.Handle(1, Phase.Began, At(-2), 3);
            router.Handle(1, Phase.Ended, At(12), 4);
            for (int i = 1; i < fps; i++) driver.AdvanceTo(3 + (double)i / fps);
            driver.AdvanceTo(4);
            CollectionAssert.AreEqual(new[] { Key(1), Key(0) }, Picked);
            CollectionAssert.AreEqual(Picked, bound);
            var events = Session.Transitions.Where(t => t.Event == EventKind.Collected).ToArray();
            Assert.That(events[0].At, Is.EqualTo(3.25).Within(1e-5));
            Assert.That(events[1].At, Is.EqualTo(3 + 7.5/14).Within(1e-5));
            var hits = poses.Where(p => p.Key.HasValue).ToArray();
            CollectionAssert.AreEqual(Picked, hits.Select(p => p.Key.Value));
            Assert.That(hits.All(p => p.CarrierId == 17 && p.Points.Length == 17 && p.Factors.Length == 4), Is.True);
            Assert.That(hits[0].Points.Last(), Is.EqualTo(Point(5)));
            Assert.That(hits[0].At, Is.EqualTo(events[0].At));
        }

        [Test]
        public void EqualTimesUseIdThenPartEvenIfRegisteredBackwards()
        {
            Groups(extra:true);
            Land(Key(0,5), 1);
            Land(Key(1), 1);
            Land(Key(0), 1);
            Touch(Phase.Began, 3);
            CollectionAssert.AreEqual(new[] { Key(0), Key(1), Key(0,5) }, bound);
            CollectionAssert.AreEqual(bound, Session.Current.Mounts.Select(m => m.Key));
        }

        [TestCase(3.15, 3.35)]
        [TestCase(3.6, 3.6)]
        [TestCase(4.1, 0)]
        public void CrossingUsesOnlyTimeOnSkin(double landing, double expected)
        {
            Groups();
            Land(Key(0), 7, time:landing);
            driver.TissueCarrier = (PartKey k, Vector2 sheet, out Mount m) =>
            {
                Assert.That(Session.Current.Parts[0].Owner, Is.EqualTo(Owner.Landed));
                return Bind(k, sheet, out m);
            };
            Touch(Phase.Began, 3);
            Touch(Phase.Ended, 4, 10);
            if (expected == 0) Assert.That(bound, Is.Empty);
            else
            {
                CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
                Assert.That(Session.Transitions.Last().At, Is.EqualTo(expected).Within(1e-5));
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void NoTransferWithoutValidBinding(int failure)
        {
            Groups();
            Land(Key(0), 1);
            if (failure == 0) driver.TissueCarrier = null;
            else driver.TissueCarrier = (PartKey k, Vector2 sheet, out Mount m) =>
            {
                Bind(failure == 2 ? Key(1) : k, sheet, out m);
                return failure == 2;
            };
            Touch(Phase.Began, 3);
            Assert.That(Picked, Is.Empty);
            Assert.That(poses.Any(p => p.Key.HasValue), Is.False);
            Assert.That(Session.Current.Landings.Count, Is.EqualTo(1));
            driver.TissueCarrier = Bind;
            Touch(Phase.Moved, 3.1);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            driver.Unbind();
            Assert.That(driver.TissueCarrier, Is.Null);
        }

        [Test]
        public void ChangedCameraCannotRetargetOldPixels()
        {
            Groups();
            Land(Key(0), 0);
            router.Handle(1, Phase.Began, At(6), 3);
            router.Handle(1, Phase.Ended, At(6), 4);
            camera.transform.position -= Vector3.right * .006f;
            driver.AdvanceTo(4);
            Assert.That(bound, Is.Empty);
        }

        [Test]
        public void BorderNarrowsPadInsteadOfLosingValidSide()
        {
            Groups();
            Land(Key(0), -7);
            Land(Key(1), -5);
            Touch(Phase.Began, 3, -9);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            var pose = poses.Last();
            Assert.That(pose.Points.Length, Is.EqualTo(16 + pose.PickupKeys.Length));
            var edge = pose.Points.Take(16);
            Assert.That(edge.Min(p => p.x), Is.GreaterThanOrEqualTo(-.020001f));
            Assert.That(edge.Max(p => p.x), Is.EqualTo(-.0155f).Within(1e-6));
        }

        [Test]
        public void CancelOnSecondEntryWithinSameSampleAllowsEarlierOne()
        {
            Groups();
            Land(Key(0), 4.5f);
            Land(Key(1), 9.5f);
            Touch(Phase.Began, 3);
            router.Handle(1, Phase.Moved, At(6), 4);
            router.Handle(1, Phase.Canceled, At(6), 4);
            driver.AdvanceTo(4);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            CollectionAssert.AreEqual(Picked, bound);
            Assert.That(Session.Transitions.Last().At, Is.EqualTo(3 + 1.0/6).Within(1e-5));
        }

        [Test]
        public void MotionAloneDrivesRustle()
        {
            Groups();
            Touch(Phase.Began, 3);
            router.Handle(1, Phase.Moved, At(2), 3.05);
            driver.AdvanceTo(3.051);
            var source = driver.GetComponentInChildren<TissueRustle>().GetComponent<AudioSource>();
            Assert.That(source.volume, Is.Positive);
            driver.AdvanceTo(3.1);
            Assert.That(source.volume, Is.Zero);
            Touch(Phase.Moved, 3.2, 4);
            Session.SoundEnabled = false;
            Assert.That(source.volume, Is.Zero);
        }

        // A 0.2 mm excluded strip at x = 2..2.2, y = 4..6 mm. Smaller than one sweep step.
        protected override CoveragePlane Exclusion
        {
            get
            {
                var bits = new byte[200 * 20 / 8];
                const int cell = 7 * 200 + 60;
                bits[cell / 8] |= 1 << (cell % 8);
                // A separate island at y = -5 mm, between two forbidden cells.
                foreach (int i in new[] { 2 * 200 + 58, 2 * 200 + 62 })
                    bits[i / 8] |= (byte)(1 << (i % 8));
                return new CoveragePlane(200, 20, bits);
            }
        }

        [Test]
        public void VisibleLandingAcrossExcludedStripRequiresNewPatch()
        {
            Groups();
            Land(Key(0), 3, 5);
            Touch(Phase.Began, 3, 0, 5);
            Assert.That(bound, Is.Empty);
            Assert.That(poses.Last().Points.Max(p => p.x), Is.LessThan(Point(2,5).x));
            Touch(Phase.Ended, 4, 3, 5);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            Assert.That(Session.Transitions.Last().At, Is.EqualTo(3 + 2.2/3).Within(.0001));
        }

        [TestCase(2.1f)]
        [TestCase(2.4f)]
        public void LastSupportedPrefixBeforeHoleIncludesGrazingPart(float end)
        {
            Groups();
            Land(Key(0), 1.85f, 8.495f);
            Touch(Phase.Began, 3, 0, 5);
            Touch(Phase.Ended, 4, end, 5);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            double first = 1.85 - System.Math.Sqrt(3.5*3.5 - 3.495*3.495);
            Assert.That(Session.Transitions.Last().At, Is.EqualTo(3 + first/end).Within(.0001));
        }

        [Test]
        public void ActiveZoneDoesNotFilterARegistrationFromElsewhere()
        {
            Groups();
            Land(Key(0), 0);
            Assert.That(live.SelectZone("cheek"), Is.True);
            Touch(Phase.Began, 3);
            Assert.That(live.GetZoneProgress("nose").CollectedCount, Is.EqualTo(1));
            Assert.That(live.GetZoneProgress("cheek").CollectedCount, Is.Zero);
        }

        [Test]
        public void ExitPreservesOnlyTheVisiblePrefix()
        {
            Groups();
            Land(Key(0), 6);
            Land(Key(1), 0, 4);
            Touch(Phase.Began, 3);
            Touch(Phase.Ended, 4, 200);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            Assert.That(poses.Last().Valid, Is.False);
            Assert.That(Session.Transitions.Last().At, Is.EqualTo(3.0125).Within(1e-5));
        }

        [Test]
        public void RevokedEndIsNotAStroke()
        {
            Groups();
            Land(Key(0), 6);
            Touch(Phase.Began, 3);
            router.Handle(1, Phase.Ended, At(10), 4);
            router.Handle(2, Phase.Began, At(0), 4, true);
            driver.AdvanceTo(4);
            Assert.That(bound, Is.Empty);
        }

        [TestCase(3.9, true)]
        [TestCase(3.999999999, false)]
        public void ExitAfterConfirmedHoldCannotReopenClosedTime(double hold, bool collect)
        {
            Groups();
            Land(Key(0), 6);
            Touch(Phase.Began, 3);
            driver.AdvanceTo(hold);
            Touch(Phase.Ended, 4, 200);
            Assert.That(Picked.Length, Is.EqualTo(collect ? 1 : 0));
            if (collect)
                Assert.That(Session.Transitions.Last().At, Is.EqualTo(hold + (4 - hold) * 2.5/200).Within(1e-6));
            Assert.That(poses.Last().Valid, Is.False);
        }

        [TestCase(0, 3.993, false)]
        [TestCase(30, 3.993, false)]
        [TestCase(60, 3.993, false)]
        [TestCase(30, 3.6, true)]
        [TestCase(60, 3.6, true)]
        public void LateEndUsesPhysicalCrossingForLanding(int fps, double landing, bool expected)
        {
            Groups();
            Land(Key(0), 5, time:landing);
            Touch(Phase.Began, 3, -2);
            for (int i = 1; i < fps; i++) driver.AdvanceTo(3 + (double)i / fps);
            Touch(Phase.Ended, 4, 12);
            Assert.That(Picked.Length, Is.EqualTo(expected ? 1 : 0));
            if (expected)
                Assert.That(Session.Current.Mounts[0].LocalM.X, Is.EqualTo(-.0014f).Within(1e-6));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void DisplayFramesDoNotRetryRejectedCarrier(int fps)
        {
            Groups();
            Land(Key(0), 5);
            driver.TissueCarrier = (PartKey k, Vector2 sheet, out Mount m) =>
            {
                Bind(k, sheet, out m);
                return Mathf.Abs(sheet.x) < .001f;
            };
            router.Handle(1, Phase.Began, At(-2), 3);
            router.Handle(1, Phase.Ended, At(12), 4);
            for (int i = 1; i < fps; i++) driver.AdvanceTo(3 + (double)i / fps);
            driver.AdvanceTo(4);
            Assert.That(Picked, Is.Empty);
            CollectionAssert.AreEqual(new[] { Key(0) }, bound);
        }

        [Test]
        public void LateExitCannotCollectLandingAfterPhysicalCrossing()
        {
            Groups();
            Land(Key(0), 6, time:3.85);
            Touch(Phase.Began, 3);
            driver.AdvanceTo(3.9);
            Touch(Phase.Ended, 4, 200);
            Assert.That(Picked, Is.Empty);
        }

        [Test]
        public void LostHistoryDropsQueuedContinuationButKeepsNewStroke()
        {
            Groups();
            Land(Key(0), 6);
            Land(Key(1), -5);
            router.Handle(1, Phase.Began, At(0), 3);
            router.Handle(1, Phase.Ended, At(10), 4);
            router.Handle(1, Phase.Began, At(-5), 5);
            router.Handle(1, Phase.Ended, At(-5), 6);
            driver.AdvanceTo(3);
            driver.HistoryLost(3.1);
            driver.AdvanceTo(4);
            Assert.That(Picked, Is.Empty);
            driver.AdvanceTo(6);
            CollectionAssert.AreEqual(new[] { Key(1) }, Picked);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SameStampButtonPreservesMeasuredPrefix(bool buttonFirst)
        {
            Groups();
            Land(Key(0), 4.5f);
            Land(Key(1), 9.5f);
            Touch(Phase.Began, 3);
            if (buttonFirst) router.Handle(2, Phase.Began, At(0), 4, true);
            router.Handle(1, Phase.Moved, At(6), 4);
            if (!buttonFirst) router.Handle(2, Phase.Began, At(0), 4, true);
            driver.AdvanceTo(4);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            CollectionAssert.AreEqual(Picked, bound);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NarrowIslandBetweenTwoMissedSamples(bool split)
        {
            Groups();
            Land(Key(0), 2, -5);
            router.Handle(1, Phase.Began, At(0,-5), 3);
            router.Handle(1, Phase.Ended, At(4.2f,-5), 4);
            if (split) driver.AdvanceTo(3.5);
            driver.AdvanceTo(4);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            Assert.That(Session.Transitions.Last().At, Is.EqualTo(3 + 1.8/4.2).Within(.0001));
        }

        [TestCase(2.9999999997)]
        [TestCase(3.0000000003)]
        public void LandingAtSameStampKeepsPhysicalInputTime(double time)
        {
            Groups();
            Land(Key(0), 0, time:time);
            DriveTrace trace = default;
            Session.Timeline.DriveRecorded += t => trace = t;
            Touch(Phase.Began, time);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            Assert.That(trace.InputAt, Is.EqualTo(time));
            Assert.That(trace.At, Is.EqualTo(3d));
            Assert.That(poses.Single(p => p.Key.HasValue).At, Is.EqualTo(3d));
        }

        [Test]
        public void CotimedCollectionsShareOneContourAndKeepPointOrder()
        {
            Groups();
            Land(Key(1), 2);
            Land(Key(0), 1);
            Touch(Phase.Began, 3);
            var shared = poses.Single(p => p.At == 3 && p.Valid);
            CollectionAssert.AreEqual(new[] { Point(1), Point(2) }, shared.Points.Skip(16));
            CollectionAssert.AreEqual(Picked, shared.PickupKeys);
            CollectionAssert.AreEqual(new[] { Key(0), Key(1) }, Picked);
        }

        [Test]
        public void PointAndSweptParts()
        {
            Groups(extra:true);
            var alpha = Key(0);
            var beta = Key(1);
            Land(beta, 7);
            Land(Key(0,5), 4, 3.6f);
            Land(alpha, 0);
            int score = Session.Score, haptics = 0;
            Session.HapticRequested += () => haptics++;
            Touch(Phase.Began, 3);
            CollectionAssert.AreEqual(new[] { alpha }, Picked);
            Touch(Phase.Ended, 4, 10);
            CollectionAssert.AreEqual(new[] { alpha, beta }, Picked);
            Assert.That(Session.Transitions.Last().At, Is.EqualTo(3.35).Within(.00001));
            var mounts = Session.Current.Mounts;
            Assert.That(mounts.Select(m => m.Slot), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(mounts[1].LocalM.X, Is.EqualTo(.0035).Within(1e-6));
            Assert.That(mounts[1].Triangle, Is.EqualTo(9));
            Assert.That(Session.Current.Parts.Select(p => p.Owner), Does.Contain(Owner.Jaws));
            Assert.That(Session.Current.Parts.Select(p => p.Owner), Does.Contain(Owner.InFlight));
            Assert.That(Session.Current.Parts.Any(p => p.Linked), Is.True);
            Assert.That(Session.Current.Landings.Single().Key, Is.EqualTo(Key(0,5)));
            Touch(Phase.Began, 5);
            Touch(Phase.Ended, 6, 10);
            CollectionAssert.AreEqual(new[] { alpha, beta }, bound);
            Assert.That((Session.Score, Session.CollectedCount, haptics), Is.EqualTo((score, 2, 0)));
        }

        [Test]
        public void FirstGroupDoesNotWaitForLastLink()
        {
            Groups(both:false);
            Land(Key(0), 3);
            Touch(Phase.Began, 3);
            Assert.That((Session.Score, Session.CollectedCount, Session.RemainingCount), Is.EqualTo((0,1,1)));
        }

        [Test]
        public void CancellationOnBetaPreservesAlpha()
        {
            Groups();
            Land(Key(0), 0);
            Land(Key(1), 8);
            router.Handle(1, Phase.Began, At(0), 3);
            router.Handle(1, Phase.Moved, At(4.5f), 4);
            router.Handle(1, Phase.Canceled, At(4.5f), 4);
            driver.AdvanceTo(4);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            CollectionAssert.AreEqual(Picked, bound);
        }

        [Test]
        public void LandingOnStillPadNeedsNewSample()
        {
            Groups();
            Touch(Phase.Began, 3);
            Land(Key(0), 0, time:3.1);
            driver.AdvanceTo(4);
            Assert.That(Session.Current.Landings.Count, Is.EqualTo(1));
            Assert.That(bound, Is.Empty);
            Touch(Phase.Moved, 4.1);
            CollectionAssert.AreEqual(new[] { Key(0) }, Picked);
            Assert.That(Session.Transitions.Last().At, Is.EqualTo(4.1));
        }

        [Test]
        public void NewStrokeInterruptsFlipWithoutLosingFirstMount()
        {
            Groups();
            Land(Key(0), 0);
            Land(Key(1), 8);
            Touch(Phase.Began, 3);
            Touch(Phase.Ended, 3.1);
            driver.AdvanceTo(4.5);
            Assert.That(poses.Last().Factors[3], Is.Positive);
            Touch(Phase.Began, 4.6, 8);
            Assert.That(poses.Last().Factors[3], Is.Zero);
            CollectionAssert.AreEqual(new[] { Key(0), Key(1) }, Picked);
            Assert.That(Session.Current.Mounts.Count, Is.EqualTo(2));
        }
    }
}
#endif
