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
        static readonly Shape Deep=new(.0014,.5,false,.0008);
        int[] Tray => Session.Transitions.Where(e=>e.Event==EventKind.Collected && e.After==Owner.Tray)
            .Select(e=>e.Key.Id).ToArray();

        void Passes(bool mixed)
        {
            foreach (int side in new[]{1,-1})
            {
                int id=side==1 ? 9 : 19;
                foreach (bool reverse in new[]{false,true})
                foreach (var form in mixed ? new[]{Deep,new Shape(.001,.9,false,.0008),
                    new Shape(.001,.5,false,.001)} : new[]{Plug})
                {
                    Diagnostic($"pass-{side}-{reverse}-{form.DepthMeters}-{form.Hardness}-{form.MouthDiameterMeters}",id,form);
                    float a=side*(reverse ? 25 : 13),b=side*(reverse ? 13 : 25);
                    Select(Tool.Spatula);
                    Send(Phase.Began,.01,Px(a,8));
                    Send(Phase.Moved,.09,Px(b,8));
                    Send(Phase.Ended,.17,Px(a,8));
                    To(.17);
                    CollectionAssert.AreEqual(mixed ? new[]{id+1} : reverse ? new[]{id+1,id} : new[]{id,id+1},Tray);
                    Assert.IsTrue(Part(id-1).Linked);
                    Assert.AreEqual(mixed ? (1,1,21) : (2,2,20),Totals);
                    if (!mixed) continue;
                    Blade(.2,a,b,8);
                    Assert.Zero(Part(id).Path);
                    Drive(Tool.Loop,.3,id);
                    Drive(Tool.Loop,.3+form.Hardness*.3+.4,id,action:ActionKind.Release);
                    To(1.1);
                    Assert.IsTrue(Part(id).Linked && Part(id).Path>0);
                    Blade(1.2,a,b,8);
                    CollectionAssert.AreEqual(new[]{id+1,id},Tray);
                    Assert.AreEqual((2,2,20),Totals);
                }
                if (mixed) continue;
                foreach (var y in new[]{9.35f,9.55f})
                {
                    Diagnostic("edge-"+side+"-"+y);
                    Blade(.01,13*side,25*side,y);
                    Assert.AreEqual(y<9.5f ? 2 : 0,State.Score);
                }
                Diagnostic("second-cancel-"+side);
                Select(Tool.Spatula);
                Send(Phase.Began,.01,Px(13*side,8));
                Send(Phase.Moved,.09,TargetPx(id+1));
                Send(Phase.Began,.09,Vector2.zero,7,true);
                To(.1);
                CollectionAssert.AreEqual(new[]{id},Tray);
            }
            if (!mixed)
            {
                Open("free-and-fixed",Site(Plug,9,-2),Site(Plug,10,2));
                Drive(Tool.Loop,.01,9);
                To(1);
                Land(Part(9).Key,1.05,-2);
                Blade(1.1,-5,5,0);
                CollectionAssert.AreEqual(new[]{10},Tray);
                Assert.AreEqual(Owner.Landed,Part(9).Owner);
                Wipe(Px(-2),1.3);
                Assert.AreEqual(Owner.Tissue,Part(9).Owner);
                Assert.AreEqual((2,2,0),Totals);
                return;
            }
            foreach (float stop in new[]{-.5f,-.4f,-.3f})
            {
                Open("edge-cancel-"+stop,Site(Deep));
                Drive(Tool.Loop,.01);
                Drive(Tool.Loop,.49,action:ActionKind.Release);
                To(1);
                Select(Tool.Spatula);
                Send(Phase.Began,1.1,Px(-2));
                Send(Phase.Moved,1.12,Px(stop));
                Send(Phase.Canceled,1.12,Px(stop));
                To(1.2);
                int n=stop>-.4f ? 1 : 0;
                Assert.AreEqual((n,n,1-n),Totals);
            }
            Diagnostic("tip-hook",4,Deep);
            Blade(.01,-2,2,1);
            Assert.Zero(State.Score);
            Drive(Tool.Loop,.2);
            Drive(Tool.Loop,.68,action:ActionKind.Release);
            To(1);
            Blade(1.1,-2,2,1);
            CollectionAssert.AreEqual(new[]{4},Tray);
        }

        void Folds()
        {
            foreach(int side in new[]{1,-1})
            {
                Diagnostic("fold-"+side);
                Select(Tool.Spatula);
                Send(Phase.Began,0,Px(25*side,8));
                Send(Phase.Moved,.2,Px(25*side,2.2f));
                Send(Phase.Ended,.4,Px(8*side,2.2f));
                To(.4);
                Assert.IsTrue(Part(7).Linked && Part(17).Linked);
                Assert.IsTrue(Poses.Any(p=>p.Valid && p.At<.2));
                Assert.IsTrue(Poses.Any(p=>!p.Valid && p.At>.2 && p.At<.4));
                Assert.IsFalse(Session.Transitions.Any(e=>e.Key.Id is 7 or 17));
                foreach (var tool in Enum.GetValues(typeof(Tool)).Cast<Tool>())
                foreach (int y in new[]{8,6})
                {
                    Diagnostic($"seam-{side}-{tool}-{y}",domes:tool==Tool.VidalNeedle);
                    var origins=State.Parts.ToDictionary(p=>p.Key,p=>p.Origin);
                    int wing=side==1 ? 9 : 19;
                    if (tool==Tool.Tweezers)
                    {
                        foreach(int pore in new[]{wing,wing+1}) Drive(Tool.Loop,0,pore);
                        foreach(int pore in new[]{wing,wing+1}) Drive(Tool.Loop,.48,pore,action:ActionKind.Release);
                        To(.5);
                    }
                    Select(tool);
                    // Loop has 121 prescribed rays per direction. The remaining
                    // tools interpolate their own footprint between measured knots.
                    int stride=tool==Tool.Loop ? 1 : 10;
                    bool renew=tool is Tool.Fingers or Tool.Tweezers or Tool.VidalNeedle;
                    double start=now+(renew ? .01 : 0);
                    void TouchAt(Phase phase,double t,float x,float height)
                    {
                        if (tool==Tool.Fingers)
                        {
                            Send(phase,t,Px(x-4,height));
                            Send(phase,t,Px(x+4,height),2);
                        }
                        else Send(phase,t,Px(x,height));
                    }
                    for (int i=0;i<=240;i+=stride)
                    {
                        float x=side*(13+Math.Abs(i-120)*.1f);
                        double t=start+i/300d;
                        if (renew && i==0)
                        {
                            TouchAt(Phase.Began,t,side*(tool==Tool.Fingers ? 25 : 22),8);
                            To(t);
                            t+=.001;
                        }
                        var phase=i==0 && !renew ? Phase.Began : i==240 || i==120 && renew ? Phase.Ended : Phase.Moved;
                        TouchAt(phase,t,x,y);
                        if (renew && i==120)
                        {
                            To(t);
                            TouchAt(Phase.Began,t+.001,side*14,8);
                            To(t+.001);
                        }
                    }
                    To(start+.80);
                    Assert.IsTrue(Poses.Any(p=>p.Valid && p.At<start+.4),$"{side} {tool} {y} outward");
                    if (tool==Tool.Fingers)
                    {
                        // A one-point aiming pose is not a two-pad contact.
                        bool Both(ToolPose p) => p.Valid && p.Points.Length==51;
                        Assert.IsTrue(Poses.Any(p=>p.At<start+.4 && Both(p)));
                        Assert.AreEqual("support",driver.LastRejection);
                        Assert.IsFalse(Poses.Any(p=>p.At>start+.4 && Both(p)));
                        Assert.IsTrue(State.Parts.All(p=>p.Linked && p.Path==0));
                        TouchAt(Phase.Began,start+.85,side*25,8);
                        To(start+.9);
                        Assert.IsTrue(Poses.Any(p=>p.At>=start+.85 && Both(p)));
                        TouchAt(Phase.Ended,start+.95,side*25,8);
                        To(start+.95);
                        Assert.IsEmpty(Session.Transitions);
                    }
                    else
                        Assert.IsTrue(Poses.Any(p=>p.At>start+.4 && p.At<start+.80 && p.Valid),
                            $"{side} {tool} {y} return");
                    if (tool==Tool.Loop)
                    {
                        Assert.AreEqual(241,Poses.Select(p=>p.At).Distinct().Count());
                        Assert.IsTrue(Poses.Any(p=>!p.Valid && p.At>0 && p.At<.4));
                        Assert.Zero(State.Score);
                    }
                    if (tool==Tool.VidalNeedle) Assert.IsFalse(State.Parts.Any(p=>p.AccessB));
                    foreach(var part in State.Parts)
                    {
                        Assert.AreEqual(origins[part.Key],part.Origin);
                        Assert.IsTrue(live.TryGetPoreZone(part.Key.Id,out string zone));
                        Assert.AreEqual(part.Origin,zone);
                    }
                    Assert.IsTrue(State.Parts.Where(p=>p.Key.Id is 7 or 17).All(p=>p.Linked));
                }
            }
        }

        void Seal()
        {
            foreach(int side in new[]{1,-1})
            {
                Diagnostic("four-rays-"+side);
                Select(Tool.Vacuum);
                var nozzle=input.GetComponentInChildren<VacuumInput>();
                VacuumSample Pick(double at,float x,float y)
                {
                    var px=Px(x*side,y);
                    Send(Phase.Began,at,px);
                    To(at);
                    var value=nozzle.Current;
                    Send(Phase.Ended,at+.000001,px);
                    To(at+.000001);
                    return value;
                }
                var start=Pick(.01,14,8);
                Assert.AreEqual(side==1 ? 9 : 19,start.TargetId);
                Assert.Less(Pick(.02,14,4.5f).Seal,start.Seal);
                var gap=Pick(.03,14.7f,2.2f);
                Assert.Zero(gap.TargetId);
                Assert.Zero(gap.Suction);
                Assert.AreEqual(side==1 ? 10 : 20,Pick(.04,22,8).TargetId);
                Assert.AreEqual((0,0,22),Totals);
            }
            foreach (bool reverse in new[]{false,true})
            {
                var a=Site(Plug,4,-.501f,radius:.0004f);
                var b=Site(Plug,7,.501f,radius:.0004f);
                Open("jaw-tie-"+reverse,reverse ? new[]{b,a} : new[]{a,b});
                foreach (int id in new[]{4,7}) Drive(Tool.Loop,0,id);
                foreach (int id in new[]{4,7}) Drive(Tool.Loop,.48,id,action:ActionKind.Release);
                To(.5);
                foreach (int id in new[]{4,7}) Assert.AreEqual(.5,Part(id).Path,1e-6);
                Select(Tool.Tweezers);
                Send(Phase.Began,.8,Px(0));
                To(.8);
                Assert.AreEqual(4,driver.LastPose?.Key?.Id,driver.Tweezers.LastRejection);
                Send(Phase.Moved,.9,Px(.05f));
                To(.99);
                Assert.AreEqual(4,driver.LastPose?.Key?.Id);
                driver.Tweezers.PadClear=(_,p)=>p.x<-.010501f;
                Send(Phase.Moved,1,Px(.05f));
                To(1.1);
                Assert.IsNull(driver.LastPose?.Key);
                Assert.AreEqual((0,0,2),Totals);
            }
        }
    }
}
#endif
