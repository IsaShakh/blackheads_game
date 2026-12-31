#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using V3 = System.Numerics.Vector3;
using Tool = Blackheads.Session.ToolCode;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
#pragma warning disable CS0649
    [Serializable] internal sealed class EpisodeIndex
    {
        [Serializable] internal class Spec { public string id, input, expected; }
        [Serializable] internal class Source
        {
            public string file, caseId, input, expected, regression, article;
            public int row;
            public string[] timing;
        }
        public int version, seed, diagnosticSeed;
        public string meshVersion;
        public string[] tools, matrix;
        public Spec[] episodes;
        public Source[] sources;
        public static EpisodeIndex Load() =>
            JsonUtility.FromJson<EpisodeIndex>(Resources.Load<TextAsset>("SkinEpisodes").text);
    }
#pragma warning restore CS0649

    // Calibrated trials use the K7 plane. Diagnostic trials keep the real 22
    // anchors of Face02. Only the driver and the session write gameplay state.
    public abstract class EpisodeRig : RouteFixture
    {
        protected GestureInput input;
        protected ToolDriver driver;
        protected LoopSession Session => live.Loop;
        protected Snapshot State => Session.Current;
        protected PartState Part(int id=4,int part=0) =>
            State.Parts.Single(p=>p.Key.Id==id && p.Key.Part==part);
        protected (int,int,int) Totals => (State.Score,State.CollectedCount,State.RemainingCount);
        protected readonly List<ToolPose> Poses = new();
        protected readonly List<Feedback> Feedbacks = new();
        readonly List<string> facts = new();
        readonly Dictionary<string,long> sources = new();
        Mesh plane;
        CharacterSession flat, face;
        SupportQuery diagnosticQuery;
        EpisodeLog log;
        EpisodeIndex index;
        protected bool OnFace;
        protected Placement[] placed;
        protected double now;
        protected int fps;
        protected bool skip;
        protected string caseId;
        int tick, ordinal;
        string exportPath;
        string settingsFolder,previousFolder;

        [SetUp]
        public void ReferenceSurface()
        {
            previousFolder=SessionSettingsView.EditorStorageDirectory;
            settingsFolder=Path.Combine(Application.temporaryCachePath,Guid.NewGuid().ToString("N"));
            SessionSettingsView.EditorStorageDirectory=settingsFolder;
            index = EpisodeIndex.Load();
            plane = surface.sharedMesh;
            Assert.IsTrue(Start().Valid);
            flat = live;
            face = null;
            diagnosticQuery = null;
            sources.Clear();
        }

        protected void Begin(string name,int rate=30,bool skipFrame=false,string variant="normal")
        {
            CloseTrial();
            caseId = name;
            fps = rate;
            skip = skipFrame;
            ordinal = 0;
            facts.Clear();
            var folder = Environment.GetEnvironmentVariable("BLACKHEADS_EPISODES");
            exportPath = null;
            if (string.IsNullOrEmpty(folder)) return;
            Directory.CreateDirectory(folder);
            exportPath = Path.Combine(folder,$"{name}-{fps}-{(skip ? "skip" : variant)}.jsonl");
            File.WriteAllText(exportPath,"");
        }

        protected string[] Finish()
        {
            CloseTrial();
            return facts.ToArray();
        }

        [TearDown]
        public void RestoreSettings()
        {
            try { CloseTrial(); }
            finally
            {
                SessionSettingsView.EditorStorageDirectory=previousFolder;
                if (Directory.Exists(settingsFolder)) Directory.Delete(settingsFolder,true);
            }
        }

        public void CloseTrial()
        {
            if (!input) return;
            try
            {
                input.Capture = null;
                if (log==null) return;
                log.Dispose();
                Assert.IsFalse(log.Incomplete,caseId);
                if (exportPath!=null)
                {
                    using var file = File.OpenRead(log.FilePath);
                    using var combined = new FileStream(exportPath,FileMode.Append,FileAccess.Write);
                    file.CopyTo(combined);
                }
                File.Delete(log.FilePath);
                // Sequence also counts intermediate pose publications. Compare
                // ordered facts, retaining the absolute sequence in the K8 file.
                long previous=0;
                foreach (var e in Session.Transitions)
                {
                    Assert.AreEqual(State.Run,e.Key.Run);
                    Assert.Greater(e.Sequence,previous);
                    previous=e.Sequence;
                    facts.Add(FormattableString.Invariant(
                        $"{ordinal}/{Math.Round(e.At,9):R}/{e.Event}/{e.Key.Id}.{e.Key.Part}/{e.Tool}/{e.Before}/{e.After}/{e.State.CarrierId}/{e.State.Linked}/{e.State.AccessB}/{e.Score}/{e.CollectedCount}/{e.RemainingCount}"));
                }
                facts.Add($"{ordinal}/end/{Totals}");
                foreach (var p in State.Parts)
                    facts.Add(FormattableString.Invariant(
                        $"{p.Key.Id}.{p.Key.Part}/{p.Owner}/{p.Phase}/{p.AccessB}/{p.Linked}/{Math.Round(p.Path,8):R}/{Math.Round(p.Volume,8):R}"));
            }
            finally
            {
                log=null;
                Object.DestroyImmediate(input.gameObject);
            }
        }

        protected static Shape Form(int kind,bool release=true) => kind switch
        {
            1=>Plug, 2=>Closed, 3=>Macro,
            4=>Shape.Grain(release,V3.One*.0001f,System.Numerics.Vector2.One*.001f,.1,.1,.3),
            5=>Shape.Drop(.2,.1,.5,.4,.25),
            6=>Shape.Funnel(.002,.1,.3,.1,.4,.4,.5,.001),
            7=>Shape.Hair(.005,.002,.001,.2,.2),
            8=>Shape.Bundle(new[]{.003,.003,.003,.003,.003},.0005,.0001,
                new StrandGroup(1,.001,.25,.4,0,1,2,3,4)),
            9=>Shape.Filament(.001,.0002,.2,.4,.8,.5),
            10=>Shape.Flake(.2,.1,.4),
            _=>throw new ArgumentOutOfRangeException(nameof(kind))
        };

        protected Placement Site(Shape shape,int id=4,float x=0,float y=0,float radius=.0005f,string zone="nose") =>
            new(id,zone,new Anchor(0,new Vector3(.5f-(x+y)/40,.25f+y/40,.25f+x/40)),
                id,radius,version,shape);

        protected Placement Background(int kind,float x=0) =>
            new((byte)kind,"nose",Site(Plug,x:x).Anchor,100+kind,.0004f,version);

        Face.SkinCatalog backgroundCatalog;

        // The presentation assembly owns background sites, which have no K3 key.
        // Replay the actual measured poses through its private contact projection.
        // Keep the graphics API unchanged until the frame comparison in V3.
        protected double SurfacePressure(Placement patch)
        {
            Assert.IsFalse(patch.Active);
            if (backgroundCatalog==null)
            {
                const string root="Assets/Blackheads/Face/Variant02/";
                var profile=AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"ToolsProfile.asset");
                using var serialized=new SerializedObject(profile);
                var mesh=(Mesh)serialized.FindProperty("mesh").objectReferenceValue;
                var asset=AssetDatabase.LoadAssetAtPath<TextAsset>(root+"SkinShapes.json");
                backgroundCatalog=new Face.SkinCatalog(asset,EpisodeIndex.Load().meshVersion,mesh);
            }
            var assembly=typeof(Face.SkinCatalog).Assembly;
            var siteType=assembly.GetType("Blackheads.Face.SkinSite",true);
            var pose=siteType.GetField("Pose",BindingFlags.NonPublic|BindingFlags.Instance);
            var project=assembly.GetType("Blackheads.Face.CarrierSlots",true)
                .GetMethod("SurfaceAt",BindingFlags.NonPublic|BindingFlags.Static);
            var location=live.Layout.Support.Geometry.Resolve(patch.Binding);
            var site=Activator.CreateInstance(siteType,BindingFlags.NonPublic|BindingFlags.Instance,null,
                new object[]{backgroundCatalog,location,patch.Site,(int)patch.Kind,0,patch.Kind==12,default(Shape),null},null);
            double peak=0,last=0;
            foreach(var p in Poses)
            {
                if (!p.Valid || p.At<=last) continue;
                var value=(SurfacePose)project.Invoke(null,new object[]{site,p,p.At-last});
                pose.SetValue(site,value);
                peak=Math.Max(peak,value.Pressure);
                last=p.At;
            }
            var restored=(SurfacePose)project.Invoke(null,new object[]{site,null,3d});
            Assert.AreEqual(default(SurfacePose),restored);
            return peak;
        }

        protected void Prepare(bool diagnostic)
        {
            CloseTrial();
            OnFace = diagnostic;
            Poses.Clear();
            Feedbacks.Clear();
            now=0;
            tick=1;
            skipped=false;
            skipFrom=0;
            firstInput=double.PositiveInfinity;
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Blackheads/Input/Tools.prefab");
            input=Object.Instantiate(prefab).GetComponent<GestureInput>();
            driver=input.GetComponent<ToolDriver>();
            driver.UseReplayClock=true;
            router=input.Router;
            camera.aspect=.5625f;
            camera.orthographicSize=diagnostic ? .06f : .05f;
            camera.nearClipPlane=.001f;
            camera.transform.localPosition=Vector3.back*(diagnostic ? .065f : .1f);
            if (!diagnostic) surface.sharedMesh=plane;
            else
            {
                const string root="Assets/Blackheads/Face/Variant02/";
                var profile=AssetDatabase.LoadAssetAtPath<CharacterProfile>(root+"Character.asset");
                using var serialized=new SerializedObject(profile);
                surface.sharedMesh=(Mesh)serialized.FindProperty("mesh").objectReferenceValue;
                face ??= profile.OpenSupported(surface,new GestureRouter(),
                    AssetDatabase.LoadAssetAtPath<TextAsset>(root+"Support.bytes").bytes,
                    AssetDatabase.LoadAssetAtPath<TextAsset>(root+"Eligibility.bytes").bytes);
            }
            Physics.SyncTransforms();
        }

        protected void Diagnostic(string label,int changed=0,Shape special=default,bool domes=false)
        {
            Prepare(true);
            var sites=new List<Placement>();
            for(int i=0;i<face.Layout.Count;i++)
            {
                var t=face.Layout[i];
                Assert.IsTrue(face.TryGetPoreZone(t.Id,out var zone));
                if (domes)
                {
                    if (t.Id is 9 or 10 or 19 or 20)
                        sites.Add(new Placement(100+t.Id,zone,new Anchor(t.Triangle,t.Weights),i,.0006f,
                            face.Layout.Support.SupportHash,Closed));
                    continue;
                }
                sites.Add(new Placement(t.Id,zone,new Anchor(t.Triangle,t.Weights),i,.0005f,
                    face.Layout.Support.SupportHash,t.Id==changed ? special : Plug));
            }
            Assert.AreEqual(domes ? 4 : 22,sites.Count);
            Connect(face,label,sites.ToArray());
        }

        protected void Open(string label,params Placement[] sites)
        {
            Prepare(false);
            Connect(flat,label,sites);
        }

        void Connect(CharacterSession source,string label,Placement[] sites)
        {
            placed=sites;
            var active=sites.Where(s=>s.Active).ToArray();
            var gauges=new ScrapeLimits(source.Layout.Support.SupportHash,.0008,.001,.5);
            // Isolated input allows a trial to exercise both sides of access B.
            live=source.WithPlacements(active,active.Select(s=>s.Definition(gauges)).ToArray(),
                isolated:router,seed:OnFace ? index.diagnosticSeed : index.seed);
            // Same immutable mesh within one test. Each trial still gets its own
            // session, router, contacts and driver. Do not retain across fixtures.
            if (OnFace) diagnosticQuery ??= new SupportQuery(surface,live.Layout.Support);
            driver.Bind(input,live,surface,camera,live.Layout.Support,OnFace ? diagnosticQuery : null);
            driver.SetCorrection(Vector2.zero,1);
            driver.TissueCarrier=(PartKey key,Vector2 sheet,out Mount mount)=>
            {
                mount=new Mount(key,17,new V3(sheet.x,sheet.y,0),System.Numerics.Quaternion.Identity,9,V3.UnitX);
                return true;
            };
            Capture(label);
        }

        protected void Capture(string label)
        {
            driver.Posed+=Poses.Add;
            Session.FeedbackRequested+=Feedbacks.Add;
            var key=$"{caseId}/{++ordinal}/{label}";
            if (!sources.TryGetValue(key,out var original)) sources.Add(key,original=State.Run);
            log=input.Capture=new EpisodeLog(Session,caseId,OnFace ? "Face02" : "K7-plane",
                Environment.GetEnvironmentVariable("BLACKHEADS_TEST_SHA") ?? Application.buildGUID,
                8192,live,label,fps,original,placed);
            router.SetMode(GestureMode.Tool,0);
            driver.Record("view",0);
        }

        protected void Select(Tool tool) => router.SelectTool((ToolKind)((int)tool-1),now);
        protected Vector2 Px(float x,float y=0) =>
            camera.WorldToScreenPoint(new Vector3(x-(OnFace ? 0 : 10),y-(OnFace ? 0 : 10),0)*.001f);
        protected Vector2 TargetPx(int id=4)
        {
            var p=Enumerable.Range(0,live.Layout.Count).Select(i=>live.Layout[i]).Single(t=>t.Id==id);
            return camera.WorldToScreenPoint(p.Position);
        }

        protected void Send(Phase phase,double at,Vector2 point,int id=8,bool ui=false)
        {
            firstInput=Math.Min(firstInput,at);
            log.PlaybackFrame=(int)Math.Ceiling(at*fps-1e-8);
            driver.Record("touch",at,new TouchSample(id,phase,point,at,ui));
            router.Handle(id,phase,point,at,ui);
        }

        // All measured knots for the current segment are queued before rendering
        // its prefix. Never split two fingers sharing the same timestamp.
        bool skipped;
        double firstInput;
        protected double skipFrom;
        protected void RenderPrefix(double at)
        {
            Assert.GreaterOrEqual(at,now);
            while ((double)tick/fps < at-1e-10)
            {
                int frame=tick++;
                if ((double)frame/fps<=now) continue;
                log.PlaybackFrame=frame;
                if (skip && !skipped && frame>=2 && (double)frame/fps>firstInput && frame>=skipFrom*fps-1e-8)
                {
                    skipped=true;
                    driver.Record("skip-display",(double)frame/fps);
                    continue;
                }
                driver.AdvanceTo((double)frame/fps);
            }
            log.PlaybackFrame=(int)Math.Ceiling(at*fps-1e-8);
        }

        protected void To(double at)
        {
            RenderPrefix(at);
            driver.AdvanceTo(at);
            now=at;
            log.Flush();
        }

        protected void Hold(Tool tool,Vector2 pixel,double from,double until,Phase last=Phase.Ended)
        {
            Select(tool);
            Send(Phase.Began,from,pixel);
            Send(last,until,pixel);
            To(until);
        }

        protected void Squeeze(double at,double end,float inner=3,float center=0)
        {
            Select(Tool.Fingers);
            foreach(int i in new[]{-1,1}) Send(Phase.Began,at,Px(center+i*4),i<0 ? 8 : 2);
            foreach(int i in new[]{-1,1}) Send(Phase.Moved,at+.2,Px(center+i*inner),i<0 ? 8 : 2);
            foreach(int i in new[]{-1,1}) Send(Phase.Ended,end,Px(center+i*inner),i<0 ? 8 : 2);
            To(end);
        }

        protected void Land(PartKey key,double at,float x=0,float y=0)
        {
            var p=new V3((x-10)*.001f,(y-10)*.001f,0);
            var w=new V3(.5f-(x+y)/40,.25f+y/40,.25f+x/40);
            Assert.IsTrue(driver.Register(new LandingData(key,at,0,w,p,-V3.UnitZ,V3.UnitX,
                new[]{p,p+V3.UnitX*.0001f,p+V3.UnitY*.0001f})));
        }

        protected void Blade(double at,float x,float to,float y,double duration=.08)
        {
            Select(Tool.Spatula);
            Send(Phase.Began,at,Px(x,y));
            Send(Phase.Ended,at+duration,Px(to,y));
            To(at+duration);
        }

        protected void Drive(Tool tool,double at,int id=4,int part=0,ActionKind action=ActionKind.Load,
            double strength=1,double distance=.01,double seconds=2,bool center=true,bool edge=true)
        {
            firstInput=Math.Min(firstInput,at);
            var p=Part(id,part);
            bool sheet=tool is Tool.Strip or Tool.Tissue;
            Mount? seat=sheet || tool is Tool.Spatula or Tool.Vacuum ?
                new Mount(p.Key,(int)tool,default,System.Numerics.Quaternion.Identity,sheet ? 0 : -1,
                    sheet ? V3.UnitX : default) : null;
            Session.Timeline.Push(at,new Drive(p.Key,tool,p:p.Kind==10 ? 0 : strength,t:strength,c:strength,
                distanceM:distance,distanceAfterBM:distance,intervalSeconds:seconds,freeCorner:true,
                centerCrossed:center,edgeReachable:edge,jawOpeningMeters:.005,action:action),seat);
        }
    }
}
#endif
