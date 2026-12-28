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
                Assert.That(Pose.Points.Length,Is.EqualTo(24));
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
            Assert.That(poses.Count(p => p.Key?.Id==4 && p.CarrierId==7),Is.AtMost(1));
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
    }
}
#endif
