#if UNITY_EDITOR
using System.Collections;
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
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed class FingerPairViewTests : IPathProbe
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;
        GestureRouter router;
        ToolDriver driver;
        CharacterProfile profile;
        SkinCatalog catalog;
        Camera proof;
        Snapshot Now => driver.Current;
        Vector2 Pixel(Vector3 point) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(point));

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            driver = Object.FindFirstObjectByType<ToolDriver>();
            router = driver.GetComponent<GestureInput>().Router;
            profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset");
            catalog = new SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"SkinShapes.json"),
                loop.Character.MeshVersion,loop.Rest.sharedMesh);
            Physics.SyncTransforms();
            proof = new GameObject("K7 layout check").AddComponent<Camera>();
            proof.CopyFrom(loop.Camera);
            proof.enabled = false;
            proof.orthographic = true;
            proof.orthographicSize = .090f;
            proof.aspect = 1;
            proof.transform.SetPositionAndRotation(new Vector3(0,0,-.116f),Quaternion.identity);
            proof.nearClipPlane = .001f;
            proof.farClipPlane = .4f;
            BeginCapture();
        }

        [TearDown]
        public void Close()
        {
            LoopView.EditorLaunchForNextLoad = false;
            if (driver && driver.Current != null && loop)
            {
                double at = loop.Session.Timeline.ActiveSeconds+.001;
                router.Handle(1,Phase.Canceled,Vector2.zero,at);
                driver.AdvanceTo(at);
            }
            EndCapture();
            if (proof) Object.Destroy(proof.gameObject);
        }

        // Only the K7 layout proof supplies a Drive. Every displayed transition
        // below is produced by timestamped touches through the actual Tools prefab.
        public bool Replay(in RouteStep step,in PartState part,Snapshot current,out Drive drive,out Mount? mount)
        {
            drive = new Drive(part.Key,step.Tool,p:1,c:1,
                action:step.Tool==ToolCode.VidalNeedle ? ActionKind.Confirm : ActionKind.Load);
            mount = null;
            return part.Linked;
        }

        MeshRenderer[] Pads => loop.GetComponentsInChildren<MeshRenderer>()
            .Where(r => r.enabled && r.name.StartsWith("Finger pad ")).OrderBy(r=>r.name).ToArray();
        PartState Part => Now.Parts.Single();
        ToolPose Pose => driver.LastPose.Value;
        bool Bead => loop.GetComponentsInChildren<MeshRenderer>().Any(r=>r.name=="Blood 101" && r.enabled);
        Vector3 center, x, n;
        double time;
        Matrix4x4 projection, view;
        string label;

        void Open(string zone,float mmX,float mmY,int kind=0,float width=24,float yaw=0)
        {
            var ray = new Ray(new Vector3(mmX,mmY,-116)*.001f,Vector3.forward);
            Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.3f));
            var site = new NoseLayout.Surface(loop.Rest.sharedMesh).Resolve(new NoseLayout.Binding
                { id=101,triangle=hit.triangleIndex,weights=hit.barycentricCoordinate });
            center = site.Position;
            n = site.Normal;
            x = Vector3.Cross(n,Vector3.up).normalized;
            if (kind==0) Assert.IsTrue(loop.TryOpenTools(profile),loop.ProfileError);
            else
            {
                var a = new Anchor(site.Triangle,site.Weights);
                var u = x*.00042f;
                var v = Vector3.Cross(n,u);
                Vector3[] Box(Vector3 p) => new[] {p+u+v,p+u-v,p-u-v,p-u+v};
                var area = new Footprint(a,new[]{Box(center)},.0002f);
                var pair = new Footprint(a,new[]{Box(center+u*1.6f),Box(center-u*1.6f)},.0002f);
                var squeeze = new RouteStep(ToolCode.Fingers,0,3,proof,pair,area);
                var route = kind==3 ? new Route(101,new RouteStep(ToolCode.VidalNeedle,0,3,proof,area),squeeze)
                    : new Route(101,squeeze);
                var hash = loop.Layout.Support.SupportHash;
                var target = new Placement(101,zone,a,101,(float)catalog[kind].radiusM,hash,catalog.Shapes()[kind-1],route);
                Assert.IsTrue(loop.TryOpenTools(profile,catalog,new[]{target},
                    new ScrapeLimits(hash,.0008,.001,.5),0,this),loop.ProfileError);
            }
            loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Assert.IsTrue(loop.SelectZone(zone));
            loop.Camera.aspect = 9f/16;
            loop.Navigate(center,width*.001f,true);
            if (yaw!=0)
            {
                var px = Pixel(center);
                router.Handle(7,Phase.Began,px,0);
                router.Handle(7,Phase.Moved,px-Vector2.right*(yaw*loop.Camera.pixelWidth/95),.01);
                router.Handle(7,Phase.Ended,px,.02);
            }
            for (int i=0;i<60;i++) loop.Tick(1f/30);
            router.SelectTool(kind==3 ? ToolKind.VidalNeedle : ToolKind.Fingers);
            router.SetMode(GestureMode.Tool);
            loop.Tick(1f/60);
            projection = loop.Camera.projectionMatrix;
            view = loop.Camera.worldToCameraMatrix;
            time = 0;
            label = kind==0 ? zone+(mmX<0 ? "R" : "L") : "kind0"+kind;
        }

        void Finger(int id,Phase phase,double at,float mm) =>
            router.Handle(id,phase,Pixel(center+x*(mm*.001f)),at);

        void Pair(Phase phase,double at,float a,float b)
        {
            Finger(8,phase,at,a);
            Finger(2,phase,at,b);
        }

        void Show(double at)
        {
            driver.AdvanceTo(at);
            loop.Tick((float)(at-time));
            time = at;
            Assert.AreEqual(view,loop.Camera.worldToCameraMatrix);
            Assert.AreEqual(projection,loop.Camera.projectionMatrix);
            Record();
        }

        void Hold(double through)
        {
            while (time+1.0/30 < through-1e-6) Show(time+1.0/30);
            Show(through);
        }

        void Squeeze(double at,float a,float b,float end,int frames=6)
        {
            Pair(Phase.Began,at,a,b);
            Show(at);
            Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
            Assert.AreEqual(51,Pose.Points.Length);
            Assert.IsTrue(Pose.Factors[0]==0 && Pose.Factors[1]==0);
            Shot(time<1 ? "seated" : "regrip");
            for (int i=1;i<=frames;i++)
            {
                double next = at+.2*i/frames;
                Pair(Phase.Moved,next,Mathf.Lerp(a,-end,(float)i/frames),Mathf.Lerp(b,end,(float)i/frames));
                Show(next);
                Assert.IsTrue(Pose.Valid,$"{label} step {i} {driver.Fingers.LastRejection}");
            }
        }

        void Release(int first)
        {
            double at = time+.01;
            Finger(first,Phase.Ended,at,first==8 ? -3.1f : 3.1f);
            Show(at);
            Assert.IsFalse(loop.Fingers.Loaded);
            float peak = loop.Skin.GetVector("_PadMid").w;
            Finger(10-first,Phase.Ended,at+.01,first==8 ? 3.1f : -3.1f);
            Show(at+.04);
            Assert.Less(loop.Skin.GetVector("_PadMid").w,peak);
            Shot("return");
            Hold(at+.15);
            Assert.AreEqual(2,Pads.Length,"Withdraw the tips before hiding either mesh");
            Assert.Zero(loop.Skin.GetVector("_PadLight").x);
            Hold(at+.48);
            Assert.IsEmpty(Pads);
            Assert.Zero(loop.Skin.GetVector("_PadLight").w);
            Shot("after");
        }

        [TestCase(1,0)]
        [TestCase(-1,0)]
        [TestCase(-1,1)]
        [TestCase(1,-1)]
        public void OneRidgeVisibleGap(int side,int lead)
        {
            Open("jaw",32*side,-38);
            label += lead==0 ? "" : lead>0 ? "A" : "B";
            Shot("rest");
            Record();
            Finger(8,Phase.Began,.01,-4-.5f*lead);
            Hold(.21);
            Assert.AreEqual(1,Pads.Length);
            Assert.Zero(loop.Skin.GetVector("_PadA").w);
            Shot("hover");
            Finger(2,Phase.Began,.25,4-.5f*lead);
            Show(.25);
            Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
            Assert.IsNull(Pose.Key);
            Assert.AreEqual(2,Pads.Length);
            Shot("seated");
            float end = lead==0 ? 3.06f : 3.5f;
            for (int i=1;i<=6;i++)
            {
                double t = .25+.2*i/6;
                if (lead>=0) Finger(8,Phase.Moved,t,Mathf.Lerp(-4-.5f*lead,-end,i/6f));
                if (lead<=0) Finger(2,Phase.Moved,t,Mathf.Lerp(4-.5f*lead,end,i/6f));
                Show(t);
            }
            Hold(.64);
            Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
            var mid = loop.Skin.GetVector("_PadMid");
            var axis = loop.Skin.GetVector("_PadAxis");
            var half = loop.Skin.GetVector("_PadNormal").w;
            var a = loop.Skin.GetVector("_PadA");
            var b = loop.Skin.GetVector("_PadB");
            Assert.That(new[]{a.w,b.w},Is.EqualTo(Pose.Factors.Take(2)).Within(.002));
            if (lead==0) Assert.That(Mathf.Abs(axis.w),Is.LessThan(.02));
            else
            {
                Assert.Positive(lead*(a.w-b.w));
                Assert.Positive(lead*axis.w);
            }
            // Sample the signed section through the actual material parameters.
            int ridges = 0;
            float last = 0;
            bool ascending = false;
            for (int i=-200;i<=200;i++)
            {
                float u = (i*.01f-axis.w)/half;
                float h = mid.w*Mathf.Pow(Mathf.Max(0,1-u*u),2);
                if (ascending && h<last) ridges++;
                ascending = h>last || ascending && h==last;
                last = h;
            }
            int visibleCenters = 1;
            foreach (var pad in Pads)
            {
                var mesh = pad.GetComponent<MeshFilter>().sharedMesh;
                float sideSign = pad.name.EndsWith("A") ? -1 : 1;
                float gap = mesh.vertices.Min(v=>sideSign*Vector3.Dot(v-Pose.Center,Pose.Tangent))*1000;
                if (gap<.25f) visibleCenters = 0;
                Assert.Greater(gap,.55f);
                Assert.AreEqual(mesh.vertexCount,mesh.normals.Length);
                Assert.IsTrue(mesh.normals.All(norm=>norm.sqrMagnitude>.98f));
                TestContext.WriteLine($"{pad.name} margin {gap:F3} mm, height {mid.w:F3}, shift {axis.w:F3}");
            }
            Assert.That((ridges,visibleCenters),Is.EqualTo((1,1)));
            Shot("press");
            Release(side==1 ? 8 : 2);
            Assert.IsEmpty(Now.Parts);
        }

        [TestCase(0)]
        [TestCase(10)]
        [TestCase(-10)]
        public void NoCrestWithoutConvergence(int angle)
        {
            if (angle<0) Open("right-cheek",-28,8);
            else Open("left-cheek",28,8);
            label = null;
            Pair(Phase.Began,.01,-4,4);
            Show(.01);
            Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
            Vector3 offset = angle==0 ? x*.00025f : Vector3.zero;
            Vector3 d = Quaternion.AngleAxis(angle,n)*x*.004f;
            router.Handle(8,Phase.Moved,Pixel(center+offset-d),.21);
            router.Handle(2,Phase.Moved,Pixel(center+offset+d),.21);
            Show(.45);
            Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
            Assert.AreEqual(2,Pads.Length);
            Assert.Zero(loop.Skin.GetVector("_PadMid").w);
            Assert.IsFalse(loop.Fingers.Loaded);
            Assert.Zero(Now.Score);
        }

        [TestCase(1)]
        [TestCase(3)]
        [TestCase(5)]
        [TestCase(6)]
        public void ActualExit(int kind)
        {
            if (kind==1) Open("jaw",32,-38,kind);
            else Open("left-cheek",28,8,kind);
            Shot("rest");
            Record();
            double at = .05;
            if (kind==3)
            {
                var probe = center+.000125f*x-.000372f*Vector3.Cross(n,x);
                router.Handle(1,Phase.Began,Pixel(probe),.05);
                Hold(.17);
                Shot("approach");
                Hold(.36);
                Assert.IsFalse(Part.AccessB);
                router.Handle(1,Phase.Ended,Pixel(probe),.38);
                Hold(.45);
                Assert.IsTrue(Part.AccessB);
                Shot("puncture");
                Hold(.77);
                router.SelectTool(ToolKind.Fingers);
                Hold(.87);
                Shot("access");
                Assert.IsFalse(Bead);
                Pair(Phase.Began,.9,-4,4);
                Hold(1.25);
                Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
                Assert.AreEqual(Part.Key,Pose.Key);
                Assert.Zero(Part.Path);
                Shot("seated");
                for (int i=1;i<=6;i++)
                {
                    double t = 1.25+.2*i/6;
                    Pair(Phase.Moved,t,-4+.81f*i/6,4-.81f*i/6);
                    Show(t);
                }
            }
            else Squeeze(at,-4,4,kind==1 ? 3.08f : kind==5 ? 3.37f : 3.42f);
            Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
            Assert.AreEqual(Part.Key,Pose.Key);
            for (int i=0;i<150 && Part.Linked;i++)
            {
                if (kind==5 ? Part.Neck>.25 : Part.Path>.49) break;
                Show(time+1.0/30);
            }
            TestContext.WriteLine($"kind {kind} t {time} p {Part.Path} q {Part.Volume} neck {Part.Neck} {Part.Owner}");
            Assert.IsTrue(Part.Linked);
            Assert.Positive(Part.Path);
            if (kind==5) Assert.That(Part.Neck,Is.InRange(.25,1));
            Assert.IsFalse(Bead);
            Shot("partial");
            Release(8);
            double retained = Part.Path;
            Hold(time+.3);
            Assert.AreEqual(retained,Part.Path);
            Assert.Zero(loop.Session.Score);
            if (kind==3) Assert.IsFalse(Bead);
            Squeeze(time+.03,-4,4,kind==1 ? 3.08f : kind==3 ? 3.19f : kind==5 ? 3.37f : 3.42f);
            for (int i=0;i<160 && Part.Linked;i++)
            {
                if (kind==3) Assert.IsFalse(Bead);
                Show(time+1.0/30);
            }
            Assert.AreEqual(Owner.InFlight,Part.Owner);
            Assert.IsFalse(loop.Fingers.Loaded);
            Shot("free");
            Hold(time+.53);
            if (kind==3) Assert.IsTrue(Bead);
            Shot("clear");
            Assert.AreEqual(1,loop.Session.Score);
            Assert.AreEqual(1,loop.Session.Transitions.Count(t=>t.Event==EventKind.Detached));
        }


        [TestCase("nose",0,10)]
        [TestCase("left-cheek",28,8)]
        [TestCase("right-cheek",-28,8)]
        [TestCase("forehead",0,69)]
        [TestCase("glabella",0,43)]
        [TestCase("chin",0,-57)]
        public void EarlierZones(string zone,int px,int py)
        {
            Open(zone,px,py);
            label = null;
            // Stand the pair along the longer axis in the narrow glabella.
            if (zone is "glabella" or "nose") x = Vector3.Cross(n,x);
            Pair(Phase.Began,.01,-3.84f,3.84f);
            Show(.01);
            Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
            Pair(Phase.Moved,.21,-3.3f,3.3f);
            Show(.31);
            Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
            Assert.IsTrue(loop.Fingers.Loaded);
            Assert.AreEqual(2,Pads.Length);
            Release(2);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void BothLoadsEnd(int stop)
        {
            Open("left-cheek",28,8,1);
            label = null;
            Squeeze(.01,-4,4,3.1f);
            Assert.IsTrue(loop.Fingers.Loaded);
            switch (stop)
            {
                case 0: Finger(8,Phase.Canceled,.22,-3.1f); break;
                case 1: Finger(9,Phase.Began,.22,0); break;
                case 2: driver.SendMessage("OnApplicationPause",true); break;
                case 3: router.SelectTool(ToolKind.Tissue); break;
                case 4: router.SetMode(GestureMode.Camera); break;
                case 5: Finger(2,Phase.Moved,.22,19); break;
            }
            // OnApplicationPause already drains the live clock, which can run ahead of the replay.
            if (stop!=2) driver.AdvanceTo(.25);
            loop.Tick(.04f);
            Assert.IsFalse(loop.Fingers.Loaded);
            for (int i=0;i<20;i++) loop.Tick(1f/30);
            Assert.IsEmpty(Pads);
            Assert.Zero(loop.Skin.GetVector("_PadLight").w);
            Assert.Zero(Now.Score);
            if (stop==4)
            {
                Pair(Phase.Ended,.31,-3.1f,3.1f);
                Pair(Phase.Began,.4,-4,4);
                Pair(Phase.Moved,.6,-5,5);
                loop.Tick(.03f);
                Assert.AreNotEqual(projection,loop.Camera.projectionMatrix);
                Assert.IsEmpty(Pads);
                Assert.Zero(loop.Skin.GetVector("_PadLight").w);
            }
        }

        [Test]
        public void NewRunDropsOldSeat()
        {
            Open("jaw",-32,-38);
            label = null;
            Squeeze(.01,-4,4,3.12f);
            var prior = Pose;
            Assert.IsTrue(loop.TryOpenTools(profile),loop.ProfileError);
            Assert.AreNotEqual(prior.Run,Now.Run);
            loop.Presentation.Apply(prior,Now);
            Assert.IsEmpty(Pads);
            Assert.IsNull(loop.Presentation.LastPose);
            Assert.Zero(loop.Skin.GetVector("_PadLight").w);
        }

        [TestCase(1,28,-40,24,0)]
        [TestCase(-1,28,-40,24,0)]
        [TestCase(1,36,-36,24,0)]
        [TestCase(-1,36,-36,24,0)]
        [TestCase(1,32,-38,16,0)]
        [TestCase(-1,32,-38,16,0)]
        [TestCase(1,32,-38,46,0)]
        [TestCase(-1,32,-38,46,0)]
        [TestCase(1,32,-38,24,25)]
        [TestCase(1,32,-38,24,-25)]
        [TestCase(-1,32,-38,24,25)]
        [TestCase(-1,32,-38,24,-25)]
        public void JawCamera(int side,int u,int v,int width,int yaw)
        {
            Open("jaw",side*u,v,0,width,yaw);
            label = null;
            Squeeze(.04,-4,4,3.21f,1);
            Show(.44);
            Assert.IsTrue(Pose.Valid,driver.Fingers.LastRejection);
            var camera = loop.Camera;
            float angle = Vector3.Angle(-camera.transform.forward,n);
            float actual = 232*Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f)*camera.aspect;
            float px = Mathf.Max(0,Pixel(Pose.Points[39]).x-Pixel(Pose.Points[3]).x);
            var p = Pixel(center);
            float margin = float.MaxValue;
            foreach (var pad in Pads)
            {
                float sign = pad.name.EndsWith("A") ? -1 : 1;
                foreach (var vert in pad.GetComponent<MeshFilter>().sharedMesh.vertices)
                    margin = Mathf.Min(margin,sign*(Pixel(vert).x-p.x));
            }
            TestContext.WriteLine($"Jaw x {side*u} y {v} width {actual:F2} yaw {yaw} angle {angle:F2} " +
                $"contact gap {px*900/camera.pixelWidth:F1} px silhouette margin {margin*900/camera.pixelWidth:F1} px at 900");
            Assert.That(actual,Is.EqualTo(width).Within(.1));
            Assert.That(angle,Is.EqualTo(Mathf.Abs(yaw)).Within(2));
            Assert.Positive(margin);
            Assert.Greater(px,0);
            foreach (var point in Pose.Points) Assert.IsTrue(camera.pixelRect.Contains(Pixel(point)));
        }

        // Optional capture. The inspection camera never supplies a gameplay ray.
        Camera inspection;
        RenderTexture buffer;
        Texture2D pixels;
        System.Func<Texture2D,byte[]> encode;
        string folder;
        int frame;
        bool movie;

        void BeginCapture()
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args,"-f8Album");
            if (i<0) return;
            Assert.IsTrue(args[i+1].All(c=>char.IsLetterOrDigit(c) || c=='-'));
            folder = System.IO.Path.GetFullPath(Application.dataPath+"/../Logs/F8/"+args[i+1]);
            System.IO.Directory.CreateDirectory(folder);
            movie = args.Contains("-f8Movie");
            frame = 0;
            inspection = new GameObject("F8 inspection").AddComponent<Camera>();
            inspection.CopyFrom(loop.Camera);
            inspection.enabled = false;
            buffer = RenderTexture.GetTemporary(720,1280,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            inspection.targetTexture = buffer;
            inspection.aspect = 9f/16;
            pixels = new Texture2D(720,1280,TextureFormat.RGB24,false);
            var api = System.Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule",true);
            encode = (System.Func<Texture2D,byte[]>)api.GetMethod("EncodeToPNG",
                new[]{typeof(Texture2D)}).CreateDelegate(typeof(System.Func<Texture2D,byte[]>));
        }

        void EndCapture()
        {
            if (!inspection) return;
            inspection.targetTexture = null;
            RenderTexture.ReleaseTemporary(buffer);
            Object.Destroy(pixels);
            Object.Destroy(inspection.gameObject);
            inspection = null;
            folder = null;
        }

        void Record()
        {
            if (!movie || folder==null || label==null) return;
            Capture($"play{frame:D4}",0,0);
            Capture($"macro{frame:D4}",label.StartsWith("jaw") ? 12 : 8,
                label is "kind03" or "kind05" or "kind06" ? 48 : 0);
            frame++;
        }

        void Shot(string phase)
        {
            if (folder==null || label==null) return;
            Capture(phase+"-play",0,0);
            Capture(phase,7.6f,0);
            Capture(phase+"-side",7.6f,60);
            Capture(phase+"-wide",46,0);
            if (phase=="press" || phase=="partial")
            {
                Capture(phase+"-45",7.6f,45);
                Capture(phase+"-reverse",7.6f,-60);
                Capture(phase+"-grey",7.6f,45,true);
            }
        }

        void Capture(string name,float mm,float angle,bool grey=false)
        {
            var normal = Quaternion.AngleAxis(angle,x)*n;
            inspection.orthographic = true;
            inspection.orthographicSize = mm*.0005f/inspection.aspect;
            inspection.transform.SetPositionAndRotation(loop.transform.TransformPoint(center+normal*.116f),
                loop.transform.rotation*Quaternion.LookRotation(-normal,-Vector3.Cross(normal,x)));
            inspection.nearClipPlane = .001f;
            inspection.farClipPlane = .4f;
            if (mm==0)
            {
                inspection.orthographic = false;
                inspection.transform.SetPositionAndRotation(loop.Camera.transform.position,loop.Camera.transform.rotation);
                inspection.fieldOfView = loop.Camera.fieldOfView;
                inspection.nearClipPlane = loop.Camera.nearClipPlane;
                inspection.farClipPlane = loop.Camera.farClipPlane;
            }
            inspection.ResetProjectionMatrix();
            var active = RenderTexture.active;
            try
            {
                if (grey) { loop.Skin.SetFloat("_Diagnostic",12); loop.Parts?.SetDiagnostic(12); }
                inspection.Render();
                RenderTexture.active = buffer;
                pixels.ReadPixels(new Rect(0,0,720,1280),0,0,false);
                string file = $"{folder}/{label}-{name}.png";
                System.IO.File.WriteAllBytes(file,encode(pixels));
                var p = Now.Parts.Count>0 ? Part : default;
                var a = loop.Skin.GetVector("_PadA");
                var b = loop.Skin.GetVector("_PadB");
                System.IO.File.AppendAllText(folder+"/frames.tsv",System.FormattableString.Invariant(
                    $"{label}-{name}\t{time:F6}\t{mm}\t{angle}\t{grey}\t{Now.Run}\t{p.Key.Id}\t{p.AccessB}\t{p.Path}\t{p.Volume}\t{p.Neck}\t{p.Owner}\t{loop.Session.Score}\t{Bead}\t{a.w}\t{b.w}\n"));
            }
            finally
            {
                if (grey) { loop.Skin.SetFloat("_Diagnostic",0); loop.Parts?.SetDiagnostic(0); }
                RenderTexture.active = active;
            }
        }
    }
}
#endif
