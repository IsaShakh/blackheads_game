#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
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
    public sealed class SkinPartsTests
    {
        const string Folder = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            Assert.IsEmpty(loop.Session.Current.Parts);
        }

        SkinCatalog Catalog() => new(AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"SkinShapes.json"),
            loop.Character.MeshVersion,loop.Rest.sharedMesh);

        [Test]
        public void ExportHasAllTwelveKinds()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"SkinShapes.json");
            Assert.IsNotNull(asset);
            var catalog = Catalog();
            var forms = catalog.Shapes();
            CollectionAssert.AreEqual(Enumerable.Range(1,10),forms.Select(s => (int)s.Kind));
            Assert.AreEqual(.0008,forms[0].MouthDiameterMeters,1e-10);
            Assert.IsFalse(forms[0].CanScrapeFromRest);
            Assert.Less(catalog[2].radiusM,.001);
            Assert.GreaterOrEqual(catalog[3].radiusM,.001);
            Assert.AreEqual(.4,forms[7].Groups[0].Share,1e-9);
            Assert.AreEqual(.6,forms[7].Groups[1].Share,1e-9);
            for (int k = 1; k <= 10; k++)
            {
                var outline = catalog.Landing(k);
                Assert.That(outline.Count,Is.GreaterThanOrEqualTo(3));
                Assert.That(outline.Max(p => p.magnitude),Is.LessThanOrEqualTo(catalog.LandingRadius(k)+1e-8f));
                if (k is not (4 or 5 or 9)) Assert.IsNotEmpty(catalog.Grips(k));
                foreach (var g in catalog.Grips(k)) Assert.Greater(Vector3.Distance(g.Left,g.Right),0);
            }
            Assert.IsEmpty(catalog.Landing(11));
            Assert.IsEmpty(catalog.Landing(12));
            Assert.Throws<System.IO.InvalidDataException>(() => new SkinCatalog(asset,"stale",loop.Rest.sharedMesh));
        }

        // Synthetic K4/K5 timeline only. No Placement, scene target, input driver or mechanics camera is changed.
        static LoopSession Start(SkinCatalog catalog, int kind)
        {
            var profile = catalog.Profile(kind);
            return kind > 10 ? LoopSession.CreateParts() :
                LoopSession.CreateParts(new SessionTarget(18,(byte)kind,"nose",profile.Groups?.Count ?? 1,profile));
        }

        static Drive LoadPart(PartKey key, int kind) => kind switch
        {
            7 => new Drive(key,ToolCode.Tweezers,t:1,c:1,distanceM:.002,intervalSeconds:.6,distanceAfterBM:.004),
            8 or 10 => new Drive(key,ToolCode.Tweezers,t:1,c:1,freeCorner:true),
            9 => new Drive(key,ToolCode.Loop,p:1,c:1,bend:new System.Numerics.Vector3(.00055f,.00014f,0)),
            _ => new Drive(key,kind is 1 or 2 or 4 ? ToolCode.Loop : ToolCode.Fingers,p:1)
        };

        static readonly double[] Stop = {0,.48,.45,.45,.50,.70,.60,.30,.15,.80,.20};
        static readonly double[] Limit = {0,.73,.70,1.25,.80,.80,.80,.60,.30,1.20,.40};

        static IEnumerable<(string Name,Snapshot Current)> Motion(SkinCatalog catalog, int kind)
        {
            var s = Start(catalog,kind);
            yield return ("rest",s.Current);
            var key = s.Current.Parts[0].Key;
            var input = LoadPart(key,kind);
            var clock = s.Timeline;
            clock.Push(0,new Drive(key,ToolCode.VidalNeedle,action:ActionKind.Load));
            clock.Flush(.05);
            yield return ("refusal",s.Current);
            if (kind is 2 or 3)
            {
                clock.Push(.06,new Drive(key,ToolCode.VidalNeedle,action:ActionKind.Confirm));
                clock.Flush(.07);
                yield return ("access",s.Current);
            }
            clock.Push(.1,input);
            clock.Flush(.1+Stop[kind]*.65);
            yield return ("load",s.Current);
            clock.Flush(.1+Stop[kind]);
            yield return ("partial",s.Current);
            clock.Push(.100000001+Stop[kind],new Drive(key,input.Tool,action:ActionKind.Release));
            clock.Flush(1);
            yield return ("stop",s.Current);
            clock.Push(1.1,input);
            clock.Flush(1.1+(kind switch { 3=>.15, 4=>.32, 5=>.05, 6=>.27, 9=>.2, _=>.09 }));
            yield return ("resume",s.Current);
            if (kind == 3)
            {
                clock.Flush(1.6);
                yield return ("slopes",s.Current);
            }
            clock.Flush(3);
            if (kind == 8)
            {
                yield return ("split",s.Current);
                clock.Push(3.1,LoadPart(s.Current.Parts[1].Key,8));
                clock.Flush(3.3);
                yield return ("last-group",s.Current);
                clock.Flush(4);
            }
            yield return ("free",s.Current);
        }

        static LoopSession AtLimit(SkinCatalog catalog, int kind)
        {
            var s = Start(catalog,kind);
            var key = s.Current.Parts[0].Key;
            if (kind is 2 or 3)
                s.Timeline.Push(0,new Drive(key,ToolCode.VidalNeedle,action:ActionKind.Confirm));
            s.Timeline.Push(0,LoadPart(key,kind));
            s.Timeline.Flush(2,cancelAt:Limit[kind]);
            return s;
        }

        [Test]
        public void OneVisibleBodyPerPart()
        {
            var catalog = Catalog();
            var rest = loop.Rest.sharedMesh;
            int duplicateWalls = 0, duplicateBodies = 0, invertedFaces = 0;
            for (int k = 1; k <= 12; ++k)
            {
                var site = new SkinSite(catalog,loop.Control(2),1,k,k <= 10 ? 18 : 0);
                using var parts = new SkinParts(loop,catalog,site);
                var snapshots = k > 10 ? new[] { loop.Session.Current } :
                    Motion(catalog,k).Select(p => p.Current).Append(AtLimit(catalog,k).Current).ToArray();
                foreach (var snapshot in snapshots)
                {
                    parts.Restore(snapshot);
                    parts.Restore(snapshot);
                    Assert.AreSame(rest,loop.Rest.sharedMesh);
                    var bodies = parts.Bodies.ToArray();
                    CollectionAssert.AreEquivalent(snapshot.Parts.Select(p => p.Key),bodies.Select(b => b.State.Key),
                        $"Missing renderer for {k} at {snapshot.At}");
                    var live = bodies.Where(b => b.Renderer.enabled && b.Renderer.gameObject.activeInHierarchy).ToArray();
                    duplicateBodies += live.Length-live.Select(b => b.State.Key).Distinct().Count();
                    duplicateBodies += live.Length-live.Select(b => b.Renderer.GetInstanceID()).Distinct().Count();
                    foreach (var body in bodies)
                    {
                        var state = snapshot.Parts.Single(p => p.Key.Equals(body.State.Key));
                        Assert.AreEqual(state,body.State);
                        if (k is 1 or 7 or 8 or 10 || state.Path > 0)
                            Assert.IsTrue(body.Renderer.enabled,$"{k} {state.Phase} {state.Owner}");
                        if (!body.Renderer.enabled) continue;
                        var mesh = body.Renderer.GetComponent<MeshFilter>().sharedMesh;
                        Assert.Greater(mesh.vertexCount,2);
                        invertedFaces += Inversions(mesh);
                    }
                    var layers = loop.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled &&
                        r.sharedMaterial == loop.Skin).ToArray();
                    Assert.IsNotEmpty(layers);
                    duplicateWalls += layers.Length-1;
                }
            }
            Assert.That((duplicateWalls,duplicateBodies,invertedFaces),Is.EqualTo((0,0,0)));
        }

        static int Inversions(Mesh mesh)
        {
            var v = mesh.vertices;
            var n = mesh.normals;
            var t = mesh.triangles;
            Assert.AreEqual(v.Length,n.Length);
            Assert.IsTrue(v.All(p => p.sqrMagnitude < .01f));
            Assert.Greater(t.Length,0);
            int inverted = 0;
            for (int i = 0; i < t.Length; i+=3)
            {
                int a=t[i], b=t[i+1], c=t[i+2];
                var cross = Vector3.Cross(v[b]-v[a],v[c]-v[a]);
                var normal = n[a]+n[b]+n[c];
                if (Vector3.Dot(cross,normal) < -1e-5f*cross.magnitude*normal.magnitude) ++inverted;
            }
            return inverted;
        }

        [TestCase(1,ResidueKind.Pore)]
        [TestCase(2,ResidueKind.ShallowDepression)]
        [TestCase(3,ResidueKind.ShallowDepression)]
        [TestCase(4,ResidueKind.Pinpoint)]
        [TestCase(5,ResidueKind.Swelling)]
        [TestCase(6,ResidueKind.Funnel)]
        [TestCase(7,ResidueKind.HairMouth)]
        [TestCase(8,ResidueKind.Pore)]
        [TestCase(9,ResidueKind.FaintFill)]
        [TestCase(10,ResidueKind.Texture)]
        public void RetainedMotion(int kind, ResidueKind residue)
        {
            var catalog = Catalog();
            var frames = Motion(catalog,kind).ToDictionary(p => p.Name,p => p.Current);
            PartState State(string name) => frames[name].Parts[0];
            var stop = State("stop");
            Assert.AreEqual(State("rest"),State("refusal"));
            Assert.IsTrue(stop.Linked);
            Assert.AreEqual(State("partial").Path,stop.Path,1e-8);
            Assert.AreEqual(State("partial").Volume,stop.Volume,1e-8);
            Assert.That(frames["free"].Parts.All(p => p.Residue == residue && !p.Linked));
            Assert.AreEqual(1,frames["free"].Score);
            var limit = AtLimit(catalog,kind);
            Assert.IsTrue(limit.Current.Parts[0].LimitPending && limit.Current.Parts[0].Linked);
            var site = new SkinSite(catalog,loop.Control(2),1,kind,18);
            using var parts = new SkinParts(loop,catalog,site);
            Mesh Body() => parts.Bodies.First().Renderer.GetComponent<MeshFilter>().sharedMesh;
            parts.Restore(frames["stop"]);
            Assert.IsNotEmpty(parts.Bodies);
            var renderer = parts.Bodies.First().Renderer;
            Assert.IsTrue(renderer.enabled);
            var vertices = Body().vertices;
            var bounds = Body().bounds;
            Assert.Greater(bounds.size.sqrMagnitude,1e-10f);
            var position = renderer.transform.localPosition;
            parts.SetLowDetail(true);
            parts.Restore(frames["stop"]);
            Assert.AreEqual(position,renderer.transform.localPosition);
            Assert.AreEqual(stop,parts.Bodies.First().State);
            parts.SetLowDetail(false);
            parts.Restore(frames["stop"]);
            CollectionAssert.AreEqual(vertices,Body().vertices);
            switch (kind)
            {
                case 1:
                    Assert.AreEqual(.425,stop.Volume,1e-8);
                    Assert.Greater(bounds.max.z,.00030f);
                    Assert.Greater(Body().colors.Max(c => c.r)-Body().colors.Min(c => c.r),.05f);
                    var sample = parts.BladeProfile(stop,site.Shape,Vector3.right);
                    Assert.AreEqual(.000425f,sample.HeightM,1e-7);
                    Assert.Greater(sample.ClearanceM,.00010f);
                    Assert.Greater(sample.RadiusM,.00015f);
                    break;
                case 2:
                case 3:
                    Assert.IsTrue(State("access").AccessB);
                    Assert.AreEqual(0,State("access").Path);
                    if (kind == 3)
                    {
                        Assert.AreEqual(.5,State("resume").Path,1e-8);
                        Assert.IsTrue(State("slopes").ShoulderPassed);
                    }
                    break;
                case 4:
                    Assert.That(bounds.extents.x,Is.EqualTo(.0003f).Within(.00001f));
                    Assert.That(bounds.extents.y,Is.EqualTo(.0002f).Within(.00001f));
                    Assert.That(bounds.extents.z,Is.EqualTo(.0004f).Within(.00001f));
                    break;
                case 5:
                    Assert.AreEqual(.875,stop.Volume,1e-8);
                    var fractions = MassMotion.DropFractions(stop,site.Shape);
                    Assert.AreEqual(.125,fractions.Bridge,1e-8);
                    Assert.That(Volume(Body())/site.Data.volumeM3,Is.EqualTo(1).Within(.06));
                    break;
                case 6:
                    Assert.AreEqual(.00075,MassMotion.FunnelRemainingM(stop,site.Shape),1e-9);
                    Assert.Greater(bounds.size.x,.001f);
                    break;
                case 7:
                    Assert.AreEqual(.001,stop.EndBM,1e-10);
                    Assert.AreEqual(0,stop.EndAM);
                    Assert.AreEqual(.003,Arc(vertices),.000005);
                    break;
                case 8:
                    Assert.IsNotEmpty(frames["split"].SplitAfter);
                    Assert.IsTrue(frames["split"].Parts[1].Linked);
                    Assert.AreEqual(0,frames["split"].Score);
                    break;
                case 9:
                    Assert.AreEqual(.5,stop.Neck,1e-8);
                    Assert.Greater(bounds.size.x,.0005f);
                    break;
                case 10:
                    Assert.AreEqual(.5,stop.Path,1e-8);
                    Assert.Greater(bounds.size.z,.00005f);
                    Assert.IsTrue(Body().normals.Any(n => n.z < -.3f));
                    Assert.IsTrue(Body().normals.Any(n => n.z > .3f));
                    break;
            }
            parts.Restore(limit.Current);
            Assert.IsTrue(parts.Bodies.First().State.LimitPending);
            Assert.IsTrue(parts.Bodies.First().Renderer.enabled);
            parts.Restore(frames["free"]);
            Assert.AreEqual(residue,parts.Bodies.First().State.Residue);
            if (kind == 7) Assert.AreEqual(.005,Arc(Body().vertices),.000005);
            if (kind == 10) Assert.AreEqual(0,Relief(parts,site).sqrMagnitude,1e-14);
            else Assert.Greater(Relief(parts,site).sqrMagnitude,1e-14,$"Missing residue {kind}");
        }

        static double Volume(Mesh mesh)
        {
            var v = mesh.vertices;
            var t = mesh.triangles;
            double sum = 0;
            for (int i = 0; i < t.Length; i+=3)
                sum += Vector3.Dot(v[t[i]],Vector3.Cross(v[t[i+1]],v[t[i+2]]));
            return System.Math.Abs(sum/6);
        }

        static float Arc(Vector3[] vertices)
        {
            float sum = 0;
            var prev = Vector3.zero;
            for (int i = 0; i <= 32; ++i)
            {
                var center = Vector3.zero;
                for (int j = 0; j < 8; ++j) center += vertices[i*8+j]/8;
                if (i > 0) sum += Vector3.Distance(center,prev);
                prev = center;
            }
            return sum;
        }

        static Vector2 Relief(SkinParts parts,SkinSite site)
        {
            var mesh = parts.Surface;
            var verts = mesh.vertices;
            var result = Vector2.zero;
            for (int i = 0; i < verts.Length; i++)
            {
                if ((parts.RestPoints[i]-site.Position).sqrMagnitude > .000009f) continue;
                float z = Vector3.Dot(verts[i]-parts.RestPoints[i],site.Normal);
                result = new Vector2(Mathf.Min(result.x,z),Mathf.Max(result.y,z));
            }
            return result;
        }

        [TestCase(4)]
        [TestCase(9)]
        [TestCase(10)]
        [TestCase(11)]
        [TestCase(12)]
        public void BackgroundHasNoKeyAndRecovers(int kind)
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,kind,0);
            using var parts = new SkinParts(loop,catalog,site);
            var empty = loop.Session.Current;
            parts.Restore(empty);
            Assert.IsNotNull(parts.Surface);
            var original = Relief(parts,site);
            Assert.IsEmpty(parts.Bodies);
            Assert.AreEqual(0,empty.Score);
            if (kind >= 9)
            {
                var pose = FragmentMotion.Surface((byte)kind,default,1,1,1,.1,.2);
                parts.SetSurface(1,(byte)kind,pose);
                parts.Restore(empty);
                if (kind is 11 or 12) Assert.AreNotEqual(original,Relief(parts,site));
                parts.SetSurface(1,(byte)kind,FragmentMotion.Surface((byte)kind,pose,0,0,10,.1,.2));
                parts.Restore(empty);
                Assert.AreEqual(original,Relief(parts,site));
            }
            Assert.AreSame(empty,loop.Session.Current);
        }

        [TestCase(1)]
        [TestCase(8)]
        [TestCase(9)]
        public void OneMouthUnderSharedWall(int kind)
        {
            var catalog = Catalog();
            var here = loop.Control(2);
            var site = new SkinSite(catalog,here,1,kind,18);
            var wall = new SkinSite(catalog,here,1,11,0);
            var end = Motion(catalog,kind).Last().Current;
            using var parts = new SkinParts(loop,catalog,wall,site);
            parts.Restore(end);
            var channel = new List<Vector4>();
            parts.Surface.GetUVs(3,channel);
            Assert.AreEqual(parts.Surface.vertexCount,channel.Count);
            Assert.Greater(channel.Max(v => v.x),0);
            var depth = Relief(parts,wall);
            Assert.Less(depth.x,0);
            Assert.GreaterOrEqual(depth.x,-(float)wall.Data.wallDepthM-1e-6f);
            parts.SetSurface(1,11,FragmentMotion.Surface(11,default,1,0,1,.1,.1));
            parts.Restore(end);
            Assert.Greater(Relief(parts,wall).x,depth.x);
            Assert.AreEqual(1,end.Score);
        }

        [Test]
        public void FlatPigmentBesideDropNeverAddsHeight()
        {
            var catalog = Catalog();
            var here = loop.Control(2);
            var flat = new SkinSite(catalog,here,2,12,0,true);
            var drop = new SkinSite(catalog,loop.Control(21),1,5,18);
            using var parts = new SkinParts(loop,catalog,drop,flat);
            foreach (var frame in Motion(catalog,5))
            {
                parts.SetSurface(2,12,FragmentMotion.Surface(12,default,1,1,1,.1,.1));
                parts.Restore(frame.Current);
                Assert.AreEqual(Vector2.zero,Relief(parts,flat));
                Assert.AreEqual(1,parts.Bodies.Count());
            }
        }

        sealed class BladeProbe : IPathProbe
        {
            public bool Replay(in RouteStep step,in PartState part,Snapshot state,out Drive drive,out Mount? mount)
            {
                drive = new Drive(part.Key,ToolCode.Spatula,action:ActionKind.Cross,centerCrossed:true);
                mount = new Mount(part.Key,7,default,System.Numerics.Quaternion.Identity);
                return step.Tool == ToolCode.Spatula && part.Linked && state.Score == 0;
            }
        }

        [Test]
        public void OnlyRouteApprovedGeometryCanBind()
        {
            var catalog = Catalog();
            var source = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Folder+"ToolsProfile.asset");
            var point = loop.Control(2);
            var anchor = new Anchor(point.Triangle,point.Weights);
            var support = loop.Layout.Support.SupportHash;
            var center = point.Position;
            var edge = Vector3.Cross(point.Normal,Vector3.up).normalized*.00112f;
            var along = Vector3.Cross(edge,point.Normal)*.08f;
            var area = new Footprint(anchor,new[] {new[] {center+edge+along,center+edge-along,
                center-edge-along,center-edge+along}},.00020f);
            var route = new Route(4,new RouteStep(ToolCode.Spatula,0,1,loop.Camera,area));
            var site = new Placement(4,"nose",anchor,3,.0004f,support,catalog.Shapes()[0],route);
            var wall = new Placement(11,"nose",anchor,3,.00056f,support);
            var limits = new ScrapeLimits(support,.0008,.001,.5);
            var router = new GestureRouter();
            var probe = new BladeProbe();
            Validation Open(Placement[] sites, ScrapeLimits gate, out SkinParts skin) =>
                SkinParts.TryCreate(loop,catalog,source,router,sites,gate,0,probe,out skin);
            Assert.IsFalse(Open(new[]{site},default,out var denied).Valid);
            Assert.IsNull(denied);
            Assert.IsFalse(Open(new[]{site,wall,wall},limits,out _).Valid);
            var result = Open(new[]{site,wall},limits,out var shown);
            Assert.IsTrue(result.Valid,result.Reason);
            using (shown)
            {
                var current = shown.Session.Loop.Current;
                Assert.AreEqual(1,current.Parts.Count);
                Assert.IsTrue(shown.Session.Loop.ShapeFor(4).CanScrapeFromRest);
                shown.Restore(current);
                Assert.IsTrue(shown.Bodies.Single().Renderer.enabled);
                Assert.IsEmpty(loop.Session.Current.Parts);
            }
        }
    }
}
#endif
