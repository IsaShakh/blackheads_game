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
    public sealed class FingerPairTests : RouteFixture
    {
        GestureInput input;
        ToolDriver driver;
        int zoom;
        LoopSession Session => live.Loop;
        PartState Part => Session.Current.Parts.Single();
        ToolPose Pose => driver.LastPose.Value;

        [SetUp]
        public void SetUpFingers()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            driver = input.GetComponent<ToolDriver>();
            router = input.Router;
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Fingers);
            router.Zoom += _ => zoom++;
            zoom = 0;
        }

        [TearDown]
        public void RemoveFingers() => Object.DestroyImmediate(input.gameObject);

        void Bind()
        {
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            driver.SetCorrection(Vector2.zero,1);
        }

        void Open(params Placement[] sites)
        {
            var result = Start(sites.Length==0 ? new[]{Target(Plug,Step(Tool.Fingers))} : sites);
            Assert.That(result.Valid,Is.True,result.Reason);
            Bind();
        }

        // Millimetres relative to ID 4. A and B have deliberately unsorted touch IDs.
        Vector2 At(float x,float y=0) => camera.WorldToScreenPoint(new Vector3(x-10,y-10,0)*.001f);
        void Send(int id,Phase phase,double at,float x,float y=0) => router.Handle(id,phase,At(x,y),at);
        void Both(Phase phase,double at,float a,float b,bool reverse=false,float y=0)
        {
            if (reverse) Send(2,phase,at,b,y);
            Send(8,phase,at,a,y);
            if (!reverse) Send(2,phase,at,b,y);
        }

        void Squeeze(double at=0,bool reverse=false)
        {
            Both(Phase.Began,at,-4,4,reverse);
            Both(Phase.Moved,at+.2,-3,3,!reverse);
        }

        [TestCase(0,false)]
        [TestCase(30,true)]
        [TestCase(60,false)]
        public void PinchIsNotPressure(int fps,bool reverse)
        {
            Open();
            Squeeze(0,reverse);
            for (int i=1;i<fps*.33;i++) driver.AdvanceTo((double)i/fps);
            driver.AdvanceTo(.33);
            Assert.That(Part.Path,Is.EqualTo(0).Within(1e-6));
            driver.AdvanceTo(.58);
            Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
            Assert.That(Part.Volume,Is.EqualTo(.425).Within(1e-6));
            Assert.That(Pose.Points[0].x,Is.LessThan(Pose.Points[1].x));
            Assert.That(Pose.Factors,Is.EqualTo(new[]{1f,1f,0f,1f}).Within(1e-6));
            driver.AdvanceTo(.83);
            Assert.That((Part.Owner,Session.Score),Is.EqualTo((Owner.InFlight,1)));
            Assert.That(Session.Transitions.Single(t=>t.Event==EventKind.Detached).At,Is.EqualTo(.83).Within(1e-8));
            driver.AdvanceTo(2);
            Assert.That((zoom,Session.Score,Session.CollectedCount),Is.EqualTo((0,1,0)));
        }

        [Test]
        public void OnePointerCanOnlyAim()
        {
            Open();
            Send(8,Phase.Began,0,-4);
            Send(8,Phase.Moved,.3,-2);
            driver.AdvanceTo(2);
            Assert.That(driver.LastPose.HasValue,Is.True);
            Assert.That(Pose.Points.Length,Is.EqualTo(1));
            Assert.That(Pose.Key,Is.Null);
            Assert.That(Part.Path,Is.Zero);
            Send(8,Phase.Ended,2.1,-2);
            driver.AdvanceTo(2.2);
            Assert.That(Pose.Valid,Is.False);
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void OneLeadHasTwoThirdsOfThePressure(int side)
        {
            Open();
            Both(Phase.Began,0,-4-.5f*side,4-.5f*side,side<0);
            Send(side>0 ? 8 : 2,Phase.Moved,.2,-3.5f*side);
            driver.AdvanceTo(.3);
            var f = Pose.Factors;
            Assert.That(f[2],Is.EqualTo(side).Within(1e-6));
            Assert.That(f[3],Is.EqualTo(1).Within(1e-6));
            double singleLead = 2*f[0]*f[1]/(f[0]+f[1]);
            Assert.That(singleLead,Is.EqualTo(2*.5/3).Within(1e-6));
            Assert.That(f[side==1 ? 0 : 1],Is.EqualTo(.5).Within(1e-6));
            driver.AdvanceTo(1.7);
            Assert.That(Part.Path,Is.Positive);
        }

        [Test]
        public void TranslationDoesNotLoadOrZoom()
        {
            Open();
            Both(Phase.Began,0,-4,4);
            Both(Phase.Moved,.2,-3.75f,4.25f);
            driver.AdvanceTo(2);
            Assert.That(Pose.Valid,Is.True);
            Assert.That(Pose.Factors.Take(3),Is.All.Zero);
            Assert.That((Part.Path,zoom),Is.EqualTo((0d,0)));
        }

        [TestCase(.829,0)]
        [TestCase(.830,0)]
        [TestCase(.831,1)]
        public void CancellationOnTheExactExit(double at,int score)
        {
            Open();
            Squeeze();
            Send(8,Phase.Canceled,at,-3);
            driver.AdvanceTo(2);
            Assert.That(Session.Score,Is.EqualTo(score));
            Assert.That(Part.Linked,Is.EqualTo(score==0));
            Assert.That(Part.Path,Is.GreaterThan(.99));
            Assert.That(Pose.Valid,Is.False);
        }

        [TestCase(8)]
        [TestCase(2)]
        public void EitherLiftReleasesBothUntilTwoNewTouches(int first)
        {
            Open();
            Squeeze();
            Send(first,Phase.Ended,.58,first==8 ? -3 : 3);
            Send(7,Phase.Began,.6,0);
            Send(10-first,Phase.Moved,.8,0);
            driver.AdvanceTo(2);
            Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
            Assert.That(Pose.Valid,Is.False);
            Send(10-first,Phase.Ended,2.1,0);
            Send(7,Phase.Ended,2.2,0);
            Squeeze(2.3);
            driver.AdvanceTo(3);
            Assert.That(Session.Score,Is.EqualTo(1));
            Assert.That(zoom,Is.Zero);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void InterruptionsDoNotResumeOnOldTouches(int interruption)
        {
            Open();
            Squeeze();
            driver.AdvanceTo(.58);
            switch (interruption)
            {
                case 0: router.Handle(3,Phase.Began,At(0),.58,true); break;
                case 1: Send(3,Phase.Began,.58,0); break;
                case 2: input.ResetInput(); break;
                case 3: live.SelectZone("cheek"); break;
                case 4: router.SelectTool(ToolKind.Tissue); break;
                case 5: router.SetMode(GestureMode.Camera); break;
            }
            Both(Phase.Moved,.8,-3,3);
            driver.AdvanceTo(1.5);
            Assert.That((Part.Owner,Session.Score,zoom),Is.EqualTo((Owner.Target,0,0)));
            Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
            Assert.That(Pose.Valid,Is.False);
        }

        [TestCase(2)]
        [TestCase(3)]
        public void OnlyTheConfirmedOpeningCanStartTheTwoStages(int kind)
        {
            Open(Target(kind==2 ? Closed : Macro,Step(Tool.VidalNeedle),Step(Tool.Fingers)));
            Squeeze();
            driver.AdvanceTo(1.2);
            Assert.That(Pose.Valid,Is.True);
            Assert.That(Pose.Key,Is.Null);
            Assert.That((Part.Path,Part.Preload,Part.AccessB),Is.EqualTo((0d,0d,false)));
            Both(Phase.Ended,1.3,-3,3);
            Session.Timeline.Push(1.4,new Drive(Part.Key,Tool.VidalNeedle,action:ActionKind.Confirm));
            driver.AdvanceTo(1.4);
            Assert.That(Part.AccessB,Is.True);
            Squeeze(1.5);
            driver.AdvanceTo(2.05);
            Assert.That(Part.Path,Is.GreaterThan(0).And.LessThan(1));
            if (kind==3) Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
            driver.AdvanceTo(3);
            Assert.That((Part.Owner,Session.Score),Is.EqualTo((Owner.InFlight,1)));
        }

        [TestCase(5)]
        [TestCase(6)]
        [TestCase(9)]
        public void NeckOrTailSurvivesARegrip(int kind)
        {
            var shape = kind==5 ? Shape.Drop(.2,.1,.5,.4,.25) :
                kind==6 ? Shape.Funnel(.002,.1,.3,.1,.4,.4,.5,.001) :
                Shape.Filament(.001,.0002,.2,.4,.8,.5);
            Open(Target(shape,Step(Tool.Fingers,3)));
            Squeeze();
            double at = kind==5 ? .84 : kind==6 ? .73 : .72;
            Both(Phase.Ended,at,-3,3);
            driver.AdvanceTo(1);
            Assert.That(Part.Linked,Is.True);
            if (kind==6) Assert.That(Part.Path,Is.GreaterThanOrEqualTo(shape.Split).And.LessThan(1));
            else
            {
                Assert.That(Part.Path,Is.EqualTo(1));
                Assert.That(Part.Neck,Is.GreaterThan(0).And.LessThan(1));
            }
            Squeeze(1.1,true);
            driver.AdvanceTo(3);
            Assert.That((Part.Owner,Session.Score),Is.EqualTo((Owner.InFlight,1)));
            Assert.That(Session.Transitions.Count(t=>t.Event==EventKind.Detached),Is.EqualTo(1));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void RejectsCrossingRotationAndTooNarrowSpan(int mode)
        {
            Open();
            Both(Phase.Began,0,-4,4);
            if (mode==0) Both(Phase.Moved,.1,4,-4);
            if (mode==1)
            {
                Send(8,Phase.Moved,.1,0,-4);
                Send(2,Phase.Moved,.1,0,4);
            }
            if (mode==2) Both(Phase.Moved,.1,-2.8f,2.8f);
            Both(Phase.Moved,.2,-3,3);
            driver.AdvanceTo(1.5);
            Assert.That(Pose.Valid,Is.False);
            Assert.That((Part.Path,Part.Preload,Session.Score),Is.EqualTo((0d,0d,0)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CameraRequiresACompleteReleaseAndFreshPinch(bool buttonFirst)
        {
            Open();
            Squeeze();
            if (buttonFirst) router.Handle(7,Phase.Began,At(0),.83,true);
            Send(8,Phase.Ended,.83,-3);
            if (!buttonFirst) router.Handle(7,Phase.Began,At(0),.83,true);
            router.Handle(7,Phase.Ended,At(0),.84,true);
            router.SetMode(GestureMode.Camera,.84);
            Send(2,Phase.Moved,.85,0);
            Send(2,Phase.Ended,.9,0);
            driver.AdvanceTo(1);
            Assert.That((Part.Linked,Session.Score,zoom),Is.EqualTo((true,0,0)));
            Both(Phase.Began,1.1,-4,4);
            Both(Phase.Moved,1.3,-3,3);
            Assert.That(zoom,Is.Positive);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SingleTargetByDistanceThenId(bool reverse)
        {
            Placement Site(int id,float y)
            {
                var a = new Anchor(0,new Vector3(.5f-y/40,.25f+y/40,.25f));
                return new Placement(id,"nose",a,id,.0004f,version,Plug,new Route(id,Step(Tool.Fingers,3,at:a)));
            }
            var lower = Site(4,-.54f);
            var higher = Site(7,.54f);
            if (reverse) Open(lower,higher);
            else Open(higher,lower);
            Squeeze(0,reverse);
            driver.AdvanceTo(.6);
            Assert.That(Pose.Key?.Id,Is.EqualTo(4));
            driver.AdvanceTo(3);
            Both(Phase.Moved,3.2,-3,3,false,.54f);
            driver.AdvanceTo(5);
            Assert.That(Session.Score,Is.EqualTo(1));
            Assert.That(Session.Current.Parts.Single(p=>p.Key.Id==7).Path,Is.Zero);
        }

        [Test]
        public void FixedGainScalesSeparationAroundTheMovingMidpoint()
        {
            Open();
            driver.SetCorrection(Vector2.zero,.5f);
            Both(Phase.Began,0,-8,8);
            Both(Phase.Moved,.2,-6,6);
            driver.AdvanceTo(.58);
            Assert.That(Pose.Points[0].x,Is.EqualTo(-.013f).Within(1e-7));
            Assert.That(Pose.Points[1].x,Is.EqualTo(-.007f).Within(1e-7));
            Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
        }

        [Test]
        public void ASecondRealTouchCannotGrowOutOfUi()
        {
            Open();
            Send(8,Phase.Began,0,-4);
            router.Handle(2,Phase.Began,At(4),.02,true);
            Both(Phase.Moved,.2,-3,3);
            driver.AdvanceTo(1.5);
            Assert.That((Part.Path,Part.Preload),Is.EqualTo((0d,0d)));
            Assert.That(Pose.Valid,Is.False);
        }

        void Chin(bool active)
        {
            const string root = "Assets/Blackheads/Face/Variant02/";
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"ToolsProfile.asset");
            using var serialized = new SerializedObject(profile);
            surface.sharedMesh = (Mesh)serialized.FindProperty("mesh").objectReferenceValue;
            camera.aspect = .5625f;
            camera.orthographicSize = .032f;
            camera.transform.position = new Vector3(0,-.057f,-.116f);
            Physics.SyncTransforms();
            live = profile.CreateSession(surface,router);
            var hash = live.Layout.Support.SupportHash;
            Assert.That(hash,Is.EqualTo("a2cd8a9ea516e567523f7745ff4c45dc6e67e669e09152de00c1a2b15ba2fdd6"));
            if (active)
            {
                var t = ChinPoint(42);
                var a = new Anchor(t.Triangle,t.Weights);
                var p = t.Position;
                var u = Vector3.Cross(t.Normal,Vector3.up).normalized*.0004f;
                var v = Vector3.Cross(t.Normal,u);
                var area = new Footprint(a,new[]{new[]{p+u+v,p-u+v,p-u-v,p+u-v}},.0002f);
                var route = new Route(4,new RouteStep(Tool.Loop,0,3,camera,area,area));
                var site = new Placement(4,"chin",a,4,.0005f,hash,Plug,route);
                var result = profile.TryStart(surface,router,new[]{site},new ScrapeLimits(hash,.0008,.001,.5),0,this,ref live);
                Assert.That(result.Valid,Is.True,result.Reason);
            }
            Assert.That(live.SelectZone("chin"),Is.True);
            Bind();
        }

        NoseLayout.Target ChinPoint(int id) =>
            live.Zones.Single(z=>z.Id=="chin").ControlPoints.Single(t=>t.Id==id);

        void FaceTouch(int id,Phase phase,double at,Vector3 p) =>
            router.Handle(id,phase,camera.WorldToScreenPoint(p),at);

        [TestCase(8)]
        [TestCase(2)]
        public void RealChinBothEllipsesAndWindow(int first)
        {
            Chin(true);
            var a = ChinPoint(44).Position;
            var b = ChinPoint(43).Position;
            FaceTouch(2,Phase.Began,0,b);
            FaceTouch(8,Phase.Began,0,a);
            driver.AdvanceTo(0);
            Assert.That(Pose.Valid,Is.True,driver.Fingers.LastRejection);
            Assert.That(Pose.Key?.Id,Is.EqualTo(4));
            Assert.That(Pose.Points.Length,Is.EqualTo(51));
            Assert.That(Vector3.Distance(Pose.Points[0],a),Is.LessThan(1e-6));
            Assert.That(Vector3.Distance(Pose.Points[1],b),Is.LessThan(1e-6));
            Assert.That(Vector3.Distance(Pose.Center,ChinPoint(42).Position),Is.LessThan(.0001f));
            a.x += .0009f;
            b.x -= .0009f;
            FaceTouch(8,Phase.Moved,.2,a);
            FaceTouch(2,Phase.Moved,.2,b);
            driver.AdvanceTo(.6);
            Assert.That(Pose.Valid,Is.True,driver.Fingers.LastRejection);
            Assert.That(Part.Path,Is.GreaterThan(.1).And.LessThan(.8));
            FaceTouch(first,Phase.Ended,.61,first==8 ? a : b);
            driver.AdvanceTo(1);
            double saved = Part.Path;
            driver.AdvanceTo(3);
            Assert.That(Part.Path,Is.EqualTo(saved));
            Assert.That((Part.Owner,zoom),Is.EqualTo((Owner.Target,0)));
        }

        [TestCase(45)]
        [TestCase(46)]
        [TestCase(49)]
        [TestCase(0)]
        public void ChinGatesRequireBothPadsAndTheGap(int landmark)
        {
            Chin(false);
            Vector3 a,b;
            if (landmark==0)
            {
                // Both centres are on valid skin. The strip between them is excluded.
                a = new Vector3(-.011f,-.052f,0);
                b = new Vector3(.011f,-.052f,0);
            }
            else
            {
                a = ChinPoint(landmark).Position;
                b = a+Vector3.right*.008f;
                if (landmark==49)
                {
                    var q = Quaternion.AngleAxis(45,Vector3.right);
                    camera.transform.SetPositionAndRotation(a+q*Vector3.back*.116f,q);
                }
            }
            FaceTouch(8,Phase.Began,0,a);
            FaceTouch(2,Phase.Began,.01,b);
            driver.AdvanceTo(.1);
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Session.Transitions,Is.Empty);
        }

        [TestCase(30,false)]
        [TestCase(30,true)]
        [TestCase(60,false)]
        public void InputAndPresentationCanRunAtDifferentRates(int hz,bool extraFrames)
        {
            Open();
            for (int i=0;i<=hz/5;i++)
            {
                double at = (double)i/hz;
                float r = 4-(float)i/(hz/5);
                Both(i==0 ? Phase.Began : Phase.Moved,at,-r,r,i%2==0);
                driver.AdvanceTo(at+.002);
                if (extraFrames) driver.AdvanceTo(at+.018);
            }
            driver.AdvanceTo(.58);
            Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
            Send(8,Phase.Canceled,.831,-3);
            driver.AdvanceTo(1);
            Assert.That(Session.Score,Is.EqualTo(1));
        }

        [TestCase(30)]
        [TestCase(-45)]
        [TestCase(180)]
        public void RotationWithoutShorteningDoesNotBecomeAChordSqueeze(float degrees)
        {
            Open();
            Both(Phase.Began,0,-4,4);
            var d = Quaternion.AngleAxis(degrees,Vector3.forward)*Vector3.right*4;
            Send(8,Phase.Moved,12,-d.x,-d.y);
            Send(2,Phase.Moved,12,d.x,d.y);
            driver.AdvanceTo(13);
            Assert.That((Part.Path,Part.Preload,Session.Score),Is.EqualTo((0d,0d,0)));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void LossOfEitherSupportCannotFinishAnEarlierHold(int change)
        {
            Open();
            Squeeze();
            driver.AdvanceTo(.58);
            if (change==0) surface.enabled = false;
            if (change==1) camera.orthographicSize *= 2;
            if (change==2) camera.transform.localPosition += Vector3.right*.04f;
            if (change==3) surface.gameObject.SetActive(false);
            driver.AdvanceTo(1.5);
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
            Assert.That(Session.Score,Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReleasingDuringTheMeasuredMovementPreservesItsPrefix(bool cancel)
        {
            Open();
            Both(Phase.Began,0,-4,4);
            Send(8,Phase.Moved,1.16,-3);
            Send(2,Phase.Ended,1.16,3);
            if (cancel) Send(2,Phase.Canceled,1.16,3);
            driver.AdvanceTo(2);
            Assert.That(Part.Path,Is.EqualTo(.7).Within(1e-6));
            Assert.That(Session.Score,Is.Zero);
        }

        [Test]
        public void NoAutomaticTransferWhenShiftingOutOfTheWindow()
        {
            Open();
            Squeeze();
            driver.AdvanceTo(.42);
            double u = Part.Path;
            Both(Phase.Moved,.5,-3,3,false,2);
            driver.AdvanceTo(.55);
            Assert.That(Part.Path,Is.InRange(u,u+.08));
            double saved = Part.Path;
            Both(Phase.Moved,.8,-3,3);
            driver.AdvanceTo(3);
            Assert.That(Part.Path,Is.EqualTo(saved));
            Assert.That(Part.Linked,Is.True);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void BothMeasurementsSurviveAnEarlyEndInTheSameBatch(int kind)
        {
            Open();
            Both(Phase.Began,0,-4,4);
            if (kind==1) router.Handle(7,Phase.Began,At(0),1.16,true);
            Send(2,kind==0 ? Phase.Ended : Phase.Moved,1.16,3);
            if (kind==2) router.Handle(7,Phase.Began,At(0),1.16,true);
            Send(8,Phase.Moved,1.16,-3);
            driver.AdvanceTo(2);
            Assert.That(Part.Path,Is.EqualTo(.7).Within(1e-6));
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Session.Score,Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PairStartsAtBothFinalPositionsOnTheBeganStamp(bool firstMovesLate)
        {
            Open();
            Send(8,Phase.Began,0,-4);
            if (!firstMovesLate) Send(8,Phase.Moved,.1,-3);
            Send(2,Phase.Began,.1,4);
            if (firstMovesLate) Send(8,Phase.Moved,.1,-3);
            driver.AdvanceTo(8);
            Assert.That((Part.Path,Part.Preload,Session.Score),Is.EqualTo((0d,0d,0)));
            Assert.That(Pose.Valid,Is.True);
            Assert.That(Pose.Factors[0],Is.Zero);
        }

        [Test]
        public void SuccessfulReleaseImmediatelyClosesThePublishedPair()
        {
            Open();
            Squeeze();
            int wrong = 0;
            driver.Posed += p => { if (!Part.Linked && p.Valid && p.Key.HasValue) wrong++; };
            driver.AdvanceTo(.83);
            Assert.That(Part.Owner,Is.EqualTo(Owner.InFlight));
            Assert.That(wrong,Is.Zero);
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Pose.Key,Is.Null);
            driver.AdvanceTo(1);
            Assert.That(driver.Fingers.LastRejection,Is.Null);
        }

        [Test]
        public void FallingThroughTheDropThresholdUsesOnlyTheTimeAboveIt()
        {
            Open(Target(Shape.Drop(.2,.1,.5,.4,.25),Step(Tool.Fingers)));
            Both(Phase.Began,0,-4,4);
            Both(Phase.Moved,.2,-3.75f,3.75f);
            driver.AdvanceTo(2.2);
            double u = Part.Path;
            Assert.That(u,Is.Positive);
            Both(Phase.Moved,3.2,-3.875f,3.875f);
            driver.AdvanceTo(3.2);
            // p = .25 -> .125. Only .4s contribute a triangle of area .0125.
            Assert.That(Part.Path-u,Is.EqualTo(.025).Within(1e-6));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AnotherGameTouchCancelsAnEndAtTheSameStamp(bool thirdFirst)
        {
            Open();
            Squeeze();
            if (thirdFirst) Send(7,Phase.Began,.83,0);
            Send(8,Phase.Ended,.83,-3);
            if (!thirdFirst) Send(7,Phase.Began,.83,0);
            driver.AdvanceTo(1);
            Assert.That((Part.Linked,Session.Score),Is.EqualTo((true,0)));
        }

        [Test]
        public void PassiveUiDoesNotPressButCountsTowardsTheReleaseBarrier()
        {
            Open();
            Squeeze();
            router.BeginPassiveTouch(3,.3);
            Both(Phase.Ended,.58,-3,3);
            Squeeze(.7);
            driver.AdvanceTo(2);
            Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
            Assert.That(zoom,Is.Zero);
            Both(Phase.Ended,2.1,-3,3);
            Send(3,Phase.Ended,2.2,0);
            Squeeze(2.3);
            driver.AdvanceTo(3);
            Assert.That(Session.Score,Is.EqualTo(1));
        }

        [TestCase(1f)]
        [TestCase(2f)]
        public void ActualGainIsFrozenAndRecordedForWidePairs(float scale)
        {
            var result = Start(Target(Plug,Step(Tool.Fingers)));
            Assert.That(result.Valid,Is.True,result.Reason);
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            var log = new EpisodeLog(Session,"pair","K7","test");
            input.Capture = log;
            try
            {
                if (scale>1) driver.SetCorrection(Vector2.zero,scale);
                float r = scale>1 ? 4 : 8;
                var offset = scale>1 ? Vector2.zero : LoopContact.Offset(camera.pixelRect,Screen.dpi);
                void Down(int id,Phase phase,double t,float x) => router.Handle(id,phase,At(x)-offset,t);
                Down(8,Phase.Began,0,-r);
                Down(2,Phase.Began,0,r);
                driver.AdvanceTo(0);
                Assert.That(driver.View.Gain,Is.EqualTo(4/r).Within(1e-5));
                Down(2,Phase.Moved,.2,.75f*r);
                Down(8,Phase.Moved,.2,-.75f*r);
                driver.AdvanceTo(.58);
                Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
                Assert.That(driver.View.Gain,Is.EqualTo(4/r).Within(1e-5));
            }
            finally
            {
                input.Capture = null;
                log.Dispose();
            }
            try
            {
                var lines = System.IO.File.ReadAllLines(log.FilePath);
                Assert.That(lines.Any(s=>s.Contains("\"type\":\"correction\"") &&
                    Mathf.Abs(JsonUtility.FromJson<Correction>(s).gain-(scale>1 ? 1 : .5f))<1e-5f),Is.True);
            }
            finally { System.IO.File.Delete(log.FilePath); }
        }

        [System.Serializable]
        sealed class Correction { public float gain = 0; }

        [Test]
        public void ObliqueMovementCannotJumpASingleExcludedTexel()
        {
            // A 1.1 mm sweep projects to less than .1 mm in this view.
            // Neither endpoint covers the texel near the leftmost point.
            var mesh = surface.sharedMesh;
            var geometry = new NoseLayout.Surface(mesh);
            var header = new SurfaceHeader("m","z","c",geometry.Fingerprint(),"42",new[]{"nose"},new[]{0});
            var gates = new byte[]{1,0};
            const int size = 2000;
            var bits = new byte[size*size/8];
            int index = size*500+202;
            bits[index/8] = (byte)(1<<(index%8));
            var all = new CoveragePlane(2,2,new byte[]{15});
            var data = SurfacePackage.Encode(header,gates,new[]{-1,-1,-1},all,all,new CoveragePlane(size,size,bits));
            Assert.That(SurfacePackage.TryOpen(mesh,header,data,gates,out var package).Valid,Is.True);
            var site = new Placement(4,"nose",Tip,4,.0005f,package.SupportHash,Plug);
            var bindings = new[]{site.Binding};
            var layout = new NoseLayout(mesh,geometry,bindings,"42",package,
                new[]{site.Definition(limits)},new[]{site.RadiusM});
            var zones = new[]{new CharacterSession.Zone("nose",null,new NoseLayout.Target[0],bindings)};
            live = new CharacterSession(layout,router,zones,"m","z","c");
            var q = Quaternion.AngleAxis(85,Vector3.right);
            camera.transform.SetPositionAndRotation(new Vector3(-.01f,-.01f,0)+q*Vector3.back*.1f,q);
            Bind();
            Both(Phase.Began,0,-4,4,false,-.55f);
            driver.AdvanceTo(0);
            Assert.That(Pose.Valid,Is.True);
            Both(Phase.Moved,.2,-4,4,false,.55f);
            driver.AdvanceTo(.3);
            Assert.That(Pose.Valid,Is.False);
            Assert.That(Part.Path,Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WideGrabKeepsItsGainWhenTheFirstEventIsAnEnd(bool early)
        {
            Assert.That(Start(Target(Plug,Step(Tool.Fingers))).Valid,Is.True);
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            var offset = LoopContact.Offset(camera.pixelRect,Screen.dpi);
            router.Handle(8,Phase.Began,At(-8)-offset,0);
            router.Handle(2,Phase.Began,At(8)-offset,0);
            if (!early) router.Handle(8,Phase.Moved,At(-6)-offset,1.16);
            router.Handle(2,Phase.Ended,At(6)-offset,1.16);
            if (early) router.Handle(8,Phase.Moved,At(-6)-offset,1.16);
            driver.AdvanceTo(2);
            Assert.That(Part.Path,Is.EqualTo(.7).Within(1e-6));
        }

        [Test]
        public void ABackgroundFilamentHasOnlyTheTwoSurfaceMarks()
        {
            Open(new Placement(9,"nose",Tip,4,.0005f,version));
            int drives = 0;
            Session.Timeline.DriveRecorded += _ => drives++;
            Squeeze();
            driver.AdvanceTo(3);
            Assert.That(Pose.Valid,Is.True);
            Assert.That(Pose.Key,Is.Null);
            Assert.That(Pose.Factors.Take(2),Is.All.EqualTo(1));
            Assert.That((Session.Score,drives),Is.EqualTo((0,0)));
        }

        [Test]
        public void APartialMacroShoulderKeepsAccessAcrossZones()
        {
            Open(Target(Macro,Step(Tool.VidalNeedle),Step(Tool.Fingers)));
            Session.Timeline.Push(.01,new Drive(Part.Key,Tool.VidalNeedle,action:ActionKind.Confirm));
            driver.AdvanceTo(.01);
            Squeeze(.1);
            driver.AdvanceTo(.65);
            Assert.That(Part.Path,Is.EqualTo(.5).Within(1e-6));
            Assert.That(Part.Preload,Is.Positive);
            live.SelectZone("cheek");
            driver.AdvanceTo(.7);
            Assert.That(Part.Preload,Is.Zero);
            Assert.That(Part.AccessB,Is.True);
            live.SelectZone("nose");
            Both(Phase.Ended,.8,-3,3);
            Squeeze(.9,true);
            driver.AdvanceTo(2);
            Assert.That((Part.Owner,Session.Score),Is.EqualTo((Owner.InFlight,1)));
        }

        [Test]
        public void ReleaseDuringPressureDecayHasAnAnalyticalTime()
        {
            Open();
            Squeeze();
            driver.AdvanceTo(.8);
            // 30 ms of full pressure remain. A short linear decay has p(t)=1-1.25t.
            Both(Phase.Moved,.9,-3.125f,3.125f);
            driver.AdvanceTo(.85);
            Assert.That(Session.Score,Is.EqualTo(1));
            driver.AdvanceTo(1);
            double exit = .8+(1-System.Math.Sqrt(1-2*1.25*.03))/1.25;
            Assert.That(Session.Transitions.Single(t=>t.Event==EventKind.Detached).At,Is.EqualTo(exit).Within(1e-8));
        }

        [System.Serializable]
        sealed class RecordedLoad
        {
            public double FallSeconds = 0;
            public double inputAt = 0;
        }

        [Test]
        public void ReplayReceivesTheMeasuredFallTime()
        {
            Open();
            using var log = new EpisodeLog(Session,"release","K7","test");
            try
            {
                Squeeze();
                driver.AdvanceTo(.8);
                Both(Phase.Moved,.9,-3.125f,3.125f);
                driver.AdvanceTo(1);
                log.Dispose();
                var loads = System.IO.File.ReadLines(log.FilePath)
                    .Where(line=>line.Contains("\"type\":\"drive\""))
                    .Select(line=>JsonUtility.FromJson<RecordedLoad>(line));
                Assert.That(loads.Any(d=>System.Math.Abs(d.inputAt-.8)<1e-8 &&
                    System.Math.Abs(d.FallSeconds-.8)<1e-6),Is.True);
            }
            finally
            {
                log.Dispose();
                System.IO.File.Delete(log.FilePath);
            }
        }

        [Test]
        public void NarrowingAnAlreadyClosedWindowStopsAtTheStartOfTheMovement()
        {
            Open();
            Squeeze();
            driver.AdvanceTo(.82);
            Both(Phase.Moved,.84,-2.99f,2.99f);
            driver.AdvanceTo(1);
            Assert.That((Part.Linked,Session.Score),Is.EqualTo((true,0)));
            Assert.That(Part.Path,Is.EqualTo(.98).Within(1e-6));
        }

        [Test]
        public void MeasureTheValidPartUpToTheMinimumSpan()
        {
            Open();
            Both(Phase.Began,0,-4,4);
            Both(Phase.Moved,.2,-3.05f,3.05f);
            driver.AdvanceTo(.6);
            Both(Phase.Moved,.8,-2.95f,2.95f);
            driver.AdvanceTo(1);
            // .095 ramp + .38 hold + .0975 up to the boundary, less .23 preload.
            Assert.That(Part.Path,Is.EqualTo(.685).Within(1e-6));
            Assert.That(Pose.Valid,Is.False);
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void RotationAroundAStationaryPadDoesNotLoad(int side)
        {
            Open();
            Both(Phase.Began,0,-4+.1f*side,4+.1f*side,false,-.78f);
            var d = Quaternion.AngleAxis(24,Vector3.forward)*Vector3.right*8;
            Send(side==1 ? 2 : 8,Phase.Moved,12,side*(-3.9f+d.x),-.78f+d.y);
            driver.AdvanceTo(13);
            Assert.That((Part.Path,Part.Preload,Session.Score),Is.EqualTo((0d,0d,0)));
        }

        [Test]
        public void ReprojectionAfterReleaseDoesNotCancelANewLoop()
        {
            Open();
            Squeeze();
            driver.AdvanceTo(.58);
            Both(Phase.Ended,.59,-3,3);
            router.SelectTool(ToolKind.Loop,.60);
            camera.orthographicSize *= .95f;
            Send(9,Phase.Began,.61,0);
            driver.AdvanceTo(.64);
            Assert.That((Pose.Tool,Pose.Valid),Is.EqualTo((Tool.Loop,true)));
            driver.AdvanceTo(2);
            Assert.That(Session.Score,Is.EqualTo(1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void StaggeredSamplesFollowBothRecordedPaths(bool reverse)
        {
            Open();
            Both(Phase.Began,0,-4,4,reverse);
            Send(reverse ? 2 : 8,Phase.Moved,.2,reverse ? 3 : -3);
            Send(reverse ? 8 : 2,Phase.Moved,.200001,reverse ? -3 : 3);
            driver.AdvanceTo(.58);
            Assert.That(Part.Path,Is.EqualTo(.5).Within(.00001));
        }

        [Test]
        public void ObliqueRotationDoesNotShortenTheSurfaceSpan()
        {
            Open();
            var q = Quaternion.AngleAxis(60,Vector3.right);
            camera.transform.SetPositionAndRotation(new Vector3(-.01f,-.01f,0)+q*Vector3.back*.1f,q);
            Both(Phase.Began,0,-4,4);
            var d = Quaternion.AngleAxis(30,Vector3.forward)*Vector3.right*4;
            Send(8,Phase.Moved,12,-d.x,-d.y);
            Send(2,Phase.Moved,12,d.x,d.y);
            driver.AdvanceTo(13);
            Assert.That(Pose.Valid,Is.True);
            Assert.That((Part.Path,Part.Preload,Session.Score),Is.EqualTo((0d,0d,0)));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void PresentationCannotChangeTheOutcomeOfASideSlip(int fps)
        {
            Open();
            Squeeze();
            const double move = .547165;
            driver.AdvanceTo(move);
            Both(Phase.Moved,move+.5,-3,3,false,.9f);
            Send(8,Phase.Canceled,move+.5,-3,.9f);
            for (int i=1;i<fps*.5;i++) driver.AdvanceTo(move+(double)i/fps);
            driver.AdvanceTo(1.1);
            Assert.That((Part.Linked,Session.Score),Is.EqualTo((true,0)));
            Assert.That(Part.Path,Is.InRange(.9992,.9994));
        }

        [Test]
        public void PresentationClipsAtLossInsideTheFirstMeasuredStep()
        {
            Open();
            Both(Phase.Began,0,-4,4);
            Both(Phase.Moved,.2,-3.05f,3.05f);
            driver.AdvanceTo(.6);
            Both(Phase.Moved,.8,-2.95f,2.95f);
            driver.AdvanceTo(.68);
            Assert.That(Pose.Valid,Is.True);
            driver.AdvanceTo(.72);
            Assert.That(Part.Path,Is.EqualTo(.685).Within(1e-6));
            Assert.That(Pose.Valid,Is.False);
            driver.AdvanceTo(1);
            Assert.That(Part.Path,Is.EqualTo(.685).Within(1e-6));
        }
    }
}
#endif
