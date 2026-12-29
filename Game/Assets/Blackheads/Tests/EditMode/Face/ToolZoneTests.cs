using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Blackheads.Face.Editor;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Tests
{
    public sealed class ToolZoneTests
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";

        const int Triangles = 208652;
        const string Tools = Root+"Tools/";
        static readonly string[] Names = { "nose","left-cheek","right-cheek","forehead","glabella","Zones","Exclude" };

        [Test]
        public void StagePreservesOwners()
        {
            var head = new GameObject("Face02 rest");
            try
            {
                var surface = head.AddComponent<MeshCollider>();
                surface.sharedMesh = AssetDatabase.LoadAssetAtPath<GameObject>(Root+"Face02.fbx")
                    .transform.Find("Face02").GetComponent<MeshFilter>().sharedMesh;
                var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset");
                var live = profile.CreateSession(surface,new GestureRouter());
                Assert.That(live.Zones.Select(z => z.Id),
                    Is.EqualTo(new[]{"nose","left-cheek","right-cheek","forehead","glabella"}));
                Assert.Zero(live.Loop.InitialCount);
                Assert.IsNotEmpty(live.Zones[3].ControlPoints);
                for (int i=0;i<5;i++)
                    Assert.AreEqual(Tools+Names[i]+".png",AssetDatabase.GetAssetPath(live.Zones[i].Mask));
                var original = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"Character.asset")
                    .CreateSession(surface,new GestureRouter());
                Assert.AreEqual(original.MeshVersion,live.MeshVersion);
                Assert.AreNotEqual(original.MasksVersion,live.MasksVersion);
                Assert.AreNotEqual(original.ControlPointsVersion,live.ControlPointsVersion);
                var geometry = new NoseLayout.Surface(surface.sharedMesh);
                Assert.AreEqual("33ad4f602243235a1af35be6fa5ff854b6935e0ec9e688549e1f808a4c612e59",
                    geometry.Fingerprint());
                for (int i = 0; i < 3; i++)
                {
                    Assert.IsTrue(File.ReadAllBytes(Root+Names[i]+".png").SequenceEqual(
                        File.ReadAllBytes(Tools+Names[i]+".png")),Names[i]);
                    CollectionAssert.AreEqual(original.Zones[i].ControlPoints,live.Zones[i].ControlPoints);
                }

                var data = File.ReadAllBytes(Tools+"Support.bytes");
                var gates = File.ReadAllBytes(Tools+"Eligibility.bytes");
                var prior = File.ReadAllBytes(Root+"Eligibility.bytes");
                var header = new SurfaceHeader(live.MeshVersion,live.MasksVersion,live.ControlPointsVersion,
                    geometry.Fingerprint(),"",Names.Take(5).ToArray(),new[]{0,1,2,3,4});
                Assert.IsTrue(SurfacePackage.TryOpen(surface.sharedMesh,header,data,gates,out var opened).Valid);
                Assert.AreEqual(live.Layout.Support.SupportHash,opened.SupportHash);
                Assert.IsFalse(SurfacePackage.TryOpen(surface.sharedMesh,header,data,prior,out _).Valid);
                Assert.IsFalse(SurfacePackage.TryOpen(surface.sharedMesh,header,
                    File.ReadAllBytes(Root+"Support.bytes"),prior,out _).Valid);
                var stage4 = (byte[])gates.Clone();
                int ownerChanges = 0, unsafeAccepted = 0, forehead = 0, added = 0;
                for (int t = 0; t < Triangles; ++t)
                {
                    int owner = gates[t], reason = gates[Triangles+t];
                    if (prior[t] != 0 && (owner != prior[t] || reason != prior[Triangles+t])) ownerChanges++;
                    if (owner == 4) forehead++;
                    if (owner == 5)
                    {
                        // Only the old out-of-scope (0,1) triangles may be opened.
                        // Undo exactly that addition, then verify every byte of stage 4.
                        stage4[t] = 0;
                        stage4[Triangles+t] = 1;
                        added++;
                    }
                    if ((owner == 0) != (reason != 0) || owner > 5 || prior[t] == 0 && owner is > 0 and < 4 ||
                        owner == 5 && prior[Triangles+t] != 1)
                        unsafeAccepted++;
                }
                using var sha = SHA256.Create();
                Assert.AreEqual("8865bc28200f74c5d948e38928e345130a3ef3c309d40a67f321a5bd5f552d98",
                    System.BitConverter.ToString(sha.ComputeHash(stage4)).Replace("-","").ToLowerInvariant());
                Assert.AreEqual(2836,forehead);
                Assert.AreEqual(499,added);
                Assert.AreEqual("39971d920437cf8a68241da55617a7b76885592213f8d3046b95aaddaac45df0",live.MasksVersion);
                Assert.AreEqual("5cc11db6e122131994a700e50c327116695de9d7dd4fd6115c548501402c3684",live.ControlPointsVersion);
                Assert.AreEqual("aed0adee6eee6ebe503027ebe5863ae8bf2bc452c73c3698428daeefcdc49377",opened.SupportHash);
                CollectionAssert.AreEqual(Enumerable.Range(25,7),live.Zones[3].ControlPoints.Select(p => p.Id));
                CollectionAssert.AreEqual(Enumerable.Range(32,10),live.Zones[4].ControlPoints.Select(p => p.Id));
                Assert.AreEqual(22,original.Layout.Count);
                for (int i = 0; i < original.Layout.Count; i++)
                {
                    var p = original.Layout[i];
                    Assert.IsTrue(original.TryGetPoreZone(p.Id,out var zone));
                    Assert.AreEqual(zone,Names[gates[p.Triangle]-1]);
                }
                foreach (var p in live.Zones[3].ControlPoints.Concat(live.Zones[4].ControlPoints))
                {
                    int owner = p.Id < 30 ? 4 : p.Id is >= 32 and <= 35 ? 5 : 0;
                    Assert.AreEqual(owner,gates[p.Triangle]);
                    Assert.AreEqual(owner != 0 ? 0 : p.Id < 32 ? 2 : 1,gates[Triangles+p.Triangle]);
                    Assert.That(p.Weights.x+p.Weights.y+p.Weights.z,Is.EqualTo(1).Within(1e-6));
                    Assert.GreaterOrEqual(Mathf.Min(p.Weights.x,p.Weights.y,p.Weights.z),0);
                }
                CheckCoverage(data,gates,surface.sharedMesh,ref unsafeAccepted);
                TestContext.WriteLine($"Forehead {forehead}, glabella {added}, changed {ownerChanges}, unsafe {unsafeAccepted}");
                Assert.That((ownerChanges,unsafeAccepted), Is.EqualTo((0,0)));
            }
            finally { Object.DestroyImmediate(head); }
        }

        [Test]
        public void GlabellaChecksBothPadsAndTheLandingAcrossEachMargin()
        {
            var head = new GameObject("Glabella support");
            var eye = new GameObject("Support camera");
            try
            {
                var surface = head.AddComponent<MeshCollider>();
                surface.sharedMesh = AssetDatabase.LoadAssetAtPath<GameObject>(Root+"Face02.fbx")
                    .transform.Find("Face02").GetComponent<MeshFilter>().sharedMesh;
                Physics.SyncTransforms();
                var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset");
                var live = profile.CreateSession(surface,new GestureRouter());
                Assert.IsTrue(live.SelectZone("glabella"));
                var points = live.Zones.Single(z => z.Id=="glabella").ControlPoints;
                var query = new SupportQuery(surface,live.Layout.Support);
                var camera = eye.AddComponent<Camera>();
                camera.enabled = false;
                camera.nearClipPlane = .001f;
                camera.aspect = 9f/16;
                var catalog = new Face.SkinCatalog(AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"SkinShapes.json"),
                    live.MeshVersion,surface.sharedMesh);
                float radius = catalog.LandingRadius(1)/Mathf.Cos(Mathf.PI/12);
                foreach (float degrees in new[]{-60,-45,45,60,0})
                {
                    var direction = Quaternion.AngleAxis(degrees,Vector3.up)*points[0].Normal;
                    eye.transform.SetPositionAndRotation(points[0].Position+direction*.116f,
                        Quaternion.LookRotation(-direction));
                    foreach (var point in points)
                    {
                        var origin = new Anchor(point.Triangle,point.Weights);
                        var pads = Pads(point,.0008f);
                        var result = query.Check(new Footprint(origin,Pads(point,.00015f),.0002f,pads),camera);
                        Assert.AreEqual(point.Id<=35,result.Valid,$"Pads {degrees}° ID {point.Id}: {result.Reason}");
                        var x = Vector3.Cross(point.Normal,Vector3.up).normalized;
                        var y = Vector3.Cross(x,point.Normal);
                        var seat = Enumerable.Range(0,12).Select(i => point.Position+
                            radius*(x*Mathf.Cos(i*Mathf.PI/6)+y*Mathf.Sin(i*Mathf.PI/6))).ToArray();
                        result = query.Check(new Footprint(origin,new[]{seat},.0002f),camera);
                        Assert.AreEqual(point.Id<=35,result.Valid,$"Seat {degrees}° ID {point.Id}: {result.Reason}");
                    }
                }

                // Front-on, the centre and inward pad pass. On each side only the
                // outer pad crosses the edge. A centre-only probe would grant both.
                var geometry = new NoseLayout.Surface(surface.sharedMesh);
                foreach (int sign in new[]{-1,1})
                {
                    var ray = new Ray(new Vector3(sign*.0051f,.043f,-.065f),Vector3.forward);
                    Assert.IsTrue(surface.Raycast(ray,out var hit,.2f));
                    var point = geometry.Resolve(new NoseLayout.Binding
                        { triangle = hit.triangleIndex, weights = hit.barycentricCoordinate });
                    var origin = new Anchor(point.Triangle,point.Weights);
                    var pads = Pads(point,.0008f);
                    var inner = pads[sign>0 ? 0 : 1];
                    Assert.IsTrue(query.Check(new Footprint(origin,new[]{inner},.0002f),camera).Valid);
                    Assert.IsFalse(query.Check(new Footprint(origin,pads,.0002f),camera).Valid);
                }
            }
            finally { Object.DestroyImmediate(eye); Object.DestroyImmediate(head); }
        }

        static Vector3[][] Pads(NoseLayout.Target point,float halfGap)
        {
            // T6 projected rectangles at the full 1.6 mm opening or a closed 0.3 mm section.
            var x = Vector3.Cross(point.Normal,Vector3.up).normalized;
            var edge = Vector3.Cross(point.Normal,x)*.000042f;
            return new[]{-1,1}.Select(sign =>
            {
                var inside = point.Position+x*(sign*halfGap);
                var outside = inside+x*(sign*.00005f);
                return new[]{inside-edge,inside+edge,outside+edge,outside-edge};
            }).ToArray();
        }

        // Decode the planes independently from the baker and compare all near-corner
        // samples, including split UVs. The material sampler never grants access.
        static void CheckCoverage(byte[] data,byte[] gates,Mesh mesh,ref int unsafeAccepted)
        {
            using var reader = new BinaryReader(new MemoryStream(data));
            Assert.AreEqual(2,reader.ReadInt32());
            for (int i=0;i<5;i++) reader.ReadString();
            Assert.AreEqual(5,reader.ReadInt32());
            for (int i=0;i<5;i++)
            {
                Assert.AreEqual(Names[i],reader.ReadString());
                Assert.AreEqual(i,reader.ReadInt32());
            }
            Assert.IsTrue(reader.ReadBytes(reader.ReadInt32()).SequenceEqual(gates));
            Assert.AreEqual(Triangles*3,reader.ReadInt32());
            reader.BaseStream.Position += Triangles*3*sizeof(int);
            Assert.AreEqual(Names.Length,reader.ReadInt32());
            var indices = mesh.triangles;
            var uv = mesh.uv;
            var probes = new Vector2[indices.Length];
            for (int j=0;j<indices.Length;j+=3)
            {
                var center = (uv[indices[j]]+uv[indices[j+1]]+uv[indices[j+2]])/3;
                for (int k=j;k<j+3;k++) probes[k] = Vector2.Lerp(uv[indices[k]],center,.05f);
            }
            var covered = new byte[4096*4096/8];
            for (int i=0;i<Names.Length;i++)
            {
                string path = Tools+Names[i]+".png";
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                Assert.AreEqual(FilterMode.Point,importer.filterMode,path);
                Assert.IsFalse(importer.mipmapEnabled || importer.sRGBTexture,path);
                Assert.AreEqual(TextureWrapMode.Clamp,importer.wrapMode,path);
                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.AreEqual((4096,4096,1),(texture.width,texture.height,texture.mipmapCount),path);
                if (Names[i] != "Zones") Assert.AreEqual(TextureFormat.R8,texture.format,path);
                int w = reader.ReadInt32(), h = reader.ReadInt32();
                var bits = reader.ReadBytes(reader.ReadInt32());
                Assert.AreEqual((4096,4096,covered.Length),(w,h,bits.Length),path);
                for (int j=0;j<bits.Length;j++)
                {
                    if (i<5)
                    {
                        if ((covered[j]&bits[j]) != 0) unsafeAccepted++;
                        covered[j] |= bits[j];
                    }
                    else if (bits[j] != (i==5 ? covered[j] : 255-covered[j])) unsafeAccepted++;
                }
                var png = new Texture2D(2,2,TextureFormat.RGBA32,false,true);
                try
                {
                    Assert.IsTrue(png.LoadImage(File.ReadAllBytes(path)));
                    Assert.AreEqual((w,h),(png.width,png.height));
                    foreach (var p in probes)
                    {
                        int x = Mathf.FloorToInt(p.x*w), y = Mathf.FloorToInt(p.y*h);
                        int idx = x+y*w;
                        bool bit = (bits[idx>>3] & (1<<(idx&7))) != 0;
                        if (bit != (png.GetPixel(x,y).r >= .5f)) unsafeAccepted++;
                    }
                }
                finally { Object.DestroyImmediate(png); }
            }
        }

        [Test]
        public void RebuildFromShippedInputsIsByteIdentical()
        {
            string folder = "Assets/ZoneTest-"+System.Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(folder);
                foreach (string file in Names.Select(n => n+".png").Concat(new[]{"Anchors.json","Eligibility.bytes"}))
                    File.Copy(Tools+file,folder+"/"+file);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Assert.Throws<InvalidDataException>(() => ToolZoneBake.Build(4,folder+"/"));
                ToolZoneBake.Build(5,folder+"/");
                foreach (string file in new[]{"Bindings.json","Support.bytes"})
                    Assert.IsTrue(File.ReadAllBytes(Tools+file).SequenceEqual(File.ReadAllBytes(folder+"/"+file)),file);
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }
    }
}
