#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEngine;
using Tool = Blackheads.Session.ToolCode;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed partial class EpisodeReplayTests : EpisodeRig
    {
        [Test]
        public void EverySourceHasAnOrderedIndex()
        {
            var asset = Resources.Load<TextAsset>("SkinEpisodes");
            Assert.IsNotNull(asset,"V2 needs a versioned episode index");
            var data=EpisodeIndex.Load();
            Assert.AreEqual(1,data.version);
            CollectionAssert.AreEqual(Cases,data.episodes.Select(c=>c.id));
            CollectionAssert.AreEquivalent(Articles.Select(k=>"S"+k),data.sources
                .Where(s=>s.regression=="EpisodeReplayTests.ArticleScenario").Select(s=>s.article));
            CollectionAssert.AreEqual(new[]{12,11,16,12,12,14,15,16},data.sources.GroupBy(s=>s.file).Select(g=>g.Count()));
            foreach (var group in data.sources.GroupBy(s=>s.file))
            {
                CollectionAssert.AreEqual(Enumerable.Range(1,group.Count()),group.Select(s=>s.row));
                foreach (var spec in group)
                {
                    CollectionAssert.Contains(Cases,spec.caseId);
                    Assert.IsNotEmpty(spec.input);
                    Assert.IsNotEmpty(spec.expected);
                    var target=spec.regression.Split('.');
                    var fixture=GetType().Assembly.GetType(GetType().Namespace+"."+target[0],true);
                    Assert.IsTrue(fixture.GetMethods().Any(m=>m.Name==target[1]),spec.file+" #"+spec.row);
                }
            }
            CollectionAssert.AreEqual(new[]{8,4},data.sources.Where(s=>s.timing?.Length>0).Select(s=>s.timing.Length));
        }

        static readonly string[] Cases={"R1","R2","R3","R4","R5","R5a","R6","R7","R8","R9","R10","R11","R12","R13"};
        string[] events;

        [TestCaseSource(nameof(Cases)), Timeout(1800000)]
        public void SameTimeline(string id)
        {
            Replay(id,30,false);
            var events30=events;
            Replay(id,60,false);
            CollectionAssert.AreEqual(events30,events,id+" 60 Hz");
            foreach(int rate in new[]{30,60})
            {
                Replay(id,rate,true);
                CollectionAssert.AreEqual(events30,events,id+" skipped display "+rate);
            }
        }

        public void Replay(string caseId,int fps,bool skipFrame)
        {
            Begin(caseId,fps,skipFrame);
            switch (caseId)
            {
                case "R1": TipAndForceps(); break;
                case "R2": Access(); break;
                case "R3": Memory(); break;
                case "R4": Groups(); break;
                case "R5": Passes(false); break;
                case "R5a": Passes(true); break;
                case "R6": Folds(); break;
                case "R7": Seal(); break;
                case "R8": Filament(); break;
                case "R9": Flake(); break;
                case "R10": TwoPointers(); break;
                case "R11": LastTarget(); break;
                case "R12": Mixed(); break;
                case "R13": Restart(); break;
                default: throw new ArgumentOutOfRangeException(nameof(caseId));
            }
            events=Finish();
            Assert.IsNotEmpty(events);
        }

        [TestCaseSource(nameof(Cases))]
        public void LostInputRequiresFreshContact(string id)
        {
            string[] BreakAt(int rate)
            {
                Begin(id,rate,false,"gap");
                var (tool,form)=id switch
                {
                    "R2" or "R12" => (Tool.VidalNeedle,Closed),
                    "R3" or "R10" => (Tool.Fingers,Form(5)),
                    "R4" => (Tool.Strip,Pair),
                    "R5" or "R5a" or "R6" => (Tool.Spatula,Plug),
                    "R7" or "R8" => (Tool.Vacuum,Form(9)),
                    "R9" => (Tool.Tweezers,Form(10)),
                    "R11" => (Tool.Tissue,Plug),
                    _ => (Tool.Loop,Plug)
                };
                Open("missing-segment",Site(form,y:tool==Tool.Strip ? -3 : 0));
                if (tool==Tool.Tissue)
                {
                    Drive(Tool.Loop,0);
                    To(1);
                    Land(Part().Key,1.1);
                    To(1.2);
                }
                double start=now+.1;
                Select(tool);
                bool pair=tool==Tool.Fingers;
                float x=pair ? -4 : tool is Tool.Spatula or Tool.Tissue ? -5 : 0;
                Send(Phase.Began,start,Px(x));
                if (pair) Send(Phase.Began,start,Px(4),2);
                To(start+.12);
                // There is no measured continuation between these two times.
                var before=Part();
                var counts=Totals;
                int transitions=Session.Transitions.Count;
                driver.HistoryLost(start+.4);
                now=start+.4;
                var cut=Part();
                Assert.AreEqual((before.Key,before.Owner,before.AccessB,before.Path,before.Volume,before.Neck),
                    (cut.Key,cut.Owner,cut.AccessB,cut.Path,cut.Volume,cut.Neck));
                Assert.AreEqual(counts,Totals);
                Assert.AreEqual(transitions,Session.Transitions.Count);
                var old=State.Parts.ToArray();
                Send(Phase.Moved,start+.5,Px(4));
                Send(Phase.Ended,start+.9,Px(4));
                if (pair) Send(Phase.Ended,start+.9,Px(3),2);
                To(start+1.6);
                CollectionAssert.AreEqual(old,State.Parts);
                Assert.AreEqual(counts,Totals);
                Assert.IsFalse(Part().AccessB);
                Assert.AreEqual(transitions,Session.Transitions.Count);
                Poses.Clear();
                Send(Phase.Began,start+1.7,Px(x));
                if (pair) Send(Phase.Began,start+1.7,Px(4),2);
                To(start+1.8);
                Assert.IsTrue(Poses.Any(p=>p.Tool==tool && p.Valid),tool.ToString());
                return Finish();
            }
            CollectionAssert.AreEqual(BreakAt(30),BreakAt(60));
        }

        [Test]
        public void LoopButtonAndPassiveDiagnostics()
        {
            foreach(int rate in new[]{30,60})
            {
                Begin("S01-09",rate);
                Open("ui",Site(Plug));
                Select(Tool.Loop);
                Send(Phase.Began,0,Px(-5),8,true);
                Send(Phase.Moved,.1,Px(0));
                Send(Phase.Ended,1.2,Px(0));
                To(1.2);
                Assert.IsFalse(Poses.Any(p=>p.Valid));
                Assert.IsEmpty(Session.Transitions);
                Open("passive",Site(Plug));
                Select(Tool.Loop);
                Send(Phase.Began,0,Px(0));
                To(.1);
                driver.Record("touch",.11,new TouchSample(2,Phase.Began,Px(3),.11,true,true));
                router.BeginPassiveTouch(2,.11);
                To(.2);
                Assert.IsTrue(driver.LastPose?.Valid==true);
                Send(Phase.Ended,.25,Px(3),2,true);
                To(.35);
                Assert.IsTrue(driver.LastPose?.Valid==true);
                Send(Phase.Ended,.4,Px(0));
                To(.5);
                Assert.Zero(Part().Path);
                Assert.IsEmpty(Session.Transitions);
                Finish();
            }
        }

        [Test]
        public void PausedLoopRequiresFreshJaws()
        {
            string[] previous=null;
            foreach(int rate in new[]{30,60})
            {
                Begin("S01-10",rate);
                Open("pause",Site(Plug));
                Select(Tool.Loop);
                Send(Phase.Began,0,Px(0));
                To(.68);
                driver.Record("pause",.68);
                router.Reset(.68);
                To(.69);
                Assert.AreEqual(.5,Part().Path,1e-6);
                driver.Record("resume",.7);
                Send(Phase.Moved,.72,Px(0));
                To(1.1);
                Assert.AreEqual(.5,Part().Path,1e-6);
                Select(Tool.Tweezers);
                Send(Phase.Began,1.2,Px(0));
                To(1.4);
                Send(Phase.Moved,1.41,Px(0,2));
                To(2);
                Assert.AreEqual(Owner.Jaws,Part().Owner);
                Assert.AreEqual((1,0,0),Totals);
                Assert.AreEqual(1,Feedbacks.Count(f=>f.Cue==CueKind.Detachment));
                var facts=Finish();
                previous ??= facts;
                CollectionAssert.AreEqual(previous,facts);
            }
        }

        [Test]
        public void CaptureIncludesWorkingPoseAndOriginalTime()
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            var input = UnityEngine.Object.Instantiate(prefab).GetComponent<GestureInput>();
            router = input.Router;
            var check = Start(Target(Plug,Step(Tool.Loop)));
            Assert.IsTrue(check.Valid,check.Reason);
            var driver = input.GetComponent<ToolDriver>();
            var log = new EpisodeLog(live.Loop,"sample","plane","test",character:live,replayFps:30);
            try
            {
                driver.Bind(input,live,surface,camera,live.Layout.Support);
                driver.SetCorrection(Vector2.zero,1);
                input.Capture = log;
                input.Router.SetMode(GestureMode.Tool);
                var px = camera.WorldToScreenPoint(live.Layout[0].Position);
                driver.Record("touch",.05,new TouchSample(8,Phase.Began,px,.05));
                input.Router.Handle(8,Phase.Began,px,.05);
                driver.AdvanceTo(.25);
                log.Dispose();
                var text = File.ReadAllText(log.FilePath);
                StringAssert.Contains("\"type\":\"pose\"",text);
                StringAssert.Contains("\"Points\"",text);
                StringAssert.Contains("\"touchId\":8",text);
                StringAssert.Contains("\"frame\":2",File.ReadLines(log.FilePath).Single(s=>s.Contains("\"type\":\"touch\"")));
                StringAssert.Contains("\"normalizedAt\"",text);
            }
            finally
            {
                log.Dispose();
                UnityEngine.Object.DestroyImmediate(input.gameObject);
                File.Delete(log.FilePath);
            }
        }
    }
}
#endif
