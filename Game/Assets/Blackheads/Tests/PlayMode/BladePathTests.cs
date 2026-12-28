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

        static BladeSection Grip(Vector3 offsetM) =>
            new(.0000972f,.00015f,.00015f,Vector3.right,offsetM);

        [TestCase(.6f,1f)]
        [TestCase(2.1f,.5f)]
        [TestCase(2.2f,0f)]
        public void FlakeCoverageUsesTheShiftedChord(float y, float fraction)
        {
            Open(Site(4,Shape.Flake(.2,.1,.3)));
            // The elevation belongs to the grip, not to the skin support.
            driver.BladeProfile = (_,_,_) => Grip(new Vector3(0,.0006f,-.0005f));
            Pass(-.08f,.08f,duration:.004,y:y);
            var loads = drives.Where(d => d.Input.Action == ActionKind.Load).ToArray();
            Assert.That(loads.Length > 0, Is.EqualTo(fraction > 0));
            foreach (var load in loads)
                Assert.That(load.Input.T, Is.EqualTo(fraction).Within(.001));
            Assert.That(Part(4).Path > .2, Is.EqualTo(fraction > 0));
        }

        [Test]
        public void ShiftedFlakeLoadsOnlyBetweenEntryAndExit()
        {
            Open(Site(4,Shape.Flake(.2,.1,.3)));
            driver.BladeProfile = (_,_,_) => Grip(new Vector3(.0006f,-.00035f,0));
            Pass(-.5f,1.5f,duration:.04);
            // 50 mm/s, center at +0.6 mm and radius 0.0972 mm.
            Assert.That(drives.First().At, Is.EqualTo(.01+(1.1-.0972)/50).Within(1e-6));
            Assert.That(drives.Single(d => d.Input.Action == ActionKind.Release).At,
                Is.EqualTo(.01+(1.1+.0972)/50).Within(1e-6));
            var contact = poses.First(p => p.Blade.HasValue && p.Points.Length > 2).Points[2];
            Assert.That(contact.x*1000+10, Is.EqualTo(.6-.0972).Within(.0001));
            Assert.That(contact.y*1000+10, Is.EqualTo(-.35).Within(.0001));
        }

        [TestCase(-1,.004)]
        [TestCase(1,.0016)]
        public void ShiftedCornerStillRequiresOpeningAndModerateForce(int sign, double duration)
        {
            Open(Site(4,Shape.Flake(.2,.1,.3)));
            driver.BladeProfile = (_,_,_) => Grip(Vector3.left*.0006f);
            Pass(-.6f-sign*.08f,-.6f+sign*.08f,duration:duration);
            Assert.That(Part(4).Path, Is.EqualTo(.2));
            Assert.That(drives, Is.Empty);
        }

        [Test]
        public void InvalidFlakeCenterDoesNotFallBackToTheAnchor()
        {
            Open(Site(4,Shape.Flake(.2,.1,.3)));
            driver.BladeProfile = (_,_,_) => Grip(new Vector3(float.NaN,0,0));
            Pass(-.08f,.08f,duration:.004);
            Assert.That(drives, Is.Empty);
            Assert.That(Part(4).Path, Is.EqualTo(.2));
        }

        [TestCase(1)]
        [TestCase(9)]
        public void FlakeOffsetDoesNotMoveOtherKinds(int kind)
        {
            Open(Site(4,kind == 1 ? Plug : Strand));
            driver.BladeProfile = (_,_,_) => Grip(Vector3.left*.0006f);
            Pass(-.68f,-.52f,duration:.004);
            Assert.That(drives, Is.Empty);
            Pass(-.08f,.08f,.1,.004);
            Assert.That(drives, Is.Not.Empty);
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void TiedCrossingsShareASectionAndSortById(int fps)
        {
            Open(Site(10, Plug, 0, .8f), Site(9, Plug, 0, -.8f));
            Pass(-2,2,fps:fps);
            CollectionAssert.AreEqual(new[] { 9,10 }, Tray);
            Assert.That(drives[0].At, Is.EqualTo(drives[1].At), string.Join(",",
                poses.Where(p => p.Blade.HasValue && p.Blade.Value.Ids.Count > 0)
                    .Select(p => $"{p.Center:F9}/{p.Tangent:F9}")));
            var result = poses.Single(p => p.Blade.HasValue && p.Blade.Value.Ids.Count > 0);
            CollectionAssert.AreEqual(Tray, result.Blade.Value.Ids);
            Assert.That(result.Points.Length, Is.EqualTo(4));
            Assert.That(result.At, Is.EqualTo(Session.Transitions.First().At));
        }

        [Test]
        public void NoGripWithoutRetainedHeightOrClearance()
        {
            Open(Site(4, Deep));
            Raise(.24);
            var saved = Part(4);
            Assert.That(saved.Path, Is.Positive);
            Pass(-2,2,1.1);
            Assert.That(Part(4), Is.EqualTo(saved));
            driver.BladeProfile = (_,_,direction) =>
                new BladeSection(.0004f,.0004f,direction.x < 0 ? 0 : .0002f,default);
            Pass(2,-2,1.2);
            Assert.That(Part(4), Is.EqualTo(saved));
            Pass(-2,2,1.3);
            Assert.That(Tray, Is.EqualTo(new[] { 4 }));
        }

        [Test]
        public void MissingMountDoesNotConsumeTheTarget()
        {
            Open(Site(4, Plug));
            driver.BladeCarrier = key => null;
            Pass(-2,2);
            Assert.That((Session.Score, drives.Count), Is.EqualTo((0,0)));
            driver.BladeCarrier = key => new Mount(key,8,default,System.Numerics.Quaternion.Identity);
            Pass(-2,2,.2);
            Assert.That(Session.Current.Mounts.Single().CarrierId, Is.EqualTo(8));
        }

        [Test]
        public void HeldStillOrCancelledAtEndMakesNoNewCross()
        {
            Open(Site(4, Plug));
            Send(Phase.Began,.01,-2);
            driver.AdvanceTo(.07);
            Assert.That(poses.Last().Blade.Value.Force, Is.Zero);
            Send(Phase.Ended,.09,2);
            router.Handle(2,Phase.Began,Vector2.zero,.09,true);
            driver.AdvanceTo(.1);
            Assert.That(drives, Is.Empty);
            Assert.False(poses.Last().Valid);
        }

        [Test]
        public void SlideStopsOnHoldAndDisable()
        {
            Open(Site(4, Deep));
            Send(Phase.Began,.01,-2);
            Send(Phase.Moved,.09,1);
            driver.AdvanceTo(.09);
            var source = driver.transform.Find("Blade slide").GetComponent<AudioSource>();
            Assert.That(source.volume, Is.Positive);
            driver.AdvanceTo(.1);
            Assert.That(source.volume, Is.Zero);
            Assert.That(poses.Last().Blade.Value.Force, Is.Zero);
            Send(Phase.Moved,.11,2);
            driver.AdvanceTo(.11);
            Assert.That(source.volume, Is.Positive);
            Session.SoundEnabled = false;
            Assert.That(source.volume, Is.Zero);
            Assert.That(Session.Score, Is.Zero);
        }

        [Test]
        public void FreePlugGoesOnlyToTheClothAfterLanding()
        {
            Open(Site(9,Plug,-2), Site(10,Plug,2));
            var key = Part(9).Key;
            Session.Timeline.Push(.01, new Drive(key,Tool.Loop,p:1));
            driver.AdvanceTo(1);
            Assert.That(Part(9).Owner, Is.EqualTo(Owner.InFlight));
            var p = new System.Numerics.Vector3(-.012f,-.010f,0);
            Assert.True(driver.Register(new LandingData(key,1,0,new System.Numerics.Vector3(.55f,.25f,.2f),
                p,-System.Numerics.Vector3.UnitZ,System.Numerics.Vector3.UnitX,new[] { p })));
            Pass(-5,5,1.1);
            Assert.That(Tray, Is.EqualTo(new[] { 10 }));
            Assert.That(Part(9).Owner, Is.EqualTo(Owner.Landed));
            router.SelectTool(ToolKind.Tissue,1.2);
            driver.TissueCarrier = (PartKey k, Vector2 sheet, out Mount m) =>
            {
                m = new Mount(k,7,default,System.Numerics.Quaternion.Identity,0,System.Numerics.Vector3.UnitX);
                return true;
            };
            Send(Phase.Began,1.3,-2);
            driver.AdvanceTo(1.3);
            Assert.That((Session.Score,Session.CollectedCount,Part(9).Owner), Is.EqualTo((2,2,Owner.Tissue)));
        }

        static readonly Shape Strand = Shape.Filament(.001,.0003,.1,.02,.1,.4);

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        [TestCase(-1)]
        public void PhysicalOverlapIsIndependentOfArrivalAndDisplay(int fps)
        {
            Open(Site(4,Strand));
            if (fps < 0)
            {
                Send(Phase.Began,.01,-2);
                driver.AdvanceTo(.08);
                Send(Phase.Ended,.09,2);
                driver.AdvanceTo(.09);
                Assert.That(drives[0].At, Is.GreaterThan(.08));
            }
            else Pass(-2,2,fps:fps);
            // 0.6 mm at 50 mm/s, p=.5 and c=1 over 12 ms.
            Assert.That(Part(4).Path, Is.EqualTo(.012*(.5-.1)/.9/.02).Within(.0001));
            var before = Part(4);
            driver.AdvanceTo(.5);
            Assert.That(Part(4), Is.EqualTo(before));
        }

        [Test]
        public void TangentTouchHasNoDuration()
        {
            Open(Site(4,Strand));
            Pass(-2,2,y:1.8f);
            Assert.That(drives, Is.Empty, string.Join(",",drives.Select(d => d.At)));
            Assert.That(Part(4).Path, Is.Zero);
        }

        [Test]
        public void EndAndReturnKeepsTheNeck()
        {
            Open(Site(4,Shape.Filament(.001,.0003,.1,.004,.004,.4)));
            Pass(-2,2);
            Assert.That(Part(4).Path, Is.EqualTo(1));
            Assert.That(Part(4).Neck, Is.InRange(.32,.34));
            Pass(2,-2,.2);
            Assert.That(Tray, Is.EqualTo(new[] { 4 }));
            Assert.That(poses.All(p => p.Blade is not SpatulaSample sample || sample.Ids.Count == 0), Is.True);
        }

        [Test]
        public void DirectionComesFromTheProfile()
        {
            Open(Site(4,Shape.Flake(.2,.1,.001)));
            driver.BladeProfile = (_,_,_) => new BladeSection(.0005f,0,0,Vector3.left);
            Pass(-2,2);
            Assert.That(Tray, Is.Empty);
            Pass(2,-2,.2);
            Assert.That(Tray, Is.EqualTo(new[] { 4 }));
        }

        [Test]
        public void HistoryGapDropsOnlyUncommittedCrossings()
        {
            Open(Site(9,Plug,-2),Site(10,Plug,2));
            Send(Phase.Began,.01,-6);
            Send(Phase.Ended,.09,6);
            driver.AdvanceTo(.05);
            Assert.That(Tray, Is.EqualTo(new[] { 9 }));
            driver.HistoryLost(.07);
            driver.AdvanceTo(.2);
            Assert.That(Tray, Is.EqualTo(new[] { 9 }));
        }

        [Test]
        public void ChangingViewDiscardsUnseenSectionAndStopsLoad()
        {
            Open(Site(4,Strand));
            Send(Phase.Began,.01,-2);
            Send(Phase.Ended,.09,2);
            driver.AdvanceTo(.05);
            var before = Part(4);
            Assert.That(before.Path, Is.Positive);
            camera.orthographicSize *= 2;
            driver.AdvanceTo(.09);
            driver.AdvanceTo(1);
            Assert.That(Part(4), Is.EqualTo(before));
        }

        // At y=5 mm the blade straddles a tiny exclusion between samples 9 and 10.
        protected override CoveragePlane Exclusion
        {
            get
            {
                const int width = 200, height = 800;
                var bits = new byte[width*height/8];
                const int cell = 322*width + 50;
                bits[cell/8] |= 1 << (cell%8);
                return new CoveragePlane(width,height,bits);
            }
        }

        [Test]
        public void NarrowMaskInsideTheEdgeBreaksTheSweep()
        {
            Open(Site(4,Plug,.1f,5));
            Pass(-2,2,y:5);
            Assert.That(Tray, Is.Empty);
            Assert.That(poses.Take(poses.Count-1).Any(p => !p.Valid), Is.True);
        }

        [TestCase(6.125f,false)]
        [TestCase(5.9f,true)]
        public void GripMustStayConnectedToItsAnchorAcrossTheMask(float y, bool connected)
        {
            // Both the stroke and the anchor are clear. Only the segment between
            // the grip and its anchor crosses cell (50,322) at y = 6.125 mm.
            Open(Site(4,Shape.Flake(.2,.1,.3),.7f,y));
            driver.BladeProfile = (_,_,_) => Grip(Vector3.left*.0012f);
            Pass(-.58f,-.42f,duration:.004,y:y);
            Assert.That(poses.Any(p => p.Valid && p.Speed > 0), Is.True);
            Assert.That(Part(4).Path > .2, Is.EqualTo(connected));
        }

        // Use the accepted F1 geometry without running the view or changing the scene.
        void OnFace(int blockedId, Shape? special = null)
        {
            const string root = "Assets/Blackheads/Face/Variant02/";
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"Character.asset");
            using var serialized = new SerializedObject(profile);
            surface.sharedMesh = (Mesh)serialized.FindProperty("mesh").objectReferenceValue;
            camera.orthographicSize = .06f;
            camera.aspect = .5625f;
            camera.nearClipPlane = .001f;
            camera.transform.localPosition = Vector3.back*.065f;
            Physics.SyncTransforms();
            var source = profile.OpenSupported(surface,router,
                AssetDatabase.LoadAssetAtPath<TextAsset>(root+"Support.bytes").bytes,
                AssetDatabase.LoadAssetAtPath<TextAsset>(root+"Eligibility.bytes").bytes);
            var layout = source.Layout;
            var sites = new List<Placement>();
            var targets = new List<SessionTarget>();
            var gauges = new ScrapeLimits(layout.Support.SupportHash,.0008,.001,.5);
            for (int i = 0; i < layout.Count; i++)
            {
                var t = layout[i];
                Assert.True(source.TryGetPoreZone(t.Id,out var zone));
                var site = new Placement(t.Id,zone,new Anchor(t.Triangle,t.Weights),i,.0005f,
                    layout.Support.SupportHash,t.Id == blockedId ? special ?? Deep : Plug);
                sites.Add(site);
                targets.Add(site.Definition(gauges));
            }
            live = source.WithPlacements(sites.ToArray(),targets.ToArray());
            Assert.That(Session.InitialCount, Is.EqualTo(22));
            driver.Bind(input,live,surface,camera,layout.Support);
            driver.Posed += poses.Add;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Face02FlakeUsesExportedGripAtHalfTravel(bool atCorner)
        {
            OnFace(4,Shape.Flake(.2,.25,.5));
            var catalog = new Face.SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Blackheads/Face/Variant02/SkinShapes.json"),live.MeshVersion,surface.sharedMesh);
            var grip = catalog.Grips(10).Single(g => g.Travel == .5);
            var local = (grip.Left+grip.Right)*.5f;
            Assert.That(local.x*1000, Is.EqualTo(-.626628f).Within(.0001f));
            var tip = Enumerable.Range(0,live.Layout.Count).Select(i => live.Layout[i]).Single(t => t.Id == 4);
            var right = Vector3.Cross(tip.Normal,Vector3.up).normalized;
            var offset = Quaternion.LookRotation(tip.Normal,Vector3.Cross(tip.Normal,right))*local;
            var key = Part(4).Key;
            Session.Timeline.Push(.01,new Drive(key,Tool.Spatula,t:1,c:1,freeCorner:true),
                new Mount(key,0,default,System.Numerics.Quaternion.Identity));
            Session.Timeline.Push(.21,new Drive(key,Tool.Spatula,action:ActionKind.Release));
            driver.AdvanceTo(1);
            Assert.That(Part(4).Path, Is.EqualTo(.6).Within(1e-6));
            poses.Clear();
            driver.BladeProfile = (part,_,_) => part.Kind == 10
                ? new BladeSection(.0000972f,.00015f,.00015f,right,offset) : default;
            // Use the exported X directly for the probe, independently of the
            // profile transform. A mirrored offset must miss the real corner.
            var center = tip.Position + (atCorner ? right*local.x : default);
            float x = center.x*1000+10;
            Pass(x-.08f,x+.08f,2,.004,center.y*1000+10);
            Assert.That(poses.Any(p => p.Valid && p.Blade.HasValue), Is.True);
            Assert.That(poses.Any(p => p.Blade.HasValue && p.Points.Length > 2), Is.EqualTo(atCorner));
            if (atCorner) Assert.That(Part(4).Path, Is.GreaterThan(.600001));
            else Assert.That(Part(4).Path, Is.EqualTo(.6).Within(1e-6));
            TestContext.WriteLine(System.FormattableString.Invariant(
                $"Face02 grip x={local.x*1000:R} mm, atCorner={atCorner}, path={Part(4).Path:R}"));
            Assert.That((Part(4).Key,Part(4).Owner), Is.EqualTo((key,Owner.Target)));
            Assert.That(Session.Current.Mounts, Is.Empty);
        }

        [TestCase(1,false,false)]
        [TestCase(-1,true,false)]
        [TestCase(1,true,true)]
        [TestCase(-1,false,true)]
        public void Face02Pass(int sign, bool reverse, bool mixed)
        {
            int id = sign == 1 ? 9 : 19;
            OnFace(mixed ? id : 0);
            float start = sign*(reverse ? 25 : 13)+10, end = sign*(reverse ? 13 : 25)+10;
            Send(Phase.Began,.01,start,18);
            Send(Phase.Moved,.09,end,18);
            Send(Phase.Ended,.17,start,18);
            driver.AdvanceTo(.17);
            CollectionAssert.AreEqual(mixed ? new[] { id+1 } :
                reverse ? new[] { id+1,id } : new[] { id,id+1 }, Tray,
                $"sections {poses.Count}, breaks {poses.Count(p => !p.Valid)}");
            Assert.That(Session.RemainingCount, Is.EqualTo(mixed ? 21 : 20));
        }

        [Test]
        public void Face02TipRetainsTheHookAfterLoop()
        {
            OnFace(4);
            Raise();
            Pass(8,12,1.1,y:11);
            Assert.That(Tray, Is.EqualTo(new[] { 4 }));
        }

        [TestCase(Tool.Loop)]
        [TestCase(Tool.Fingers)]
        [TestCase(Tool.Strip)]
        [TestCase(Tool.Vacuum)]
        public void HookAfterEachSource(Tool tool)
        {
            Open(Site(4,Deep));
            var key = Part(4).Key;
            bool sheet = tool == Tool.Strip;
            Mount? seat = tool is Tool.Strip or Tool.Vacuum
                ? new Mount(key,1,default,System.Numerics.Quaternion.Identity,sheet ? 0 : -1,
                    sheet ? System.Numerics.Vector3.UnitX : default) : null;
            Session.Timeline.Push(.01,new Drive(key,tool,p:1,t:1,c:1),seat);
            Session.Timeline.Push(.49,new Drive(key,tool,action:ActionKind.Release));
            driver.AdvanceTo(1);
            Assert.That(Part(4).Path, Is.InRange(.3,.4));
            Pass(-2,2,1.1);
            Assert.That(Tray, Is.EqualTo(new[] { 4 }));
        }

        [Test]
        public void LossOfHistoryCannotExtendAnActiveLoad()
        {
            Open(Site(4,Strand));
            Send(Phase.Began,.01,-2);
            Send(Phase.Moved,.09,2);
            driver.AdvanceTo(.05);
            var retained = Part(4);
            Assert.That(retained.Path, Is.Positive);
            driver.HistoryLost(.07);
            driver.AdvanceTo(2);
            Assert.That(Part(4), Is.EqualTo(retained));
        }

        [Test]
        public void FullPressureNeverMovesAFlakeEvenAtTheSpeedBoundary()
        {
            Open(Site(4,Shape.Flake(.2,0,.001)));
            Pass(-2,2,duration:.04);
            Assert.That(Part(4).Path, Is.EqualTo(.2));
        }

        [TestCase(0)]
        [TestCase(60)]
        public void SoftPartPoseCarriesTheActualTransitionTime(int fps)
        {
            Open(Site(4,Shape.Filament(.001,.0003,.1,.001,.001,.4)));
            Pass(-2,2,fps:fps);
            var found = Session.Transitions.Single(t => t.Event == EventKind.Collected);
            var pose = poses.Single(p => p.Key?.Id == 4);
            Assert.That(pose.At, Is.EqualTo(found.At));
            Assert.That(pose.Blade.Value.Ids, Is.Empty);
        }

        [Test]
        public void MotionCanResumeAfterRejectionWithoutCreatingASecondContact()
        {
            Open(Site(9,Deep,-2), Site(10,Plug,2));
            Pass(-5,5);
            Assert.That(Tray, Is.EqualTo(new[] { 10 }));
            var key = Part(9).Key;
            Session.Timeline.Push(.11,new Drive(key,Tool.Loop,p:1));
            Session.Timeline.Push(.59,new Drive(key,Tool.Loop,action:ActionKind.Release));
            driver.AdvanceTo(.6);
            Pass(5,-5,.61);
            Assert.That(Tray, Is.EqualTo(new[] { 10,9 }));
            Assert.That(Session.Current.Mounts.Count, Is.EqualTo(2));
        }

        [Test]
        public void ZeroMotionNeverRemovesACentreUnderTheBlade()
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01,0);
            driver.AdvanceTo(.08);
            Send(Phase.Canceled,.12,0);
            driver.AdvanceTo(.14);
            Assert.That(drives, Is.Empty);
            Assert.That(Session.Score, Is.Zero);
        }

        [Test]
        public void PartialFrameIncludesCollectionBeforeNextSection()
        {
            Open(Site(4,Shape.Filament(.001,.0003,.1,.001,.001,.4)));
            Send(Phase.Began,.01,-2);
            Send(Phase.Ended,.09,2);
            driver.AdvanceTo(.0487);
            var found = Session.Transitions.Single(t => t.Event == EventKind.Collected);
            var pose = poses.Single(p => p.Key?.Id == 4);
            Assert.That(pose.At, Is.EqualTo(found.At));
            Assert.That(pose.Factors[1], Is.Positive);
            driver.AdvanceTo(.09);
            Assert.That(poses.Count(p => p.Key?.Id == 4), Is.EqualTo(1));
        }


        [TestCase(true)]
        [TestCase(false)]
        public void PreviewCannotBeatCancellationOnTheSameK3Stamp(bool split)
        {
            Open(Site(9,Plug,-2), Site(10,Plug,2));
            Send(Phase.Began,.1,-6);
            Send(Phase.Moved,.1+.2,2);
            router.Handle(2,Phase.Began,Vector2.zero,.1+.2,true);
            driver.AdvanceTo(.2);
            if (split) driver.AdvanceTo(.3);
            driver.AdvanceTo(.31);
            CollectionAssert.AreEqual(new[] { 9 }, Tray);
            CollectionAssert.AreEqual(new[] { 9 }, poses.Where(p => p.Valid).SelectMany(p => p.Blade.Value.Ids));
            Assert.That(Session.Transitions.All(t => t.Key.Id == 9), Is.True);
        }

        [Test]
        public void ProfileCanExposeAWiderHookThanItsPlacement()
        {
            Open(Site(4,Deep));
            Raise();
            driver.BladeProfile = (_,_,_) => new BladeSection(.0008f,.0004f,.0004f,default);
            Pass(-2,2,1.1);
            Assert.That(Tray, Is.EqualTo(new[] { 4 }));
            Assert.That(Session.Transitions.First(t => t.Event == EventKind.Collected).At,
                Is.EqualTo(1.124).Within(1e-6));
        }

        [Test]
        public void EntireActivePortionContributesOutsideItsPlacement()
        {
            Open(Site(4,Shape.Filament(.001,.0008,.1,.02,.1,.4)));
            Pass(-2,2);
            Assert.That(Part(4).Path, Is.EqualTo(.032*(.5-.1)/.9/.02).Within(.0001));
        }

        [TestCase(7.1f, true)]
        [TestCase(3, false)]
        public void OnlyTheTurnCrossesTheMask(float y, bool broken)
        {
            // The excluded texel at x = 0..0.2, y = 6.1..6.15 lies in the
            // quarter-turn sector. Neither straight sweep touches it.
            Open(Site(4,Plug,-5));
            Send(Phase.Began,.01,-3,y);
            Send(Phase.Moved,.05,-.9f,y);
            Send(Phase.Moved,.09,-.9f,y+1);
            driver.AdvanceTo(.09);
            Assert.That(poses.Any(p => !p.Valid && p.At <= .05), Is.False);
            Assert.That(poses.Any(p => !p.Valid && p.At > .05), Is.EqualTo(broken));
            Assert.That(poses.Last().Valid, Is.True);
            Assert.That(Tray, Is.Empty);
        }

    }
}
#endif
