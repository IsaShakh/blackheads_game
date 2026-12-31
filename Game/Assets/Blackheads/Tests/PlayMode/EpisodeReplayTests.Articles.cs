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
        // §15 rows involving multiple tools or views in the same run.
        // Each case has a trace independent from the calibrated R time line.
        static readonly string[] Articles={
            "01-07","01-08","01-12","02-05","02-08","02-09","02-10","03-06",
            "03-10","03-11","03-12","03-14","03-15","03-16","04-08","04-09",
            "04-12","05-02","05-09","06-03","06-13","07-02","07-03","07-07",
            "07-12","07-13","07-15","08-04","08-09","08-12","08-16"
        };

        [TestCaseSource(nameof(Articles))]
        public void ArticleScenario(string row)
        {
            string[] previous=null;
            foreach(int rate in new[]{30,60})
            {
                Begin("S"+row,rate);
                switch (row)
                {
                    case "01-07": Cheeks(false); break;
                    case "01-08": Interrupted(Tool.Loop); break;
                    case "01-12": case "03-11": RetainNeck(row=="01-12"); break;
                    case "02-05": NoWipeOnBridge(); break;
                    case "02-08": BothLandings(); break;
                    case "02-09": Interrupted(Tool.Tissue); break;
                    case "02-10": KeepPickup(); break;
                    case "03-06": HiddenEdge(); break;
                    case "03-10": MixedBackground(); break;
                    case "03-12": EdgeDeadline(); break;
                    case "03-14": Interrupted(Tool.Spatula); break;
                    case "03-15": KeepTray(); break;
                    case "03-16": CompleteOnBlade(); break;
                    case "04-08": Interrupted(Tool.Vacuum); break;
                    case "04-09": VacuumToLoop(); break;
                    case "04-12": IgnoreFree(); break;
                    case "05-02": NoEnds(); break;
                    case "05-09": Interrupted(Tool.Tweezers); break;
                    case "06-03": IncompatibleSheet(); break;
                    case "06-13": StripToVacuum(); break;
                    case "07-02": EmptyPair(); break;
                    case "07-03": GrainCannotBeSqueezed(); break;
                    case "07-07": Cheeks(true); break;
                    case "07-12": KeepShoulder(); break;
                    case "07-13": PausedDrop(); break;
                    case "07-15": LastSqueeze(); break;
                    case "08-04": WrongDomes(); break;
                    case "08-09": Interrupted(Tool.VidalNeedle); break;
                    case "08-12": NoSecondAccess(); break;
                    case "08-16": WipeEmptyMouth(); break;
                    default: throw new ArgumentOutOfRangeException(nameof(row));
                }
                var facts=Finish();
                Assert.IsNotEmpty(facts);
                previous ??= facts;
                CollectionAssert.AreEqual(previous,facts,row);
            }
        }

        void Interrupted(Tool tool)
        {
            Open("button-and-camera",Site(tool==Tool.VidalNeedle ? Closed : Plug));
            if (tool is Tool.Tweezers or Tool.Tissue)
            {
                Drive(Tool.Loop,.01);
                Drive(Tool.Loop,tool==Tool.Tweezers ? .49 : 1,action:ActionKind.Release);
                To(1.1);
                if (tool==Tool.Tissue) Land(Part().Key,1.2);
                To(1.3);
            }
            Select(tool);
            var prior=Part();
            var counts=Totals;
            float x=tool is Tool.Spatula or Tool.Tissue ? -5 : 0;
            Send(Phase.Began,1.4,Px(x),8,true);
            Send(Phase.Moved,1.45,Px(0));
            Send(Phase.Ended,1.50,Px(0));
            To(1.51);
            Assert.AreEqual(prior,Part());
            Send(Phase.Began,1.6,Px(x));
            To(1.68);
            Send(Phase.Began,1.69,Px(6),2,true);
            router.SetMode(GestureMode.Camera,1.7);
            router.SetMode(GestureMode.Tool,1.71);
            Send(Phase.Moved,1.8,Px(0));
            Send(Phase.Ended,2,Px(0),2);
            Send(Phase.Ended,3,Px(0));
            To(3.1);
            Assert.AreEqual(counts,Totals);
            Assert.AreEqual((prior.Path,prior.AccessB,prior.Owner),(Part().Path,Part().AccessB,Part().Owner));
        }

        void RoundTrip()
        {
            Assert.IsTrue(live.SelectZone("cheek"));
            Assert.IsTrue(live.SelectZone("nose"));
        }

        void RetainNeck(bool loop)
        {
            Open("neck-after-zone",Site(Form(9)),Background(9,3));
            var tool=loop ? Tool.Loop : Tool.Spatula;
            Drive(tool,0);
            Drive(tool,.8,action:ActionKind.Release);
            To(.81);
            var before=Part();
            Assert.AreEqual(1,before.Path);
            Assert.AreEqual(.5,before.Neck,1e-6);
            RoundTrip();
            To(1);
            Assert.AreEqual(before,Part());
            Drive(tool,1.01);
            To(1.6);
            Assert.AreEqual(loop ? Owner.InFlight : Owner.Tray,Part().Owner);
            Assert.AreEqual((1,loop ? 0 : 1,0),Totals);
        }

        void NoWipeOnBridge()
        {
            Open("bridge",Site(Form(5)),Background(11,1),Site(Plug,7,3));
            Drive(Tool.Vacuum,0,7);
            Drive(Tool.Fingers,0);
            Drive(Tool.Fingers,.8,action:ActionKind.Release);
            To(1.5);
            Assert.AreEqual(Owner.Reservoir,Part(7).Owner);
            var drop=Part();
            Assert.IsTrue(drop.Linked && drop.Neck>0 && drop.Neck<1);
            Hold(Tool.Tissue,Px(0),1.6,2);
            Assert.AreEqual(drop,Part());
            Assert.AreEqual((1,1,1),Totals);
        }

        void KeepPickup()
        {
            Open("pause-transfer",Site(Plug));
            Hold(Tool.Loop,Px(0),0,1.1);
            Land(Part().Key,1.2);
            Select(Tool.Tissue);
            Send(Phase.Began,1.3,Px(0));
            To(1.32);
            Assert.AreEqual((1,1,0),Totals);
            var mount=State.Mounts.Single();
            Select(Tool.Loop);
            driver.Record("pause",1.33);
            router.Reset(1.33);
            To(1.4);
            driver.Record("resume",1.4);
            Wipe(Px(0),1.5);
            Assert.AreEqual(mount,State.Mounts.Single());
            Assert.AreEqual((1,1,0),Totals);
        }

        void HiddenEdge()
        {
            foreach(var shape in new[]{Deep,new Shape(.001,.9,false,.0008),new Shape(.001,.5,false,.001)})
            {
                Open("hidden-"+shape.DepthMeters+"-"+shape.Hardness,Site(shape));
                Blade(.01,-2,2,0);
                Assert.Zero(Part().Path);
                Drive(Tool.Loop,.2);
                Drive(Tool.Loop,.2+.3*shape.Hardness+.1,action:ActionKind.Release);
                To(1);
                var held=Part();
                Assert.Positive(held.Path);
                driver.BladeProfile=(_,_,_)=>new BladeSection(.0004f,.0004f,0,default);
                Blade(1.1,-2,2,0);
                Blade(1.3,2,-2,0);
                Assert.AreEqual(held,Part());
                Assert.IsEmpty(Session.Transitions);
            }
        }

        void MixedBackground()
        {
            Open("closed-bundle",Site(Closed,x:-2),Site(Pair,7,2),Background(9,-1),Background(12,1));
            var before=State.Parts.ToArray();
            Blade(.1,-4,4,0);
            foreach(var bg in placed.Where(p=>!p.Active)) Assert.Positive(SurfacePressure(bg));
            CollectionAssert.AreEqual(before,State.Parts);
            Assert.AreEqual((0,0,2),Totals);
            Assert.IsEmpty(Session.Transitions);
        }

        void EdgeDeadline()
        {
            foreach(double delta in new[]{-.001,0,.001})
            {
                Open("plate-"+delta,Site(Form(10)));
                Blade(0,2,-2,0,.3);
                Assert.AreEqual(.2,Part().Path,1e-7);
                Drive(Tool.Spatula,.5);
                double at=.5+.8*Form(10).FirstSeconds+delta;
                RenderPrefix(at);
                Session.Timeline.Flush(at,at);
                To(at);
                int n=delta>0 ? 1 : 0;
                Assert.AreEqual((n,n,1-n),Totals);
                Assert.AreEqual(delta==0,Part().LimitPending);
            }
        }

        void KeepTray()
        {
            Open("switch-tray",Site(Plug));
            Blade(.1,-2,2,0);
            var tray=State.Mounts.Single();
            Select(Tool.Tissue);
            driver.Record("focus-lost",.2);
            router.Reset(.2);
            Send(Phase.Moved,.3,Px(0));
            To(.4);
            Blade(.5,2,-2,0);
            Assert.AreEqual(Owner.Tray,Part().Owner);
            Assert.AreEqual(tray,State.Mounts.Single());
            Assert.AreEqual((1,1,0),Totals);
        }

        void CompleteOnBlade()
        {
            Open("callback",Site(Plug));
            int seen=0;
            Session.Completed+=_=>{
                ++seen;
                Assert.AreEqual((1,1,0),Totals);
                Assert.AreEqual(Owner.Tray,Part().Owner);
                router.SetMode(GestureMode.Camera);
            };
            Blade(.01,-2,2,0);
            To(.4);
            Assert.AreEqual(1,seen);
            Assert.AreEqual(GestureMode.Camera,router.Mode);
            Assert.AreEqual(1,Feedbacks.Count(f=>f.Cue==CueKind.Detachment));
            Assert.AreEqual(Owner.Tray,Part().Owner);
            Assert.IsEmpty(Session.CreateRestarted().Current.Mounts);
        }

        void VacuumToLoop()
        {
            Open("pause-vacuum",Site(Plug));
            Select(Tool.Vacuum);
            Send(Phase.Began,0,Px(0));
            To(.68);
            var held=Part();
            Assert.IsTrue(held.Linked && held.Path>0);
            driver.Record("pause",.68);
            router.Reset(.68);
            To(.8);
            driver.Record("resume",.8);
            RoundTrip();
            Send(Phase.Moved,.85,Px(0));
            To(1);
            Assert.AreEqual(held.Path,Part().Path);
            Hold(Tool.Loop,Px(0),1.1,2.4);
            Assert.AreEqual(Owner.InFlight,Part().Owner);
            Land(Part().Key,2.5);
            Wipe(Px(0),2.6);
            Assert.AreEqual((1,1,0),Totals);
            Assert.AreEqual(1,Feedbacks.Count(f=>f.Cue==CueKind.Detachment));
        }

        void IgnoreFree()
        {
            Open("already-free",Site(Plug),Site(Plug,7,5));
            Hold(Tool.Vacuum,Px(0),0,2);
            Hold(Tool.Loop,Px(5),2.1,3.3);
            Land(Part(7).Key,3.4,5);
            To(3.5);
            Assert.AreEqual((Owner.Reservoir,Owner.Landed),(Part().Owner,Part(7).Owner));
            var previous=State.Parts.ToArray();
            int events=Session.Transitions.Count;
            Hold(Tool.Vacuum,Px(0),3.6,5);
            Hold(Tool.Vacuum,Px(5),5.1,6.5);
            CollectionAssert.AreEqual(previous,State.Parts);
            Assert.AreEqual(events,Session.Transitions.Count);
        }

        void NoEnds()
        {
            Open("no-grip",Site(Plug,x:-2),Site(Closed,7,2));
            Hold(Tool.Tweezers,Px(0),0,.5);
            Hold(Tool.Tweezers,Px(2),.6,1.3);
            Assert.IsFalse(Poses.Any(p=>p.Key.HasValue));
            Assert.IsEmpty(Session.Transitions);
        }

        void Peel()
        {
            Select(Tool.Strip);
            Send(Phase.Began,0,Px(0));
            Send(Phase.Ended,.1,Px(0));
            To(.1);
            Send(Phase.Began,1,Px(0,-7));
            To(1);
            Send(Phase.Moved,2.1,Px(0,15));
            To(2.1);
        }

        void IncompatibleSheet()
        {
            Open("ineligible",Site(Closed,y:-3),Background(9,1));
            Peel();
            Assert.IsTrue(Poses.Any(p=>p.Valid));
            Assert.IsTrue(Part().Linked && !Part().AccessB);
            Assert.Zero(Part().Path);
            Assert.IsEmpty(Session.Transitions);
        }

        void StripToVacuum()
        {
            Open("three-rows",Site(Plug,x:-1,y:-3),Site(new Shape(.001,1,false,.0008),7,1,-3),
                Site(Plug,8,1,3));
            Peel();
            Assert.AreEqual(Owner.Strip,Part().Owner);
            Assert.That(Part(7).Path,Is.InRange(.1,.99));
            Assert.Zero(Part(8).Path);
            var sheet=State.Mounts.Single();
            Select(Tool.Vacuum);
            Send(Phase.Ended,2.2,Px(0,15));
            To(2.3);
            Assert.AreEqual((1,1,2),Totals);
            Hold(Tool.Vacuum,Px(1,-3),2.4,4.4);
            Assert.AreEqual(Owner.Reservoir,Part(7).Owner);
            Assert.AreEqual(sheet,State.Mounts.Single(m=>m.Key.Equals(sheet.Key)));
            Assert.AreEqual((2,2,1),Totals);
        }

        void EmptyPair()
        {
            Open("empty-cheek");
            live.SelectZone("cheek");
            Hold(Tool.Fingers,Px(0),0,.5);
            Squeeze(.6,2);
            Assert.IsTrue(Poses.Any(p=>p.Valid && p.Points.Length==51));
            Assert.IsEmpty(Session.Transitions);
        }

        void GrainCannotBeSqueezed()
        {
            Open("grain",Site(Form(4)));
            Squeeze(0,2);
            Assert.Zero(Part().Path);
            Assert.AreEqual((0,0,1),Totals);
        }

        void KeepShoulder()
        {
            Open("shoulder",Site(Macro));
            Pierce();
            Squeeze(.5,1.05);
            Assert.AreEqual(Macro.Split,Part().Path,1e-6);
            var shoulder=Part();
            RoundTrip();
            Hold(Tool.Loop,Px(0),1.2,2.5);
            Assert.AreEqual(shoulder,Part());
            Assert.AreEqual((0,0,1),Totals);
        }

        void PausedDrop()
        {
            Open("drop",Site(Form(5)));
            Select(Tool.Fingers);
            Send(Phase.Began,0,Px(-4));
            Send(Phase.Began,0,Px(4),2);
            Send(Phase.Moved,.2,Px(-3));
            Send(Phase.Moved,.2,Px(3),2);
            To(.9);
            var drop=Part();
            Assert.IsTrue(drop.Linked && drop.Neck>0 && drop.Neck<1);
            driver.Record("pause",.9);
            router.Reset(.9);
            To(1);
            driver.Record("resume",1);
            Send(Phase.Moved,1.1,Px(-3));
            Send(Phase.Moved,1.1,Px(3),2);
            To(1.7);
            Assert.AreEqual(drop.Neck,Part().Neck);
            Assert.AreEqual((0,0,1),Totals);
        }

        void LastSqueeze()
        {
            Open("last-pair",Site(Plug));
            Squeeze(0,1);
            Assert.AreEqual((1,0,0),Totals);
            Land(Part().Key,1.3);
            TakeSeat();
            Squeeze(2,3);
            Assert.AreEqual((1,1,0),Totals);
            Assert.AreEqual(Owner.Tissue,Part().Owner);
            Assert.AreEqual(1,Session.Transitions.Count(t=>t.Event==EventKind.Completed));
            Assert.AreEqual(1,Feedbacks.Count(f=>f.Cue==CueKind.Detachment && f.Sound && f.Haptic));
        }

        void WrongDomes()
        {
            Open("wrong-domes",Background(4),Site(Form(4),x:-2),Site(Form(5),7,2));
            foreach(int x in new[]{0,-2,2}) Hold(Tool.VidalNeedle,Px(x),now+.1,now+.6);
            Assert.IsEmpty(Session.Transitions);
            Assert.IsFalse(State.Parts.Any(p=>p.AccessB));
        }

        void NoSecondAccess()
        {
            Open("opened",Site(Closed));
            Pierce();
            Drive(Tool.Loop,.5);
            Drive(Tool.Loop,.95,action:ActionKind.Release);
            To(1);
            var half=Part();
            Assert.IsTrue(half.Linked && half.Path>0);
            Hold(Tool.VidalNeedle,Px(0),1.1,1.7);
            Assert.AreEqual(half,Part());
            Hold(Tool.Loop,Px(0),1.8,3);
            Assert.IsFalse(Part().Linked);
            Hold(Tool.VidalNeedle,Px(0),3.1,3.7);
            Assert.AreEqual(1,Session.Transitions.Count(t=>t.Event==EventKind.AccessConfirmed));
            Assert.AreEqual((1,0,0),Totals);
        }

        void WipeEmptyMouth()
        {
            Open("mouth",Site(Closed));
            Pierce();
            Hold(Tool.Loop,Px(0),.5,2);
            Land(Part().Key,2.2,6);
            Hold(Tool.Tissue,Px(0),2.3,2.7);
            Assert.AreEqual((1,0,0),Totals);
            Assert.AreEqual(Owner.Landed,Part().Owner);
        }

        void Cheeks(bool pair)
        {
            Diagnostic(pair ? "two-pairs" : "two-loops");
            foreach(int side in new[]{1,-1})
            {
                int id=side==1 ? 10 : 20;
                var origin=Part(id).Origin;
                Assert.IsTrue(live.SelectZone(origin));
                var tool=pair ? Tool.Fingers : Tool.Loop;
                Select(tool);
                double t=now+.1;
                void Sample(Phase phase,double at,float center,float separation=4)
                {
                    // Across the cheek the inner pad would straddle the fold.
                    // Make the new squeeze along the cheek, with the same centre.
                    if (pair && at>=t+.6)
                    {
                        Send(phase,at,Px(center,8-separation));
                        Send(phase,at,Px(center,8+separation),2);
                    }
                    else if (pair)
                    {
                        Send(phase,at,Px(center-separation,8));
                        Send(phase,at,Px(center+separation,8),2);
                    }
                    else Send(phase,at,Px(center,8));
                }
                Sample(Phase.Began,t,side*22);
                Sample(Phase.Moved,t+.2,side*14);
                Sample(Phase.Ended,t+.4,side*22);
                To(t+.5);
                Assert.Zero(Part(id).Path);
                Sample(Phase.Began,t+.6,side*22);
                if (pair) Sample(Phase.Moved,t+.8,side*22,3);
                Sample(Phase.Ended,t+2.6,side*22,3);
                To(t+2.6);
                Assert.AreEqual(Owner.InFlight,Part(id).Owner,driver.LastRejection);
                Assert.AreEqual(1,live.GetZoneProgress(origin).Score);
            }
            Assert.AreEqual((2,0,20),Totals);
        }

        void BothLandings()
        {
            const string root="Assets/Blackheads/Face/Variant02/";
            foreach(int side in new[]{1,-1})
            {
                Diagnostic("cloth-"+side);
                var shapes=UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(root+"SkinShapes.json");
                var profile=UnityEditor.AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"ToolsProfile.asset");
                var catalog=profile.OpenSupported(surface,new GestureRouter());
                var example=new FaceExamples("01",catalog,shapes,input.GetComponent<IFaceShapeSource>(),null);
                int id=side==1 ? 9 : 19;
                Drive(Tool.Loop,0,id);
                Drive(Tool.Loop,0,id+1);
                To(1);
                foreach(int mouth in new[]{id,id+1})
                {
                    var site=placed.Single(p=>p.Id==mouth);
                    var anchor=live.Layout.Support.Geometry.Resolve(site.Binding);
                    Assert.IsTrue(FaceLanding.TryLand(driver.Rest,driver,driver.Support,example,placed,site,anchor,
                        Part(mouth).Key,1.2));
                }
                To(1.3);
                var seats=State.Landings.OrderByDescending(s=>Math.Abs(s.PointM.X)).ToArray();
                Assert.AreEqual(2,seats.Length);
                Vector2 Point(LandingData landing)
                {
                    var m=landing.PointM;
                    return camera.WorldToScreenPoint(new Vector3(m.X,m.Y,m.Z));
                }
                Select(Tool.Tissue);
                Send(Phase.Began,1.4,Point(seats[0]));
                Send(Phase.Moved,1.7,Point(seats[1]));
                Send(Phase.Ended,2,Point(seats[0]));
                To(2);
                Assert.AreEqual((2,2,20),Totals);
                Assert.AreEqual(Owner.Tissue,Part(id).Owner);
                Assert.AreEqual(Owner.Tissue,Part(id+1).Owner);
            }
        }
    }
}
#endif
