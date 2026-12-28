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

namespace Blackheads.Tests
{
    public sealed class VacuumSelectionTests : RouteFixture
    {
        GestureInput input;
        ToolDriver driver;
        readonly List<ToolPose> poses = new();
        readonly List<DriveTrace> loads = new();
        LoopSession Session => live.Loop;
        PartState Part(int id) => Session.Current.Parts.Single(p => p.Key.Id == id);
        int[] Cargo => Session.Transitions.Where(t => t.Event == EventKind.Collected && t.After == Owner.Reservoir)
            .Select(t => t.Key.Id).ToArray();
        ToolPose Pose => poses.Last();
        VacuumInput Nozzle => input.GetComponentInChildren<VacuumInput>();
        AudioSource Motor => Nozzle.GetComponent<AudioSource>();
        static readonly Shape Strand = Shape.Filament(.001,.0003,.1,.2,.6,.4);

        [SetUp]
        public void Input()
        {
            poses.Clear();
            loads.Clear();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            driver = input.GetComponent<ToolDriver>();
            router = input.Router;
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Vacuum);
        }

        [TearDown]
        public void Cleanup() => Object.DestroyImmediate(input.gameObject);

        static Anchor XY(float x, float y) =>
            new(0,new Vector3(.5f-(x+y)/40,.25f+y/40,.25f+x/40));

        Placement Site(int id, Shape shape, float x = 0, float y = 0, float radius = .0005f)
        {
            var a = XY(x,y);
            return new Placement(id,"nose",a,id,radius,version,shape,new Route(id,Step(Tool.Vacuum,at:a)));
        }

        void Open(params Placement[] sites)
        {
            var result = Start(sites);
            Assert.That(result.Valid,Is.True,result.Reason);
            Bind();
        }

        void Bind()
        {
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            driver.Posed += poses.Add;
            Session.Timeline.DriveRecorded += loads.Add;
        }

        void Send(Phase phase, double at, float x = 0, float y = 0)
        {
            var pixel = camera.WorldToScreenPoint(new Vector3(x-10,y-10,0)*.001f);
            router.Handle(1,phase,pixel,at);
        }

        // Real ray/plane gaps. Tilting the interpolated normal halfway between
        // samples gives two opposite pairs beyond the gap at each threshold.
        void Plane(float tilt, string zone = "nose", CoveragePlane? forbidden = null)
        {
            var mesh = surface.sharedMesh;
            var n = new Vector3(tilt*Mathf.Cos(Mathf.PI/24),tilt*Mathf.Sin(Mathf.PI/24),-Mathf.Sqrt(1-tilt*tilt));
            mesh.normals = new[] { n,n,n };
            var geometry = new NoseLayout.Surface(mesh);
            var header = new SurfaceHeader("m","z","c",geometry.Fingerprint(),"42",new[] { zone },new[] { 0 });
            var eligibility = new byte[] { 1,0 };
            var all = new CoveragePlane(2,2,new byte[] { 15 });
            var data = SurfacePackage.Encode(header,eligibility,new[] { -1,-1,-1 },all,all,
                forbidden ?? new CoveragePlane(2,2,new byte[1]));
            Assert.That(SurfacePackage.TryOpen(mesh,header,data,eligibility,out var package).Valid,Is.True);
            var site = new Placement(4,zone,Tip,4,.0005f,package.SupportHash,Plug);
            var bindings = new[] { site.Binding };
            var layout = new NoseLayout(mesh,geometry,bindings,"42",package,
                new[] { site.Definition(limits) },new[] { site.RadiusM });
            var zones = new[] { new CharacterSession.Zone(zone,null,new NoseLayout.Target[0],bindings) };
            live = new CharacterSession(layout,router,zones,"m","z","c");
            Bind();
        }

        [Test]
        public void SealAndWaitForShift()
        {
            var suction = new List<float>();
            foreach (var tilt in new[] { .26f,.225f,0 })
            {
                Plane(tilt);
                Send(Phase.Began,.01);
                driver.AdvanceTo(.01);
                Assert.That(poses,Is.Not.Empty);
                Assert.That(Pose.Valid,Is.True);
                Assert.That(Pose.Points.Length,Is.GreaterThanOrEqualTo(24));
                suction.Add(Nozzle.Current.Suction);
                Assert.That(Nozzle.Current.Seal*24,Is.EqualTo(16+4*(suction.Count-1)).Within(.0001));
                Assert.That(Motor.volume>0,Is.EqualTo(tilt<.26f));
                Send(Phase.Ended,.02);
                driver.AdvanceTo(.02);
                driver.Unbind();
                poses.Clear();
            }
            CollectionAssert.AreEqual(new[] { 0f,.5f,1f },suction);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void EqualDistanceIsStableUntilRealMovement(bool reverse)
        {
            var a = Site(4,Plug,-1);
            var b = Site(5,Plug,1);
            Open(reverse ? new[] { b,a } : new[] { a,b });
            Send(Phase.Began,.01);
            Send(Phase.Moved,.11,.04f);
            driver.AdvanceTo(.11);
            Assert.That(Pose.Key?.Id, Is.EqualTo(4));
            driver.AdvanceTo(4);
            Send(Phase.Moved,4.1,.07f);
            driver.AdvanceTo(6);
            Assert.That(Cargo,Is.EqualTo(new[] { 4 }));
            Assert.That(Part(5).Path,Is.Zero);
            Send(Phase.Moved,6.1,1);
            driver.AdvanceTo(8);
            Assert.That(Cargo,Is.EqualTo(new[] { 4,5 }));
            CollectionAssert.AreEqual(new[] { 0,1 }, Session.Current.Mounts.Select(m => m.Slot));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void StationaryPressureAppliesRadialWeightOnce(int fps)
        {
            Open(Site(4,Plug,1.5f));
            Send(Phase.Began,.01);
            if (fps>0)
                for (double t=.01; t<1.3; t+=1d/fps) driver.AdvanceTo(t);
            driver.AdvanceTo(1.3);
            Assert.That(Cargo,Is.EqualTo(new[] { 4 }));
            Assert.That(loads.First().Input.P,Is.EqualTo(.75).Within(1e-5));
            Assert.That(Session.Transitions.First().At,Is.EqualTo(.01+.73/.75).Within(1e-5));
            Assert.That((Session.Score,Session.CollectedCount,Session.LooseCount),Is.EqualTo((1,1,0)));
            Assert.That(Session.Current.Mounts.Single().Key,Is.EqualTo(Part(4).Key));
        }

        [Test]
        public void EndAndBeginAllowsAnotherTargetAtTheSamePixel()
        {
            Open(Site(4,Plug,-1),Site(5,Plug,1));
            Send(Phase.Began,.01);
            Send(Phase.Ended,2);
            Send(Phase.Began,2.1);
            Send(Phase.Ended,4);
            driver.AdvanceTo(4);
            Assert.That(Cargo,Is.EqualTo(new[] { 4,5 }));
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Motor.volume,Is.Zero);
        }

        [TestCase(.739,0)]
        [TestCase(.740,0)]
        [TestCase(.741,1)]
        public void CancellationWinsAtTheDeadline(double at, int expected)
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01);
            Send(Phase.Canceled,at);
            driver.AdvanceTo(2);
            Assert.That(Session.Score,Is.EqualTo(expected));
            Assert.That(Part(4).Path,Is.GreaterThan(.99));
            Assert.That(Motor.volume,Is.Zero);
        }

        [Test]
        public void CompletionMaySwitchToolsWithoutRestartingMotor()
        {
            Open(Site(4,Plug));
            Session.Completed += _ => router.SelectTool(ToolKind.Loop);
            Send(Phase.Began,.01);
            driver.AdvanceTo(.2);
            Assert.That(Motor.volume,Is.Positive);
            driver.AdvanceTo(1);
            Assert.That(router.SelectedTool,Is.EqualTo(ToolKind.Loop));
            driver.AdvanceTo(1.1);
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Motor.volume,Is.Zero);
            Assert.That(Nozzle.Current.TargetId,Is.Zero);
            Assert.That(Session.Current.Mounts.Single().Key,Is.EqualTo(Part(4).Key));
        }

        [Test]
        public void ContinueNeckFromLoopIgnoresBackground()
        {
            var background = new Placement(9,"nose",XY(2,0),5,.0003f,version);
            Open(Site(4,Strand),background);
            var key = Part(4).Key;
            Session.Timeline.Push(.01,new Drive(key,Tool.Loop,p:1,c:1));
            Session.Timeline.Push(.51,new Drive(key,Tool.Loop,action:ActionKind.Release));
            driver.AdvanceTo(.6);
            var before = Part(4);
            Assert.That(before.Neck,Is.EqualTo(.5).Within(1e-6));
            Send(Phase.Began,.61);
            driver.AdvanceTo(.76);
            Assert.That(Part(4).Neck,Is.EqualTo(.75).Within(1e-5));
            Assert.That(Part(4).RadiusM,Is.EqualTo(before.RadiusM));
            Assert.That(Session.Score,Is.Zero);
            driver.AdvanceTo(1.5);
            Assert.That(Cargo,Is.EqualTo(new[] { 4 }));
            Assert.That(Session.Transitions.First().At,Is.EqualTo(.91).Within(1e-6));
        }

        [Test]
        public void NoVacuumInGlabella()
        {
            Plane(0,"glabella");
            Send(Phase.Began,.01);
            driver.AdvanceTo(3);
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Motor.volume,Is.Zero);
            Assert.That(loads,Is.Empty);
            Assert.That(Session.Score,Is.Zero);
        }

        [TestCase(1.15f,.002f)]
        [TestCase(2.7f,.0005f)]
        public void WholeTargetMustFit(float offset, float radius)
        {
            Open(Site(4,Plug,offset,radius:radius));
            Send(Phase.Began,.01);
            driver.AdvanceTo(6);
            Assert.That(Pose.Valid,Is.True);
            Assert.That(Pose.Key,Is.Null);
            Assert.That(Motor.volume,Is.Positive);
            Assert.That(Session.Score,Is.Zero);
        }

        [Test]
        public void CancelBeforeResistanceDoesNotChargeTheNextTouch()
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01);
            Send(Phase.Ended,.21);
            Send(Phase.Began,.31);
            driver.AdvanceTo(.46);
            Assert.That(Part(4).Preload,Is.EqualTo(.15).Within(1e-6));
            Assert.That(Part(4).Path,Is.Zero);
        }

        [Test]
        public void LeavingApertureStopsButRetainsExposedPlug()
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01);
            Send(Phase.Moved,.4);
            Send(Phase.Moved,.42,4);
            driver.AdvanceTo(.42);
            var saved = Part(4);
            Assert.That(saved.Path,Is.InRange(.33,.37));
            Assert.That(Pose.Valid,Is.True);
            Assert.That(Pose.Key,Is.Null);
            driver.AdvanceTo(5);
            Assert.That(Part(4),Is.EqualTo(saved));
        }

        [Test]
        public void LastPositionWinsOnZeroDurationMove()
        {
            Open(Site(4,Plug),Site(5,Plug,4));
            Send(Phase.Began,.01);
            Send(Phase.Moved,.01,4);
            driver.AdvanceTo(2);
            CollectionAssert.AreEqual(new[] { 5 },Cargo);
            Assert.That(loads.All(d => d.Input.Key.Id == 5),Is.True);
        }

        [Test]
        public void AirOnIncompatibleSurfaceDoesNotBlockEligibleNeighbor()
        {
            var a = XY(0,0);
            var flake = new Placement(5,"nose",a,5,.0004f,version,Shape.Flake(.2,0,.2),
                new Route(5,Step(Tool.Spatula,at:a)));
            Open(flake,Site(4,Plug,1.5f));
            Send(Phase.Began,.01);
            driver.AdvanceTo(2);
            Assert.That(Cargo,Is.EqualTo(new[] { 4 }));
            Assert.That(Part(5).Path,Is.EqualTo(.2));
            Assert.That(Motor.volume,Is.Positive);
            router.SelectTool(ToolKind.Loop);
            Assert.That(Motor.volume,Is.Zero);
        }

        [Test]
        public void ReservoirCanDeclineWithoutDetaching()
        {
            Open(Site(4,Plug));
            Assert.That(Nozzle,Is.Not.Null);
            Nozzle.Carrier = _ => null;
            Send(Phase.Began,.01);
            driver.AdvanceTo(2);
            Assert.That(Part(4).Path,Is.Zero);
            Assert.That(Pose.Valid,Is.True);
            Assert.That(Pose.Key,Is.Null);
            Assert.That(loads,Is.Empty);
            Nozzle.Carrier = key => new Mount(key,7,default,System.Numerics.Quaternion.Identity);
            Send(Phase.Moved,2.1,.2f);
            driver.AdvanceTo(4);
            Assert.That(Part(4).CarrierId,Is.EqualTo(7));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void OnlyTheMeasuredIntervalInsideTheWindowCounts(int fps)
        {
            Open(Site(4,Plug),Site(5,Plug,5));
            Send(Phase.Began,.01);
            Send(Phase.Ended,1.01,5);
            if (fps>0)
                for (double t=.01; t<1; t+=1d/fps) driver.AdvanceTo(t);
            driver.AdvanceTo(2);
            // Integral from 0 to 2.5 mm at 5 mm/s, then a 0.1 mm entry margin for ID 5.
            Assert.That(Part(4).Path,Is.EqualTo((.5*(1-2.5*2.5/27)-.23)/.5).Within(.004));
            Assert.That(Part(5).Path,Is.EqualTo((.48*(1-2.4*2.4/27)-.23)/.5).Within(.004));
            Assert.That(Session.Score,Is.Zero);
        }

        [Test]
        public void TinyForbiddenPatchBetweenRaysBreaksTheDisk()
        {
            var bits = new byte[400*400/8];
            int cell = 113*400+108;
            bits[cell/8] |= (byte)(1 << (cell%8));
            Plane(0,forbidden:new CoveragePlane(400,400,bits));
            Send(Phase.Began,.01);
            driver.AdvanceTo(2);
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Motor.volume,Is.Zero);
            Assert.That(loads,Is.Empty);
        }

        [Test]
        public void NoVacuumThroughANarrowForbiddenStrip()
        {
            var bits = new byte[400*400/8];
            int cell = 100*400+100;
            bits[cell/8] |= (byte)(1 << (cell%8));
            Plane(0,forbidden:new CoveragePlane(400,400,bits));
            Send(Phase.Began,.01,-4);
            Send(Phase.Moved,.41,4);
            driver.AdvanceTo(.41);
            Assert.That(poses.First().Valid,Is.True);
            Assert.That(poses.Any(p => !p.Valid),Is.True);
            Assert.That(Pose.Valid,Is.True);
            Assert.That(loads,Is.Empty);
        }

        [Test]
        public void AudioAndGripEndOnMuteAndCancel()
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01);
            driver.AdvanceTo(.1);
            Assert.That(Motor.volume,Is.Positive);
            Session.SoundEnabled = false;
            Assert.That(Motor.volume,Is.Zero);
            driver.AdvanceTo(.2);
            Assert.That(Motor.volume,Is.Zero);
            Session.SoundEnabled = true;
            driver.AdvanceTo(.3);
            Assert.That(Motor.volume,Is.Positive);
            router.Handle(2,Phase.Began,Vector2.zero,.31,true);
            driver.AdvanceTo(.31);
            Assert.That(Motor.volume,Is.Zero);
            var saved = Part(4);
            driver.AdvanceTo(5);
            Assert.That(Part(4),Is.EqualTo(saved));
        }

        void Face02()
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
            for (int i=0; i<layout.Count; i++)
            {
                var t = layout[i];
                Assert.True(source.TryGetPoreZone(t.Id,out var zone));
                sites.Add(new Placement(t.Id,zone,new Anchor(t.Triangle,t.Weights),i,.0005f,
                    layout.Support.SupportHash,Plug));
            }
            live = source.WithPlacements(sites.ToArray(),sites.Select(s => s.Definition(limits)).ToArray());
            Bind();
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void Face02WingFoldAndCheek(int sign)
        {
            Face02();
            var samples = new List<VacuumSample>();
            void Pick(double at, float x, float y)
            {
                Send(Phase.Began,at,sign*x+10,y+10);
                driver.AdvanceTo(at);
                samples.Add(Nozzle.Current);
                Send(Phase.Ended,at+.000001,sign*x+10,y+10);
                driver.AdvanceTo(at+.000001);
            }
            Pick(.01,14,8);
            Pick(.02,14,4.5f);
            Pick(.03,14.7f,2.2f);
            Pick(.04,22,8);
            string trace = string.Join(", ",samples.Select(p => $"{p.TargetId}@{p.Seal*24}"));
            Assert.That(samples[0].TargetId,Is.EqualTo(sign>0 ? 9 : 19),trace);
            Assert.That(samples[1].Seal,Is.LessThan(samples[0].Seal),trace);
            Assert.That(samples[2].TargetId,Is.Zero,trace);
            Assert.That(samples[2].Suction,Is.Zero,trace);
            Assert.That(samples[3].TargetId,Is.EqualTo(sign>0 ? 10 : 20),trace);
            Assert.That(Session.Score,Is.Zero);
        }


        [Test]
        public void Face02StationaryTipUsesActualWindow()
        {
            Face02();
            Send(Phase.Began,.01,10,11);
            driver.AdvanceTo(4);
            Assert.That(Cargo,Is.EqualTo(new[] { 4 }));
            Assert.That(Session.LooseCount,Is.Zero);
        }

        [Test]
        public void ProfileCarriesRadialWeightAndOneElbowAfterTheRim()
        {
            Open(Site(4,Plug,1.5f));
            var samples = new List<VacuumSample>();
            Nozzle.Sampled += samples.Add;
            Send(Phase.Began,.01);
            driver.AdvanceTo(.01);
            var p = Pose;
            Assert.That(p.Points.Length,Is.GreaterThan(27));
            Assert.That(p.Factors[2],Is.EqualTo(.75f).Within(1e-5f));
            Assert.That(p.Points[24],Is.EqualTo(live.Layout[0].Position));
            Assert.That(Vector3.Dot(p.Normal,p.Points[25]-p.Center),Is.Positive);
            Assert.That(Vector3.Dot(p.Tangent,p.Points[^1]-p.Points[^2]),Is.Positive);
            driver.AdvanceTo(3);
            driver.AdvanceTo(4);
            Assert.That(samples.Count(s => s.CollectedId == 4),Is.EqualTo(1));
            Assert.That(Nozzle.Current.TargetId,Is.Zero);
            Assert.That(Session.Current.Mounts.Single().Key,Is.EqualTo(Part(4).Key));
        }

        [Test]
        public void FullOuterLipCannotCrossAnExcludedTexel()
        {
            // Centre of the forbidden cell is 3.25 mm from the axis.
            var bits = new byte[400*400/8];
            int cell = 100*400+132;
            bits[cell/8] |= (byte)(1 << (cell%8));
            Plane(0,forbidden:new CoveragePlane(400,400,bits));
            Send(Phase.Began,.01);
            driver.AdvanceTo(2);
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Part(4).Path,Is.Zero);
        }

        [Test]
        public void InvalidMountCannotShowAWorkingTarget()
        {
            Open(Site(4,Plug));
            Nozzle.Carrier = key => new Mount(key,-1,default,System.Numerics.Quaternion.Identity);
            Send(Phase.Began,.01);
            driver.AdvanceTo(1);
            Assert.That(Nozzle.Current.TargetId,Is.Zero);
            Assert.That(loads,Is.Empty);
            Assert.That(Cargo,Is.Empty);
        }

        [Test]
        public void ReacquisitionInsideASingleStepUsesOnlyItsSuffix()
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01,2.44f);
            Send(Phase.Moved,.21,2.36f);
            driver.AdvanceTo(.21);
            // 100 ms of motion inside the entry radius, linear radial change.
            Assert.That(Part(4).Preload,Is.EqualTo(.1*(1-2.38*2.38/9)).Within(.00015));
        }

        [Test]
        public void LosingInputHistoryDoesNotChargeAnUnseenHold()
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01);
            driver.AdvanceTo(.4);
            var saved = Part(4);
            driver.HistoryLost(2);
            driver.AdvanceTo(3);
            Assert.That(Part(4),Is.EqualTo(saved));
            Assert.That(Motor.volume,Is.Zero);
        }


        [Test]
        public void SlowDriftCannotSuspendARecordedHold()
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01);
            Send(Phase.Moved,2,.04f);
            driver.AdvanceTo(1);
            Assert.That(Cargo,Is.EqualTo(new[] { 4 }));
            driver.AdvanceTo(2);
            Assert.That(Session.Score,Is.EqualTo(1));
        }

        [Test]
        public void LeavingJitterBandMustNotBackdateTheNextGrip()
        {
            Open(Site(4,Plug,-1),Site(5,Plug,1));
            Send(Phase.Began,.01);
            driver.AdvanceTo(2);
            Send(Phase.Moved,2.1,.09f);
            driver.AdvanceTo(2.1);
            Assert.That(Cargo,Is.EqualTo(new[] { 4 }));
            Assert.That(Part(5).Preload,Is.Zero);
            Send(Phase.Moved,2.2,.11f);
            driver.AdvanceTo(2.2);
            Assert.That(Part(5).Preload,Is.InRange(.043,.048));
        }

        [Test]
        public void ErasedHistoryReleasesAudioImmediatelyOnUnbind()
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01);
            driver.AdvanceTo(.4);
            var nozzle = Nozzle;
            var voice = Motor;
            driver.Unbind();
            Assert.That(voice.volume,Is.Zero);
            Assert.That(nozzle.Current.TargetId,Is.Zero);
            Assert.That(driver.Current,Is.Null);
            Assert.That(Session.CollectedCount,Is.Zero);
        }

        [Test]
        public void EmptyWindowAndCompleteLeakAreDifferent()
        {
            Open(Site(4,Plug,6));
            Send(Phase.Began,.01);
            driver.AdvanceTo(3);
            Assert.That(Nozzle.Current.Suction,Is.EqualTo(1));
            Assert.That(Nozzle.Current.Applied,Is.Zero);
            Assert.That(Motor.volume,Is.Positive);
            Assert.That(Part(4).Path,Is.Zero);
            Assert.That(Pose.Valid,Is.True);
        }

        [Test]
        public void PartialSealAndRadialWeightComposeOnce()
        {
            Plane(.225f);
            Send(Phase.Began,.01,0,1.5f);
            driver.AdvanceTo(.11);
            Assert.That(Nozzle.Current.Suction,Is.EqualTo(.5f));
            Assert.That(Nozzle.Current.Applied,Is.EqualTo(.375).Within(.0005));
            Assert.That(Part(4).Preload,Is.EqualTo(.0375).Within(.00005));
        }

        [Test]
        public void AirOverADifferentToolDoesNotStartANewMotor()
        {
            Open(Site(4,Plug));
            Nozzle.Sampled += s =>
            {
                if (s.CollectedId != 0) router.SelectTool(ToolKind.Tissue);
            };
            Send(Phase.Began,.01);
            driver.AdvanceTo(2);
            driver.AdvanceTo(3);
            Assert.That(Cargo,Is.EqualTo(new[] { 4 }));
            Assert.That(Motor.volume,Is.Zero);
            Assert.That(router.SelectedTool,Is.EqualTo(ToolKind.Tissue));
        }


        [TestCase(.739,4)]
        [TestCase(.5,5)]
        public void HandoffRespectsThePreviousDeadlineInsideOneStep(double from, int accepted)
        {
            Open(Site(4,Plug,-1),Site(5,Plug,1));
            Send(Phase.Began,.01,-1);
            driver.AdvanceTo(from);
            Send(Phase.Moved,from+.0001,1.45f);
            Send(Phase.Moved,from+.0101,1.53f);
            driver.AdvanceTo(from+.0101);
            var handoff = Pose;
            driver.AdvanceTo(3);
            Assert.That(Cargo,Is.EqualTo(new[] { accepted }));
            if (accepted == 4)
            {
                Assert.That(Part(5).Path,Is.Zero);
                Assert.That(handoff.Key?.Id,Is.EqualTo(4));
                Assert.That(handoff.Factors[3],Is.EqualTo(1));
                Assert.That(loads.Any(d => d.Input.Key.Id==5),Is.False);
            }
            else Assert.That(handoff.Key?.Id,Is.EqualTo(5));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ButtonOnEndedRetainsTheMeasuredPrefix(bool buttonFirst)
        {
            Open(Site(4,Plug));
            Send(Phase.Began,.01);
            if (buttonFirst) router.Handle(2,Phase.Began,Vector2.zero,1.01,true);
            Send(Phase.Ended,1.01,5);
            if (!buttonFirst) router.Handle(2,Phase.Began,Vector2.zero,1.01,true);
            driver.AdvanceTo(2);
            Assert.That(Cargo,Is.Empty);
            Assert.That(Part(4).Path,Is.EqualTo((.5*(1-2.5*2.5/27)-.23)/.5).Within(.004));
            Assert.That(Motor.volume,Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReusedFingerWithMergedBeganCanSelectTheNeighbor(bool pause)
        {
            Open(Site(4,Plug,-1),Site(5,Plug,1));
            Send(Phase.Began,.01);
            driver.AdvanceTo(2);
            if (pause) driver.HistoryLost(2.1);
            else Send(Phase.Ended,2.1);
            Send(Phase.Began,2.2);
            Send(Phase.Moved,2.2,.01f);
            driver.AdvanceTo(4);
            CollectionAssert.AreEqual(new[] { 4,5 },Cargo);
        }

    }
}
#endif
