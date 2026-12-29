using System.IO;
using System.Linq;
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
        static readonly string[] Names = { "nose","left-cheek","right-cheek","forehead","Zones","Exclude" };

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
                    Is.EqualTo(new[]{"nose","left-cheek","right-cheek","forehead"}));
                Assert.Zero(live.Loop.InitialCount);
                Assert.IsNotEmpty(live.Zones[3].ControlPoints);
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
                    geometry.Fingerprint(),"",Names.Take(4).ToArray(),new[]{0,1,2,3});
                Assert.IsTrue(SurfacePackage.TryOpen(surface.sharedMesh,header,data,gates,out var opened).Valid);
                Assert.AreEqual(live.Layout.Support.SupportHash,opened.SupportHash);
                Assert.IsFalse(SurfacePackage.TryOpen(surface.sharedMesh,header,data,prior,out _).Valid);
                Assert.IsFalse(SurfacePackage.TryOpen(surface.sharedMesh,header,
                    File.ReadAllBytes(Root+"Support.bytes"),prior,out _).Valid);
                int ownerChanges = 0, unsafeAccepted = 0, added = 0;
                for (int t = 0; t < Triangles; ++t)
                {
                    int owner = gates[t], reason = gates[Triangles+t];
                    if (prior[t] != 0 && (owner != prior[t] || reason != prior[Triangles+t])) ownerChanges++;
                    if (owner == 4) added++;
                    if ((owner == 0) != (reason != 0) || owner > 4 || prior[t] == 0 && owner is > 0 and < 4)
                        unsafeAccepted++;
                }
                Assert.AreEqual(2836,added);
                Assert.AreEqual("44eb8a2b90771ed566833d7afe4d3245ea8eddab32c2555cf0b319285839cf83",live.MasksVersion);
                Assert.AreEqual("2f2c9a36d15d292f4138a5317290df06b793e13678ab258459f695df7e963312",live.ControlPointsVersion);
                Assert.AreEqual("343746bdd4dbf772dab61fa7981ff2bdb45d651f77d3720f04fad50d34637ead",opened.SupportHash);
                CollectionAssert.AreEqual(Enumerable.Range(25,7),live.Zones[3].ControlPoints.Select(p => p.Id));
                Assert.AreEqual(22,original.Layout.Count);
                for (int i = 0; i < original.Layout.Count; i++)
                {
                    var p = original.Layout[i];
                    Assert.IsTrue(original.TryGetPoreZone(p.Id,out var zone));
                    Assert.AreEqual(zone,Names[gates[p.Triangle]-1]);
                }
                foreach (var p in live.Zones[3].ControlPoints)
                {
                    bool edge = p.Id is 30 or 31;
                    Assert.AreEqual(edge ? 0 : 4,gates[p.Triangle]);
                    Assert.AreEqual(edge ? 2 : 0,gates[Triangles+p.Triangle]);
                    Assert.That(p.Weights.x+p.Weights.y+p.Weights.z,Is.EqualTo(1).Within(1e-6));
                    Assert.GreaterOrEqual(Mathf.Min(p.Weights.x,p.Weights.y,p.Weights.z),0);
                }
                CheckCoverage(data,gates,surface.sharedMesh,ref unsafeAccepted);
                TestContext.WriteLine($"Forehead triangles {added}, changed {ownerChanges}, unsafe {unsafeAccepted}");
                Assert.That((ownerChanges,unsafeAccepted), Is.EqualTo((0,0)));
            }
            finally { Object.DestroyImmediate(head); }
        }

        // Decode the planes independently from the baker and compare all near-corner
        // samples, including split UVs. The material sampler never grants access.
        static void CheckCoverage(byte[] data,byte[] gates,Mesh mesh,ref int unsafeAccepted)
        {
            using var reader = new BinaryReader(new MemoryStream(data));
            Assert.AreEqual(2,reader.ReadInt32());
            for (int i=0;i<5;i++) reader.ReadString();
            Assert.AreEqual(4,reader.ReadInt32());
            for (int i=0;i<4;i++)
            {
                Assert.AreEqual(Names[i],reader.ReadString());
                Assert.AreEqual(i,reader.ReadInt32());
            }
            Assert.IsTrue(reader.ReadBytes(reader.ReadInt32()).SequenceEqual(gates));
            Assert.AreEqual(Triangles*3,reader.ReadInt32());
            reader.BaseStream.Position += Triangles*3*sizeof(int);
            Assert.AreEqual(6,reader.ReadInt32());
            var indices = mesh.triangles;
            var uv = mesh.uv;
            var probes = new Vector2[indices.Length];
            for (int j=0;j<indices.Length;j+=3)
            {
                var center = (uv[indices[j]]+uv[indices[j+1]]+uv[indices[j+2]])/3;
                for (int k=j;k<j+3;k++) probes[k] = Vector2.Lerp(uv[indices[k]],center,.05f);
            }
            for (int i=0;i<Names.Length;i++)
            {
                string path = Tools+Names[i]+".png";
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                Assert.AreEqual(FilterMode.Point,importer.filterMode,path);
                Assert.IsFalse(importer.mipmapEnabled || importer.sRGBTexture,path);
                int w = reader.ReadInt32(), h = reader.ReadInt32();
                var bits = reader.ReadBytes(reader.ReadInt32());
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
                ToolZoneBake.Build(4,folder+"/");
                foreach (string file in new[]{"Bindings.json","Support.bytes"})
                    Assert.IsTrue(File.ReadAllBytes(Tools+file).SequenceEqual(File.ReadAllBytes(folder+"/"+file)),file);
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }
    }
}
