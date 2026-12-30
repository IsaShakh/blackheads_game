#if UNITY_EDITOR
using System.Linq;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Tool = Blackheads.Session.ToolCode;
using Phase = UnityEngine.InputSystem.TouchPhase;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Tests
{
    public sealed class TweezersTests : RouteFixture
    {
        GestureInput input;
        ToolDriver driver;
        LoopSession Session => live.Loop;
        PartState Part(int id = 4, int group = 0) =>
            Session.Current.Parts.Single(p => p.Key.Id == id && p.Key.Part == group);
        ToolPose Pose => driver.LastPose.Value;

        [SetUp]
        public void SetUpInput()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            driver = input.GetComponent<ToolDriver>();
            router = input.Router;
            router.SetMode(GestureMode.Tool);
        }

        [TearDown]
        public void RemoveInput() => Object.DestroyImmediate(input.gameObject);

        void Open(params Placement[] sites)
        {
            var check = Start(sites.Length == 0 ? new[] { Target(Plug, Step(Tool.Loop)) } : sites);
            Assert.That(check.Valid, Is.True, check.Reason);
            driver.Bind(input, live, surface, camera, live.Layout.Support);
            driver.SetCorrection(Vector2.zero, 1);
            driver.TissueCarrier = (PartKey key, Vector2 sheet, out Mount mount) =>
            {
                mount = new Mount(key, 17, new V3(sheet.x, sheet.y, 0), System.Numerics.Quaternion.Identity, 9, V3.UnitX);
                return true;
            };
        }

        Vector2 At(float x = 0, float y = 0) =>
            camera.WorldToScreenPoint(new Vector3(x - 10, y - 10, 0) * .001f);

        void Touch(Phase phase, double time, float x = 0, float y = 0)
        {
            router.Handle(1, phase, At(x,y), time);
            driver.AdvanceTo(time);
        }

        void Half()
        {
            Open();
            Touch(Phase.Began, 0);
            Touch(Phase.Ended, .680);
            Assert.That(Part().Path, Is.EqualTo(.5).Within(1e-6));
            Assert.That(Part().Volume, Is.EqualTo(.425).Within(1e-6));
            Assert.That((Part().Owner, Session.Score, Session.LooseCount), Is.EqualTo((Owner.Target, 0, 0)));
            router.SelectTool(ToolKind.Tweezers);
        }

        // Two samples at one stamp give the reference unit command at closure.
        // Ordinary finite-speed swipes are tested separately.
        void UnitPull(float x = 0, float lift = 1.5f)
        {
            Touch(Phase.Began, .8, x);
            router.Handle(1, Phase.Moved, At(x), 1);
            Touch(Phase.Moved, 1, x, lift);
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void OneVisibleSection(int fps)
        {
            Half();
            var key = Part().Key;
            UnitPull();
            Assert.That(Pose.Tool, Is.EqualTo(Tool.Tweezers));
            Assert.That(Pose.Key, Is.EqualTo(key));
            Assert.That(Pose.Valid, Is.True);
            Assert.That(Pose.Points.Length, Is.EqualTo(4));
            Assert.That(Pose.Factors.Length, Is.EqualTo(4));
            Assert.That(Pose.Factors[0], Is.EqualTo(1));
            Assert.That(Pose.Factors[1], Is.EqualTo(1));
            Assert.That(Pose.Factors[2], Is.EqualTo(1).Within(1e-5));
            Assert.That(Vector3.Distance(Pose.Points[0],Pose.Points[1]), Is.EqualTo(Pose.Factors[3]).Within(1e-8));
            for (int i = 1; i < fps / 10; ++i) driver.AdvanceTo(1 + (double)i / fps);
            driver.AdvanceTo(1.1);
            Assert.That(Part().Path, Is.EqualTo(.7).Within(1e-6));
            Assert.That(Part().Volume, Is.EqualTo(.637).Within(1e-6));
            driver.AdvanceTo(1.25);
            Assert.That((Part().Owner,Session.Score,Session.CollectedCount), Is.EqualTo((Owner.Jaws,1,0)));
            var seat = Pose.Points[3];
            Touch(Phase.Ended, 1.3, 0, 1.5f);
            Assert.That(Part().Owner, Is.EqualTo(Owner.InFlight));
            var landing = Session.ScheduledLandings.Single();
            Assert.That(landing.At, Is.GreaterThan(1.3));
            Assert.That(landing.Key, Is.EqualTo(key));
            Assert.That((new Vector3(landing.PointM.X,landing.PointM.Y,landing.PointM.Z)-seat).magnitude, Is.LessThan(1e-7));
            router.SelectTool(ToolKind.Tissue);
            var pixel = camera.WorldToScreenPoint(seat);
            router.Handle(1, Phase.Began, pixel, 1.31);
            router.Handle(1, Phase.Ended, pixel, 1.32);
            driver.AdvanceTo(1.32);
            Assert.That(Session.CollectedCount, Is.Zero);
            driver.AdvanceTo(landing.At);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Landed));
            foreach (double dt in new[]{.1,.4})
            {
                router.Handle(1, Phase.Began, pixel, landing.At+dt);
                router.Handle(1, Phase.Ended, pixel, landing.At+dt+.01);
                driver.AdvanceTo(landing.At+dt+.01);
            }
            Assert.That((Part().Owner,Session.Score,Session.CollectedCount), Is.EqualTo((Owner.Tissue,1,1)));
            Assert.That(Session.Transitions.All(t => t.Key.Equals(key)), Is.True);
            CollectionAssert.AreEqual(new[]{EventKind.Detached,EventKind.Completed,EventKind.FlightStarted,
                EventKind.Landed,EventKind.Collected}, Session.Transitions.Select(t=>t.Event));
        }

        [TestCase(1.249, 0)]
        [TestCase(1.250, 0)]
        [TestCase(1.251, 1)]
        public void CancellationWinsOnlyOnOrBeforeDeadline(double at, int expected)
        {
            Half();
            UnitPull();
            Touch(Phase.Canceled, at, 0, 1.5f);
            Assert.That(Session.Score, Is.EqualTo(expected));
            Assert.That(Part().LimitPending, Is.EqualTo(at == 1.25));
            Assert.That(Part().Path, Is.EqualTo(System.Math.Min(1,.5+2*(at-1))).Within(1e-6));
            driver.AdvanceTo(2);
            Assert.That(Part().Owner, Is.EqualTo(expected == 0 ? Owner.Target : Owner.Landed));
        }

        [Test]
        public void FlatEndCannotStartItself()
        {
            Open();
            router.SelectTool(ToolKind.Tweezers);
            UnitPull();
            driver.AdvanceTo(2);
            Assert.That(driver.LastPose?.Tool, Is.EqualTo(Tool.Tweezers));
            Assert.That(Pose.Key, Is.Null);
            Assert.That(Part().Path, Is.Zero);
        }

        Placement Neighbor(int id, float x)
        {
            var a = new Anchor(0, new Vector3(.5f-x/40,.25f,.25f+x/40));
            return new Placement(id,"nose",a,id,.0004f,version,Plug,new Route(id,Step(Tool.Loop,at:a)));
        }

        void Neighbors(bool reverse)
        {
            var a = Neighbor(4,-.501f);
            var b = Neighbor(7,.501f);
            Open(reverse ? new[]{b,a} : new[]{a,b});
            foreach (var part in Session.Current.Parts)
            {
                Session.Timeline.Push(0,new Drive(part.Key,Tool.Loop,1));
                Session.Timeline.Push(.48,new Drive(part.Key,Tool.Loop,action:ActionKind.Release));
            }
            driver.AdvanceTo(.5);
            router.SelectTool(ToolKind.Tweezers);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TightPairKeepsIdUntilSlipAndRequiresNewBegin(bool reverse)
        {
            Neighbors(reverse);
            Touch(Phase.Began,.8);
            Touch(Phase.Moved,.91,.05f);
            driver.AdvanceTo(1.01);
            Assert.That(Pose.Key?.Id, Is.EqualTo(4));
            Touch(Phase.Moved,1.015,.501f);
            driver.AdvanceTo(1.5);
            Assert.That(Pose.Key, Is.Null);
            Assert.That(Session.Score, Is.Zero);
            Touch(Phase.Ended,1.51,.501f);
            Touch(Phase.Began,1.6,.501f);
            driver.AdvanceTo(1.82);
            Assert.That(Pose.Key?.Id, Is.EqualTo(7));
            Assert.That(Part().Path, Is.EqualTo(.5).Within(1e-6));
        }

        [Test]
        public void SwitchAfterDetachmentReleasesOnlyOnce()
        {
            Half();
            UnitPull();
            driver.AdvanceTo(1.26);
            router.SelectTool(ToolKind.Tissue);
            driver.AdvanceTo(2);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Landed));
            Assert.That(Session.Transitions.Count(t=>t.Event==EventKind.Landed), Is.EqualTo(1));
            Assert.That(Session.Score, Is.EqualTo(1));
        }

        [TestCase(2)]
        [TestCase(3)]
        [TestCase(6)]
        public void RetainedSideContinuesWithItsOwnThreshold(int kind)
        {
            var fingers = Shape.Funnel(.002, .1, .3, .1, .4, .4, .5, .001);
            var shape = kind == 2 ? Closed : kind == 3 ? Macro : fingers;
            var tool = kind == 2 ? Tool.Loop : Tool.Fingers;
            Open(kind == 6 ? Target(shape,Step(tool)) : Target(shape,Step(Tool.VidalNeedle),Step(tool)));
            var key = Part().Key;
            if (kind != 6) Session.Timeline.Push(0,new Drive(key,Tool.VidalNeedle,action:ActionKind.Confirm));
            Session.Timeline.Push(.01,new Drive(key,tool,1));
            Session.Timeline.Push(kind == 2 ? .46 : .51,new Drive(key,tool,action:ActionKind.Release));
            driver.AdvanceTo(.6);
            Assert.That(Part().Path, Is.EqualTo(.5).Within(1e-6));
            router.SelectTool(ToolKind.Tweezers);
            UnitPull(lift:2);
            driver.AdvanceTo(1.05);
            if (kind == 2) Assert.That(Part().Path, Is.GreaterThan(.5));
            else Assert.That(Part().Preload, Is.Positive);
            driver.AdvanceTo(2.2);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Jaws));
        }

        [Test]
        public void HairNeedsMotionAndRetainsFirstReleasedEnd()
        {
            Open(Target(Shape.Hair(.005, .002, .001, .2, .2),Step(Tool.Tweezers)));
            router.SelectTool(ToolKind.Tweezers);
            Touch(Phase.Began,.8);
            driver.AdvanceTo(1);
            Touch(Phase.Moved,1.3,0,1.9f);
            Assert.That(Part().EndBM, Is.EqualTo(.001).Within(1e-7));
            double a = Part().EndAM;
            Assert.That(a, Is.LessThan(.002));
            driver.AdvanceTo(1.6);
            Assert.That(Part().EndAM, Is.EqualTo(a));
            Touch(Phase.Ended,1.61,0,1.9f);
            Assert.That(Session.Score, Is.Zero);
            Touch(Phase.Began,1.7);
            driver.AdvanceTo(1.9);
            Touch(Phase.Moved,2.4,0,3.2f);
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Jaws,1)));
        }

        [Test]
        public void OnlyOneVisibleGroupPerGrip()
        {
            Open(Target(Pair,Step(Tool.Strip),Step(Tool.Tweezers,part:1)));
            router.SelectTool(ToolKind.Tweezers);
            UnitPull(-.18f,2);
            driver.AdvanceTo(1.5);
            Assert.That((Part().Owner,Part(group:1).Path,Session.Score), Is.EqualTo((Owner.Jaws,0d,0)));
            Touch(Phase.Ended,1.51,-.18f,2);
            Touch(Phase.Began,1.9,.18f);
            driver.AdvanceTo(2.1);
            Touch(Phase.Moved,2.2,.18f,2);
            driver.AdvanceTo(2.9);
            Assert.That((Part().Owner,Part(group:1).Owner,Session.Score), Is.EqualTo((Owner.Landed,Owner.Jaws,1)));
        }

        [Test]
        public void FreeCornerContinuesFromExistingFold()
        {
            Open(Target(Shape.Flake(.2,.1,.8), Step(Tool.Spatula)));
            Session.Timeline.Push(0,new Drive(Part().Key,Tool.Spatula,t:1,c:1,freeCorner:true),
                new Mount(Part().Key,0,default,System.Numerics.Quaternion.Identity));
            Session.Timeline.Push(.32,new Drive(Part().Key,Tool.Spatula,action:ActionKind.Release));
            driver.AdvanceTo(.4);
            Assert.That(Part().Path, Is.EqualTo(.6).Within(1e-6));
            router.SelectTool(ToolKind.Tweezers);
            UnitPull(-.55f);
            driver.AdvanceTo(1.6);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Jaws));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PauseAndFocusLossDoNotResumeGrip(bool beforeDetach)
        {
            Half();
            UnitPull();
            double at = beforeDetach ? 1.1 : 1.26;
            driver.AdvanceTo(at);
            input.SendMessage(beforeDetach ? "OnApplicationFocus" : "OnApplicationPause",!beforeDetach);
            Assert.That(Part().Owner, Is.EqualTo(beforeDetach ? Owner.Target : Owner.InFlight));
            input.SendMessage(beforeDetach ? "OnApplicationFocus" : "OnApplicationPause",beforeDetach);
            Touch(Phase.Moved,1.4,0,2);
            driver.AdvanceTo(2);
            Assert.That(Part().Owner, Is.EqualTo(beforeDetach ? Owner.Target : Owner.Landed));
            if (beforeDetach) Assert.That(Part().Path, Is.EqualTo(.7).Within(1e-6));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void RecordedPullWithRealMovementSurvivesDroppedFrame(int fps)
        {
            Half();
            router.Handle(1,Phase.Began,At(),.8);
            router.Handle(1,Phase.Moved,At(),1);
            router.Handle(1,Phase.Moved,At(0,1.5f),1.2);
            router.Handle(1,Phase.Ended,At(0,1.5f),1.7);
            for (int i=1;i<fps;i++)
                if (i!=fps/2) driver.AdvanceTo(.8+(double)i/fps);
            driver.AdvanceTo(2);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Landed));
            var detach = Session.Transitions.Single(t=>t.Event==EventKind.Detached);
            Assert.That(detach.At, Is.InRange(1.25,1.5));
            Assert.That(Session.Transitions.Single(t=>t.Event==EventKind.FlightStarted).At, Is.EqualTo(1.7));
        }

        [Test]
        public void TooWideToClose()
        {
            Open(Target(Shape.Funnel(.002,.1,.3,.1,.4,.4,.5,.003),Step(Tool.Fingers)));
            Session.Timeline.Push(.01,new Drive(Part().Key,Tool.Fingers,1));
            Session.Timeline.Push(.56,new Drive(Part().Key,Tool.Fingers,action:ActionKind.Release));
            driver.AdvanceTo(.6);
            double retained = Part().Path;
            router.SelectTool(ToolKind.Tweezers);
            UnitPull(lift:2);
            driver.AdvanceTo(1.7);
            Assert.That(driver.LastPose?.Tool, Is.EqualTo(Tool.Tweezers));
            Assert.That(Pose.Key, Is.Null);
            Assert.That(Part().Path, Is.EqualTo(retained));
        }

        [Test]
        public void GentleStretchStopsOnItsOwnAndCanBeRegripped()
        {
            Half();
            UnitPull(lift:.2f);
            driver.AdvanceTo(2.5);
            double partial = Part().Path;
            Assert.That(partial, Is.InRange(.51,.89));
            Touch(Phase.Ended,2.6,0,.2f);
            Assert.That(Part().Path, Is.EqualTo(partial).Within(.0001));
            Touch(Phase.Began,2.7);
            driver.AdvanceTo(2.9);
            Touch(Phase.Moved,3,0,1.5f);
            driver.AdvanceTo(3.5);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Jaws));
        }

        [Test]
        public void CarryFollowsOnlyTheCheckedPath()
        {
            Half();
            UnitPull();
            driver.AdvanceTo(1.26);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Jaws));
            var seat = Pose.Points[3];
            Touch(Phase.Moved,1.4,.4f,1.5f);
            var moved = Pose.Points[3];
            Assert.That((moved-seat).magnitude, Is.EqualTo(.0004f).Within(.00001f));
            Assert.That(Session.CollectedCount, Is.Zero);
            Touch(Phase.Canceled,1.41,.4f,1.5f);
            driver.AdvanceTo(2);
            var landing = Session.Current.Landings.Single();
            Assert.That(landing.PointM.X, Is.EqualTo(moved.x).Within(1e-7));
            Assert.That(landing.PointM.Y, Is.EqualTo(moved.y).Within(1e-7));
        }

        [Test]
        public void EndedExactlyAtDetachmentAlsoOpens()
        {
            Half();
            UnitPull();
            Touch(Phase.Ended,1.25,0,1.5f);
            Assert.That((Part().Owner, Session.Score), Is.EqualTo((Owner.InFlight,1)));
            Assert.That(Session.ScheduledLandings.Count(), Is.EqualTo(1));
        }

        [Test]
        public void SwitchingFromCompletionListenerDoesNotOrphanCargo()
        {
            Half();
            Session.GroupCommitted += snapshot =>
            {
                if (snapshot.Score == 1) router.SelectTool(ToolKind.Tissue);
            };
            UnitPull();
            driver.AdvanceTo(1.4);
            driver.AdvanceTo(2);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Landed));
            Assert.That(Session.Transitions.Count(t=>t.Event==EventKind.Completed), Is.EqualTo(1));
        }

        // At +5 mm one masked cell cuts only the right pad's sweep. At -5 mm
        // the grip fits inside a small island but no entire landing can fit.
        protected override CoveragePlane Exclusion
        {
            get
            {
                const int n = 400;
                var bits = new byte[n*n/8];
                void Block(int x,int y) => bits[(y*n+x)/8] |= (byte)(1 << (x%8));
                Block(154,100);
                for (int i=-8;i<=8;i++)
                {
                    Block(50+i,92);
                    Block(50+i,108);
                    Block(42,100+i);
                    Block(58,100+i);
                }
                return new CoveragePlane(n,n,bits);
            }
        }

        [TestCase(5f)]
        [TestCase(-5f)]
        public void HiddenPadOrMissingSeatPreservesLink(float x)
        {
            Open(Neighbor(4,x));
            Session.Timeline.Push(0,new Drive(Part().Key,Tool.Loop,1));
            Session.Timeline.Push(.48,new Drive(Part().Key,Tool.Loop,action:ActionKind.Release));
            driver.AdvanceTo(.5);
            router.SelectTool(ToolKind.Tweezers);
            UnitPull(x);
            driver.AdvanceTo(1.7);
            Assert.That(driver.LastPose?.Tool, Is.EqualTo(Tool.Tweezers));
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Target,0)));
            Assert.That(Session.ScheduledLandings, Is.Empty);
            if (x>0) Assert.That(Part().Path, Is.EqualTo(.5).Within(1e-6));
        }

        [TestCase("forehead",25,25)]
        [TestCase("left-cheek",9,10)]
        [TestCase("left-cheek",10,9)]
        [TestCase("right-cheek",19,20)]
        [TestCase("right-cheek",20,19)]
        public void Face02UsesCurrentK7SurfaceAndOneKey(string zone,int first,int second)
        {
            const string root = "Assets/Blackheads/Face/Variant02/";
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"ToolsProfile.asset");
            using var serialized = new SerializedObject(profile);
            surface.sharedMesh = (Mesh)serialized.FindProperty("mesh").objectReferenceValue;
            Physics.SyncTransforms();
            var source = profile.CreateSession(surface,router);
            var catalog = new Face.SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(root+"SkinShapes.json"),
                source.MeshVersion,surface.sharedMesh);
            var sites = source.Zones.Single(z=>z.Id==zone).ControlPoints;
            var t = sites.Single(p=>p.Id==first);
            var other = sites.Single(p=>p.Id==second);
            var n = t.Normal;
            camera.aspect = .5625f;
            camera.orthographicSize = .014f/camera.aspect;
            camera.transform.SetPositionAndRotation(t.Position+n*.116f,Quaternion.LookRotation(-n,Vector3.up));
            var hash = source.Layout.Support.SupportHash;
            Assert.That(hash, Is.EqualTo("a2cd8a9ea516e567523f7745ff4c45dc6e67e669e09152de00c1a2b15ba2fdd6"));
            var a = new Anchor(t.Triangle,t.Weights);
            var dx = camera.transform.right*.0004f;
            var dy = camera.transform.up*.0004f;
            var footprint = new Footprint(a,new[]{new[]{t.Position+dx+dy,t.Position-dx+dy,
                t.Position-dx-dy,t.Position+dx-dy}},.0002f);
            var step = new RouteStep(Tool.Loop,0,2,camera,footprint,footprint);
            var site = new Placement(4,zone,a,1,.0013f,hash,catalog.Shapes()[0],new Route(4,step));
            var check = profile.TryStart(surface,router,new[]{site},new ScrapeLimits(hash,.0008,.001,.5),0,this,ref live);
            Assert.That(check.Valid, Is.True, check.Reason);
            live.SelectZone(zone);
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            driver.Tweezers.UseGrips(catalog.Grips,catalog.LandingRadius);
            driver.SetCorrection(Vector2.zero,1);
            int visible = 0;
            driver.Posed += pose => { if (pose.Valid) visible++; };
            var key = Part().Key;
            Session.Timeline.Push(0,new Drive(key,Tool.Loop,1));
            Session.Timeline.Push(.48,new Drive(key,Tool.Loop,action:ActionKind.Release));
            driver.AdvanceTo(.5);
            router.SelectTool(ToolKind.Tweezers);
            Vector2 point = camera.WorldToScreenPoint(t.Position);
            Vector2 end = camera.WorldToScreenPoint(t.Position+camera.transform.up*.0015f);
            if (first!=second)
            {
                var across = camera.WorldToScreenPoint(other.Position);
                router.Handle(1,Phase.Began,across,.52);
                router.Handle(1,Phase.Ended,point,.72);
                driver.AdvanceTo(.75);
                Assert.That(Part().Path, Is.EqualTo(.5).Within(1e-6));
                Assert.That(Session.Score, Is.Zero);
            }
            router.Handle(1,Phase.Began,point,.8);
            router.Handle(1,Phase.Moved,point,1);
            driver.AdvanceTo(1);
            var measured = catalog.Grips(1).Single(g=>g.Travel==.5);
            var x = Vector3.Cross(n,Vector3.up).normalized;
            var axes = Quaternion.LookRotation(n,Vector3.Cross(n,x));
            Assert.That(Vector3.Distance(Pose.Points[0],t.Position+axes*measured.Left), Is.LessThan(1e-7));
            Assert.That(Vector3.Distance(Pose.Points[1],t.Position+axes*measured.Right), Is.LessThan(1e-7));
            router.Handle(1,Phase.Moved,end,1.15);
            router.Handle(1,Phase.Ended,end,1.6);
            driver.AdvanceTo(2);
            Assert.That((Part().Owner,Part().Key,Part().Origin), Is.EqualTo((Owner.Landed,key,zone)),
                $"visible={visible} path={Part().Path} last={driver.LastPose?.Tool} {driver.Tweezers.LastRejection}");
            var landing = Session.Current.Landings.Single();
            Assert.That(landing.Key, Is.EqualTo(key));
            static Vector3 Local(V3 v) => new(v.X,v.Y,v.Z);
            var contour = landing.FootprintM.Select(Local).ToArray();
            var area = new Footprint(new Anchor(landing.Triangle,Local(landing.Weights)),new[]{contour},.0002f);
            var patch = new SupportQuery(surface,live.Layout.Support).Check(area,camera);
            Assert.That(patch.Valid, Is.True);
            foreach (var hit in patch.Supports)
                Assert.That(Vector3.Dot(hit.PointM-contour[0],Local(landing.Normal)), Is.LessThan(1e-7f));
        }

        [Test]
        public void DuringClosingHiddenPadDisarmsUntilANewBegin()
        {
            Half();
            bool visible = true;
            driver.Tweezers.PadClear = (_,p) => visible || p.x < -.01f;
            Touch(Phase.Began,.8);
            driver.AdvanceTo(.95);
            Assert.That(Pose.Factors[0], Is.EqualTo(.5).Within(1e-5));
            visible = false;
            driver.AdvanceTo(.96);
            visible = true;
            driver.AdvanceTo(1.3);
            Assert.That(Pose.Key, Is.Null);
            Assert.That(Part().Path, Is.EqualTo(.5).Within(1e-6));
        }

        [Test]
        public void LostSeatPreventsExactDetachment()
        {
            Half();
            UnitPull();
            driver.AdvanceTo(1.249);
            driver.Tweezers.SeatClear = (_,_) => false;
            driver.AdvanceTo(1.25);
            Assert.That(Part().LimitPending, Is.True);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Target));
            Assert.That(Session.Score, Is.Zero);
            Assert.That(Session.ScheduledLandings, Is.Empty);
        }

        [Test]
        public void BlockedCarryReleasesAtLastSafePoint()
        {
            Half();
            UnitPull();
            driver.AdvanceTo(1.28);
            Vector3 last = Pose.Points[3];
            driver.Tweezers.SeatClear = (_,_) => false;
            Touch(Phase.Moved,1.3,.1f,1.5f);
            Assert.That(Part().Owner, Is.EqualTo(Owner.InFlight));
            Assert.That(Pose.Valid, Is.False);
            Touch(Phase.Ended,1.4,.1f,1.5f);
            driver.AdvanceTo(1.9);
            var landing = Session.Current.Landings.Single();
            Assert.That(landing.PointM, Is.EqualTo(new V3(last.x,last.y,last.z)));
        }

        [Test]
        public void HalfAngleAppliedOnlyOnce()
        {
            Half();
            var axis = new Vector3(Mathf.Sqrt(.75f),0,.5f);
            driver.Tweezers.Profile = (_,_) => new JawSection(new Vector3(-.0003f,0,.0002f),
                new Vector3(.0003f,0,.0002f),.0008f,axis);
            UnitPull();
            driver.AdvanceTo(1.1);
            Assert.That(Part().Path, Is.EqualTo(.6).Within(1e-6));
        }

        [TestCase(0f)]
        [TestCase(.1f)]
        public void NoGripWithoutRetainedSideOrBothPads(float path)
        {
            Open();
            if (path>0)
            {
                Session.Timeline.Push(0,new Drive(Part().Key,Tool.Loop,1));
                Session.Timeline.Push(.23+.5*path,new Drive(Part().Key,Tool.Loop,action:ActionKind.Release));
                driver.AdvanceTo(.4);
            }
            driver.Tweezers.Profile = (p,_) => p.Path>0 ? default : new JawSection(
                new Vector3(-.0004f,0,.0001f),new Vector3(.0004f,0,.0001f),.001f);
            router.SelectTool(ToolKind.Tweezers);
            UnitPull();
            driver.AdvanceTo(1.5);
            Assert.That(Part().Path, Is.EqualTo(path).Within(1e-6));
            Assert.That(Pose.Key, Is.Null);
        }

        [TestCase(-.501f,4)]
        [TestCase(.501f,7)]
        public void AtMaximumDensityEachSideCanActuallyDetach(float x,int id)
        {
            Neighbors(true);
            UnitPull(x);
            driver.AdvanceTo(1.26);
            Assert.That(Part(id).Owner, Is.EqualTo(Owner.Jaws));
            Assert.That(Part(11-id).Path, Is.EqualTo(.5).Within(1e-6));
            Touch(Phase.Ended,1.3,x,1.5f);
            driver.AdvanceTo(2);
            Assert.That(Part(id).Owner, Is.EqualTo(Owner.Landed));
        }

        [Test]
        public void ACarryHasABoundedReachEvenAtLowSpeed()
        {
            Half();
            UnitPull();
            driver.AdvanceTo(1.26);
            Vector3 first = Pose.Points[3];
            Touch(Phase.Moved,2.1,4,1.5f);
            Assert.That(Part().Owner, Is.Not.EqualTo(Owner.Jaws));
            driver.AdvanceTo(2.5);
            var stop = Session.Current.Landings.Single().PointM;
            Assert.That(stop.X-first.x, Is.InRange(.0029f,.00301f));
        }

        [Test]
        public void BothPadOverlapsAffectTraction()
        {
            Half();
            UnitPull();
            Touch(Phase.Moved,1.05,.05f,1.5f);
            Assert.That(Pose.Valid, Is.True);
            Assert.That(Pose.Factors[2], Is.InRange(.01f,.99f));
            var a = Pose.Points[0];
            var b = Pose.Points[1];
            Assert.That(Vector3.Dot((a+b)*.5f-Pose.Points[2],Vector3.right), Is.GreaterThan(0));
            Assert.That(Part().Path, Is.InRange(.51,.6));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void ClosureIsMeasuredFromDwellNotTheNextDisplayFrame(int fps)
        {
            Half();
            router.Handle(1,Phase.Began,At(),.8);
            router.Handle(1,Phase.Moved,At(),1.017);
            double closed = double.NaN;
            driver.Posed += pose =>
            {
                if (double.IsNaN(closed) && pose.Valid && pose.Factors[0]==1) closed = pose.At;
            };
            for (int i=1;i<=fps/5;i++) driver.AdvanceTo(.8+(double)i/fps);
            driver.AdvanceTo(1.017);
            Assert.That(closed, Is.EqualTo(1).Within(1e-9));
        }

        [Test]
        public void AHiddenGripCannotMoveOnToTheOtherGroup()
        {
            Open(Target(Pair,Step(Tool.Strip),Step(Tool.Tweezers,part:1)));
            router.SelectTool(ToolKind.Tweezers);
            driver.Tweezers.PadClear = (key,_) => key.Part==1;
            Touch(Phase.Began,.8,-.18f);
            driver.AdvanceTo(1.1);
            Assert.That(Pose.Key, Is.Null);
            Assert.That(Part(group:1).Path, Is.Zero);
        }

        [TestCase(Phase.Ended)]
        [TestCase(Phase.Canceled)]
        public void NewFingerAtReleaseDoesNotLosePreviousLanding(Phase phase)
        {
            Half();
            UnitPull();
            driver.AdvanceTo(1.26);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Jaws));
            var key = Part().Key;
            var seat = Pose.Points[3];
            router.Handle(1,phase,At(0,1.5f),1.3);
            router.Handle(2,Phase.Began,At(),1.3);
            driver.AdvanceTo(1.31);
            Assert.That(Part().Owner, Is.EqualTo(Owner.InFlight));
            Assert.That(Session.ScheduledLandings.Single().Key, Is.EqualTo(key));
            Assert.That(driver.Tweezers.ReleasePose?.Key, Is.EqualTo(key));
            router.Handle(2,Phase.Ended,At(),1.4);
            driver.AdvanceTo(1.6);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Landed));
            router.SelectTool(ToolKind.Tissue);
            var pixel = camera.WorldToScreenPoint(seat);
            router.Handle(3,Phase.Began,pixel,1.7);
            router.Handle(3,Phase.Ended,pixel,1.71);
            driver.AdvanceTo(1.71);
            Assert.That((Part().Owner,Session.Score,Session.CollectedCount), Is.EqualTo((Owner.Tissue,1,1)));
            Assert.That(Session.Transitions.Count(t=>t.Event==EventKind.Landed), Is.EqualTo(1));
        }

        static JawSection VisibleUntilLimit(PartState p, Shape shape) =>
            p.Path >= .9999 ? default : new JawSection(new Vector3(-.0003f,0,.0002f),
                new Vector3(.0003f,0,.0002f),.0008f);

        [TestCase(1.25)]
        [TestCase(1.251)]
        public void LostSectionAtLimitBlocksDetachmentAcrossSkippedDeadline(double until)
        {
            Half();
            driver.Tweezers.Profile = VisibleUntilLimit;
            UnitPull();
            driver.AdvanceTo(until);
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Target,0)));
            Assert.That(Part().Path, Is.GreaterThan(.98));
            Assert.That(Session.ScheduledLandings, Is.Empty);
        }

        [Test]
        public void HairMustStillHaveTwoPadsAtItsFinalMeasuredPosition()
        {
            Open(Target(Shape.Hair(.005, .002, .001, .2, .2),Step(Tool.Tweezers)));
            driver.Tweezers.Profile = VisibleUntilLimit;
            router.SelectTool(ToolKind.Tweezers);
            Touch(Phase.Began,.8);
            driver.AdvanceTo(1);
            Touch(Phase.Moved,1.65,0,3.8f);
            Assert.That(Part().EndBM, Is.EqualTo(.001).Within(1e-7));
            Assert.That(Part().EndAM, Is.GreaterThan(.0019));
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Target,0)));
            Assert.That(Session.ScheduledLandings, Is.Empty);
        }

        [Test]
        public void LostCarryLandsBeforeFutureQueuedEnd()
        {
            Half();
            UnitPull();
            driver.AdvanceTo(1.26);
            driver.Tweezers.SeatClear = (_,_) => false;
            router.Handle(1,Phase.Moved,At(.1f,1.5f),1.3);
            router.Handle(1,Phase.Ended,At(.1f,1.5f),2);
            driver.AdvanceTo(1.7);
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Landed,1)));
            Assert.That(Session.Current.Landings.Single().At, Is.LessThan(1.54));
        }

        [TestCase(7)]
        [TestCase(10)]
        public void ExportedPullAxesFollowTheReleasedEndAndTheFold(int kind)
        {
            var form = kind==7 ? Shape.Hair(.005, .002, .001, .2, .2) : Shape.Flake(.2,.1,.8);
            Open(Target(form,Step(kind==7 ? Tool.Tweezers : Tool.Spatula)));
            const string root = "Assets/Blackheads/Face/Variant02/";
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"ToolsProfile.asset");
            using var serialized = new SerializedObject(profile);
            var mesh = (Mesh)serialized.FindProperty("mesh").objectReferenceValue;
            var bindings = (TextAsset)serialized.FindProperty("bindings").objectReferenceValue;
            var catalog = new Face.SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(root+"SkinShapes.json"),
                JsonUtility.FromJson<MeshIdentity>(bindings.text).meshVersion,mesh);
            driver.Tweezers.UseGrips(catalog.Grips,catalog.LandingRadius);
            var section = driver.Tweezers.Profile(Part(),form);
            if (kind==7)
            {
                Assert.That(section.Axis.z, Is.GreaterThan(.99f));
                Assert.That(section.AfterB.x, Is.GreaterThan(.2f));
                Assert.That(section.AfterB.z, Is.GreaterThan(.8f));
            }
            else
            {
                Assert.That(section.Axis.x, Is.Positive);
                Assert.That(section.Axis.z, Is.Positive);
                Assert.That(Vector3.Dot(section.Axis,new Vector3(.1f,0,1)),
                    Is.GreaterThan(Vector3.Dot(section.Axis,new Vector3(-.1f,0,1))));
            }
            router.SelectTool(ToolKind.Tweezers);
            var start = (section.Left+section.Right)*500;
            Touch(Phase.Began,.8,start.x,-start.y);
            driver.AdvanceTo(1);
            Assert.That(Pose.Key, Is.EqualTo(Part().Key),driver.Tweezers.LastRejection);
            float dy = kind==7 ? 3.8f : 2;
            Touch(Phase.Moved,1.65,start.x,dy-start.y);
            driver.AdvanceTo(2.4);
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Jaws,1)),driver.Tweezers.LastRejection);
        }

        [Test]
        public void LostSupportDuringStationaryCarryUsesThePreviousSeat()
        {
            Half();
            UnitPull();
            driver.AdvanceTo(1.26);
            var seat = Pose.Points[3];
            driver.Tweezers.SeatClear = (_,_)=>false;
            driver.AdvanceTo(1.6);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Landed));
            Assert.That(Session.Current.Landings.Single().PointM, Is.EqualTo(new V3(seat.x,seat.y,seat.z)));
        }

        [System.Serializable]
        class MeshIdentity { public string meshVersion = ""; }

        [TestCase(.0005f)]
        [TestCase(.0008f)]
        public void CannotSetFirstGroupDownOverRemainingHair(float radius)
        {
            Open(new Placement(4,"nose",Tip,1,radius,version,Pair,
                new Route(4,Step(Tool.Strip),Step(Tool.Tweezers,part:1))));
            router.SelectTool(ToolKind.Tweezers);
            UnitPull(-.18f,2);
            driver.AdvanceTo(1.5);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Jaws),driver.Tweezers.LastRejection);
            var offset = new Vector3(-.01f,-.01f,0)-Pose.Points[3];
            Touch(Phase.Ended,1.8,-.18f+offset.x*1000,2+offset.y*1000);
            driver.AdvanceTo(2.1);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Landed));
            Touch(Phase.Began,2.2,.18f);
            driver.AdvanceTo(2.42);
            Assert.That(Pose.Key, Is.EqualTo(Part(group:1).Key),driver.Tweezers.LastRejection);
            Assert.That(Pose.Factors[0], Is.EqualTo(1));
        }

        [TestCase(.6f,.8f,4)]
        [TestCase(.6f,.8f,7)]
        [TestCase(1.2f,1.95f,4)]
        [TestCase(1.2f,1.95f,7)]
        public void ClosePairAllowsBothSizesAndBothOrders(float width,float depth,int first)
        {
            var form = new Shape(depth*.001, .5, false, width*.001);
            float offset = width*.5f+.101f;
            Placement Site(int id, float x)
            {
                var a = new Anchor(0, new Vector3(.5f-x/40,.25f,.25f+x/40));
                return new Placement(id,"nose",a,id,width*.0005f,version,form,new Route(id,Step(Tool.Loop,at:a)));
            }
            Open(Site(4,-offset),Site(7,offset));
            foreach (var part in Session.Current.Parts)
            {
                Session.Timeline.Push(0,new Drive(part.Key,Tool.Loop,1));
                Session.Timeline.Push(.23+depth*.25,new Drive(part.Key,Tool.Loop,action:ActionKind.Release));
            }
            driver.AdvanceTo(.75);
            router.SelectTool(ToolKind.Tweezers);
            double at=.8;
            foreach (int id in new[]{first,11-first})
            {
                float x = id==4 ? -offset : offset;
                Touch(Phase.Began,at,x);
                driver.AdvanceTo(at+.2);
                Assert.That(Pose.Key?.Id, Is.EqualTo(id),driver.Tweezers.LastRejection);
                Touch(Phase.Moved,at+.32,x,2);
                Touch(Phase.Ended,at+1,x,2);
                driver.AdvanceTo(at+1.3);
                Assert.That(Part(id).Owner, Is.EqualTo(Owner.Landed),driver.Tweezers.LastRejection);
                at+=1.4;
            }
            Assert.That((Session.Score,Session.Current.Landings.Count), Is.EqualTo((2,2)));
        }
    }
}
#endif
