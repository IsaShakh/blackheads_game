#if UNITY_EDITOR
using System.Linq;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Tool = Blackheads.Session.ToolCode;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed class StripTests : RouteFixture
    {
        GestureInput input;
        ToolDriver driver;
        LoopSession Session => live.Loop;
        ToolPose Pose => driver.LastPose.Value;
        PartState Part(int id = 4, int group = 0) =>
            Session.Current.Parts.Single(p => p.Key.Id==id && p.Key.Part==group);

        [SetUp]
        public void SetUpStrip()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            driver = input.GetComponent<ToolDriver>();
            router = input.Router;
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Strip);
        }

        [TearDown]
        public void RemoveStrip() => Object.DestroyImmediate(input.gameObject);

        void Open(params Placement[] sites)
        {
            var check = Start(sites.Length==0 ? new[]{Site(4,0,-3,Plug)} : sites);
            Assert.That(check.Valid, Is.True,check.Reason);
            Bind();
        }

        void Bind()
        {
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            driver.SetCorrection(Vector2.zero,1);
        }

        Placement Site(int id,float x,float y,Shape shape)
        {
            var a = new Anchor(0,new Vector3(.5f-(x+y)/40,.25f+y/40,.25f+x/40));
            var first = Step(shape.Kind==9 ? Tool.Vacuum : Tool.Strip,at:a);
            var route = shape.Kind==8 ? new Route(id,first,Step(Tool.Tweezers,part:1,at:a)) : new Route(id,first);
            return new Placement(id,"nose",a,id,.00045f,version,shape,route);
        }

        void PairAtThree(bool reverse = false, double hardness = 1)
        {
            var a = Site(4,-1,-3,Plug);
            var b = Site(7,1,-3,new Shape(.001,hardness,false,.0008));
            Open(reverse ? new[]{b,a} : new[]{a,b});
        }

        Vector2 At(float y, float x = 0) =>
            camera.WorldToScreenPoint(new Vector3(x-10,y-10,0)*.001f);

        void Queue(Phase phase, double time, float y, float x = 0) => router.Handle(1,phase,At(y,x),time);

        void Touch(Phase phase,double time,float y,float x = 0)
        {
            Queue(phase,time,y,x);
            driver.AdvanceTo(time);
        }

        void Place()
        {
            Touch(Phase.Began,0,0);
            Touch(Phase.Ended,.1,0);
        }

        void Grip()
        {
            Place();
            Touch(Phase.Began,1,-7);
        }

        float TabY() => Pose.Points[^1].y*1000+10;

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void OneTabTwoRows(int fps)
        {
            PairAtThree();
            Grip();
            Queue(Phase.Moved,2.1,15);
            Queue(Phase.Canceled,2.1,15);
            for (int i=1;i<fps*1.1;i++) driver.AdvanceTo(1+(double)i/fps);
            driver.AdvanceTo(2.1);
            Assert.That((Session.Score,Session.CollectedCount,Session.RemainingCount), Is.EqualTo((1,1,1)));
            Assert.That(Part().Owner, Is.EqualTo(Owner.Strip));
            Assert.That(Part(7).Path, Is.EqualTo(.8).Within(1e-6));
            Assert.That(Part(7).Volume, Is.EqualTo(.752).Within(1e-6));
            Assert.That(Pose.Factors[1], Is.EqualTo(.0037).Within(1e-8));
            Assert.That(Pose.Factors[5], Is.EqualTo(.003).Within(1e-8));
            var mount = Session.Current.Mounts.Single();
            Assert.That(mount.Key, Is.EqualTo(Part().Key));
            Assert.That(mount.LocalM.X, Is.EqualTo(.003).Within(1e-8));
            Assert.That(mount.LocalM.Y, Is.EqualTo(-.001).Within(1e-8));
            var y = TabY();
            Touch(Phase.Began,2.5,y);
            Touch(Phase.Moved,2.6,y+2.2f);
            Assert.That((Session.Score,Session.CollectedCount), Is.EqualTo((2,2)));
            Assert.That(Part(7).Owner, Is.EqualTo(Owner.Strip));
            Assert.That(Session.Current.Mounts.All(m=>m.CarrierId==mount.CarrierId), Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TwoSimultaneousTargetsOneMovement(bool reverse)
        {
            PairAtThree(reverse,.5);
            Grip();
            Touch(Phase.Moved,2.2,18);
            var detached = Session.Transitions.Where(t=>t.Event==EventKind.Detached).ToArray();
            Assert.That(detached.Length, Is.EqualTo(2));
            CollectionAssert.AreEqual(new[]{4,7},detached.Select(t=>t.Key.Id));
            Assert.That(detached.All(t=>System.Math.Abs(t.At-2.03)<1e-8), Is.True);
            Assert.That((Session.Score,Session.CollectedCount), Is.EqualTo((2,2)));
            Assert.That(driver.Strip.Sheet.Back, Is.False);
            Touch(Phase.Moved,3.2,39);
            Assert.That(driver.Strip.Sheet.Back, Is.True);
            Touch(Phase.Ended,3.3,39);
            Assert.That(Pose.Valid, Is.False);
            Assert.That(Session.Current.Mounts.Count, Is.EqualTo(2));
        }

        [Test]
        public void EarlyTouchCannotPeelWhenDryingEnds()
        {
            Open();
            Place();
            Touch(Phase.Began,.2,-7);
            Touch(Phase.Moved,1.8,25);
            Touch(Phase.Ended,1.9,25);
            Assert.That(Pose.Valid, Is.True);
            Assert.That(Pose.Factors[0], Is.EqualTo(1));
            Assert.That(Pose.Factors[1], Is.Zero);
            Assert.That(Session.Score, Is.Zero);
            Touch(Phase.Began,2,-7);
            Touch(Phase.Ended,3.2,19);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Strip));
        }

        [TestCase(2.029,0)]
        [TestCase(2.030,0)]
        [TestCase(2.031,1)]
        public void CancellationBeatsTheExactExit(double at,int expected)
        {
            Open();
            Grip();
            Queue(Phase.Moved,at,16);
            Queue(Phase.Canceled,at,16);
            driver.AdvanceTo(3);
            Assert.That(Session.Score, Is.EqualTo(expected));
            Assert.That(Part().LimitPending, Is.EqualTo(at==2.03));
            Assert.That(Part().Path, Is.EqualTo(System.Math.Min(1,1+2*(at-2.03))).Within(1e-6));
            Assert.That(Session.Current.Mounts.Count, Is.EqualTo(expected));
        }

        [Test]
        public void ReversalPaysSlackBeforeResuming()
        {
            Open();
            Grip();
            Touch(Phase.Moved,1.2,-3);
            Assert.That(Pose.Factors[1], Is.EqualTo(.002).Within(1e-8));
            Touch(Phase.Moved,1.3,-4);
            Touch(Phase.Moved,1.4,-2);
            Assert.That(Pose.Factors[1], Is.EqualTo(.0025).Within(1e-8));
            driver.AdvanceTo(2);
            Assert.That(Pose.Factors[1], Is.EqualTo(.0025).Within(1e-8));
            Assert.That(Part().Path, Is.Zero);
        }

        [Test]
        public void SimultaneousGroupsKeepBothKeysAndScoreOnlyOnce()
        {
            var same = Shape.Bundle(new[]{.003,.003,.003,.003,.003},.0005,.0001,
                new StrandGroup(.4,.001,.2,.3,0,1),new StrandGroup(.6,.001,.2,.3,2,3,4));
            Open(Site(4,0,-4,same));
            Grip();
            Touch(Phase.Moved,1.5,4);
            Assert.That((Session.Score,Session.CollectedCount,Session.RemainingCount), Is.EqualTo((1,2,0)));
            Assert.That(Session.Current.Mounts.Select(m=>m.Key).Distinct().Count(), Is.EqualTo(2));
        }

        [Test]
        public void FilamentCannotLeaveOnTheBack()
        {
            Open(Site(4,0,-3,Shape.Filament(.001,.0002,.2,.4,.8,.5)));
            Grip();
            Touch(Phase.Moved,2.4,23);
            Assert.That(driver.Strip.Sheet.Back, Is.True);
            Assert.That((Session.Score,Session.CollectedCount,Part().Owner), Is.EqualTo((0,0,Owner.Target)));
        }

        [Test]
        public void WeakRowLeavesAGapAndDoesNotAdvanceTheHeldRow()
        {
            PairAtThree();
            driver.Strip.Contact = (row,_,_) => (1f,row==0 ? .0002f : 0f);
            Grip();
            Touch(Phase.Moved,1.8,11);
            var sheet = driver.Strip.Sheet;
            Assert.That(sheet.Adhesion(0,0), Is.EqualTo(.2).Within(1e-6));
            Assert.That(sheet.Position(1), Is.EqualTo(.003).Within(1e-8));
            Assert.That(sheet.Position(0)-sheet.Position(1), Is.EqualTo(.0019).Within(1e-8));
            Touch(Phase.Moved,2.4,24);
            Assert.That((Part().Owner,Part(7).Owner), Is.EqualTo((Owner.Target,Owner.Strip)));
            Assert.That(Session.Score, Is.EqualTo(1));
        }

        [Test]
        public void FirstBundleSectorAtHalfSecondAndToolSwitch()
        {
            Open(Site(4,0,-4,Pair));
            driver.Strip.Profile = (p,_) => p.Key.Part==0 ? new StripPatch(Vector3.zero,.0001f,Vector3.back) : default;
            Grip();
            Touch(Phase.Moved,1.5,4);
            Assert.That((Session.Score,Session.CollectedCount,Session.RemainingCount), Is.EqualTo((0,1,1)));
            Assert.That((Part().Owner,Part(group:1).Path), Is.EqualTo((Owner.Strip,0d)));
            var first = Session.Current.Mounts.Single();
            Touch(Phase.Canceled,1.55,4);
            var sheet = driver.Strip.Sheet;
            double front = sheet.Position(0);
            router.SetMode(GestureMode.Camera);
            driver.AdvanceTo(1.7);
            live.SelectZone("cheek");
            driver.AdvanceTo(1.8);
            Assert.That(ReferenceEquals(sheet,driver.Strip.Sheet), Is.True);
            Assert.That(sheet.Position(0), Is.EqualTo(front));
            live.SelectZone("nose");
            router.SetMode(GestureMode.Tool);
            driver.AdvanceTo(1.9);
            Assert.That(Pose.Valid, Is.True);
            router.SelectTool(ToolKind.Tweezers);
            driver.AdvanceTo(2);
            Assert.That(driver.Strip.Sheet, Is.Null);
            Assert.That(Session.Current.Mounts.Single(), Is.EqualTo(first));
            Assert.That(Part(group:1).Linked, Is.True);
            router.SelectTool(ToolKind.Strip);
            driver.Strip.Profile = null;
            Touch(Phase.Began,2.1,0);
            Touch(Phase.Ended,2.2,0);
            Touch(Phase.Began,3.2,-7);
            Touch(Phase.Moved,4,11);
            Assert.That((Session.Score,Session.CollectedCount), Is.EqualTo((1,2)));
            Assert.That(Part(group:1).CarrierId, Is.Not.EqualTo(first.CarrierId));
        }

        [Test]
        public void SingleIntervalStopsAtEachRecordedTime()
        {
            PairAtThree();
            Grip();
            Queue(Phase.Moved,2.1,16);
            driver.AdvanceTo(1.3);
            Assert.That(driver.Strip.Sheet.Position(0), Is.EqualTo(.003).Within(1e-8));
            driver.AdvanceTo(1.53);
            Assert.That(Part().Path, Is.Zero.Within(1e-8));
            Assert.That(Part().Preload, Is.EqualTo(.23).Within(1e-8));
            driver.AdvanceTo(1.7);
            Assert.That(Part().Path, Is.EqualTo(.34).Within(1e-8));
            Assert.That(Part(7).Path, Is.Zero.Within(1e-8));
            driver.AdvanceTo(2.03);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Strip));
            Assert.That(Part(7).Path, Is.EqualTo(.66).Within(1e-8));
            driver.AdvanceTo(2.1);
            Assert.That(Part(7).Path, Is.EqualTo(.8).Within(1e-8));
            driver.AdvanceTo(3);
            Assert.That(Part(7).Path, Is.EqualTo(.8).Within(1e-8));
            Assert.That(driver.Strip.Sheet.Tension(1), Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LastRowCancellationAndRegrip(bool cancel)
        {
            PairAtThree();
            Grip();
            Queue(Phase.Moved,2.1,16);
            Queue(Phase.Canceled,2.1,16);
            driver.AdvanceTo(2.1);
            var y = TabY();
            Touch(Phase.Began,2.5,y);
            Queue(Phase.Moved,2.6,y+2.2f);
            if (cancel) Queue(Phase.Canceled,2.6,y+2.2f);
            driver.AdvanceTo(2.6);
            Assert.That(Part(7).LimitPending, Is.EqualTo(cancel));
            Assert.That(Session.Score, Is.EqualTo(cancel ? 1 : 2));
            if (cancel)
            {
                Touch(Phase.Began,2.8,TabY());
                Touch(Phase.Moved,2.9,TabY()+2.5f);
                Assert.That(Session.Score, Is.EqualTo(2));
            }
        }

        [Test]
        public void NoGripAwayFromTheTabOrOnTheOppositeEnd()
        {
            Open();
            Place();
            Touch(Phase.Began,1,6);
            Touch(Phase.Ended,2.5,37);
            Assert.That(driver.Strip.Sheet.Position(0), Is.Zero);
            Touch(Phase.Began,2.6,0);
            Touch(Phase.Ended,4,36);
            Assert.That(Session.Score, Is.Zero);
            Touch(Phase.Began,4.1,-6.5f);
            Touch(Phase.Moved,4.3,-2.5f);
            Assert.That(driver.Strip.Sheet.Position(0), Is.EqualTo(.002).Within(1e-7));
        }

        [Test]
        public void AnotherZoneFreezesDryingAndRefusesAnotherSheet()
        {
            Open();
            Place();
            driver.AdvanceTo(.3);
            var sheet = driver.Strip.Sheet;
            double ready = sheet.Ready;
            live.SelectZone("cheek");
            driver.AdvanceTo(5);
            Touch(Phase.Began,5.1,0);
            Touch(Phase.Ended,5.3,0);
            Assert.That(sheet.Ready, Is.EqualTo(ready));
            Assert.That(driver.Strip.Sheet, Is.SameAs(sheet));
            live.SelectZone("nose");
            driver.AdvanceTo(5.5);
            Assert.That(sheet.Ready, Is.EqualTo(ready+.25).Within(1e-6));
        }

        [Test]
        public void GripAndDryingSurviveRebindButNotTheFinger()
        {
            Open();
            Grip();
            Touch(Phase.Moved,1.9,13);
            var sheet = driver.Strip.Sheet;
            var partial = Part().Path;
            Assert.That(partial, Is.Positive);
            driver.Unbind();
            Bind();
            driver.AdvanceTo(2.1);
            Assert.That(driver.Strip.Sheet, Is.SameAs(sheet));
            Assert.That(sheet.Held, Is.False);
            Assert.That(Part().Path, Is.EqualTo(partial));
            Assert.That(Pose.CarrierId, Is.EqualTo(sheet.Id));
        }

        [Test]
        public void OpposingMovementSkewsTwoRowsAndDoesNotPullSideways()
        {
            Open();
            Grip();
            Touch(Phase.Moved,1.1,-7,1);
            var sheet = driver.Strip.Sheet;
            Assert.That(sheet.Position(0)+sheet.Position(1), Is.Zero);
            Touch(Phase.Moved,1.3,-3,5);
            Assert.That(sheet.Position(0), Is.LessThan(sheet.Position(1)));
            Assert.That(sheet.Position(1), Is.EqualTo(.002).Within(1e-7));
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void OnlyAnAlignedFreeCornerMoves(int direction)
        {
            Open(Site(4,-3,0,Shape.Flake(.2,.1,.5)));
            Touch(Phase.Began,0,0);
            Touch(Phase.Ended,.1,0,direction);
            Assert.That(Vector3.Dot(Pose.Tangent,Vector3.right)*direction, Is.GreaterThan(.99f));
            Touch(Phase.Began,1,0,-7*direction);
            Touch(Phase.Moved,2.6,0,27*direction);
            Assert.That(Part().Owner, Is.EqualTo(direction>0 ? Owner.Strip : Owner.Target));
            Assert.That(Part().Path, Is.EqualTo(direction>0 ? 1 : .2).Within(1e-7));
        }

        [TestCase(-1.9f,false)]
        [TestCase(-1.6f,true)]
        public void AreaCoverageAcrossSheetEdge(float x,bool full)
        {
            Open(Site(4,x,-3,Plug));
            Grip();
            Touch(Phase.Moved,2.1,16);
            Assert.That(Part().Path, Is.Positive);
            Assert.That(Session.Score, Is.EqualTo(full ? 1 : 0));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void FocusModeAndToolReleaseWithoutAutomaticPeeling(int interruption)
        {
            Open();
            Grip();
            Touch(Phase.Moved,1.8,10);
            double path = Part().Path;
            Assert.That(path, Is.Positive);
            if (interruption==1) input.SendMessage("OnApplicationFocus",false);
            if (interruption==2) router.SetMode(GestureMode.Camera);
            if (interruption==3) router.SelectTool(ToolKind.Loop);
            driver.AdvanceTo(3);
            Assert.That(Part().Path, Is.EqualTo(path).Within(1e-7));
            Assert.That(Session.Score, Is.Zero);
            Assert.That(driver.Strip.Sheet==null, Is.EqualTo(interruption==3));
            if (interruption!=3) Assert.That(driver.Strip.Sheet.Held, Is.False);
        }

        [Test]
        public void AQuickSwitchBackStillStartsANewSheet()
        {
            Open();
            Place();
            var old = driver.Strip.Sheet;
            router.SelectTool(ToolKind.Loop);
            router.SelectTool(ToolKind.Strip);
            Touch(Phase.Began,.5,0);
            Touch(Phase.Ended,.6,0);
            Assert.That(driver.Strip.Sheet, Is.Not.Null);
            Assert.That(driver.Strip.Sheet.Id, Is.GreaterThan(old.Id));
        }

        Vector2 Face(string selected,string zone,int landmark)
        {
            const string root = "Assets/Blackheads/Face/Variant02/";
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"ToolsProfile.asset");
            using var serialized = new SerializedObject(profile);
            surface.sharedMesh = (Mesh)serialized.FindProperty("mesh").objectReferenceValue;
            Physics.SyncTransforms();
            live = profile.CreateSession(surface,router);
            Assert.That(live.Layout.Support.SupportHash,
                Is.EqualTo("aed0adee6eee6ebe503027ebe5863ae8bf2bc452c73c3698428daeefcdc49377"));
            var site = live.Zones.Single(z=>z.Id==zone).ControlPoints.Single(p=>p.Id==landmark);
            Assert.That(live.SelectZone(selected), Is.True);
            camera.aspect = .5625f;
            camera.orthographicSize = .014f/camera.aspect;
            camera.transform.SetPositionAndRotation(site.Position+site.Normal*.116f,
                Quaternion.LookRotation(-site.Normal,Vector3.up));
            Bind();
            return camera.WorldToScreenPoint(site.Position);
        }

        [TestCase("glabella",32,Phase.Ended)]
        [TestCase("glabella",33,Phase.Canceled)]
        [TestCase("forehead",32,Phase.Ended)]
        [TestCase("nose",35,Phase.Canceled)]
        public void GlabellaRejectsHoverAndReleaseOnFace02(string selected,int id,Phase end)
        {
            var px = Face(selected,"glabella",id);
            router.Handle(1,Phase.Began,px,0);
            driver.AdvanceTo(0);
            Assert.That(Pose.Valid, Is.False);
            router.Handle(1,end,px,.1);
            driver.AdvanceTo(2);
            Assert.That(Pose.Valid, Is.False);
            Assert.That(driver.Strip.Sheet, Is.Null);
            Assert.That(Session.Transitions, Is.Empty);
        }

        [TestCase("forehead",25)]
        [TestCase("left-cheek",10)]
        [TestCase("right-cheek",20)]
        public void Face02AcceptsAFullFootprintAndRestoresTheTab(string zone,int id)
        {
            var px = Face(zone,zone,id);
            router.Handle(1,Phase.Began,px,0);
            router.Handle(1,Phase.Ended,px,.1);
            driver.AdvanceTo(1);
            Assert.That(driver.Strip.Sheet, Is.Not.Null,driver.Strip.LastRejection);
            Assert.That(Pose.Valid, Is.True);
            var sheet = driver.Strip.Sheet;
            Assert.That(sheet.Nodes.Count, Is.EqualTo(39));
            live.SelectZone("glabella");
            driver.AdvanceTo(1.2);
            Assert.That(Pose.Valid, Is.False);
            live.SelectZone(zone);
            driver.AdvanceTo(1.4);
            Assert.That(Pose.Valid, Is.True);
            var tab = camera.WorldToScreenPoint(Pose.Points[^1]);
            router.Handle(1,Phase.Began,tab,1.5);
            driver.AdvanceTo(1.5);
            Assert.That(sheet.Held, Is.True);
            router.Handle(1,Phase.Moved,tab+Vector3.up*25,1.7);
            driver.AdvanceTo(1.7);
            Assert.That(sheet.Position(0), Is.Positive);
        }

        [Test]
        public void AForbiddenInteriorCellBreaksTheWholePlacement()
        {
            Open();
            driver.Strip.Contact = (row,col,_)=> (1,row==0 && col==4 ? .001f : 0f);
            Place();
            Assert.That(driver.Strip.Sheet, Is.Null);
            Assert.That(Pose.Valid, Is.False);
        }

        [Test]
        public void HidingTheTabAtReleaseCancelsThePreview()
        {
            Open();
            Touch(Phase.Began,0,0);
            Assert.That(Pose.Valid, Is.True);
            Touch(Phase.Canceled,.25,0);
            driver.AdvanceTo(1.5);
            Assert.That(Pose.Valid, Is.False);
            Assert.That(driver.Strip.Sheet, Is.Null);
        }

        [Test]
        public void StopClearsOnlyPreload()
        {
            Open();
            Grip();
            Touch(Phase.Moved,1.5,4);
            Assert.That(Part().Preload, Is.EqualTo(.2).Within(1e-7));
            driver.AdvanceTo(1.7);
            Assert.That(Part().Preload, Is.Zero);
            Touch(Phase.Moved,1.8,7);
            Assert.That(Part().Preload, Is.EqualTo(.1).Within(1e-7));
            Assert.That(Part().Path, Is.Zero);
        }

        [Test]
        public void ACompatiblePartialExitDoesNotPayTheThresholdAgain()
        {
            Open();
            Session.Timeline.Push(0,new Drive(Part().Key,Tool.Loop,1));
            Session.Timeline.Push(.48,new Drive(Part().Key,Tool.Loop,action:ActionKind.Release));
            driver.AdvanceTo(.5);
            Touch(Phase.Began,.6,0);
            Touch(Phase.Ended,.7,0);
            Touch(Phase.Began,1.6,-7);
            Touch(Phase.Moved,2.15,5);
            Assert.That((Part().Owner,Session.Score,Session.CollectedCount), Is.EqualTo((Owner.Strip,1,1)));
        }

        [Test]
        public void FrontDoesNotCompleteOnAnExactCancelledBoundary()
        {
            Open(Site(4,0,-3,Shape.Filament(.001,.0002,.2,.4,.8,.5)));
            Grip();
            Queue(Phase.Moved,2.2,18);
            Queue(Phase.Canceled,2.2,18);
            driver.AdvanceTo(2.4);
            Assert.That(driver.Strip.Sheet.Back, Is.False);
            float y = TabY();
            Touch(Phase.Began,2.5,y);
            Touch(Phase.Moved,2.6,y-2);
            Assert.That(driver.Strip.Sheet.Back, Is.False);
            Touch(Phase.Moved,2.8,y+3);
            Assert.That(driver.Strip.Sheet.Back, Is.True);
        }

        [Test]
        public void F7ReceivesNodesThenOneTabAndFourValuesPerRow()
        {
            Open();
            Grip();
            var sheet = driver.Strip.Sheet;
            Touch(Phase.Moved,1.2,-2.5f);
            Assert.That(Pose.Points.Length, Is.EqualTo(40));
            CollectionAssert.AreEqual(sheet.Nodes,Pose.Points.Take(39));
            Assert.That(Pose.Factors.Length, Is.EqualTo(9));
            for (int row=0;row<2;row++)
            {
                int i = 1+row*4;
                Assert.That(Pose.Factors[i], Is.EqualTo(sheet.Position(row)).Within(1e-8));
                Assert.That(Pose.Factors[i+1], Is.EqualTo(sheet.Slack(row)).Within(1e-8));
                Assert.That(Pose.Factors[i+2], Is.EqualTo(1));
                Assert.That(Pose.Factors[i+3], Is.EqualTo(1));
            }
            Assert.That(Pose.Speed, Is.EqualTo(.0225).Within(1e-6));
            Touch(Phase.Moved,1.3,-3.5f);
            Assert.That(Pose.Factors[2], Is.EqualTo(.001).Within(1e-8));
            Assert.That(Pose.Factors[3], Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void CancellationOnTheLastMeasuredMovementInEitherOrder(bool cancelFirst)
        {
            Open();
            Grip();
            if (cancelFirst) router.Handle(2,Phase.Began,At(0),2.03,true);
            Queue(Phase.Ended,2.03,16);
            if (!cancelFirst) router.Handle(2,Phase.Began,At(0),2.03,true);
            driver.AdvanceTo(2.4);
            Assert.That(Part().LimitPending, Is.True);
            Assert.That(Session.Score, Is.Zero);
            Assert.That(driver.Strip.Sheet.Held, Is.False);
        }

        [Test]
        public void HistoryGapRequiresNewTouchWithoutExtrapolating()
        {
            Open();
            Grip();
            Touch(Phase.Moved,1.8,11);
            var expected = Part().Path;
            Queue(Phase.Moved,2.3,25);
            driver.HistoryLost(2.1);
            driver.AdvanceTo(3);
            Assert.That(Part().Path, Is.EqualTo(expected));
            Assert.That(Session.Score, Is.Zero);
            Assert.That(driver.Strip.Sheet.Held, Is.False);
        }

        [Test]
        public void TwoIndependentExitsInOneRowLeaveOnlyTheTimeAfterBothHolds()
        {
            Open(Site(4,-1,-4,Plug),Site(7,-1,-1,Plug));
            Grip();
            Touch(Phase.Moved,3,34);
            var times = Session.Transitions.Where(t=>t.Event==EventKind.Detached).Select(t=>t.At).ToArray();
            Assert.That(times.Length, Is.EqualTo(2));
            Assert.That(times[0], Is.EqualTo(1.93).Within(1e-8));
            Assert.That(times[1], Is.EqualTo(2.96).Within(1e-8));
            Assert.That(driver.Strip.Sheet.Position(0), Is.EqualTo(.0054).Within(1e-8));
        }

        [TestCase(30)]
        [TestCase(60)]
        public void RealTimeSamplesDoNotLosePreloadToTheDisplayTail(int fps)
        {
            Open();
            Grip();
            for (int i=1;i<=1.25*fps;i++)
            {
                double at = 1+(double)i/fps;
                Queue(Phase.Moved,at,-7+22*i/(float)fps);
                driver.AdvanceTo(at+.002);
            }
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Strip,1)));
            Assert.That(Session.Transitions.Single(t=>t.Event==EventKind.Detached).At,
                Is.EqualTo(2.03).Within(1e-7));
        }

        [Test]
        public void TabCannotMoveOutOfViewAheadOfThePointer()
        {
            Open(Site(4,0,-3,Shape.Filament(.001,.0002,.2,.4,.8,.5)));
            camera.transform.localPosition = new Vector3(0,-.0435f,-.1f);
            Place();
            Touch(Phase.Began,1,-8);
            Assert.That(driver.Strip.Sheet.Held, Is.True);
            Touch(Phase.Moved,2.2,16);
            Assert.That(driver.Strip.Sheet.Back, Is.False);
            Assert.That(driver.Strip.Sheet.Held, Is.False);
            Assert.That(TabY(), Is.InRange(16.3f,16.5f));
            Assert.That(Session.Score, Is.Zero);
        }

        [Test]
        public void SameStampPositionCannotBecomeMotionOnAStationaryFrame()
        {
            Open();
            Grip();
            Queue(Phase.Moved,1.1,-7);
            Queue(Phase.Moved,1.1,15);
            driver.AdvanceTo(1.1);
            double front = driver.Strip.Sheet.Position(0);
            driver.AdvanceTo(2.3);
            Assert.That(driver.Strip.Sheet.Position(0), Is.EqualTo(front));
            Assert.That(Session.Score, Is.Zero);
            Assert.That(Part().Path, Is.Zero);
        }

        [Test]
        public void InputAtThirtyHertzSurvivesIntermediateRenderFrames()
        {
            Open();
            Grip();
            for (int i=1;i<=38;i++)
            {
                double at = 1+(double)i/30;
                Queue(Phase.Moved,at,-7+22*i/30f);
                driver.AdvanceTo(at+.002);
                driver.AdvanceTo(at+.018);
            }
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Strip,1)));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ReturnChecksSupportBeforePublishingAWorkingPose(bool rebind)
        {
            Open();
            Place();
            var sheet = driver.Strip.Sheet;
            if (rebind) driver.Unbind();
            else live.SelectZone("cheek");
            surface.enabled = false;
            if (rebind) Bind();
            else live.SelectZone("nose");
            driver.AdvanceTo(1);
            Assert.That(Pose.Valid, Is.False);
            Assert.That(driver.Strip.Sheet, Is.SameAs(sheet));
            surface.enabled = true;
            live.SelectZone("cheek");
            live.SelectZone("nose");
            driver.AdvanceTo(1.2);
            Assert.That(Pose.Valid, Is.True);
        }

        [Test]
        public void ZoneChangeDrainsTheMeasuredPrefixBeforeSwitchingSurfaces()
        {
            PairAtThree();
            Grip();
            Queue(Phase.Moved,2.1,16);
            live.SelectZone("cheek");
            driver.AdvanceTo(2.2);
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Strip,1)));
            Assert.That(Part(7).Path, Is.EqualTo(.8).Within(1e-7));
            Assert.That(driver.Strip.Sheet.Held, Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AQueuedStrokeCannotUseANewZoom(bool peeling)
        {
            Open();
            if (peeling) Grip();
            else Queue(Phase.Began,0,0);
            Queue(Phase.Ended,2.1,peeling ? 4.5f : 0);
            camera.orthographicSize *= 2;
            driver.AdvanceTo(2.2);
            Assert.That(Session.Score, Is.Zero);
            Assert.That(Part().Path, Is.Zero);
            Assert.That(driver.Strip.Sheet==null, Is.EqualTo(!peeling));
            if (peeling) Assert.That(driver.Strip.Sheet.Held, Is.False);
        }

        [TestCase(1,1,true)]
        [TestCase(1,-1,true)]
        [TestCase(-1,1,true)]
        [TestCase(-1,-1,true)]
        [TestCase(1,1,false)]
        [TestCase(1,-1,false)]
        [TestCase(-1,1,false)]
        [TestCase(-1,-1,false)]
        public void Face02PeelOrderRequiresTheEntireFootprint(int side,int direction,bool border)
        {
            const string root = "Assets/Blackheads/Face/Variant02/";
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"ToolsProfile.asset");
            using var serialized = new SerializedObject(profile);
            surface.sharedMesh = (Mesh)serialized.FindProperty("mesh").objectReferenceValue;
            camera.aspect = 1;
            camera.orthographicSize = .032f;
            float cx = border ? 19 : 32;
            camera.transform.localPosition = new Vector3(side*cx*.001f,.008f,-.116f);
            Physics.SyncTransforms();
            var source = profile.CreateSession(surface,router);
            var hash = source.Layout.Support.SupportHash;
            var catalog = new Face.SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(root+"SkinShapes.json"),
                source.MeshVersion,surface.sharedMesh);
            Placement PlaceSite(int id,float x,float y,string zone)
            {
                var ray = new Ray(new Vector3(side*x,y,-116)*.001f,Vector3.forward);
                Assert.That(surface.Raycast(ray,out var t,.2f), Is.True);
                var a = new Anchor(t.triangleIndex,t.barycentricCoordinate);
                var u = Vector3.Cross(t.normal,Vector3.up).normalized*.0004f;
                var v = Vector3.Cross(t.normal,u);
                var p = t.point;
                var box = new Footprint(a,new[]{new[]{p+u+v,p-u+v,p-u-v,p+u-v}},.0002f);
                return new Placement(id,zone,a,id,.00045f,hash,catalog.Shapes()[0],
                    new Route(id,new RouteStep(Tool.Strip,0,3,camera,box)));
            }
            int near = side==1 ? 9 : 19;
            string cheek = side==1 ? "left-cheek" : "right-cheek";
            var sites = new[]{PlaceSite(near-1,cx+.7f,5,cheek),PlaceSite(near,cx-5,8,border ? "nose" : cheek),
                PlaceSite(near+1,cx+3,8,cheek)};
            var result = profile.TryStart(surface,router,sites,new ScrapeLimits(hash,.0008,.001,.5),0,this,ref live);
            Assert.That(result.Valid, Is.True,result.Reason);
            live.SelectZone(cheek);
            Bind();
            var center = camera.WorldToScreenPoint(new Vector3(side*cx*.001f,.008f,0));
            var delta = camera.WorldToScreenPoint(new Vector3(side*(cx+direction)*.001f,.008f,0))-center;
            router.Handle(1,Phase.Began,center,0);
            router.Handle(1,Phase.Ended,center+delta,.1);
            driver.AdvanceTo(1);
            if (border)
            {
                // F6 mask at Y=8 mm excludes part of the footprint crossing the nose/cheek boundary.
                Assert.That(driver.Strip.Sheet, Is.Null);
                Assert.That(Pose.Valid, Is.False);
                Assert.That(Session.Transitions, Is.Empty);
                Assert.That(Session.Current.Parts.All(p=>p.Linked && p.Path==0), Is.True);
                Assert.That((Session.Score,Session.CollectedCount), Is.EqualTo((0,0)));
                return;
            }
            Assert.That(driver.Strip.Sheet, Is.Not.Null,driver.Strip.LastRejection);
            var tab = camera.WorldToScreenPoint(Pose.Points[^1]);
            router.Handle(1,Phase.Began,tab,1.1);
            driver.AdvanceTo(1.1);
            Assert.That(driver.Strip.Sheet.Held, Is.True,driver.Strip.LastRejection);
            // Regrip to keep the finger on screen as the front waits at each site.
            for (int i=0;i<5 && !driver.Strip.Sheet.Back;i++)
            {
                double at = 1.1+i*1.1;
                if (i>0)
                {
                    tab = camera.WorldToScreenPoint(Pose.Points[^1]);
                    router.Handle(1,Phase.Began,tab,at);
                }
                router.Handle(1,Phase.Moved,tab+delta*17,at+.8);
                driver.AdvanceTo(at+.8);
                if (driver.Strip.Sheet.Back) break;
                router.Handle(1,Phase.Ended,tab+delta*17,at+.85);
                driver.AdvanceTo(at+.85);
            }
            var order = Session.Transitions.Where(t=>t.Event==EventKind.Detached).Select(t=>t.Key.Id);
            CollectionAssert.AreEqual(direction==1 ? new[]{near,near+1} : new[]{near+1,near},order);
            Assert.That(Part(near-1).Path, Is.Zero);
            Assert.That((Session.Score,Session.CollectedCount), Is.EqualTo((2,2)));
        }

        [Test]
        public void AContinuousCurvedSheetReachesItsFarCell()
        {
            // A 15 mm cylinder. The 5.5 mm chord cuts too far through the skin,
            // but each local cell follows the same visible surface.
            var mesh = surface.sharedMesh;
            surface.sharedMesh = null;
            var vertices = new Vector3[38];
            var normals = new Vector3[38];
            var uv = new Vector2[38];
            var indices = new int[108];
            var twins = Enumerable.Repeat(-1,108).ToArray();
            for (int i=0;i<19;i++)
            {
                float y = i-9, z = Mathf.Sqrt(225-y*y);
                for (int j=0;j<2;j++)
                {
                    vertices[2*i+j] = new Vector3(j*8-14,y-10,15-z)*.001f;
                    normals[2*i+j] = new Vector3(0,y,-z)/15;
                    uv[2*i+j] = new Vector2(j,i/18f);
                }
                if (i==18) break;
                int edge = i*6;
                new[]{2*i,2*i+2,2*i+1,2*i+1,2*i+2,2*i+3}.CopyTo(indices,edge);
                twins[edge+1] = edge+3;
                twins[edge+3] = edge+1;
                if (i==17) continue;
                twins[edge+4] = edge+8;
                twins[edge+8] = edge+4;
            }
            mesh.Clear();
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uv;
            mesh.triangles = indices;
            surface.sharedMesh = mesh;
            Physics.SyncTransforms();
            var geometry = new NoseLayout.Surface(mesh);
            var header = new SurfaceHeader("m","z","c",geometry.Fingerprint(),"42",new[]{"nose"},new[]{0});
            var gates = new byte[72];
            for (int i=0;i<36;i++) gates[i] = 1;
            var all = new CoveragePlane(2,2,new byte[]{15});
            var data = SurfacePackage.Encode(header,gates,twins,all,all,Exclusion);
            Assert.That(SurfacePackage.TryOpen(mesh,header,data,gates,out var package).Valid, Is.True);
            Assert.That(surface.Raycast(camera.ScreenPointToRay(At(5.5f)),out var hit,1), Is.True);
            var site = new Placement(4,"nose",new Anchor(hit.triangleIndex,hit.barycentricCoordinate),
                4,.0005f,package.SupportHash,Plug);
            var bindings = new[]{site.Binding};
            var layout = new NoseLayout(mesh,geometry,bindings,"42",package,
                new[]{site.Definition(limits)},new[]{site.RadiusM});
            var zones = new[]{new CharacterSession.Zone("nose",null,new NoseLayout.Target[0],bindings)};
            live = new CharacterSession(layout,router,zones,"m","z","c");
            Bind();
            Grip();
            Assert.That(driver.Strip.Sheet?.Held, Is.True,driver.Strip.LastRejection);
            Touch(Phase.Moved,4,58);
            Assert.That(Part().Owner, Is.EqualTo(Owner.Strip));
            Assert.That(Session.Score, Is.EqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ASettledViewRestoresTheSheetWithoutBlindTouches(bool movingCamera)
        {
            Open();
            Place();
            driver.AdvanceTo(1);
            var sheet = driver.Strip.Sheet;
            var original = camera.transform.position;
            live.SelectZone("cheek");
            if (movingCamera) camera.transform.position += Vector3.right*.15f;
            else surface.enabled = false;
            driver.AdvanceTo(1.2);
            live.SelectZone("nose");
            driver.AdvanceTo(1.3);
            Assert.That(Pose.Valid, Is.False);
            camera.transform.position = original;
            surface.enabled = true;
            driver.AdvanceTo(1.6);
            Assert.That(Pose.Valid, Is.True);
            Assert.That(Pose.CarrierId, Is.EqualTo(sheet.Id));
            Assert.That(sheet.Held, Is.False);
            Assert.That(sheet.Position(0), Is.Zero);
        }

        [Test]
        public void GripTimeSurvivesTheFirstDisplayFrame()
        {
            Open();
            Place();
            Queue(Phase.Began,1,-7);
            driver.AdvanceTo(1.002);
            Queue(Phase.Moved,2.031,16);
            Queue(Phase.Canceled,2.031,16);
            driver.AdvanceTo(2.031);
            Assert.That((Part().Owner,Session.Score), Is.EqualTo((Owner.Strip,1)));
            Assert.That(Session.Transitions.Single(t=>t.Event==EventKind.Detached).At, Is.EqualTo(2.03).Within(1e-8));
        }

        [Test]
        public void AReplacementColliderCannotProvideTrianglesForTheBoundLayout()
        {
            Open();
            var replacement = new Mesh
            {
                vertices = new[]{new Vector3(.02f,.02f),new Vector3(.02f,.01f),new Vector3(.01f,.02f),
                    new Vector3(-.02f,-.02f),new Vector3(-.02f,.02f),new Vector3(.02f,-.02f)},
                triangles = new[]{0,1,2,3,4,5}
            };
            var original = surface.sharedMesh;
            try
            {
                surface.sharedMesh = replacement;
                Physics.SyncTransforms();
                Place();
                Assert.That(driver.Strip.Sheet, Is.Null);
                Assert.That(Pose.Valid, Is.False);
                Assert.That(Session.Transitions, Is.Empty);
            }
            finally
            {
                surface.sharedMesh = original;
                Object.DestroyImmediate(replacement);
            }
        }
    }
}
#endif
