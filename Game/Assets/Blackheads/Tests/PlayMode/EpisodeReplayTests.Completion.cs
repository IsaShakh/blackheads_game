#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using Blackheads.Session;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEngine;
using Tool = Blackheads.Session.ToolCode;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed partial class EpisodeReplayTests
    {
        void Filament()
        {
            Open("background-11-09-12",Site(Plug,x:5),Background(11),Background(9,-1),Background(12,1));
            Blade(0,-2,2,0,.60);
            Blade(.61,2,-2,0,.39);
            foreach(var site in placed.Where(p=>!p.Active)) Assert.Positive(SurfacePressure(site));
            Assert.AreEqual((0,0,1),Totals);
            var baseline=Part();
            Assert.IsTrue(baseline.Linked && baseline.Path==0);
            Open("neck",Site(Form(9)));
            Drive(Tool.Loop,0);
            Drive(Tool.Loop,.8,action:ActionKind.Release);
            To(.81);
            Assert.IsTrue(Part().Path==1 && Part().Linked);
            double retained=Part().Neck;
            Assert.That(retained,Is.InRange(.49,.51));
            To(1);
            Assert.AreEqual(retained,Part().Neck);
            Hold(Tool.Vacuum,Px(0),1.1,3);
            Assert.AreEqual((1,1,0),Totals);
            Assert.AreEqual(Owner.Reservoir,Part().Owner);
            Assert.AreEqual(ResidueKind.FaintFill,Part().Residue);
            Open("tray",Site(Shape.Filament(.001,.0003,.1,.001,.001,.4)));
            Blade(.01,-2,2,0);
            Blade(.2,2,-2,0);
            Assert.AreEqual((1,1,0),Totals);
            Assert.AreEqual(Owner.Tray,Part().Owner);
            Assert.AreEqual(ResidueKind.FaintFill,Part().Residue);
        }

        void Flake()
        {
            Open("against",Site(Form(10)));
            Blade(0,2,-2,0,.30);
            Assert.AreEqual(.2,Part().Path,1e-7);
            Blade(.5,-2,2,0);
            Assert.That(Part().Path,Is.InRange(.20000001,.999999));
            Select(Tool.Tweezers);
            Send(Phase.Began,.8,Px(-.55f));
            To(.8);
            Send(Phase.Moved,1,Px(-.55f));
            Send(Phase.Moved,1,Px(-.55f,1.5f));
            To(1.7);
            Assert.AreEqual((1,0,0),Totals);
            Send(Phase.Ended,1.8,Px(-.55f,1.5f));
            To(1.8);
            Assert.AreEqual(ResidueKind.Texture,Part().Residue);
            TakeSeat();
            Assert.AreEqual((1,1,0),Totals);
            Open("plate",Site(Shape.Flake(.2,.1,.001)));
            Blade(.5,-2,2,0);
            Assert.AreEqual(Owner.Tray,Part().Owner);
            Assert.AreEqual((1,1,0),Totals);
            Open("background-10",Background(10));
            Blade(.5,-2,2,0);
            Assert.Positive(SurfacePressure(placed.Single()));
            Assert.IsEmpty(Session.Transitions);
        }

        void TwoPointers()
        {
            foreach(bool reversed in new[]{false,true})
            {
                Open("pinch-"+reversed,Site(Plug));
                Select(Tool.Fingers);
                Send(Phase.Began,0,Px(0),8,true);
                Send(Phase.Moved,.1,Px(0));
                Send(Phase.Ended,.2,Px(0));
                To(.2);
                Assert.Zero(Part().Path);
                int zoom=0;
                router.Zoom+=_=>zoom++;
                router.SetMode(GestureMode.Camera,.25);
                Send(Phase.Began,.3,Px(-4));
                Send(Phase.Began,.3,Px(4),2);
                Send(Phase.Moved,.34,Px(5),2);
                router.SetMode(GestureMode.Tool,.35);
                Send(Phase.Ended,.4,Px(-4));
                Send(Phase.Ended,.4,Px(5),2);
                To(.41);
                Assert.Positive(zoom);
                Assert.Zero(Part().Path);
                Open("fingers-"+reversed,Site(Plug));
                Select(Tool.Fingers);
                Send(Phase.Began,0,Px(-4));
                Send(Phase.Began,0,Px(4),2);
                Send(Phase.Moved,.2,Px(-3));
                Send(Phase.Moved,.2,Px(3),2);
                To(.33);
                Assert.AreEqual(0,Part().Path,1e-6);
                To(.58);
                Assert.AreEqual(.5,Part().Path,1e-6);
                Send(Phase.Began,.6,Px(0,6),3,true);
                To(.6);
                var held=Part();
                foreach(int touch in reversed ? new[]{2,8,3} : new[]{8,2,3})
                    Send(Phase.Ended,.65,Px(0),touch);
                To(.7);
                Send(Phase.Began,.71,Px(-4));
                Send(Phase.Began,.71,Px(4),2);
                To(.75);
                Assert.IsTrue(driver.LastPose?.Valid==true);
                driver.Record(reversed ? "pause" : "focus-lost",.76);
                router.Reset(.76);
                Send(Phase.Moved,.8,Px(-3));
                Send(Phase.Moved,.8,Px(3),2);
                To(1);
                Assert.IsFalse(driver.LastPose?.Valid==true);
                Assert.AreEqual(held.Path,Part().Path);
                Open("translation-"+reversed,Site(Plug));
                Select(Tool.Fingers);
                Send(Phase.Began,0,Px(-4));
                Send(Phase.Began,0,Px(4),2);
                Send(Phase.Moved,.2,Px(-3));
                Send(Phase.Moved,.2,Px(5),2);
                To(1.5);
                Assert.Zero(Part().Path);
            }
        }

        void LastTarget()
        {
            foreach(var finish in new[]{"loop","blade","vacuum","tweezers","strip","hook","refused"})
            {
                Diagnostic(finish,4,finish is "hook" or "refused" ? Deep : Plug);
                foreach(var id in State.Parts.Select(p=>p.Key.Id).Where(id=>id!=4))
                    Drive(Tool.Spatula,.01,id,action:ActionKind.Cross);
                To(.1);
                Assert.AreEqual((21,21,1),Totals);
                int observed=-1,completed=0;
                Session.Completed+=_=>{ completed++; observed=Session.CollectedCount; };
                var old=Part().Key;
                LandingData previousSeat=default;
                var tip=TargetPx();
                if (finish is "hook" or "tweezers")
                {
                    Drive(Tool.Loop,.2);
                    Drive(Tool.Loop,.68,action:ActionKind.Release);
                    To(.8);
                }
                switch (finish)
                {
                    case "loop": Hold(Tool.Loop,tip,1,2.1); break;
                    case "tweezers":
                        Select(Tool.Tweezers);
                        Send(Phase.Began,1,tip);
                        To(1.2);
                        Send(Phase.Moved,1.21,tip+Vector2.up*(camera.pixelHeight*.002f/(2*camera.orthographicSize)));
                        To(2);
                        Assert.AreEqual(Owner.Jaws,Part().Owner);
                        break;
                    case "strip": Drive(Tool.Strip,1); To(2); break;
                    case "vacuum": Hold(Tool.Vacuum,tip,1,3); break;
                    default: Blade(1,-2,2,1); break;
                }
                if (finish=="refused")
                {
                    Assert.AreEqual((21,21,1),Totals);
                    Assert.Zero(completed);
                    continue;
                }
                bool direct=finish is not ("loop" or "tweezers");
                Assert.AreEqual(direct ? (22,22,0) : (22,21,0),Totals);
                Assert.AreEqual(1,completed);
                Assert.AreEqual(direct ? 22 : 21,observed);
                if (direct)
                {
                    CollectionAssert.AreEqual(new[]{EventKind.Detached,EventKind.Completed,EventKind.Collected},
                        Session.Transitions.Where(e=>e.Key.Id==4).Select(e=>e.Event));
                }
                else
                {
                    if (finish=="tweezers")
                    {
                        Send(Phase.Ended,2.1,tip+Vector2.up*(camera.pixelHeight*.002f/(2*camera.orthographicSize)));
                        To(2.2);
                    }
                    else
                    {
                        const string root="Assets/Blackheads/Face/Variant02/";
                        var shapes=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(root+"SkinShapes.json");
                        var profile=UnityEditor.AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"ToolsProfile.asset");
                        var catalog=profile.OpenSupported(surface,new GestureRouter());
                        var example=new FaceExamples("01",catalog,shapes,input.GetComponent<IFaceShapeSource>(),null);
                        var site=placed.Single(p=>p.Id==4);
                        var anchor=live.Layout.Support.Geometry.Resolve(site.Binding);
                        Assert.IsTrue(FaceLanding.TryLand(driver.Rest,driver,driver.Support,example,placed,site,anchor,old,now+.25));
                    }
                    previousSeat=Session.ScheduledLandings.Single();
                    TakeSeat();
                }
                Assert.AreEqual((22,22,0),Totals);
                var owner=Part().Owner;
                Hold(Tool.Loop,tip,4,5.1);
                Assert.AreEqual(owner,Part().Owner);
                Assert.AreEqual(1,completed);
                var next=Session.CreateRestarted();
                Assert.AreEqual((0,0,22),(next.Score,next.CollectedCount,next.RemainingCount));
                Assert.AreNotEqual(next.Current.Run,old.Run);
                Assert.IsFalse(next.TryRead(old,out _));
                if (!direct) Assert.IsFalse(next.TryLand(previousSeat));
            }
            Open("strip-empty-row",Site(Plug,y:-3));
            Select(Tool.Strip);
            Send(Phase.Began,.1,Px(0));
            Send(Phase.Ended,.2,Px(0));
            To(.2);
            Send(Phase.Began,1,Px(0,-7));
            To(1);
            Send(Phase.Moved,2.1,Px(0,15));
            To(2.1);
            Assert.AreEqual((1,1,0),Totals);
            Send(Phase.Moved,2.3,Px(0,19));
            Send(Phase.Ended,2.4,Px(0,19));
            To(2.4);
            Assert.AreEqual(Owner.Strip,Part().Owner);
            Assert.AreEqual(1,Session.Transitions.Count(t=>t.Event==EventKind.Completed));
        }

        void Mixed()
        {
            foreach(double delta in new[]{-.001,0,.001})
            {
                Open("mixed-"+delta,Site(Macro),Site(Plug,7,-5),Background(9,3));
                const double r=2.4;
                double end=r+Macro.Delay+Macro.FirstSeconds+Macro.SecondDelay+Macro.SecondSeconds;
                skipFrom=delta>0 ? end : end-1d/fps;
                Pierce();
                Assert.AreEqual((0,0,2),Totals);
                Hold(Tool.Loop,Px(-5),1,1.93);
                Assert.AreEqual((1,0,1),Totals);
                Land(Part(7).Key,2.2,-5);
                Select(Tool.Fingers);
                Send(Phase.Began,r-.1,Px(-4));
                Send(Phase.Began,r-.1,Px(4),2);
                Send(Phase.Moved,r+.1,Px(-3));
                Send(Phase.Moved,r+.1,Px(3),2);
                Send(Phase.Canceled,end+delta,Px(-3));
                Send(Phase.Ended,end+delta,Px(3),2);
                To(end+delta);
                if (delta<=0)
                {
                    Assert.AreEqual((1,0,1),Totals);
                    Assert.IsTrue(Part().AccessB && Part().ShoulderPassed && Part().Linked);
                    Assert.AreEqual(delta==0,Part().LimitPending);
                    Squeeze(end+.1,end+.45);
                }
                Assert.AreEqual((2,0,0),Totals);
                Land(Part().Key,end+.5);
                Wipe(Px(-5),end+.6);
                Wipe(Px(0),end+1.1);
                Assert.AreEqual((2,2,0),Totals);
                Assert.AreEqual(1,Session.Transitions.Count(t=>t.Event==EventKind.Completed));
            }
        }

        void Restart()
        {
            Open("empty",Background(4),Background(9,-1),Background(10,1),Background(11,2),Background(12,-2));
            Hold(Tool.Loop,Px(0),0,1);
            Assert.AreEqual((0,0,0),Totals);
            Assert.IsEmpty(Session.Transitions);
            var initial=live;
            Assert.IsFalse(Start(Target(Closed,Step(Tool.VidalNeedle))).Valid);
            Assert.AreSame(initial,live);
            Assert.IsEmpty(Session.Transitions);
            Open("valid",Site(Plug));
            Hold(Tool.Loop,Px(0),0,1);
            var old=Part().Key;
            Land(old,1.2);
            To(1.3);
            var landing=State.Landings.Single();
            Open("restart",Site(Plug));
            Assert.IsFalse(driver.Register(landing));
            Session.Timeline.Push(.01,new Drive(old,Tool.Loop,1));
            Send(Phase.Moved,.1,Px(0));
            To(1);
            Assert.AreEqual((0,0,1),Totals);
            Assert.Zero(Part().Path);
            Assert.IsEmpty(Session.Transitions);
        }
    }
}
#endif
