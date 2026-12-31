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
        void Wipe(Vector2 point,double at)
        {
            Hold(Tool.Tissue,point,at,at+.01);
            int count=Session.Transitions.Count;
            Hold(Tool.Tissue,point,at+.30,at+.31);
            Assert.AreEqual(count,Session.Transitions.Count);
        }

        void TakeSeat()
        {
            var landing=Session.ScheduledLandings.Single();
            var m=landing.PointM;
            Vector2 point=camera.WorldToScreenPoint(new Vector3(m.X,m.Y,m.Z));
            int score=State.CollectedCount;
            Hold(Tool.Tissue,point,now+.01,now+.02);
            Assert.AreEqual(score,State.CollectedCount);
            To(landing.At);
            Assert.AreEqual(Owner.Landed,Part(landing.Key.Id,landing.Key.Part).Owner);
            Wipe(point,landing.At+.1);
            Assert.AreEqual(Owner.Tissue,Part(landing.Key.Id,landing.Key.Part).Owner);
        }

        void TipAndForceps()
        {
            foreach (double end in new[]{1.30,1.249,1.25,1.251})
            {
                Diagnostic("tip-"+end.ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
                var tip=TargetPx();
                Select(Tool.Loop);
                Send(Phase.Began,0,tip);
                To(.43);
                Assert.AreEqual(0,Part().Path,1e-6);
                Send(Phase.Ended,.68,tip);
                To(.68);
                Assert.AreEqual(.5,Part().Path,1e-6);
                Assert.AreEqual(.425,Part().Volume,1e-6);
                Hold(Tool.Tissue,tip,.70,.74);
                Assert.AreEqual((0,0,22),Totals);
                Select(Tool.Tweezers);
                Send(Phase.Began,.8,tip);
                To(.8);
                var lifted=tip+Vector2.up*(camera.pixelHeight*.0015f/(2*camera.orthographicSize));
                Send(Phase.Moved,1,tip);
                Send(Phase.Moved,1,lifted);
                To(1.1);
                Assert.AreEqual(.7,Part().Path,1e-6);
                Assert.AreEqual(.637,Part().Volume,1e-6);
                if (end<1.3)
                {
                    Send(Phase.Canceled,end,lifted);
                    To(end);
                    Assert.AreEqual(end>1.25 ? 1 : 0,State.Score);
                    Assert.AreEqual(end==1.25,Part().LimitPending);
                    continue;
                }
                To(1.25);
                Assert.AreEqual(Owner.Jaws,Part().Owner);
                Assert.AreEqual((1,0,21),Totals);
                Send(Phase.Ended,1.3,lifted);
                To(1.3);
                TakeSeat();
                Assert.AreEqual((1,1,21),Totals);
            }
        }

        void Pierce(float x=0)
        {
            Select(Tool.VidalNeedle);
            Send(Phase.Began,0,Px(x-1));
            Send(Phase.Moved,.1,Px(x));
            To(.2);
            Assert.IsFalse(Part().AccessB);
            To(.30);
            Assert.IsFalse(Part().AccessB);
            Send(Phase.Ended,.35,Px(x));
            To(.35);
            Assert.IsTrue(Part().AccessB);
            Assert.AreEqual(EventKind.AccessConfirmed,Session.Transitions.Single().Event);
        }

        void Access()
        {
            foreach(double at in new[]{.199,.300,.350})
            {
                Open("needle-cancel-"+at,Site(Closed));
                Hold(Tool.VidalNeedle,Px(0),0,at,Phase.Canceled);
                Assert.IsFalse(Part().AccessB);
                Assert.IsEmpty(Session.Transitions);
            }
            Open("closed",Site(Closed),Site(Closed,7,3));
            Pierce();
            Assert.AreEqual((0,0,2),Totals);
            To(.50);
            Assert.IsTrue(live.SelectZone("cheek"));
            Assert.IsTrue(live.SelectZone("nose"));
            Drive(Tool.Loop,1);
            double half=1+Closed.Delay+Closed.FirstSeconds/2;
            Drive(Tool.Loop,half,action:ActionKind.Release);
            To(half);
            Assert.AreEqual(.5,Part().Volume,1e-7);
            driver.Record("pause",half);
            router.Reset(half);
            driver.Record("resume",half);
            Drive(Tool.Loop,half+.1);
            To(half+.1+Closed.FirstSeconds/2);
            Assert.AreEqual((1,0,1),Totals);
            Assert.IsFalse(Part(7).AccessB);
            Open("shoulder",Site(Macro));
            Pierce();
            Hold(Tool.Loop,Px(0),.5,1.5);
            Assert.Zero(Part().Path);
            Drive(Tool.Fingers,1.6);
            double stop=1.6+Macro.Delay+Macro.FirstSeconds;
            Drive(Tool.Fingers,stop,action:ActionKind.Release);
            To(stop);
            Assert.AreEqual(Macro.Split,Part().Path,1e-7);
            Drive(Tool.Tweezers,stop+.1);
            To(stop+.1+Macro.SecondDelay+Macro.SecondSeconds);
            Assert.AreEqual(Owner.Jaws,Part().Owner);
            Assert.AreEqual(1,State.Score);
        }

        void Memory()
        {
            for (int kind=4;kind<=7;kind++)
            {
                var shape=Form(kind);
                Open("stage-"+kind,Site(shape,zone:"cheek"));
                Assert.IsTrue(live.SelectZone("cheek"));
                Assert.AreEqual(0,driver.Now,"Zone selection uses the replay clock");
                Assert.AreEqual("cheek",Part().Origin);
                var tool=kind switch {4=>Tool.Loop,7=>Tool.Tweezers,_=>Tool.Fingers};
                double stop=kind switch {4=>.25,5=>.8,6=>.5,_=>.3};
                Drive(tool,0,distance:.005,seconds:1);
                Drive(tool,stop,action:ActionKind.Release);
                To(stop);
                var p=Part();
                Assert.IsTrue(p.Linked);
                if (kind==4) Assert.AreEqual(.5,p.Path,1e-7);
                if (kind==5) Assert.AreEqual(.5,p.Neck,1e-7);
                if (kind==6) Assert.AreEqual(shape.Split,p.Path,1e-7);
                if (kind==7)
                {
                    Assert.AreEqual(.001,p.EndBM,1e-7);
                    Assert.Less(p.EndAM,shape.HiddenAM);
                }
                To(stop+.30);
                Assert.AreEqual(p.Path,Part().Path,1e-8);
                Drive(tool,stop+.31);
                if (kind==4)
                {
                    To(stop+.36);
                    Assert.AreEqual(p.Path,Part().Path,1e-8);
                }
                Drive(tool,2.4,action:ActionKind.Release);
                To(2.5);
                Assert.AreEqual((1,0,0),Totals);
                Land(p.Key,2.6);
                Wipe(Px(0),2.7);
                Assert.AreEqual((1,1,0),Totals);
            }
        }

        void Groups()
        {
            Open("alpha-first",Site(Pair));
            Drive(Tool.Strip,.2);
            To(.35);
            Assert.AreEqual(.5,Part().Path,1e-7);
            To(.50);
            Assert.AreEqual((0,1,1),Totals);
            Assert.AreEqual(Owner.Strip,Part().Owner);
            Assert.IsTrue(Part(part:1).Linked);
            Assert.IsTrue(Feedbacks.Any(f=>f.Cue==CueKind.Detachment && f.Sound && f.Haptic));
            To(.55);
            Session.Timeline.Flush(.55,.55);
            router.SetMode(GestureMode.Camera,.6);
            router.SetMode(GestureMode.Tool,.9);
            Drive(Tool.Tweezers,1.2,part:1);
            To(1.6);
            Assert.AreEqual((1,1,0),Totals);
            Drive(Tool.Tweezers,1.7,part:1,action:ActionKind.Release);
            To(1.71);
            Land(Part(part:1).Key,1.9);
            Wipe(Px(0),2);
            Assert.AreEqual((1,2,0),Totals);
            Assert.AreEqual(Owner.Strip,Part().Owner);
            Open("jaws-first",Site(Pair));
            Drive(Tool.Tweezers,.2);
            Drive(Tool.Tweezers,.55,action:ActionKind.Release);
            To(.6);
            Land(Part().Key,.8);
            Wipe(Px(0),.9);
            Assert.AreEqual((0,1,1),Totals);
            Assert.IsTrue(Feedbacks.Any(f=>f.Cue==CueKind.Friction && f.Sound && !f.Haptic));
            Assert.IsFalse(Feedbacks.Any(f=>f.Haptic));
            Drive(Tool.Strip,1.4,part:1);
            To(1.9);
            Assert.AreEqual((1,2,0),Totals);
            foreach (var shape in new[]{Pair,Form(8)})
            {
                int n=shape.Groups.Count;
                Open("same-sheet-"+n,Site(shape));
                for (int i=0;i<n;++i) Drive(Tool.Strip,.6-shape.Groups[i].Seconds,part:i);
                To(.6);
                Assert.AreEqual((1,n,0),Totals);
                Assert.AreEqual(n,State.Mounts.Select(m=>m.Key).Distinct().Count());
                Assert.IsTrue(State.Parts.All(p=>p.Owner==Owner.Strip));
                Assert.AreEqual(1,Session.Transitions.Count(e=>e.Event==EventKind.Completed));
            }

            // Actual T7 drying adds one second to the calibrated clock above.
            Open("strip-to-jaws",Site(Pair,y:-4));
            driver.Strip.Profile=(p,_)=>p.Key.Part==0 ? new StripPatch(Vector3.zero,.0001f,Vector3.back) : default;
            Select(Tool.Strip);
            Send(Phase.Began,0,Px(0));
            Send(Phase.Ended,.1,Px(0));
            To(.1);
            Send(Phase.Began,1,Px(0,-7));
            To(1);
            Send(Phase.Moved,1.5,Px(0,4));
            To(1.5);
            Assert.AreEqual((0,1,1),Totals);
            var alpha=State.Mounts.Single();
            Send(Phase.Canceled,1.55,Px(0,4));
            To(1.55);
            router.SetMode(GestureMode.Camera,1.6);
            To(1.8);
            router.SetMode(GestureMode.Tool,1.9);
            To(1.9);
            Select(Tool.Tweezers);
            To(2);
            Assert.IsNull(driver.Strip.Sheet);
            var grip=Px(.18f,-4);
            Send(Phase.Began,2.01,grip);
            To(2.01);
            Assert.AreEqual(1,driver.LastPose?.Key?.Part,driver.Tweezers.LastRejection);
            Send(Phase.Moved,2.21,grip);
            Send(Phase.Moved,2.21,Px(.18f,-2));
            To(2.65);
            Assert.AreEqual(Owner.Jaws,Part(part:1).Owner);
            Assert.AreEqual((1,1,0),Totals);
            Send(Phase.Ended,2.7,Px(.18f,-2));
            To(2.7);
            TakeSeat();
            Assert.AreEqual((1,2,0),Totals);
            Assert.AreEqual(alpha,State.Mounts.Single(m=>m.Key.Equals(alpha.Key)));
        }
    }
}
#endif
