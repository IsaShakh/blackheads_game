#if UNITY_EDITOR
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
using Phase = UnityEngine.InputSystem.TouchPhase;
using static System.FormattableString;

namespace Blackheads.Tests
{
    public sealed class NeedleViewTests : IPathProbe
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        const int W = 900, H = 1600;
        LoopView loop;
        GestureRouter router;
        ToolDriver driver;
        Camera proof, inspection;
        CharacterProfile profile;
        SkinCatalog catalog;
        NoseLayout.Surface geometry;
        Snapshot Now => driver.Current;
        PartState Part(int id = 101) => Now.Parts.Single(p => p.Key.Id == id);
        SkinSite Site => loop.Site(101);
        Vector2 Pixel(Vector3 point) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(point));
        static T Asset<T>(string file) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Root+file);
        static string Arg(string option)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args,option);
            return i < 0 ? null : args[i+1];
        }

        string folder, caseId;
        Texture2D pixels;
        RenderTexture buffer;
        System.Func<Texture2D,byte[]> png;
        LoopDiagnostics diagnostics;
        EpisodeLog log;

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
            Physics.SyncTransforms();
            profile = Asset<CharacterProfile>("ToolsProfile.asset");
            geometry = new NoseLayout.Surface(loop.Rest.sharedMesh);
            catalog = new SkinCatalog(Asset<TextAsset>("SkinShapes.json"),loop.Character.MeshVersion,loop.Rest.sharedMesh);
            proof = Copy("F9 route");
            proof.aspect = 1;
            Aim(proof,new Vector3(0,.033f,0),Vector3.back,Vector3.up,180);
            inspection = Copy("F9 inspection");
            buffer = RenderTexture.GetTemporary(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            inspection.targetTexture = buffer;
            inspection.aspect = (float)W/H;
            pixels = new Texture2D(W,H,TextureFormat.RGB24,false);
            var conversion = System.Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule",true);
            png = (System.Func<Texture2D,byte[]>)conversion.GetMethod("EncodeToPNG",
                new[]{typeof(Texture2D)}).CreateDelegate(typeof(System.Func<Texture2D,byte[]>));
            var label = Arg("-f9Album");
            if (label == null) yield break;
            Assert.IsTrue(label.All(c => char.IsLetterOrDigit(c) || c == '-'));
            folder = Path.GetFullPath(Application.dataPath+"/../TestResults/F9/"+label);
            Directory.CreateDirectory(folder);
        }

        Camera Copy(string label)
        {
            var camera = new GameObject(label).AddComponent<Camera>();
            camera.CopyFrom(loop.Camera);
            camera.enabled = false;
            return camera;
        }

        void Aim(Camera camera,Vector3 center,Vector3 normal,Vector3 up,float mm)
        {
            camera.orthographic = true;
            camera.orthographicSize = mm*.0005f/camera.aspect;
            camera.transform.SetPositionAndRotation(loop.transform.TransformPoint(center+normal*.116f),
                loop.transform.rotation*Quaternion.LookRotation(-normal,up));
            camera.nearClipPlane = .001f;
            camera.farClipPlane = .4f;
            camera.ResetProjectionMatrix();
        }

        [TearDown]
        public void Close()
        {
            LoopView.EditorLaunchForNextLoad = false;
            if (proof) Object.Destroy(proof.gameObject);
            if (inspection)
            {
                inspection.targetTexture = null;
                Object.Destroy(inspection.gameObject);
            }
            if (buffer) RenderTexture.ReleaseTemporary(buffer);
            if (pixels) Object.Destroy(pixels);
            StopEpisode();
        }

        void StopEpisode()
        {
            if (log == null) return;
            driver.Posed -= Trace;
            diagnostics.EndEpisode();
            File.Move(log.FilePath,folder+"/"+caseId+".jsonl");
            Assert.IsFalse(log.Incomplete);
            log = null;
        }

        // This is the K7 proof only. All displayed needle gestures enter through the router.
        public bool Replay(in RouteStep step,in PartState part,Snapshot current,out Drive drive,out Mount? mount)
        {
            var action = step.Tool == ToolCode.VidalNeedle ? ActionKind.Confirm : ActionKind.Load;
            drive = new Drive(part.Key,step.Tool,p:1,c:1,action:action);
            mount = null;
            return part.Linked;
        }

        NoseLayout.Target Target(int id,float x,float y)
        {
            Assert.IsTrue(loop.Rest.Raycast(new Ray(new Vector3(x,y,-65)*.001f,Vector3.forward),out var hit,.2f));
            return geometry.Resolve(new NoseLayout.Binding { id=id, triangle=hit.triangleIndex, weights=hit.barycentricCoordinate });
        }

        Placement Dome(int id,int kind,float x,float y,string zone)
        {
            var t = Target(id,x,y);
            var a = new Anchor(t.Triangle,t.Weights);
            var u = Vector3.Cross(t.Normal,Vector3.up).normalized*.00045f;
            var v = Vector3.Cross(t.Normal,u);
            Vector3[] Box(Vector3 p) => new[] {p+u+v,p+u-v,p-u-v,p-u+v};
            var area = new Footprint(a,new[]{Box(t.Position)},.0002f);
            var pair = new Footprint(a,new[]{Box(t.Position+u*1.6f),Box(t.Position-u*1.6f)},.0002f);
            var route = new Route(id,new RouteStep(ToolCode.VidalNeedle,0,3,proof,area),
                new RouteStep(kind == 3 ? ToolCode.Fingers : ToolCode.Loop,0,3,proof,kind == 3 ? pair : area,area));
            return new Placement(id,zone,a,id,(float)catalog[kind].radiusM,loop.Layout.Support.SupportHash,
                catalog.Shapes()[kind-1],route);
        }

        void Open(int kind,string name,float x = 28,float y = 8,string zone = "left-cheek",bool pair = true)
        {
            StopEpisode();
            var first = Dome(101,kind,x,y,zone);
            var sites = pair && kind == 2 ? new[]{first,Dome(102,kind,x+2.6f,y,zone)} : new[]{first};
            var limits = new ScrapeLimits(loop.Layout.Support.SupportHash,.0008,.001,.5);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,sites,limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Assert.IsTrue(loop.SelectZone(zone));
            loop.Navigate(Site.Position,.008f,true);
            for (int i=0;i<60;i++) loop.Tick(1f/30);
            router.SelectTool(ToolKind.VidalNeedle);
            router.SetMode(GestureMode.Tool);
            StartEpisode(name);
        }

        void StartEpisode(string name)
        {
            traceNumber = shotNumber = 0;
            phase = "None";
            raw = working = default;
            inputAt = 0;
            if (folder == null || Arg("-f9Bench") != null) return;
            caseId = name;
            diagnostics = driver.GetComponentInChildren<LoopDiagnostics>();
            log = diagnostics.BeginEpisode(caseId,"F9-Face02",Arg("-f9Sha"),loop.Character);
            driver.Posed += Trace;
        }

        static string V(Vector3 v) => Invariant($"{v.x:R},{v.y:R},{v.z:R}");
        void Trace(ToolPose p)
        {
            traceNumber++;
            string points = string.Join(";",p.Points.Select(V));
            string factors = string.Join(",",p.Factors.Select(f => Invariant($"{f:R}")));
            File.AppendAllText(folder+"/"+caseId+".poses.tsv",
                Invariant($"{p.Run}\t{Now.Sequence}\t{p.At:R}\t{p.Tool}\t{p.Valid}\t{p.Key?.Id}\t{p.Key?.Part}\t{V(p.Center)}\t{V(p.Normal)}\t{V(p.Tangent)}\t{points}\t{factors}\n"));
        }

        Vector3 Probe(int id=101)
        {
            var s = loop.Site(id);
            return s.Position + (s.Kind == 3 ? .000125f*s.Right-.000372f*s.Down : .00024f*s.Right-.00015f*s.Down);
        }

        void Send(Phase phase,double at,Vector3 p,bool ui=false,int id=1)
        {
            var px = Pixel(p);
            raw = px;
            working = px + driver.View.OffsetPx;
            inputAt = at;
            this.phase = phase.ToString();
            if (log != null) File.AppendAllText(folder+"/"+caseId+".touches.tsv",
                Invariant($"{Now.Run}\t{at:R}\t{id}\t{phase}\t{V(px)}\t{ui}\t{router.Mode}\t{router.SelectedTool}\t{V(driver.View.OffsetPx)}\n"));
            router.Handle(id,phase,px,at,ui);
        }

        void Show(double at)
        {
            driver.AdvanceTo(at);
            loop.Tick(1f/60);
        }

        MeshRenderer Steel => loop.GetComponentsInChildren<MeshRenderer>().FirstOrDefault(r => r.name == "Vidal needle" && r.enabled);

        Color32[] Frame(string stage,int light=0,int angle=0,float mm=7.6f)
        {
            var up = -Site.Down;
            var normal = Quaternion.AngleAxis(angle,up)*Site.Normal;
            Aim(inspection,Site.Position,normal,up,mm);
            var active = RenderTexture.active;
            try
            {
                loop.Skin.SetFloat("_Diagnostic",light);
                loop.Parts.SetDiagnostic(light);
                inspection.Render();
                RenderTexture.active = buffer;
                pixels.ReadPixels(new Rect(0,0,W,H),0,0,false);
                if (folder != null)
                {
                    var name = Invariant($"{caseId}_{stage}_{mm}_{angle}_{light}.png");
                    File.WriteAllBytes(folder+"/"+name,png(pixels));
                    Index(name,stage,light,angle,mm);
                }
                return pixels.GetPixels32();
            }
            finally
            {
                RenderTexture.active = active;
                loop.Skin.SetFloat("_Diagnostic",0);
                loop.Parts.SetDiagnostic(0);
            }
        }

        int traceNumber, shotNumber, rate = 60;
        double inputAt;
        string phase;
        Vector2 raw, working;

        static string Matrix(Matrix4x4 m) =>
            string.Join(",",Enumerable.Range(0,16).Select(i => Invariant($"{m[i]:R}")));

        void Index(string name,string stage,int light,int angle,float mm)
        {
            var p = driver.LastPose;
            var state = Part();
            var view = driver.View;
            var metal = Steel;
            var root = loop.transform;
            var current = Now;
            var pose = p.GetValueOrDefault();
            var v = view.Rect;
            var tool = metal ? Matrix(metal.localToWorldMatrix) : "";
            string points = p.HasValue ? string.Join(";",pose.Points.Select(V)) : "";
            string factors = p.HasValue ? string.Join(",",pose.Factors.Select(f => Invariant($"{f:R}"))) : "";
            Vector3 Project(Vector3 x) => inspection.WorldToScreenPoint(root.TransformPoint(x));
            string tip = pose.Valid && pose.Tool==ToolCode.VidalNeedle ? V(Project(pose.Points[0])) : "";
            using var index = File.AppendText(folder+"/frames.tsv");
            if (index.BaseStream.Length==0)
                index.WriteLine("file\tcaseId\tstage\tsha\tfps\tframe\tunityFrame\trun\tsequence\tid\tpart\tkind\tactive\tAt\tposeNumber\tposeAt\tphase\tinputAt\traw\tworking\tmode\ttool\tvalid\tkeyId\tpoints\tfactors\taccessB\tpath\tvolume\towner\tlinked\tscore\tcollected\tremaining\tmm\tangle\tlight\texposureEV\thead\tview\tprojection\tinputView\tinputProjection\twindow\toffset\tvisible\trenderer\tmetal\ttip\tmesh\tmasks\tcontrols\tsupport\tskin\tzone");
            bool visible = metal && GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(inspection),metal.bounds);
            index.WriteLine(Invariant($"{name}\t{caseId}\t{stage}\t{Arg("-f9Sha")}\t{rate}\t{shotNumber++}\t{Time.frameCount}\t{current.Run}\t{current.Sequence}\t{state.Key.Id}\t{state.Key.Part}\t{state.Kind}\t{loop.Session.Timeline.ActiveSeconds:R}\t{current.At:R}\t{traceNumber}\t{pose.At:R}\t{phase}\t{inputAt:R}\t{V(raw)}\t{V(working)}\t{router.Mode}\t{router.SelectedTool}\t{pose.Valid}\t{pose.Key?.Id}\t{points}\t{factors}\t{state.AccessB}\t{state.Path:R}\t{state.Volume:R}\t{state.Owner}\t{state.Linked}\t{current.Score}\t{current.CollectedCount}\t{current.RemainingCount}\t{mm}\t{angle}\t{light}\t0\t{Matrix(root.localToWorldMatrix)}\t{Matrix(inspection.worldToCameraMatrix)}\t{Matrix(inspection.projectionMatrix)}\t{Matrix(view.View)}\t{Matrix(view.Projection)}\t{v.width},{v.height}\t{V(view.OffsetPx)}\t{visible}\t{(metal ? metal.GetInstanceID() : 0)}\t{tool}\t{tip}\t{loop.Character.MeshVersion}\t{loop.Character.MasksVersion}\t{loop.Character.ControlPointsVersion}\t{loop.Layout.Support.SupportHash}\t{loop.GetComponentsInChildren<MeshFilter>().Single(f => f.sharedMesh == loop.Parts.Surface).GetComponent<Renderer>().GetInstanceID()}\t{loop.Character.ActiveZoneId}"));
        }

        static int Delta(Color32[] a,Color32[] b,int offset=0)
        {
            int n=0;
            for (int y=H/2-48;y<=H/2+48;y++)
            for (int x=W/2-62+offset;x<=W/2+62+offset;x++)
            {
                int i=y*W+x;
                if (Mathf.Abs(a[i].g-b[i].g)>3) n++;
            }
            return n;
        }

        [TestCase(2)]
        [TestCase(3)]
        public void GapAndTwoArcs(int kind)
        {
            Open(kind,"gap"+kind);
            var mesh = loop.Parts.Surface;
            var beforeVertices = mesh.vertices;
            var indices = mesh.triangles;
            var start = Part();
            var closed = Frame("closed",5);
            Frame("rest");
            Send(Phase.Began,0,Probe()+Site.Right*.001f);
            Send(Phase.Moved,.10,Probe());
            Show(.15);
            var pose = driver.LastPose.Value;
            Assert.That(pose.Key,Is.EqualTo(start.Key),Invariant($"valid={pose.Valid}, pixel={Pixel(Probe())}, center={V(pose.Center)}"));
            Assert.That(pose.Factors[1],Is.EqualTo(.15625).Within(1e-5));
            Show(.2);
            Assert.That(driver.LastPose.Value.Factors[1],Is.EqualTo(.5f).Within(1e-5));
            Show(.30);
            Assert.That(driver.LastPose.Value.Factors[1],Is.EqualTo(1));
            Assert.IsFalse(Part().AccessB);
            bool visible = Steel;
            Frame("hold");
            var preview = Frame("hold",5);
            Send(Phase.Ended,.35,Probe());
            Show(.35);
            var change = loop.Session.Transitions.Single(t => t.Event == EventKind.AccessConfirmed);
            Assert.AreEqual(start.Key,change.Key);
            Assert.That(change.At,Is.EqualTo(.35).Within(1e-10));
            Assert.IsTrue(Part().AccessB);
            Show(.5);
            Frame("settled");
            var pair = Frame("settled",5);
            var afterVertices = mesh.vertices;
            CollectionAssert.AreEqual(beforeVertices,afterVertices);
            CollectionAssert.AreEqual(indices,mesh.triangles);
            Assert.AreEqual((start.Owner,start.Linked,start.Path,start.Volume),(Part().Owner,Part().Linked,Part().Path,Part().Volume));
            Assert.AreEqual((0,0,kind == 2 ? 2 : 1),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            if (kind == 2) Assert.IsFalse(Part(102).AccessB);
            Debug.Log($"F9 kind={kind} vertices={indices.Length/3} metal={visible} clear={driver.NeedleClear != null} preview={Delta(closed,preview)} pair={Delta(closed,pair)}");
            Assert.IsTrue(visible && driver.NeedleClear != null && Delta(closed,preview)>40 && Delta(closed,pair)>40,
                $"Expected visible cone, relief check and two coat changes. Metal={visible}, clear={driver.NeedleClear != null}, preview={Delta(closed,preview)}, pair={Delta(closed,pair)}");
        }

        [Test]
        public void CenterOfHighDomeIsBlocked()
        {
            Open(3,"overlap");
            Send(Phase.Began,0,Site.Position);
            Show(.3);
            Frame("blocked");
            Send(Phase.Ended,.35,Site.Position);
            Show(.35);
            Assert.IsFalse(Part().AccessB);
        }
    }
}
#endif
