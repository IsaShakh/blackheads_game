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
    public sealed class TweezersViewTests : IPathProbe
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;
        GestureRouter router;
        ToolDriver driver;
        CharacterProfile profile;
        SkinCatalog catalog;
        Camera proof;
        Snapshot Now => driver.Current;
        PartState Part => Now.Parts.Single(p => p.Key.Id == 4 && p.Key.Part == 0);
        SkinSite Site => loop.Site(4);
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
            proof.transform.SetPositionAndRotation(new Vector3(0,.033f,-.116f),Quaternion.identity);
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
            drive = part.Kind == 7
                ? new Drive(part.Key,step.Tool,t:1,c:1,distanceM:.002,intervalSeconds:.6,distanceAfterBM:.004)
                : new Drive(part.Key,step.Tool,p:part.Kind == 10 ? 0 : 1,t:1,c:1,freeCorner:true,
                    action:step.Tool == ToolCode.VidalNeedle ? ActionKind.Confirm : ActionKind.Load);
            mount = step.Tool == ToolCode.Strip
                ? new Mount(part.Key,8,default,System.Numerics.Quaternion.Identity,0,System.Numerics.Vector3.UnitX)
                : step.Tool == ToolCode.Spatula ? new Mount(part.Key,7,default,System.Numerics.Quaternion.Identity) : null;
            return part.Linked;
        }

        Placement Place(int id,NoseLayout.Target target,string zone,int kind)
        {
            var a = new Anchor(target.Triangle,target.Weights);
            var u = Vector3.Cross(target.Normal,Vector3.up).normalized*.0004f;
            var v = Vector3.Cross(target.Normal,u);
            var p = target.Position;
            var area = new Footprint(a,new[]{new[]{p+u+v,p+u-v,p-u-v,p-u+v}},.0002f);
            Vector3[] Box(Vector3 c) => new[]{c+u+v,c+u-v,c-u-v,c-u+v};
            var opposed = new Footprint(a,new[]{Box(p+u*1.6f),Box(p-u*1.6f)},.0002f);
            var route = kind switch
            {
                2 or 3 => new Route(id,new RouteStep(ToolCode.VidalNeedle,0,3,proof,area),
                    new RouteStep(kind == 3 ? ToolCode.Fingers : ToolCode.Loop,0,3,proof,kind == 3 ? opposed : area,area)),
                6 => new Route(id,new RouteStep(ToolCode.Fingers,0,3,proof,opposed,area)),
                7 => new Route(id,new RouteStep(ToolCode.Tweezers,0,3,proof,opposed,area)),
                8 => new Route(id,new RouteStep(ToolCode.Strip,0,3,proof,area),
                    new RouteStep(ToolCode.Strip,1,3,proof,area)),
                10 => new Route(id,new RouteStep(ToolCode.Spatula,0,3,proof,area)),
                _ => new Route(id,new RouteStep(ToolCode.Loop,0,3,proof,area,area))
            };
            return new Placement(id,zone,a,id,(float)catalog[kind].radiusM,loop.Layout.Support.SupportHash,
                catalog.Shapes()[kind-1],route);
        }

        void Open(string zone,int landmark,int kind=1,bool pair=false,float width=.0086f)
        {
            var points = loop.Character.Zones.Single(z => z.Id == zone).ControlPoints;
            var target = points.Single(p => p.Id == landmark);
            var first = Place(4,target,zone,kind);
            var sites = pair ? new[]{first,Place(7,points.Single(p => p.Id == 26),zone,kind)} : new[]{first};
            var limits = new ScrapeLimits(loop.Layout.Support.SupportHash,.0008,.001,.5);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,sites,limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Assert.IsTrue(loop.SelectZone(zone));
            loop.Navigate(Site.Position,width,true);
            for (int i=0;i<60;i++) loop.Tick(1f/30);
            Select(ToolKind.Loop);
        }

        void Select(ToolKind tool)
        {
            router.SelectTool(tool);
            router.SetMode(GestureMode.Tool);
        }

        void Show(double at)
        {
            driver.AdvanceTo(at);
            loop.Tick(1f/60);
        }

        void Touch(Phase phase,double at,Vector3 position)
        {
            router.Handle(1,phase,Pixel(position),at);
            Show(at);
        }

        MeshRenderer[] Branches => loop.GetComponentsInChildren<MeshRenderer>()
            .Where(r => r.enabled && (r.name == "Tweezer Left" || r.name == "Tweezer Right"))
            .OrderBy(r => r.name).ToArray();

        SkinParts.Body Visible(PartKey key)
        {
            var body = loop.Parts.Bodies.Single(b => b.State.Key.Equals(key));
            Assert.IsTrue(body.Renderer.enabled && body.Renderer.gameObject.activeInHierarchy);
            Assert.Greater(body.Mesh.GetIndexCount(0),0);
            Assert.AreEqual(1,loop.GetComponentsInChildren<MeshFilter>()
                .Count(m => m.sharedMesh == body.Mesh && m.GetComponent<Renderer>().enabled));
            return body;
        }

        Vector3 Tip(MeshRenderer branch)
        {
            var mesh = branch.GetComponent<MeshFilter>().sharedMesh;
            Assert.Greater(mesh.GetIndexCount(0),48);
            // Row 3, centre of the inner pad. Read the actual transformed metal.
            return loop.transform.InverseTransformPoint(branch.transform.TransformPoint(mesh.vertices[48]));
        }

        void Expose(Vector3 target,double start=0)
        {
            Touch(Phase.Began,start,target);
            Touch(Phase.Ended,start+.68,target);
        }

        Vector3 Up => loop.transform.InverseTransformDirection(loop.Camera.transform.up);
        Vector3 Right => loop.transform.InverseTransformDirection(loop.Camera.transform.right);
        string Reason => $"{Part.Owner} {Part.Path:R} {driver.Tweezers.LastRejection}";

        // Keep both outer edges visible above the cap at the working scale.
        void Aim()
        {
            var rotation = Quaternion.AngleAxis(8,-Site.Down)*Quaternion.AngleAxis(-35,Site.Right);
            var up = rotation*(-Site.Down);
            var normal = rotation*Site.Normal;
            loop.Camera.transform.SetPositionAndRotation(loop.transform.TransformPoint(Site.Position+normal*.116f),
                loop.transform.rotation*Quaternion.LookRotation(-normal,up));
        }

        [Test]
        public void LostGripWithinOneRenderTickStillOpensFromTheLastSample()
        {
            Open("glabella",32,width:.0076f);
            Aim();
            Expose(Site.Position);
            Select(ToolKind.Tweezers);
            ToolPose last = default;
            void Remember(ToolPose pose)
            {
                if (pose.Valid && pose.Tool == ToolCode.Tweezers) last = pose;
            }
            driver.Posed += Remember;
            try
            {
                void Advance(Phase phase,double at,Vector3 position)
                {
                    router.Handle(1,phase,Pixel(position),at);
                    driver.AdvanceTo(at);
                }
                Advance(Phase.Began,.8,Site.Position);
                Advance(Phase.Moved,1,Site.Position);
                var hold = Site.Position+Up*.00032f;
                Advance(Phase.Moved,1.06,hold);
                Advance(Phase.Moved,1.07,hold+Right*.00055f);
                Show(1.071);
                Assert.IsTrue(last.Valid);
                Assert.AreEqual("slip",driver.Tweezers.LastRejection);
                Assert.IsTrue(Part.Linked);
                var tips = Branches;
                Assert.AreEqual(2,tips.Length);
                Assert.Less(Vector3.Distance(Tip(tips[0]),last.Points[0]),.000008f);
                Assert.Less(Vector3.Distance(Tip(tips[1]),last.Points[1]),.000008f);
                Show(1.4);
                Assert.IsEmpty(Branches);
            }
            finally { driver.Posed -= Remember; }
        }

        [Test]
        public void ReleaseAtDetachmentClearsTheRim()
        {
            Open("glabella",32,width:.0076f);
            Aim();
            Expose(Site.Position);
            Select(ToolKind.Tweezers);
            Touch(Phase.Began,.8,Site.Position);
            Touch(Phase.Moved,1,Site.Position);
            var end = Site.Position+Up*.0015f;
            Touch(Phase.Moved,1.2,end);
            double at = 1.2;
            while (Part.Linked && at < 1.6) Show(at += 1d/240);
            Assert.AreEqual(Owner.Jaws,Part.Owner,Reason);
            var body = Visible(Part.Key);
            var from = body.Renderer.transform.localPosition;
            Touch(Phase.Ended,at += .00001,end);
            var seat = loop.Session.ScheduledLandings.Single();
            Assert.AreEqual(at+14d/60,seat.At,1e-8);
            Assert.Less(Vector3.Distance(from,body.Renderer.transform.localPosition),.000002f);
            // The higher release arc must clear the whole neck, not just
            // the two inside faces. Check a separating axis on the real meshes.
            Show(at+4d/60);
            var steel = Branches;
            Assert.AreEqual(2,steel.Length);
            var axis = Vector3.Cross(Site.Normal,Site.Right);
            float Height(Transform tr,Vector3 v) =>
                Vector3.Dot(loop.transform.InverseTransformPoint(tr.TransformPoint(v)),axis);
            float near = body.Mesh.vertices.Min(v => Height(body.Renderer.transform,v));
            foreach (var arm in steel)
                Assert.Less(arm.GetComponent<MeshFilter>().sharedMesh.vertices.Max(v => Height(arm.transform,v)),near);
            foreach (int i in new[]{6,7,8,9})
            {
                Show(at+i/60d);
                Assert.AreEqual(Owner.InFlight,Part.Owner);
                var t = body.Renderer.transform;
                float min = body.Mesh.vertices.Min(v => Vector3.Dot(
                    loop.transform.InverseTransformPoint(t.TransformPoint(v))-Site.Position,Site.Normal));
                Assert.Greater(min,0,$"rim at {i}/60");
            }
            Show(seat.At);
            Assert.AreEqual(Owner.Landed,Part.Owner);
            Assert.AreEqual(1,Now.Score);
            Assert.Zero(Now.CollectedCount);
        }

        // Intersect the actual material triangles with the line joining the two
        // inside faces. Neither K3 ownership nor a projected overlap proves contact.
        bool Between(SkinParts.Body body,MeshRenderer[] steel)
        {
            if (steel.Length != 2 || !body.Renderer.enabled) return false;
            var frame = body.Renderer.transform;
            Vector3 Local(MeshRenderer r) => frame.InverseTransformPoint(loop.transform.TransformPoint(Tip(r)));
            var left = Local(steel[0]);
            var right = Local(steel[1]);
            var points = new System.Collections.Generic.List<Vector3>();
            var faces = new System.Collections.Generic.List<int>();
            body.Mesh.GetVertices(points);
            body.Mesh.GetTriangles(faces,0);
            if (!JawSlice.Cut(points,faces,(left+right)*.5f,false,out var a,out var b)) return false;
            return Vector3.Distance(a,left) < 2e-6f && Vector3.Distance(b,right) < 2e-6f;
        }

        [Test]
        public void ThinObstacleBetweenSamplesRejectsTheWholeStroke()
        {
            var half = new Vector3(.00005f,.000042f,.000035f);
            var first = Vector3.left*.0002f;
            var last = -first;
            bool Blocked(Vector3 from,Vector3 to,Vector3 sight,float z)
            {
                var sweep = new JawSweep(from,to,Vector3.right,Vector3.up,Vector3.forward,half,sight);
                return sweep.Hits(new Vector3(-1e-6f,0,z),new Vector3(1e-6f,0,z),new Vector3(0,1e-6f,z));
            }
            Assert.IsFalse(Blocked(first,first,default,0));
            Assert.IsFalse(Blocked(last,last,default,0));
            Assert.IsTrue(Blocked(first,last,default,0));
            Assert.IsFalse(Blocked(first,last,default,.0003f));
            Assert.IsTrue(Blocked(first,last,Vector3.forward,.0003f));
            Assert.IsFalse(Blocked(first,last,Vector3.forward,-.0003f));
        }

        [Test]
        public void NarrowGripMayCrossTheMidlineBetweenTwoSamples()
        {
            const float unit = .000001f;
            var half = new Vector3(50,42,35)*unit;
            var tip = new Vector3(11,-8,0)*unit;
            var (first,other) = JawSweep.Starts(Vector3.left*(14*unit),Vector3.right*(14*unit),
                tip,Vector3.right,half.x);
            var p = new Vector3(-47,-43,0)*unit;
            bool Blocked(Vector3 start)
            {
                var sweep = new JawSweep(start,tip,Vector3.right,Vector3.up,Vector3.forward,half,Vector3.forward);
                return sweep.Hits(p,p+Vector3.up*(.1f*unit),p+Vector3.right*(.1f*unit));
            }
            Assert.IsFalse(Blocked(first));
            Assert.IsTrue(other.HasValue && Blocked(other.Value));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void OpposedTipsOneBody(bool validGrip)
        {
            Open("forehead",25,pair:true,width:.018f);
            if (validGrip) Aim();
            var neighbour = loop.Site(7);
            Expose(Site.Position);
            Expose(neighbour.Position,.8);
            var other = Now.Parts.Single(p => p.Key.Id == 7);
            Assert.That(Part.Path,Is.InRange(.42,.60));
            Assert.AreEqual(Part.Path,other.Path,.015);
            var key = Part.Key;
            if (!validGrip)
            {
                // The actual cap hides only the far pad. Both pad centres and
                // the working ray must remain inside this perspective view.
                var cam = loop.Camera;
                var normal = Quaternion.AngleAxis(-24,-Site.Down)*Site.Normal;
                cam.transform.SetPositionAndRotation(loop.transform.TransformPoint(Site.Position+normal*.116f),
                    loop.transform.rotation*Quaternion.LookRotation(-normal,-Site.Down));
                var cut = driver.Tweezers.Profile(Part,loop.Session.ShapeFor(4));
                var edge = (cut.Right-cut.Left).normalized*.000060f;
                var left = Site.Position+Site.Rotation*(cut.Left-edge);
                var right = Site.Position+Site.Rotation*(cut.Right+edge);
                Assert.IsTrue(cam.pixelRect.Contains(Pixel(left)) && cam.pixelRect.Contains(Pixel(right)));
                Assert.IsTrue(cam.pixelRect.Contains(Pixel(Site.Position)));
                Assert.IsTrue(loop.Rest.Raycast(cam.ScreenPointToRay(Pixel(Site.Position)),out var hit,.2f));
                Assert.Less(Vector3.Distance(hit.point,loop.transform.TransformPoint(Site.Position)),1e-6f);
                Assert.IsFalse(driver.Tweezers.PadClear(key,left));
                Assert.IsTrue(driver.Tweezers.PadClear(key,right));
            }
            Select(ToolKind.Tweezers);
            var before = Visible(key).Mesh.vertices;
            Touch(Phase.Began,1.6,Site.Position);
            CollectionAssert.AreEqual(before,Visible(key).Mesh.vertices);
            var open = Branches;
            if (validGrip)
            {
                Assert.AreEqual(2,open.Length,Reason);
                float gap = Vector3.Distance(Tip(open[0]),Tip(open[1]));
                Touch(Phase.Moved,1.8,Site.Position);
                var pose = driver.LastPose.Value;
                Assert.IsTrue(pose.Valid,Reason);
                Assert.AreEqual(key,pose.Key);
                Assert.AreEqual(1,pose.Factors[0]);
                var steel = Branches;
                Assert.AreEqual(2,steel.Length);
                Assert.Greater(gap,pose.Factors[3]+.0001f);
                Assert.Greater(Vector2.Distance(Pixel(Tip(steel[0])),Pixel(Tip(steel[1]))),1);
                for (int i=0;i<2;++i)
                {
                    Assert.Less(Vector3.Distance(Tip(steel[i]),pose.Points[i]),1e-7f);
                    var shade = loop.Skin.GetVector(i == 0 ? "_JawLeft" : "_JawRight");
                    Assert.AreEqual(1,shade.w);
                    Assert.Less(Vector3.Distance(shade,Tip(steel[i])),1e-7f);
                }
                Assert.Zero(loop.Pressure);
            }
            Touch(Phase.Moved,2,Site.Position+Up*.0015f);
            Show(2.5);
            var loaded = Visible(key);
            var tips = Branches;
            int heldViews = loop.Parts.Bodies.Count(b => b.State.Key.Equals(key) && Between(b,tips));
            Assert.That(heldViews,Is.EqualTo(validGrip ? 1 : 0),Reason);
            Assert.AreEqual(validGrip ? Owner.Jaws : Owner.Target,Part.Owner);
            Assert.AreEqual(Part.Owner,loaded.State.Owner);
            Assert.AreEqual(other.Path,Visible(other.Key).State.Path);
            if (!validGrip) Assert.IsEmpty(tips);
        }

        [Test]
        public void VisibleCentreDoesNotExcuseAnOccludedTip()
        {
            Open("glabella",32);
            var cam = loop.Camera;
            var up = -Site.Down;
            var normal = Quaternion.AngleAxis(-24,up)*Site.Normal;
            cam.transform.SetPositionAndRotation(loop.transform.TransformPoint(Site.Position+normal*.116f),
                loop.transform.rotation*Quaternion.LookRotation(-normal,up));
            Expose(Site.Position);
            var key = Part.Key;
            Select(ToolKind.Tweezers);
            var cut = driver.Tweezers.Profile(Part,loop.Session.ShapeFor(4));
            var delta = (cut.Right-cut.Left).normalized*.000060f;
            var left = Site.Position+Site.Rotation*(cut.Left-delta);
            var right = Site.Position+Site.Rotation*(cut.Right+delta);
            Assert.IsTrue(cam.pixelRect.Contains(Pixel(left)) && cam.pixelRect.Contains(Pixel(right)));
            var clear = driver.Tweezers.PadClear;
            Assert.IsTrue(clear(key,right));
            Assert.IsFalse(clear(key,left));
            Assert.IsTrue(clear(key,right));
            Touch(Phase.Began,.8,Site.Position);
            Touch(Phase.Moved,1,Site.Position);
            Assert.IsFalse(driver.LastPose.Value.Valid);
            Assert.IsEmpty(Branches);
            Assert.IsTrue(Visible(key).State.Linked);
            Assert.Zero(Now.Score);
        }

        [TestCase("forehead",25)]
        [TestCase("nose",2)]
        [TestCase("left-cheek",22)]
        [TestCase("right-cheek",24)]
        [TestCase("glabella",32)]
        [TestCase("glabella",33)]
        [TestCase("glabella",34)]
        public void OneRegisteredFlight(string zone,int landmark)
        {
            Open(zone,landmark,width:.010f);
            Aim();
            if (zone == "nose" || landmark == 33)
            {
                var cam = loop.Camera.transform;
                cam.rotation = Quaternion.AngleAxis(18,-cam.forward)*cam.rotation;
            }
            // Disconnect drains to the real editor clock. Keep all simulated
            // timestamps ahead of it even when a checks-enabled editor is slow.
            const double start = 20;
            Expose(Site.Position,start);
            Assert.That(Part.Path,Is.InRange(.42,.60),Reason);
            var key = Part.Key;
            Select(ToolKind.Tweezers);
            Touch(Phase.Began,start+.8,Site.Position);
            Touch(Phase.Moved,start+1,Site.Position);
            var end = Site.Position+Up*.0015f;
            Touch(Phase.Moved,start+1.2,end);
            Show(start+1.6);
            Assert.AreEqual(Owner.Jaws,Part.Owner,Reason);
            Assert.AreEqual(2,Branches.Length);
            Assert.IsEmpty(loop.Session.ScheduledLandings);
            var body = Visible(key);
            var carried = body.Renderer.transform.localPosition;
            var moved = end+(zone == "nose" || landmark == 34 ? Up : zone == "glabella" ? -Right : Right)*.00018f;
            Touch(Phase.Moved,start+1.7,moved);
            Assert.AreEqual(Owner.Jaws,Part.Owner,Reason);
            var release = body.Renderer.transform.localPosition;
            Assert.Greater(Vector3.Distance(carried,release),.0001f,Reason);
            Touch(Phase.Ended,start+1.8,moved);
            Assert.AreEqual(Owner.InFlight,Part.Owner);
            Assert.Less(Vector3.Distance(release,body.Renderer.transform.localPosition),1e-6f,
                $"{Reason} {driver.Tweezers.ReleasePose?.At} {loop.Session.Timeline.ActiveSeconds} {loop.Session.ScheduledLandings.Single().At}");
            var seat = loop.Session.ScheduledLandings.Single();
            Assert.AreEqual(key,seat.Key);
            Assert.AreEqual(start+1.8+14d/60,seat.At,1e-8);
            var point = new Vector3(seat.PointM.X,seat.PointM.Y,seat.PointM.Z);
            Assert.Less(Vector3.Distance(point,driver.Tweezers.ReleasePose.Value.Points[3]),1e-7f);
            var previous = driver.Tweezers;
            loop.enabled = false;
            loop.enabled = true;
            Assert.AreNotSame(previous,driver.Tweezers);
            Assert.IsFalse(previous.PadClear(key,Site.Position));
            Assert.AreEqual(1,loop.Session.ScheduledLandings.Count());
            Select(ToolKind.Tissue);
            Touch(Phase.Began,start+1.9,point);
            Touch(Phase.Ended,start+1.92,point);
            Assert.Zero(Now.CollectedCount);
            Show(seat.At-.00001);
            var last = Visible(key).Renderer.transform.localPosition;
            Show(seat.At);
            Assert.AreEqual(Owner.Landed,Part.Owner);
            Assert.AreEqual(key,Now.Landings.Single().Key);
            Assert.Less(Vector3.Distance(last,Visible(key).Renderer.transform.localPosition),.00001f);
            Assert.IsEmpty(loop.Session.ScheduledLandings);
            foreach (double dt in new[]{.1,.4})
            {
                Touch(Phase.Began,seat.At+dt,point);
                Touch(Phase.Ended,seat.At+dt+.01,point);
            }
            Assert.AreEqual((1,1,Owner.Tissue),(Now.Score,Now.CollectedCount,Part.Owner));
            Assert.AreEqual(1,loop.Session.Transitions.Count(t => t.Event == EventKind.Landed));
            loop.RestartSession();
            Assert.IsFalse(driver.Register(seat));
            Assert.AreNotEqual(Now.Run,key.Run);
            Assert.IsNotNull(driver.Tweezers.Profile);
            Assert.IsNotNull(driver.Tweezers.PadClear);
            Assert.IsNotNull(driver.Tweezers.SeatClear);
            Assert.IsEmpty(Branches);
        }

        [Test]
        public void SlipKeepsTheSideForANewGrip()
        {
            Open("forehead",25);
            Aim();
            Expose(Site.Position);
            var key = Part.Key;
            Select(ToolKind.Tweezers);
            Touch(Phase.Began,.8,Site.Position);
            Touch(Phase.Moved,1,Site.Position);
            Touch(Phase.Moved,1.06,Site.Position+Up*.00032f);
            var grip = driver.LastPose.Value;
            Assert.Greater(grip.Factors[1],0);
            Touch(Phase.Moved,1.07,Site.Position+Up*.00032f+Right*.00055f);
            Assert.IsFalse(driver.LastPose.Value.Valid);
            Assert.IsTrue(Visible(key).State.Linked);
            Assert.Zero(Now.Score);
            double retained = Part.Path;
            var raised = loop.Parts.Surface.vertices;
            Touch(Phase.Ended,1.25,Site.Position);
            var relaxed = loop.Parts.Surface.vertices;
            Show(1.39);
            var rest = loop.Parts.Surface.vertices;
            float Delta(Vector3[] from) => from.Select((v,i) => Vector3.Dot(v-rest[i],Site.Normal)).Max();
            Assert.Greater(Delta(raised),1e-6f);
            Assert.Less(Delta(relaxed),Delta(raised)*.1f);
            Assert.IsEmpty(Branches);
            Assert.Zero(loop.Skin.GetVector("_JawRight").w);
            Touch(Phase.Began,1.4,Site.Position);
            Touch(Phase.Moved,1.6,Site.Position);
            Assert.AreEqual(key,driver.LastPose.Value.Key,Reason);
            Assert.AreEqual(0,driver.LastPose.Value.Factors[1]);
            Assert.AreEqual(retained,Part.Path,1e-6);
            Assert.AreEqual(2,Branches.Length);
        }

        [Test]
        public void GlabellaSupportsTheShownBladeAcrossItsWholeWidth()
        {
            Open("glabella",32,10,width:.012f);
            Select(ToolKind.Spatula);
            Touch(Phase.Began,.01,Site.Position-Right*.0012f);
            Touch(Phase.Moved,.1,Site.Position-Right*.00025f);
            Touch(Phase.Moved,.18,Site.Position+Right*.0012f);
            var pose = driver.LastPose.Value;
            Assert.IsTrue(pose.Valid && pose.Blade.HasValue);
            Assert.IsTrue(loop.Blade != null && loop.Blade.Visible);
            Touch(Phase.Ended,.24,Site.Position+Right*.0013f);
            Assert.IsEmpty(Branches);
        }

        [Test]
        public void NarrowZoneHasWorkingSupport()
        {
            Open("glabella",32);
            Select(ToolKind.Vacuum);
            Touch(Phase.Began,0,Site.Position);
            Show(.8);
            Assert.IsFalse(driver.LastPose.Value.Valid);
            Assert.Zero(loop.VacuumLift(Site.Position,Site.Normal));
            Touch(Phase.Canceled,.9,Site.Position);
            Assert.Zero(Part.Path);
            Assert.AreEqual(Owner.Target,Part.Owner);
            Assert.Zero(Now.Score);
            Assert.Zero(Now.CollectedCount);

            Assert.IsTrue(loop.SelectZone("forehead"));
            Show(1.25);
            Assert.IsTrue(loop.SelectZone("glabella"));
            Show(1.6);
            loop.Navigate(Site.Position,.01f,true);
            for (int i=0;i<60;i++) loop.Tick(1f/30);
            Select(ToolKind.Vacuum);
            Touch(Phase.Began,1.7,Site.Position);
            Show(2.3);
            Assert.IsFalse(driver.LastPose.Value.Valid);
            Assert.Zero(loop.VacuumLift(Site.Position,Site.Normal));
            Touch(Phase.Canceled,2.4,Site.Position);
            Assert.AreEqual(Owner.Target,Part.Owner);
            Assert.Zero(Part.Path);
            Assert.Zero(Now.Score);
        }

        // These are K5 fixtures. Needle/finger states are prepared separately
        // from the player path above, the tweezers still go through GestureRouter.
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(6)]
        public void RetainedMaterialUsesItsOwnSection(int kind)
        {
            Open("forehead",25,kind,width:.016f);
            var key = Part.Key;
            if (kind == 6) Aim();
            var tool = kind == 2 ? ToolCode.Loop : ToolCode.Fingers;
            if (kind != 6)
                loop.Session.Timeline.Push(.01,new Drive(key,ToolCode.VidalNeedle,action:ActionKind.Confirm));
            Show(.1);
            Select(ToolKind.Tweezers);
            Touch(Phase.Began,.2,Site.Position);
            Touch(Phase.Ended,.42,Site.Position);
            Assert.IsEmpty(Branches);
            Assert.IsTrue(Part.Linked);
            Assert.Zero(Part.Path);
            if (kind != 6) Assert.IsTrue(Part.AccessB);

            loop.Session.Timeline.Push(.5,new Drive(key,tool,1));
            // The exported 06 reaches its first grip only at u = .625.
            loop.Session.Timeline.Push(kind == 2 ? .95 : kind == 6 ? 1.14 : 1,
                new Drive(key,tool,action:ActionKind.Release));
            Show(1.2);
            var section = driver.Tweezers.Profile(Part,loop.Session.ShapeFor(4));
            Assert.Greater(Part.Path,0,Reason);
            var start = Site.Position+Site.Rotation*((section.Left+section.Right)*.5f);
            Touch(Phase.Began,1.3,start);
            Touch(Phase.Moved,1.5,start);
            Assert.AreEqual(key,driver.LastPose.Value.Key,Reason);
            Assert.IsTrue(Between(Visible(key),Branches),Reason);
            if (kind != 6) Assert.IsTrue(Part.AccessB);
            Assert.Zero(Now.Score);
        }

        [Test]
        public void FoldSettlesContinuouslyAtTheScheduledSeat()
        {
            Open("forehead",25,10,width:.016f);
            var key = Part.Key;
            var section = driver.Tweezers.Profile(Part,loop.Session.ShapeFor(4));
            var start = Site.Position+Site.Rotation*((section.Left+section.Right)*.5f);
            Select(ToolKind.Tweezers);
            Touch(Phase.Began,.1,start);
            Touch(Phase.Moved,.3,start);
            var end = start+Up*.002f;
            Touch(Phase.Moved,.55,end);
            Show(1.65);
            Assert.AreEqual(Owner.Jaws,Part.Owner,Reason);
            Touch(Phase.Ended,1.66,end);
            var seat = loop.Session.ScheduledLandings.Single();
            var body = Visible(key);
            Vector3 Corner() => body.Renderer.transform.TransformPoint(body.Mesh.vertices[8]);
            Show(seat.At-.00001);
            Assert.AreEqual(Owner.InFlight,Part.Owner);
            var corner = Corner();
            Show(seat.At);
            Assert.AreEqual(Owner.Landed,Part.Owner);
            Assert.Less(Vector3.Distance(corner,Corner()),.000001f);
        }

        [TestCase(7)]
        [TestCase(8)]
        [TestCase(10)]
        public void OneCurveOrGroupAndFreeCorner(int kind)
        {
            Open("forehead",25,kind,width:.016f);
            var key = Part.Key;
            var form = loop.Session.ShapeFor(4);
            var section = driver.Tweezers.Profile(Part,form);
            var start = Site.Position+Site.Rotation*((section.Left+section.Right)*.5f);
            Assert.Greater(Vector3.Distance(section.Left,section.Right),0,Reason);
            var original = Visible(key);
            var mesh = original.Mesh;
            var other = Now.Parts.Last();
            Select(ToolKind.Tweezers);
            Touch(Phase.Began,.1,start);
            Touch(Phase.Moved,.3,start);
            Assert.AreEqual(key,driver.LastPose.Value.Key,Reason);
            Assert.AreEqual(2,Branches.Length,Reason);
            float travel = kind == 7 ? .0042f : .002f;
            Touch(Phase.Moved,.6,start+Up*(travel*.45f));
            Assert.AreSame(original,Visible(key));
            if (kind == 10)
            {
                double path = Part.Path;
                Assert.That(path,Is.InRange(form.InitialFree+.001,.9999));
                Touch(Phase.Ended,.601,start+Up*(travel*.45f));
                Select(ToolKind.Loop);
                Show(.9);
                Assert.IsTrue(Part.Linked);
                Assert.That(Part.Path,Is.EqualTo(path).Within(.01));
                Assert.IsEmpty(Branches);
                return;
            }
            if (kind == 7)
            {
                Assert.Greater(Part.EndBM,0);
                Assert.IsTrue(Part.Linked);
                Assert.Zero(Now.Score);
            }
            Touch(Phase.Moved,kind == 8 ? .72 : .98,start+Up*travel);
            Show(1.48);
            Assert.AreEqual(Owner.Jaws,Part.Owner,Reason);
            Assert.AreSame(mesh,Visible(key).Mesh);
            Assert.AreEqual(kind == 7 ? 1 : 2,loop.Parts.Bodies.Count(b => b.Renderer.enabled));
            if (kind == 8)
            {
                Assert.AreNotEqual(key,other.Key);
                Assert.AreEqual(Owner.Target,Visible(other.Key).State.Owner);
                Assert.IsEmpty(form.Groups[0].Indices.Intersect(form.Groups[1].Indices));
                Assert.Zero(Now.Score);
            }
            else Assert.AreEqual(1,Now.Score);
        }

        [Test]
        public void MissingGripRejectsAndRebindDoesNotReplayThePreviousRun()
        {
            catalog[1].grips = System.Array.Empty<Grip>();
            Open("forehead",25);
            Expose(Site.Position);
            var key = Part.Key;
            Select(ToolKind.Tweezers);
            Touch(Phase.Began,.8,Site.Position);
            Touch(Phase.Moved,1,Site.Position);
            Assert.IsFalse(driver.LastPose.Value.Valid);
            Assert.IsEmpty(Branches);
            Assert.IsTrue(Visible(key).State.Linked);
            Assert.Zero(Now.Score);
            loop.RestartSession();
            Assert.AreNotEqual(key.Run,Now.Run);
            Assert.IsNull(loop.Presentation.LastPose);
            Assert.AreEqual(Vector4.zero,loop.Skin.GetVector("_JawLeft"));
            Assert.IsEmpty(Branches);
        }
    }
}
#endif
