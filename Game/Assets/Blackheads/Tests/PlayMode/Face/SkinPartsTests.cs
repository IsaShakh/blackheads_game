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
            9 => new Drive(key,ToolCode.Loop,p:1,c:1,bend:new System.Numerics.Vector3(.00030f,.00068f,0)),
            _ => new Drive(key,kind is 1 or 2 or 4 ? ToolCode.Loop : ToolCode.Fingers,p:1)
        };

        static readonly double[] Stop = {0,.48,.45,.45,.50,.70,.60,.30,.15,.80,.15};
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
            clock.Flush(.1+Stop[kind]-1e-9);
            yield return ("partial",s.Current);
            clock.Push(.1+Stop[kind],new Drive(key,input.Tool,action:ActionKind.Release));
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
                    duplicateWalls += layers.Length-1 + Mathf.Max(0,parts.PatchCount-1);
                    Assert.AreEqual(1,parts.PatchCount);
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
            Assert.AreEqual(1,parts.PatchCount);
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

        [Test]
        public void FunnelMouthFollowsBodyInsteadOfLeavingAnEmptyCollar()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,6,18);
            var patch = new SkinPatch(new[]{site},0,-1);
            patch.Bind(Start(catalog,6).Current,null);
            // Probe the mouth on a tangent plane, independently of local face tessellation.
            var heights = new List<float>();
            for (int i=0; i<32; ++i)
            {
                float angle = 2*Mathf.PI*i/32;
                var rest = site.Position + .00082f*(Mathf.Cos(angle)*site.Right + .86f*Mathf.Sin(angle)*site.Down);
                var vertex = rest;
                var normal = site.Normal;
                Vector4 tint = default, surface = default;
                patch.Evaluate(rest,ref vertex,ref normal,ref tint,ref surface);
                heights.Add(Vector3.Dot(vertex-rest,site.Normal)*1000);
            }
            Assert.Greater(heights.Average(),-.45f,"Deep open gap around the seated plug (mm).");
            Assert.Greater(heights.Max()-heights.Min(),.012f,"Rigid elliptical rim (mm).");
        }

        [Test]
        public void FanSheathFollowsIndividualStrands()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,8,18);
            using var parts = new SkinParts(loop,catalog,site);
            var fan = Fan(catalog,true);
            fan.Timeline.Flush(.2);
            parts.Restore(fan.Current);
            foreach (var b in parts.Bodies)
            {
                var vertices = b.Mesh.vertices;
                var colors = b.Mesh.colors;
                // The old hollow pipe had two constant radii and a single colour.
                var shell = Enumerable.Range(0,vertices.Length).Where(i=>colors[i].r>.12f).ToArray();
                Assert.IsNotEmpty(shell);
                var radii = shell.Select(i=>Mathf.RoundToInt(((Vector2)vertices[i]).magnitude*1e6f)).Distinct();
                Assert.Greater(radii.Count(),5,"Rigid cylindrical sheath.");
                Assert.Greater(shell.Select(i=>colors[i].r).Distinct().Count(),4);
            }
        }

        [Test]
        public void FlakeHasAThinIrregularFreeEdge()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,10,18);
            using var parts = new SkinParts(loop,catalog,site);
            parts.Restore(Start(catalog,10).Current);
            var mesh = parts.Bodies.Single().Mesh;
            var points = mesh.vertices;
            // A broad straight fold lifts the whole width equally. The actual
            // free corner has different elevations to either side of the grip.
            var tip = points.Where(v=>v.z > .00008f && v.x < -.00045f).ToArray();
            Assert.IsNotEmpty(tip);
            float a = tip.Where(v=>v.y<-.000045f).Max(v=>v.z);
            float b = tip.Where(v=>v.y> .000045f).Max(v=>v.z);
            Assert.Greater(Mathf.Abs(a-b),.000002f,"Corner was folded as a straight strip.");
            Assert.LessOrEqual(mesh.bounds.max.z,(float)site.Data.exitM+.000006f);
            Assert.Greater(mesh.bounds.max.z,.00014f);
        }

        [TestCase(6)]
        [TestCase(8)]
        [TestCase(10)]
        public void ExtractedMaterialHasStableCoordinates(int kind)
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,kind,18);
            using var parts = new SkinParts(loop,catalog,site);
            var poses = Motion(catalog,kind).ToDictionary(f => f.Name,f => f.Current);
            parts.Restore(poses["stop"]);
            var body = parts.Bodies.First();
            var coordinates = new List<Vector4>();
            body.Mesh.GetUVs(2,coordinates);
            Assert.AreEqual(body.Mesh.vertexCount,coordinates.Count);
            Assert.IsNotEmpty(coordinates);
            Assert.IsTrue(coordinates.All(p => p.w == kind));
            var m = body.Renderer.sharedMaterial;
            if (kind == 10)
            {
                Assert.Greater(m.renderQueue,2500,"The flake must be drawn over the receiving skin.");
                Assert.AreEqual((int)UnityEngine.Rendering.BlendMode.SrcAlpha,m.GetInt("_PartSrcBlend"));
                Assert.AreEqual((int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha,m.GetInt("_PartDstBlend"));
                var uv = body.Mesh.uv;
                Assert.AreEqual(body.Mesh.vertexCount,uv.Length);
                Assert.IsTrue(uv.All(p => p.x>=0 && p.x<=1 && Mathf.Abs(p.y)<=1.00001f));
                Assert.Greater(uv.Max(p=>p.y)-uv.Min(p=>p.y),1.9f);
            }
            else Assert.LessOrEqual(m.renderQueue,2500);
            parts.Restore(poses["free"]);
            parts.Restore(poses["stop"]);
            var repeat = new List<Vector4>();
            body.Mesh.GetUVs(2,repeat);
            CollectionAssert.AreEqual(coordinates,repeat);
        }

        [TestCase(6)]
        [TestCase(8)]
        [TestCase(10)]
        public void ReleasedPartsPreserveVolumeAtBothDetailLevels(int kind)
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,kind,18);
            using var parts = new SkinParts(loop,catalog,site);
            var current = Motion(catalog,kind).Last().Current;
            foreach (bool low in new[]{false,true})
            {
                parts.SetLowDetail(low);
                parts.Restore(current);
                double ratio = parts.Bodies.Sum(b => Volume(b.Mesh))/site.Data.volumeM3;
                TestContext.WriteLine($"Volume ratio {kind}, low detail {low} = {ratio:F5}");
                Assert.AreEqual(1,ratio,.06);
                foreach (var b in parts.Bodies) Assert.AreEqual(0,Inversions(b.Mesh));
                if (kind != 6) continue;
                var mesh = parts.Surface;
                var v = mesh.vertices;
                var n = mesh.normals;
                var tri = mesh.triangles;
                int inverted = 0;
                for (int i=0; i<tri.Length; i+=3)
                {
                    int a = tri[i], b = tri[i+1], c = tri[i+2];
                    if ((parts.RestPoints[a]-site.Position).sqrMagnitude > .0013f*.0013f) continue;
                    var cross = Vector3.Cross(v[b]-v[a],v[c]-v[a]);
                    if (Vector3.Dot(cross,n[a]+n[b]+n[c]) < 0) ++inverted;
                }
                Assert.AreEqual(0,inverted,"Folded skin inside the funnel.");
            }
        }

        [Test]
        public void UnequalTravelKeepsBothSidesOfFanJoinedUntilSplit()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,8,18);
            var fan = Fan(catalog,false);
            fan.Timeline.Flush(.045);
            Assert.IsEmpty(fan.Current.SplitAfter);
            Assert.Greater(fan.Current.Parts[0].Path,fan.Current.Parts[1].Path);
            using var parts = new SkinParts(loop,catalog,site);
            parts.Restore(fan.Current);
            foreach (bool low in new[]{false,true})
            {
                parts.SetLowDetail(low);
                parts.Restore(fan.Current);
                var first = parts.Bodies.First().Mesh;
                var second = parts.Bodies.Last().Mesh;
                var common = first.vertices.Intersect(second.vertices).ToArray();
                Assert.Greater(common.Length,6,"The sectors did not share the boundary curve.");
                Assert.Greater(common.Max(p=>p.z)-common.Min(p=>p.z),.0008f);
                Assert.AreEqual(0,Inversions(first)+Inversions(second));
            }
        }

        [Test]
        public void FanShadowTracksOnlyTheProtrudingSectors()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,8,18);
            using var parts = new SkinParts(loop,catalog,site);
            var poses = Motion(catalog,8).ToDictionary(f => f.Name,f => f.Current);
            var finish = new List<Vector4>();
            float Shadow(Snapshot current)
            {
                parts.Restore(current);
                parts.Surface.GetUVs(3,finish);
                float darkest = 0;
                for (int i=0; i<finish.Count; ++i)
                {
                    Vector3 d = parts.RestPoints[i]-site.Position;
                    if (d.magnitude < .00033f || Vector3.Dot(d,site.Right) < 0 ||
                        Vector3.Dot(d,site.Down) < 0) continue;
                    darkest = Mathf.Max(darkest,finish[i].z);
                }
                return darkest;
            }
            Assert.Less(Shadow(poses["rest"]),.001f);
            Assert.Greater(Shadow(poses["stop"]),.03f);
            var fan = Fan(catalog,true);
            fan.Timeline.Flush(.2);
            Assert.Greater(Shadow(fan.Current),.03f);
            Assert.Greater(Shadow(poses["last-group"]),.03f);
            Assert.Less(Shadow(poses["free"]),.001f);
        }

        [Test]
        public void FunnelRequiresCompleteSections()
        {
            var data = Catalog()[6];
            data.sections[1].radiusM = 0;
            Assert.Throws<System.IO.InvalidDataException>(() => data.Profile());
            data.sections = System.Array.Empty<Section>();
            Assert.Throws<System.IO.InvalidDataException>(() => data.Profile());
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
            // The route alone does not establish that the exported blade sections fit this body.
            var shorter = new Placement(4,"nose",anchor,3,.0004f,support,new Shape(.0005,.5,false,.0008),route);
            Assert.Throws<System.IO.InvalidDataException>(() =>
                Open(new[]{shorter},limits,out _));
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

        [Test]
        public void RejectForeignLayoutBeforeReleasingVisibleParts()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,8,18);
            using var parts = new SkinParts(loop,catalog,site);
            var fan = Fan(catalog,false);
            fan.Timeline.Flush(.31);
            parts.Restore(fan.Current);
            var first = parts.Bodies.Single(b=>b.Renderer.enabled);
            var surface = parts.Surface.vertices;
            Assert.Throws<System.IO.InvalidDataException>(() => parts.Restore(loop.Session.Current));
            Assert.Throws<System.IO.InvalidDataException>(() => parts.Restore(Start(catalog,1).Current));
            parts.Restore(fan.Current);
            Assert.AreSame(first,parts.Bodies.Single(b=>b.Renderer.enabled));
            CollectionAssert.AreEqual(surface,parts.Surface.vertices);
            var restarted = Start(catalog,8);
            parts.Restore(restarted.Current);
            Assert.IsFalse(first.Renderer.enabled);
            Assert.AreEqual(2,parts.Bodies.Count(b=>b.Renderer.enabled && b.State.Key.Run == restarted.Current.Run));
        }

        static LoopSession EarlyGrain(SkinCatalog catalog)
        {
            var s = Start(catalog,4);
            var key = s.Current.Parts[0].Key;
            s.Timeline.Push(0,LoadPart(key,4));
            s.Timeline.Push(.23,new Drive(key,ToolCode.Loop,action:ActionKind.Release));
            s.Timeline.Flush(.3);
            return s;
        }

        [Test]
        public void GrainClearsCoverBeforeEquator()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,4,18);
            using var parts = new SkinParts(loop,catalog,site);
            var s = EarlyGrain(catalog);
            parts.Restore(s.Current);
            var body = parts.Bodies.Single();
            Assert.AreEqual(.05,body.State.Path,1e-8);
            float top = body.Mesh.bounds.max.z;
            Assert.AreEqual(.00004f,top,1e-7f);
            var cover = parts.Surface.vertices;
            var center = Enumerable.Range(0,cover.Length).Where(i =>
                Vector3.Distance(parts.RestPoints[i],site.Position)<.00006f).ToArray();
            Assert.IsNotEmpty(center);
            Assert.Less(center.Max(i => Vector3.Dot(cover[i]-site.Position,site.Normal)),top-.00001f);
        }

        [Test]
        public void DropSeparatesWithoutSinkingIntoSwelling()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,5,18);
            using var parts = new SkinParts(loop,catalog,site);
            parts.Restore(AtLimit(catalog,5).Current);
            var bound = parts.Bodies.Single();
            float baseZ = SkinRelief.ExitM(site,bound.State) + (float)site.Data.bridgeLengthM;
            float top = bound.Mesh.bounds.max.z;
            float Height(Vector3 p) => Vector3.Dot(loop.transform.InverseTransformPoint(p)-site.Position,site.Normal);
            parts.Restore(Motion(catalog,5).Last().Current);
            var free = parts.Bodies.Single();
            Assert.AreEqual(Owner.InFlight,free.State.Owner);
            var tf = free.Renderer.transform;
            var bounds = free.Mesh.bounds;
            Assert.AreEqual(baseZ, Height(tf.TransformPoint(Vector3.forward*bounds.min.z)),1e-6);
            Assert.AreEqual((baseZ+top)*.5f, Height(tf.TransformPoint(bounds.center)),1e-6);
            Assert.AreEqual(top, Height(tf.TransformPoint(Vector3.forward*bounds.max.z)),1e-6);
        }

        [Test]
        public void SmoothFunnelRim()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,6,18);
            using var parts = new SkinParts(loop,catalog,site);
            parts.Restore(Motion(catalog,6).Last().Current);
            var vertices = parts.RestPoints;
            var t = parts.Surface.triangles;
            float largest = 0;
            for (int i=0; i<t.Length; ++i)
            {
                var a = vertices[t[i]];
                var b = vertices[t[i%3 == 2 ? i-2 : i+1]];
                float radius = Vector3.Distance((a+b)*.5f,site.Position);
                if (radius is > .00064f and < .00121f) largest = Mathf.Max(largest,Vector3.Distance(a,b));
            }
            Assert.That(largest,Is.InRange(.00001f,.000065f));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(9)]
        public void ContactReachesReceivingSkin(int kind)
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,kind,18);
            using var parts = new SkinParts(loop,catalog,site);
            var frames = Motion(catalog,kind).ToDictionary(f => f.Name,f => f.Current);
            var finish = new List<Vector4>();
            float Shadow(string stage)
            {
                parts.Restore(frames[stage]);
                parts.Surface.GetUVs(3,finish);
                float shadow = 0;
                float limit = kind switch { 1=>.0004f, 2=>.00044f, 3=>.00067f, 4=>.00031f, 5=>.00042f, _=>.00024f };
                for (int i=0; i<finish.Count; ++i)
                {
                    if (finish[i].z <= shadow) continue;
                    var d = parts.RestPoints[i]-site.Position;
                    if (d.magnitude > limit && Vector3.Dot(d,site.Right) > 0) shadow = finish[i].z;
                }
                return shadow;
            }
            Assert.Greater(Shadow("stop"),.035f);
            parts.Receiver = (_,_) => null;
            Assert.Less(Shadow("free"),.001f);
        }

        static Mount Sheet(PartKey key) => new(key,3,default,System.Numerics.Quaternion.Identity,
            1,System.Numerics.Vector3.UnitX);

        static LoopSession Fan(SkinCatalog catalog,bool both)
        {
            var s = Start(catalog,8);
            foreach (var p in s.Current.Parts)
            {
                if (!both && p.Key.Part > 0) continue;
                // K5 first group takes .3s instead of .4s. Match its speed to the second.
                double traction = both && p.Key.Part == 0 ? .8125 : 1;
                s.Timeline.Push(0,new Drive(p.Key,ToolCode.Strip,t:traction,c:1),Sheet(p.Key));
            }
            return s;
        }

        [Test]
        public void HiddenStripDoesNotCoverTheRemainingGroup()
        {
            var catalog = Catalog();
            var fan = Fan(catalog,true);
            var site = new SkinSite(catalog,loop.Control(2),1,8,18);
            using var parts = new SkinParts(loop,catalog,site);
            fan.Timeline.Flush(.2);
            parts.Restore(fan.Current);
            Assert.IsEmpty(fan.Current.SplitAfter);
            Assert.IsTrue(parts.Bodies.All(b => b.Renderer.enabled && System.Math.Abs(b.State.Path-.5)<1e-8));
            fan.Timeline.Flush(.4);
            Assert.AreEqual(2,fan.Current.Mounts.Count);
            Assert.IsEmpty(fan.Current.SplitAfter);
            parts.Restore(fan.Current);
            Assert.IsFalse(parts.Bodies.Any(b => b.Renderer.enabled));

            var separate = Fan(catalog,false);
            separate.Timeline.Flush(.31);
            var snapshot = separate.Current;
            parts.Restore(snapshot);
            var key = snapshot.Parts[0].Key;
            Assert.AreEqual(key,snapshot.SplitAfter.Single());
            Assert.AreEqual(key,snapshot.Mounts.Single().Key);
            Assert.AreEqual(1,parts.Bodies.Single(b => b.Renderer.enabled).State.Key.Part);
            Assert.AreEqual(0,separate.Score);
            int events = separate.Transitions.Count;
            var receiver = new Pose(site.Position + site.Right*.002f,site.Rotation);
            parts.Receiver = (_,_) => receiver;
            parts.Restore(snapshot);
            var first = parts.Bodies.Single(b => b.State.Key.Equals(key));
            Assert.AreEqual(Owner.Strip,first.State.Owner);
            Assert.IsTrue(first.Renderer.enabled);
            Assert.AreEqual(receiver.position,first.Renderer.transform.localPosition);
            parts.Receiver = null;
            parts.Restore(snapshot);
            Assert.IsFalse(first.Renderer.enabled);
            Assert.AreSame(snapshot,separate.Current);
            Assert.AreEqual(events,separate.Transitions.Count);
        }

        static LoopSession Hook(SkinCatalog catalog)
        {
            var s = Start(catalog,1);
            var key = s.Current.Parts[0].Key;
            s.Timeline.Push(0,LoadPart(key,1));
            s.Timeline.Push(.48,new Drive(key,ToolCode.Loop,action:ActionKind.Release));
            s.Timeline.Push(.6,new Drive(key,ToolCode.Spatula,action:ActionKind.Cross,centerCrossed:true),
                new Mount(key,7,default,System.Numerics.Quaternion.Identity));
            s.Timeline.Flush(.65);
            return s;
        }

        [Test]
        public void HookUsesRetainedSectionAndChangesOwnerOnce()
        {
            var catalog = Catalog();
            var s = Hook(catalog);
            var site = new SkinSite(catalog,loop.Control(2),1,1,18);
            using var parts = new SkinParts(loop,catalog,site);
            parts.Restore(s.Current);
            var b = parts.Bodies.Single();
            Assert.IsTrue(b.State.Linked);
            Assert.AreEqual(.425,b.State.Volume,1e-8);
            var section = parts.BladeProfile(b.State,site.Shape,site.Right);
            var mount = new Mount(b.State.Key,7,default,System.Numerics.Quaternion.Identity);
            s.Timeline.Push(.8,new Drive(b.State.Key,ToolCode.Spatula,action:ActionKind.Cross,
                edgeReachable:section.ClearanceM >= .0001f),mount);
            s.Timeline.Flush(1);
            parts.Restore(s.Current);
            Assert.AreSame(b,parts.Bodies.Single());
            Assert.AreEqual(Owner.Tray,b.State.Owner);
            Assert.AreEqual(7,b.State.CarrierId);
            Assert.AreEqual(1,s.Score);
            Assert.IsFalse(b.Renderer.enabled);
        }

        [Test]
        public void ShadowFollowsOnlyTheFreeCorner()
        {
            var catalog = Catalog();
            var site = new SkinSite(catalog,loop.Control(2),1,10,18);
            using var parts = new SkinParts(loop,catalog,site);
            var states = Motion(catalog,10).ToDictionary(f => f.Name,f => f.Current);
            var finish = new List<Vector4>();
            parts.Restore(states["stop"]);
            parts.Surface.GetUVs(3,finish);
            Assert.Greater(finish.Max(v=>v.z),.1f);
            for (int i=0; i<finish.Count; ++i)
                if (finish[i].z > .01f)
                    Assert.Less(Vector3.Dot(parts.RestPoints[i]-site.Position,site.Right),.00001f);
            parts.Receiver = (_,_) => null;
            parts.Restore(states["free"]);
            parts.Surface.GetUVs(3,finish);
            Assert.IsTrue(finish.All(v => v == Vector4.zero));
            Assert.IsFalse(parts.Bodies.Single().Renderer.enabled);
        }

        void BladeField(SkinSite site, bool down)
        {
            Vector4 point = site.Position, side = site.Right, forward = site.Down;
            point.w = side.w = down ? 1 : 0;
            foreach (var renderer in loop.GetComponentsInChildren<MeshRenderer>())
            {
                var m = renderer.sharedMaterial;
                if (m && (m == loop.Skin || m.shader.name == "Blackheads/Vellus"))
                    SpatulaView.SetContact(m,point,side,forward);
            }
        }

        [Test]
        public void SurfaceOnlyPressureRecoversOnCamera()
        {
            var catalog = Catalog();
            using var camera = new Inspection(loop,null);
            for (int kind=2; kind<=8; kind++)
            {
                Assert.AreEqual(Blackheads.Session.Role.Surface,SkinRules.Get(ToolCode.Spatula,(byte)kind));
                var site = new SkinSite(catalog,loop.Control(2),1,kind,18);
                using var parts = new SkinParts(loop,catalog,site);
                var state = Start(catalog,kind).Current;
                Color[] Sample(bool down)
                {
                    BladeField(site,down);
                    parts.Restore(state);
                    Assert.AreEqual(down ? 1 : 0,parts.Material.GetVector("_Blade").w);
                    camera.Shoot(parts,site,"","",state,false);
                    return camera.Center();
                }
                var before = Sample(false);
                var pressed = Sample(true);
                Assert.Greater(pressed.Where((c,i) => Mathf.Abs(c.grayscale-before[i].grayscale) > .02f).Count(),
                    50,$"Missing pressure on {kind}");
                var after = Sample(false);
                Assert.IsTrue(before.SequenceEqual(after),$"Residual pressure on {kind}");
                Assert.IsTrue(parts.Bodies.All(b=>b.State.Linked && b.State.Path == 0));
                Assert.AreEqual(0,state.Score);
            }
        }

        [Test]
        public void ForbiddenPairsPreserveEveryVertex()
        {
            var catalog = Catalog();
            for (int kind=1; kind<=12; ++kind)
            {
                var s = Start(catalog,kind);
                var site = new SkinSite(catalog,loop.Control(2),1,kind,kind > 10 ? 0 : 18);
                using var parts = new SkinParts(loop,catalog,site);
                parts.Restore(s.Current);
                var surface = parts.Surface.vertices;
                var bodies = parts.Bodies.SelectMany(b => b.Mesh.vertices).ToArray();
                double time = 0;
                foreach (ToolCode tool in System.Enum.GetValues(typeof(ToolCode)))
                {
                    if (SkinRules.Get(tool,(byte)kind) != Role.None) continue;
                    foreach (var p in s.Current.Parts)
                        s.Timeline.Push(time,new Drive(p.Key,tool,p:1,t:1,c:1,distanceM:.01,freeCorner:true));
                    s.Timeline.Flush(time+2);
                    time += 3;
                    parts.Restore(s.Current);
                    Assert.AreEqual(0,s.Score);
                    Assert.IsTrue(surface.SequenceEqual(parts.Surface.vertices));
                    Assert.IsTrue(bodies.SequenceEqual(parts.Bodies.SelectMany(b => b.Mesh.vertices)));
                }
            }
        }

        // -f3Album preview|full|detail|realism. Rebuild controlled poses in a separate camera, never on a gameplay ray.
        [UnityTest, Timeout(1800000)]
        public IEnumerator InspectFace02()
        {
            var args = System.Environment.GetCommandLineArgs();
            int option = System.Array.IndexOf(args,"-f3Album");
            bool save = option >= 0;
            var album = save ? args[option+1] : "preview";
            bool detail = album == "detail";
            bool full = detail || album is "full" or "realism";
            var root = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,
                "../TestResults/F3/shots",full ? album : "preview"));
            if (save) System.IO.Directory.CreateDirectory(root);
            var catalog = Catalog();
            using var camera = new Inspection(loop,save ? root : null);
            var here = loop.Control(2);
            for (int kind = 1; kind <= (save ? 12 : 1); ++kind)
            {
                if (detail && kind is not (6 or 8 or 10)) continue;
                var site = new SkinSite(catalog,here,1,kind,kind <= 10 ? 18 : 0);
                using var parts = new SkinParts(loop,catalog,site);
                void Shoot(string name, Snapshot snapshot)
                {
                    parts.Restore(snapshot);
                    camera.Shoot(parts,site,kind.ToString("00"),name,snapshot,full);
                }
                if (kind <= 10)
                {
                    var poses = Motion(catalog,kind).ToList();
                    foreach (var frame in poses)
                    {
                        if (frame.Name == "free" && full) Shoot("limit",AtLimit(catalog,kind).Current);
                        Shoot(frame.Name,frame.Current);
                        if (!save) break;
                        yield return null;
                    }
                    if (!save) continue;
                    if (kind == 1)
                    {
                        var hook = Hook(catalog);
                        Shoot("hook-refused",hook.Current);
                        var p = hook.Current.Parts[0];
                        var section = parts.BladeProfile(p,site.Shape,site.Right);
                        hook.Timeline.Push(.8,new Drive(p.Key,ToolCode.Spatula,action:ActionKind.Cross,
                            edgeReachable:section.ClearanceM >= .0001f),
                            new Mount(p.Key,7,default,System.Numerics.Quaternion.Identity));
                        hook.Timeline.Flush(1);
                        Assert.AreEqual(Owner.Tray,hook.Current.Parts[0].Owner);
                        Shoot("tray",hook.Current);
                    }
                    if (kind == 10)
                    {
                        var pressed = FragmentMotion.Surface(10,default,1,0,1,.1,.1);
                        parts.SetSurface(1,10,pressed);
                        Shoot("flat-edge",poses.First().Current);
                        parts.SetSurface(1,10,FragmentMotion.Surface(10,pressed,0,0,5,.1,.1));
                        Shoot("lifted",poses.First().Current);
                        parts.Receiver = (_,_) => new Pose(site.Position+site.Normal*.0008f,
                            site.Rotation*Quaternion.AngleAxis(156,Vector3.right));
                        Shoot("underside",poses.Last().Current);
                        parts.Receiver = null;
                    }
                    if (kind == 4) Shoot("early",EarlyGrain(catalog).Current);
                    if (kind is >= 2 and <= 8)
                    {
                        BladeField(site,true);
                        Shoot("pressure",poses.First().Current);
                        BladeField(site,false);
                        Shoot("released",poses.First().Current);
                    }
                    if (kind == 8)
                    {
                        var fan = Fan(catalog,true);
                        fan.Timeline.Flush(.2);
                        Shoot("intact",fan.Current);
                        fan.Timeline.Flush(.4);
                        parts.Receiver = (_,_) => new Pose(site.Position+site.Normal*.00065f,site.Rotation);
                        Shoot("whole",fan.Current);
                        parts.Receiver = null;
                        var hidden = Fan(catalog,false);
                        hidden.Timeline.Flush(.31);
                        Shoot("hidden",hidden.Current);
                    }
                    parts.Receiver = (_,_) => new Pose(site.Position+site.Right*.0016f+site.Normal*.00065f,site.Rotation);
                    Shoot("inspect",poses.Last().Current);
                    parts.Receiver = (_,_) => null;
                    Shoot("residue",poses.Last().Current);
                    parts.SetLowDetail(true);
                    Shoot("return",poses.Last().Current);
                    parts.Receiver = null;
                    Shoot("lod",poses.First(p => p.Name == "stop").Current);
                }
                else
                {
                    SurfacePose pose = default;
                    foreach (var (phase,p,t) in new[]{("rest",0,0),("refusal",0,0),("partial",1,1),
                        ("stop",0,0),("resume",1,1),("residue",0,0)})
                    {
                        pose = FragmentMotion.Surface((byte)kind,pose,p,t,phase=="residue" ? 6 : .12,.1,.18);
                        parts.SetSurface(1,(byte)kind,pose);
                        Shoot(phase,loop.Session.Current);
                        yield return null;
                    }
                }
            }

            if (!save) yield break;
            foreach (var (kind,passive) in new[]{(4,true),(9,true),(10,true),(1,false),(8,false),(9,false),(5,false),(12,true)})
            {
                if (detail && kind is not (8 or 10)) continue;
                var site = new SkinSite(catalog,here,1,kind,passive || kind == 12 ? 0 : 18,kind == 12);
                var group = kind == 12 ? "flat" : passive ? "bg-"+kind : kind == 5 ? "12-05" : "11-"+kind;
                var sites = new List<SkinSite>{site};
                if (kind == 5)
                {
                    var hit = new Ray(loop.transform.TransformPoint(site.Position+site.Right*.0029f+site.Normal*.005f),
                        loop.transform.TransformDirection(-site.Normal));
                    Assert.IsTrue(loop.Rest.Raycast(hit,out var seat,.012f));
                    var near = new NoseLayout.Surface(loop.Rest.sharedMesh).Resolve(new NoseLayout.Binding {
                        triangle=seat.triangleIndex,weights=seat.barycentricCoordinate });
                    sites.Add(new SkinSite(catalog,near,2,12,0,true));
                }
                else if (site.Active) sites.Add(new SkinSite(catalog,here,1,11,0));
                using var parts = new SkinParts(loop,catalog,sites.ToArray());
                var snapshot = loop.Session.Current;
                var series = site.Active ? Motion(catalog,kind).ToList() : null;
                foreach (string phase in new[] {"rest","partial","stop","resume","residue"})
                {
                    if (site.Active)
                    {
                        var poses = series;
                        snapshot = phase == "residue" ? poses.Last().Current : poses.First(p => p.Name == phase).Current;
                        if (phase == "residue") parts.Receiver = (_,_) => null;
                    }
                    var pressed = phase is "partial" or "resume" ? 1 : 0;
                    if (kind is 9 or 10 or 12)
                        parts.SetSurface(1,(byte)kind,FragmentMotion.Surface((byte)kind,default,pressed,pressed,.5,.1,.1));
                    if (site.Active && kind != 5)
                        parts.SetSurface(1,11,FragmentMotion.Surface(11,default,pressed,0,.5,.1,.1));
                    parts.Restore(snapshot);
                    camera.Shoot(parts,site,group,phase,snapshot,full);
                    yield return null;
                }
            }
        }

        sealed class Inspection : System.IDisposable
        {
            const int Width = 900, Height = 1600;
            readonly LoopView loop;
            readonly Camera camera;
            readonly RenderTexture buffer;
            readonly Texture2D pixels;
            readonly string root;
            // ImageConversion is available to the Editor, not linked by the player test assembly.
            readonly System.Func<Texture2D,int,byte[]> encode;
            readonly System.IO.StreamWriter trace;

            internal Inspection(LoopView loop,string root)
            {
                this.loop = loop;
                this.root = root;
                camera = new GameObject("F3 Inspection").AddComponent<Camera>();
                camera.CopyFrom(loop.Camera);
                camera.enabled = false;
                camera.orthographic = true;
                camera.nearClipPlane = .001f;
                camera.farClipPlane = .4f;
                camera.aspect = (float)Width/Height;
                buffer = RenderTexture.GetTemporary(Width,Height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                camera.targetTexture = buffer;
                pixels = new Texture2D(Width,Height,TextureFormat.RGB24,false);
                if (root == null) return;
                var conversion = System.Type.GetType("UnityEngine.ImageConversion, UnityEngine.ImageConversionModule",true);
                encode = (System.Func<Texture2D,int,byte[]>)conversion.GetMethod("EncodeToJPG",
                    new[]{typeof(Texture2D),typeof(int)}).CreateDelegate(typeof(System.Func<Texture2D,int,byte[]>));
                trace = new System.IO.StreamWriter(System.IO.Path.Combine(root,"frames.tsv"));
                trace.WriteLine("file\tkind\tstage\tmm\tangle\tlight\tpxX\tpxY\texposureEV\trun\tsequence\ttime\tscore\tparts\tseams\tpose\thead\tview\tprojection\tbodies\tbladeLoad");
            }

            internal Color[] Center() => pixels.GetPixels(Width/2-100,Height/2-100,200,200);

            static string Matrix(Matrix4x4 m) => string.Join(",",Enumerable.Range(0,16).Select(i =>
                m[i].ToString("R",System.Globalization.CultureInfo.InvariantCulture)));

            public void Shoot(SkinParts parts,SkinSite site,string group,string stage,Snapshot state,bool full)
            {
                var head = loop.transform;
                var target = head.TransformPoint(site.Position);
                foreach (float mm in full ? new[]{7.6f,46f} : new[]{7.6f})
                foreach (int angle in full ? new[]{0,-45,45,-60,60} : new[]{0,45})
                foreach (int light in full ? (group.StartsWith("11") ? new[]{0,12,13} : new[]{0,12}) : new[]{0})
                {
                    var turn = Quaternion.AngleAxis(angle,site.Kind == 7 ? site.Right : -site.Down);
                    var normal = turn*site.Normal;
                    var look = Quaternion.LookRotation(-normal,turn * -site.Down);
                    camera.transform.SetPositionAndRotation(head.TransformPoint(site.Position+normal*.09f),head.rotation*look);
                    camera.orthographicSize = mm*.0005f/camera.aspect;
                    camera.ResetProjectionMatrix();
                    Vector3 screen = camera.WorldToScreenPoint(target);
                    float Scale(Vector3 axis) => ((Vector2)(camera.WorldToScreenPoint(target+
                        head.TransformVector(axis*.001f))-screen)).magnitude;
                    float x = Scale(site.Right), y = Scale(site.Down);
                    Assert.AreEqual(Width/mm,Mathf.Max(x,y),.08f);
                    Assert.AreEqual(Width/mm*Mathf.Cos(angle*Mathf.Deg2Rad),Mathf.Min(x,y),.08f);
                    Capture(light);
                    if (root == null)
                    {
                        var center = pixels.GetPixel(Width/2,Height/2);
                        Assert.That(center.grayscale,Is.InRange(.001f,.995f));
                        return;
                    }
                    string name = $"{group}_{stage}_{(mm < 10 ? "macro" : "wide")}_{angle}_{light}.jpg";
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(root,name),encode(pixels,96));
                    var keys = string.Join("|",parts.Bodies.Select(b =>
                    {
                        var p = b.State;
                        return System.FormattableString.Invariant(
                            $"{p.Key.Id}/{p.Key.Part}/{p.Owner}/{p.CarrierId}/{p.Path:R}/{p.Volume:R}/{p.Linked}/{p.LimitPending}/{p.Residue}/{p.AccessB}/{p.Neck:R}/{p.EndAM:R}/{p.EndBM:R}/{b.Renderer.enabled}");
                    }));
                    string seams = string.Join(",",state.SplitAfter.Select(s => s.Id+"/"+s.Part));
                    string transforms = string.Join("|",parts.Bodies.Select(b => Matrix(b.Renderer.transform.localToWorldMatrix)));
                    trace.WriteLine(System.FormattableString.Invariant(
                        $"{name}\t{group}\t{stage}\t{mm}\t{angle}\t{light}\t{x:R}\t{y:R}\t0\t{state.Run}\t{state.Sequence}\t{state.At:R}\t{state.Score}\t{keys}\t{seams}\t{site.Pose.Pressure:R}/{site.Pose.Relief:R}\t{Matrix(head.localToWorldMatrix)}\t{Matrix(camera.worldToCameraMatrix)}\t{Matrix(camera.projectionMatrix)}\t{transforms}\t{parts.Material.GetVector("_Blade").w:R}"));
                }
                trace?.Flush();

                void Capture(int light)
                {
                    var previous = RenderTexture.active;
                    try
                    {
                        loop.Skin.SetFloat("_Diagnostic",light);
                        parts.SetDiagnostic(light);
                        camera.Render();
                        RenderTexture.active = buffer;
                        pixels.ReadPixels(new Rect(0,0,Width,Height),0,0,false);
                    }
                    finally
                    {
                        RenderTexture.active = previous;
                        loop.Skin.SetFloat("_Diagnostic",0);
                        parts.SetDiagnostic(0);
                    }
                }
            }

            public void Dispose()
            {
                trace?.Dispose();
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(buffer);
                Object.Destroy(pixels);
                Object.Destroy(camera.gameObject);
            }
        }
    }
}
#endif
