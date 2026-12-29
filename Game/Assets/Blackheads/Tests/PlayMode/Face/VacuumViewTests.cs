#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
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
    public sealed class VacuumViewTests : IPathProbe
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;
        GestureRouter router;
        ToolDriver driver;
        Camera proof;
        CharacterProfile profile;
        SkinCatalog catalog;
        Snapshot Now => driver.Current;
        ToolPose Pose => driver.LastPose.Value;
        PartState Part(int id = 4) => Now.Parts.Single(p => p.Key.Id == id);
        SkinParts.Body Body => loop.Parts.Bodies.Single(b => b.State.Key.Id == 4);
        Vector2 Pixel(Vector3 point) => loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(point));
        NoseLayout.Target Brow => loop.Control(25);
        Vector3 Focus => Brow.Position;
        static T Asset<T>(string file) where T : Object => AssetDatabase.LoadAssetAtPath<T>(Root+file);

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
            loop.SetCorrection(Vector2.zero,1);
            profile = Asset<CharacterProfile>("ToolsProfile.asset");
            catalog = new SkinCatalog(Asset<TextAsset>("SkinShapes.json"),loop.Character.MeshVersion,loop.Rest.sharedMesh);
            proof = new GameObject("K7 rest").AddComponent<Camera>();
            proof.CopyFrom(loop.Camera);
            proof.enabled = false;
            proof.aspect = 1;
            Aim(proof,new Vector3(0,.033f,0),Vector3.back,.18f);
        }

        [TearDown]
        public void Close()
        {
            LoopView.EditorLaunchForNextLoad = false;
            StopAlbum();
            if (proof) Object.Destroy(proof.gameObject);
        }

        void Aim(Camera camera,Vector3 center,Vector3 normal,float width)
        {
            camera.orthographic = true;
            camera.orthographicSize = width*.5f/camera.aspect;
            camera.transform.SetPositionAndRotation(loop.transform.TransformPoint(center+normal*.116f),
                loop.transform.rotation*Quaternion.LookRotation(-normal,Vector3.up));
            camera.nearClipPlane = .001f;
            camera.farClipPlane = .4f;
        }

        // K7 placement proof on the real surface. All measured contacts below use
        // live ToolDriver rays, including the complete rim and the swept footprint.
        public bool Replay(in RouteStep step,in PartState part,Snapshot snapshot,out Drive drive,out Mount? mount)
        {
            var action = step.Tool == ToolCode.VidalNeedle ? ActionKind.Confirm : ActionKind.Load;
            drive = new Drive(part.Key,step.Tool,p:1,c:1,action:action);
            mount = step.Tool == ToolCode.Vacuum ?
                new Mount(part.Key,0,default,System.Numerics.Quaternion.Identity) : null;
            return part.Linked;
        }

        Placement Site(int id,NoseLayout.Target target,string zone,int kind = 1,float envelope = .0013f)
        {
            var a = new Anchor(target.Triangle,target.Weights);
            float radius = kind == 1 ? envelope : .0004f;
            // K7 route proof on the rest plane, separate from the 3D reservation.
            var x = Vector3.Cross(target.Normal,Vector3.up).normalized*Mathf.Min(radius,.00075f);
            var y = Vector3.Cross(target.Normal,x);
            var p = target.Position;
            var area = new Footprint(a,new[]{new[]{p+x+y,p+x-y,p-x-y,p-x+y}},.0002f);
            var route = kind == 2 ? new Route(id,
                new RouteStep(ToolCode.VidalNeedle,0,3,proof,area),
                new RouteStep(ToolCode.Loop,0,3,proof,area,area)) :
                new Route(id,new RouteStep(ToolCode.Vacuum,0,3,proof,area));
            return new Placement(id,zone,a,id,kind == 9 ? .0021f : radius,loop.Layout.Support.SupportHash,catalog.Shapes()[kind-1],route);
        }

        Placement[] Roster()
        {
            var diagnostic = Asset<CharacterProfile>("Character.asset").CreateSession(loop.Rest,new GestureRouter());
            return Enumerable.Range(0,22).Select(i =>
            {
                var t = diagnostic.Layout[i];
                Assert.IsTrue(diagnostic.TryGetPoreZone(t.Id,out var zone));
                return Site(t.Id,t,zone);
            }).ToArray();
        }

        void Open(params Placement[] sites)
        {
            var limits = new ScrapeLimits(loop.Layout.Support.SupportHash,.0008,.001,.5);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,sites,limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            StartAlbum();
        }

        void Select(ToolKind kind = ToolKind.Vacuum)
        {
            router.SelectTool(kind);
            router.SetMode(GestureMode.Tool);
        }

        void Forehead()
        {
            Assert.IsTrue(loop.SelectZone("forehead"));
            for (int i=0;i<180;i++) loop.Tick(1f/30);
            Select();
        }

        void RouteTouch(int id,Phase phase,Vector2 point,double at,bool ui = false)
        {
            // Deterministic input at the router boundary, before any subdivision.
            if (inspection) touches.Add(Invariant($"{driver.Current.Run}\t{at:R}\t{id}\t{phase}\t{point.x:R}\t{point.y:R}\t{ui}\t{router.Mode}\t{router.SelectedTool}"));
            router.Handle(id,phase,point,at,ui);
        }

        void Send(Phase phase,double at,Vector3 point) => RouteTouch(1,phase,Pixel(point),at);
        void Show(double at)
        {
            driver.AdvanceTo(at);
            loop.Tick(1f/60);
        }

        [Test]
        public void RingDomeAndElbow()
        {
            // Even the empty launch profile has a live T5 contact on the nose.
            Assert.Zero(loop.Session.InitialCount);
            Select();
            Send(Phase.Began,2,loop.Control(2).Position);
            Show(2.2);
            var pose = Pose;
            Assert.IsTrue(pose.Valid && pose.Tool == ToolCode.Vacuum);
            Assert.AreEqual(24,pose.Points.Length);
            Assert.Greater(pose.Factors[1],0);
            Assert.IsTrue(loop.GetComponentsInChildren<MeshRenderer>().Any(r => r.enabled &&
                r.sharedMaterial && r.sharedMaterial.shader.name == "Blackheads/Nozzle" &&
                r.GetComponent<MeshFilter>().sharedMesh.vertexCount > 0),
                "A supported T5 contact must draw a persistent nozzle even without a target.");
            Send(Phase.Ended,2.3,pose.Center);
            Show(3);
            Assert.IsFalse(loop.Nozzle.Visible);
            Assert.Zero(loop.Skin.GetVector("_Vacuum").w);
            Open(Site(4,Brow,"forehead"));
            Forehead();
            Shot("rest");
            Send(Phase.Began,4,Focus);
            Show(4);
            Assert.IsTrue(Pose.Valid);
            Assert.AreEqual(33,Pose.Points.Length);
            Assert.AreEqual(4,Pose.Key?.Id);
            Shot("contact");
            Show(4.21);
            Shot("load");
            Assert.AreEqual(1,Pose.Factors[1]);
            CheckSeal();
            CheckDome();
            CheckShadow();
            CheckPortraitControls();
            float applied = driver.Vacuum.Current.Applied;
            Show(4.48);
            Assert.That(Part().Path,Is.EqualTo(.5).Within(.0001));
            Shot("partial");
            CheckTransfer(4+.73/applied);
        }

        MeshFilter Wall(string name) => loop.GetComponentsInChildren<MeshFilter>().Single(m =>
            m.sharedMesh && m.sharedMesh.name == name && m.GetComponent<MeshRenderer>().enabled);

        // Query the actual hollow wall in its own local mm, including the
        // narrow return past T5 point 32. Cull distant faces by a padded AABB.
        sealed class Bore
        {
            readonly Transform frame;
            readonly Vector3[] vertices;
            readonly int[] indices;
            readonly Bounds[] bounds;
            internal float Gap = .65f;

            internal Bore(MeshFilter wall)
            {
                frame = wall.transform;
                vertices = wall.sharedMesh.vertices.Select(p => p*1000).ToArray();
                indices = wall.sharedMesh.triangles;
                bounds = new Bounds[indices.Length/3];
                for (int i=0;i<indices.Length;i+=3)
                {
                    var box = new Bounds(vertices[indices[i]],Vector3.zero);
                    box.Encapsulate(vertices[indices[i+1]]);
                    box.Encapsulate(vertices[indices[i+2]]);
                    box.Expand(2*Gap);
                    bounds[i/3] = box;
                }
            }

            internal void Check(Transform body,Vector3[] points)
            {
                var matrix = frame.worldToLocalMatrix * body.localToWorldMatrix;
                var local = new Vector3[points.Length];
                var bodyBox = new Bounds(matrix.MultiplyPoint3x4(Vector3.zero)*1000,Vector3.zero);
                for (int i=0;i<points.Length;i++)
                {
                    local[i] = matrix.MultiplyPoint3x4(points[i])*1000;
                    bodyBox.Encapsulate(local[i]);
                }
                for (int i=0;i<indices.Length;i+=3)
                {
                    var box = bounds[i/3];
                    if (!box.Intersects(bodyBox)) continue;
                    var a = vertices[indices[i]];
                    var b = vertices[indices[i+1]];
                    var c = vertices[indices[i+2]];
                    var normal = Vector3.Cross(b-a,c-a).normalized;
                    foreach (var p in local)
                    {
                        if (!box.Contains(p)) continue;
                        float plane = Mathf.Abs(Vector3.Dot(p-a,normal));
                        if (plane >= Gap) continue;
                        bool Inside(Vector3 u,Vector3 v) =>
                            Vector3.Dot(Vector3.Cross(v-u,p-u),normal) >= 0;
                        float Edge(Vector3 u,Vector3 v) =>
                            Vector3.Distance(p,Vector3.Lerp(u,v,Vector3.Dot(p-u,v-u)/(v-u).sqrMagnitude));
                        float d = Inside(a,b) && Inside(b,c) && Inside(c,a) ? plane :
                            Mathf.Min(Edge(a,b),Mathf.Min(Edge(b,c),Edge(c,a)));
                        Gap = Mathf.Min(Gap,d);
                    }
                }
            }
        }

        void CheckSeal()
        {
            var p = Pose;
            var mask = driver.Vacuum.Current.SupportMask;
            var shell = Wall("Vacuum window");
            var ring = shell.sharedMesh.vertices;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            Assert.AreEqual(mask,(int)shell.GetComponent<MeshRenderer>().sharedMaterial.GetFloat("_Support"));
            Assert.AreEqual(mask,(int)loop.Skin.GetVector("_VacuumTangent").w);
            var v = Vector3.Cross(p.Normal,p.Tangent);
            var geometry = new NoseLayout.Surface(loop.Rest.sharedMesh);
            for (int i=0;i<24;i++)
            {
                float a = Mathf.PI*i/12;
                var point = p.Center+.003f*(p.Tangent*Mathf.Cos(a)+v*Mathf.Sin(a));
                Assert.Less(Vector3.Distance(point,p.Points[i]),1e-7f);
                var vertex = loop.transform.InverseTransformPoint(shell.transform.TransformPoint(ring[i*4]));
                var delta = vertex-p.Points[i];
                Assert.Less(Vector3.ProjectOnPlane(delta,p.Normal).magnitude,1e-7f);
                float z = Vector3.Dot(delta,p.Normal);
                Assert.That(z,Is.InRange(-.0004001f,.0017101f));
                maxZ = Mathf.Max(maxZ,z);
                minZ = Mathf.Min(minZ,z);
                var edgeOrigin = loop.transform.TransformPoint(p.Points[i]+p.Normal*.002f);
                var edgeRay = new Ray(edgeOrigin,-loop.transform.TransformDirection(p.Normal));
                bool meets = loop.Rest.Raycast(edgeRay,out var edgeHit,.003f);
                if (!meets) Assert.Zero(mask&(1<<i),"unsupported sector "+i);
                float rest = meets ? .002f-edgeHit.distance : 0;
                float shift = (mask&(1<<i)) != 0 ? rest+.00003f : Mathf.Max(0,rest)+.000125f;
                Assert.AreEqual(Mathf.Clamp(shift,-.0004f,.00171f),z,2e-6f,"edge "+i);
                var ray = loop.Camera.ScreenPointToRay(Pixel(point));
                Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.4f));
                var local = loop.transform.InverseTransformPoint(hit.point);
                var q = geometry.Resolve(new NoseLayout.Binding {
                    triangle=hit.triangleIndex, weights=hit.barycentricCoordinate });
                bool seated = Vector3.Distance(local,point) <= .00065f &&
                    Vector3.Dot(q.Normal,p.Normal) >= .7f &&
                    Vector3.Dot(q.Normal,-loop.transform.InverseTransformVector(ray.direction).normalized) >= .7f;
                Assert.AreEqual(seated,(mask&(1<<i)) != 0,"seat "+i);
                Assert.AreEqual(seated ? -.000045f : 0,loop.VacuumLift(point,p.Normal),1e-8f,"arc "+i);
            }
            TestContext.WriteLine(Invariant($"Lip {mask} Z [{minZ*1000:R}, {maxZ*1000:R}] mm"));
        }

        // Inspect the shadow actually computed by Portrait. Suppress every other
        // renderer in this fixture for one diagnostic image, then restore it.
        void CheckShadow()
        {
            var p = Pose;
            var hidden = loop.GetComponentsInChildren<MeshRenderer>().Where(m => m.enabled &&
                m.GetComponent<MeshFilter>().sharedMesh != loop.Parts.Surface).ToArray();
            var active = RenderTexture.active;
            var texture = RenderTexture.GetTemporary(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            var pixel = new Texture2D(W,H,TextureFormat.RGBA32,false,true);
            var old = loop.Skin.GetFloat("_Diagnostic");
            try
            {
                foreach (var m in hidden) m.enabled = false;
                loop.Skin.SetFloat("_Diagnostic",8);
                proof.targetTexture = texture;
                proof.aspect = (float)W/H;
                Aim(proof,p.Center,p.Normal,.0076f);
                proof.Render();
                RenderTexture.active = texture;
                pixel.ReadPixels(new Rect(0,0,W,H),0,0,false);
                var levels = new float[24];
                for (int i=0;i<levels.Length;i++)
                {
                    var q = proof.WorldToScreenPoint(loop.transform.TransformPoint(p.Points[i]));
                    levels[i] = pixel.GetPixel((int)q.x,(int)q.y).g;
                }
                TestContext.WriteLine("Shadow "+driver.Vacuum.Current.SupportMask+" "+
                    string.Join(",",levels.Select(g => g.ToString("F3",CultureInfo.InvariantCulture))));
                for (int i=0;i<levels.Length;i++)
                    Assert.AreEqual((driver.Vacuum.Current.SupportMask&(1<<i)) != 0,levels[i]>.20f,"pixel "+i);
            }
            finally
            {
                loop.Skin.SetFloat("_Diagnostic",old);
                foreach (var m in hidden) m.enabled = true;
                proof.targetTexture = null;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(texture);
                Object.Destroy(pixel);
            }
        }

        void CheckDome()
        {
            var p = Pose;
            var mesh = loop.Parts.Surface;
            var v = mesh.vertices;
            var indices = mesh.triangles;
            var rest = new List<Vector3>();
            var normals = new List<Vector3>();
            mesh.GetUVs(1,rest);
            mesh.GetUVs(4,normals);
            Assert.AreEqual(v.Length,normals.Count);
            var displaced = (Vector3[])v.Clone();
            float peak = 0;
            int samples = 0, inverted = 0;
            for (int i=0;i<v.Length;i++)
            {
                if ((rest[i]-p.Center).sqrMagnitude > .004f*.004f) continue;
                float h = loop.VacuumLift(rest[i],normals[i]);
                displaced[i] += h*normals[i];
                peak = Mathf.Max(peak,h);
                samples++;
            }
            for (int i=0;i<indices.Length;i+=3)
            {
                int a=indices[i], b=indices[i+1], c=indices[i+2];
                if (v[a].Equals(displaced[a]) && v[b].Equals(displaced[b]) && v[c].Equals(displaced[c])) continue;
                Vector3 Cross(Vector3[] vs) => Vector3.Cross(vs[b]-vs[a],vs[c]-vs[a]);
                if (Vector3.Dot(Cross(v),Cross(displaced)) < 0) inverted++;
            }
            TestContext.WriteLine(Invariant($"Dome {peak*1000:R} mm, vertices {samples}, flipped {inverted}"));
            Assert.Zero(inverted);
            Assert.That(peak,Is.InRange(.00044f,.00049f));
            Assert.AreEqual(peak,loop.Skin.GetVector("_Vacuum").w,1e-5f);
        }

        // Sample actual body vertices relative to the straight bore, quarter arc and outlet.
        // T5 gives the centreline in head metres. No fixture mesh stands in for the plug.
        void CheckTransfer(double due)
        {
            Show(due-.001);
            Assert.IsTrue(Part().Linked);
            var guide = Pose;
            var renderer = Body.Renderer;
            Shot("linked");
            var key = Part().Key;
            Show(due);
            Assert.AreEqual(Owner.Reservoir,Part().Owner);
            Assert.AreEqual((1,1,0),(Now.Score,Now.CollectedCount,Now.LooseCount));
            Assert.AreEqual(0,Now.Mounts.Single().Slot);
            Assert.IsTrue(renderer.enabled);
            Assert.AreEqual(key,Now.Mounts.Single().Key);
            var detach = loop.Session.Transitions.Single(e => e.Event == EventKind.Detached);
            var collect = loop.Session.Transitions.Single(e => e.Event == EventKind.Collected);
            Assert.AreEqual(detach.At,collect.At);
            Assert.AreEqual(due,detach.At,1e-8);
            Shot("mounted");
            int wallCrossings = 0, duplicateBodies = 0, window = 0, elbow = 0;
            var previous = renderer.transform.localPosition;
            float clearance = float.MaxValue, step = 0;
            var points = Body.Mesh.vertices;
            var envelope = loop.PlacementRadius(key.Id);
            var extent = points.Max(v => v.magnitude);
            TestContext.WriteLine(Invariant($"Envelope {Part().Kind}: {extent*1000:R} of {envelope*1000:R} mm"));
            Assert.Less(extent,envelope);
            var bore = new Bore(Wall("Vacuum bore"));
            int seen = 0;
            var track = guide.Center;
            var x = guide.Tangent;
            var z = guide.Normal;
            var y = Vector3.Cross(z,x);
            for (int i=0;i<=120;i++)
            {
                if (i>0) Show(due+i*.005);
                if (i%4 == 0)
                {
                    if (renderer.enabled) track = renderer.transform.localPosition+.0005f*guide.Normal;
                    Shot($"travel{i:D3}",4,track,true);
                }
                if (i==1) Shot("after");
                if (i==72) Shot("outlet",4,guide.Center+guide.Normal*.006f+guide.Tangent*.006f);
                if (i==108) Shot("collar",4,guide.Center+z*.0137f+x*.00655f+y*.003f);
                if (i==38) Shot("elbow",4,guide.Center+guide.Normal*.0045f+guide.Tangent*.002f);
                Assert.AreSame(renderer,Body.Renderer);
                if (loop.Parts.Bodies.Count(b => b.State.Key.Equals(key)) != 1) duplicateBodies++;
                if (!renderer.enabled) continue;
                seen++;
                bore.Check(renderer.transform,points);
                if (i>71) continue;
                var t = renderer.transform;
                step = Mathf.Max(step,Vector3.Distance(previous,t.localPosition));
                previous = t.localPosition;
                var center = (previous-guide.Center)*1000;
                float axial = Vector3.Dot(center,z);
                float turn = Vector3.Dot(center,x);
                if (axial is > 1 and < 3 && ++window == 1) Shot("window");
                if (axial > 3 && turn > .5f && ++elbow == 1) Shot("bend");
                foreach (var vertex in points)
                {
                    var q = (previous+t.localRotation*vertex-guide.Center)*1000;
                    float a = Vector3.Dot(q,x), b = Vector3.Dot(q,y), h = Vector3.Dot(q,z);
                    float radial = h <= 3 ? a : a >= 3 ? h-6 : Mathf.Sqrt((a-3)*(a-3)+(h-3)*(h-3))-3;
                    float gap = 3-Mathf.Sqrt(radial*radial+b*b);
                    clearance = Mathf.Min(clearance,gap);
                    if (gap <= 0) wallCrossings++;
                }
            }
            TestContext.WriteLine(Invariant($"Body {Part().Kind} elapsed E={detach.At:R}, gap={clearance:R} mm, maxStep={step*1000:R} mm, window={window}, bend={elbow}"));
            TestContext.WriteLine(Invariant($"Bore gap {bore.Gap:R} mm, frames {seen}, vertices {points.Length}"));
            Assert.Greater(seen,110);
            Assert.That(bore.Gap,Is.InRange(.20f,.64999f));
            Assert.That((wallCrossings,duplicateBodies), Is.EqualTo((0,0)));
            Assert.Greater(window,1);
            Assert.Greater(elbow,1);
            Assert.Less(step,.0008f);
            Assert.Greater(clearance,.1f);
            Shot("stored");
            Send(Phase.Ended,due+.61,Focus);
            Show(due+1.4);
            Assert.IsFalse(loop.Nozzle.Visible);
            Assert.Zero(loop.Skin.GetVector("_Vacuum").w);
            Shot("hidden");
            loop.Parts.SetLowDetail(true);
            Assert.IsTrue(loop.SelectZone("nose"));
            loop.enabled = false;
            loop.enabled = true;
            if (inspection) driver.Posed += Trace; // Unbind cleared the old listeners.
            Forehead();
            // Rebinding drains up to the real arrival clock. A high-resolution
            // capture may take longer than the gesture that it recorded.
            double again = System.Math.Max(due+2,loop.Session.Timeline.ActiveSeconds+1);
            Send(Phase.Began,again,Focus);
            Show(again+.25);
            Assert.IsTrue(Pose.Valid);
            Assert.IsNull(Pose.Key);
            Assert.AreEqual(key,Now.Mounts.Single().Key);
            Assert.AreEqual(1,loop.Session.Transitions.Count(e => e.Event == EventKind.Collected));
            Shot("return");
        }

        [Test]
        public void LoopFilamentKeepsNeckUntilAReservoirOwnsIt()
        {
            Placement Background(byte kind,float mm,int index)
            {
                var ray = new Ray(loop.transform.TransformPoint(Focus+Vector3.right*(.001f*mm)+.05f*Brow.Normal),
                    -loop.transform.TransformDirection(Brow.Normal));
                Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.1f));
                return new Placement(kind,"forehead",new Anchor(hit.triangleIndex,hit.barycentricCoordinate),
                    index,kind == 12 ? 0 : .0004f,loop.Layout.Support.SupportHash);
            }
            Open(Site(4,Brow,"forehead",9),Background(9,3,91),Background(11,-3,92),Background(12,4,93));
            Forehead();
            Select(ToolKind.Loop);
            Shot("rest");
            Send(Phase.Began,2,Focus);
            Show(2.55);
            Shot("partial");
            Send(Phase.Ended,2.95,Focus);
            Show(2.95);
            Assert.AreEqual(1,Part().Path);
            Assert.That(Part().Neck,Is.InRange(.01,.99));
            Assert.IsTrue(Part().Linked);
            var held = Part();
            Shot("neck");
            Select();
            double resume = System.Math.Max(3.2,loop.Session.Timeline.ActiveSeconds+.25);
            Send(Phase.Began,resume,Focus);
            Show(resume);
            Shot("contact");
            Assert.AreEqual(held.Neck,Part().Neck);
            var drive = new Drive(Part().Key,ToolCode.Vacuum,p:driver.Vacuum.Current.Applied,c:1);
            var end = TargetMotion.Advance(Part(),drive,loop.Session.ShapeFor(4),double.MaxValue);
            Assert.AreEqual(Owner.Reservoir,end.Destination);
            Show(resume+end.ConsumedSeconds*.5);
            Shot("load");
            CheckTransfer(resume+end.ConsumedSeconds);
            Assert.AreEqual(ResidueKind.FaintFill,Part().Residue);
            Assert.AreEqual(1,Now.Parts.Count);
            Assert.AreEqual(1,Now.Score);
        }

        [Test]
        public void EmptyForeheadAndRecoveryWithoutSound()
        {
            Open(Site(4,loop.Control(2),"nose"));
            Forehead();
            Shot("rest");
            Send(Phase.Began,2,Focus);
            Show(2.3);
            CheckSeal();
            Assert.IsNull(Pose.Key);
            Assert.Greater(loop.Skin.GetVector("_Vacuum").w,.00045f);
            Assert.Zero(driver.Vacuum.Current.Applied);
            Assert.IsFalse(Body.State.Owner == Owner.Reservoir);
            Shot("air");
            foreach (int layers in new[]{0,1,2})
            {
                loop.Nozzle.Layers = layers;
                Show(2.3);
                Shot("glass"+layers);
            }
            Send(Phase.Canceled,2.4,Focus);
            Show(2.42);
            Assert.IsFalse(loop.Nozzle.Visible);
            Assert.Greater(loop.Skin.GetVector("_Vacuum").w,0);
            Shot("release");
            Show(3.2);
            Assert.Zero(loop.Skin.GetVector("_Vacuum").w);
            Assert.Zero(Now.Score);
            Assert.IsEmpty(Now.Mounts);
            Shot("restored");
        }

        void Hold(double from,double through,int fps)
        {
            for (int i=1;i<(through-from)*fps-1e-8;i++) Show(from+i/(double)fps);
            Show(through);
        }

        [TestCase(30)]
        [TestCase(60)]
        public void ClosedPoreSupportsAirWithoutOpening(int fps)
        {
            Open(Site(4,Brow,"forehead",2));
            Forehead();
            Send(Phase.Began,2,Focus);
            Hold(2,3,fps);
            Assert.AreEqual(1,driver.Vacuum.Current.Suction);
            Assert.AreEqual(0,driver.Vacuum.Current.Applied);
            Assert.IsNull(Pose.Key);
            Assert.Greater(loop.Skin.GetVector("_Vacuum").w,.00045f);
            if (fps == 60) Shot("closed");
            Send(Phase.Canceled,3.01,Focus);
            Show(4);
            Assert.IsTrue(Part().Linked);
            Assert.IsFalse(Part().AccessB);
            Assert.Zero(Part().Path);
            Assert.Zero(Now.Score);
            Assert.IsEmpty(Now.Mounts);
            if (fps == 60) Shot("restored");
        }

        [TestCase(30)]
        [TestCase(60)]
        public void TipLeavesApertureWithoutLosingPartialExposure(int fps)
        {
            Open(Site(4,loop.Control(2),"nose"));
            Select();
            var point = loop.Site(4).Position;
            Send(Phase.Began,2,point);
            Hold(2,2.48,fps);
            Assert.IsTrue(Part().Linked);
            double prefix = Part().Path;
            Assert.Greater(prefix,0);
            point += .004f*Vector3.right;
            Send(Phase.Moved,2.56,point);
            Show(2.56);
            Assert.IsNull(Pose.Key);
            Send(Phase.Canceled,2.6,point);
            Hold(2.56,3.5,fps);
            Assert.That(Part().Path,Is.InRange(prefix,.99));
            Assert.IsTrue(Part().Linked);
            Assert.Zero(Now.Score);
            Assert.Zero(loop.Skin.GetVector("_Vacuum").w);
        }

        [TestCase(.4f,2.45f)]
        [TestCase(.75f,2.145f)]
        [TestCase(.75f,2.245f)]
        [TestCase(1.3f,0f)]
        [TestCase(1.3f,1.5f)]
        public void EntryEnvelopeAndRelease(float radiusMm,float offsetMm)
        {
            Open(Site(4,Brow,"forehead",1,radiusMm*.001f));
            Forehead();
            var site = loop.Site(4);
            var point = Focus + offsetMm*.001f*(site.Right*.771f+site.Down*.637f);
            Send(Phase.Began,2,offsetMm == 2.245f ? Focus : point);
            Show(2);
            if (offsetMm == 2.245f)
            {
                Send(Phase.Moved,2.05,point);
                Show(2.05);
            }
            if (!Pose.Key.HasValue)
            {
                Assert.Less(radiusMm,1.3f);
                Assert.IsTrue(Pose.Valid);
                Assert.Greater(Pose.Factors[1],0);
                Show(6);
                Assert.Zero(Now.Score);
                Assert.IsTrue(Part().Linked);
                return;
            }
            double due = 2+.73/driver.Vacuum.Current.Applied;
            Show(due-.000001);
            Assert.IsTrue(Part().Linked);
            var root = Body.Renderer.transform;
            var guide = Pose;
            var uv = new List<Vector4>();
            Body.Mesh.GetUVs(1,uv);
            var block = new MaterialPropertyBlock();
            Body.Renderer.GetPropertyBlock(block);
            var anchor = block.GetVector("_VacuumRoot");
            Vector3 Before(Vector3 p,int i)
            {
                var sample = anchor.w > 0 ? anchor : uv[i];
                float lift = loop.VacuumLift(sample,site.Normal);
                return root.localPosition+root.localRotation*(p+Vector3.forward*(uv[i].w*lift));
            }
            var vertices = Body.Mesh.vertices.Select(Before).ToArray();
            Show(due);
            Assert.AreEqual(Owner.Reservoir,Part().Owner);
            var free = Body.Mesh.vertices;
            Assert.AreEqual(vertices.Length,free.Length);
            float reach = 0, jump = 0;
            for (int i=0;i<free.Length;i++)
            {
                var p = root.localPosition+root.localRotation*free[i];
                jump = Mathf.Max(jump,(p-vertices[i]).magnitude);
                reach = Mathf.Max(reach,Vector3.ProjectOnPlane(p-guide.Center,guide.Normal).magnitude);
            }
            TestContext.WriteLine(Invariant($"Entry offset={offsetMm}, reach={reach*1000:R}, jump={jump*1000:R} mm"));
            Assert.Less(reach,.003f);
            Assert.Less(jump,.000002f);
            Assert.GreaterOrEqual(radiusMm,1.3f);
        }

        [Test]
        public void OuterLipClearsTheSteepNasalSlope()
        {
            Open(Roster());
            Select();
            var point = loop.Site(16);
            Aim(loop.Camera,point.Position,point.Normal,.018f);
            Send(Phase.Began,2,point.Position);
            Show(2.22);
            Assert.AreEqual(16,Pose.Key?.Id);
            Assert.AreEqual(19,Mathf.RoundToInt(driver.Vacuum.Current.Seal*24));
            var shell = Wall("Vacuum window");
            int checkedPoints = 0;
            float minGap = float.PositiveInfinity;
            foreach (var vertex in shell.sharedMesh.vertices)
            {
                if (vertex.z>.0025f || vertex.x*vertex.x+vertex.y*vertex.y < .0032f*.0032f) continue;
                var normal = loop.transform.TransformDirection(Pose.Normal);
                var p = shell.transform.TransformPoint(vertex);
                if (!loop.Rest.Raycast(new Ray(p+.003f*normal,-normal),out var hit,.006f)) continue;
                checkedPoints++;
                minGap = Mathf.Min(minGap,hit.distance-.003f);
            }
            TestContext.WriteLine(Invariant($"ID 16 lip gap {minGap*1000:R} mm, vertices {checkedPoints}"));
            Assert.Greater(checkedPoints,600);
            Assert.GreaterOrEqual(minGap,0);
            Shot("slope",16,Pose.Center);
        }

        void Wing(int sign)
        {
            Open(Roster());
            Select();
            Aim(loop.Camera,new Vector3(sign*.018f,.006f,0),Vector3.back,.036f);
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void WingFoldAndCheekWithoutAccumulatingPressure(int sign)
        {
            Wing(sign);
            var samples = new List<VacuumSample>();
            int wing = sign > 0 ? 9 : 19;
            void At(string stage,float x,float y)
            {
                var p = new Vector3(sign*x,y,0)*.001f;
                double stamp = 2+.1*samples.Count;
                Send(Phase.Began,stamp,p);
                Show(stamp);
                samples.Add(driver.Vacuum.Current);
                if (Pose.Valid) CheckSeal();
                Shot(stage,wing,Pose.Valid ? Pose.Center : loop.Site(wing).Position);
                Send(Phase.Ended,stamp+.000001,p);
                Show(stamp+.000001);
            }
            At("wing",14,8);
            At("leak",14,4.5f);
            At("fold",14.7f,2.2f);
            At("cheek",22,8);
            TestContext.WriteLine(string.Join(", ",samples.Select(p => $"{p.TargetId}@{p.Seal*24}")));
            Assert.AreEqual(wing,samples[0].TargetId);
            Assert.Less(samples[1].Seal,samples[0].Seal);
            Assert.AreEqual((0,0f),(samples[2].TargetId,samples[2].Suction));
            Assert.AreEqual(wing+1,samples[3].TargetId);
            Assert.Zero(Now.Score);
            Assert.IsEmpty(Now.Mounts);
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void SlideFromSeatedCheekToVentingWing(int sign)
        {
            Wing(sign);
            int wing = sign > 0 ? 9 : 19;
            var point = loop.Site(wing+1).Position;
            Send(Phase.Began,2,point);
            Show(2.2);
            Assert.AreEqual(1,Pose.Factors[1]);
            Shot("full",wing+1);
            point = loop.Site(wing).Position;
            Send(Phase.Moved,2.4,point);
            Show(2.6);
            CheckSeal();
            Assert.That(Pose.Factors[1],Is.InRange(.1f,.6f));
            CheckShadow();
            Shot("weak",wing);
            float peak = loop.Skin.GetVector("_Vacuum").w;
            bool vent = false;
            for (int i=1;i<=35;i++)
            {
                var p = point-.0001f*i*Vector3.up;
                double stamp = 2.6+i*.01;
                Send(Phase.Moved,stamp,p);
                Show(stamp);
                if (!Pose.Valid) break;
                if (Pose.Factors[1] > 0) continue;
                Show(stamp+.15);
                Assert.IsTrue(loop.Nozzle.Visible);
                Assert.Less(loop.Skin.GetVector("_Vacuum").w,peak*.35f);
                CheckSeal();
                TestContext.WriteLine(Invariant($"Venting x={14*sign}, y={8-i*.1}, bits={Pose.Factors[5]:R}"));
                CheckShadow();
                Shot("vent",wing,Pose.Center);
                vent = true;
                break;
            }
            Assert.IsTrue(vent,"Expected a permitted rim with <=16 supports before the fold");
            Send(Phase.Moved,3.3,new Vector3(sign*.0147f,.0022f,0));
            Show(3.3);
            Assert.IsFalse(loop.Nozzle.Visible);
            Shot("break",wing);
            Send(Phase.Ended,3.4,new Vector3(sign*.0147f,.0022f,0));
            Show(4.4);
            Assert.Zero(Now.Score);
            Shot("quiet",wing);
        }

        [Test]
        public void TwoSealsAcrossTheWing([Values(1,-1)]int sign,[Values]bool reverse,[Values(30,60)]int fps)
        {
            Wing(sign);
            int wing = sign > 0 ? 9 : 19;
            int first = reverse ? wing+1 : wing, second = reverse ? wing : wing+1;
            var a = loop.Site(first).Position;
            var b = loop.Site(second).Position;
            Send(Phase.Began,2,a);
            Show(2.3);
            Assert.AreEqual(first,Pose.Key?.Id);
            if (!reverse && fps==60) Shot("loaded",first);
            // The negative wing has 17 contacts, i.e. 1/8 pressure.
            double end = 2+.73/driver.Vacuum.Current.Applied+.05;
            Hold(2.3,end,fps);
            Assert.AreEqual(Owner.Reservoir,Part(first).Owner);
            Send(Phase.Moved,end+.16,b);
            Show(end+.16);
            Assert.AreEqual(second,Pose.Key?.Id);
            Hold(end+.16,end+.21+.73/driver.Vacuum.Current.Applied,fps);
            Assert.AreEqual((2,2),(Now.Score,Now.CollectedCount));
            CollectionAssert.AreEqual(new[]{first,second},Now.Mounts.Select(m => m.Key.Id));
            CollectionAssert.AreEqual(new[]{0,1},Now.Mounts.Select(m => m.Slot));
            Assert.IsTrue(Part(8).Linked && Part(18).Linked);
            double t = loop.Session.Timeline.ActiveSeconds;
            Send(Phase.Ended,t+.01,b);
            Send(Phase.Began,t+.05,b);
            Show(t+1);
            Assert.IsNull(Pose.Key);
            Assert.AreEqual((2,2),(Now.Score,Now.CollectedCount));
        }

        // Project the real Controls canvas with the prefab's width-based scaling
        // into the same portrait target as the inspection camera. Batch-mode
        // Screen.safeArea stays desktop-sized, so this is not a device inset test.
        void CheckPortraitControls()
        {
            var label = driver.GetComponentsInChildren<Text>().Single(t => t.text=="Вакуум");
            var button = label.GetComponentInParent<Button>();
            var canvas = label.canvas.rootCanvas;
            var scaler = canvas.GetComponent<CanvasScaler>();
            Assert.IsTrue(button && button.isActiveAndEnabled && button.IsInteractable());
            Assert.AreEqual(CanvasScaler.ScaleMode.ScaleWithScreenSize,scaler.uiScaleMode);
            Assert.Zero(scaler.matchWidthOrHeight);
            var view = proof;
            var mode = canvas.renderMode;
            var camera = canvas.worldCamera;
            var old = RenderTexture.active;
            var distance = canvas.planeDistance;
            float scale = canvas.scaleFactor;
            var rt = RenderTexture.GetTemporary(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            try
            {
                view.CopyFrom(loop.Camera);
                view.enabled = false;
                view.targetTexture = rt;
                view.aspect = (float)W/H;
                view.cullingMask |= 1 << canvas.gameObject.layer;
                Aim(view,Focus,Brow.Normal,.008f);
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = view;
                canvas.planeDistance = .03f;
                canvas.scaleFactor = W/scaler.referenceResolution.x;
                Canvas.ForceUpdateCanvases();
                view.Render();
                void Save(string file)
                {
                    if (!inspection) return;
                    RenderTexture.active = rt;
                    pixels.ReadPixels(new Rect(0,0,W,H),0,0,false);
                    File.WriteAllBytes(folder+"/"+file,(byte[])System.Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule",true)
                        .GetMethod("EncodeToPNG",new[]{typeof(Texture2D)}).Invoke(null,new object[]{pixels}));
                }
                Save("controls.png");
                var corners = new Vector3[4];
                Vector2 center = view.WorldToScreenPoint(loop.transform.TransformPoint(Focus));
                float gap = float.PositiveInfinity;
                foreach (var b in canvas.GetComponentsInChildren<Button>())
                {
                    var rect = (RectTransform)b.transform;
                    rect.GetWorldCorners(corners);
                    Vector2 lo = view.WorldToScreenPoint(corners[0]), hi = view.WorldToScreenPoint(corners[2]);
                    if (b == button)
                    {
                        Assert.IsTrue(view.pixelRect.Contains(lo) && view.pixelRect.Contains(hi));
                        Assert.Greater((hi-lo).y,40);
                    }
                    var closest = new Vector2(Mathf.Clamp(center.x,lo.x,hi.x),Mathf.Clamp(center.y,lo.y,hi.y));
                    gap = Mathf.Min(gap,Vector2.Distance(center,closest)-3.4f*W/8);
                }
                float boreGap = gap+3.4f*W/8-3*W/7.6f;
                TestContext.WriteLine(Invariant($"Portrait UI gap {gap:R} px at 8 mm, bore gap {boreGap:R} px at 7.6 mm"));
                Assert.That(gap,Is.InRange(1f,800f));
                Assert.Greater(boreGap,0);
                if (inspection)
                {
                    Aim(view,Focus,Brow.Normal,.0076f);
                    Canvas.ForceUpdateCanvases();
                    view.Render();
                    Save("controls-macro.png");
                }
            }
            finally
            {
                canvas.worldCamera = camera;
                canvas.renderMode = mode;
                canvas.planeDistance = distance;
                canvas.scaleFactor = scale;
                view.targetTexture = null;
                RenderTexture.active = old;
                RenderTexture.ReleaseTemporary(rt);
                Canvas.ForceUpdateCanvases();
            }
        }

        [Test]
        public void ReservoirRejectsTheTwentyEighthBody()
        {
            var sites = Roster().ToList();
            var geometry = new NoseLayout.Surface(loop.Rest.sharedMesh);
            foreach (int x in new[]{-15,-10,-5,5,10,0})
            {
                var point = Focus+Vector3.right*(.001f*x);
                var ray = new Ray(loop.transform.TransformPoint(point+.05f*Brow.Normal),
                    -loop.transform.TransformDirection(Brow.Normal));
                Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.1f));
                int id = sites.Count+4;
                var target = geometry.Resolve(new NoseLayout.Binding { id=id, triangle=hit.triangleIndex,
                    weights=hit.barycentricCoordinate });
                sites.Add(Site(id,target,"forehead"));
            }
            Open(sites.ToArray());
            for (int id=4;id<31;id++)
            {
                var key = Part(id).Key;
                var seat = driver.Vacuum.Carrier(key);
                Assert.IsTrue(seat.HasValue);
                loop.Session.Timeline.Push(id,new Drive(key,ToolCode.Vacuum,p:1,c:1),seat);
                Show(id+.9);
                Assert.AreEqual(id-4,Now.Mounts.Single(m=>m.Key.Equals(key)).Slot);
            }
            Assert.AreEqual(27,Now.Mounts.Count);
            Assert.IsNull(driver.Vacuum.Carrier(Part(31).Key));
            Forehead();
            Send(Phase.Began,32,loop.Site(31).Position);
            Show(34);
            Assert.IsTrue(Pose.Valid);
            Assert.Greater(Pose.Factors[1],0);
            Assert.IsNull(Pose.Key);
            Assert.IsTrue(Part(31).Linked);
            Assert.AreEqual((27,27,1),(Now.Score,Now.CollectedCount,Now.RemainingCount));
        }

        [Test]
        public void CompletionWithoutFinalSampleRestoresAllKeysAndRetiresOldCarrier()
        {
            Open(Roster());
            var session = loop.Session;
            var old = driver.Vacuum.Carrier;
            // Prepare 21 through K3, with the same physical receiver used by T5.
            foreach (int id in Enumerable.Range(5,21))
            {
                var key = Part(id).Key;
                double t = 2+(id-5);
                session.Timeline.Push(t,new Drive(key,ToolCode.Vacuum,p:1,c:1),old(key));
                Show(t+.9);
            }
            Assert.AreEqual((21,21,1),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            int completed = 0;
            session.Completed += _ =>
            {
                completed++;
                Assert.AreEqual(22,Now.CollectedCount);
                router.SelectTool(ToolKind.Loop);
            };
            Select();
            var point = loop.Control(2).Position;
            Send(Phase.Began,24,point);
            Show(24.4);
            var saved = Part().Key;
            Show(28);
            CollectionAssert.AreEqual(new[]{EventKind.Detached,EventKind.Completed,EventKind.Collected},
                session.Transitions.Where(e => e.Key.Equals(saved)).Select(e => e.Event));
            Assert.AreEqual(1,completed);
            Assert.AreEqual((22,22,0),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.Zero(driver.Vacuum.GetComponent<AudioSource>().volume);
            Assert.IsFalse(loop.Nozzle.Visible);
            var seats = Now.Mounts.ToArray();
            Assert.AreEqual(22,seats.Length);
            var positions = Now.Parts.Select(p => loop.Nozzle.Seat(p,Now).Value.position).ToArray();
            Assert.AreEqual(22,positions.Distinct().Count());
            loop.enabled = false;
            loop.enabled = true;
            loop.Tick(.1f);
            CollectionAssert.AreEqual(seats,Now.Mounts);
            CollectionAssert.AreEqual(positions,Now.Parts.Select(p => loop.Nozzle.Seat(p,Now).Value.position));
            Assert.IsTrue(Now.Parts.All(p => p.Owner == Owner.Reservoir));
            Assert.AreEqual(1,completed);
            loop.RestartSession();
            Assert.AreNotEqual(Now.Run,saved.Run);
            Assert.AreEqual((0,0,22),(Now.Score,Now.CollectedCount,Now.RemainingCount));
            Assert.IsEmpty(Now.Mounts);
            Assert.IsNull(old(saved));
            Assert.IsNull(driver.Vacuum.Carrier(saved));
            Assert.IsNull(loop.Presentation.LastPose);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PartialPlugResumesAcrossPauseAndSelection(bool vacuumFirst)
        {
            Open(Site(4,Brow,"forehead"));
            Forehead();
            Select(vacuumFirst ? ToolKind.Vacuum : ToolKind.Loop);
            Send(Phase.Began,2,Focus);
            double paused = vacuumFirst ? 2.48 : 2.68;
            Send(Phase.Canceled,paused,Focus);
            Show(paused);
            double path = Part().Path;
            Assert.That(path,Is.InRange(.1,.9));
            loop.Tick(.4f);
            Assert.AreEqual(path,Part().Path);
            Select(vacuumFirst ? ToolKind.Loop : ToolKind.Vacuum);
            Send(Phase.Began,3,Focus);
            Show(3.1);
            Assert.GreaterOrEqual(Part().Path,path);
            Send(Phase.Ended,4,Focus);
            Show(4.5);
            Assert.AreEqual(1,Now.Score);
            if (!vacuumFirst)
            {
                Assert.AreEqual(Owner.Reservoir,Part().Owner);
                return;
            }
            Assert.AreEqual(Owner.Landed,Part().Owner);
            var l = Now.Landings.Single();
            var point = new Vector3(l.PointM.X,l.PointM.Y,l.PointM.Z);
            Select();
            Send(Phase.Began,5,point);
            Send(Phase.Ended,6,point);
            Show(6);
            Assert.AreEqual(Owner.Landed,Part().Owner);
            Select(ToolKind.Tissue);
            Send(Phase.Began,7,point);
            Show(7.5);
            Assert.AreEqual(Owner.Tissue,Part().Owner);
            Assert.AreEqual(1,Now.CollectedCount);
        }

        [Test]
        public void ForeheadBladeAndReturnToEveryZone()
        {
            Open(Site(4,Brow,"forehead"));
            loop.Camera.aspect = 9f/16;
            Forehead();
            var view = driver.View;
            Assert.IsTrue(driver.GetComponentsInChildren<Text>().Any(t => t.text == "Лоб"));
            var label = driver.GetComponentsInChildren<Text>().Single(t => t.text == "Вакуум");
            var button = label.GetComponentInParent<Button>();
            Assert.IsTrue(button && button.isActiveAndEnabled && button.IsInteractable());
            TestContext.WriteLine($"UI {Screen.width} x {Screen.height}, safe {Screen.safeArea}, view {loop.Camera.pixelRect}");
            var center = loop.Camera.pixelRect.center;
            Assert.That((Pixel(Focus)-center).magnitude,Is.LessThan(1));
            foreach (var zone in new[]{"nose","left-cheek","right-cheek"})
            {
                Assert.IsTrue(loop.SelectZone(zone));
                for (int i=0;i<180;i++) loop.Tick(1f/30);
                Assert.AreEqual(zone,loop.Character.ActiveZoneId);
                Assert.AreNotEqual(view.View,driver.View.View);
                Forehead();
                Assert.AreEqual(view.View,driver.View.View);
                Assert.AreEqual(view.Projection,driver.View.Projection);
            }
            router.SetMode(GestureMode.Camera);
            double stamp = 1;
            void Touch(int id,Phase phase,Vector2 pixel) => RouteTouch(id,phase,pixel,stamp+=.03);
            void Pinch(float ratio)
            {
                var d = Vector2.right*loop.Camera.pixelWidth*.05f;
                Touch(1,Phase.Began,center);
                Touch(2,Phase.Began,center+d);
                Touch(2,Phase.Moved,center+d*ratio);
                Touch(2,Phase.Ended,center+d*ratio);
                Touch(1,Phase.Ended,center);
                for (int i=0;i<180;i++) loop.Tick(1f/30);
            }
            Pinch(8);
            Assert.AreEqual(.0076f,loop.Width,1e-5f);
            var pixel = Pixel(Focus);
            var right = Pixel(Focus+.0034f*Vector3.right);
            Assert.AreEqual(3.4f/7.6f,(right-pixel).magnitude/loop.Camera.pixelWidth,.002f);
            Touch(1,Phase.Began,center);
            Touch(1,Phase.Moved,center+Vector2.right*loop.Camera.pixelWidth*.48f);
            Touch(1,Phase.Ended,center+Vector2.right*loop.Camera.pixelWidth*.48f);
            for (int i=0;i<180;i++) loop.Tick(1f/30);
            var direction = -loop.transform.InverseTransformDirection(loop.Camera.transform.forward);
            Assert.That(Vector3.Angle(direction,Brow.Normal),Is.InRange(2f,39.2f));
            Pinch(.08f);
            Assert.AreEqual(.028f,loop.Width,1e-5f);
            Forehead();
            Show(2.9);
            Select(ToolKind.Spatula);
            var x = loop.Site(4).Right*.002f;
            Send(Phase.Began,3,Focus-x);
            Send(Phase.Ended,3.04,Focus+x);
            Show(3.2);
            Assert.AreEqual(Owner.Tray,Part().Owner);
            Assert.AreEqual(1,Now.Score);
        }

        [TestCase(61)]
        [TestCase(78)]
        public void SupportedCenterCannotCarryTheLipAcrossTheBoundary(int y)
        {
            Open(Site(4,Brow,"forehead"));
            Forehead();
            var point = new Vector3(0,y*.001f,0);
            var ray = new Ray(loop.transform.TransformPoint(point+Vector3.back*.05f),loop.transform.forward);
            Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.1f));
            var gates = Asset<TextAsset>("Tools/Eligibility.bytes").bytes;
            Assert.AreEqual(4,gates[hit.triangleIndex]);
            point = loop.transform.InverseTransformPoint(hit.point);
            Send(Phase.Began,2,Focus);
            Show(2.12);
            Assert.IsTrue(loop.Nozzle.Visible);
            Send(Phase.Moved,2.2,point);
            Show(2.2);
            Assert.IsFalse(Pose.Valid);
            Assert.IsFalse(loop.Nozzle.Visible);
            Shot("edge");
            Send(Phase.Canceled,2.25,point);
            Show(3);
            Assert.Zero(loop.Skin.GetVector("_Vacuum").w);
            Shot("recovery");
            Send(Phase.Began,3.1,Focus);
            Show(3.2);
            Assert.IsTrue(Pose.Valid);
            Assert.IsTrue(loop.SelectZone("nose"));
            Show(3.4);
            Assert.IsFalse(loop.Nozzle.Visible);
            Assert.Zero(Now.Score);
        }

        [TestCase(30,-1)]
        [TestCase(30,0)]
        [TestCase(30,1)]
        [TestCase(60,-1)]
        [TestCase(60,0)]
        [TestCase(60,1)]
        public void CancelAroundExactResumedDeadline(int fps,int side)
        {
            Open(Site(4,Brow,"forehead"));
            Forehead();
            // The input clock starts at 2 s. The measured pause occupies [0.48,0.80].
            Send(Phase.Began,2,Focus);
            Send(Phase.Moved,2,Focus);
            for (int i=1;i<.48*fps;i++) Show(2+i/(double)fps);
            Send(Phase.Canceled,2.48,Focus);
            Show(2.48);
            Assert.That(Part().Path,Is.EqualTo(.5).Within(.0001));
            Assert.That(Part().Volume,Is.EqualTo(.425).Within(.0001));
            Show(2.79);
            Assert.Zero(driver.Vacuum.GetComponent<AudioSource>().volume);
            Send(Phase.Began,2.8,Focus);
            Show(2.8);
            var load = new Drive(Part().Key,ToolCode.Vacuum,p:driver.Vacuum.Current.Applied,c:1);
            var finish = TargetMotion.Advance(Part(),load,loop.Session.ShapeFor(4),double.MaxValue);
            double due = 2.8+finish.ConsumedSeconds;
            Assert.AreEqual(3.05,due,1e-5);
            double cancel = due+.01*side;
            Send(Phase.Canceled,cancel,Focus);
            for (int i=1;i<=fps/2;i++) Show(2.8+i/(double)fps);
            int expected = side > 0 ? 1 : 0;
            Assert.AreEqual((expected,expected),(Now.Score,Now.CollectedCount));
            if (side == 0) Assert.IsTrue(Part().LimitPending && Part().Linked);
            TestContext.WriteLine(Invariant($"fps={fps}, due={due:R}, cancel={cancel:R}, collected={Now.CollectedCount}"));
        }

        [TestCase(30,true)]
        [TestCase(30,false)]
        [TestCase(60,true)]
        [TestCase(60,false)]
        public void UiAndReleaseInOneBatchDoNotStealTheNextGesture(int fps,bool uiFirst)
        {
            Open(Site(4,Brow,"forehead"));
            Forehead();
            var p = Pixel(Focus);
            var events = new List<ToolPose>();
            driver.Posed += events.Add;
            Send(Phase.Began,2,Focus);
            if (uiFirst) RouteTouch(2,Phase.Began,p,2.1,true);
            Send(Phase.Ended,2.1,Focus);
            if (!uiFirst) RouteTouch(2,Phase.Began,p,2.1,true);
            RouteTouch(2,Phase.Ended,p,2.11,true);
            Send(Phase.Began,2.12,Focus);
            Send(Phase.Moved,2.12,Focus);
            Show(2.13);
            Assert.Zero(Now.Score);
            Assert.IsTrue(events.Any(e => !e.Valid) && Pose.Valid);
            for (int i=1;i<=fps;i++) Show(2.13+i/(double)fps);
            Assert.AreEqual((1,1),(Now.Score,Now.CollectedCount));
            driver.Posed -= events.Add;
        }

        // Opt-in evidence only. Keep the T5 camera and the inspection camera independent.
        const int W=900, H=1600;
        string folder, caseId;
        Camera inspection;
        RenderTexture buffer;
        Texture2D pixels;
        System.Func<Texture2D,int,byte[]> encode;
        LoopDiagnostics diagnostics;
        readonly List<string> touches = new();
        EpisodeLog log;
        LoopSession recorded;
        readonly List<(ToolPose pose,long sequence)> poses = new();
        static string Arg(string option)
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args,option);
            return i < 0 ? null : args[i+1];
        }

        static string Output(string label)
        {
            Assert.IsTrue(label.All(c => char.IsLetterOrDigit(c) || c == '-'));
            var path = Path.GetFullPath(Application.dataPath+"/../TestResults/F5/"+label);
            Directory.CreateDirectory(path);
            return path;
        }

        void Trace(ToolPose pose) => poses.Add((pose,Now.Sequence));

        void StartAlbum()
        {
            string label = Arg("-f5Album");
            if (label == null) return;
            folder = Output(label);
            caseId = TestContext.CurrentContext.Test.Name.Replace("(","-").Replace(",","-").Replace(")","");
            recorded = loop.Session;
            diagnostics = driver.GetComponentInChildren<LoopDiagnostics>();
            log = diagnostics.BeginEpisode(caseId,"F5-Face02",Arg("-f5Sha"),loop.Character);
            touches.Clear();
            poses.Clear();
            driver.Posed += Trace;
            inspection = new GameObject("F5 inspection").AddComponent<Camera>();
            inspection.CopyFrom(loop.Camera);
            inspection.enabled = false;
            inspection.aspect = (float)W/H;
            buffer = RenderTexture.GetTemporary(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            inspection.targetTexture = buffer;
            pixels = new Texture2D(W,H,TextureFormat.RGB24,false);
            var conversion = System.Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule",true);
            encode = (System.Func<Texture2D,int,byte[]>)conversion.GetMethod("EncodeToJPG",
                new[]{typeof(Texture2D),typeof(int)}).CreateDelegate(typeof(System.Func<Texture2D,int,byte[]>));
        }

        void StopAlbum()
        {
            if (!inspection) return;
            driver.Posed -= Trace;
            diagnostics.EndEpisode();
            inspection.targetTexture = null;
            RenderTexture.ReleaseTemporary(buffer);
            Object.Destroy(pixels);
            Object.Destroy(inspection.gameObject);
            inspection = null;
            File.Move(log.FilePath,folder+"/"+caseId+".jsonl");
            Assert.IsFalse(log.Incomplete);
            File.WriteAllLines(folder+"/"+caseId+".touches.tsv",
                new[]{"run\tat\tid\tphase\tx\ty\tui\tmode\ttool"}.Concat(touches));
            using var events = File.CreateText(folder+"/"+caseId+".events.tsv");
            events.WriteLine("run\tsequence\tat\tid\tpart\tevent\towner\tscore\tcollected\tremaining");
            foreach (var e in recorded.Transitions)
                events.WriteLine(Invariant($"{e.Key.Run}\t{e.Sequence}\t{e.At:R}\t{e.Key.Id}\t{e.Key.Part}\t{e.Event}\t{e.After}\t{e.Score}\t{e.CollectedCount}\t{e.RemainingCount}"));
            using var trace = File.CreateText(folder+"/"+caseId+".poses.tsv");
            trace.WriteLine("run\tat\ttool\tvalid\tid\tpart\tpoints\tcenter\tfactors\tgroupSequence");
            foreach (var (p,seq) in poses)
                trace.WriteLine(Invariant($"{p.Run}\t{p.At:R}\t{p.Tool}\t{p.Valid}\t{p.Key?.Id}\t{p.Key?.Part}\t{p.Points.Length}\t{p.Center:F8}\t{string.Join(",",p.Factors.Select(f => f.ToString("R",CultureInfo.InvariantCulture)))}\t{seq}"));
        }

        static string Matrix(Matrix4x4 m) => string.Join(",",Enumerable.Range(0,16).Select(i =>
            m[i].ToString("R",CultureInfo.InvariantCulture)));

        void Shot(string stage,int id=4,Vector3? focus=null,bool motion=false)
        {
            if (!inspection) return;
            log.Flush();
            var input = driver.View;
            var current = Now;
            var body = loop.Parts.Bodies.Single(b => b.State.Key.Id == id);
            var state = body.State;
            var sample = driver.Vacuum.Current;
            var pose = driver.LastPose;
            var normal = pose is { Valid:true } ? pose.Value.Normal : loop.Site(id).Normal;
            var center = focus ?? (caseId.StartsWith("Empty") ? Focus : loop.Site(id).Position);
            if (caseId.StartsWith("Empty")) normal = Brow.Normal;
            var up = Vector3.Cross(Vector3.Cross(normal,Vector3.up).normalized,normal);
            var active = RenderTexture.active;
            bool small = Arg("-f5Album").StartsWith("preview");
            using var trace = File.AppendText(folder+"/frames.tsv");
            if (trace.BaseStream.Length == 0)
                trace.WriteLine("file\tcaseId\tstage\tid\tpart\tkind\tmm\tangle\tlight\tpxX\tpxY\texposureEV\trun\tsequence\tactive\tAt\tscore\tcollected\tremaining\towner\tcarrier\tslot\tmask\tseal\tsuction\tapplied\tpath\tvolume\tneck\theightM\tvisible\trenderer\tbody\thead\tview\tprojection\tinputView\tinputProjection\tmesh\tmasks\tcontrols\tsupport\tlayers\tnozzle\ttarget\tmode\tzone\tobserved\ttoolMatrix");
            try
            {
                foreach (float mm in motion ? new[]{7.6f} : new[]{7.6f,46f})
                foreach (int angle in motion ? new[]{45,-45} : small ? new[]{0,45,-45} : new[]{0,-45,45,-60,60})
                foreach (int light in small || motion ? new[]{0} : new[]{0,12})
                {
                    var n = Quaternion.AngleAxis(angle,up)*normal;
                    Aim(inspection,center,n,mm*.001f);
                    inspection.transform.rotation = loop.transform.rotation*Quaternion.LookRotation(-n,up);
                    inspection.ResetProjectionMatrix();
                    Vector3 OnScreen(Vector3 p) => inspection.WorldToScreenPoint(loop.transform.TransformPoint(p));
                    float Scale(Vector3 axis) => ((Vector2)(OnScreen(center+.001f*axis)-OnScreen(center))).magnitude;
                    float x=Scale(Vector3.Cross(normal,up)), y=Scale(up);
                    Assert.AreEqual(W/mm,y,.08f);
                    Assert.AreEqual(W/mm*Mathf.Cos(angle*Mathf.Deg2Rad),x,.08f);
                    loop.Skin.SetFloat("_Diagnostic",light);
                    loop.Parts.SetDiagnostic(light);
                    inspection.Render();
                    RenderTexture.active = buffer;
                    pixels.ReadPixels(new Rect(0,0,W,H),0,0,false);
                    string name = $"{caseId}_{current.Run}_{current.Sequence}_{id}_{stage}_{(mm < 10 ? "macro" : "wide")}_{angle}_{light}.jpg";
                    File.WriteAllBytes(folder+"/"+name,encode(pixels,96));
                    if (light==0 && mm<10 && (stage is "window" or "elbow" or "outlet"))
                        VisiblePixels(body.Renderer,name);
                    int slot = current.Mounts.Where(m => m.Key.Equals(state.Key)).Select(m => m.Slot).DefaultIfEmpty(-1).Single();
                    var c = loop.Character;
                    string subject = caseId.StartsWith("Empty") ? "empty" : "ID"+id;
                    var nozzle = loop.Nozzle.Visible ? Matrix(Wall("Vacuum handle").transform.localToWorldMatrix) : "";
                    trace.WriteLine(Invariant($"{name}\t{caseId}\t{stage}\t{id}\t{state.Key.Part}\t{state.Kind}\t{mm}\t{angle}\t{light}\t{x:R}\t{y:R}\t0\t{current.Run}\t{current.Sequence}\t{loop.Session.Timeline.ActiveSeconds:R}\t{current.At:R}\t{current.Score}\t{current.CollectedCount}\t{current.RemainingCount}\t{state.Owner}\t{state.CarrierId}\t{slot}\t{sample.SupportMask}\t{sample.Seal:R}\t{sample.Suction:R}\t{sample.Applied:R}\t{state.Path:R}\t{state.Volume:R}\t{state.Neck:R}\t{loop.Skin.GetVector("_Vacuum").w:R}\t{body.Renderer.enabled}\t{body.Renderer.GetEntityId()}\t{Matrix(body.Renderer.transform.localToWorldMatrix)}\t{Matrix(loop.transform.localToWorldMatrix)}\t{Matrix(inspection.worldToCameraMatrix)}\t{Matrix(inspection.projectionMatrix)}\t{Matrix(input.View)}\t{Matrix(input.Projection)}\t{c.MeshVersion}\t{c.MasksVersion}\t{c.ControlPointsVersion}\t{c.Layout.Support.SupportHash}\t{loop.Nozzle.Layers}\t{loop.Nozzle.Visible}\t{sample.TargetId}\tToolsV2\t{c.ActiveZoneId}\t{subject}\t{nozzle}"));
                }
            }
            finally
            {
                RenderTexture.active = active;
                loop.Skin.SetFloat("_Diagnostic",0);
                loop.Parts.SetDiagnostic(0);
            }
            Assert.AreEqual(input,driver.View);
        }

        // Use the identical camera and wall depth, toggling only the original
        // renderer. A live MeshRenderer alone does not prove a readable window.
        void VisiblePixels(MeshRenderer body,string file)
        {
            Assert.IsTrue(body.enabled);
            var original = pixels.GetPixels32();
            try
            {
                body.enabled = false;
                inspection.Render();
                RenderTexture.active = buffer;
                pixels.ReadPixels(new Rect(0,0,W,H),0,0,false);
                var without = pixels.GetPixels32();
                int changed = 0;
                for (int i=0;i<original.Length;i++)
                {
                    var a = original[i];
                    var b = without[i];
                    if (Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b)>20) changed++;
                }
                File.AppendAllText(folder+"/visibility.tsv",$"{file}\t{changed}\n");
                Assert.Greater(changed,200,file);
            }
            finally { body.enabled = true; }
        }

        // Save the projected geometry after the measurement interval. Rasterise
        // double-sided triangle coverage offline, without an extra GPU readback.
        void RecordCoverage(string path)
        {
            using var file = new BinaryWriter(File.Create(path));
            foreach (var m in loop.GetComponentsInChildren<MeshFilter>())
            {
                var renderer = m.GetComponent<MeshRenderer>();
                if (!renderer || !renderer.enabled || !m.sharedMesh ||
                    m.sharedMesh.name is not ("Vacuum window" or "Vacuum bore")) continue;
                var mesh = m.sharedMesh;
                file.Write(mesh.vertexCount);
                foreach (var v in mesh.vertices)
                {
                    var p = proof.WorldToScreenPoint(m.transform.TransformPoint(v));
                    file.Write(p.x);
                    file.Write(p.y);
                }
                var indices = mesh.triangles;
                file.Write(indices.Length);
                foreach (var i in indices) file.Write(i);
            }
        }

        // Optional second run for an external Windows GPU Engine sampler.
        // Never mix the boundary waits with CPU percentile measurements.
        static void EngineBoundary(string path)
        {
            File.WriteAllText(path+".request",System.Diagnostics.Process.GetCurrentProcess().Id.ToString());
            var limit = System.Diagnostics.Stopwatch.StartNew();
            while (!File.Exists(path+".ready"))
            {
                if (limit.Elapsed.TotalSeconds>20) Assert.Fail("No GPU sampler for "+path);
                System.Threading.Thread.Sleep(10);
            }
        }

        [UnityTest]
        public IEnumerator CompareWallsOnTheSameRecording()
        {
            // Normal suites don't perform timing runs. Use a unique -f5Bench label
            // and keep image conversion, evidence logs and disk I/O outside samples.
            string label = Arg("-f5Bench");
            if (label == null)
            {
                Assert.IsFalse(loop.Nozzle.Visible);
                Assert.IsFalse(driver.Vacuum.Current.Applied > 0);
                yield break;
            }
            string output = Output(label);
            Assert.IsNull(Arg("-f5Album"));
            const int count=240, warm=90;
            bool engine = Arg("-f5Engine") == "windows";
            long initial = System.GC.GetAllocatedBytesForCurrentThread();
            var calibration = new byte[8192];
            bool alloc = System.GC.GetAllocatedBytesForCurrentThread()-initial >= calibration.Length;
            System.GC.KeepAlive(calibration);
            using var calls = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
            using var passes = ProfilerRecorder.StartNew(ProfilerCategory.Render,"SetPass Calls Count");
            using var tris = ProfilerRecorder.StartNew(ProfilerCategory.Render,"Triangles Count");
            using var gpu = ProfilerRecorder.StartNew(ProfilerCategory.Render,"GPU Frame Time");
            using var cpu = ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Main Thread");
            using var render = ProfilerRecorder.StartNew(ProfilerCategory.Internal,"Render Thread");
            using var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory,"GC Allocated In Frame");
            bool timings = FrameTimingManager.IsFeatureEnabled();
            File.WriteAllText(output+"/system.txt",Invariant($"{SystemInfo.operatingSystem} | {SystemInfo.processorType} | {SystemInfo.systemMemorySize} MB | {SystemInfo.graphicsDeviceName} | {SystemInfo.graphicsDeviceVersion} | Unity Editor {Application.unityVersion} | {W}x{H} | warm {warm} + {count} | VSync {QualitySettings.vSyncCount} | target {Application.targetFrameRate} | frameTiming={timings} | GPU={gpu.Valid} | threadAlloc={alloc} | {Arg("-f5Sha")}"));
            var ft = new FrameTiming[1];
            var timer = new System.Diagnostics.Stopwatch();
            var target = RenderTexture.GetTemporary(W,H,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            bool original = loop.Camera.enabled;
            try
            {
                loop.Camera.enabled = false;
                for (int layers=0;layers<=2;layers++)
                {
                    Open(Site(4,Brow,"forehead"));
                    Forehead();
                    loop.Nozzle.Layers = layers;
                    var point = Focus;
                    var x = loop.Site(4).Right;
                    proof.targetTexture = target;
                    proof.aspect = (float)W/H;
                    Aim(proof,point,Brow.Normal,.0076f);
                    double t = 100;
                    Show(t);
                    foreach (string phase in new[]{"idle","hold","slide","carry"})
                    {
                        if (phase != "idle")
                        {
                            if (phase != "hold") Send(Phase.Ended,t+=.01,point);
                            Send(Phase.Began,t+=.01,point);
                            Show(t);
                        }
                        double start = t;
                        var rows = new double[count,14];
                        for (int i=-warm;i<count;i++)
                        {
                            if (engine && i==0) EngineBoundary($"{output}/{phase}-{layers}-start");
                            float u = (float)(i+warm)/(warm+count-1);
                            // The same active-time knots for all variants. Idle is a
                            // no-contact control. Only the last stroke reaches E.
                            t = start+(phase=="carry" ? .75+System.Math.Max(0,i)*.002 :
                                phase=="idle" ? u : u*.18);
                            long allocated = System.GC.GetAllocatedBytesForCurrentThread();
                            timer.Restart();
                            if (phase=="slide" && t>start) Send(Phase.Moved,t,point+x*(.001f*Mathf.Sin(2*Mathf.PI*u)));
                            Show(t);
                            double update = timer.Elapsed.TotalMilliseconds;
                            proof.Render();
                            timer.Stop();
                            long bytes = System.GC.GetAllocatedBytesForCurrentThread()-allocated;
                            if (timings) FrameTimingManager.CaptureFrameTimings();
                            yield return null;
                            if (i<0) continue;
                            if (phase=="carry" && i==0 && !Body.Renderer.enabled)
                                Assert.Fail("Carry must include a visible transfer");
                            if ((phase!="idle") != loop.Nozzle.Visible)
                                Assert.Fail($"{phase} layer {layers} sample {i} lost the recorded pose");
                            rows[i,0]=t;
                            rows[i,1]=Time.unscaledDeltaTime*1000;
                            rows[i,2]=cpu.Valid ? cpu.LastValue/1e6 : -1;
                            rows[i,3]=render.Valid ? render.LastValue/1e6 : -1;
                            rows[i,4]=gpu.Valid ? gpu.LastValue/1e6 : -1;
                            rows[i,5]=timings && FrameTimingManager.GetLatestTimings(1,ft)>0 ? ft[0].gpuFrameTime : -1;
                            rows[i,6]=update;
                            rows[i,7]=timer.Elapsed.TotalMilliseconds-update;
                            rows[i,8]=alloc ? bytes : -1;
                            rows[i,9]=gc.Valid ? gc.LastValue : -1;
                            rows[i,10]=calls.Valid ? calls.LastValue : -1;
                            rows[i,11]=passes.Valid ? passes.LastValue : -1;
                            rows[i,12]=tris.Valid ? tris.LastValue : -1;
                            rows[i,13]=Now.Score;
                        }
                        if (engine) EngineBoundary($"{output}/{phase}-{layers}-end");
                        RecordCoverage($"{output}/{phase}-{layers}.xy");
                        Assert.AreEqual(phase=="carry" ? 1 : 0,Now.Score,phase);
                        Assert.AreEqual(phase!="idle",loop.Nozzle.Visible,phase);
                        using var file = File.CreateText($"{output}/{phase}-{layers}.csv");
                        file.WriteLine("active,frameMs,mainMs,renderMs,gpuMs,timingGpuMs,updateMs,submitMs,localBytes,frameBytes,draws,passes,tris,score");
                        for (int i=0;i<count;i++)
                        {
                            for (int j=0;j<rows.GetLength(1);j++)
                            {
                                if (j>0) file.Write(',');
                                file.Write(rows[i,j].ToString("R",CultureInfo.InvariantCulture));
                            }
                            file.WriteLine();
                        }
                    }
                    Send(Phase.Ended,t+.01,point);
                    Show(t+.01);
                    proof.targetTexture = null;
                }
            }
            finally
            {
                loop.Camera.enabled = original;
                proof.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
#endif
