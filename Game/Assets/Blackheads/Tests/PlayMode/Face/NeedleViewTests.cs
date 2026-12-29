#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Blackheads.Face;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using Unity.Profiling;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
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
        int primary = 101;
        PartState Part(int id = 0) => Now.Parts.Single(p => p.Key.Id == (id==0 ? primary : id));
        SkinSite Site => loop.Site(primary);
        ScrapeLimits Limits => new(loop.Layout.Support.SupportHash,.0008,.001,.5);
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
            primary = 101;
            rate = 60;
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
            return PlacementAt(id,kind,Target(id,x,y),zone);
        }

        Placement PlacementAt(int id,int kind,NoseLayout.Target t,string zone)
        {
            var a = new Anchor(t.Triangle,t.Weights);
            var u = Vector3.Cross(t.Normal,Vector3.up).normalized*.00045f;
            var v = Vector3.Cross(t.Normal,u);
            Vector3[] Box(Vector3 p) => new[] {p+u+v,p+u-v,p-u-v,p-u+v};
            var area = new Footprint(a,new[]{Box(t.Position)},.0002f);
            var pair = new Footprint(a,new[]{Box(t.Position+u*1.6f),Box(t.Position-u*1.6f)},.0002f);
            var route = new Route(id,new RouteStep(ToolCode.VidalNeedle,0,3,proof,area),
                new RouteStep(kind == 3 ? ToolCode.Fingers : ToolCode.Loop,0,3,proof,kind == 3 ? pair : area,area));
            if (kind is 1 or 4 or 5)
                route = new Route(id,new RouteStep(kind == 5 ? ToolCode.Fingers : ToolCode.Loop,0,3,proof,kind == 5 ? pair : area,area));
            return new Placement(id,zone,a,id,(float)catalog[kind].radiusM,loop.Layout.Support.SupportHash,
                catalog.Shapes()[kind-1],route);
        }

        void Open(int kind,string name,float x = 28,float y = 8,string zone = "left-cheek",bool pair = true,bool correct = true)
        {
            StopEpisode();
            var first = Dome(101,kind,x,y,zone);
            var sites = pair && kind == 2 ? new[]{first,Dome(102,kind,x+2.6f,y,zone)} : new[]{first};
            var limits = new ScrapeLimits(loop.Layout.Support.SupportHash,.0008,.001,.5);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,sites,limits,0,this),loop.ProfileError);
            if (correct) loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Assert.IsTrue(loop.SelectZone(zone));
            loop.Navigate(Site.Position,.008f,true);
            for (int i=0;i<60;i++) loop.Tick(1f/30);
            router.SelectTool(ToolKind.VidalNeedle);
            router.SetMode(GestureMode.Tool);
            loop.Tick(1f/60);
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
            string tip = metal ? V(Project(metal.transform.localPosition)) : "";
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

        // Independent, world-space triangle check. Squared distances in mm keep
        // small faces well above float underflow. Reject disjoint bounding boxes
        // only after obtaining an upper bound from a real pair of vertices.
        static Vector3 Nearest(Vector3 p,Vector3 a,Vector3 b,Vector3 c)
        {
            var ab = b-a;
            var ac = c-a;
            float d1 = Vector3.Dot(ab,p-a), d2 = Vector3.Dot(ac,p-a);
            if (d1<=0 && d2<=0) return a;
            float d3 = Vector3.Dot(ab,p-b), d4 = Vector3.Dot(ac,p-b);
            if (d3>=0 && d4<=d3) return b;
            float vc = d1*d4-d3*d2;
            if (vc<=0 && d1>=0 && d3<=0) return a+ab*(d1/(d1-d3));
            float d5 = Vector3.Dot(ab,p-c), d6 = Vector3.Dot(ac,p-c);
            if (d6>=0 && d5<=d6) return c;
            float vb = d5*d2-d1*d6;
            if (vb<=0 && d2>=0 && d6<=0) return a+ac*(d2/(d2-d6));
            float va = d3*d6-d5*d4;
            if (va<=0 && d4>=d3 && d5>=d6) return b+(c-b)*((d4-d3)/(d4-d3+d5-d6));
            return a+(ab*vb+ac*vc)/(va+vb+vc);
        }

        static bool Pierce(Vector3 start,Vector3 edge,Vector3 a,Vector3 b,Vector3 c)
        {
            var u=b-a;
            var v=c-a;
            var h=Vector3.Cross(edge,v);
            float det=Vector3.Dot(u,h);
            if (Mathf.Abs(det)<1e-14f) return false;
            var offset=start-a;
            float s=Vector3.Dot(offset,h)/det;
            if (s<0 || s>1) return false;
            var cross=Vector3.Cross(offset,u);
            float r=Vector3.Dot(edge,cross)/det;
            float t=Vector3.Dot(v,cross)/det;
            return r>=0 && r+s<=1 && t>=0 && t<=1;
        }

        float MeasureGap(Vector3[] skin,int[] faces,int step)
        {
            var metal = Steel;
            Assert.IsTrue(metal);
            var mesh = metal.GetComponent<MeshFilter>().sharedMesh;
            var vertices = mesh.vertices;
            var tris = mesh.triangles;
            var local = loop.transform.worldToLocalMatrix * metal.localToWorldMatrix;
            for (int i=0;i<vertices.Length;i++)
                vertices[i] = (local.MultiplyPoint3x4(vertices[i])-Site.Position)*1000;
            var pose = driver.LastPose.Value;
            var tip = (pose.Points[0]-Site.Position)*1000;
            Assert.Less(vertices.Min(v => Vector3.Distance(v,tip)),.001f);
            Assert.IsTrue(loop.Camera.pixelRect.Contains(Pixel(pose.Points[0])));
            float best = skin.Min(p => (p-tip).sqrMagnitude);
            var a = new Vector3[3];
            var b = new Vector3[3];
            var candidate = new Bounds(vertices[0],Vector3.zero);
            foreach (var p in vertices) candidate.Encapsulate(p);
            candidate.Expand(2*Mathf.Sqrt(best)+.001f);
            int pairs=0;
            var first = tip;
            var second = Vector3.zero;
            void Check(Vector3 m,Vector3 s)
            {
                float d=(m-s).sqrMagnitude;
                if (d>best) return;
                best=d;
                first=m;
                second=s;
            }
            Bounds Face(Vector3[] v,int[] f,int i,Vector3[] q)
            {
                for (int j=0;j<3;j++) q[j]=v[f[i+j]];
                var box=new Bounds(q[0],Vector3.zero);
                box.Encapsulate(q[1]);
                box.Encapsulate(q[2]);
                return box;
            }
            // Ring blocks reject far patches of the head before the narrow phase.
            const int block = 80;
            var blocks = new Bounds[(tris.Length/3+block-1)/block];
            var boxes = new Bounds[tris.Length/3];
            for (int k=0;k<tris.Length;k+=3) boxes[k/3]=Face(vertices,tris,k,b);
            for (int i=0;i<boxes.Length;i++)
                if (i%block==0) blocks[i/block]=boxes[i];
                else blocks[i/block].Encapsulate(boxes[i]);
            for (int i=0;i<faces.Length;i+=3)
            {
                var box=Face(skin,faces,i,a);
                if (!box.Intersects(candidate)) continue;
                box.Expand(2*Mathf.Sqrt(best)+.001f);
                for (int k=0;k<tris.Length;k+=3)
                {
                    if (k%(3*block)==0 && !box.Intersects(blocks[k/(3*block)]))
                    {
                        k+=3*(block-1);
                        continue;
                    }
                    if (!box.Intersects(boxes[k/3])) continue;
                    pairs++;
                    Face(vertices,tris,k,b);
                    for (int j=0;j<3;j++)
                    {
                        Check(b[j],Nearest(b[j],a[0],a[1],a[2]));
                        Check(Nearest(a[j],b[0],b[1],b[2]),a[j]);
                        var u=a[(j+1)%3]-a[j];
                        var w=b[(j+1)%3]-b[j];
                        if (Pierce(a[j],u,b[0],b[1],b[2]) || Pierce(b[j],w,a[0],a[1],a[2]))
                            Assert.Fail("Cone crosses skin");
                        for (int l=0;l<3;l++)
                        {
                            var v=b[(l+1)%3]-b[l];
                            var d=b[l]-a[j];
                            float uv=Vector3.Dot(u,v), ud=Vector3.Dot(u,d), vd=Vector3.Dot(v,d);
                            float det=u.sqrMagnitude*v.sqrMagnitude-uv*uv;
                            if (det<=1e-16f) continue;
                            float x=(ud*v.sqrMagnitude-uv*vd)/det;
                            float y=(uv*ud-u.sqrMagnitude*vd)/det;
                            if (x>=0 && x<=1 && y>=0 && y<=1) Check(b[l]+v*y,a[j]+u*x);
                        }
                    }
                }
            }
            Assert.Greater(pairs,0);
            Vector2 Screen(Vector3 v) => Pixel(Site.Position+v*.001f);
            var projected = Vector2.Distance(Screen(first),Screen(second));
            Assert.Greater(projected,0);
            Assert.IsTrue(SkinParts.NeedleProbe(loop,pose,Now,out float estimate,out int tests,measure:true));
            Assert.IsTrue(driver.NeedleClear(pose));
            Assert.AreEqual(local,loop.transform.worldToLocalMatrix * metal.localToWorldMatrix);
            Assert.LessOrEqual(estimate*1000,Mathf.Sqrt(best)+.001f);
            if (folder != null) File.AppendAllText(folder+"/gap.tsv",
                Invariant($"{caseId}\t{step}\t{pose.At:R}\t{V(first)}\t{V(second)}\t{Mathf.Sqrt(best):R}\t{projected:R}\t{faces.Length/3}\t{tris.Length/3}\t{pairs}\t{metal.GetInstanceID()}\t{estimate*1000:R}\t{tests}\n"));
            return .001f*Mathf.Sqrt(best);
        }

        [TestCase(2)]
        [TestCase(3)]
        public void FingerAndControls(int kind)
        {
            Open(kind,"finger"+kind,correct:false);
            var view = driver.View;
            var offset = LoopContact.Offset(view.Rect,view.Dpi);
            var px = Pixel(Probe())-offset;
            Assert.Greater(offset.y,0);
            void Finger(Phase sample,double at)
            {
                phase=sample.ToString();
                raw=px;
                working=px+offset;
                inputAt=at;
                if (log!=null) File.AppendAllText(folder+"/"+caseId+".touches.tsv",
                    Invariant($"{Now.Run}\t{at:R}\t7\t{sample}\t{V(px)}\tFalse\t{router.Mode}\t{router.SelectedTool}\t{V(offset)}\n"));
                router.Handle(7,sample,px,at);
                Show(at);
            }
            Finger(Phase.Began,.01);
            Show(.23);
            Assert.AreEqual(offset,driver.View.OffsetPx);
            Assert.AreEqual(Part().Key,driver.LastPose.Value.Key);
            var label = driver.GetComponentsInChildren<Text>().Single(t => t.text=="Игла");
            var canvas = label.canvas.rootCanvas;
            var scaler = canvas.GetComponent<CanvasScaler>();
            var mode = canvas.renderMode;
            var camera = canvas.worldCamera;
            var distance = canvas.planeDistance;
            float scale = canvas.scaleFactor;
            try
            {
                inspection.cullingMask |= 1 << canvas.gameObject.layer;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = inspection;
                canvas.planeDistance = .03f;
                canvas.scaleFactor = W/scaler.referenceResolution.x;
                Canvas.ForceUpdateCanvases();
                Frame("controls");
            }
            finally
            {
                canvas.worldCamera = camera;
                canvas.renderMode = mode;
                canvas.planeDistance = distance;
                canvas.scaleFactor = scale;
                Canvas.ForceUpdateCanvases();
            }
            Finger(Phase.Ended,.35);
            Assert.IsTrue(Part().AccessB);
        }

        [TestCase(1)]
        [TestCase(4)]
        [TestCase(5)]
        public void NotADome(int kind)
        {
            Open(kind,"other"+kind,pair:false);
            var part = Part();
            Send(Phase.Began,.01,Site.Position);
            Show(.25);
            Assert.IsNull(driver.LastPose.Value.Key);
            Frame("other");
            Send(Phase.Ended,.35,Site.Position);
            Show(.4);
            Assert.AreEqual(part,Part());
            Assert.IsEmpty(loop.Session.Transitions);
        }

        [Test]
        public void EmptyAndDiagnosticBoundaries()
        {
            Assert.IsTrue(loop.TryOpenTools(profile),loop.ProfileError);
            Assert.IsEmpty(Now.Parts);
            loop.SetCorrection(Vector2.zero,1);
            router.SelectTool(ToolKind.VidalNeedle);
            router.SetMode(GestureMode.Tool);
            var p=loop.Control(2).Position;
            Send(Phase.Began,0,p);
            Show(.25);
            Assert.IsNull(driver.LastPose.Value.Key);
            Send(Phase.Ended,.35,p);
            Show(.4);
            Assert.IsEmpty(loop.Session.Transitions);
            var v1 = Asset<CharacterProfile>("Character.asset").CreateSession(loop.Rest,new GestureRouter());
            Assert.AreEqual(22,v1.Layout.Count);
            var sites = Enumerable.Range(0,22).Select(i =>
            {
                var t=v1.Layout[i];
                Assert.IsTrue(v1.TryGetPoreZone(t.Id,out var zone));
                return PlacementAt(t.Id,1,t,zone);
            }).ToArray();
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,sites,Limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            primary=4;
            StartEpisode("diagnostic");
            loop.Navigate(Site.Position,.018f,true);
            router.SetMode(GestureMode.Tool);
            Send(Phase.Began,.01,Site.Position);
            Show(.30);
            Assert.IsNull(driver.LastPose.Value.Key);
            Frame("id4");
            Send(Phase.Ended,.35,Site.Position);
            Show(.4);
            Assert.AreEqual(22,Now.Parts.Count);
            foreach (int side in new[]{1,-1})
            {
                loop.Navigate(new Vector3(side*.019f,.008f,0),.018f,true);
                foreach (float y in new[]{8,2.2f})
                foreach (int sign in new[]{1,-1})
                {
                    double t=loop.Session.Timeline.ActiveSeconds+.1;
                    for (int i=0;i<=80;i++)
                    {
                        var target=Target(0,side*(sign==1 ? 14+i*.1f : 22-i*.1f),y);
                        Send(i==0 ? Phase.Began : Phase.Moved,t+i*.005,target.Position);
                        Show(t+i*.005);
                        Assert.IsNull(driver.LastPose.Value.Key);
                    }
                    Send(Phase.Ended,t+.41,Target(0,side*(sign==1 ? 22 : 14),y).Position);
                    Show(t+.42);
                }
            }
            Assert.IsEmpty(loop.Session.Transitions);
            foreach (var state in Now.Parts)
            {
                Assert.AreEqual((1,Owner.Target,true,false,0d),((int)state.Kind,state.Owner,state.Linked,state.AccessB,state.Path));
                Assert.IsTrue(v1.TryGetPoreZone(state.Key.Id,out var zone));
                Assert.AreEqual(zone,state.Origin);
            }
        }

        [TestCase("left-cheek",23,8)]
        [TestCase("right-cheek",-28,8)]
        [TestCase("nose",0,4)]
        [TestCase("forehead",0,69)]
        public void WorkingSide(string zone,float x,float y)
        {
            Open(2,"zone-"+zone,x,y,zone,false);
            Send(Phase.Began,.01,Probe());
            Show(.25);
            Assert.AreEqual(Part().Key,driver.LastPose.Value.Key);
            Frame("hold");
            Send(Phase.Ended,.35,Probe());
            Show(.84);
            Assert.IsTrue(Part().AccessB);
            Frame("pair");
        }

        [Test]
        public void WorkingRayAtSixtyDegreesIsRejected()
        {
            Open(2,"sixty");
            var normal = Quaternion.AngleAxis(60,-Site.Down)*Site.Normal;
            Aim(loop.Camera,Site.Position,normal,-Site.Down,8);
            Send(Phase.Began,.01,Probe());
            Show(.25);
            Assert.IsFalse(driver.LastPose.Value.Valid);
            Send(Phase.Ended,.35,Probe());
            Show(.50);
            Assert.IsFalse(Part().AccessB);
        }

        [Test]
        public void RealLoopAfterAccess()
        {
            Open(2,"real-loop");
            router.SelectTool(ToolKind.Loop);
            Send(Phase.Began,.01,Site.Position);
            Show(.5);
            Send(Phase.Ended,.51,Site.Position);
            Show(.55);
            Assert.AreEqual((0d,0d),(Part().Path,Part().Preload));
            router.SelectTool(ToolKind.VidalNeedle);
            Send(Phase.Began,.60,Probe());
            Send(Phase.Ended,.85,Probe());
            Show(.9);
            Assert.IsTrue(Part().AccessB);
            router.SelectTool(ToolKind.Loop);
            Send(Phase.Began,1,Site.Position);
            Show(1.7);
            Assert.That(Part().Path,Is.InRange(.001,.9999));
            Frame("partial");
            Send(Phase.Ended,1.71,Site.Position);
            Show(1.72);
            Assert.IsTrue(Part().Linked);
            Assert.IsFalse(Part(102).AccessB);
        }

        // Isolate the repeated height and sight checks from rendering. Warm both
        // texture write paths, and record the full upload cost separately.
        [Test]
        public void RepeatedProbeAndUpload()
        {
            Open(2,"cost");
            Send(Phase.Began,.01,Probe());
            Show(.11);
            var p=driver.LastPose.Value;
            Assert.IsTrue(SkinParts.NeedleProbe(loop,p,Now,out float gap,out int tests));
            var state=Now;
            var surface=loop.Parts.Surface;
            var before=surface.vertices;
            int samples=Arg("-f9Bench")==null ? 2 : 240;
            int warm=samples==2 ? 0 : 90;
            var timer=new System.Diagnostics.Stopwatch();
            var data=new double[samples,3];
            var tex=new Texture2D(128,1,TextureFormat.RGBAFloat,false,true);
            var row=new Color[tex.width];
            try
            {
                for (int i=-warm;i<samples;i++)
                {
                    timer.Restart();
                    bool ok=SkinParts.NeedleProbe(loop,p,Now,out float again,out int count);
                    timer.Stop();
                    double ms=timer.Elapsed.TotalMilliseconds;
                    Assert.IsTrue(ok);
                    Assert.AreEqual((gap,tests),(again,count));
                    var color=new Color(.01f*i,0,0,1);
                    timer.Restart();
                    tex.SetPixel(0,0,color);
                    tex.Apply(false,false);
                    timer.Stop();
                    double partial=timer.Elapsed.TotalMilliseconds;
                    timer.Restart();
                    for (int j=0;j<row.Length;j++) row[j]=color;
                    tex.SetPixels(row);
                    tex.Apply(false,false);
                    timer.Stop();
                    if (i<0) continue;
                    data[i,0]=ms;
                    data[i,1]=partial;
                    data[i,2]=timer.Elapsed.TotalMilliseconds;
                }
            }
            finally { Object.Destroy(tex); }
            Assert.AreSame(state,Now);
            Assert.IsTrue(before.SequenceEqual(surface.vertices));
            if (samples==2) return;
            using var file=File.CreateText(folder+"/probe.csv");
            file.WriteLine("gapM,tests,probeMs,partialMs,fullMs");
            for (int i=0;i<samples;i++)
                file.WriteLine(Invariant($"{gap:R},{tests},{data[i,0]:R},{data[i,1]:R},{data[i,2]:R}"));
        }

        // Opt in. Compare the same camera and T9 knots on the common test commit,
        // with metal and shadow only, then with both skin reflection channels.
        [UnityTest]
        public IEnumerator RecordedCost()
        {
            if (Arg("-f9Bench")==null)
            {
                Assert.IsEmpty(Now.Parts);
                yield break;
            }
            const int warm=90, count=240;
            using var calls = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
            using var passes = ProfilerRecorder.StartNew(ProfilerCategory.Render,"SetPass Calls Count");
            using var tris = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count");
            using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render,"GPU Frame Time");
            using var cpu = ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread");
            using var render = ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Render Thread");
            using var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame");
            bool timings = FrameTimingManager.IsFeatureEnabled();
            var ft = new FrameTiming[1];
            var timer = new System.Diagnostics.Stopwatch();
            var old = loop.Camera.enabled;
            loop.Camera.enabled = false;
            File.WriteAllText(folder+"/system.txt",Invariant($"{SystemInfo.operatingSystem} | {SystemInfo.processorType} | {SystemInfo.systemMemorySize} MB | {SystemInfo.graphicsDeviceName} | {SystemInfo.graphicsDeviceVersion} | Unity Editor {Application.unityVersion} | {W}x{H} | warm {warm} + {count} | VSync {QualitySettings.vSyncCount} | target {Application.targetFrameRate} | frameTiming={timings} | GPU={gpu.Valid} | {Arg("-f9Sha")}"));
            try
            {
                var off=new Texture2D(2,2,TextureFormat.RGBAFloat,false,true);
                off.SetPixels(new Color[4]);
                off.Apply();
                foreach (string mode in Arg("-f9Bench").Split(','))
                {
                    Open(2,mode);
                    var clear=driver.NeedleClear;
                    int probes=0;
                    if (clear!=null) driver.NeedleClear=p=>{ probes++; return clear(p); };
                    Aim(inspection,Site.Position,Site.Normal,-Site.Down,7.6f);
                    var point=Probe();
                    var x=Site.Right;
                    double t=100;
                    Show(t);
                    yield return null; // End-of-frame disposal of the previous run's mesh.
                    var metal=loop.GetComponentsInChildren<MeshRenderer>().SingleOrDefault(r=>r.name=="Vidal needle");
                    Assert.AreEqual(mode!="base",metal!=null);
                    var rows=new double[count,16];
                    foreach (string stage in new[]{"idle","move","hold","release","two"})
                    {
                        if (stage=="move")
                        {
                            Send(Phase.Began,t+=.01,point);
                            Show(t);
                        }
                        if (stage=="release")
                        {
                            Show(t+=.25);
                            Send(Phase.Ended,t+=.01,point);
                            Show(t);
                            Assert.IsTrue(Part().AccessB);
                        }
                        if (stage=="two")
                        {
                            Send(Phase.Began,t+=.01,Probe(102));
                            Send(Phase.Ended,t+=.35,Probe(102));
                            Show(t+=.52);
                            Assert.IsTrue(Part(102).AccessB);
                        }
                        double start=t;
                        for (int i=-warm;i<count;i++)
                        {
                            double u=(i+warm+1d)/(warm+count);
                            t=start+u*(stage=="release" ? .105 : .18);
                            probes=0;
                            timer.Restart();
                            if (stage=="move") Send(Phase.Moved,t,point+x*(.00006f*Mathf.Sin(12*Mathf.PI*(float)u)));
                            Show(t);
                            double update=timer.Elapsed.TotalMilliseconds;
                            if (mode=="metal") loop.Skin.SetTexture("_VidalResponse",off);
                            inspection.Render();
                            timer.Stop();
                            if (timings) FrameTimingManager.CaptureFrameTimings();
                            yield return null;
                            if (i<0) continue;
                            bool expected=mode!="base" && stage is "move" or "hold" or "release";
                            if (expected!=(metal && metal.enabled)) Assert.Fail("Unexpected cone state "+stage);
                            if (expected)
                            {
                                var tip=inspection.WorldToViewportPoint(metal.transform.position);
                                if (tip.z<=0 || tip.x<0 || tip.x>1 || tip.y<0 || tip.y>1)
                                    Assert.Fail("Cone outside measurement");
                            }
                            rows[i,0]=t;
                            rows[i,1]=Time.unscaledDeltaTime*1000;
                            rows[i,2]=cpu.Valid ? cpu.LastValue/1e6 : -1;
                            rows[i,3]=render.Valid ? render.LastValue/1e6 : -1;
                            rows[i,4]=gpu.Valid ? gpu.LastValue/1e6 : -1;
                            rows[i,5]=timings && FrameTimingManager.GetLatestTimings(1,ft)>0 ? ft[0].gpuFrameTime : -1;
                            rows[i,6]=update;
                            rows[i,7]=timer.Elapsed.TotalMilliseconds-update;
                            rows[i,8]=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                            rows[i,9]=gc.Valid ? gc.LastValue : -1;
                            rows[i,10]=calls.Valid ? calls.LastValue : -1;
                            rows[i,11]=passes.Valid ? passes.LastValue : -1;
                            rows[i,12]=tris.Valid ? tris.LastValue : -1;
                            rows[i,13]=probes;
                            rows[i,14]=expected ? 1 : 0;
                            rows[i,15]=Now.Score;
                        }
                        using var file = File.CreateText($"{folder}/{mode}-{stage}.csv");
                        file.WriteLine("active,frameMs,mainMs,renderMs,gpuMs,timingGpuMs,updateMs,submitMs,allocated,frameBytes,draws,passes,tris,probes,visible,score");
                        for (int i=0;i<count;i++)
                        {
                            for (int j=0;j<rows.GetLength(1);j++)
                            {
                                if (j>0) file.Write(',');
                                file.Write(rows[i,j].ToString("R",System.Globalization.CultureInfo.InvariantCulture));
                            }
                            file.WriteLine();
                        }
                    }
                }
                Object.Destroy(off);
                // The 'release' sweep above samples the optical transition only.
                // Measure the actual Ended on fresh sessions outside the reset frame.
                if (Arg("-f9Event") != null)
                {
                    const int priming=3, repeats=20;
                    var timing=new double[repeats,7];
                    for (int i=-priming;i<repeats;i++)
                    {
                        Open(2,"release-event");
                        yield return null;
                        Aim(inspection,Site.Position,Site.Normal,-Site.Down,7.6f);
                        var point=Probe();
                        var clear=driver.NeedleClear;
                        int probes=0;
                        if (clear!=null) driver.NeedleClear=p=>{ probes++; return clear(p); };
                        Show(100);
                        Send(Phase.Began,100.01,point);
                        Show(100.26);
                        Assert.IsFalse(Part().AccessB);
                        if (clear!=null)
                        {
                            var tip=inspection.WorldToViewportPoint(Steel.transform.position);
                            Assert.IsTrue(tip.z>0 && tip.x>=0 && tip.y>=0 && tip.x<1 && tip.y<1);
                        }
                        inspection.Render();
                        yield return null;
                        probes=0;
                        long initial=System.GC.GetAllocatedBytesForCurrentThread();
                        timer.Restart();
                        Send(Phase.Ended,100.27,point);
                        driver.AdvanceTo(100.27);
                        double commitMs=timer.Elapsed.TotalMilliseconds;
                        loop.Tick(1f/60);
                        double elapsed=timer.Elapsed.TotalMilliseconds;
                        inspection.Render();
                        timer.Stop();
                        long used=System.GC.GetAllocatedBytesForCurrentThread()-initial;
                        Assert.IsTrue(Part().AccessB);
                        Assert.AreEqual(1,loop.Session.Transitions.Count);
                        Assert.IsTrue(Steel);
                        yield return null;
                        if (i<0) continue;
                        timing[i,0]=elapsed;
                        timing[i,1]=timer.Elapsed.TotalMilliseconds-elapsed;
                        timing[i,2]=used;
                        timing[i,3]=probes;
                        timing[i,4]=cpu.Valid ? cpu.LastValue/1e6 : -1;
                        timing[i,5]=commitMs;
                        timing[i,6]=gc.Valid ? gc.LastValue : -1;
                    }
                    using var output=File.CreateText(folder+"/ended.csv");
                    output.WriteLine("updateMs,submitMs,managedBytes,probes,mainMs,commitMs,frameBytes");
                    for (int i=0;i<repeats;i++)
                        output.WriteLine(Invariant($"{timing[i,0]:R},{timing[i,1]:R},{timing[i,2]:R},{timing[i,3]:R},{timing[i,4]:R},{timing[i,5]:R},{timing[i,6]:R}"));
                }
            }
            finally { loop.Camera.enabled=old; }
        }

        [Test]
        public void BackgroundAndUiDoNotAcquire()
        {
            var first=Dome(101,2,28,8,"left-cheek");
            var t=Target(0,30.6f,8);
            var background=new Placement(4,"left-cheek",new Anchor(t.Triangle,t.Weights),112,
                (float)catalog[4].radiusM,loop.Layout.Support.SupportHash);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,new[]{first,background},Limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            loop.Navigate(Site.Position,.008f,true);
            router.SelectTool(ToolKind.VidalNeedle);
            router.SetMode(GestureMode.Tool);
            StartEpisode("background");
            Send(Phase.Began,.01,t.Position);
            Show(.23);
            Assert.IsNull(driver.LastPose.Value.Key);
            Frame("background");
            Send(Phase.Ended,.35,t.Position);
            Send(Phase.Began,.4,Probe(),true);
            Send(Phase.Moved,.5,Probe());
            Send(Phase.Ended,.8,Probe());
            Show(.9);
            Assert.IsFalse(Part().AccessB);
            Assert.IsEmpty(loop.Session.Transitions);
            Assert.IsFalse(Steel);
        }

        [TestCase(2)]
        [TestCase(3)]
        public void CancelRestoresReflection(int kind)
        {
            Open(kind,"cancel"+kind);
            var rest=Frame("rest");
            Send(Phase.Began,0,Probe()+Site.Right*.001f);
            Send(Phase.Moved,.1,Probe());
            Show(.3);
            Assert.IsTrue(Steel);
            Frame("held");
            Send(Phase.Ended,.35,Probe());
            Send(Phase.Canceled,.35,Probe());
            Show(.35);
            Assert.IsFalse(Part().AccessB);
            Assert.IsEmpty(loop.Session.Transitions);
            Assert.IsFalse(Steel);
            var canceled=Frame("equal");
            Assert.AreEqual(0,Delta(rest,canceled));
            Send(Phase.Began,.5,Probe());
            Show(.6);
            Send(Phase.Ended,.61,Probe());
            Show(.7);
            Assert.AreEqual(0,Delta(rest,Frame("early")));
            Assert.IsFalse(Part().AccessB);
            Assert.IsFalse(Steel);
        }

        [Test]
        public void LostLastPoseAndSuppressedReplay()
        {
            Open(2,"late");
            var key=Part().Key;
            Send(Phase.Began,.01,Probe());
            Show(.22);
            Assert.IsTrue(Steel);
            // Remove presentation just as K3 commits. The last invalid pose can
            // no longer reach the view. Rebinding must restore B immediately.
            void Detach(Transition e, Snapshot current,Feedback cue)
            {
                if (e.Event==EventKind.AccessConfirmed) loop.enabled=false;
            }
            loop.Session.TransitionRecorded+=Detach;
            Send(Phase.Ended,.35,Probe());
            driver.AdvanceTo(.35);
            loop.Session.TransitionRecorded-=Detach;
            Assert.IsFalse(Steel);
            loop.enabled=true;
            Show(loop.Session.Timeline.ActiveSeconds+.01);
            Assert.AreEqual(key,Part().Key);
            Assert.IsTrue(Part().AccessB);
            var pair=Frame("restored",5);
            Show(loop.Session.Timeline.ActiveSeconds+.2);
            Assert.AreEqual(0,Delta(pair,Frame("later",5)));
            Assert.AreEqual(1,loop.Session.Transitions.Count);
        }

        [Test]
        public void InvalidSupportAndRouteLeaveEmptyLaunchIntact()
        {
            var run = Now.Run;
            var dome=Dome(101,3,28,8,"left-cheek");
            var unproven=new Placement(101,dome.Zone,dome.Anchor,dome.Site,dome.RadiusM,dome.SupportHash,
                dome.Shape,new Route(101,dome.Routes[0].Steps[0]));
            var stale=new Placement(101,dome.Zone,dome.Anchor,dome.Site,dome.RadiusM,"stale",dome.Shape,dome.Routes[0]);
            foreach (var item in new[]{unproven,stale})
            {
                Assert.IsFalse(loop.TryOpenTools(profile,catalog,new[]{item},Limits,0,this));
                Assert.AreEqual(run,Now.Run);
                Assert.IsEmpty(Now.Parts);
            }
            var invalid=Object.Instantiate(profile);
            try
            {
                var copy=new SerializedObject(invalid);
                copy.FindProperty("masksVersion").stringValue="wrong";
                copy.ApplyModifiedPropertiesWithoutUndo();
                Assert.IsFalse(loop.TryOpenTools(invalid));
                Assert.AreEqual(run,Now.Run);
            }
            finally { Object.Destroy(invalid); }
        }

        [Test]
        public void TipOverApexCannotConfirm()
        {
            Open(2,"hidden");
            Send(Phase.Began,.01,Site.Position);
            Show(.22);
            Assert.IsNull(driver.LastPose.Value.Key);
            Frame("blocked");
            Send(Phase.Ended,.35,Site.Position);
            Show(.36);
            Assert.IsFalse(Part().AccessB);
        }

        [Test]
        public void SlopesAndReleaseOverlap()
        {
            Open(3,"slopes");
            var other=Site.Position+Site.Right*.000125f+Site.Down*.000372f;
            Send(Phase.Began,.01,other);
            Show(.23);
            Assert.AreEqual(Part().Key,driver.LastPose.Value.Key);
            Frame("lower");
            Send(Phase.Ended,.3,Site.Position);
            Show(.31);
            Assert.IsFalse(Part().AccessB);
            Assert.IsFalse(Steel);
            Send(Phase.Began,.45,Probe());
            Send(Phase.Ended,.7,Probe());
            Show(.8);
            Assert.IsTrue(Part().AccessB);
            Assert.AreEqual(1,loop.Session.Transitions.Count);
        }

        [Test]
        public void RejectedRetreatNeedsNewContact()
        {
            Open(2,"edge",22,8,"left-cheek",false);
            Send(Phase.Began,.01,Probe());
            Show(.01);
            Assert.AreEqual(Part().Key,driver.LastPose.Value.Key);
            Send(Phase.Ended,.35,Probe());
            Show(.35);
            Assert.IsFalse(Part().AccessB);
            Assert.IsFalse(Steel);
        }

        // Perpendicular sections of the coat in the native 900 x 1600 buffer.
        // On the unmodified Face02, the central 40 px in mode 5 contain only grain.
        static int[] Bands(Color32[] image,int kind,int dx)
        {
            var samples = new float[72];
            int x=W/2+(kind==2 ? 0 : -6)+dx;
            for (int i=0;i<samples.Length;i++)
                for (int j=-3;j<=3;j++)
                    samples[i]+=Mathf.GammaToLinearSpace(image[(H/2-36+i)*W+x+j].g/255f)/7;
            var peaks=new List<int>();
            float half=samples.Max()*.5f;
            Assert.Greater(half,.025f);
            for (int i=0;i<samples.Length;i++)
            {
                if (samples[i]<half) continue;
                int start=i;
                while (i<samples.Length && samples[i]>=half) i++;
                if (i-start>=3) peaks.Add(i-start);
            }
            return peaks.ToArray();
        }

        Color32[] Isolated(string stage,int light=5)
        {
            var steel = Steel;
            var shadow = loop.Skin.GetTexture("_VidalShade");
            try
            {
                if (steel) steel.enabled=false;
                loop.Skin.SetTexture("_VidalShade",null);
                return Frame(stage,light);
            }
            finally
            {
                loop.Skin.SetTexture("_VidalShade",shadow);
                if (steel) steel.enabled=true;
            }
        }

        static void VisibleValley(Color32[] color,int kind)
        {
            float Section(int y)
            {
                int sum = 0;
                for (int i=-4;i<=4;i++) sum += color[(H-1-y)*W+W/2+(kind==2 ? 0 : -6)+i].g;
                return sum/9f;
            }
            float upper=Enumerable.Range(776,14).Max(Section);
            float lower=Enumerable.Range(802,14).Max(Section);
            float dip=Enumerable.Range(790,13).Min(Section);
            Assert.Greater(Mathf.Min(upper,lower)-dip,9f,"Pair lost in portrait lighting");
        }

        [TestCase(0)]
        [TestCase(30)]
        [TestCase(60)]
        public void ReleaseGroups(int fps)
        {
            rate=fps;
            foreach (var (cancel,first) in new[]{(.34,true),(.35,true),(.35,false),(.36,false)})
            {
                Open(2,$"boundary-{fps}-{(int)System.Math.Round(cancel*100)}-{first}");
                Send(Phase.Began,0,Probe()+Site.Right*.001f);
                Send(Phase.Moved,.1,Probe());
                for (int i=1;i<fps*.34;i++) Show((double)i/fps);
                if (first) Send(Phase.Canceled,cancel,Probe());
                Send(Phase.Ended,.35,Probe());
                if (!first) Send(Phase.Canceled,cancel,Probe());
                Show(.5);
                Assert.AreEqual(cancel>.35,(bool)Steel);
                Show(.85);
                Assert.AreEqual(cancel>.35,Part().AccessB,caseId);
                Assert.AreEqual(cancel>.35 ? 1 : 0,loop.Session.Transitions.Count);
                Assert.IsFalse(Part(102).AccessB);
                Assert.IsFalse(Steel);
                if (fps==60 && folder!=null) Frame("result");
            }
        }

        [Test]
        public void ThresholdAndFeedback()
        {
            int n=0;
            foreach (var hold in new[]{.199999999,.20,.200000001})
            foreach (int channels in new[]{0,1,2,3})
            {
                Open(2,"feedback-"+n++);
                var cues = new List<Feedback>();
                loop.Session.SoundEnabled=(channels&1)!=0;
                loop.Session.HapticsEnabled=(channels&2)!=0;
                loop.Session.FeedbackRequested+=cues.Add;
                Send(Phase.Began,.1,Probe());
                Send(Phase.Ended,.1+hold,Probe());
                Show(.6);
                Assert.AreEqual(hold>=.2,Part().AccessB);
                if (Part().AccessB && loop.Session.SoundEnabled)
                {
                    var cue = cues.Single();
                    Assert.AreEqual((CueKind.Access,true,false),
                        (cue.Cue,cue.Sound,cue.Haptic));
                }
                else Assert.IsEmpty(cues);
            }
        }

        [TestCase(2,30)]
        [TestCase(2,60)]
        [TestCase(3,30)]
        [TestCase(3,60)]
        public void AccessAndContinuation(int kind,int fps)
        {
            rate=fps;
            Open(kind,$"r2-{kind}-{fps}");
            var initial = Part();
            Send(Phase.Began,0,Probe()+Site.Right*.001f);
            Send(Phase.Moved,.1,Probe());
            for (int i=1;i<fps*.35;i++) Show((double)i/fps);
            Assert.AreEqual(1,driver.LastPose.Value.Factors[1]);
            Assert.IsFalse(Part().AccessB);
            Send(Phase.Ended,.35,Probe());
            Show(.35);
            Assert.IsTrue(Part().AccessB);
            Assert.AreEqual((0d,0d,Owner.Target,true,false,0d),
                (Part().Path,Part().Volume,Part().Owner,Part().Linked,Part().ShoulderPassed,Part().Preload));
            Assert.AreEqual((initial.Key,.35),(loop.Session.Transitions.Single().Key,loop.Session.Transitions.Single().At));
            Show(.83);
            var pair = Frame("confirmed");
            Send(Phase.Began,.84,Probe());
            Send(Phase.Ended,1.05,Probe());
            Show(1.06);
            Assert.IsTrue(loop.SelectZone("nose"));
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            Show(1.1);
            Assert.AreEqual(0,Delta(pair,Frame("return")));
            Assert.AreEqual(1,loop.Session.Transitions.Count);
            var timeline = loop.Session.Timeline;
            var shape = loop.Session.ShapeFor(101);
            void Load(ToolCode tool,double at,double duration)
            {
                timeline.Push(at,new Drive(initial.Key,tool,p:1,c:1));
                timeline.Push(at+duration,new Drive(initial.Key,tool,action:ActionKind.Release));
                Show(at+duration);
            }
            if (kind==3)
            {
                Load(ToolCode.Loop,1.2,.8);
                Assert.AreEqual(0,Part().Path);
                Load(ToolCode.Fingers,2.1,shape.Delay+shape.FirstSeconds*.25);
                Assert.Greater(Part().Path,0);
                Assert.IsFalse(Part().ShoulderPassed);
                return;
            }
            // Controlled K4 drive, unit effective load, no second threshold after the break.
            double t = shape.Delay, u = shape.FirstSeconds;
            Load(ToolCode.Loop,1.2,t+u*.5);
            Assert.That(Part().Path,Is.EqualTo(.5).Within(1e-6));
            Assert.That(Part().Volume,Is.EqualTo(.5).Within(1e-6));
            Assert.IsTrue(Part().Linked);
            Frame("half-exit");
            Load(ToolCode.Loop,1.3+t+u*.5,u*.5);
            Assert.AreEqual((1,0,1),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.IsFalse(Part(102).AccessB);
            Debug.Log(Invariant($"F9 R2 {fps} T={t:R} U={u:R} path={Part().Path:R} score={Now.Score}"));
        }

        [Test]
        public void RestoreTwoKeysAndRestart()
        {
            Open(2,"twokeys");
            void Confirm(int id,double at)
            {
                Send(Phase.Began,at,Probe(id));
                Send(Phase.Ended,at+.25,Probe(id));
                Show(at+.75);
                Assert.IsTrue(Part(id).AccessB);
            }
            Confirm(101,.01);
            var one = Frame("first",5);
            Confirm(102,.8);
            var two = Frame("both",5);
            Assert.AreEqual(0,Delta(one,two));
            Assert.Greater(Delta(one,two,Mathf.RoundToInt(Vector3.Distance(Site.Position,loop.Site(102).Position)*W/.0076f)),20);
            long run = Now.Run;
            loop.enabled = false;
            loop.enabled = true;
            loop.Parts.SetLowDetail(true);
            Show(1.6);
            Assert.AreEqual(run,Now.Run);
            Assert.IsTrue(Part().AccessB && Part(102).AccessB);
            Assert.AreEqual(2,loop.Session.Transitions.Count);
            Assert.AreEqual(0,Delta(two,Frame("restored",5)));
            StopEpisode();
            loop.RestartSession();
            Assert.AreNotEqual(run,Now.Run);
            Assert.IsFalse(Part().AccessB || Part(102).AccessB);
            Assert.IsFalse(Steel);
        }

        [TestCase("neighbor")]
        [TestCase("camera")]
        [TestCase("disable")]
        [TestCase("second")]
        [TestCase("ui")]
        [TestCase("reset")]
        [TestCase("pause")]
        [TestCase("focus")]
        [TestCase("zone")]
        [TestCase("history")]
        [TestCase("outside")]
        [TestCase("tool")]
        public void InterruptedPreview(string reason)
        {
            Open(2,"loss-"+reason);
            var first=Frame("rest",5);
            Send(Phase.Began,.01,Probe());
            Show(.23);
            Assert.IsTrue(Steel);
            switch (reason)
            {
                case "neighbor": Send(Phase.Moved,.25,Probe(102)); break;
                case "camera": router.SetMode(GestureMode.Camera); break;
                case "tool": router.SelectTool(ToolKind.Loop); break;
                case "second": Send(Phase.Began,.25,Probe(),false,2); break;
                case "ui": Send(Phase.Moved,.25,Probe(),true); break;
                case "outside": router.Handle(1,Phase.Moved,loop.Camera.pixelRect.max+Vector2.one,.25); break;
                case "zone": loop.SelectZone("nose"); break;
                case "reset": router.Reset(); break;
                case "pause":
                case "focus":
                    bool pause=reason=="pause";
                    var input=driver.GetComponent<GestureInput>();
                    string callback=pause ? "OnApplicationPause" : "OnApplicationFocus";
                    input.SendMessage(callback,pause);
                    input.SendMessage(callback,!pause);
                    break;
                case "history": driver.HistoryLost(.25); break;
                case "disable":
                    driver.enabled=false;
                    loop.Tick(1f/60);
                    Assert.IsFalse(Steel);
                    driver.enabled=true;
                    loop.Tick(1f/60);
                    break;
            }
            double resume=System.Math.Max(.6,loop.Session.Timeline.ActiveSeconds+.01);
            Send(Phase.Ended,resume,Probe());
            Show(resume+.1);
            Assert.IsFalse(Steel);
            Assert.IsFalse(Part().AccessB || Part(102).AccessB);
            router.SelectTool(ToolKind.VidalNeedle);
            router.SetMode(GestureMode.Tool);
            loop.Tick(1f/60);
            Assert.AreEqual(0,Delta(first,Frame("cleared",5)));
            Assert.IsEmpty(loop.Session.Transitions);
        }

        void Album(string stage,bool diagnostics=false)
        {
            if (folder == null) return;
            foreach (int angle in new[]{0,45,-45,60,-60})
            {
                foreach (float mm in new[]{7.6f,46f})
                foreach (int light in new[]{0,12})
                    Frame(stage,light,angle,mm);
                if (diagnostics)
                    foreach (int light in new[]{4,5,6,9,13}) Frame(stage,light,angle);
            }
        }

        [Test]
        public void LoopAfterPuncture()
        {
            Open(2,"loop-02");
            Send(Phase.Began,.01,Probe());
            Show(.28);
            Send(Phase.Ended,.35,Probe());
            Show(.53);
            Show(.86);
            Assert.IsTrue(Part().AccessB);
            router.SelectTool(ToolKind.Loop);
            Send(Phase.Began,1,Site.Position);
            for (int i=0;i<=120;i++)
            {
                Show(1+i/60d);
                if (i==42) Assert.That(Part().Path,Is.InRange(.001,.9999));
                if (i==63) Frame("separated",0,45,7.6f);
                if (Part().Linked) Assert.IsFalse(Blood);
            }
            Send(Phase.Ended,3.01,Site.Position);
            Show(3.66);
            Frame("released",0,0,4.6f);
            Assert.IsFalse(Part().Linked);
            Assert.IsTrue(Blood);
            Assert.AreEqual(1,Now.Score);
            StopEpisode();
            loop.RestartSession();
            Assert.IsFalse(Blood);
        }

        [TestCase(2)]
        [TestCase(3)]
        public void ConfirmedStroke(int kind)
        {
            Open(kind,"stroke"+kind);
            Send(Phase.Began,0,Probe()+Site.Right*.001f);
            Send(Phase.Moved,.1,Probe());
            Show(.30);
            Assert.IsTrue(Steel);
            Send(Phase.Ended,.35,Probe());
            Show(.35);
            Assert.IsTrue(Part().AccessB);
            Show(.53);
            Assert.IsTrue(Steel,"Needle missing at penetration");
            Assert.Less(Vector3.Dot(Steel.transform.localPosition-Site.Position,Site.Normal),.00015f);
            Show(.85);
            Assert.IsFalse(Steel);
            Assert.AreEqual((0d,0d,true),(Part().Path,Part().Volume,Part().Linked));
        }

        MeshRenderer Blood => loop.GetComponentsInChildren<MeshRenderer>()
            .FirstOrDefault(r => r.name == "Blood 101" && r.enabled);

        [TestCase(2)]
        [TestCase(3)]
        public void PunctureToCleanup(int kind)
        {
            Open(kind,"story"+kind);
            rate = 60;
            var key = Part().Key;
            var shape = loop.Session.ShapeFor(101);
            var tool = kind==2 ? ToolCode.Loop : ToolCode.Fingers;
            const double press = .95;
            double end = press+shape.Delay+shape.FirstSeconds+shape.SecondDelay+shape.SecondSeconds;
            Debug.Log(Invariant($"F9 story {kind} release={end:R}"));
            bool shoulder = false, output = false;
            for (int i=0;i<=(end+.7)*rate;i++)
            {
                double at = i/(double)rate;
                if (i==0) Send(Phase.Began,0,Probe()+Site.Right*.001f);
                if (i==6) Send(Phase.Moved,.10,Probe());
                if (i==21) Send(Phase.Ended,.35,Probe());
                if (i==57)
                {
                    router.SetMode(GestureMode.Camera);
                    loop.Session.Timeline.Push(press,new Drive(key,tool,p:1,c:1));
                    loop.Session.Timeline.Push(end+.01,new Drive(key,tool,action:ActionKind.Release));
                }
                Show(at);
                var p = Part();
                Assert.AreEqual(i>=21,p.AccessB);
                if (at<=press) Assert.AreEqual(0,p.Volume);
                if (p.Linked || at < end+.08) Assert.IsFalse(Blood);
                shoulder |= p.Phase == PhaseKind.Shoulder;
                output |= p.Linked && p.Volume>0 && p.Volume<1;
                if (folder != null)
                {
                    Frame($"p{i:000}",0,0,4.6f);
                    Frame($"p{i:000}",0,60,4.6f);
                    if (i is 18 or 27 or 32 or 36 or 45 or 74 or 90 or 120 or 138 or 160)
                    {
                        Frame($"p{i:000}",12,60,4.6f);
                        Frame($"p{i:000}",0,0,7.6f);
                    }
                }
            }
            Assert.IsTrue(output);
            Assert.AreEqual(kind==3,shoulder);
            Assert.IsFalse(Part().Linked);
            Assert.AreEqual(Owner.Landed,Part().Owner);
            Assert.AreEqual(1,Now.Score);
            Assert.IsTrue(Blood);
            Assert.That(Blood.transform.localScale.x*1000,Is.EqualTo(kind==2 ? .119f : .225f).Within(.001));
            Assert.AreEqual(1,loop.Session.Transitions.Count(t=>t.Event==EventKind.Detached));
            double wipe = end+.8;
            router.SelectTool(ToolKind.Tissue);
            router.SetMode(GestureMode.Tool);
            Send(Phase.Began,wipe,Site.Position);
            Show(wipe+.04);
            Assert.IsTrue(Blood,"Tissue is still above the cheek.");
            Show(wipe+.3);
            Frame("cloth",0,0,7.6f);
            Send(Phase.Ended,wipe+.35,Site.Position);
            Show(wipe+.36);
            router.SetMode(GestureMode.Camera);
            Show(wipe+.6);
            Frame("clean",0,0,4.6f);
            Frame("clean",0,60,4.6f);
            Assert.IsTrue(loop.SelectZone("nose"));
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            Show(wipe+.7);
            Assert.IsFalse(Blood);
            Assert.AreEqual(1,Now.Score);
        }

        [TestCase(2)]
        [TestCase(3)]
        public void VisibleOnlyAfterRelease(int kind)
        {
            Open(kind,"sequence"+kind);
            rate = 60;
            Album("rest",true);
            Send(Phase.Began,0,Probe()+Site.Right*.001f);
            Send(Phase.Moved,.10,Probe());
            for (int i=0;i<=51;i++)
            {
                if (i==21) Send(Phase.Ended,.35,Probe());
                Show(i/60d);
                Assert.AreEqual(i>=21,Part().AccessB);
                if (folder != null)
                {
                    Frame($"m{i:00}");
                    Frame($"m{i:00}",0,-45);
                    switch (i)
                    {
                        case 0: Album("approach"); break;
                        case 6: Album("select"); break;
                        case 12: Album("half",true); break;
                        case 18: Album("held",true); break;
                        case 20: Album("before"); break;
                        case 21: Album("confirmed",true); break;
                        case 22: Album("first",true); break;
                        case 32: Album("entry",true); break;
                        case 51: Album("two",true); break;
                    }
                }
            }
            router.SelectTool(ToolKind.Loop);
            Show(.9);
            Album("away");
            Assert.IsTrue(loop.SelectZone("nose"));
            Show(1);
            Album("zone");
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            Show(1.1);
            Album("return");
            loop.Parts.SetLowDetail(true);
            Show(1.2);
            Album("low");
            Assert.AreEqual(1,loop.Session.Transitions.Count);
            StopEpisode();
            loop.RestartSession();
            StartEpisode("restart"+kind);
            Show(.1);
            Assert.IsFalse(Part().AccessB);
            Album("restart");
        }

        [TestCase(2)]
        [TestCase(3)]
        public void GapAndTwoArcs(int kind)
        {
            Open(kind,"gap"+kind);
            var mesh = loop.Parts.Surface;
            var beforeVertices = mesh.vertices;
            var beforeFinish = new List<Vector4>();
            mesh.GetUVs(3,beforeFinish);
            Assert.AreEqual(beforeVertices.Length,beforeFinish.Count);
            var indices = mesh.triangles;
            var start = Part();
            var center = Site.Position;
            var skin = beforeVertices.Select(v => (v-center)*1000).ToArray();
            float minGapM = float.PositiveInfinity;
            var closed = Frame("closed",5);
            Frame("rest");
            var albedo=Frame("pigment",9);
            Color32[] half=null;
            Send(Phase.Began,0,Probe()+Site.Right*.001f);
            Send(Phase.Moved,.10,Probe());
            for (int i=0;i<=12;i++)
            {
                Show(.1+i/60d);
                Assert.That(driver.LastPose.Value.Key,Is.EqualTo(start.Key),$"pose {i}");
                minGapM = Mathf.Min(minGapM,MeasureGap(skin,indices,i));
                if (i==3) Assert.That(driver.LastPose.Value.Factors[1],Is.EqualTo(.15625).Within(1e-5));
                if (i==6) half=Isolated("half");
                if (i==6) Assert.That(driver.LastPose.Value.Factors[1],Is.EqualTo(.5f).Within(1e-5));
            }
            Assert.That(minGapM,Is.Positive);
            Assert.IsTrue(float.IsFinite(minGapM));

            Assert.That(driver.LastPose.Value.Factors[1],Is.EqualTo(1));
            Assert.IsFalse(Part().AccessB);
            bool visible = Steel;
            Debug.Log(Invariant($"F9 minGapM={minGapM:R} kind={kind}"));
            Frame("hold");
            var renderer = Steel;
            renderer.enabled=false;
            var shade=Frame("shadow");
            renderer.enabled=true;
            var clean=Isolated("bare",0);
            Assert.IsTrue(shade.Where((c,i) => clean[i].g-c.g>3).Take(100).Count()==100);
            var preview = Isolated("hold");
            Send(Phase.Ended,.35,Probe());
            Show(.35);
            var change = loop.Session.Transitions.Single(t => t.Event == EventKind.AccessConfirmed);
            Assert.AreEqual(start.Key,change.Key);
            Assert.That(change.At,Is.EqualTo(.35).Within(1e-10));
            Assert.IsTrue(Part().AccessB);
            Show(.84);
            var color = Frame("settled");
            var pair = Frame("settled",5);
            Assert.IsTrue(albedo.SequenceEqual(Frame("after",9)));
            foreach (int dx in new[]{-12,0,12})
            {
                int a=Bands(closed,kind,dx).Single();
                int b=Bands(half,kind,dx).Single();
                int c=Bands(preview,kind,dx).Single();
                Assert.That(a,Is.LessThan(b));
                Assert.That(b,Is.LessThan(c));
                Assert.AreEqual(2,Bands(pair,kind,dx).Length);
            }
            VisibleValley(color,kind);
            var afterVertices = mesh.vertices;
            CollectionAssert.AreEqual(beforeVertices,afterVertices);
            var afterFinish = new List<Vector4>();
            mesh.GetUVs(3,afterFinish);
            Assert.IsTrue(beforeFinish.SequenceEqual(afterFinish),"An optical confirmation rewrote the F3 field.");
            CollectionAssert.AreEqual(indices,mesh.triangles);
            Assert.AreEqual((start.Owner,start.Linked,start.Path,start.Volume),(Part().Owner,Part().Linked,Part().Path,Part().Volume));
            Assert.AreEqual((0,0,kind == 2 ? 2 : 1),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            if (kind == 2)
            {
                Assert.IsFalse(Part(102).AccessB);
                Assert.AreEqual(0,Delta(closed,pair,Mathf.RoundToInt(Vector3.Distance(Site.Position,loop.Site(102).Position)*W/.0076f)));
            }
            Debug.Log($"F9 kind={kind} triangles={indices.Length/3} metal={visible} clear={driver.NeedleClear != null} preview={Delta(closed,preview)} pair={Delta(closed,pair)}");
            Assert.IsTrue(visible && driver.NeedleClear != null && Delta(closed,preview)>40 && Delta(closed,pair)>40,
                $"Expected visible cone, relief check and two coat changes. Metal={visible}, clear={driver.NeedleClear != null}, preview={Delta(closed,preview)}, pair={Delta(closed,pair)}");
        }

        [TestCase(3,28)]
        [TestCase(2,22)]
        public void DisconnectCannotBypassAnUnprocessedRelease(int kind,int x)
        {
            Open(kind,"disconnect"+kind,x,8,"left-cheek",false);
            var position=kind==3 ? Site.Position : Probe();
            Send(Phase.Began,.01,position);
            if (kind==2)
            {
                Show(.01);
                Assert.AreEqual(Part().Key,driver.LastPose.Value.Key);
            }
            Send(Phase.Ended,.35,position);
            var session=loop.Session;
            loop.enabled=false;
            Assert.IsFalse(session.Current.Parts[0].AccessB);
            Assert.IsEmpty(session.Transitions);
            Assert.IsNull(driver.NeedleClear);
            Assert.IsFalse(Steel);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void RetreatCannotCrossTheHighDomeBetweenFrames(bool middle)
        {
            Open(3,"sweep"+middle);
            var position=Site.Position-.000114f*Site.Right-.000354f*Site.Down;
            Send(Phase.Began,.01,position);
            Show(.01);
            Assert.AreEqual(Part().Key,driver.LastPose.Value.Key);
            if (middle) Show(.11);
            Send(Phase.Ended,.35,position);
            Show(.35);
            Assert.IsFalse(Part().AccessB);
            Assert.IsEmpty(loop.Session.Transitions);
            Assert.IsFalse(Steel);
        }

        [Test]
        public void ASeatedPlugDoesNotBlockTheNextDome()
        {
            var items=new[] {Dome(101,2,28,8,"left-cheek"),Dome(102,1,29.7f,8,"left-cheek")};
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,items,Limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            loop.Navigate(Site.Position,.008f,true);
            router.SelectTool(ToolKind.VidalNeedle);
            router.SetMode(GestureMode.Tool);
            StartEpisode("dense");
            var other=Part(102);
            Send(Phase.Began,.01,Probe());
            Show(.25);
            Assert.AreEqual(Part().Key,driver.LastPose.Value.Key);
            Assert.IsTrue(Steel);
            Frame("hold");
            Send(Phase.Ended,.35,Probe());
            Show(.84);
            Assert.IsTrue(Part().AccessB);
            Assert.AreEqual(other,Part(102));
            Frame("pair");
        }

        [Test]
        public void ReturningToTheConfirmedDomeKeepsTheClosedNeighbor()
        {
            Open(2,"neighbor-return");
            Send(Phase.Began,.01,Probe());
            Send(Phase.Ended,.35,Probe());
            Show(.84);
            var pair=Frame("pair",5);
            router.SelectTool(ToolKind.Loop);
            Assert.IsTrue(loop.SelectZone("nose"));
            Assert.IsTrue(loop.SelectZone("left-cheek"));
            Show(.9);
            var after=Frame("return",5);
            Assert.AreEqual(0,Delta(pair,after));
            Assert.AreEqual(0,Delta(pair,after,Mathf.RoundToInt(Vector3.Distance(Site.Position,loop.Site(102).Position)*W/.0076f)));
            Assert.IsFalse(Part(102).AccessB);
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
