#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Blackheads.Session;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEngine;
using Tool = Blackheads.Session.ToolCode;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed class SkinPairTests : EpisodeRig
    {
        static IEnumerable Cells()
        {
            for (int row=1;row<=8;row++)
                for (int column=1;column<=12;column++)
                    yield return new TestCaseData(row,column);
        }

        [TestCaseSource(nameof(Cells))]
        public void EverySkinCell(int row,int column)
        {
            var name=$"T{row:00}-{column:00}";
            Begin(name);
            Cell((Tool)row,column);
            var events30=Finish();
            Begin(name,60);
            Cell((Tool)row,column);
            CollectionAssert.AreEqual(events30,Finish(),name);
        }

        [TestCase(1),TestCase(2),TestCase(3),TestCase(4),TestCase(5),TestCase(6)]
        [TestCase(7),TestCase(8),TestCase(9),TestCase(10),TestCase(11),TestCase(12)]
        public void ReverseColumn(int kind)
        {
            for (int row=8;row>=1;--row)
            {
                var name=$"reverse-{kind:00}-{row}";
                Begin(name,30,true);
                Cell((Tool)row,kind);
                var first=Finish();
                Begin(name,60,true);
                Cell((Tool)row,kind);
                CollectionAssert.AreEqual(first,Finish(),name);
            }
        }

        void Cell(Tool tool,int kind)
        {
            var index=EpisodeIndex.Load();
            int row=(int)tool-1;
            Assert.AreEqual(tool.ToString(),index.tools[row]);
            var role=index.matrix[row][kind-1] switch
            {
                'D'=>Role.Direct,'C'=>Role.Conditional,'A'=>Role.Access,'K'=>Role.Collect,
                'S'=>Role.Surface,'-'=>Role.None,_=>throw new AssertionException("unknown role")
            };
            Assert.AreEqual(role,SkinRules.Get(tool,(byte)kind));
            if (kind is 4 or 9 or 10 or 11 or 12)
            {
                Open("background-"+kind,Background(kind));
                Stroke(tool,kind);
                Assert.AreEqual((0,0,0),Totals);
                Assert.IsEmpty(Session.Transitions);
                Assert.IsEmpty(State.Mounts);
                Assert.IsFalse(placed.Single().Active);
                if (kind>=9)
                {
                    var pressure=SurfacePressure(placed.Single());
                    if (tool is Tool.Spatula or Tool.Loop or Tool.Tissue) Assert.Positive(pressure);
                    if (role==Role.None) Assert.Zero(pressure);
                }
                Assert.IsFalse(SkinRules.Allows(role,new EligibilityState {
                    Kind=(byte)kind,Tool=tool,Supported=true,Linked=true }) && role!=Role.Surface);
            }
            if (kind>10) return;
            var shape=Form(kind);
            if (tool==Tool.Spatula && kind==9) shape=Shape.Filament(.001,.0003,.1,.001,.001,.4);
            if (tool==Tool.Spatula && kind==10) shape=Shape.Flake(.2,.1,.001);
            var site=tool==Tool.Strip && kind==10 ? Site(shape,x:-3) : Site(shape,y:tool==Tool.Strip ? -3 : 0);
            Open("active",site);
            if (role==Role.Collect) { Collect(kind); return; }
            if (role==Role.Access)
            {
                Select(tool);
                Send(Phase.Began,.01,Px(0));
                To(.35);
                Assert.IsFalse(Part().AccessB);
                Send(Phase.Canceled,.36,Px(0));
                To(.37);
                Assert.IsFalse(Part().AccessB);
                Hold(tool,Px(0),.5,.9);
                Assert.IsTrue(Part().Linked && Part().AccessB);
                Assert.AreEqual((0,0,1),Totals);
                Assert.AreEqual(0,Part().Path);
                Assert.AreEqual(EventKind.AccessConfirmed,Session.Transitions.Single().Event);
                return;
            }
            if (role is Role.Surface or Role.None)
            {
                Unchanged(tool,kind);
                Open("retained",site);
                Partial(kind);
                Unchanged(tool,kind);
                return;
            }
            if (role==Role.Conditional)
            {
                if (tool==Tool.Spatula) Open("deep",Site(new Shape(.0014,.5,false,.0008)));
                if (kind==4) Open("locked",Site(Form(4,false)));
                Unchanged(tool,kind);
                if (tool==Tool.Tweezers)
                {
                    foreach(var gate in new[]{"left","right","seat"})
                    {
                        Open("missing-"+gate,site);
                        Partial(kind);
                        if (gate=="seat") driver.Tweezers.SeatClear=(_,_)=>false;
                        else driver.Tweezers.PadClear=(_,p)=>gate=="left" ? p.x>-.01f : p.x<-.01f;
                        Unchanged(tool,kind);
                    }
                    var extra=kind==1 ? new[]{Tool.Fingers,Tool.Vacuum,Tool.Strip} :
                        kind==2 ? new[]{Tool.Fingers} : System.Array.Empty<Tool>();
                    foreach(var from in extra)
                    {
                        Open("after-"+from,site);
                        Partial(kind,from);
                        Stroke(tool,kind);
                        Assert.AreEqual((1,0,0),Totals);
                        Assert.AreEqual(Owner.Landed,Part().Owner);
                    }
                }
                Open("enabled",site);
                if (tool==Tool.Tweezers) Partial(kind);
                else if (kind is 2 or 3) Hold(Tool.VidalNeedle,Px(0),.01,.41);
            }
            Stroke(tool,kind);
            Assert.AreEqual((1,0),(State.Score,State.RemainingCount),$"{tool} {kind} {Part().Path} {driver.LastRejection}");
            Assert.AreEqual(1,Session.Transitions.Count(t=>t.Event==EventKind.Detached && t.Tool==tool));
            Assert.AreEqual(1,Session.Transitions.Count(t=>t.Event==EventKind.Completed));
            Assert.IsFalse(Part().Linked);
            var owner=tool switch { Tool.Strip=>Owner.Strip,Tool.Spatula=>Owner.Tray,Tool.Vacuum=>Owner.Reservoir,
                Tool.Tweezers=>Owner.Landed,_=>Owner.InFlight };
            Assert.AreEqual(owner,Part().Owner);
            Assert.AreEqual(owner is Owner.Strip or Owner.Tray or Owner.Reservoir ? 1 : 0,State.CollectedCount);
            if (role==Role.Direct) InterruptAndResume(tool,kind,site);
        }

        void Unchanged(Tool tool,int kind)
        {
            var before=Part();
            int count=Session.Transitions.Count;
            int cues=Feedbacks.Count;
            Stroke(tool,kind);
            var after=Part();
            Assert.AreEqual((before.Key,before.Owner,before.Linked,before.AccessB,before.Path,before.Volume),
                (after.Key,after.Owner,after.Linked,after.AccessB,after.Path,after.Volume));
            Assert.AreEqual(count,Session.Transitions.Count);
            Assert.AreEqual((0,0,1),Totals);
            Assert.IsFalse(Feedbacks.Skip(cues).Any(f=>f.Haptic));
        }

        void Partial(int kind,Tool? previous=null)
        {
            var source=previous ?? kind switch {3 or 5 or 6=>Tool.Fingers,7=>Tool.Tweezers,8=>Tool.Strip,10=>Tool.Spatula,_=>Tool.Loop};
            if (kind is 2 or 3) Drive(Tool.VidalNeedle,0,action:ActionKind.Confirm);
            Drive(source,.01,seconds:kind==7 ? 1 : 2);
            double duration=kind switch {1=>.48,2=>.45,3 or 6=>.5,4=>.25,5=>.35,8=>.2,9=>.3,_=>.16};
            Drive(source,.01+duration,action:ActionKind.Release);
            To(.7);
            Assert.IsTrue(Part().Linked && (Part().Path>0 || Part().EndBM>0),$"partial {kind} from {source} {Part().Path}");
        }

        void InterruptAndResume(Tool tool,int kind,Placement site)
        {
            Open("new-grip",tool==Tool.Spatula ? Site(Form(kind)) : site);
            double elapsed=kind switch { 1=>.48,7=>.12,9=>.3,_=>.2 };
            Drive(tool,.01,seconds:1);
            Drive(tool,.01+elapsed,action:ActionKind.Release);
            To(.02+elapsed);
            Assert.IsTrue(Part().Linked);
            Assert.IsTrue(Part().Path>0 || Part().EndBM>0);
            Assert.Zero(State.Score);
            Drive(tool,.6);
            To(2.7);
            Assert.AreEqual((1,0),(State.Score,State.RemainingCount));
            Assert.AreEqual(1,Session.Transitions.Count(t=>t.Event==EventKind.Detached));
        }

        void Collect(int kind)
        {
            if (kind is 2 or 3) Drive(Tool.VidalNeedle,0,action:ActionKind.Confirm);
            var from=kind switch {3 or 5 or 6=>Tool.Fingers,7 or 8 or 10=>Tool.Tweezers,_=>Tool.Loop};
            Drive(from,.1);
            Drive(from,2.1,action:ActionKind.Release);
            To(2.2);
            Assert.AreEqual(Owner.InFlight,Part().Owner);
            Hold(Tool.Tissue,Px(0),2.3,2.4);
            Assert.Zero(State.CollectedCount);
            Land(Part().Key,2.5);
            Hold(Tool.Tissue,Px(0),2.6,2.7);
            Hold(Tool.Tissue,Px(0),2.8,2.9);
            Assert.AreEqual((1,1,0),Totals);
            Assert.AreEqual(Owner.Tissue,Part().Owner);
            Assert.AreEqual(1,State.Mounts.Count);
            foreach (var owner in new[]{Owner.Jaws,Owner.Strip,Owner.Reservoir,Owner.Tray,Owner.Tissue})
                Assert.IsFalse(SkinRules.Allows(Role.Collect,new EligibilityState { Tool=Tool.Tissue,
                    Kind=(byte)kind,Active=true,Supported=true,Landed=true,Owner=owner }));
        }

        void Stroke(Tool tool,int kind)
        {
            double t=now+.1;
            Select(tool);
            switch (tool)
            {
                case Tool.Spatula: Blade(t,-2,2,0); break;
                case Tool.Fingers: Squeeze(t,t+3); break;
                case Tool.Tweezers:
                    float x=kind==10 ? -.55f : 0;
                    Send(Phase.Began,t,Px(x));
                    To(t+.2);
                    Send(Phase.Moved,t+.21,Px(x,2));
                    if (kind==7) Send(Phase.Moved,t+.6,Px(x,4.2f));
                    To(t+1.6);
                    Send(Phase.Ended,t+1.7,Px(x,kind==7 ? 4.2f : 2));
                    To(t+2.2);
                    break;
                case Tool.Strip:
                    if (kind==10)
                    {
                        Send(Phase.Began,t,Px(0));
                        Send(Phase.Ended,t+.1,Px(1));
                        To(t+.1);
                        Send(Phase.Began,t+1,Px(-7));
                        To(t+1);
                        Send(Phase.Moved,t+2.6,Px(27));
                        Send(Phase.Ended,t+2.7,Px(27));
                        To(t+2.7);
                        break;
                    }
                    Send(Phase.Began,t,Px(0));
                    Send(Phase.Ended,t+.1,Px(0));
                    To(t+.1);
                    Send(Phase.Began,t+1,Px(0,-7));
                    To(t+1);
                    Send(Phase.Moved,t+2.1,Px(0,15));
                    Send(Phase.Ended,t+2.2,Px(0,15));
                    To(t+2.2);
                    break;
                default: Hold(tool,Px(0),t,t+3); break;
            }
        }
    }
}
#endif
