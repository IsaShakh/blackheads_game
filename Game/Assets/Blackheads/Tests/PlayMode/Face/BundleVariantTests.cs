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
    public sealed class BundleVariantTests : IPathProbe
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;
        SkinCatalog catalog;
        Shape single, pair;

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            catalog = new SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"SkinShapes.json"),
                loop.Character.MeshVersion,loop.Rest.sharedMesh);
            pair = catalog.Profile(8);
            // The T10 example uses the same five shafts in one group, with a 0.4 s exit.
            single = Shape.Bundle(pair.LengthsM.ToArray(),catalog[8].visibleM,pair.SeamSlackM,
                new StrandGroup(1,.001,.25,.4,0,1,2,3,4));
        }

        [Test]
        public void SingleGroupBundleHasOnePart()
        {
            Assert.IsTrue(catalog.Fits(single),"The five exported shafts must fit one sheath.");
            var site = new SkinSite(catalog,loop.Control(25),1,8,4,approved:single);
            var session = LoopSession.CreateParts(new SessionTarget(4,8,"forehead",1,single));
            using var parts = new SkinParts(loop,catalog,site);
            parts.Restore(session.Current);
            var body = parts.Bodies.Single();
            Assert.AreEqual(session.Current.Parts.Single().Key,body.State.Key);
            Assert.IsTrue(body.Renderer.enabled);
            Assert.AreEqual(0,body.State.Key.Part);
            Assert.AreEqual(.4,site.Shape.Groups.Single().Seconds);
            Assert.IsEmpty(session.Current.SplitAfter);
        }

        static void Pull(LoopSession session,int group,double at=0,double traction=1)
        {
            var key = session.Current.Parts.Single(p => p.Key.Part == group).Key;
            session.Timeline.Push(at,new Drive(key,ToolCode.Strip,t:traction,c:1),
                new Mount(key,3,default,System.Numerics.Quaternion.Identity,1,System.Numerics.Vector3.UnitX));
        }

        [Test]
        public void SingleGroupHasNoSeamAtPartialOrFullTravel()
        {
            var site = new SkinSite(catalog,loop.Control(25),1,8,4,approved:single);
            var session = LoopSession.CreateParts(new SessionTarget(4,8,"forehead",1,single));
            using var parts = new SkinParts(loop,catalog,site);
            Pull(session,0);
            foreach (double time in new[] {.2,.4})
            {
                session.Timeline.Flush(time);
                parts.Restore(session.Current);
                var mesh = parts.Bodies.Single().Mesh;
                float travel = (float)(time/.4*.001);
                var vertices = mesh.vertices;
                int pole = System.Array.FindIndex(vertices,v=>v.x==0 && v.y==0);
                Assert.GreaterOrEqual(pole,0);
                Assert.AreEqual(travel-.001f,vertices[pole].z,1e-8f,"The lower pole moves with the whole sheath.");
                var uv = new System.Collections.Generic.List<Vector4>();
                mesh.GetUVs(2,uv);
                Assert.AreEqual(-1f,uv[pole].z,1e-5f,"The material follows the root.");
                Assert.IsEmpty(session.Current.SplitAfter);
            }
            Assert.AreEqual(Owner.Strip,session.Current.Parts.Single().Owner);
            Assert.AreEqual(1,session.Current.Mounts.Count);
            Assert.AreEqual(1,session.Score);
        }

        [Test]
        public void JoiningGroupsPreservesAllFourVisibleShafts()
        {
            var full = new SkinSite(catalog,loop.Control(25),1,8,4,approved:single);
            var split = new SkinSite(catalog,loop.Control(26),2,8,7,approved:pair);
            var session = LoopSession.CreateParts(new SessionTarget(4,8,"forehead",1,single),
                new SessionTarget(7,8,"forehead",2,pair));
            using var parts = new SkinParts(loop,catalog,full,split);
            foreach (bool low in new[]{false,true})
            {
                parts.SetLowDetail(low);
                parts.Restore(session.Current);
                // Use the darker shaft pigment to exclude the entire flared lip.
                Vector3[] Shafts(int id) => parts.Bodies.Where(b=>b.State.Key.Id==id)
                    .OrderBy(b=>b.State.Key.Part).SelectMany(b=>b.Mesh.vertices.Zip(b.Mesh.colors,(v,c)=>(v,c)))
                    .Where(p=>p.c.r<.12f).Select(p=>p.v).ToArray();
                var expected = Shafts(7);
                var actual = Shafts(4);
                Assert.IsNotEmpty(expected);
                Assert.AreEqual(expected.Length,actual.Length);
                Assert.Less(expected.Zip(actual,Vector3.Distance).Max(),1e-8f);
            }
        }

        [Test]
        public void RejectsIncompatiblePartitionsAndDimensions()
        {
            Shape Whole(double[] lengths,double depth,double slack,params int[] indices) =>
                Shape.Bundle(lengths,.0001,slack,new StrandGroup(1,depth,.25,.4,indices));
            var source = pair.LengthsM.ToArray();
            Assert.IsFalse(catalog.Fits(Whole(source,.001,.0002,0,1,3,2,4)));
            Assert.IsFalse(catalog.Fits(Whole(source,.0009,.0002,0,1,2,3,4)));
            Assert.IsFalse(catalog.Fits(Whole(source,.001,.0001,0,1,2,3,4)));
            Assert.IsFalse(catalog.Fits(Shape.Bundle(source,.0001,.0001,pair.Groups.ToArray())));
            Assert.IsFalse(catalog.Fits(Shape.Bundle(source,.0001,.0002,
                new StrandGroup(.3,.001,.25,.3,0,1),new StrandGroup(.7,.001,.25,.4,2,3,4))));
            source[4] += .00001;
            Assert.IsFalse(catalog.Fits(Whole(source,.001,.0002,0,1,2,3,4)));
        }

        [Test]
        public void RejectsDamagedBundleExport()
        {
            var source = JsonUtility.ToJson(catalog[8]);
            void Reject(System.Action<ShapeData> damage)
            {
                var row = JsonUtility.FromJson<ShapeData>(source);
                damage(row);
                Assert.Throws<System.IO.InvalidDataException>(()=>row.Profile());
            }
            Reject(row=>row.groups[1].indices[0]=1);
            Reject(row=>row.groups[1].indices[0]=5);
            Reject(row=>row.groups[1].indices=new[]{2,3});
            Reject(row=>row.groups[1].indices=new[]{2,4,3});
            Reject(row=>row.groups[1].share=.55);
            Reject(row=>row.groups[0].depthM=.0009);
            Reject(row=>row.lengthsM[2]=.00145);
            Reject(row=>row.lengthsM[1]=.00105);
            Reject(row=>row.lengthsM[0]=double.NaN);
            Reject(row=>row.lengthsM[3]=double.MaxValue);
            Reject(row=>row.radiusM*=2);
            Reject(row=>row.strandRadiusM*=2);
            Reject(row=>row.mouthDiameterM*=2);
            Reject(row=>row.seamSlackM*=2);
            Reject(row=>row.visibleM=.0004);
            Reject(row=>row.grips[0].center=row.grips[1].center);
            Reject(row=>row.grips[1].axis=Vector3.up);
            Reject(row=>row.grips[1].part=0);
            Reject(row=>row.grips[0].widthM*=2);
            Reject(row=>row.grips=new[]{row.grips[0]});
        }

        ToolDriver driver;
        GestureRouter router;
        Camera proof;
        Snapshot Now => driver.Current;
        SkinSite Site => loop.Site(4);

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

        // Staged sheet proof for K7 only. The actual grip and release go through T6.
        public bool Replay(in RouteStep step,in PartState part,Snapshot current,out Drive drive,out Mount? mount)
        {
            drive = new Drive(part.Key,step.Tool,t:1,c:1);
            mount = new Mount(part.Key,8,default,System.Numerics.Quaternion.Identity,0,System.Numerics.Vector3.UnitX);
            return part.Linked && step.Tool == ToolCode.Strip;
        }

        Placement Place(int id,NoseLayout.Target target,Shape form)
        {
            var a = new Anchor(target.Triangle,target.Weights);
            var u = Vector3.Cross(target.Normal,Vector3.up).normalized*.0004f;
            var v = Vector3.Cross(target.Normal,u);
            var p = target.Position;
            var area = new Footprint(a,new[]{new[]{p+u+v,p+u-v,p-u-v,p-u+v}},.0002f);
            var steps = Enumerable.Range(0,form.Groups.Count)
                .Select(i=>new RouteStep(ToolCode.Strip,i,3,proof,area)).ToArray();
            return new Placement(id,"forehead",a,id,(float)catalog[8].radiusM,loop.Layout.Support.SupportHash,
                form,new Route(id,steps));
        }

        void Open(Shape form,bool neighbour=false)
        {
            driver = Object.FindFirstObjectByType<ToolDriver>();
            router = driver.GetComponent<GestureInput>().Router;
            var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset");
            Physics.SyncTransforms();
            proof = new GameObject("Bundle K7 proof").AddComponent<Camera>();
            proof.CopyFrom(loop.Camera);
            proof.enabled = false;
            proof.orthographic = true;
            proof.orthographicSize = .090f;
            proof.aspect = 1;
            proof.transform.SetPositionAndRotation(new Vector3(0,.033f,-.116f),Quaternion.identity);
            proof.nearClipPlane = .001f;
            proof.farClipPlane = .4f;
            var first = loop.Control(25);
            var sites = new[]{Place(4,first,form)};
            if (neighbour)
            {
                var origin = first.Position+Vector3.right*.0015f+first.Normal*.01f;
                var ray = new Ray(loop.transform.TransformPoint(origin),loop.transform.TransformDirection(-first.Normal));
                Assert.IsTrue(loop.Rest.Raycast(ray,out var hit,.03f));
                var second = new NoseLayout.Surface(loop.Rest.sharedMesh).Resolve(new NoseLayout.Binding
                    {id=7,triangle=hit.triangleIndex,weights=hit.barycentricCoordinate});
                sites = new[]{sites[0],Place(7,second,pair)};
            }
            var limits = new ScrapeLimits(loop.Layout.Support.SupportHash,.0008,.001,.5);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,sites,limits,0,this),loop.ProfileError);
            loop.SetCorrection(Vector2.zero,1);
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Assert.IsTrue(loop.SelectZone("forehead"));
            loop.Navigate(Site.Position,.016f,true);
            for (int i=0;i<60;i++) loop.Tick(1f/30);
        }

        void Show(double at)
        {
            driver.AdvanceTo(at);
            loop.Tick(1f/60);
        }

        void Touch(Phase phase,double at,Vector3 local)
        {
            var pixel = loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(local));
            router.Handle(1,phase,pixel,at);
            Show(at);
        }

        JawSection Grip(PartState part) => driver.Tweezers.Profile(part,loop.Session.ShapeFor(part.Key.Id));

        [Test]
        public void SingleGroupBundleCanBeRemoved()
        {
            Open(single);
            var key = Now.Parts.Single().Key;
            var body = loop.Parts.Bodies.Single();
            var grip = Grip(Now.Parts.Single());
            Assert.Greater(grip.LandingRadiusM,0);
            var start = Site.Position+Site.Rotation*((grip.Left+grip.Right)*.5f);
            var up = loop.transform.InverseTransformDirection(loop.Camera.transform.up);
            router.SelectTool(ToolKind.Tweezers);
            router.SetMode(GestureMode.Tool);
            Touch(Phase.Began,.1,start);
            Touch(Phase.Moved,.3,start);
            Assert.AreEqual(key,driver.LastPose.Value.Key);
            Touch(Phase.Moved,.6,start+up*.0009f);
            var partial = Now;
            Assert.That(partial.Parts.Single().Path,Is.InRange(.001,.999));
            var heldGrip = Grip(partial.Parts.Single());
            var matrix = body.Renderer.localToWorldMatrix;
            foreach (bool low in new[]{true,false})
            {
                loop.SetLowDetail(low);
                Assert.AreSame(partial,Now);
                Assert.AreEqual(matrix,body.Renderer.localToWorldMatrix);
                Assert.AreEqual(heldGrip,Grip(Now.Parts.Single()));
            }
            Touch(Phase.Moved,.72,start+up*.002f);
            Show(1.48);
            Assert.AreEqual(Owner.Jaws,Now.Parts.Single().Owner,driver.Tweezers.LastRejection);
            Assert.AreEqual(1,Now.Score);
            Touch(Phase.Ended,1.5,start+up*.002f);
            var landing = loop.Session.ScheduledLandings.Single();
            Assert.AreEqual(key,landing.Key);
            Show(landing.At);
            Assert.AreEqual(Owner.Landed,Now.Parts.Single().Owner);
            Assert.AreEqual(key,Now.Landings.Single().Key);
            Assert.AreSame(body,loop.Parts.Bodies.Single());
            Assert.IsTrue(body.Renderer.enabled);
            Assert.IsEmpty(Now.SplitAfter);
            Assert.AreEqual(1,Now.Score);
        }

        [Test]
        public void BothBundleVariantsCanCoexistThroughDetailChange()
        {
            Open(single,true);
            var snapshot = Now;
            var transforms = loop.Parts.Bodies.ToDictionary(b=>b.State.Key,b=>b.Renderer.localToWorldMatrix);
            CollectionAssert.AreEquivalent(new[]{(4,0),(7,0),(7,1)},Now.Parts.Select(p=>(p.Key.Id,p.Key.Part)));
            Assert.AreEqual(1,Site.Shape.Groups.Count);
            Assert.AreEqual(2,loop.Site(7).Shape.Groups.Count);
            foreach (bool low in new[]{false,true,false})
            {
                loop.SetLowDetail(low);
                Assert.AreSame(snapshot,Now);
                Assert.AreEqual(3,loop.Parts.Bodies.Count());
                foreach (var part in Now.Parts)
                {
                    var b = loop.Parts.Bodies.Single(b=>b.State.Key.Equals(part.Key));
                    Assert.AreEqual(transforms[part.Key],b.Renderer.localToWorldMatrix);
                    var grip = Grip(part);
                    var reference = catalog.Grips(8).Single(g=>g.Part==part.Key.Part);
                    Assert.Less(Vector3.Distance(reference.Left,grip.Left),1e-8f);
                    Assert.Less(Vector3.Distance(reference.Right,grip.Right),1e-8f);
                    var points = b.Mesh.vertices;
                    Assert.Less(points.Min(v=>Vector3.Distance(v,grip.Left)),1e-8f);
                    Assert.Less(points.Min(v=>Vector3.Distance(v,grip.Right)),1e-8f);
                }
            }
        }

        [Test]
        public void SimultaneousReleaseLeavesBothSectorsJoined()
        {
            var site = new SkinSite(catalog,loop.Control(25),1,8,4,approved:pair);
            var session = LoopSession.CreateParts(new SessionTarget(4,8,"forehead",2,pair));
            using var parts = new SkinParts(loop,catalog,site);
            // Equalize travel using K5 traction while keeping both approved durations.
            Pull(session,0,traction:.8125);
            Pull(session,1);
            session.Timeline.Flush(.4);
            parts.Restore(session.Current);
            Assert.AreEqual(2,session.Current.Mounts.Count);
            Assert.AreEqual(1,session.Score);
            Assert.IsEmpty(session.Current.SplitAfter);
            var sectors = parts.Bodies.ToArray();
            Assert.Greater(sectors[0].Mesh.vertices.Intersect(sectors[1].Mesh.vertices).Count(),6);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void TwoGroupBundleStillSplits(int first)
        {
            var site = new SkinSite(catalog,loop.Control(25),1,8,4,approved:pair);
            var session = LoopSession.CreateParts(new SessionTarget(4,8,"forehead",2,pair));
            using var parts = new SkinParts(loop,catalog,site);
            Pull(session,first);
            session.Timeline.Flush(.5);
            parts.Restore(session.Current);
            Assert.AreEqual(0,session.Current.SplitAfter.Single().Part);
            Assert.AreEqual(first,session.Current.Mounts.Single().Key.Part);
            Assert.Zero(session.Score);
            var residue = parts.Bodies.Single(b=>b.Renderer.enabled);
            Assert.AreEqual(1-first,residue.State.Key.Part);
            Assert.IsTrue(residue.State.Linked);
            Assert.Greater(residue.Mesh.bounds.max.z,.0001f);
            Pull(session,1-first,.6);
            session.Timeline.Flush(1.1);
            parts.Restore(session.Current);
            Assert.AreEqual(2,session.Current.Mounts.Count);
            Assert.IsFalse(parts.Bodies.Any(b=>b.Renderer.enabled));
            Assert.AreEqual(1,session.Score);
        }
    }
}
#endif
