using System;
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
    public sealed class SupportBakeTests
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        const int N = 208652;
        static readonly string[] Masks = { "nose", "left-cheek", "right-cheek", "Zones", "Exclude" };
        static Mesh Rest => AssetDatabase.LoadAssetAtPath<GameObject>(Root + "Face02.fbx")
            .transform.Find("Face02").GetComponent<MeshFilter>().sharedMesh;

        // Read as a consumer would. Keep this independent of the Editor writer and of K6.
        sealed class Package
        {
            public readonly byte[] Gates;
            public readonly int[] Twin = new int[3 * N];
            readonly int[] width = new int[5], height = new int[5];
            readonly byte[][] planes = new byte[5][];

            public Package(byte[] bytes)
            {
                Assert.That(bytes.Length, Is.GreaterThan(2 * N), "Missing Face02 support data");
                using var reader = new BinaryReader(new MemoryStream(bytes));
                Assert.AreEqual(2, reader.ReadInt32());
                Assert.AreEqual("8de2da184772b3a921a091d6d95c81d33c7100aefde929a40ed146b45880b6e3", reader.ReadString());
                Assert.AreEqual("81173448e0eeadcfb22553f930bf8e3379d60ecf46621c78e39d2f25c6ed44d2", reader.ReadString());
                Assert.AreEqual("d2ea9152bfb868bbdadf6a36fb9874f79b71c302a13c4da57da166a3467318be", reader.ReadString());
                Assert.AreEqual("33ad4f602243235a1af35be6fa5ff854b6935e0ec9e688549e1f808a4c612e59", reader.ReadString());
                Assert.AreEqual("", reader.ReadString());
                Assert.AreEqual(3, reader.ReadInt32());
                for (int i = 0; i < 3; i++)
                {
                    Assert.AreEqual(Masks[i], reader.ReadString());
                    Assert.AreEqual(i, reader.ReadInt32());
                }
                Assert.AreEqual(2 * N, reader.ReadInt32());
                Gates = reader.ReadBytes(2 * N);
                Assert.AreEqual(Twin.Length, reader.ReadInt32());
                for (int i = 0; i < Twin.Length; i++) Twin[i] = reader.ReadInt32();
                Assert.AreEqual(5, reader.ReadInt32());
                for (int i = 0; i < planes.Length; i++)
                {
                    width[i] = reader.ReadInt32();
                    height[i] = reader.ReadInt32();
                    int count = (width[i] * height[i] + 7) / 8;
                    Assert.AreEqual(count, reader.ReadInt32());
                    planes[i] = reader.ReadBytes(count);
                }
                Assert.AreEqual(bytes.Length - 32, reader.BaseStream.Position);
                using var sha = SHA256.Create();
                CollectionAssert.AreEqual(sha.ComputeHash(bytes, 0, bytes.Length - 32), reader.ReadBytes(32));
            }

            public bool Bit(int mask, Vector2 uv)
            {
                int i = Mathf.FloorToInt(uv.y * height[mask]) * width[mask] + Mathf.FloorToInt(uv.x * width[mask]);
                return (planes[mask][i >> 3] & (1 << (i & 7))) != 0;
            }

            public bool Allows(int face, Vector2 uv) =>
                Gates[face] is >= 1 and <= 3 && Gates[N + face] == 0 &&
                Bit(Gates[face] - 1, uv) && Bit(3, uv) && !Bit(4, uv);
        }

        [Test]
        public void OwnerReasonAndCoverageAgree()
        {
            var rest = Rest;
            var data = new Package(SupportBake.Build(rest, Root));
            var source = File.ReadAllBytes(Root + "Eligibility.bytes");
            Assert.IsTrue(data.Gates.SequenceEqual(source));
            var node = new GameObject("Rest");
            var maps = new Texture2D[5];
            try
            {
                var collider = node.AddComponent<MeshCollider>();
                collider.sharedMesh = rest;
                var profile = AssetDatabase.LoadAssetAtPath<CharacterProfile>(Root + "Character.asset");
                var layout = profile.CreateSession(collider, new GestureRouter()).Layout;
                int validCenters = 0, unsafeAccepted = 0, accepted = 0, pngOnly = 0, otherOwner = 0;
                for (int i = 0; i < layout.Count; i++)
                {
                    var t = layout[i];
                    int owner = t.Id switch { 8 or >= 10 and <= 15 => 2, 18 or >= 20 and <= 25 => 3, _ => 1 };
                    if (source[t.Triangle] == owner && data.Allows(t.Triangle, t.UV)) validCenters++;
                }

                for (int i = 0; i < maps.Length; i++)
                {
                    maps[i] = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    Assert.IsTrue(maps[i].LoadImage(File.ReadAllBytes(Root + Masks[i] + ".png")));
                }
                int[] tri = rest.triangles;
                var uv = rest.uv;
                for (int face = 0; face < N; face++)
                {
                    int start = face * 3;
                    var center = (uv[tri[start]] + uv[tri[start + 1]] + uv[tri[start + 2]]) / 3;
                    for (int k = 0; k < 3; k++)
                    {
                        var p = Vector2.Lerp(uv[tri[start + k]], center, .05f);
                        bool On(int i)
                        {
                            var map = maps[i];
                            return map.GetPixel((int)(p.x * map.width), (int)(p.y * map.height), 0).r >= .5f;
                        }
                        int painted = On(0) ? 1 : On(1) ? 2 : On(2) ? 3 : 0;
                        bool visible = painted != 0 && On(3) && !On(4);
                        if (visible && source[N + face] != 0) pngOnly++;
                        if (visible && source[face] != 0 && painted != source[face]) otherOwner++;
                        bool safe = visible && painted == source[face] && source[N + face] == 0;
                        if (data.Allows(face, p))
                        {
                            accepted++;
                            if (!safe) unsafeAccepted++;
                        }
                        else if (safe) Assert.Fail($"Lost support at {face}/{k}");
                    }
                }
                TestContext.WriteLine($"centers={validCenters}, samples={3*N}, accepted={accepted}, unsafe={unsafeAccepted}, pngOnly={pngOnly}, otherOwner={otherOwner}");
                Assert.That((validCenters, unsafeAccepted), Is.EqualTo((22, 0)));
                Assert.That((accepted, pngOnly, otherOwner), Is.EqualTo((91202, 674, 82)));
            }
            finally
            {
                foreach (var map in maps) if (map) Object.DestroyImmediate(map);
                Object.DestroyImmediate(node);
            }
        }

        [Test]
        public void EveryEdgeHasOneReversedTwinIncludingUvSplits()
        {
            var mesh = Rest;
            var data = new Package(SupportBake.Build(mesh, Root));
            var indices = mesh.triangles;
            var vertices = mesh.vertices;
            var uv = mesh.uv;
            int seams = 0;
            int Next(int i) => i % 3 == 2 ? i - 2 : i + 1;
            for (int i = 0; i < indices.Length; i++)
            {
                int j = data.Twin[i];
                if (j < 0 || j >= indices.Length || j / 3 == i / 3 || data.Twin[j] != i ||
                    !vertices[indices[i]].Equals(vertices[indices[Next(j)]]) ||
                    !vertices[indices[Next(i)]].Equals(vertices[indices[j]]))
                    Assert.Fail($"Bad rest edge {i} -> {j}");
                if (!uv[indices[i]].Equals(uv[indices[Next(j)]])) seams++;
            }
            TestContext.WriteLine($"edges={indices.Length/2}, split corners={seams}");
            Assert.Greater(seams, 0);
        }

        static void WithCopy(Action<string> check)
        {
            string dir = Directory.CreateDirectory("Temp/F1-" + Guid.NewGuid().ToString("N")).FullName + "/";
            try
            {
                foreach (var file in Masks.Select(m => m + ".png").Concat(new[]
                         { "Bindings.json", "Diagnostic.json", "Anchors.json", "Eligibility.bytes" }))
                    File.Copy(Root + file, dir + file);
                check(dir);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void ReasonOverridesPermissivePng()
        {
            WithCopy(dir =>
            {
                var gates = File.ReadAllBytes(dir + "Eligibility.bytes");
                Assert.AreEqual(1, gates[75648]); // ID 4 at the nose tip
                gates[N + 75648] = 2;
                File.WriteAllBytes(dir + "Eligibility.bytes", gates);
                var error = Assert.Throws<InvalidDataException>(() => SupportBake.Build(Rest, dir));
                StringAssert.Contains("75648", error.Message);
            });
        }

        [Test]
        public void OneTexelExclusionBetweenAllowedSamplesSurvivesItsOwnResolution()
        {
            WithCopy(dir =>
            {
                const int width = 2049, height = 513;
                var map = new Texture2D(width, height, TextureFormat.RGB24, false, true);
                var tip = new Vector2(.3763867f, .444335f);
                int x = (int)(tip.x * width) + 2;
                try
                {
                    map.SetPixels32(new Color32[width * height]);
                    for (int y = 0; y < height; y++) map.SetPixel(x, y, Color.red);
                    File.WriteAllBytes(dir + "Exclude.png", map.EncodeToPNG());
                }
                finally { Object.DestroyImmediate(map); }
                var data = new Package(SupportBake.Build(Rest, dir));
                bool At(float column) => data.Allows(75648, new Vector2(column / width, tip.y));
                Assert.IsTrue(At(x - .5f) && At(x + 1.5f));
                Assert.IsFalse(At(x));
                Assert.IsFalse(At(x + .99f));
            });
        }

        [TestCase("81173448e0eeadcf", "91173448e0eeadcf")]
        [TestCase("d2ea9152bfb868bb", "d2ea9152bfb868ba")]
        [TestCase("8de2da184772b3a9", "8de2da184772b3a8")]
        [TestCase("\"maskIndex\": 1", "\"maskIndex\": 2")]
        [TestCase("\"triangle\": 75648", "\"triangle\": 208652")]
        [TestCase("0.24946942925453187", "-0.24946942925453187")]
        public void RejectsDamagedDiagnostic(string before, string after)
        {
            WithCopy(dir =>
            {
                string path = dir + "Diagnostic.json";
                string json = File.ReadAllText(path);
                StringAssert.Contains(before, json);
                File.WriteAllText(path, json.Replace(before, after));
                Assert.Throws<InvalidDataException>(() => SupportBake.Build(Rest, dir));
            });
        }

        [Test]
        public void TwoTargetIdsCannotShareOneCenter()
        {
            WithCopy(dir =>
            {
                string path = dir + "Diagnostic.json";
                string json = File.ReadAllText(path);
                int start = json.IndexOf("\"targets\"", StringComparison.Ordinal);
                string Location(int id)
                {
                    int target = json.IndexOf($"\"id\": {id},", start, StringComparison.Ordinal);
                    int triangle = json.IndexOf("\"triangle\"", target, StringComparison.Ordinal);
                    return json.Substring(triangle, json.IndexOf('}', triangle) - triangle);
                }
                // Keep both IDs and copy only the triangle and weights within the nose zone.
                File.WriteAllText(path, json.Replace(Location(7), Location(6)));
                var error = Assert.Throws<InvalidDataException>(() => SupportBake.Build(Rest, dir));
                StringAssert.Contains("7", error.Message);
            });
        }

        [Test]
        public void SameTriangleDoesNotGuaranteeTheSameLandmarkPosition()
        {
            WithCopy(dir =>
            {
                string path = dir + "Diagnostic.json";
                string json = File.ReadAllText(path);
                // Exchange two valid weights on ID 4 without changing the triangle, sum or zone.
                const string x = "0.24946942925453187", y = "0.5584730505943298";
                StringAssert.Contains(x, json);
                StringAssert.Contains(y, json);
                int start = json.IndexOf(x, StringComparison.Ordinal);
                string targets = json.Substring(start).Replace(x, "@swap@").Replace(y, x).Replace("@swap@", y);
                File.WriteAllText(path, json.Substring(0, start) + targets);
                Assert.Throws<InvalidDataException>(() => SupportBake.Build(Rest, dir));
            });
        }

        [Test]
        public void MatchingButStaleVersionIsNotTheAcceptedExport()
        {
            WithCopy(dir =>
            {
                foreach (string file in new[] { "Anchors.json", "Bindings.json", "Diagnostic.json" })
                {
                    string json = File.ReadAllText(dir + file);
                    File.WriteAllText(dir + file, json.Replace("81173448e0eeadcf", "91173448e0eeadcf"));
                }
                Assert.Throws<InvalidDataException>(() => SupportBake.Build(Rest, dir));
            });
        }

        [Test]
        public void RejectsChangedMeshEvenWhenCountsMatch()
        {
            var mesh = Object.Instantiate(Rest);
            try
            {
                var uv = mesh.uv;
                uv[0].x += .00001f;
                mesh.uv = uv;
                Assert.Throws<InvalidDataException>(() => SupportBake.Build(mesh, Root));
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void ReleaseMatchesCheckedInAsset()
        {
            var bytes = SupportBake.Build(Rest, Root);
            Assert.IsTrue(bytes.Length > 0 && bytes.SequenceEqual(File.ReadAllBytes(Root + "Support.bytes")));
        }
    }
}
