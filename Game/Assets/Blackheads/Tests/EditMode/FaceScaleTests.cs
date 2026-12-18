using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Tests
{
    public class FaceScaleTests
    {
        const string Folder = "Assets/Blackheads/Face/";
        const string Model = Folder + "Nose.fbx";
        const string Version = "6a0678248be75dccf6f2476a7f2beb5336d1eb1083116bab636e120fe4002bda";
        const float Tolerance = 0.00001f;
        static readonly string[] Names = { "Bridge", "Tip", "Wing" };

        [Serializable]
        class Anchor
        {
            public string name;
            public int id;
            public Vector3 position;
            public Vector3 normal;
            public Vector2 uv;
        }

        [Serializable]
        class Manifest
        {
            public string mesh, meshVersion, units, space, right, up, outward;
            public Anchor[] anchors;
        }

        static GameObject Load()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Model);
            Assert.That(model, Is.Not.Null, Model);
            return model;
        }

        static Mesh Skin(GameObject model)
        {
            var skin = model.transform.Find("Nose_Game");
            Assert.That(skin, Is.Not.Null);
            Assert.That(skin.localToWorldMatrix.isIdentity, Is.True, "Expected head-local vertices in metres");
            return skin.GetComponent<MeshFilter>().sharedMesh;
        }

        [Test]
        public void TenMillimetresInImportedModel()
        {
            var instance = Object.Instantiate(Load());
            try
            {
                var a = instance.transform.Find("ScaleA");
                var b = instance.transform.Find("ScaleB");
                Assert.That(a, Is.Not.Null);
                Assert.That(b, Is.Not.Null);
                var distance = Vector3.Distance(a.position, b.position);
                Debug.Log($"Nose.fbx ScaleA → ScaleB = {distance:F8} m");
                Assert.That(distance, Is.EqualTo(.01f).Within(Tolerance));
                Assert.That(Vector3.Distance(b.position - a.position, Vector3.right * .01f),
                    Is.LessThan(Tolerance), "Mirrored or rotated X axis");
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        [Test]
        public void RestSurfaceMatchesBlender()
        {
            var model = Load();
            var mesh = Skin(model);
            Assert.That(mesh.name, Is.EqualTo("Nose_Game"));
            var importer = (ModelImporter)AssetImporter.GetAtPath(Model);
            Assert.That(importer.globalScale, Is.EqualTo(1f));
            Assert.That(importer.useFileScale, Is.True);
            Assert.That(importer.optimizeMeshPolygons || importer.optimizeMeshVertices, Is.False);
            Assert.That(mesh.blendShapeCount, Is.Zero);
            Assert.That(mesh.triangles.Length, Is.EqualTo(48638 * 3));
            Assert.That(mesh.vertices.Distinct().Count(), Is.EqualTo(24613), "Unique positions before UV splits");
            Assert.That(Vector3.Distance(mesh.bounds.min, new Vector3(-.07121045f, -.06097203f, -.02299323f)),
                Is.LessThan(Tolerance));
            Assert.That(Vector3.Distance(mesh.bounds.max, new Vector3(.07126652f, .06413870f, .02967846f)),
                Is.LessThan(Tolerance));
            Assert.That(mesh.normals.Length, Is.EqualTo(mesh.vertexCount));
            Assert.That(mesh.normals.All(n => Mathf.Abs(n.magnitude - 1) < .001f), Is.True);
            Assert.That(mesh.tangents.Length, Is.EqualTo(mesh.vertexCount));
            Assert.That(mesh.uv.Length, Is.EqualTo(mesh.vertexCount));
            Assert.That(mesh.uv.All(p => p.x >= 0 && p.x <= 1 && p.y >= 0 && p.y <= 1), Is.True);
            Assert.That(model.GetComponentsInChildren<MeshFilter>().Length, Is.EqualTo(4));
            foreach (var name in Names)
            {
                var plug = model.transform.Find("Plug_" + name).GetComponent<MeshFilter>().sharedMesh;
                Assert.That(plug.colors.Length, Is.EqualTo(plug.vertexCount), name);
                Assert.That(plug.colors.Min(c => c.r), Is.InRange(.03f, .06f), name);
                Assert.That(plug.colors.Max(c => c.r), Is.InRange(.8f, .86f), name);
            }
            Debug.Log($"Nose_Game {mesh.vertexCount} vertices with seams, {mesh.triangles.Length / 3} triangles");
        }

        [Test]
        public void AnchorsMatchVisibleSurface()
        {
            var data = JsonUtility.FromJson<Manifest>(File.ReadAllText(Folder + "Anchors.json"));
            Assert.That(data.mesh, Is.EqualTo("Nose_Game"));
            Assert.That(data.meshVersion, Is.EqualTo(Version));
            Assert.That(data.units, Is.EqualTo("m"));
            Assert.That(data.space, Is.EqualTo("head-local"));
            Assert.That(new[] { data.right, data.up, data.outward }, Is.EqualTo(new[] { "+X", "+Y", "-Z" }));
            Assert.That(data.anchors.Select(a => a.name), Is.EqualTo(Names));
            var model = Load();
            var mesh = Skin(model);
            var positions = new[] { new Vector3(0, .016f, -.0145022f), new Vector3(0, .001f, -.0228425f),
                new Vector3(.012f, 0, -.0153942f) };
            for (var i = 0; i < Names.Length; i++)
            {
                var a = data.anchors[i];
                Assert.That(a.id, Is.EqualTo(i + 1));
                Assert.That(Vector3.Distance(a.position, positions[i]), Is.LessThan(Tolerance), a.name);
                Assert.That(a.normal.magnitude, Is.EqualTo(1).Within(.00001f));
                Assert.That(Vector3.Distance(model.transform.Find(a.name).position, a.position),
                    Is.LessThan(Tolerance), a.name);
                CheckFrontHit(mesh, a);
            }
        }

        // Orthographic ray along +Z. Test the first visible surface, including folds.
        static void CheckFrontHit(Mesh mesh, Anchor anchor)
        {
            var v = mesh.vertices;
            var n = mesh.normals;
            var uv = mesh.uv;
            var indices = mesh.triangles;
            var depth = float.PositiveInfinity;
            var normal = Vector3.zero;
            var texel = Vector2.zero;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                var ab = v[b] - v[a];
                var ac = v[c] - v[a];
                var ap = anchor.position - v[a];
                var area = Vector3.Cross(ab, ac).z;
                if (area >= 0) continue;
                var s = Vector3.Cross(ap, ac).z / area;
                var t = Vector3.Cross(ab, ap).z / area;
                if (s < 0 || t < 0 || s + t > 1) continue;
                var z = v[a].z + ab.z * s + ac.z * t;
                if (z >= depth) continue;
                depth = z;
                normal = (n[a] * (1 - s - t) + n[b] * s + n[c] * t).normalized;
                texel = uv[a] * (1 - s - t) + uv[b] * s + uv[c] * t;
            }
            Assert.That(depth, Is.EqualTo(anchor.position.z).Within(Tolerance), anchor.name);
            Assert.That(Vector3.Dot(normal, anchor.normal), Is.GreaterThan(.9999f), anchor.name);
            Assert.That(Vector2.Distance(texel, anchor.uv) * 2048, Is.LessThan(.05f), anchor.name);
            Debug.Log($"{anchor.name} ({anchor.id}) at {anchor.position:F7}, normal {normal:F5}, UV {texel:F6}");
        }

        [TestCase("Albedo")]
        [TestCase("Normal")]
        [TestCase("Surface")]
        [TestCase("Zones")]
        [TestCase("MicroHeight")]
        public void MapsMatchSource(string name)
        {
            var path = "Maps/" + name + ".png";
            var importer = (TextureImporter)AssetImporter.GetAtPath(Folder + path);
            Assert.That(importer.textureShape, Is.EqualTo(TextureImporterShape.Texture2D), path);
            var map = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + path);
            Assert.That(map, Is.Not.Null);
            var size = name == "MicroHeight" ? 512 : 2048;
            Assert.That(map.width, Is.EqualTo(size));
            Assert.That(map.height, Is.EqualTo(size));
            Assert.That(importer.sRGBTexture, Is.EqualTo(name == "Albedo"));
            Assert.That(importer.textureType, Is.EqualTo(name == "Normal"
                ? TextureImporterType.NormalMap : TextureImporterType.Default));
            Assert.That(importer.flipGreenChannel, Is.False);
            if (name == "MicroHeight") Assert.That(map.wrapMode, Is.EqualTo(TextureWrapMode.Repeat));
            using var sha = SHA256.Create();
            var source = Path.Combine(Application.dataPath, "../../experiments/nose", path);
            Assert.That(sha.ComputeHash(File.ReadAllBytes(Folder + path)),
                Is.EqualTo(sha.ComputeHash(File.ReadAllBytes(source))));
        }

        [Test]
        public void ReimportPreservesMesh()
        {
            var mesh = Skin(Load());
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var triangles = mesh.triangles;
            var uv = mesh.uv;
            AssetDatabase.ImportAsset(Model, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            mesh = Skin(Load());
            Assert.That(mesh.vertices.SequenceEqual(vertices), Is.True, "positions");
            Assert.That(mesh.triangles.SequenceEqual(triangles), Is.True, "indices");
            Assert.That(mesh.normals.SequenceEqual(normals), Is.True, "normals");
            Assert.That(mesh.uv.SequenceEqual(uv), Is.True, "UV");
        }
    }
}
