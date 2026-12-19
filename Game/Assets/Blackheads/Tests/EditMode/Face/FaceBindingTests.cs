using System;
using System.IO;
using System.Linq;
using Blackheads.Face;
using Blackheads.Face.Editor;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Tests
{
    public class FaceBindingTests
    {
        const string Folder = "Assets/Blackheads/Face/";
        const string Data = Folder + "Bindings.json";
        const string Model = Folder + "Nose.fbx";
        const string Version = "6a0678248be75dccf6f2476a7f2beb5336d1eb1083116bab636e120fe4002bda";
        static string Anchors => File.ReadAllText(Folder + "Anchors.json");
        static string Saved => File.ReadAllText(Data);
        static Transform Head => AssetDatabase.LoadAssetAtPath<GameObject>(Model).transform;
        static Mesh Skin(Transform head) => head.Find("Nose_Game").GetComponent<MeshFilter>().sharedMesh;

        [Serializable]
        struct Reference
        {
            public string mesh, meshVersion, units, space, right, up, outward;
            public FaceBinding.Anchor[] anchors;
        }

        [Test]
        public void ReferenceHasSavedBindings()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(Data);
            Assert.That(asset, Is.Not.Null, Data);
            StringAssert.Contains(Version, asset.text);
            Assert.That(asset.text.Replace("\r\n", "\n"), Is.EqualTo(BindingGenerator.Generate()));
        }

        [Test]
        public void RestoresThreeIndependentTargetsFromImportedCorners()
        {
            var face = FaceBinding.Load(Head, Anchors, Saved);
            var mesh = Skin(Head);
            var indices = mesh.triangles;
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var uv = mesh.uv;
            Assert.That(face.Count, Is.EqualTo(3));
            Assert.That(face.TryGetTarget(0, out _), Is.False);
            Assert.That(face.TryGetTarget(4, out _), Is.False);
            var loop = new LoopSession(new LoopState(1), new LoopState(2), new LoopState(3));
            var targets = new System.Collections.Generic.List<FaceBinding.Target>();
            foreach (var a in JsonUtility.FromJson<Reference>(Anchors).anchors)
            {
                var result = loop.Step(a.id, .5f, 1f / 60, false);
                Assert.That(face.TryGetTarget(result.PoreId, out var p), Is.True);
                targets.Add(p);
                Assert.That(p.Id, Is.EqualTo(a.id));
                Assert.That(p.Plug, Is.SameAs(Head.Find("Plug_" + a.name)));
                int i = indices[p.Triangle * 3], j = indices[p.Triangle * 3 + 1], k = indices[p.Triangle * 3 + 2];
                var w = p.Weights;
                Assert.That(Mathf.Min(w.x, w.y, w.z), Is.GreaterThanOrEqualTo(0));
                Assert.That(w.x + w.y + w.z, Is.EqualTo(1).Within(1e-6));
                var point = vertices[i] * w.x + vertices[j] * w.y + vertices[k] * w.z;
                Assert.That(Vector3.Distance(point, p.Position), Is.LessThan(1e-8f));
                Assert.That(Vector3.Distance(point, a.position), Is.LessThan(1e-7f));
                Assert.That(Vector3.Distance(point, Head.Find(a.name).localPosition), Is.LessThan(1e-7f));
                var normal = (normals[i] * w.x + normals[j] * w.y + normals[k] * w.z).normalized;
                Assert.That(Vector3.Distance(normal, p.Normal), Is.LessThan(1e-6f));
                Assert.That(p.Normal.magnitude, Is.EqualTo(1).Within(1e-6));
                Assert.That(Vector3.Dot(p.Normal, a.normal), Is.GreaterThan(.9999f));
                Assert.That(Vector3.Dot(Vector3.Cross(vertices[j]-vertices[i], vertices[k]-vertices[i]), normal),
                    Is.GreaterThan(0));
                Assert.That(Vector2.Distance(uv[i]*w.x + uv[j]*w.y + uv[k]*w.z, p.UV), Is.LessThan(1e-6f));
                Assert.That(Vector2.Distance(p.UV, a.uv) * 2048, Is.LessThan(.05f));
                Debug.Log($"{a.name} #{p.Triangle} offset {Vector3.Distance(point, a.position):E4} m, UV {Vector2.Distance(p.UV, a.uv)*2048:F6} px");
            }
            Assert.That(targets.Select(p => p.Triangle), Is.Unique);
            // NUnit compares Transforms as sequences of children. Compare object identity.
            Assert.AreEqual(3, targets.Select(p => p.Plug).Distinct().Count());
            Assert.That(targets.Select(p => p.Position), Is.Unique);
        }

        [Test]
        public void ForcedReimportPreservesEveryBinding()
        {
            var before = FaceBinding.Load(Head, Anchors, Saved);
            string data = Saved;
            AssetDatabase.ImportAsset(Model, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var after = FaceBinding.Load(Head, Anchors, data);
            Assert.That(BindingGenerator.Generate(), Is.EqualTo(data.Replace("\r\n", "\n")));
            for (int id = 1; id <= 3; id++)
            {
                Assert.IsTrue(before.TryGetTarget(id, out var a));
                Assert.IsTrue(after.TryGetTarget(id, out var b));
                Assert.AreEqual(a.Triangle, b.Triangle);
                Assert.AreEqual(a.Weights, b.Weights);
                Assert.AreEqual(a.Position, b.Position);
                Assert.AreEqual(a.Normal, b.Normal);
                Assert.AreEqual(a.UV, b.UV);
            }
        }

        [Test]
        public void RejectsDifferentSourceVersion()
        {
            var changed = Anchors.Replace(Version, new string('a', 64));
            StringAssert.Contains("meshVersion", Assert.Throws<InvalidDataException>(
                () => FaceBinding.Load(Head, changed, Saved)).Message);
            StringAssert.Contains("meshVersion", Assert.Throws<InvalidDataException>(
                () => FaceBinding.Generate(Head, changed, _ => true)).Message);
        }

        [TestCase("indices")]
        [TestCase("position")]
        [TestCase("uv")]
        [TestCase("normal")]
        public void RejectsChangedUnityMeshEvenAwayFromTargets(string change)
        {
            WithCopy((head, mesh) =>
            {
                if (change == "indices")
                {
                    var indices = mesh.triangles;
                    for (int i = 0; i < 3; i++)
                        (indices[i], indices[i + 3]) = (indices[i + 3], indices[i]);
                    mesh.triangles = indices;
                }
                if (change == "position") { var v = mesh.vertices; v[0].x += 1e-6f; mesh.vertices = v; }
                if (change == "normal") { var n = mesh.normals; n[0] = -n[0]; mesh.normals = n; }
                if (change == "uv") { var uv = mesh.uv; uv[0].x += 1e-6f; mesh.uv = uv; }
                StringAssert.Contains("Unity", Assert.Throws<InvalidDataException>(
                    () => FaceBinding.Load(head, Anchors, Saved)).Message);
                if (change == "indices")
                {
                    var rebuilt = FaceBinding.Generate(head, Anchors, _ => true);
                    Assert.That(FaceBinding.Load(head, Anchors, rebuilt).Count, Is.EqualTo(3));
                }
            });
        }

        [TestCase(0)]
        [TestCase(45)]
        [TestCase(60)]
        public void PicksVisibleIdsAfterMovingHeadAndReorderingChildren(int degrees)
        {
            WithCopy((head, mesh) =>
            {
                head.Find("Wing").SetAsFirstSibling();
                head.Find("Plug_Tip").SetAsLastSibling();
                head.SetPositionAndRotation(new Vector3(.3f, .1f, 1), Quaternion.Euler(7, -18, 11));
                head.localScale = Vector3.one * 2;
                var face = FaceBinding.Load(head, Anchors, Saved);
                var collider = head.Find("Nose_Game").gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh;
                Physics.SyncTransforms();
                float az = degrees * Mathf.Deg2Rad;
                var eye = head.TransformPoint(new Vector3(0, .007f, -.011f) +
                    new Vector3(Mathf.Sin(az), -.11f, -Mathf.Cos(az)).normalized * .146f);
                for (int id = 1; id <= 3; id++)
                {
                    Assert.IsTrue(face.TryGetTarget(id, out var p));
                    var toPoint = head.TransformPoint(p.Position) - eye;
                    Assert.AreEqual(id, face.Pick(collider, new Ray(eye, toPoint), .001f), p.Plug.name);
                    Assert.AreEqual(0, face.Pick(collider, new Ray(eye, -toPoint), .001f));
                    Assert.AreEqual(0, face.Pick(collider, new Ray(eye + toPoint * 2, -toPoint), .006f));
                }
            });
        }

        [Test]
        public void RebuildFindsNewTriangleNumbersForAllThreeControlHits()
        {
            WithCopy((head, mesh) =>
            {
                var indices = mesh.triangles;
                mesh.triangles = indices.Skip(3).Concat(indices.Take(3)).ToArray();
                Assert.Throws<InvalidDataException>(() => FaceBinding.Load(head, Anchors, Saved));
                var rebuilt = FaceBinding.Load(head, Anchors, FaceBinding.Generate(head, Anchors, _ => true));
                var original = FaceBinding.Load(Head, Anchors, Saved);
                var collider = head.Find("Nose_Game").gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh;
                for (int id = 1; id <= 3; id++)
                {
                    Assert.IsTrue(original.TryGetTarget(id, out var a));
                    Assert.IsTrue(rebuilt.TryGetTarget(id, out var b));
                    Assert.AreEqual(a.Triangle - 1, b.Triangle);
                    Assert.AreEqual(a.Position, b.Position);
                    var ray = new Ray(a.Position + Vector3.back * .05f, Vector3.forward);
                    Assert.AreEqual(id, rebuilt.Pick(collider, ray, .001f));
                }
            });
        }

        [Test]
        public void ReversedTriangleCannotBindThroughTheSkin()
        {
            WithCopy((head, mesh) =>
            {
                var face = FaceBinding.Load(head, Anchors, Saved);
                Assert.IsTrue(face.TryGetTarget(3, out var wing));
                var indices = mesh.triangles;
                Array.Reverse(indices, 3 * wing.Triangle, 3);
                mesh.triangles = indices;
                StringAssert.Contains("Back-facing", Assert.Throws<InvalidDataException>(
                    () => FaceBinding.Generate(head, Anchors, _ => true)).Message);
            });
        }

        [Test]
        public void RejectsWrongNormalsUvAndDuplicateMarkers()
        {
            var source = JsonUtility.FromJson<Reference>(Anchors);
            var tip = source.anchors[1];
            source.anchors[1].normal = -tip.normal;
            StringAssert.Contains("normal", Assert.Throws<InvalidDataException>(
                () => FaceBinding.Load(Head, JsonUtility.ToJson(source), Saved)).Message);
            source.anchors[1] = tip;
            source.anchors[1].uv.x += .01f;
            StringAssert.Contains("UV", Assert.Throws<InvalidDataException>(
                () => FaceBinding.Load(Head, JsonUtility.ToJson(source), Saved)).Message);
            WithCopy((head, mesh) =>
            {
                head.Find("ScaleA").name = "Wing";
                StringAssert.Contains("Duplicate", Assert.Throws<InvalidDataException>(
                    () => FaceBinding.Load(head, Anchors, Saved)).Message);
            });
        }

        [Test]
        public void RejectsOccludedTipEvenWhenFrontSurfaceIsCloseAndParallel()
        {
            WithCopy((head, mesh) =>
            {
                var tip = head.Find("Tip").localPosition;
                // A tiny flap 0.4 mm in front, approached obliquely. The frontal
                // anchor projection remains clear. Distance and normal alone pass.
                var centre = tip + new Vector3(.0007f, 0, -.0004f);
                int start = mesh.vertexCount;
                var indices = mesh.triangles;
                var normals = mesh.normals;
                var uv = mesh.uv;
                mesh.vertices = mesh.vertices.Concat(new[] {
                    centre + new Vector3(-.0003f, -.0003f, 0), centre + new Vector3(0, .0003f, 0),
                    centre + new Vector3(.0003f, -.0003f, 0) }).ToArray();
                mesh.normals = normals.Concat(Enumerable.Repeat(Vector3.back, 3)).ToArray();
                mesh.uv = uv.Concat(Enumerable.Repeat(Vector2.zero, 3)).ToArray();
                mesh.triangles = indices.Concat(new[] { start, start + 1, start + 2 }).ToArray();
                var table = FaceBinding.Generate(head, Anchors, _ => true);
                var face = FaceBinding.Load(head, Anchors, table);
                var collider = head.Find("Nose_Game").gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh;
                var ray = new Ray(tip + (centre - tip) * 100, tip - centre);
                Assert.IsTrue(collider.Raycast(ray, out var hit, 1));
                Assert.That(Vector3.Distance(hit.point, centre), Is.LessThan(1e-6f));
                Assert.AreEqual(0, face.Pick(collider, ray, .002f));

                var v = mesh.vertices;
                for (int i = start; i < v.Length; i++) v[i].x -= .0007f;
                mesh.vertices = v;
                Assert.Throws<InvalidDataException>(() => FaceBinding.Generate(head, Anchors, _ => true));
            });
        }

        [Test]
        public void RejectsExcludedZonesAndIncorrectControlData()
        {
            StringAssert.Contains("Zones", Assert.Throws<InvalidDataException>(
                () => FaceBinding.Generate(Head, Anchors, _ => false)).Message);
            foreach (var invalid in new[] { Anchors.Replace("\"m\"", "\"mm\""),
                         Anchors.Replace("\"Wing\"", "\"Tip\""), Anchors.Replace("\"id\": 2", "\"id\": 1") })
                Assert.Throws<InvalidDataException>(() => FaceBinding.Load(Head, invalid, Saved));
            WithCopy((head, mesh) =>
            {
                head.Find("Plug_Wing").localPosition = Vector3.right * .01f;
                Assert.Throws<InvalidDataException>(() => FaceBinding.Load(head, Anchors, Saved));
            });
        }

        static void WithCopy(Action<Transform, Mesh> check)
        {
            var copy = Object.Instantiate(Head.gameObject);
            var mesh = Object.Instantiate(Skin(Head));
            try
            {
                mesh.name = "Nose_Game";
                copy.transform.Find("Nose_Game").GetComponent<MeshFilter>().sharedMesh = mesh;
                check(copy.transform, mesh);
            }
            finally
            {
                Object.DestroyImmediate(copy);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
