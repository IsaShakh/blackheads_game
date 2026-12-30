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
    public sealed class StripViewTests : IPathProbe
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
            if (proof) Object.Destroy(proof.gameObject);
        }

        // Rest layout proof only. Each gesture below goes through the live router.
        public bool Replay(in RouteStep step,in PartState part,Snapshot current,out Drive drive,out Mount? mount)
        {
            drive = new Drive(part.Key,step.Tool,p:part.Kind == 10 ? 0 : 1,t:1,c:1,freeCorner:true,
                action:step.Tool == ToolCode.VidalNeedle ? ActionKind.Confirm : ActionKind.Load);
            mount = step.Tool == ToolCode.Strip
                ? new Mount(part.Key,8,default,System.Numerics.Quaternion.Identity,0,System.Numerics.Vector3.UnitX)
                : step.Tool == ToolCode.Spatula ? new Mount(part.Key,7,default,System.Numerics.Quaternion.Identity) : null;
            return part.Linked;
        }

        StripSheet Sheet => driver.Strip.Sheet;
        Vector3 center, along;
        Vector2 start;
        string Zone;
        string State => driver.Strip.LastRejection+" F="+Sheet?.Position(0)+"/"+Sheet?.Position(1)+
            " "+string.Join(" ",Now.Parts.Select(p => $"{p.Key.Id}/{p.Key.Part} {p.Owner} {p.Path}"));

        RaycastHit Hit(float x,float y)
        {
            var ray = new Ray(loop.transform.TransformPoint(new Vector3(x,y,-116)*.001f),loop.transform.forward);
            Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.3f));
            return hit;
        }

        Placement Site(int id,float x,float y,int kind=1,double hardness=.5,bool intact=false,float radius=0)
        {
            var hit = Hit(x,y);
            var p = loop.transform.InverseTransformPoint(hit.point);
            var anchor = new Anchor(hit.triangleIndex,hit.barycentricCoordinate);
            var u = Vector3.Cross(loop.transform.InverseTransformDirection(hit.normal),Vector3.up).normalized*.0004f;
            var v = Vector3.Cross(hit.normal,u);
            var area = new Footprint(anchor,new[]{new[]{p+u+v,p-u+v,p-u-v,p+u-v}},.0002f);
            var route = kind switch
            {
                2 => new Route(id,new RouteStep(ToolCode.VidalNeedle,0,3,proof,area),
                    new RouteStep(ToolCode.Loop,0,3,proof,area,area)),
                8 => new Route(id,new RouteStep(ToolCode.Strip,0,3,proof,area),
                    new RouteStep(ToolCode.Strip,1,3,proof,area)),
                10 => new Route(id,new RouteStep(ToolCode.Spatula,0,3,proof,area)),
                _ when Zone == "glabella" => new Route(id,new RouteStep(ToolCode.Loop,0,3,proof,area,area)),
                _ => new Route(id,new RouteStep(ToolCode.Strip,0,3,proof,area))
            };
            var shape = catalog.Shapes()[kind-1];
            if (kind == 1) shape = new Shape(shape.DepthMeters,hardness,false,shape.MouthDiameterMeters);
            if (intact)
                shape = Shape.Bundle(shape.LengthsM.ToArray(),catalog[8].visibleM,shape.SeamSlackM,
                    shape.Groups.Select(g => new StrandGroup(g.Share,g.DepthM,g.Threshold,.3,g.Indices.ToArray())).ToArray());
            return new Placement(id,Zone,anchor,id,radius>0 ? radius : (float)catalog[kind].radiusM,loop.Layout.Support.SupportHash,
                shape,route);
        }

        void Open(float x,float y,params Placement[] sites)
        {
            var limits = new ScrapeLimits(loop.Layout.Support.SupportHash,.0008,.001,.5);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,sites,limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Assert.IsTrue(loop.SelectZone(Zone));
            center = loop.transform.InverseTransformPoint(Hit(x,y).point);
            float focus = Zone == "chin" ? .0035f : Zone == "left-cheek" ? .0048f : 0;
            loop.Navigate(center+Vector3.right*focus,.046f,true);
            for (int i=0;i<60;i++) loop.Tick(1f/30);
            along = loop.transform.InverseTransformVector(loop.Camera.transform.right);
            router.SelectTool(ToolKind.Strip);
            router.SetMode(GestureMode.Tool);
        }

        void Show(double at)
        {
            driver.AdvanceTo(at);
            loop.Tick(1f/60);
        }

        void Touch(Phase phase,double at,Vector2 point)
        {
            router.Handle(1,phase,point,at);
            Show(at);
        }

        void Place()
        {
            Touch(Phase.Began,.01,Pixel(center));
            Touch(Phase.Ended,.1,Pixel(center+along*.001f));
            Show(1);
            Assert.NotNull(Sheet,State);
            Assert.AreEqual(1,Sheet.Ready);
        }

        Vector2 Delta(float mm) => Pixel(center+along*(mm*.001f))-Pixel(center);

        void Grab(double at)
        {
            start = Pixel(driver.LastPose.Value.Points[39]);
            Touch(Phase.Began,at,start);
            Assert.IsTrue(Sheet.Held,State);
        }

        MeshRenderer[] Sheets => loop.GetComponentsInChildren<MeshRenderer>()
            .Where(r => r.name == "Strip" && r.enabled && r.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0)>0)
            .ToArray();

        SkinParts.Body[] Visible => loop.Parts.Bodies.Where(b => b.Renderer.enabled &&
            b.Renderer.gameObject.activeInHierarchy && b.Mesh.vertexCount>0 && b.Mesh.GetIndexCount(0)>0).ToArray();

        void Partial()
        {
            Assert.AreEqual(1,Now.Score,State);
            Assert.AreEqual(1,Now.Mounts.Count);
            Assert.IsTrue(Now.Parts.Single(p => p.Owner == Owner.Strip).Key.Equals(Now.Mounts[0].Key));
            Assert.IsTrue(Now.Parts.Single(p => p.Linked).Path is >0 and <1,State);
            int tabCount = Sheets.Length;
            int backCount = Visible.Count(b => b.State.Owner == Owner.Strip && b.State.Key.Equals(Now.Mounts[0].Key));
            int stillAttached = Visible.Count(b => b.State.Linked);
            Assert.That((tabCount,backCount,stillAttached), Is.EqualTo((1,1,1)),State);
        }

        [Test]
        public void KeepUnpeeledRows()
        {
            Zone = "left-cheek";
            Open(32,8,Site(4,27.5f,9),Site(7,29.3f,7));
            Place();
            Grab(1.1);
            Touch(Phase.Moved,2.2,start+Delta(22.4f));
            Touch(Phase.Ended,2.21,start+Delta(22.4f));
            Assert.IsFalse(Sheet.Held || Sheet.Back);
            Partial();
            var front = (Sheet.Position(0),Sheet.Position(1));
            Inspect(2.3,-1);
            Assert.Less(Vector3.Distance(Tongue(),loop.Strip.Tab),.000001f);
            Assert.AreEqual(front,(Sheet.Position(0),Sheet.Position(1)));
            Partial();
        }

        Mesh Paper => Sheets.Single().GetComponent<MeshFilter>().sharedMesh;

        // Identify the centre of the tongue on both sides by material coordinates.
        // The T7 hit point is intentionally not used to start the second gesture.
        Vector3 Tongue()
        {
            var mesh = Paper;
            var uv = new System.Collections.Generic.List<Vector3>();
            mesh.GetUVs(0,uv);
            var vertices = mesh.vertices;
            var a = uv.Select((p,i) => (p,i)).Where(x => x.p.x == -1 && x.p.y == 0).ToArray();
            Assert.AreEqual(2,a.Length);
            var centerM = (vertices[a[0].i]+vertices[a[1].i])*.5f;
            Assert.Less(Vector3.Distance(centerM,loop.Strip.Tab),.000001f);
            return centerM;
        }

        void CheckSeated(ToolPose pose)
        {
            float min = 1, max = -1;
            var mesh = Paper;
            var uv = new System.Collections.Generic.List<Vector3>();
            mesh.GetUVs(0,uv);
            var vertices = mesh.vertices;
            int samples = 0;
            for (int i=0;i<vertices.Length;i++)
            {
                if (uv[i].z != 0 || uv[i].x < 1000*System.Math.Max(Sheet.Position(0),Sheet.Position(1))+.95)
                    continue;
                var origin = loop.transform.TransformPoint(vertices[i]+pose.Normal*.0005f);
                var ray = new Ray(origin,loop.transform.TransformDirection(-pose.Normal));
                Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.001f));
                float mm = hit.distance*1000-.5f;
                min = Mathf.Min(min,mm);
                max = Mathf.Max(max,mm);
                samples++;
            }
            TestContext.WriteLine($"Contact {samples} samples, normal clearance {min}..{max} mm");
            Assert.Greater(samples,500);
            Assert.GreaterOrEqual(min,-.002f);
            Assert.Less(max,.080f);
        }

        void Inspect(double at,float side)
        {
            var point = loop.Camera.pixelRect.center;
            router.SetMode(GestureMode.Camera);
            Touch(Phase.Began,at,point);
            var end = point+Vector2.right*(side*.18f*loop.Camera.pixelWidth);
            Touch(Phase.Moved,at+.08,end);
            Touch(Phase.Ended,at+.12,end);
            for (int i=0;i<48;i++) loop.Tick(1f/30);
            Show(at+.8);
        }

        void Chin()
        {
            Zone = "chin";
            Open(0,-57,Site(4,-4.5f,-56),Site(7,-2.95f,-58,hardness:1));
        }

        [TestCase(30,1)]
        [TestCase(60,1)]
        [TestCase(60,11)]
        public void FollowBothRowsThroughInspection(int fps,int stride)
        {
            Chin();
            int cues = 0;
            loop.Session.FeedbackRequested += f => { if (f.Cue == CueKind.Detachment) cues++; };
            loop.Session.SoundEnabled = fps == 60;
            loop.Session.HapticsEnabled = stride == 1;
            Place();
            Grab(1.1);
            for (int i=1;i<=fps*7/5;i++)
            {
                double at = 1.1+i/(double)fps;
                router.Handle(1,Phase.Moved,start+Delta(21.3f*i/fps),at);
                driver.AdvanceTo(at);
                if (i%stride==0 && i!=fps/2) loop.Tick(1f/fps);
            }
            Touch(Phase.Ended,2.52,start+Delta(29.82f));
            var pose = driver.LastPose.Value;
            var tab = Tongue();
            var front = (Sheet.Position(0),Sheet.Position(1));
            var mesh = Paper.vertices;
            var count = loop.Session.Transitions.Count;
            var view = loop.Camera.transform.rotation;
            var id = Sheet.Id;
            Partial();
            TestContext.WriteLine(State);
            Assert.Greater(front.Item1-front.Item2,.0005);
            Assert.IsFalse(Sheet.Held || Sheet.Back);
            CheckSeated(pose);
            Inspect(2.6,-1);
            Assert.Greater(Quaternion.Angle(view,loop.Camera.transform.rotation),10);
            Partial();
            Inspect(3.5,1);
            Assert.Less(Quaternion.Angle(view,loop.Camera.transform.rotation),.1f);
            Partial();
            Assert.AreEqual(front,(Sheet.Position(0),Sheet.Position(1)));
            Assert.AreEqual(count,loop.Session.Transitions.Count);
            CollectionAssert.AreEqual(mesh,Paper.vertices);
            CheckSeated(pose);
            var shifted = Pixel(Tongue());
            Assert.Greater(Vector2.Distance(shifted,start),Delta(4).magnitude);
            Assert.Less(Vector2.Distance(shifted,Pixel(pose.Points[39])),Delta(1.35f).magnitude);
            Assert.AreEqual(tab,Tongue());
            router.SetMode(GestureMode.Tool);
            Touch(Phase.Began,4.4,shifted);
            Assert.IsTrue(Sheet.Held,State);
            Touch(Phase.Moved,5.48,shifted+Delta(23));
            Assert.IsTrue(Sheet.Back,State);
            Assert.AreEqual(id,Sheet.Id);
            Assert.AreEqual((2,2),(Now.Score,Now.CollectedCount));
            Assert.AreEqual(2,Visible.Length);
            Assert.AreEqual(2,Now.Mounts.Count);
            Assert.AreEqual(2,loop.Session.Transitions.Count(t => t.Event == EventKind.Detached));
            Assert.AreEqual(2,cues);
            foreach (var m in Now.Mounts)
            {
                Assert.AreEqual(id,m.CarrierId);
                Assert.IsTrue(loop.Strip.TryMount(m,out var p,out var normal,out _));
                var tr = Visible.Single(b => b.State.Key.Equals(m.Key)).Renderer.transform;
                Assert.Less(Vector3.Distance(p,tr.localPosition),.000015f);
                Assert.Greater(Vector3.Dot(normal,pose.Normal),.85f);
            }
            Touch(Phase.Ended,5.5,shifted+Delta(23));
            Assert.IsNull(Sheet);
            Assert.IsEmpty(Sheets);
            Assert.IsEmpty(Visible);
        }

        [Test]
        public void LastCellCancellationNeedsAnotherPull()
        {
            Zone = "chin";
            Open(0,-57);
            Place();
            Grab(1.1);
            var p = start+Delta(26);
            router.Handle(1,Phase.Moved,p,2.3);
            router.Handle(1,Phase.Canceled,p,2.3);
            Show(2.4);
            Assert.IsFalse(Sheet.Back || Sheet.Held);
            for (int r=0;r<2;r++) Assert.AreEqual(.012,Sheet.Position(r),1e-8);
            var stop = Paper.vertices;
            Show(2.8);
            CollectionAssert.AreEqual(stop,Paper.vertices);
            var grab = Pixel(Tongue());
            Touch(Phase.Began,3,grab);
            Assert.IsTrue(Sheet.Held);
            Touch(Phase.Moved,3.1,grab+Delta(3));
            Assert.IsTrue(Sheet.Back);
            CollectionAssert.AreNotEqual(stop,Paper.vertices);
            Assert.Zero(Now.Score);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BundleHasTwoKeysAndOnlyOneScore(bool intact)
        {
            Zone = "chin";
            Open(0,-57,Site(4,-2,-57,8,intact:intact));
            // Controlled K7 comparison. Both patches meet the front together.
            if (intact) driver.Strip.Profile = (p,s) => new StripPatch(Vector3.zero,.00006f,loop.Site(p.Key.Id).Normal);
            Place();
            Grab(1.1);
            Touch(Phase.Moved,2.14,start+Delta(22.36f));
            if (!intact)
            {
                Assert.AreEqual((0,1),(Now.Score,Now.CollectedCount),State);
                Assert.AreEqual(1,Visible.Count(b => b.State.Linked));
                Assert.AreEqual(1,Visible.Count(b => b.State.Owner == Owner.Strip));
                Touch(Phase.Ended,2.16,start+Delta(22.36f));
                int id = Sheet.Id;
                Inspect(2.3,-1);
                Inspect(3.2,1);
                Assert.AreEqual(id,Sheet.Id);
                Assert.AreEqual((0,1),(Now.Score,Now.CollectedCount));
                router.SetMode(GestureMode.Tool);
                Grab(4.1);
                Touch(Phase.Moved,4.66,start+Delta(12));
            }
            Assert.AreEqual((1,2),(Now.Score,Now.CollectedCount),State);
            var pair = Visible.OrderBy(b => b.State.Key.Part).ToArray();
            Assert.AreEqual(2,pair.Length);
            Assert.AreNotEqual(pair[0].State.Key,pair[1].State.Key);
            Assert.IsTrue(pair.All(b => b.State.Owner == Owner.Strip));
            var left = pair[0].Renderer.transform;
            var right = pair[1].Renderer.transform;
            Assert.AreEqual(intact,Vector3.Distance(left.localPosition,right.localPosition)<.000001f);
            if (intact) Assert.Less(Quaternion.Angle(left.localRotation,right.localRotation),.05f);
        }

        [TestCase(10,1,true)]
        [TestCase(10,-1,false)]
        [TestCase(2,1,false)]
        public void OnlyTheOpeningCornerIsTransferred(int kind,int sign,bool transfer)
        {
            Zone = "chin";
            Open(0,-57,Site(4,-2,-57,kind));
            along *= sign;
            var surface = kind == 2 ? loop.Parts.Surface.vertices : null;
            double initial = Now.Parts.Single().Path;
            Place();
            Grab(1.1);
            Touch(Phase.Moved,2.32,start+Delta(26));
            var p = Now.Parts.Single();
            Assert.AreEqual(transfer ? Owner.Strip : Owner.Target,p.Owner,State);
            Assert.AreEqual(transfer ? 1 : 0,Now.Mounts.Count);
            if (!transfer) Assert.AreEqual(initial,p.Path);
            if (kind == 2)
            {
                Assert.IsEmpty(Visible);
                Assert.IsFalse(p.AccessB);
                CollectionAssert.AreEqual(surface,loop.Parts.Surface.vertices);
            }
            else Assert.AreEqual(p.Key,Visible.Single().State.Key);
            if (sign < 0)
            {
                Assert.IsTrue(Sheet.Back);
                Touch(Phase.Ended,2.34,start+Delta(26));
                along = -along;
                Touch(Phase.Began,2.5,Pixel(center));
                Touch(Phase.Ended,2.6,Pixel(center+along*.001f));
                Show(3.5);
                Grab(3.6);
                Touch(Phase.Moved,4.7,start+Delta(23.43f));
                Assert.AreEqual(Owner.Strip,Now.Parts.Single().Owner,State);
                Assert.AreEqual(1,Now.Score);
                Assert.AreEqual(1,Now.Mounts.Count);
            }
        }

        [Test]
        public void TwoSeatsShareARowButKeepTheirOwnTriangles()
        {
            Zone = "chin";
            Open(0,-57,Site(4,-4.5f,-56),Site(7,-1.2f,-56));
            Place();
            for (int step=0;step<6 && !Sheet.Back;step++)
            {
                double at = 1.1+step;
                Grab(at);
                Touch(Phase.Moved,at+.8,start+Delta(17));
                if (!Sheet.Back) Touch(Phase.Ended,at+.81,start+Delta(17));
            }
            Assert.IsTrue(Sheet.Back,State);
            Assert.AreEqual(2,Now.Mounts.Count,State);
            var seats = Now.Mounts;
            Assert.AreEqual(seats[0].Triangle/24,seats[1].Triangle/24);
            Assert.AreNotEqual(seats[0].Triangle,seats[1].Triangle);
            var uv = new System.Collections.Generic.List<Vector3>();
            Paper.GetUVs(0,uv);
            var vertices = Paper.vertices;
            Vector3 Node(int col,int row) => vertices[uv.IndexOf(new Vector3(col,row*2-2,0))];
            foreach (var m in seats)
            {
                var w = m.Weights;
                int col = m.Triangle/2%12, row = m.Triangle/24;
                var b = Node(col+1,row);
                var c = Node(col,row+1);
                var target = m.Triangle%2 == 0 ? Node(col,row)*w.X+b*w.Y+c*w.Z :
                    Node(col+1,row+1)*w.X+c*w.Y+b*w.Z;
                var actual = Visible.Single(o => o.State.Key.Equals(m.Key)).Renderer.transform.localPosition;
                Assert.Less(Vector3.Distance(actual,target),.000015f);
                // Both descriptions of the shared edge and B-C diagonal must agree.
                Vector3 Seat(int triangle,float a,float u,float v)
                {
                    var probe = new Mount(m.Key,m.CarrierId,m.LocalM,m.Rotation,triangle,
                        new System.Numerics.Vector3(a,u,v));
                    Assert.IsTrue(loop.Strip.TryMount(probe,out var p,out _,out _));
                    return p;
                }
                int t = m.Triangle/2*2;
                Assert.Less(Vector3.Distance(Seat(t,0,.2f,.8f),Seat(t+1,0,.8f,.2f)),1e-7f);
                Assert.Less(Vector3.Distance(Seat(t+1,.7f,0,.3f),Seat(t+2,.3f,0,.7f)),1e-7f);
            }
        }

        [Test]
        public void BackgroundNeverLeavesTheChin()
        {
            Zone = "chin";
            var hit = Hit(-2,-57);
            var anchor = new Anchor(hit.triangleIndex,hit.barycentricCoordinate);
            Open(0,-57,new Placement(9,Zone,anchor,4,(float)catalog[9].radiusM,loop.Layout.Support.SupportHash));
            Place();
            Grab(1.1);
            Touch(Phase.Moved,2.32,start+Delta(26));
            Assert.IsTrue(Sheet.Back,State);
            Assert.IsEmpty(Now.Parts);
            Assert.IsEmpty(Now.Mounts);
            Assert.Zero(Now.Score);
        }

        [TestCase(ToolKind.Strip)]
        [TestCase(ToolKind.Vacuum)]
        public void ForeheadCannotReachIntoGlabella(ToolKind tool)
        {
            Zone = "forehead";
            Open(0,58);
            router.SelectTool(tool);
            var mid = Pixel(center);
            var end = Pixel(loop.transform.InverseTransformPoint(Hit(0,51).point));
            Touch(Phase.Began,.01,mid);
            Touch(Phase.Moved,.2,end);
            Assert.IsFalse(driver.LastPose.Value.Valid);
            Touch(Phase.Ended,.25,end);
            Show(1);
            Assert.IsNull(Sheet);
            Assert.IsEmpty(Sheets);
            Assert.Zero(loop.VacuumLift(center,Vector3.back));
            Assert.Zero(Now.Score);
        }

        [TestCase(ToolKind.Loop)]
        [TestCase(ToolKind.Tissue)]
        [TestCase(ToolKind.Spatula)]
        [TestCase(ToolKind.Vacuum)]
        [TestCase(ToolKind.Tweezers)]
        [TestCase(ToolKind.VidalNeedle)]
        public void OtherToolsOnChin(ToolKind tool)
        {
            Zone = "chin";
            int kind = tool == ToolKind.VidalNeedle ? 2 : 1;
            Open(0,-57,Site(4,0,-57,kind));
            router.SelectTool(tool);
            Touch(Phase.Began,.01,Pixel(center));
            Touch(Phase.Moved,.11,Pixel(center+along*.0001f));
            var selected = driver.LastPose.Value;
            Assert.AreEqual(tool.ToString(),selected.Tool.ToString());
            Assert.AreEqual(tool != ToolKind.Tweezers,selected.Valid);
            TestContext.WriteLine($"CHIN {tool} {selected.Tool} valid={selected.Valid}, key={selected.Key?.Id}");
            Touch(Phase.Canceled,.12,Pixel(center));
            Assert.IsNull(Sheet);
            Assert.IsEmpty(Sheets);
            Assert.IsEmpty(Now.Mounts);
            Assert.Zero(Now.Score);
        }

        [Test]
        public void RaisedSideCanBeGrippedOnTheChin()
        {
            Zone = "chin";
            Open(0,-57,Site(4,0,-57));
            loop.Navigate(center,.0076f,true);
            for (int i=0;i<60;i++) loop.Tick(1f/30);
            var site = loop.Site(4);
            var rotation = Quaternion.AngleAxis(8,-site.Down)*Quaternion.AngleAxis(-35,site.Right);
            loop.Camera.transform.SetPositionAndRotation(loop.transform.TransformPoint(center+rotation*site.Normal*.116f),
                loop.transform.rotation*Quaternion.LookRotation(rotation*-site.Normal,rotation*-site.Down));
            router.SelectTool(ToolKind.Loop);
            Touch(Phase.Began,.01,Pixel(center));
            Touch(Phase.Ended,.69,Pixel(center));
            Assert.That(Now.Parts.Single().Path,Is.InRange(.42,.60),State);
            router.SelectTool(ToolKind.Tweezers);
            Touch(Phase.Began,.8,Pixel(center));
            Touch(Phase.Moved,1,Pixel(center));
            var end = Pixel(center+loop.transform.InverseTransformDirection(loop.Camera.transform.up)*.0015f);
            Touch(Phase.Moved,1.2,end);
            double at = 1.2;
            while (Now.Parts.Single().Linked && at < 1.6) Show(at += 1d/240);
            Assert.AreEqual(Owner.Jaws,Now.Parts.Single().Owner,driver.Tweezers.LastRejection+" "+State);
            Assert.AreEqual(1,Now.Score);
            Assert.IsEmpty(Sheets);
        }

        [Test]
        public void LastTargetDoesNotTurnTheSheetOver()
        {
            Zone = "chin";
            Open(0,-57,Site(4,-4.5f,-56));
            Place();
            Grab(1.1);
            Touch(Phase.Moved,2.24,start+Delta(24.28f));
            Touch(Phase.Ended,2.25,start+Delta(24.28f));
            Assert.AreEqual(1,Now.Score,State);
            Assert.Zero(Now.RemainingCount);
            var front = (Sheet.Position(0),Sheet.Position(1));
            Show(3.2);
            Assert.AreEqual(front,(Sheet.Position(0),Sheet.Position(1)));
            Assert.IsFalse(Sheet.Held || Sheet.Back);
            Assert.AreEqual(1,Visible.Length);
            Grab(3.3);
            Touch(Phase.Moved,4.4,start+Delta(23.43f));
            Assert.IsTrue(Sheet.Back,State);
            Assert.AreEqual(1,Now.Score);
            Assert.AreEqual(1,Now.Mounts.Count);
            Assert.AreEqual(1,loop.Session.Transitions.Count(t => t.Event == EventKind.Detached));
        }

        [TestCase(30)]
        [TestCase(60)]
        public void ChangingToVacuumKeepsTheThirdTargetStill(int fps)
        {
            Zone = "chin";
            // The vacuum receiver needs room for the entire released plug (T5).
            Open(0,-57,Site(4,-4.5f,-56),Site(7,-2.95f,-58,hardness:1,radius:.0013f),Site(9,4,-56));
            Place();
            Grab(1.1);
            for (int i=1;i<=fps*7/5;i++)
                Touch(Phase.Moved,1.1+i/(double)fps,start+Delta(21.3f*i/fps));
            Touch(Phase.Ended,2.52,start+Delta(29.82f));
            PartState Read(int id) => Now.Parts.Single(p => p.Key.Id == id);
            var held = Read(7);
            Assert.That(held.Path,Is.InRange(.87,.9),State);
            Assert.AreEqual(Owner.Strip,Read(4).Owner);
            Assert.Zero(Read(9).Path);
            router.SelectTool(ToolKind.Vacuum);
            Show(2.6);
            Assert.AreEqual(held.Path,Read(7).Path);
            Assert.IsEmpty(Sheets);
            Assert.AreEqual(1,Now.Score);
            var tip = Pixel(loop.transform.InverseTransformPoint(Hit(-3,-57).point));
            Touch(Phase.Began,2.7,tip);
            Assert.AreEqual(7,driver.LastPose.Value.Key?.Id);
            Assert.Greater(driver.Vacuum.Current.Applied,0);
            Show(5);
            Assert.AreEqual(Owner.Reservoir,Read(7).Owner,State);
            Assert.AreEqual(Owner.Strip,Read(4).Owner);
            Assert.Zero(Read(9).Path);
            Assert.AreEqual((2,2),(Now.Score,Now.CollectedCount));
            Assert.AreEqual(2,loop.Session.Transitions.Count(t => t.Event == EventKind.Detached));
        }

        [Test]
        public void RootClearsTheSubdividedFold()
        {
            Chin();
            Place();
            Grab(1.1);
            // The T7 chord goes inside the curved reverse when the first target clears.
            Touch(Phase.Moved,1.1+35/30d,start+Delta(35*.71f));
            var mount = Now.Mounts.Single();
            Assert.IsTrue(loop.Strip.TryMount(mount,out var point,out var normal,out _));
            var body = Visible.Single(o => o.State.Key.Equals(mount.Key));
            var tr = body.Renderer.transform;
            var shell = Sheets.Single().gameObject.AddComponent<MeshCollider>();
            try
            {
                shell.sharedMesh = Paper;
                Physics.SyncTransforms();
                var axis = loop.transform.TransformDirection(normal);
                var delta = tr.localPosition-point;
                Assert.Less(Vector3.ProjectOnPlane(delta,normal).magnitude,.000002f);
                float low = 1;
                foreach (var vertex in body.Mesh.vertices)
                {
                    var p = tr.TransformPoint(vertex);
                    var ray = new Ray(p+axis*.0006f,-axis);
                    if (shell.Raycast(ray,out var hit,.001f) && Vector3.Dot(hit.normal,axis)>.5f)
                        low = Mathf.Min(low,hit.distance-.0006f);
                }
                TestContext.WriteLine($"Lowest root vertex {1000*low:R} mm from the bent reverse");
                Assert.That(low,Is.InRange(-.000002f,.000012f));
            }
            finally { Object.DestroyImmediate(shell); }
        }

        [Test]
        public void ExactExitCancellationStaysInTheOpening()
        {
            Chin();
            Place();
            Grab(1.1);
            Touch(Phase.Moved,2.5,start+Delta(29.82f));
            var at = loop.Session.Transitions.First(t => t.Event == EventKind.Detached).At;
            Touch(Phase.Ended,2.52,start+Delta(29.82f));
            Chin();
            Place();
            Grab(1.1);
            var p = start+Delta((float)((at-1.1)*21.3));
            router.Handle(1,Phase.Moved,p,at);
            router.Handle(1,Phase.Canceled,p,at);
            Show(at+.1);
            var pending = Now.Parts.Single(o => o.Key.Id == 4);
            Assert.IsTrue(pending.LimitPending,at+" "+State);
            Assert.IsTrue(pending.Linked);
            Assert.IsEmpty(Now.Mounts);
            Assert.Zero(Now.Score);
            var body = Visible.Single(o => o.State.Key.Equals(pending.Key));
            var site = loop.Site(4);
            var tr = body.Renderer.transform;
            var offsets = body.Mesh.vertices.Select(v =>
                loop.transform.InverseTransformPoint(tr.TransformPoint(v))-site.Position).ToArray();
            float min = offsets.Min(v => Vector3.Dot(v,site.Normal));
            float near = offsets.Min(v => v.magnitude);
            TestContext.WriteLine($"Exact {at:R} nearest {near*1000:R}, min height {min*1000:R} mm, {State}");
            Assert.Less(min,.00003f);
            Assert.Less(near,.00008f);
            var mesh = body.Mesh.vertices;
            Show(at+.2);
            CollectionAssert.AreEqual(mesh,body.Mesh.vertices);
            router.SelectTool(ToolKind.Vacuum);
            Show(at+.3);
            Assert.IsEmpty(Sheets);
            Assert.Zero(Now.Score);
            Assert.AreEqual(site.Position,tr.localPosition);
        }

        [Test]
        public void NewSheetFindsThePreviouslyRaisedCorner()
        {
            Zone = "chin";
            Open(0,-57,Site(4,-2,-57,10));
            Place();
            Grab(1.1);
            Touch(Phase.Moved,1.9,start+Delta(17.04f));
            Touch(Phase.Canceled,1.91,start+Delta(17.04f));
            router.SelectTool(ToolKind.Vacuum);
            Show(2);
            var part = Now.Parts.Single();
            Assert.That(part.Path,Is.InRange(.75,.95),State);
            var site = loop.Site(4);
            var point = site.Position+loop.Parts.BladeProfile(part,site.Shape,along).CenterOffsetM;
            var old = site.Position+catalog.Sample(10,0,site.Rotation).CenterOffsetM;
            Assert.Greater(Vector3.Distance(old,point),.00004f);
            router.SelectTool(ToolKind.Strip);
            router.SetMode(GestureMode.Tool);
            Touch(Phase.Began,2.1,Pixel(center));
            Touch(Phase.Ended,2.2,Pixel(center+along*.001f));
            Show(3.1);
            Grab(3.2);
            Touch(Phase.Moved,3.55,start+Delta(7.455f));
            TestContext.WriteLine($"Raised corner {Vector3.Distance(point,old)*1000:R} mm, relief {loop.Parts.StripLift(point)*1000:R} mm, old {loop.Parts.StripLift(old)*1000:R} mm, {State}");
            Assert.Greater(loop.Parts.StripLift(point),.00016f,State);
            Assert.Greater(loop.Parts.StripLift(point),loop.Parts.StripLift(old));
            Touch(Phase.Moved,4,start+Delta(17.04f));
            Assert.AreEqual(Owner.Strip,Now.Parts.Single().Owner,State);
            Assert.AreEqual(1,Now.Score);
        }

        [Test]
        public void RestoreOnlyThisSheetAndRun()
        {
            Chin();
            Place();
            Grab(1.1);
            Touch(Phase.Moved,2.5,start+Delta(29.82f));
            Touch(Phase.Ended,2.52,start+Delta(29.82f));
            Partial();
            var sheet = Sheet;
            var mount = Now.Mounts.Single();
            loop.enabled = false;
            Assert.IsEmpty(Sheets);
            loop.enabled = true;
            Show(2.8);
            Assert.AreSame(sheet,Sheet);
            Partial();
            Assert.IsTrue(loop.SelectZone("forehead"));
            Show(3);
            Assert.IsEmpty(Sheets);
            Assert.AreEqual(0,Visible.Count(b => !b.State.Linked));
            Assert.IsTrue(loop.SelectZone("chin"));
            loop.Navigate(center,.046f,true);
            Show(3.5);
            Partial();
            router.SelectTool(ToolKind.Vacuum);
            Show(3.6);
            Assert.IsEmpty(Sheets);
            Assert.AreEqual(1,Visible.Length);
            router.SelectTool(ToolKind.Strip);
            router.SetMode(GestureMode.Tool);
            Touch(Phase.Began,4,Pixel(center));
            Touch(Phase.Ended,4.2,Pixel(center+along*.001f));
            Assert.AreNotEqual(sheet.Id,Sheet.Id);
            Assert.IsFalse(loop.Strip.TryMount(mount,out _,out _,out _));
            Assert.AreEqual(1,Visible.Length);
            Chin();
            Assert.AreNotEqual(mount.Key.Run,Now.Run);
            Assert.IsEmpty(Sheets);
            Assert.AreEqual(2,Visible.Length);
            Assert.Zero(Now.Score);
        }

        [TestCase(ToolKind.Strip,Phase.Canceled)]
        [TestCase(ToolKind.Strip,Phase.Ended)]
        [TestCase(ToolKind.Vacuum,Phase.Canceled)]
        [TestCase(ToolKind.Vacuum,Phase.Ended)]
        public void GlabellaRejectsWideTools(ToolKind tool,Phase end)
        {
            Zone = "glabella";
            Open(0,43,Site(4,0,43));
            router.SelectTool(tool);
            Touch(Phase.Began,.01,Pixel(center));
            Assert.IsFalse(driver.LastPose.Value.Valid);
            Touch(end,.1,Pixel(center));
            Show(.8);
            Assert.IsEmpty(Sheets);
            Assert.IsNull(Sheet);
            Assert.Zero(loop.VacuumLift(center,loop.Site(4).Normal));
            Assert.AreEqual(Owner.Target,Now.Parts.Single().Owner);
            Assert.Zero(Now.Parts.Single().Path);
            Assert.Zero(Now.Score);
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void EarlierToolsOnJaw(int side)
        {
            Zone = "jaw";
            foreach (var tool in new[]{ ToolKind.Loop,ToolKind.Tissue,ToolKind.Spatula,
                ToolKind.Vacuum,ToolKind.VidalNeedle,ToolKind.Tweezers })
            {
                int x = side*32;
                // Test the footprint on clean skin for sweeping tools. Merely
                // crossing the loose tip with a blade can already collect it.
                if (tool is ToolKind.Spatula or ToolKind.Tissue) Open(x,-38);
                else Open(x,-38,Site(4,x,-38,tool==ToolKind.VidalNeedle ? 2 : 1));
                router.SelectTool(tool);
                Touch(Phase.Began,.01,Pixel(center));
                Touch(Phase.Moved,.03,Pixel(center+along*.0001f));
                var pose = driver.LastPose.Value;
                Assert.AreEqual(tool.ToString(),pose.Tool.ToString());
                // A flush plug has no exposed side for the tweezers.
                Assert.AreEqual(tool!=ToolKind.Tweezers,pose.Valid,tool.ToString());
                Touch(Phase.Canceled,.04,Pixel(center));
                Assert.Zero(Now.Score,tool.ToString());
                Assert.IsEmpty(Now.Mounts);
            }
        }

        [TestCase("jaw",32,-39,true)]
        [TestCase("jaw",-32,-39,true)]
        [TestCase("jaw",32,-38,false)]
        [TestCase("jaw",-32,-38,false)]
        [TestCase("chin",0,-60,false)]
        [TestCase("chin",0,-53,false)]
        [TestCase("nose",0,17,false)]
        [TestCase("nose",0,1,false)]
        [TestCase("forehead",0,69,true)]
        public void AWholeSheetNeedsBothEdges(string zone,int x,int y,bool accepted)
        {
            Zone = zone;
            Open(x,y);
            Touch(Phase.Began,.01,Pixel(center));
            Touch(Phase.Ended,.1,Pixel(center+along*.001f));
            Assert.AreEqual(accepted,Sheet!=null,State);
            Assert.AreEqual(accepted ? 1 : 0,Sheets.Length);
            Assert.Zero(Now.Score);
        }
    }
}
#endif
