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
        const int ZoneCount = 7;
        static readonly string[] Names = { "nose","left-cheek","right-cheek","forehead","glabella","chin","jaw","Zones","Exclude" };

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
                    Is.EqualTo(new[]{"nose","left-cheek","right-cheek","forehead","glabella","chin","jaw"}));
                Assert.Zero(live.Loop.InitialCount);
                Assert.IsNotEmpty(live.Zones[3].ControlPoints);
                for (int i=0;i<ZoneCount;i++)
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
                    geometry.Fingerprint(),"",Names.Take(ZoneCount).ToArray(),new[]{0,1,2,3,4,5,6});
                Assert.IsTrue(SurfacePackage.TryOpen(surface.sharedMesh,header,data,gates,out var opened).Valid);
                Assert.AreEqual(live.Layout.Support.SupportHash,opened.SupportHash);
                Assert.IsFalse(SurfacePackage.TryOpen(surface.sharedMesh,header,data,prior,out _).Valid);
                Assert.IsFalse(SurfacePackage.TryOpen(surface.sharedMesh,header,
                    File.ReadAllBytes(Root+"Support.bytes"),prior,out _).Valid);
                var stage6 = (byte[])gates.Clone();
                var stage5 = (byte[])gates.Clone();
                int ownerChanges = 0, unsafeAccepted = 0, forehead = 0, glabella = 0, chin = 0;
                for (int t = 0; t < Triangles; ++t)
                {
                    int owner = gates[t], reason = gates[Triangles+t];
                    if (prior[t] != 0 && (owner != prior[t] || reason != prior[Triangles+t])) ownerChanges++;
                    if (owner == 4) forehead++;
                    if (owner == 5) glabella++;
                    if (owner == 7)
                    {
                        stage5[t] = stage6[t] = 0;
                        stage5[Triangles+t] = stage6[Triangles+t] = 1;
                    }
                    if (owner == 6)
                    {
                        // Only the old out-of-scope (0,1) triangles may be opened.
                        stage5[t] = 0;
                        stage5[Triangles+t] = 1;
                        chin++;
                    }
                    if ((owner == 0) != (reason != 0) || owner > ZoneCount || prior[t] == 0 && owner is > 0 and < 4 ||
                        owner >= 5 && prior[Triangles+t] != 1)
                        unsafeAccepted++;
                }
                using var sha = SHA256.Create();
                Assert.AreEqual("fd397c632863d5b38708b5800ddecfffc7c116fee610f8dea295371b8d0b9f3b",
                    System.BitConverter.ToString(sha.ComputeHash(stage6)).Replace("-","").ToLowerInvariant());
                Assert.AreEqual(3478,gates.Take(Triangles).Count(i => i == 7));
                Assert.AreEqual("fd5c972be4198c901d7596afe2ba51bd7991c88577bc00f4915f157f0d482e34",
                    System.BitConverter.ToString(sha.ComputeHash(stage5)).Replace("-","").ToLowerInvariant());
                var stage4 = (byte[])stage5.Clone();
                for (int t = 0; t < Triangles; ++t)
                    if (stage4[t] == 5)
                    {
                        stage4[t] = 0;
                        stage4[Triangles+t] = 1;
                    }
                Assert.AreEqual("8865bc28200f74c5d948e38928e345130a3ef3c309d40a67f321a5bd5f552d98",
                    System.BitConverter.ToString(sha.ComputeHash(stage4)).Replace("-","").ToLowerInvariant());
                Assert.AreEqual(2836,forehead);
                Assert.AreEqual(499,glabella);
                Assert.AreEqual(809,chin);
                Assert.AreEqual("2e2d0f3966da06717e934e6c33c3d21c544c5481446d7870d287637f046df968",live.MasksVersion);
                Assert.AreEqual("a33e7ffdb2f8edae4f3fd9514abff88df5728fbc0b5f6cd7d144d0592b483b2c",live.ControlPointsVersion);
                Assert.AreEqual("a2cd8a9ea516e567523f7745ff4c45dc6e67e669e09152de00c1a2b15ba2fdd6",opened.SupportHash);
                CollectionAssert.AreEqual(Enumerable.Range(25,7),live.Zones[3].ControlPoints.Select(p => p.Id));
                CollectionAssert.AreEqual(Enumerable.Range(32,10),live.Zones[4].ControlPoints.Select(p => p.Id));
                CollectionAssert.AreEqual(Enumerable.Range(42,10),live.Zones[5].ControlPoints.Select(p => p.Id));
                CollectionAssert.AreEqual(Enumerable.Range(52,10),live.Zones[6].ControlPoints.Select(p => p.Id));
                Assert.AreEqual(61,live.Zones.Sum(z => z.ControlPoints.Count));
                Assert.AreEqual(22,original.Layout.Count);
                for (int i = 0; i < original.Layout.Count; i++)
                {
                    var p = original.Layout[i];
                    Assert.IsTrue(original.TryGetPoreZone(p.Id,out var zone));
                    Assert.AreEqual(zone,Names[gates[p.Triangle]-1]);
                }
                foreach (var p in live.Zones.Skip(3).SelectMany(z => z.ControlPoints))
                {
                    int owner = p.Id < 30 ? 4 : p.Id is >= 32 and <= 35 ? 5 : p.Id is >= 42 and <= 44 ? 6 :
                        p.Id is >= 52 and <= 54 or >= 57 and <= 59 ? 7 : 0;
                    Assert.AreEqual(owner,gates[p.Triangle]);
                    Assert.AreEqual(owner != 0 ? 0 : p.Id < 32 ? 2 : 1,gates[Triangles+p.Triangle]);
                    Assert.That(p.Weights.x+p.Weights.y+p.Weights.z,Is.EqualTo(1).Within(1e-6));
                    Assert.GreaterOrEqual(Mathf.Min(p.Weights.x,p.Weights.y,p.Weights.z),0);
                }
                CheckCoverage(data,gates,surface.sharedMesh,header,stage5,stage6,ref unsafeAccepted);
                TestContext.WriteLine($"Forehead {forehead}, glabella {glabella}, chin {chin}, " +
                    $"changed {ownerChanges}, unsafe {unsafeAccepted}, {3*Triangles} probes per plane");
                Assert.That((ownerChanges,unsafeAccepted), Is.EqualTo((0,0)));
            }
            finally { Object.DestroyImmediate(head); }
        }

        [Test]
        public void ChinChecksCellsBothEdgesAndTheHiddenSlope()
        {
            var head = new GameObject("Chin support");
            var eye = new GameObject("Support camera");
            try
            {
                var rest = head.AddComponent<MeshCollider>();
                rest.sharedMesh = AssetDatabase.LoadAssetAtPath<GameObject>(Root+"Face02.fbx")
                    .transform.Find("Face02").GetComponent<MeshFilter>().sharedMesh;
                Physics.SyncTransforms();
                var live = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root+"ToolsProfile.asset")
                    .CreateSession(rest,new GestureRouter());
                Assert.IsTrue(live.SelectZone("chin"));
                var points = live.Zones[5].ControlPoints;
                var query = new SupportQuery(rest,live.Layout.Support);
                var geometry = new NoseLayout.Surface(rest.sharedMesh);
                var camera = eye.AddComponent<Camera>();
                camera.enabled = false;
                camera.nearClipPlane = .001f;
                camera.aspect = 9f/16;
                var center = points.Single(p => p.Id==42);
                var right = Vector3.Cross(center.Normal,Vector3.up).normalized;
                var down = Vector3.Cross(center.Normal,right);
                void Aim(Vector3 axis) => eye.transform.SetPositionAndRotation(center.Position+axis*.116f,
                    Quaternion.LookRotation(-axis));
                Aim(center.Normal);

                NoseLayout.Target Project(Vector3 position,Vector3 axis)
                {
                    Assert.IsTrue(rest.Raycast(new Ray(position+axis*.003f,-axis),out var hit,.006f));
                    return geometry.Resolve(new NoseLayout.Binding
                        { triangle = hit.triangleIndex, weights = hit.barycentricCoordinate });
                }
                SupportResult Check(NoseLayout.Target p,params Vector3[][] area) =>
                    query.Check(new Footprint(new Anchor(p.Triangle,p.Weights),area,.00025f),camera);
                foreach (var p in points)
                    Assert.AreEqual(p.Id<=44,Check(p,new[]{p.Position}).Valid,$"Chin ID {p.Id}");

                // T7 uses 24 separate cells. K6 must visit the clipped interior and
                // both sides of each material diagonal, even between contact nodes.
                var nodes = new Vector3[3,13];
                for (int r=0;r<=2;r++)
                for (int c=0;c<=12;c++)
                    nodes[r,c] = Project(center.Position+right*((c-6)*.001f)+down*((r-1)*.002f),
                        center.Normal).Position;
                int samples = 0;
                float gap = 0;
                foreach (float degrees in new[]{0,45,-45,60,-60})
                {
                    // Oblique cameras only check support visibility. The T7 tool
                    // applies a separate .7 view cosine for actual placement.
                    Aim(Quaternion.AngleAxis(degrees,down)*center.Normal);
                    for (int r=0;r<2;r++)
                    for (int col=0;col<12;col++)
                    {
                        var a = nodes[r,col];
                        var b = nodes[r,col+1];
                        var c = nodes[r+1,col];
                        var d = nodes[r+1,col+1];
                        var origin = Project((a+b+c+d)*.25f,center.Normal);
                        var result = Check(origin,new[]{a,b,c},new[]{d,c,b});
                        Assert.IsTrue(result.Valid,$"Chin {degrees}° [{r},{col}] {result.Reason} {result.Triangle}");
                        samples += result.Supports.Length;
                        foreach (var point in result.Supports)
                        {
                            gap = Mathf.Max(gap,point.GapM);
                            if (degrees==0)
                                Assert.Greater(Vector3.Dot(point.Normal,
                                    (eye.transform.position-point.PointM).normalized),.7f);
                        }
                    }
                }
                TestContext.WriteLine($"Chin 5 x 24 cells, {samples} clipped samples, max gap {gap*1000:F4} mm");

                // A centre-only test would pass both. Only one long edge crosses
                // the margin in each case. Use the actual skin position at the edge.
                Aim(center.Normal);
                foreach (int side in new[]{-1,1})
                {
                    var site = Project(new Vector3(0,side<0 ? -.053f : -.060f,-.006f),Vector3.back);
                    var across = Vector3.Cross(site.Normal,Vector3.Cross(site.Normal,Vector3.up).normalized);
                    var edge = Project(site.Position+side*.002f*across,site.Normal);
                    Assert.IsTrue(Check(site,new[]{site.Position}).Valid);
                    Assert.IsFalse(Check(edge,new[]{edge.Position}).Valid);
                    Assert.IsFalse(Check(site,new[]{site.Position,edge.Position}).Valid);
                }

                // Geometric support only, without prescribing a T8 gap tolerance.
                // Two valid ends must not license a bridge across the upper notch.
                bool Connected(NoseLayout.Target from,NoseLayout.Target to) =>
                    query.Check(new Footprint(new Anchor(from.Triangle,from.Weights),
                        new[]{new[]{from.Position,to.Position}},float.MaxValue),camera).Valid;
                Assert.IsTrue(Connected(points[1],points[2]));
                var left = Project(new Vector3(.011f,-.052f,-.003f),Vector3.back);
                var rightBank = Project(new Vector3(-.011f,-.052f,-.003f),Vector3.back);
                Assert.IsTrue(Check(left,new[]{left.Position}).Valid);
                Assert.IsTrue(Check(rightBank,new[]{rightBank.Position}).Valid);
                Assert.IsFalse(Connected(left,rightBank));

                // At the upper orbit limit the first hit hides the lower slope.
                Aim(Quaternion.AngleAxis(39,right)*center.Normal);
                var lower = points.Single(p => p.Id==49);
                var delta = lower.Position-eye.transform.position;
                Assert.IsTrue(rest.Raycast(new Ray(eye.transform.position,delta),out var first,delta.magnitude));
                Assert.Greater(delta.magnitude-first.distance,.002f);
                Assert.IsFalse(Check(lower,new[]{lower.Position}).Valid);
            }
            finally { Object.DestroyImmediate(eye); Object.DestroyImmediate(head); }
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
        static void CheckCoverage(byte[] data,byte[] gates,Mesh mesh,SurfaceHeader header,byte[] stage5,byte[] stage6,
            ref int unsafeAccepted)
        {
            using var reader = new BinaryReader(new MemoryStream(data));
            Assert.AreEqual(2,reader.ReadInt32());
            for (int i=0;i<5;i++) reader.ReadString();
            Assert.AreEqual(ZoneCount,reader.ReadInt32());
            for (int i=0;i<ZoneCount;i++)
            {
                Assert.AreEqual(Names[i],reader.ReadString());
                Assert.AreEqual(i,reader.ReadInt32());
            }
            Assert.IsTrue(reader.ReadBytes(reader.ReadInt32()).SequenceEqual(gates));
            Assert.AreEqual(Triangles*3,reader.ReadInt32());
            var twins = new int[Triangles*3];
            for (int i=0;i<twins.Length;i++) twins[i] = reader.ReadInt32();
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
            var previous = new CoveragePlane[7];
            var chin = new CoveragePlane[8];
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
                if (i<6) chin[i] = new CoveragePlane(w,h,bits);
                if (i==6)
                {
                    chin[6] = new CoveragePlane(w,h,(byte[])covered.Clone());
                    chin[7] = new CoveragePlane(w,h,covered.Select(b => (byte)(255-b)).ToArray());
                }
                if (i<5) previous[i] = new CoveragePlane(w,h,bits);
                if (i==5)
                {
                    // The exact stage 5 union and its complement precede the new owner.
                    previous[5] = new CoveragePlane(w,h,(byte[])covered.Clone());
                    previous[6] = new CoveragePlane(w,h,covered.Select(b => (byte)(255-b)).ToArray());
                }
                for (int j=0;j<bits.Length;j++)
                {
                    if (i<ZoneCount)
                    {
                        if ((covered[j]&bits[j]) != 0) unsafeAccepted++;
                        covered[j] |= bits[j];
                    }
                    else if (bits[j] != (i==ZoneCount ? covered[j] : 255-covered[j])) unsafeAccepted++;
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
            var oldHeader = new SurfaceHeader(header.MeshVersion,
                "39971d920437cf8a68241da55617a7b76885592213f8d3046b95aaddaac45df0",
                "5cc11db6e122131994a700e50c327116695de9d7dd4fd6115c548501402c3684",
                header.UnityMeshSha256,"",Names.Take(5).ToArray(),new[]{0,1,2,3,4});
            var oldData = SurfacePackage.Encode(oldHeader,stage5,twins,previous);
            Assert.IsTrue(SurfacePackage.TryOpen(mesh,oldHeader,oldData,stage5,out var oldPackage).Valid);
            Assert.AreEqual("aed0adee6eee6ebe503027ebe5863ae8bf2bc452c73c3698428daeefcdc49377",oldPackage.SupportHash);
            var chinHeader = new SurfaceHeader(header.MeshVersion,
                "ebb55b284695236ed7650c010077436cea77669787333aaffc93bdc527e2dc41",
                "3ef82e2c0ccbacc75eef0089164ab3e235a1f476e42d5264b7b326c85db48d5e",
                header.UnityMeshSha256,"",Names.Take(6).ToArray(),new[]{0,1,2,3,4,5});
            var chinData = SurfacePackage.Encode(chinHeader,stage6,twins,chin);
            Assert.IsTrue(SurfacePackage.TryOpen(mesh,chinHeader,chinData,stage6,out var chinPackage).Valid);
            Assert.AreEqual("152c36e3968e8361df3938754af84a49f2117aba3ba2fcd2842365d6b608ec9a",chinPackage.SupportHash);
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
                Assert.Throws<InvalidDataException>(() => ToolZoneBake.Build(5,folder+"/"));
                Assert.Throws<InvalidDataException>(() => ToolZoneBake.Build(6,folder+"/"));
                ToolZoneBake.Build(7,folder+"/");
                foreach (string file in new[]{"Bindings.json","Support.bytes"})
                    Assert.IsTrue(File.ReadAllBytes(Tools+file).SequenceEqual(File.ReadAllBytes(folder+"/"+file)),file);
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }
    }
}
