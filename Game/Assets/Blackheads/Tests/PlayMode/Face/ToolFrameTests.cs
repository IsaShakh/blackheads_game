#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blackheads.Face;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Blackheads.Tests
{
    public sealed class ToolFrameTests
    {
        const string Assets = "Assets/Blackheads/Face/";
        const string Nose = "Assets/Blackheads/Scenes/Nose.unity";
        LoopView loop;
        ToolDriver driver;
        ExampleLayouts examples;
        string folder, previous;
        Snapshot Now => driver.Current;
        int fps;

        [UnitySetUp]
        public IEnumerator Load()
        {
            previous = SessionSettingsView.EditorStorageDirectory;
            folder = Path.Combine(Application.temporaryCachePath,Guid.NewGuid().ToString("N"));
            SessionSettingsView.EditorStorageDirectory = folder;
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(Nose,new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            driver = Object.FindFirstObjectByType<ToolDriver>();
            Physics.SyncTransforms();
            Assert.Zero(loop.Session.InitialCount);
            examples = new ExampleLayouts(driver,AssetDatabase.LoadAssetAtPath<CharacterProfile>(
                Assets+"Variant02/ToolsProfile.asset"),loop.ShapesExport,
                sheet:AssetDatabase.LoadAssetAtPath<TextAsset>(Assets+"Tissue/Sheet.bytes"));
            fps = int.Parse(Environment.GetEnvironmentVariable("A723_FPS") ?? "30");
            Assert.IsTrue(fps==30 || fps==60);
        }

        [TearDown]
        public void Close()
        {
            LoopView.EditorLaunchForNextLoad = false;
            SessionSettingsView.EditorStorageDirectory = previous;
            if (Directory.Exists(folder)) Directory.Delete(folder,true);
        }

        PreparedSession Start(string name)
        {
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            var result = examples.Open(name);
            Assert.IsTrue(result.Valid,result.Reason);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            var p = driver.Prepared;
            Assert.AreSame(p.Session,loop.Character);
            Assert.AreSame(p.Session,driver.Character);
            Assert.AreSame(loop.Session.Current,Now);
            Assert.AreEqual(731,p.Seed);
            Assert.AreEqual(p.Run,Now.Run);
            Assert.AreEqual(p.Settings,driver.AppliedSettings);
            Assert.AreEqual(p.Sites.Count(s=>s.Active),p.Proofs.Count);
            Assert.IsFalse(loop.Session.SoundEnabled || loop.Session.HapticsEnabled);
            return p;
        }

        static string Hash(TextAsset asset)
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(asset.bytes)).Replace("-","").ToLowerInvariant();
        }

        [TestCase("mixed"),TestCase("08-both"),TestCase("direct-blade"),Timeout(1200000)]
        public void MatchKeysAcrossViews(string name)
        {
            var root = Environment.GetEnvironmentVariable("A723_OUT");
            var cases = Environment.GetEnvironmentVariable("A723_CASES");
            if (root!=null && cases!=null && !cases.Split(',').Contains(name)) Assert.Ignore("not selected");
            var reference = Play(name,null,null);
            var keys = new HashSet<int>(reference.frames.Where(f=>f.events.Length!=0)
                .SelectMany(f=>new[]{f.sample-1,f.sample,f.sample+1}));
            var observed = Play(name,root,keys);
            Assert.AreNotEqual(reference.run,observed.run);
            Assert.AreEqual(reference.frames.Count,observed.frames.Count);
            Assert.AreEqual(reference.inputs.Count,observed.inputs.Count);
            for (int step=0;step<reference.inputs.Count;step++)
                Assert.AreEqual(JsonUtility.ToJson(reference.inputs[step]),JsonUtility.ToJson(observed.inputs[step]));
            for (int i=0;i<reference.frames.Count;i++)
            {
                var a = reference.frames[i];
                var b = observed.frames[i];
                var shots = b.shots;
                b.shots = a.shots;
                a.run = b.run;
                Assert.AreEqual(JsonUtility.ToJson(a),JsonUtility.ToJson(b),$"{name} sample {i}");
                b.shots = shots;
            }
            CollectionAssert.AreEqual(loop.Session.Transitions.Select(t=>t.Sequence),
                observed.frames.SelectMany(f=>f.events));
            if (root!=null)
            {
                var path = Path.Combine(root,"episodes",name+".json");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using var output = new StreamWriter(new FileStream(path,FileMode.CreateNew));
                output.Write(JsonUtility.ToJson(observed));
            }
        }

        ReviewSeries Play(string name,string root,HashSet<int> marks)
        {
            var p = Start(name);
            var series = new ReviewSeries { layout=name,caseId="V1-"+name,sha=Environment.GetEnvironmentVariable("A723_SHA"),
                seed=p.Seed,fps=fps,run=p.Run,unity=Application.unityVersion,platform=Application.platform.ToString(),
                gpu=SystemInfo.graphicsDeviceType+" / "+SystemInfo.graphicsDeviceName,
                casesHash=Hash(Resources.Load<TextAsset>("SkinCases")),shapesHash=p.ShapesHash,
                episodesHash=Hash(Resources.Load<TextAsset>("SkinEpisodes")),
                sheetHash=Hash(AssetDatabase.LoadAssetAtPath<TextAsset>(Assets+"Tissue/Sheet.bytes")) };
            var output = marks==null ? null : root ?? folder;
            using var trace = new ReviewTrace(driver,output,name,fps);
            using var eye = output==null ? null : new EpisodeReview(loop,output);
            double now=0;
            int movie=0, stepIndex=0, transitions=0;
            int expected=0;
            foreach (var route in p.Proofs)
            {
                var site = p.Sites.Single(s=>s.Id==route.Id);
                var geometry = loop.Site(site.Id);
                var neighbours = Now.Parts.Where(x=>x.Key.Id!=site.Id).ToArray();
                foreach (var step in route.Steps)
                {
                    trace.Hide(now);
                    trace.Zone(loop,now,site.Zone);
                    var camera = loop.Camera;
                    var m = step.Frame.View.inverse;
                    camera.transform.SetPositionAndRotation(m.GetColumn(3),Quaternion.LookRotation(-m.GetColumn(2),m.GetColumn(1)));
                    camera.fieldOfView = 2*Mathf.Atan(1/step.Frame.Projection.m11)*Mathf.Rad2Deg;
                    double start = now;
                    series.Add(step,route,site.Zone,start);
                    trace.Choose(now,step.Tool);
                    bool gridTaken=false;
                    var last = step.Samples.Last();
                    int stepNo = ++stepIndex;
                    PartState Current() => Now.Parts.Single(x=>x.Key.Id==site.Id && x.Key.Part==step.Part);

                    void Save(double time,string stage,int video,bool key,bool grid=false,SkinSite background=null)
                    {
                        var state = Now;
                        var pos = background ?? geometry;
                        var items = loop.Parts.Bodies.OrderBy(b=>b.State.Key.Id).ThenBy(b=>b.State.Key.Part)
                            .Select(b=>new ReviewFrame.Piece(b,state)).ToArray();
                        var facts = loop.Session.Transitions.Skip(transitions).Select(t=>new ReviewFrame.Fact(t)).ToArray();
                        var changed = facts.Select(t=>t.Sequence).ToArray();
                        transitions += changed.Length;
                        var pose = driver.LastPose;
                        var focus = pos.Position;
                        var piece = items.Single(x=>x.id==site.Id && x.part==step.Part);
                        if (piece.visible && piece.owner=="Tray") focus=piece.local;
                        var row = new ReviewFrame { sample=series.frames.Count,movie=video,
                            id=pos.Id,kind=pos.Kind,site=pos.Site,part=step.Part,
                            run=state.Run,stage=stage,tool=step.Tool.ToString(),side=background==null ? route.Side :
                                p.Sites.Single(s=>!s.Active).Zone.Split('-')[0],
                            zone=background==null ? site.Zone : p.Sites.Single(s=>!s.Active).Zone,
                            at=time,snapshotAt=state.At,lastSequence=state.Sequence,events=changed,keys=facts,
                            poseIndex=trace.PoseCount,poseAt=trace.PoseAt,validPose=pose?.Valid ?? false,toolCenter=pose?.Center ?? default,
                            factors=pose?.Factors,score=state.Score,collected=state.CollectedCount,
                            remaining=state.RemainingCount,landings=state.Landings.Count,pieces=items,
                            focus=focus,normal=pos.Normal,head=driver.View.HeadToWorld,view=driver.View.View,
                            projection=driver.View.Projection };
                        series.frames.Add(row);
                        bool selected = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("A723_TOOL")) ||
                            Environment.GetEnvironmentVariable("A723_TOOL")==row.tool;
                        if (eye!=null && (root!=null || changed.Length>0))
                        {
                            if (root==null) video=-1;
                            grid |= root!=null && facts.Any(k=>k.Event is "AccessConfirmed" or "PartReleased" or "Collected");
                            string prefix = $"{name}/r{p.Run}-f{row.sample:D4}-s{state.Sequence}-i{pos.Id}p{step.Part}";
                            row.shots = eye.Capture(prefix,pos,focus,video,
                                selected && (key || marks.Contains(row.sample) || grid || changed.Length>0),selected && grid);
                        }
                    }

                    void Visit(double time,string label=null,bool key=false)
                    {
                        trace.Frame(time);
                        driver.AdvanceTo(time);
                        loop.Tick((float)(time-now));
                        now=time;
                        double elapsed=time-start;
                        bool grid=!gridTaken && elapsed+1e-9 >= (step.Tool switch {
                            ToolCode.Spatula=>.09, ToolCode.Tweezers=>.6, ToolCode.VidalNeedle=>.4,
                            ToolCode.Fingers=>.5, _=>.65 });
                        gridTaken |= grid;
                        bool display = Math.Abs(time-(double)movie/fps)<1e-9;
                        var part=Current();
                        string stage = label ?? (elapsed>last.At ? "recovery" :
                            !part.Linked ? part.Owner.ToString() : part.Path>0 ? "partial" :
                            elapsed<step.Samples[0].At ? "aim" : "load");
                        bool mark = display && (movie%fps==0 || elapsed < .15 || Math.Abs(elapsed-last.At)<.08 ||
                            (elapsed>last.At && movie%3==0) || step.Tool==ToolCode.Tweezers && movie%5==0);
                        Save(time,stage,display ? movie++ : -1,key || mark,grid);
                    }

                    void Until(double time,string label)
                    {
                        while ((double)movie/fps < time-1e-9) Visit((double)movie/fps);
                        Visit(time,label,true);
                    }

                    loop.Tick(0);
                    Save(now,"rest",-1,true);
                    if (name=="mixed" && stepNo==1)
                        Save(now,"background",-1,true,false,loop.Parts.PreparedSite(
                            p.Sites.ToList().FindIndex(s=>!s.Active)));
                    foreach (var group in step.Samples.GroupBy(t=>t.At))
                    {
                        double at = start+group.Key;
                        foreach (var t in group) trace.Send(t,at);
                        Until(at,group.First().Phase.ToString());
                    }
                    Until(start+step.Seconds+.35,"settled");
                    var part = Current();
                    if (step.Tool==ToolCode.VidalNeedle)
                        Assert.IsTrue(part.AccessB && part.Linked,$"{name}, {step.Tool}, {now:R}");
                    else
                    {
                        Assert.AreEqual(name=="direct-blade" ? Owner.Tray : Owner.Landed,part.Owner,$"{name}, {step.Tool}, {now:R}");
                        if (step.Part==route.Steps.Last().Part) expected++;
                    }
                    Assert.AreEqual(expected,Now.Score);
                    CollectionAssert.AreEqual(neighbours,Now.Parts.Where(x=>x.Key.Id!=site.Id));
                    if (name=="08-both" && stepNo==1)
                    {
                        Assert.IsTrue(Now.Parts.Single(x=>x.Key.Id==4 && x.Key.Part==1).Linked);
                        Assert.AreEqual(0,Now.Score);
                        Assert.AreEqual(2,site.Shape.Groups.Count);
                        Assert.AreEqual(.4,site.Shape.Groups[0].Share);
                        Assert.AreEqual(.6,site.Shape.Groups[1].Share);
                        var neighbour = p.Sites.Single(s=>s.Id==7).Shape.Groups.Single();
                        Assert.AreEqual(5,neighbour.Indices.Count);
                    }
                    if (name=="direct-blade")
                    {
                        var mount=Now.Mounts.Single();
                        var approved=p.Probe.Forward.Mounts.Single();
                        Assert.AreEqual((approved.CarrierId,approved.Slot,approved.LocalM,approved.Rotation),
                            (mount.CarrierId,mount.Slot,mount.LocalM,mount.Rotation));
                        int count=loop.Session.Transitions.Count;
                        trace.Hide(now);
                        loop.Tick(0);
                        Save(now,"hidden",-1,true);
                        Assert.IsFalse(series.frames.Last().pieces.Single().visible);
                        trace.Choose(now,step.Tool);
                        // A fresh pass over the cleared site reveals the same tray. No second placement.
                        double again=now;
                        series.Add(step,route,site.Zone,again);
                        foreach (var t in step.Samples)
                        {
                            trace.Send(t,again+t.At);
                            Until(again+t.At,"return-"+t.Phase);
                        }
                        Assert.IsTrue(series.frames.Last().pieces.Single().visible);
                        Until(again+step.Seconds+.35,"returned");
                        Assert.AreEqual(count,loop.Session.Transitions.Count);
                        Assert.AreEqual(3,count);
                        Assert.AreEqual(mount,Now.Mounts.Single());
                    }
                    if (stepNo==p.Proofs.Sum(r=>r.Steps.Count))
                    {
                        trace.Hide(now);
                        loop.Tick(0);
                        Save(now,"no-tool",-1,true);
                        trace.Zone(loop,now,site.Zone=="nose" ? "forehead" : "nose");
                        loop.Tick(0);
                        trace.Zone(loop,now,site.Zone);
                        loop.Tick(0);
                        Save(now,"zone-return",-1,true);
                        loop.SetLowDetail(true);
                        loop.SetLowDetail(false);
                        Save(now,"detail-return",-1,true);
                    }
                }
            }
            Assert.AreEqual((name=="direct-blade" ? 1 : 2,0,name=="direct-blade" ? 1 : 0),
                (Now.Score,Now.RemainingCount,Now.CollectedCount));
            Assert.AreEqual(name=="mixed" ? 2 : name=="08-both" ? 3 : 0,Now.Landings.Count);
            Assert.AreEqual(1,loop.Session.Transitions.Count(t=>t.Event==EventKind.Completed));
            return series;
        }
        [Test]
        public void MenuKeepsOriginalPoolAndRejectedDraft()
        {
            var first=Start("mixed");
            Button Button(string name) => driver.GetComponentsInChildren<Button>().Single(b=>b.name==name);
            Slider Slider(string name) => driver.GetComponentsInChildren<Slider>().Single(s=>s.name==name);
            foreach (var density in new[]{0f,1f})
            {
                var old=Now.Run;
                Button("Session Settings").onClick.Invoke();
                Slider("Density").value=density;
                Canvas.ForceUpdateCanvases();
                Button("Start Session").onClick.Invoke();
                Assert.AreNotEqual(old,Now.Run);
                Assert.AreEqual(density,driver.AppliedSettings.Density);
                Assert.AreEqual(9,driver.Prepared.Sites.Single(s=>!s.Active).Kind);
                Assert.IsFalse(Now.Parts.Single(s=>s.Key.Id==7).AccessB);
                Assert.AreEqual(density==1,Now.Parts.Any(s=>s.Key.Id==4));
                CollectionAssert.AreEqual(first.Pool,driver.Prepared.Pool);
                TestContext.WriteLine($"Density {density}, Run {Now.Run}, remaining {Now.RemainingCount}, background 09");
            }
            var run=Now.Run;
            loop.RestartSession();
            Assert.AreNotEqual(run,Now.Run);
            CollectionAssert.AreEqual(first.Pool,driver.Prepared.Pool);
            Assert.AreEqual(2,Now.RemainingCount);
            var blade=Start("direct-blade");
            var snapshot=Now;
            Button("Session Settings").onClick.Invoke();
            Button("Advanced").onClick.Invoke();
            Slider("Depth").value=1;
            Button("Start Session").onClick.Invoke();
            Assert.IsTrue(Button("Start Session").isActiveAndEnabled);
            Assert.AreEqual(1,driver.GetComponent<SessionSettingsView>().Draft.Depth);
            Assert.AreEqual(blade.Settings,driver.AppliedSettings);
            Assert.AreSame(blade.Session,driver.Character);
            Assert.AreSame(snapshot,Now);
            TestContext.WriteLine($"Layout refusal, Depth 1, preserved Run {Now.Run}");
        }

        [Test]
        public void JournalStopsAtRebind()
        {
            var first=Start("direct-blade");
            var log=Path.Combine(folder,"journals","before.jsonl");
            using (var trace=new ReviewTrace(driver,folder,"before",fps))
            {
                trace.Choose(0,ToolCode.Spatula);
                trace.Frame(0);
            }
            var previousBytes=File.ReadAllBytes(log);
            loop.RestartSession();
            Assert.AreNotEqual(first.Run,Now.Run);
            using (var trace=new ReviewTrace(driver,folder,"after",fps))
            {
                trace.Choose(0,ToolCode.Loop);
                trace.Frame(0);
            }
            CollectionAssert.AreEqual(previousBytes,File.ReadAllBytes(log));
            foreach (var line in File.ReadLines(Path.Combine(folder,"journals","after.jsonl")))
                StringAssert.Contains($"\"run\":{Now.Run},",line);
        }

        static int[] ResourcesNow() => new[]{
            Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Length,
            Resources.FindObjectsOfTypeAll<RenderTexture>().Length,
            Resources.FindObjectsOfTypeAll<Texture2D>().Length,
            Resources.FindObjectsOfTypeAll<Mesh>().Length,
            Resources.FindObjectsOfTypeAll<Material>().Length,
            Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None).Length };

        [UnityTest,Timeout(180000)]
        public IEnumerator RestoreAfterCancelErrorAndUnload()
        {
            var current=Start("direct-blade");
            loop.enabled=false;
            loop.enabled=true;
            Assert.AreSame(current.Session,driver.Character);
            var view=loop.Camera;
            var target=RenderTexture.active;
            var initial=loop.Skin.GetFloat("_Diagnostic");
            var high=loop.Appearance.LowDetail;
            for (int i=0;i<4;i++)
            {
                var before=ResourcesNow();
                Camera camera;
                using (var probe=new EpisodeReview(loop,folder))
                {
                    camera=probe.Eye;
                    Assert.AreNotSame(view,camera);
                    var site=loop.Site(4);
                    void Check()
                    {
                        if (i==1) throw new OperationCanceledException();
                        if (i==2) throw new IOException();
                    }
                    void Save() => probe.Capture("trial"+i+"/sample",site,site.Position,0,false,false,Check);
                    if (i==1) Assert.Throws<OperationCanceledException>(Save);
                    else if (i==2) Assert.Throws<IOException>(Save);
                    else Save();
                    Assert.AreSame(target,RenderTexture.active);
                    Assert.AreEqual(initial,loop.Skin.GetFloat("_Diagnostic"));
                    Assert.AreEqual(high,loop.Appearance.LowDetail);
                }
                yield return null;
                yield return null;
                Assert.IsTrue(!camera);
                if (i>0) CollectionAssert.AreEqual(before,ResourcesNow(),"camera, RT, texture, mesh, material, objects");
            }
            var scene=loop.gameObject.scene;
            var empty=SceneManager.CreateScene("After review");
            using (var probe=new EpisodeReview(loop,folder))
            {
                SceneManager.SetActiveScene(empty);
                yield return SceneManager.UnloadSceneAsync(scene);
                yield return null;
                Assert.IsTrue(!probe.Eye && !loop);
            }
        }

    }
}
#endif
