using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public class ToolRoutingTests : TouchInputFixture
    {
        [Test]
        public void FreshPairOrNoContact()
        {
            var input = Object.FindFirstObjectByType<GestureInput>();
            var router = input.Router;
            int staleDrives = 0, cameraJumps = 0, cancels = 0;
            router.ToolContact += (_, phase, _) =>
            {
                if (phase == Phase.Canceled) cancels++;
                else if (phase != Phase.Ended) staleDrives++;
            };
            router.Rotate += _ => cameraJumps++;
            router.Zoom += _ => cameraJumps++;
            double time = 0;
            void Touch(int id, Phase phase, bool ui = false) =>
                router.Handle(id, phase, center + Vector2.right * id, time += .01, ui);

            Touch(1, Phase.Began, true);
            Touch(1, Phase.Moved);
            Touch(1, Phase.Ended);
            Touch(1, Phase.Began);
            Touch(2, Phase.Began);
            router.SetMode(GestureMode.Tool);
            Touch(2, Phase.Ended);
            Touch(1, Phase.Moved);
            Touch(1, Phase.Ended);
            Touch(1, Phase.Began);
            Touch(2, Phase.Began);
            Touch(1, Phase.Ended);
            Touch(2, Phase.Ended);
            Assert.That((staleDrives, cancels), Is.EqualTo((1, 1)));
            staleDrives = 0;
            router.SelectTool(ToolKind.Fingers);
            Touch(1, Phase.Began);
            router.Reset();
            Touch(1, Phase.Moved);
            Touch(1, Phase.Began);
            Touch(2, Phase.Began);
            Touch(2, Phase.Moved);
            Touch(3, Phase.Began, true);
            router.SetMode(GestureMode.Camera);
            Touch(1, Phase.Moved);
            Touch(2, Phase.Ended);
            Touch(1, Phase.Ended);
            Touch(3, Phase.Ended);
            int duplicateCancels = cancels - 1;
            Assert.That((staleDrives, cameraJumps, duplicateCancels), Is.EqualTo((0, 0, 0)));
        }

        [UnityTest]
        public IEnumerator RecordedTouchKeepsOffsetMatricesAndPassiveDiagnostics()
        {
            var input = Object.FindFirstObjectByType<GestureInput>();
            var driver = input.GetComponent<ToolDriver>();
            var diagnostics = Object.FindFirstObjectByType<LoopDiagnostics>();
            yield return TapToolButton(1);
            yield return TapButton(2, "Strip Tool");
            var log = diagnostics.BeginEpisode("routing", "InputTest", "tests");
            try
            {
                driver.SetCorrection(new Vector2(2, 4), 1);
                Send(3, Phase.Began, center);
                yield return null;
                yield return TapButton(4, "Diagnostics Toggle");
                Assert.That(driver.LastPose?.Valid, Is.True);
                input.SendMessage("OnApplicationPause", true);
                Assert.That(driver.LastPose?.Valid, Is.False);
                input.SendMessage("OnApplicationPause", false);
                Send(3, Phase.Moved, center + Vector2.left);
                yield return null;
                Assert.That(driver.LastPose?.Valid, Is.False);
                Send(3, Phase.Ended, center);
                yield return null;
                diagnostics.EndEpisode();
                string[] lines = System.IO.File.ReadAllLines(log.FilePath);
                string down = lines.First(l => l.Contains("\"type\":\"touch\""));
                foreach (string field in new[] { "arrival", "At", "px", "offsetPx", "gain", "view", "projection",
                    "headToWorld", "rect", "safeArea", "dpi", "Strip" }) StringAssert.Contains(field, down);
                Assert.That(lines.Any(l => l.Contains("\"passive\":true")), Is.True);
                Assert.That(lines.Any(l => l.Contains("\"type\":\"pause\"")), Is.True);
            }
            finally
            {
                diagnostics.EndEpisode();
                System.IO.File.Delete(log.FilePath);
            }
        }

        [UnityTest]
        public IEnumerator CrossingButtonBetweenSamplesBreaksPathUntilRelease()
        {
            yield return TapToolButton(1);
            yield return TapButton(2, "Vacuum Tool");
            var driver = Object.FindFirstObjectByType<ToolDriver>();
            int breaks = 0;
            driver.Posed += p => { if (!p.Valid) breaks++; };
            Send(3, Phase.Began, center);
            yield return null;
            Assert.That(driver.LastPose?.Valid, Is.True);
            Vector2 button = ButtonCenter("Strip Tool");
            Send(3, Phase.Moved, new Vector2(button.x, 1));
            Send(3, Phase.Moved, center);
            yield return null;
            Assert.That(driver.LastPose?.Valid, Is.False);
            Assert.That(breaks, Is.EqualTo(1));
            Send(3, Phase.Ended, center);
            yield return null;
        }

        [UnityTest]
        public IEnumerator LoopLeavingViewportRequiresFreshContact()
        {
            yield return TapToolButton(1);
            Send(2, Phase.Began, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Send(2, Phase.Moved, new Vector2(view.pixelRect.xMax + 5, center.y));
            Send(2, Phase.Moved, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Send(2, Phase.Ended, center);
            yield return null;
        }

        [UnityTest]
        public IEnumerator OldButtonReleaseCannotChangeReboundSession()
        {
            yield return TapToolButton(1);
            var input = Object.FindFirstObjectByType<GestureInput>();
            var scene = input.GetComponent<TestSurfaceView>();
            Vector2 button = ButtonCenter("Camera Mode");
            Send(2, Phase.Began, button);
            yield return null;
            scene.enabled = false;
            scene.enabled = true;
            Send(2, Phase.Ended, button);
            yield return null;
            Assert.That(input.Router.Mode, Is.EqualTo(GestureMode.Tool));
        }

        [UnityTest]
        public IEnumerator EveryChoiceIsReachableAndOnlyItsOwnRouteRuns()
        {
            var input = Object.FindFirstObjectByType<GestureInput>();
            yield return TapToolButton(1);
            for (int i = 0; i < 8; ++i)
            {
                var kind = (ToolKind)i;
                yield return TapButton(2, kind + " Tool");
                Assert.That(input.Router.SelectedTool, Is.EqualTo(kind));
                Send(3, Phase.Began, center);
                yield return null;
                if (i == 6)
                {
                    Assert.That(GameObject.Find("Contact Marker"), Is.Null);
                    Send(4, Phase.Began, center + Vector2.right * 5);
                    yield return null;
                }
                Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null, kind.ToString());
                if (i != 0) Assert.That(GameObject.Find("Loop Rim"), Is.Null);
                Send(3, Phase.Ended, center);
                if (i == 6) Send(4, Phase.Ended, center);
                yield return null;
                Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            }
        }
    }

#if UNITY_EDITOR
    public sealed class BoundToolRoutingTests : RouteFixture, IToolHandler
    {
        GestureInput input;
        ToolDriver driver;
        readonly List<ToolSpan> spans = new();
        Vector2 point;
        int legacy;

        [SetUp]
        public void Connect()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            router = input.Router;
            Assert.That(Start(Target(Plug, Step(ToolCode.Loop))).Valid, Is.True);
            driver = input.GetComponent<ToolDriver>();
            driver.Bind(input, live, surface, camera, live.Layout.Support);
            foreach (ToolCode code in System.Enum.GetValues(typeof(ToolCode))) driver.SetHandler(code, this);
            spans.Clear();
            legacy = 0;
            router.ToolContact += (_, _, _) => legacy++;
            router.SetMode(GestureMode.Tool);
            point = camera.pixelRect.center;
        }

        [TearDown]
        public void Disconnect()
        {
            if (input) Object.DestroyImmediate(input.gameObject);
        }

        public void Process(in ToolSpan span, ToolFrame output)
        {
            spans.Add(span);
            if (span.Cancel || span.Tool != ToolCode.Loop || span.Previous.Length > 0) return;
            output.Drives = new[] { new Drive(live.Loop.Current.Parts[0].Key, ToolCode.Loop, p: 1) };
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SameStampCancellationWinsInBothOrders(bool cancelFirst)
        {
            int cancels = 0;
            live.Loop.Timeline.Cancelled += _ => cancels++;
            router.Handle(1, Phase.Began, point, .1);
            router.Handle(1, cancelFirst ? Phase.Canceled : Phase.Ended, point, .2);
            router.Handle(1, cancelFirst ? Phase.Ended : Phase.Canceled, point, .2);
            driver.AdvanceTo(2);
            Assert.That((legacy, cancels, spans.Count(s => s.Cancel)), Is.EqualTo((0, 1, 1)));
            Assert.That(spans.Any(s => s.Current.Any(p => p.Phase == Phase.Ended)), Is.False);
            Assert.That(live.Loop.Score, Is.Zero);
        }

        [Test]
        public void CameraChangeOrExplicitZoneBreaksCapture()
        {
            router.Handle(1, Phase.Began, point, .1);
            driver.AdvanceTo(.2);
            camera.orthographicSize *= .5f;
            driver.AdvanceTo(.3);
            router.Handle(1, Phase.Moved, point, .4);
            router.Handle(1, Phase.Ended, point, .5);
            router.Handle(1, Phase.Began, point, .6);
            Assert.That(live.SelectZone("cheek"), Is.True);
            driver.AdvanceTo(2);
            Assert.That(spans.Count(s => s.Cancel), Is.EqualTo(2));
            Assert.That(live.Loop.Score, Is.Zero);
        }

        [Test]
        public void DelayedMovementCannotReopenClosedTime()
        {
            router.Handle(1, Phase.Began, point, .1);
            driver.AdvanceTo(.25);
            router.Handle(1, Phase.Moved, point + Vector2.right, .15);
            driver.AdvanceTo(1);
            Assert.That(spans.Last().Cancel, Is.True);
            Assert.That(spans.Last().To, Is.EqualTo(.25));
            Assert.That(live.Loop.Score, Is.Zero);
        }

        [Test]
        public void ActiveHoldDoesNotRepeatBegan()
        {
            router.Handle(1, Phase.Began, point, .1);
            driver.AdvanceTo(.25);
            driver.AdvanceTo(.5);
            Assert.That(spans.Last().Current[0].Phase, Is.EqualTo(Phase.Stationary));
            Assert.That(spans.Last().Current[0].At, Is.EqualTo(.5));
            Assert.That(spans[0].Current[0].Phase, Is.EqualTo(Phase.Began));
        }

        [Test]
        public void ReleasedAtLimitOrCanceledOnSameButtonBoundary()
        {
            int cancels = 0;
            live.Loop.Timeline.Cancelled += _ => cancels++;
            router.Handle(1, Phase.Began, point, .1);
            router.Handle(1, Phase.Ended, point, .2);
            router.Handle(2, Phase.Began, point, .2, true);
            driver.AdvanceTo(2);
            Assert.That((cancels, live.Loop.Score), Is.EqualTo((1, 0)));
            Assert.That(spans.Last().Cancel, Is.True);
        }

        [Test]
        public void LandingNeedsCurrentRunAndEntireSupportedFootprint()
        {
            router.Handle(1, Phase.Began, point, .1);
            driver.AdvanceTo(2);
            var key = live.Loop.Current.Parts[0].Key;
            Assert.That(live.Loop.Current.Parts[0].Owner, Is.EqualTo(Owner.InFlight));
            var pos = new System.Numerics.Vector3(-.01f, -.01f, 0);
            LandingData Landing(PartKey id, float width) => new(id, 2, 0, new System.Numerics.Vector3(.5f,.25f,.25f),
                pos, -System.Numerics.Vector3.UnitZ, System.Numerics.Vector3.UnitX,
                new[] { pos, pos + System.Numerics.Vector3.UnitX * width, pos + System.Numerics.Vector3.UnitY * width });
            Assert.That(driver.Register(Landing(new PartKey(key.Run - 1, key.Id, 0), .001f)), Is.False);
            Assert.That(driver.Register(Landing(key, .1f)), Is.False);
            Assert.That(driver.Register(Landing(key, .001f)), Is.True);
            Assert.That(driver.Register(Landing(key, .001f)), Is.False);
        }

        [Test]
        public void UnbindFromCommittedGroupNeverReentersFlush()
        {
            live.Loop.GroupCommitted += _ => driver.Unbind();
            router.Handle(1, Phase.Began, point, .1);
            driver.AdvanceTo(2);
            Assert.That(driver.Current, Is.Null);
            Assert.That(live.Loop.Score, Is.EqualTo(1));
        }

        [Test]
        public void MissingEndCannotBlockFreshIdAfterHistoryLoss()
        {
            router.Handle(1, Phase.Began, point, .1);
            driver.AdvanceTo(.2);
            driver.HistoryLost(3);
            router.Handle(1, Phase.Moved, point, 3.1);
            router.Handle(7, Phase.Began, point, 3.2);
            driver.AdvanceTo(3.2);
            Assert.That(spans.Last().Current[0].Id, Is.EqualTo(7));
            Assert.That(spans.Last().From, Is.EqualTo(3.2));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ButtonCancelsPairEvenIfOneFingerEndedFirst(bool buttonFirst)
        {
            router.SelectTool(ToolKind.Fingers);
            router.Handle(1, Phase.Began, point, .1);
            router.Handle(2, Phase.Began, point + Vector2.right, .2);
            if (buttonFirst) router.Handle(3, Phase.Began, point, .3, true);
            router.Handle(1, Phase.Ended, point, .3);
            if (!buttonFirst) router.Handle(3, Phase.Began, point, .3, true);
            driver.AdvanceTo(.4);
            Assert.That(spans.Count(s => s.Cancel), Is.EqualTo(1));
            Assert.That(spans.Last().To, Is.EqualTo(.3));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReusedIdIgnoresEventsFromBeforeFreshBegin(bool cameraMode)
        {
            if (cameraMode) router.SetMode(GestureMode.Camera);
            int turns = 0;
            router.Rotate += _ => turns++;
            router.Handle(1, Phase.Began, point, .1);
            router.Reset();
            router.Handle(1, Phase.Began, point, .3);
            router.Handle(1, Phase.Moved, point + Vector2.right * 100, .15);
            Assert.That(turns, Is.Zero);
            router.Handle(1, Phase.Ended, point, .2);
            router.Handle(1, Phase.Moved, point + Vector2.left * 110, .4);
            driver.AdvanceTo(.4);
            if (cameraMode) Assert.That(turns, Is.EqualTo(1));
            else
            {
                Assert.That(spans.Last().Cancel, Is.False);
                Assert.That(spans.Last().Current[0].Phase, Is.EqualTo(Phase.Moved));
            }
        }

        [Test]
        public void GapNeverSynthesizesAHoldOrResumesOnMoved()
        {
            router.Handle(1, Phase.Began, point, .1);
            driver.AdvanceTo(.2);
            driver.HistoryLost(3);
            router.Handle(1, Phase.Moved, point, 4);
            driver.AdvanceTo(5);
            Assert.That(spans.Last().Cancel, Is.True);
            Assert.That(spans.Last().To, Is.EqualTo(.2));
            Assert.That(live.Loop.Score, Is.Zero);
        }

        [Test]
        public void FrozenCorrectionQueueHoldAndRestoration()
        {
            driver.SetCorrection(new Vector2(1, 3), .5f);
            router.Handle(1, Phase.Began, point, .1);
            router.Handle(1, Phase.Moved, point + Vector2.right * 8, .13);
            router.Handle(1, Phase.Moved, point, .17);
            driver.AdvanceTo(2);
            Assert.That(legacy, Is.Zero);
            Assert.That(spans[1].WorkingPx[0], Is.EqualTo(point + new Vector2(5, 3)));
            Assert.That(spans[2].Current[0].At, Is.EqualTo(.17));
            Assert.That(spans.Last().To, Is.EqualTo(2));
            Assert.That(spans.Last().View.View, Is.EqualTo(camera.worldToCameraMatrix));
            Assert.That(spans.Last().View.Projection, Is.EqualTo(camera.projectionMatrix));
            Assert.That(spans.Last().View.HeadToWorld, Is.EqualTo(surface.transform.localToWorldMatrix));
            Assert.That(live.Loop.Score, Is.EqualTo(1));
            int stops = 0;
            live.Loop.AudioStopped += () => stops++;
            driver.Unbind();
            driver.Unbind();
            Assert.That(stops, Is.EqualTo(1));
            driver.Bind(input, live, surface, camera, live.Layout.Support);
            Assert.That(live.Loop.Current.Score, Is.EqualTo(1));
            int count = spans.Count;
            router.Handle(1, Phase.Moved, point, 3);
            driver.AdvanceTo(4);
            Assert.That(spans.Count, Is.EqualTo(count));
        }

        [Test]
        public void PairRequiresTwoFreshBeginsAndPreservesOrderUntilRelease()
        {
            router.SelectTool(ToolKind.Fingers);
            router.Handle(8, Phase.Began, point, .1);
            driver.AdvanceTo(.2);
            Assert.That(spans, Is.Empty);
            router.Handle(2, Phase.Began, point + Vector2.right, .3);
            router.Handle(8, Phase.Moved, point + Vector2.left, .4);
            router.Handle(2, Phase.Ended, point, .5);
            router.Handle(8, Phase.Moved, point, .6);
            router.Handle(3, Phase.Began, point, .7);
            driver.AdvanceTo(1);
            Assert.That(spans.First().From, Is.EqualTo(.3));
            Assert.That(spans.All(s => s.Tool == ToolCode.Fingers &&
                s.Current[0].Id == 8 && s.Current[1].Id == 2), Is.True);
            Assert.That(spans.Last().To, Is.EqualTo(.5));
            Assert.That(legacy, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CorrectedPointLeavingViewportFinishesOnlyVisibleSegment(bool showHold)
        {
            driver.SetCorrection(Vector2.right * camera.pixelWidth * .25f, 1);
            router.Handle(1, Phase.Began, point, .1);
            if (showHold) driver.AdvanceTo(.30);
            router.Handle(1, Phase.Moved, point + Vector2.right * camera.pixelWidth * .4f, .5);
            router.Handle(1, Phase.Moved, point, .6);
            driver.AdvanceTo(2);
            Assert.That(spans.Last().Cancel, Is.True);
            Assert.That(spans.Last().To, Is.EqualTo(.35).Within(.0001));
            Assert.That(spans.Last().WorkingPx[0].x, Is.EqualTo(camera.pixelRect.xMax).Within(.01));
            Assert.That(live.Loop.Score, Is.Zero);
        }
    }
#endif
}
