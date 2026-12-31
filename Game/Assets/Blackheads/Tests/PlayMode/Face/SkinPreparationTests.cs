#if UNITY_EDITOR
using System.Collections;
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

namespace Blackheads.Tests
{
    public sealed class SkinPreparationTests : IPathProbe
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;
        SkinCatalog catalog;
        CharacterProfile profile;
        Placement[] sites;
        ScrapeLimits limits;
        int replays;

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset");
            catalog = new SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"SkinShapes.json"),
                loop.Character.MeshVersion,loop.Rest.sharedMesh);
            var point = loop.Control(2);
            var anchor = new Anchor(point.Triangle,point.Weights);
            var support = loop.Layout.Support.SupportHash;
            var center = point.Position;
            var edge = Vector3.Cross(point.Normal,Vector3.up).normalized*.00112f;
            var along = Vector3.Cross(edge,point.Normal)*.08f;
            var area = new Footprint(anchor,new[] {new[] {center+edge+along,center+edge-along,
                center-edge-along,center-edge+along}},.00020f);
            var route = new Route(4,new RouteStep(ToolCode.Spatula,0,1,loop.Camera,area));
            sites = new[] {new Placement(4,"nose",anchor,3,.0004f,support,catalog.Profile(1),route),
                new Placement(11,"nose",anchor,3,.00056f,support)};
            limits = new ScrapeLimits(support,.0008,.001,.5);
        }

        // A controlled K7 fixture, independent of the candidate's visual resources.
        public bool Replay(in RouteStep step,in PartState part,Snapshot state,out Drive drive,out Mount? mount)
        {
            ++replays;
            drive = new Drive(part.Key,ToolCode.Spatula,action:ActionKind.Cross,centerCrossed:true);
            mount = new Mount(part.Key,7,default,System.Numerics.Quaternion.Identity);
            return step.Tool == ToolCode.Spatula && part.Linked && state.Score == 0;
        }

        CharacterSession Candidate(Placement[] placements)
        {
            CharacterSession next = null;
            var result = profile.TryStart(loop.Rest,new GestureRouter(),placements,limits,0,this,ref next);
            Assert.IsTrue(result.Valid,result.Reason);
            return next;
        }

        SkinParts Prepare(CharacterSession session,Placement[] placements) =>
            SkinParts.Prepare(loop,catalog,session,placements);

        MeshFilter Fibres() => loop.GetComponentsInChildren<MeshRenderer>()
            .Single(r => r.enabled && r.sharedMaterial && r.sharedMaterial.shader.name == "Blackheads/Vellus")
            .GetComponent<MeshFilter>();

        SkinParts Geometry(SkinSite[] layout,Snapshot current) =>
            SkinParts.PrepareGeometry(loop,catalog,layout,current);

        Object[] ResourcesForLayout()
        {
            var name = Fibres().sharedMesh.name;
            return Resources.FindObjectsOfTypeAll<Mesh>().Where(m => m.name.StartsWith("Skin ") ||
                m.name == loop.Display.name || m.name.StartsWith(name)).Cast<Object>()
            .Concat(Resources.FindObjectsOfTypeAll<Material>().Where(m => m.shader == loop.Skin.shader))
            .Concat(Resources.FindObjectsOfTypeAll<Texture2D>().Where(t => t.name == "Vidal response"))
            .Concat(Resources.FindObjectsOfTypeAll<GameObject>().Where(o => o.name.StartsWith("Skin "))).ToArray();
        }

        [Test]
        public void FieldMatchesFullScanAtPatchEdgesAndAcrossLongStrands()
        {
            // Different orientations, both sides of x=0, plus overlapping ranges on the nose.
            int[] controls = { 2, 2, 25, 52, 57, 17 };
            int[] kinds = { 1, 8, 7, 3, 10, 4 };
            var layout = controls.Select((id,i) => new SkinSite(catalog,loop.Control(id),i,kinds[i],i+1)).ToArray();
            var patches = layout.Select((s,i) => new SkinPatch(layout,i,-1)).ToArray();
            var points = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var strips = new System.Collections.Generic.List<Vector3>();
            foreach (var patch in patches)
            {
                var s = patch.Site;
                foreach (float offset in new[] { -1.01f,-1f,-.99f,0f,.99f,1f,1.01f })
                {
                    points.Add(s.Position+s.Right*(offset*patch.Range));
                    normals.Add(s.Normal);
                }
                // Root and tip outside the opening. The second segment crosses it.
                var d = s.Down*.006f;
                foreach (var p in new[] { s.Position-2*d,s.Position-d,s.Position+d })
                {
                    strips.Add(p);
                    strips.Add(p);
                }
            }

            var display = new Mesh { vertices=points.ToArray(), normals=normals.ToArray() };
            var hair = new Mesh { vertices=strips.ToArray(), uv=new Vector2[strips.Count] };
            var filter = new GameObject("Test strands").AddComponent<MeshFilter>();
            try
            {
                using var field = new SkinField(display,filter,hair,loop.Skin,
                    Fibres().GetComponent<MeshRenderer>().sharedMaterial,layout);
                field.Activate();
                for (int i=0;i<points.Count;i++)
                {
                    bool expected = patches.Any(p =>
                    {
                        var local = p.Local(points[i]);
                        return Vector3.Dot(normals[i],p.Normal) >= .7f &&
                            Mathf.Abs(local.z) <= .00018f+p.Range*.22f &&
                            local.sqrMagnitude <= p.Range*p.Range;
                    });
                    Assert.AreEqual(expected,field.Affected(i),$"vertex {i}");
                }
                var uv = filter.sharedMesh.uv;
                for (int i=0;i<strips.Count;i+=6)
                {
                    float expected = patches.Min(p => Mathf.Min(
                        p.Coverage(p.Local(strips[i]),p.Local(strips[i+2])),
                        p.Coverage(p.Local(strips[i+2]),p.Local(strips[i+4]))));
                    Assert.Less(expected,1f);
                    for (int j=i;j<i+6;j++) Assert.AreEqual(expected,uv[j].y,$"strand {j}");
                }
            }
            finally
            {
                Object.Destroy(display);
                Object.Destroy(hair);
                Object.Destroy(filter.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator RejectedSnapshotReleasesSkinFuzzDomeAndBackground()
        {
            var layout = new[] {new SkinSite(catalog,loop.Control(2),1,2,4),
                new SkinSite(catalog,loop.Control(3),2,10,0)};
            var before = ResourcesForLayout();
            var filter = loop.SkinFilter();
            var display = filter.sharedMesh;
            var fibres = Fibres();
            var fuzz = fibres.sharedMesh;
            var mode = loop.Skin.GetFloat("_Part");
            Assert.Throws<InvalidDataException>(() => Geometry(layout,loop.Session.Current));
            var allocated = ResourcesForLayout().Except(before).ToArray();
            yield return null;
            CollectionAssert.IsEmpty(allocated.Where(o => o).Select(o => o.name));
            Assert.AreSame(display,filter.sharedMesh);
            Assert.AreSame(fuzz,fibres.sharedMesh);
            Assert.AreEqual(mode,loop.Skin.GetFloat("_Part"));
        }

        [UnityTest]
        public IEnumerator CancelledGeometryReleasesOnlyItsOwnResources()
        {
            var layout = new[] {new SkinSite(catalog,loop.Control(2),1,2,4),
                new SkinSite(catalog,loop.Control(3),2,10,0)};
            var snapshot = LoopSession.CreateParts(new SessionTarget(4,2,"nose",1,catalog.Profile(2))).Current;
            var response = loop.Skin.GetTexture("_VidalResponse");
            var before = ResourcesForLayout();
            using var keep = Geometry(layout,snapshot);
            var retained = ResourcesForLayout();
            var drop = Geometry(layout,snapshot);
            var allocated = ResourcesForLayout().Except(retained).ToArray();
            Assert.IsTrue(allocated.Any(o => o.name == "Vidal response"));
            Assert.IsTrue(allocated.OfType<GameObject>().All(o => !o.activeInHierarchy));
            drop.Dispose();
            drop.Dispose();
            yield return null;
            CollectionAssert.IsEmpty(allocated.Where(o => o).Select(o => o.name));
            Assert.AreSame(response,loop.Skin.GetTexture("_VidalResponse"));
            Assert.IsTrue(keep.Surface && keep.Material && keep.Bodies.Single().Renderer);
            Assert.IsTrue(retained.Except(before).Any(o => o && o.name == "Vidal response"));
        }

        [Test]
        public void MissingRestMeshRefusesBeforeReplacingDisplay()
        {
            var session = Candidate(sites);
            var filter = loop.SkinFilter();
            var mesh = loop.Rest.sharedMesh;
            try
            {
                loop.Rest.sharedMesh = null;
                Assert.Throws<InvalidDataException>(() => Prepare(session,sites));
                Assert.AreSame(loop.Display,filter.sharedMesh);
            }
            finally { loop.Rest.sharedMesh = mesh; }
        }

        [Test]
        public void ActivationUsesOriginalFibresAndKeepsBackground()
        {
            var background = new[] {new Placement(10,"nose",sites[0].Anchor,99,.00045f,sites[0].SupportHash)};
            var session = Candidate(background);
            var filter = loop.SkinFilter();
            var fibres = Fibres();
            var original = fibres.sharedMesh;
            var mode = loop.Skin.GetFloat("_Part");
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,sites,limits,0,this),loop.ProfileError);
            var live = fibres.sharedMesh;
            Assert.AreNotSame(original,live);
            var moved = live.vertices;
            moved[0] += Vector3.up;
            live.vertices = moved;
            using (var next = Prepare(session,background))
            {
                Assert.IsEmpty(next.Bodies);
                Assert.AreEqual(1,next.PatchCount);
                Assert.AreSame(live,fibres.sharedMesh);
                Assert.IsTrue(loop.TryOpenTools(profile),loop.ProfileError);
                Assert.AreSame(original,fibres.sharedMesh);
                next.Activate();
                Assert.AreSame(next.Surface,filter.sharedMesh);
                Assert.AreNotSame(original,fibres.sharedMesh);
                Assert.Less(Vector3.Distance(original.vertices[0],fibres.sharedMesh.vertices[0]),.001f);
                Assert.AreEqual(7,loop.Skin.GetFloat("_Part"));
                var flake = loop.GetComponentsInChildren<MeshRenderer>()
                    .Single(r => r.enabled && r.name == "Skin background 99");
                Assert.Positive(flake.GetComponent<MeshFilter>().sharedMesh.vertexCount);
            }
            Assert.AreSame(loop.Display,filter.sharedMesh);
            Assert.AreSame(original,fibres.sharedMesh);
            Assert.AreEqual(mode,loop.Skin.GetFloat("_Part"));
        }

        [Test]
        public void PrepareLeavesEmptyStageUntouched()
        {
            var session = Candidate(sites);
            int attempts = replays;
            var filter = loop.SkinFilter();
            var display = filter.sharedMesh;
            var mode = loop.Skin.GetFloat("_Part");
            var snapshot = loop.Session.Current;
            using var parts = Prepare(session,sites);
            Assert.AreSame(display,filter.sharedMesh);
            Assert.AreEqual(mode,loop.Skin.GetFloat("_Part"));
            Assert.AreSame(snapshot,loop.Session.Current);
            Assert.AreSame(session,parts.Session);
            Assert.AreEqual(attempts,replays);
            var carriers = new CarrierSlots(loop,parts,sites);
            var body = parts.Bodies.Single();
            Assert.AreSame(body.Site,carriers.Site(4));
            Assert.AreEqual(.0004f,carriers.Radius(4));
            Assert.AreEqual(session.Loop.Current.Parts.Single(),body.State);
            Assert.IsTrue(body.Site.Shape.CanScrapeFromRest);
            Assert.IsFalse(body.Renderer.gameObject.activeInHierarchy);
            Assert.Positive(body.Mesh.vertexCount);
        }

        [Test]
        public void PreparePreservesLiveF3AndStartsWithoutContact()
        {
            var session = Candidate(sites);
            Assert.IsTrue(loop.TryOpenTools(profile,catalog,sites,limits,0,this),loop.ProfileError);
            var live = loop.Parts;
            var filters = loop.GetComponentsInChildren<MeshFilter>(true);
            var meshes = filters.Select(f => f.sharedMesh).ToArray();
            var contact = new Vector4(.001f,.002f,.003f,.85f);
            loop.Skin.SetVector("_Contact",contact);
            live.Restore(loop.Session.Current);
            using (var next = Prepare(session,sites))
            {
                Assert.AreNotSame(next.Surface,live.Surface);
                Assert.AreSame(session,next.Session);
                Assert.AreEqual(Vector4.zero,next.Material.GetVector("_Contact"));
                Assert.AreEqual(contact,live.Material.GetVector("_Contact"));
                Assert.IsFalse(next.Bodies.Single().Renderer.gameObject.activeInHierarchy);
                Assert.AreSame(live,loop.Parts);
                CollectionAssert.AreEqual(filters,loop.GetComponentsInChildren<MeshFilter>(true));
                CollectionAssert.AreEqual(meshes,filters.Select(f => f.sharedMesh));
            }
            CollectionAssert.AreEqual(meshes,filters.Select(f => f.sharedMesh));
            Assert.AreEqual(contact,loop.Skin.GetVector("_Contact"));
            Assert.AreEqual(7,loop.Skin.GetFloat("_Part"));
        }
    }
}
#endif
