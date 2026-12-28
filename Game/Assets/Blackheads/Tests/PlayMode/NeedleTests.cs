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
    public sealed class NeedleTests : RouteFixture
    {
        GestureInput input;
        ToolDriver driver;
        readonly List<ToolPose> poses = new();
        LoopSession Session => live.Loop;
        PartState Part(int id = 5) => Session.Current.Parts.Single(p => p.Key.Id == id);

        [SetUp]
        public void Input()
        {
            poses.Clear();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input = Object.Instantiate(prefab).GetComponent<GestureInput>();
            driver = input.GetComponent<ToolDriver>();
            router = input.Router;
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.VidalNeedle);
            driver.Posed += poses.Add;
        }

        [TearDown]
        public void Cleanup() => Object.DestroyImmediate(input.gameObject);

        Placement Dome(int id = 5, float x = 0, bool macro = false, Tool next = Tool.Loop, float radius = .0006f)
        {
            var a = new Anchor(0, new Vector3(.5f-x/40,.25f,.25f+x/40));
            return new Placement(id,"nose",a,id,radius,version,macro ? Macro : Closed,
                new Route(id,Step(Tool.VidalNeedle,at:a),Step(next,at:a)));
        }

        void Open(params Placement[] sites)
        {
            var result = Start(sites);
            Assert.That(result.Valid,Is.True,result.Reason);
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            driver.SetCorrection(Vector2.zero,1);
        }

        Vector2 Pixel(float x) => camera.WorldToScreenPoint(new Vector3(x-10,-10,0)*.001f);
        void Send(Phase phase, double at, float x = 0) => router.Handle(1,phase,Pixel(x),at);

        void Unmoved(PartState start)
        {
            var part = Part(start.Key.Id);
            Assert.That(part.Volume,Is.EqualTo(start.Volume));
            Assert.That(part.Linked && !part.ShoulderPassed,Is.True);
            Assert.That(part.Path + part.Preload,Is.Zero);
            Assert.That((Session.Score,Session.CollectedCount,Session.LooseCount),Is.EqualTo((0,0,0)));
            Assert.That(Session.Transitions.Any(t => t.Event is EventKind.Detached or EventKind.Collected),Is.False);
        }

        [Test]
        public void ConfirmOnlyOnValidEnd()
        {
            var access = new List<bool>();
            foreach (double cancel in new[] { .34,.35,.36 })
            {
                Open(Dome(),Dome(6,2,true,Tool.Fingers));
                var before = Part();
                Send(Phase.Began,0,-1);
                Send(Phase.Moved,.1);
                if (cancel < .35) Send(Phase.Canceled,cancel);
                Send(Phase.Ended,.35);
                if (cancel >= .35) Send(Phase.Canceled,cancel);
                driver.AdvanceTo(.4);
                access.Add(Part().AccessB);
                Assert.That(Part(6).AccessB,Is.False);
                Unmoved(before);
                driver.Unbind();
            }
            CollectionAssert.AreEqual(new[] { false,false,true },access);
        }

        [TestCase(.199999999,false)]
        [TestCase(.2,true)]
        [TestCase(.200000001,true)]
        public void EndIncludesExactThreshold(double duration, bool expected)
        {
            Open(Dome());
            Send(Phase.Began,.1);
            Send(Phase.Ended,.1+duration);
            driver.AdvanceTo(.5);
            Assert.That(Part().AccessB,Is.EqualTo(expected));
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void PreviewBeforeReleaseAndOneEventOnReturn(int fps)
        {
            Open(Dome());
            var before = Part();
            var cues = new List<Feedback>();
            Session.FeedbackRequested += cues.Add;
            Session.SoundEnabled = fps != 30;
            Send(Phase.Began,0,-1);
            Send(Phase.Moved,.1);
            if (fps > 0)
                for (int i = 1; i < fps*.15; i++) driver.AdvanceTo((double)i/fps);
            driver.AdvanceTo(.15);
            Assert.That(poses.Last().Factors[1],Is.EqualTo(.15625).Within(1e-5));
            driver.AdvanceTo(.2);
            var pose = poses.Last();
            Assert.That(pose.Valid && pose.Key.Equals(before.Key),Is.True);
            Assert.That(pose.Factors[1],Is.EqualTo(.5).Within(1e-5));
            Assert.That(Vector3.Dot(pose.Points[0]-pose.Center,pose.Normal),Is.Positive);
            driver.AdvanceTo(.3);
            Assert.That(poses.Last().Factors[1],Is.EqualTo(1));
            Assert.That(Part().AccessB,Is.False);
            Send(Phase.Ended,.35);
            driver.AdvanceTo(.35);
            Assert.That(poses.Last().Valid,Is.False);
            Assert.That(Part().AccessB,Is.True);
            Assert.That(live.SelectZone("cheek") && live.SelectZone("nose"),Is.True);
            router.SelectTool(ToolKind.Loop);
            router.SelectTool(ToolKind.VidalNeedle);
            Send(Phase.Began,.5);
            Send(Phase.Ended,.9);
            driver.AdvanceTo(1);
            Assert.That(Part().AccessB,Is.True);
            var change = Session.Transitions.Single(t => t.Event == EventKind.AccessConfirmed);
            Assert.That((change.Key,change.At),Is.EqualTo((before.Key,.35)));
            if (fps == 30) Assert.That(cues,Is.Empty);
            else
            {
                var cue = cues.Single();
                Assert.That((cue.At,cue.Cue,cue.Haptic),Is.EqualTo((.35,CueKind.Access,false)));
            }
            Unmoved(before);
        }

        [TestCase(true,0,5)]
        [TestCase(false,0,5)]
        [TestCase(false,.03f,7)]
        public void NearestThenLowestId(bool reverse, float x, int expected)
        {
            var a = Dome(5,-.36f,radius:.00025f);
            var b = Dome(7,.36f,radius:.00025f);
            Open(reverse ? new[] { b,a } : new[] { a,b });
            Send(Phase.Began,.01,x);
            Send(Phase.Ended,.31,x);
            driver.AdvanceTo(.31);
            Assert.That(Session.Transitions.Single().Key.Id,Is.EqualTo(expected));
        }

        [TestCase(false,Tool.Loop)]
        [TestCase(false,Tool.Fingers)]
        [TestCase(true,Tool.Fingers)]
        public void OnlyProvenContinuationMovesTheDome(bool macro, Tool tool)
        {
            Open(Dome(macro:macro,next:tool));
            var before = Part();
            void Load(Tool next, double at)
            {
                Session.Timeline.Push(at,new Drive(before.Key,next,p:1));
                Session.Timeline.Push(at+.45,new Drive(before.Key,next,action:ActionKind.Release));
                driver.AdvanceTo(at+.45);
            }
            Load(tool,.01);
            Unmoved(before);
            Send(Phase.Began,.5,-.12f);
            Send(Phase.Moved,.9,.12f);
            Send(Phase.Ended,1,.12f);
            driver.AdvanceTo(1);
            Assert.That(Part().AccessB,Is.True);
            Unmoved(before);
            if (macro)
            {
                Load(Tool.Loop,1.1);
                Unmoved(before);
            }
            Load(tool,2);
            Assert.That(Part().Path,Is.Positive);
        }

        [TestCase(.39f,.53f,true)]
        [TestCase(.44f,.44f,false)]
        [TestCase(.39f,.56f,false)]
        public void MustEnterBeforeUsingOuterTolerance(float start, float end, bool access)
        {
            Open(Dome(macro:true,next:Tool.Fingers,radius:.0015f));
            Send(Phase.Began,0,start);
            Send(Phase.Ended,.4,end);
            driver.AdvanceTo(.4);
            Assert.That(Part().AccessB,Is.EqualTo(access));
        }

        [TestCase(.48,false)]
        [TestCase(.51,true)]
        public void ANewFastMovementResetsOnlyTheClock(double end, bool access)
        {
            Open(Dome());
            Send(Phase.Began,0);
            driver.AdvanceTo(.29);
            Send(Phase.Moved,.30,.34f);
            driver.AdvanceTo(.30);
            Assert.That(poses.Last().Factors[1],Is.Zero);
            Send(Phase.Ended,end,.34f);
            driver.AdvanceTo(end);
            Assert.That(Part().AccessB,Is.EqualTo(access));
        }

        [TestCase("pass")]
        [TestCase("leave")]
        [TestCase("neighbor")]
        [TestCase("ui")]
        [TestCase("second")]
        [TestCase("buttonFirst")]
        [TestCase("buttonLast")]
        [TestCase("zone")]
        [TestCase("view")]
        [TestCase("gap")]
        [TestCase("outside")]
        [TestCase("hidden")]
        public void LossRequiresFreshBegan(string loss)
        {
            Open(Dome(),Dome(6,2));
            Send(Phase.Began,.01,loss == "pass" ? -1 : 0);
            driver.AdvanceTo(.24);
            switch (loss)
            {
                case "pass": Send(Phase.Moved,.25,1); break;
                case "leave": Send(Phase.Moved,.25,.6f); break;
                case "neighbor": Send(Phase.Moved,.25,2); break;
                case "ui": router.Handle(1,Phase.Moved,Pixel(0),.25,true); break;
                case "second": router.Handle(2,Phase.Began,Pixel(0),.25); break;
                case "buttonFirst": router.Handle(2,Phase.Began,Vector2.zero,.8,true); break;
                case "zone": live.SelectZone("cheek"); live.SelectZone("nose"); break;
                case "gap": driver.HistoryLost(.25); break;
                case "outside": router.Handle(1,Phase.Moved,camera.pixelRect.max+Vector2.one,.25); break;
                case "hidden":
                    surface.enabled = false;
                    driver.AdvanceTo(.25);
                    surface.enabled = true;
                    break;
            }
            Send(Phase.Ended,.8,loss == "neighbor" ? 2 : 0);
            if (loss == "buttonLast") router.Handle(2,Phase.Began,Vector2.zero,.8,true);
            if (loss == "view") camera.orthographicSize *= 1.01f;
            driver.AdvanceTo(.8);
            Assert.That(Session.Transitions,Is.Empty);
            Assert.That(poses.Last().Valid,Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void OnlyClosedTargetsCanBeSelected(bool grain)
        {
            var shape = grain ? Shape.Grain(true,System.Numerics.Vector3.One*.0001f,
                System.Numerics.Vector2.One*.001f,.1,.1,.3) : Plug;
            Open(new Placement(grain ? 8 : 4,"nose",Tip,1,.0005f,version,shape,
                new Route(grain ? 8 : 4,Step(Tool.Loop))));
            Send(Phase.Began,.01);
            Send(Phase.Ended,.4);
            driver.AdvanceTo(.4);
            Assert.That(Part(grain ? 8 : 4).Kind,Is.EqualTo(grain ? 4 : 1));
            Assert.That(poses.Any(p => p.Key.HasValue),Is.False);
            Assert.That(Session.Transitions,Is.Empty);
        }

        [Test]
        public void ARouteInSourceDataIsNotAProof()
        {
            var site = Dome();
            Assert.That(Start(site).Valid,Is.True);
            live = live.WithPlacements(new[] { site },new[] { site.Definition(limits) });
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            driver.SetCorrection(Vector2.zero,1);
            Send(Phase.Began,.01);
            Send(Phase.Ended,.4);
            driver.AdvanceTo(.4);
            Assert.That(poses.Any(p => p.Key.HasValue),Is.False);
            Assert.That(Part().AccessB,Is.False);
        }

        protected override CoveragePlane Exclusion
        {
            get
            {
                var bits = new byte[400*400/8];
                const int cell = 100*400+135; // x=3.5 mm, between the centre and the rim.
                bits[cell/8] |= (byte)(1 << (cell%8));
                return new CoveragePlane(400,400,bits);
            }
        }

        [Test]
        public void WholeDomeMustBeVisibleEvenWhenThePointerIsClear()
        {
            Open(Dome(x:3,radius:.0008f));
            Send(Phase.Began,.01,3);
            Send(Phase.Ended,.4,3);
            driver.AdvanceTo(.4);
            Assert.That(poses.Any(p => p.Key.HasValue),Is.False);
            Assert.That(Part().AccessB,Is.False);
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void SlowEntryBetweenSamplesCountsOnlyInsideTime(int fps)
        {
            Open(Dome());
            Send(Phase.Began,0,-.55f);
            Send(Phase.Moved,.3,-.25f); // exactly 1 mm/s, crosses rIn at .15
            Send(Phase.Ended,.36,-.25f);
            if (fps != 0)
                for (int i = 1; i < fps*.25; i++) driver.AdvanceTo((double)i/fps);
            driver.AdvanceTo(.25);
            Assert.That(poses.Last().Factors[1],Is.EqualTo(.5f).Within(.0001));
            driver.AdvanceTo(.36);
            Assert.That(Part().AccessB,Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ABlockedTipOrForeignGripCancelsWithoutRetargeting(bool atRelease)
        {
            Open(Dome());
            Send(Phase.Began,.01);
            driver.AdvanceTo(.25);
            Assert.That(poses.Last().Key.HasValue,Is.True);
            driver.NeedleClear = _ => false;
            if (!atRelease)
            {
                driver.AdvanceTo(.26);
                driver.NeedleClear = null;
            }
            Send(Phase.Ended,.6);
            driver.AdvanceTo(.6);
            Assert.That(Part().AccessB,Is.False);
        }

        [Test]
        public void TouchIdAfterPauseCannotInheritPreview()
        {
            Open(Dome());
            Send(Phase.Began,.01);
            driver.AdvanceTo(.3);
            router.Reset(.31);
            Send(Phase.Moved,.32);
            Send(Phase.Began,.4);
            Send(Phase.Ended,.5);
            driver.AdvanceTo(.5);
            Assert.That(Part().AccessB,Is.False);
            Send(Phase.Began,.6);
            Send(Phase.Ended,.8);
            driver.AdvanceTo(.8);
            Assert.That(Part().AccessB,Is.True);
        }

        [Test]
        public void EndRechecksMotionAfterAFullHold()
        {
            Open(Dome());
            Send(Phase.Began,0);
            driver.AdvanceTo(.29);
            Send(Phase.Ended,.3,.38f);
            driver.AdvanceTo(.3);
            Assert.That(Part().AccessB,Is.False);
        }

        [Test]
        public void RealFingerUsesFrozenCorrection()
        {
            Assert.That(Start(Dome()).Valid,Is.True);
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            var pixel = Pixel(0)-LoopContact.Offset(camera.pixelRect,Screen.dpi);
            router.Handle(1,Phase.Began,pixel,.01);
            router.Handle(1,Phase.Ended,pixel,.31);
            driver.AdvanceTo(.31);
            Assert.That(Part().AccessB,Is.True);
        }

        [Test]
        public void LoopAfterAccessUsesAFreshContactOnTheSameId()
        {
            Open(Dome(),Dome(6,-3));
            router.SelectTool(ToolKind.Loop);
            Send(Phase.Began,.01);
            Send(Phase.Ended,1.3);
            driver.AdvanceTo(1.3);
            Assert.That(Part().Path+Part().Preload,Is.Zero);
            router.SelectTool(ToolKind.VidalNeedle);
            Send(Phase.Began,1.4);
            Send(Phase.Ended,1.7);
            driver.AdvanceTo(1.7);
            Assert.That(Part().AccessB,Is.True);
            Assert.That(live.SelectZone("cheek") && live.SelectZone("nose"),Is.True);
            router.SelectTool(ToolKind.Loop);
            Send(Phase.Began,2);
            driver.AdvanceTo(3.2);
            Assert.That((Part().Owner,Session.Score),Is.EqualTo((Owner.InFlight,1)));
            Assert.That(Part(6).AccessB,Is.False);
            Assert.That(Part(6).Path,Is.Zero);
        }

        [Test]
        public void ButtonInsideTheDomeBetweenRadialSamplesPreventsRelease()
        {
            camera.transform.localPosition = new Vector3(-.01f,-.01f,-.1f);
            camera.orthographicSize = .004f;
            Open(Dome(radius:.0012f));
            Send(Phase.Began,.01);
            driver.AdvanceTo(.25);
            Assert.That(poses.Last().Key.HasValue,Is.True);
            var overlay = new GameObject("Button",typeof(UnityEngine.UI.Image));
            var rect = (RectTransform)overlay.transform;
            rect.SetParent(input.GetComponentInChildren<Canvas>().transform,false);
            var point = camera.WorldToScreenPoint(new Vector3(-.0092f,-.00984f,0));
            rect.position = new Vector3(point.x,point.y,0);
            rect.sizeDelta = Vector2.one*2;
            Canvas.ForceUpdateCanvases();
            Assert.That(RectTransformUtility.RectangleContainsScreenPoint(rect,point),Is.True);
            Assert.That(overlay.GetComponent<UnityEngine.UI.Image>().Raycast(point,null),Is.True);
            Send(Phase.Ended,.31);
            driver.AdvanceTo(.31);
            Assert.That(Part().AccessB,Is.False);
        }

        [Test]
        public void FrameBoundaryDoesNotChangeTheViewOfAnAlreadyReleasedTouch()
        {
            Assert.That(Start(Dome()).Valid,Is.True);
            driver.Bind(input,live,surface,camera,live.Layout.Support);
            var pixel = Pixel(0)-LoopContact.Offset(camera.pixelRect,Screen.dpi);
            router.Handle(1,Phase.Began,pixel,.01);
            router.Handle(1,Phase.Ended,pixel,.31);
            router.Handle(-1,Phase.Began,Pixel(2),.4);
            driver.AdvanceTo(.42);
            Assert.That(Part().AccessB,Is.True);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void NeighborBaseEndsCaptureWithinOuterTolerance(bool reverse)
        {
            var a = Dome(5,-.36f,radius:.00025f);
            var b = Dome(7,.36f,radius:.00025f);
            Open(reverse ? new[] { b,a } : new[] { a,b });
            Send(Phase.Began,0,-.36f);
            Send(Phase.Ended,.70,.16f);
            driver.AdvanceTo(.70);
            Assert.That(Session.Transitions,Is.Empty);
            Assert.That(Part().AccessB || Part(7).AccessB,Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StationaryAcquisitionLocksOneKeyAndStartsANewClock(bool loseAgain)
        {
            Open(Dome(5,-.36f,radius:.00025f),Dome(7,.36f,radius:.00025f));
            driver.NeedleClear = _ => false;
            Send(Phase.Began,0);
            driver.AdvanceTo(0);
            Assert.That(poses.Last().Key.HasValue,Is.False);
            driver.NeedleClear = null;
            driver.AdvanceTo(.1);
            Assert.That(poses.Last().Key?.Id,Is.EqualTo(5));
            Assert.That(poses.Last().Factors[1],Is.Zero);
            if (loseAgain) driver.NeedleClear = pose => pose.Key?.Id == 7;
            driver.AdvanceTo(.35);
            if (loseAgain) Assert.That(poses.Last().Valid,Is.False);
            else Assert.That(poses.Last().Factors[1],Is.EqualTo(1));
            Send(Phase.Ended,.36);
            driver.AdvanceTo(.36);
            Assert.That(Part().AccessB,Is.EqualTo(!loseAgain));
            Assert.That(Part(7).AccessB,Is.False);
        }

        [TestCase(false,false)]
        [TestCase(false,true)]
        [TestCase(true,false)]
        public void GrazingEntryBetweenTwoOutsidePoints(bool moved, bool preview)
        {
            Open(Dome());
            Vector2 Point(float x) => camera.WorldToScreenPoint(new Vector3(x-10,.3995f-10,0)*.001f);
            router.Handle(1,Phase.Began,Point(-.039f),0);
            if (moved) router.Handle(1,Phase.Moved,Point(0),.35);
            router.Handle(1,Phase.Ended,Point(.039f),.70);
            if (preview)
            {
                driver.AdvanceTo(.35);
                Assert.That(poses.Last().Key?.Id,Is.EqualTo(5));
            }
            driver.AdvanceTo(.70);
            Assert.That(Part().AccessB,Is.True);
        }
    }
}
#endif
