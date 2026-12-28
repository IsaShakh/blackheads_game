#if UNITY_EDITOR
using System.Linq;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Tool = Blackheads.Session.ToolCode;

namespace Blackheads.Tests
{
    public sealed class LoopContactTests : RouteFixture
    {
        GestureInput input;
        ToolDriver driver;
        PartState Part => live.Loop.Current.Parts.Single(p => p.Key.Id == 4);
        ToolPose Pose => driver.LastPose.Value;

        [SetUp]
        public void CreateInput()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            router = input.Router;
            driver = input.GetComponent<ToolDriver>();
            router.SetMode(GestureMode.Tool);
        }

        [TearDown]
        public void RemoveInput()
        {
            Object.DestroyImmediate(input.gameObject);
        }

        void Open(params Placement[] sites)
        {
            var result = Start(sites.Length == 0 ? new[] { Target(Plug, Step(Tool.Loop)) } : sites);
            Assert.That(result.Valid, Is.True, result.Reason);
            driver.Bind(input, live, surface, camera, live.Layout.Support);
            driver.SetCorrection(Vector2.zero, 1);
        }

        // Millimetres relative to ID 4 in the K7 plane.
        Vector2 At(float x = 0, float y = 0) => camera.WorldToScreenPoint(new Vector3(x - 10, y - 10) * .001f);
        void Touch(Phase phase, double time, float x = 0, float y = 0)
        {
            router.Handle(1, phase, At(x, y), time);
            driver.AdvanceTo(time);
        }

        Placement Site(int id, float x)
        {
            var anchor = new Anchor(0, new Vector3(.5f - x / 40, .25f, .25f + x / 40));
            return new Placement(id, "nose", anchor, id, .0004f, version, Plug,
                new Route(id, Step(Tool.Loop, at: anchor)));
        }

        [Test]
        public void HalfRadiusContributesHalfEffortOnlyOnce()
        {
            Open();
            Touch(Phase.Began, 0, .625f);
            driver.AdvanceTo(.8);
            Assert.That(Pose.Factors[1], Is.EqualTo(.5).Within(1e-5));
            Assert.That(Part.Path, Is.EqualTo(.14).Within(2e-5));
        }

        [Test]
        public void EntryIsNarrowerThanHoldAndLossRequiresANewRamp()
        {
            Open();
            Touch(Phase.Began, 0, 1.1f);
            driver.AdvanceTo(.5);
            Assert.That(Pose.Key, Is.Null);
            Touch(Phase.Moved, .51);
            Assert.That(Pose.Key?.Id, Is.EqualTo(4));
            Touch(Phase.Moved, .52, 1.1f);
            Assert.That(Pose.Key?.Id, Is.EqualTo(4));
            Touch(Phase.Moved, .53, 1.4f);
            Assert.That(Pose.Key, Is.Null);
            Touch(Phase.Moved, .54, 1.1f);
            Assert.That(Pose.Key, Is.Null);
            Touch(Phase.Moved, .55);
            driver.AdvanceTo(.85);
            Assert.That(Part.Path, Is.Zero);
            Assert.That(Part.Preload, Is.Positive);
        }

        [Test]
        public void ClosedNeedsConfirmationAndFreshContact()
        {
            Open(Target(Closed, Step(Tool.VidalNeedle), Step(Tool.Loop)));
            Touch(Phase.Began, 0);
            driver.AdvanceTo(1);
            Assert.That(Pose.Valid, Is.True);
            Assert.That(Pose.Key, Is.Null);
            Assert.That(Part.Preload, Is.Zero);
            Touch(Phase.Ended, 1.01);
            live.Loop.Timeline.Push(1.05, new Drive(Part.Key, Tool.VidalNeedle, action: ActionKind.Confirm));
            driver.AdvanceTo(1.05);
            Assert.That(Part.AccessB, Is.True);
            Touch(Phase.Began, 1.1);
            driver.AdvanceTo(2.2);
            Assert.That((Part.Owner, live.Loop.Score), Is.EqualTo((Owner.InFlight, 1)));
        }

        [TestCase(4)]
        [TestCase(9)]
        public void SupportedMassExitsOnceAndNeverEntersTheRim(int kind)
        {
            var profile = kind == 4 ? Shape.Grain(true, System.Numerics.Vector3.One * .0001f,
                System.Numerics.Vector2.One * .001f, .1, .1, .3) : Shape.Filament(.001, .0002, .2, .4, .8, .5);
            Open(Target(profile, Step(Tool.Loop)));
            Touch(Phase.Began, 0);
            driver.AdvanceTo(2);
            Touch(Phase.Ended, 2.01);
            Touch(Phase.Began, 2.1);
            driver.AdvanceTo(4);
            Assert.That((Part.Owner, live.Loop.Score), Is.EqualTo((Owner.InFlight, 1)));
            Assert.That(Pose.Key, Is.Null);
            Assert.That(live.Loop.Current.Mounts, Is.Empty);
        }

        [TestCase(3)]
        [TestCase(9)]
        public void SurfaceResponseDoesNotFeedIneligibleOrBackgroundMass(int kind)
        {
            if (kind == 3) Open(Target(Macro, Step(Tool.VidalNeedle), Step(Tool.Fingers)));
            else Open(new Placement(9, "nose", Tip, 4, .0005f, version));
            int drives = 0;
            live.Loop.Timeline.DriveRecorded += _ => drives++;
            Touch(Phase.Began, 0);
            driver.AdvanceTo(3);
            Assert.That(Pose.Valid && Pose.Factors[2] > 0, Is.True);
            Assert.That(Pose.Key, Is.Null);
            Assert.That((drives, live.Loop.Score), Is.EqualTo((0, 0)));
        }

        [Test]
        public void SpeedAndAlignmentEachApplyOnceOnTheRecordedSegment()
        {
            Open();
            Touch(Phase.Began, 0, .625f);
            driver.AdvanceTo(.4);
            var before = Part.Preload;
            const float angle = .16f;
            // Snapping at d=R/2 halves both radii, chord = 2 r sin(theta / 2).
            double seconds = .000625 * System.Math.Sin(angle * .5) / .08;
            Touch(Phase.Moved, .4 + seconds, .625f * Mathf.Cos(angle), .625f * Mathf.Sin(angle));
            Assert.That(Pose.Speed, Is.EqualTo(.08).Within(.0001));
            Assert.That(Pose.Factors[0], Is.EqualTo(.5).Within(.001));
            Assert.That((Part.Preload - before) / seconds, Is.EqualTo(.25).Within(.001));
            driver.AdvanceTo(.5);
            Assert.That(Part.Preload, Is.EqualTo(before + .25 * seconds + .5 * (.1 - seconds)).Within(.00001));
        }

        [Test]
        public void MovementDuringRampDoesNotRestartTheClock()
        {
            Open();
            Touch(Phase.Began, 0);
            for (int i = 1; i < 10; i++) Touch(Phase.Moved, .04 * i);
            driver.AdvanceTo(.68);
            Assert.That(Part.Volume, Is.EqualTo(.425).Within(1e-6));
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void TouchUsesSharedOffsetAndMouseAimsDirectly(int id)
        {
            Assert.That(Start(Target(Plug, Step(Tool.Loop))).Valid, Is.True);
            driver.Bind(input, live, surface, camera, live.Layout.Support);
            float dy = id < 0 ? 0 : Mathf.Min(camera.pixelHeight * .11f,
                Screen.dpi > 0 ? Screen.dpi * .34f : camera.pixelWidth * .16f);
            router.Handle(id, Phase.Began, At() - dy * Vector2.up, 0);
            driver.AdvanceTo(.68);
            Assert.That(driver.View.OffsetPx, Is.EqualTo(Vector2.up * dy));
            Assert.That(Part.Volume, Is.EqualTo(.425).Within(1e-6));
        }

        [Test]
        public void SparseDragDoesNotChargeStationaryTimeAcrossTheWholeStroke()
        {
            Open();
            Touch(Phase.Began, 0);
            Touch(Phase.Moved, 1, 4);
            Assert.That((Part.Owner, live.Loop.Score), Is.EqualTo((Owner.Target, 0)));
            Assert.That(Part.Preload, Is.Zero);
            Assert.That(Pose.Key, Is.Null);
        }

        [Test]
        public void PoseUsesCommittedVolumeEvenWhenIntermediateFramesWereSkipped()
        {
            Open();
            Touch(Phase.Began, 0);
            driver.AdvanceTo(.68);
            Assert.That(Pose.Factors[2], Is.EqualTo(.4 + .6 * .425).Within(1e-6));
            driver.AdvanceTo(1);
            Assert.That(Part.Owner, Is.EqualTo(Owner.InFlight));
            Assert.That(Pose.Key, Is.Null);
            Assert.That(Pose.Factors[2], Is.Zero);
        }

        [Test]
        public void SupportLossOnTheDeadlineSuppressesDetach()
        {
            Open();
            Touch(Phase.Began, 0);
            driver.AdvanceTo(.68);
            surface.enabled = false;
            driver.AdvanceTo(.93);
            Assert.That((Pose.Valid, Part.LimitPending, live.Loop.Score), Is.EqualTo((false, true, 0)));
            surface.enabled = true;
            driver.AdvanceTo(2);
            Assert.That(live.Loop.Score, Is.Zero);
        }

        [Test]
        public void CoTimedBeginAndMoveUseOneLoadAtTheFinalPoint()
        {
            Open();
            router.Handle(1, Phase.Began, At(.625f), .1);
            router.Handle(1, Phase.Moved, At(), .1);
            driver.AdvanceTo(.78);
            Assert.That(Part.Volume, Is.EqualTo(.425).Within(1e-6));
        }

        [Test]
        public void CameraChangeCannotRetargetQueuedContact()
        {
            Open();
            router.Handle(1, Phase.Began, At(4), 0);
            camera.transform.position -= Vector3.right * .004f;
            driver.AdvanceTo(1);
            Assert.That((Part.Path, live.Loop.Score), Is.EqualTo((0d, 0)));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void RecordedMoveRetainsItsPhysicalStartAcrossDisplayFrames(int fps)
        {
            Open();
            router.Handle(1, Phase.Began, At(), .016);
            router.Handle(1, Phase.Moved, At(4), .955);
            if (fps > 0)
                for (int i = 1; (double)i / fps < .955; i++) driver.AdvanceTo((double)i / fps);
            driver.AdvanceTo(1);
            Assert.That((Part.Path, live.Loop.Score), Is.EqualTo((0d, 0)));
        }

        [Test]
        public void OuterEdgeBreakPrecedesDeadlineWithinOneShortStep()
        {
            Open(Site(4, -7.5f));
            Touch(Phase.Began, 0, -8.05f);
            driver.AdvanceTo(1.430);
            Assert.That(Part.Linked, Is.True);
            Touch(Phase.Moved, 1.450, -8.16f);
            Assert.That(Pose.Valid, Is.False);
            Assert.That((Part.Owner, live.Loop.Score), Is.EqualTo((Owner.Target, 0)));
            Assert.That(Part.Path, Is.InRange(.97, .99999));
        }

        [TestCase(true, .930, 0)]
        [TestCase(false, .930, 0)]
        [TestCase(true, .931, 1)]
        [TestCase(false, .931, 1)]
        public void RevokedReleaseCarriesNoFictitiousStroke(bool buttonFirst, double at, int expected)
        {
            Open();
            router.Handle(1, Phase.Began, At(), 0);
            if (buttonFirst) router.Handle(2, Phase.Began, At(), at, true);
            router.Handle(1, Phase.Ended, At(4), at);
            if (!buttonFirst) router.Handle(2, Phase.Began, At(), at, true);
            driver.AdvanceTo(1);
            Assert.That(live.Loop.Score, Is.EqualTo(expected));
            Assert.That(Part.LimitPending, Is.EqualTo(at == .930));
        }

        [Test]
        public void CameraChangeCannotRetargetQueuedRelease()
        {
            Open();
            router.Handle(1, Phase.Began, At(4), 0);
            router.Handle(1, Phase.Ended, At(4), 1);
            camera.transform.position -= Vector3.right * .004f;
            driver.AdvanceTo(1);
            Assert.That((Part.Path, live.Loop.Score), Is.EqualTo((0d, 0)));
        }

        [Test]
        public void HoldAndTransferAtTip()
        {
            Open();
            Touch(Phase.Began, 0);
            driver.AdvanceTo(.430);
            Assert.That(Part.Preload, Is.EqualTo(.23).Within(1e-8));
            Assert.That(Part.Path, Is.Zero);
            driver.AdvanceTo(.680);
            Assert.That(Part.Path, Is.EqualTo(.5).Within(1e-6));
            Assert.That(Part.Volume, Is.EqualTo(.425).Within(1e-6));
            Assert.That(Pose.Key, Is.EqualTo(Part.Key));
            Assert.That(Pose.Points, Has.Length.EqualTo(96));
            Assert.That(Pose.Points.All(p => Mathf.Abs((p - Pose.Center).magnitude - .00212f) < 1e-6f), Is.True);
            Assert.That(Pose.Factors[1], Is.EqualTo(1).Within(1e-6));
            Touch(Phase.Ended, .680);
            router.SelectTool(ToolKind.Tweezers);
            driver.AdvanceTo(1.5);
            Assert.That(Part.Volume, Is.EqualTo(.425).Within(1e-6));
            Assert.That((Part.Owner, live.Loop.Score, Pose.Valid), Is.EqualTo((Owner.Target, 0, false)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EqualNeighborsKeepSmallerIdThroughJitter(bool reverse)
        {
            var left = Site(4, -.625f);
            var right = Site(7, .625f);
            Open(reverse ? new[] { right, left } : new[] { left, right });
            Touch(Phase.Began, 0);
            Assert.That(Pose.Key?.Id, Is.EqualTo(4));
            Touch(Phase.Moved, .25, .48f);
            Assert.That(Pose.Key?.Id, Is.EqualTo(4), "Outside entry radius, inside hold radius");
            Touch(Phase.Moved, .35, -.05f);
            driver.AdvanceTo(1.1);
            Assert.That(Part.Path, Is.Positive);
            Assert.That(live.Loop.Current.Parts.Single(p => p.Key.Id == 7).Preload, Is.Zero);
            Assert.That(live.Loop.Score, Is.Zero);
        }

        [Test]
        public void MissPressesSurfaceOnly()
        {
            Open();
            Touch(Phase.Began, 0, 3);
            driver.AdvanceTo(2);
            Assert.That(Pose.Valid, Is.True);
            Assert.That(Pose.Key, Is.Null);
            Assert.That(Pose.Factors[2], Is.Positive);
            Assert.That((Part.Preload, Part.Path, live.Loop.Score), Is.EqualTo((0d, 0d, 0)));
        }

        [Test]
        public void LosingOuterEdgePreservesProtrusion()
        {
            Open(Site(4, -7.5f));
            Touch(Phase.Began, 0, -7.5f);
            driver.AdvanceTo(.68);
            Assert.That(Part.Volume, Is.EqualTo(.425).Within(1e-6));
            // Centre and wire centreline still on mesh, but the outer lip leaves it.
            Touch(Phase.Moved, .69, -8.13f);
            Assert.That(Pose.Valid, Is.False);
            var left = Part.Path;
            driver.AdvanceTo(2);
            Assert.That(Part.Path, Is.EqualTo(left));
            Assert.That(live.Loop.Score, Is.Zero);
        }

        [TestCase(.929, 0, 30)]
        [TestCase(.930, 0, 60)]
        [TestCase(.930, 0, 0)]
        [TestCase(.931, 1, 30)]
        [TestCase(.931, 1, 60)]
        [TestCase(.931, 1, 0)]
        public void ExactCancellation(double at, int score, int fps)
        {
            Open();
            Touch(Phase.Began, 0);
            if (fps > 0)
                for (int i = 1; (double)i / fps < at; i++) driver.AdvanceTo((double)i / fps);
            Touch(Phase.Canceled, at);
            driver.AdvanceTo(2);
            Assert.That(live.Loop.Score, Is.EqualTo(score));
            Assert.That(Part.Owner, Is.EqualTo(score == 0 ? Owner.Target : Owner.InFlight));
            Assert.That(Part.LimitPending, Is.EqualTo(at == .930));
            Assert.That(Part.Path, Is.Positive);
        }
    }
}
#endif
