#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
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
    public sealed class BladePathTests : RouteFixture
    {
        GestureInput input;
        ToolDriver driver;
        readonly List<ToolPose> poses = new();
        readonly List<DriveTrace> drives = new();
        static readonly Shape Deep = new(.0014, .5, false, .0008);
        LoopSession Session => live.Loop;
        int[] Tray => Session.Transitions.Where(e => e.Event == EventKind.Collected && e.After == Owner.Tray)
            .Select(e => e.Key.Id).ToArray();
        PartState Part(int id) => Session.Current.Parts.Single(p => p.Key.Id == id);

        [SetUp]
        public void Input()
        {
            poses.Clear();
            drives.Clear();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            driver = input.GetComponent<ToolDriver>();
            router = input.Router;
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Spatula);
        }

        [TearDown]
        public void Cleanup() => Object.DestroyImmediate(input.gameObject);

        // K7 plane, local mm relative to the test centre. R5 spans 12 mm in 80 ms.
        static Anchor XY(float x, float y) =>
            new(0, new Vector3(.5f - (x+y)/40, .25f + y/40, .25f + x/40));

        Placement Site(int id, Shape shape, float x = 0, float y = 0)
        {
            var a = XY(x,y);
            var tool = shape.Kind == 1 ? Tool.Vacuum : Tool.Spatula;
            return new Placement(id, "nose", a, id, .0005f, version, shape, new Route(id, Step(tool, at:a)));
        }

        void Open(params Placement[] sites)
        {
            var result = Start(sites);
            Assert.That(result.Valid, Is.True, result.Reason);
            driver.Bind(input, live, surface, camera, live.Layout.Support);
            driver.Posed += poses.Add;
            Session.Timeline.DriveRecorded += drives.Add;
        }

        void Send(Phase phase, double at, float x, float y = 0)
        {
            var px = camera.WorldToScreenPoint(new Vector3(x-10,y-10,0) * .001f);
            router.Handle(1, phase, px, at);
        }

        void Pass(float from, float to, double at = .01, double duration = .08, float y = 0, int fps = 0)
        {
            Send(Phase.Began, at, from, y);
            Send(Phase.Ended, at + duration, to, y);
            if (fps > 0)
                for (double t = at + 1d/fps; t < at+duration; t += 1d/fps) driver.AdvanceTo(t);
            driver.AdvanceTo(at + duration);
        }

        [TestCase(1, false, 0)]
        [TestCase(-1, false, 30)]
        [TestCase(1, true, 60)]
        [TestCase(-1, true, 0)]
        public void R5(int sign, bool reverse, int fps)
        {
            int id = sign == 1 ? 9 : 19;
            Open(Site(id+1, Plug, 2*sign), Site(id, Plug, -2*sign), Site(id-1, Plug, 0, -2));
            float end = sign * (reverse ? -6 : 6);
            Pass(-end, end, fps:fps);
            CollectionAssert.AreEqual(reverse ? new[] { id+1, id } : new[] { id, id+1 }, Tray);
            Assert.That(Session.Transitions.First().At, Is.EqualTo(.01+.08/3).Within(1e-6));
            Assert.That(Session.Current.Mounts.Select(m => m.Slot), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(poses.Last().Valid, Is.False);
            Assert.That(poses.Count(p => p.Valid && p.Speed > 0), Is.GreaterThanOrEqualTo(120));
            Assert.That(poses.Where(p => p.Valid).All(p => p.Points.Length >= 2 &&
                Mathf.Abs(Vector3.Distance(p.Points[0],p.Points[1])-.003f)<1e-6f), Is.True);
            Pass(end, -end, .11);
            Assert.That((Session.Score, Session.CollectedCount, Session.LooseCount), Is.EqualTo((2,2,0)));
        }

        [TestCase(1, false, 0)]
        [TestCase(1, true, 1)]
        [TestCase(-1, true, 2)]
        [TestCase(-1, false, 1)]
        [TestCase(1, true, 2)]
        [TestCase(-1, false, 0)]
        public void MixedBladePass(int sign, bool reverse, int variant)
        {
            var first = variant == 0 ? Deep : variant == 1 ?
                new Shape(.001, .6, false, .0008) : new Shape(.001, .5, false, .001);
            int id = sign == 1 ? 9 : 19;
            Open(Site(id, first, -2*sign), Site(id+1, Plug, 2*sign));
            var log = input.Capture = new EpisodeLog(Session, "R5a", "K7", "test");
            try
            {
                float end = sign * (reverse ? -6 : 6);
                Pass(-end, end, fps:reverse ? 30 : 60);
                CollectionAssert.AreEqual(new[] { id+1 }, Tray);
                Assert.That((Part(id).Owner, Part(id).Path, Session.Score), Is.EqualTo((Owner.Target, 0d, 1)));
                Assert.That(drives.Count, Is.EqualTo(1));
                log.Dispose();
                var lines = File.ReadAllLines(log.FilePath);
                Assert.That(lines.Count(line => line.Contains("\"type\":\"blade\"")), Is.EqualTo(2));
                Assert.That(lines.Any(line => line.Contains("\"reason\":\"rest\"")), Is.True);
                Pass(end, -end, .11, .03);
                Assert.That(Session.CollectedCount, Is.EqualTo(1));
            }
            finally
            {
                input.Capture = null;
                log.Dispose();
                File.Delete(log.FilePath);
            }
        }

        [TestCase(1, false)]
        [TestCase(-1, true)]
        public void SecondCrossingCancelled(int sign, bool buttonFirst)
        {
            int id = sign == 1 ? 9 : 19;
            Open(Site(id+1, Plug, 2*sign), Site(id, Plug, -2*sign));
            Send(Phase.Began, .01, -6*sign);
            if (buttonFirst) router.Handle(2, Phase.Began, Vector2.zero, .09, true);
            Send(Phase.Moved, .09, 2*sign);
            if (!buttonFirst) router.Handle(2, Phase.Began, Vector2.zero, .09, true);
            driver.AdvanceTo(.1);
            CollectionAssert.AreEqual(new[] { id }, Tray);
            Assert.That(Session.Transitions.First().At, Is.EqualTo(.05).Within(1e-6));
        }

        [TestCase(1.35f, 1)]
        [TestCase(1.55f, 0)]
        public void StraightEdgeHasNoRoundCaps(float y, int count)
        {
            Open(Site(4, Plug));
            Pass(-2, 2, y:y);
            Assert.That(Session.Score, Is.EqualTo(count));
            Assert.That(poses.Any(p => p.Valid && p.Speed > 0), Is.True);
        }

        [Test]
        public void OrderInsideOneStepIsIndependentOfPlacementOrder()
        {
            Open(Site(9, Plug, .02f, .8f), Site(10, Plug, -.02f, -.8f));
            Pass(-.04f, .04f);
            CollectionAssert.AreEqual(new[] { 10, 9 }, Tray);
            Assert.That(drives[0].At, Is.LessThan(drives[1].At));
        }

        void Raise(double time = .48, Tool tool = Tool.Loop)
        {
            var key = Part(4).Key;
            Session.Timeline.Push(.01, new Drive(key, tool, p:1));
            Session.Timeline.Push(.01+time, new Drive(key, tool, action:ActionKind.Release));
            driver.AdvanceTo(1);
        }

        [TestCase(-.5f, 0)]
        [TestCase(-.4f, 0)]
        [TestCase(-.3f, 1)]
        public void HookCancelBeforeAtAfter(float stop, int count)
        {
            Open(Site(4, Deep));
            Raise();
            var before = Part(4);
            Assert.That(before.Path, Is.GreaterThan(0));
            Send(Phase.Began, 1.1, -2);
            Send(Phase.Moved, 1.12, stop);
            Send(Phase.Canceled, 1.12, stop);
            driver.AdvanceTo(1.2);
            Assert.That((Session.Score,Session.CollectedCount), Is.EqualTo((count,count)));
            if (count == 0) Assert.That(Part(4), Is.EqualTo(before));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RetainedEdgeOrBothConditionsTransferOnce(bool direct)
        {
            Open(Site(4, direct ? Plug : Deep));
            Raise();
            Pass(-2, 2, 1.1, y:2);
            Assert.That(Tray, Is.Empty);
            Pass(-2, 2, 1.3);
            CollectionAssert.AreEqual(new[] { 4 }, Tray);
            Assert.That(drives.Count(d => d.Input.Action == ActionKind.Cross && d.Input.EdgeReachable), Is.EqualTo(1));
        }

        [Test]
        public void CompleteMeasuredPathSurvivesLateArrival()
        {
            Open(Site(9, Plug, -2), Site(10, Plug, 2));
            Send(Phase.Began, .01, -6);
            driver.AdvanceTo(.08);
            Send(Phase.Ended, .09, 6);
            driver.AdvanceTo(.09);
            CollectionAssert.AreEqual(new[] { 9, 10 }, Tray);
            Assert.That(drives[0].At, Is.GreaterThan(.08));
            Assert.That(drives[1].At, Is.GreaterThan(drives[0].At));
            Assert.That(poses.Where(p => p.Speed > 0).All(p => Mathf.Abs(p.Speed - .15f)<.001f), Is.True);
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void ActivePortionAndFlakeBesideBackground(int fps)
        {
            Open(Site(4, Shape.Filament(.001, .0003, .1, .001, .001, .4), -2),
                Site(5, Shape.Flake(.2, .1, .001), 2), new Placement(9,"nose",XY(0,0),6,.0005f,version));
            Pass(-4, 4, duration:.16, fps:fps);
            CollectionAssert.AreEqual(new[] { 4, 5 }, Tray);
            Assert.That(drives.Any(d => d.Input.Action == ActionKind.Cross), Is.False);
            Assert.That(Session.LooseCount, Is.Zero);
        }

        [TestCase(-1, .08, false)]
        [TestCase(1, .02, false)]
        [TestCase(1, .08, true)]
        public void FlakeNeedsDirectionAndModerateSpeed(int sign, double seconds, bool advances)
        {
            Open(Site(4, Shape.Flake(.2, .1, .3)));
            Pass(-2*sign, 2*sign, duration:seconds);
            double f = Part(4).Path;
            Assert.That(f > .2, Is.EqualTo(advances));
            driver.AdvanceTo(.5);
            Assert.That(Part(4).Path, Is.EqualTo(f));
        }
    }
}
#endif
