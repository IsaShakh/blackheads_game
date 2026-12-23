using System.Collections.Generic;
using System.IO;
using Blackheads.Gestures;
using Blackheads.Gestures.Editor;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public class NoseLayoutTests
    {
        private const string Face = "Assets/Blackheads/Face/";
        private const string Saved = "Assets/Blackheads/Input/NoseLayout.json";
        private Mesh mesh;
        private string hash;

        [OneTimeSetUp]
        public void LoadMesh()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Face + "Nose.fbx");
            mesh = model.transform.Find("Nose_Game").GetComponent<MeshFilter>().sharedMesh;
            hash = JsonUtility.FromJson<NoseLayout.Table>(File.ReadAllText(Face + "Bindings.json")).unityMeshSha256;
        }

        [Test]
        public void FingerprintMatchesAcceptedImportedNose()
        {
            Assert.That(new NoseLayout.Surface(mesh).Fingerprint(), Is.EqualTo(hash));
        }

        [Test]
        public void SavedLayoutRepeatsWithDistinctSpacedBindingsInsideNoseMask()
        {
            string json = NoseLayoutBaker.Generate();
            var layout = NoseLayout.Load(mesh, hash, json);
            Assert.That(layout.Count, Is.EqualTo(430));
            Assert.That(layout.TryCreateSession(out var session), Is.True);
            Assert.That(session.LayoutSeed, Is.EqualTo(20261220));
            Assert.That(session.CreateRestarted().LayoutSeed, Is.EqualTo(session.LayoutSeed));
            Assert.That(NoseLayoutBaker.Generate(), Is.EqualTo(json));
            Assert.That(File.ReadAllText(Saved).Replace("\r\n", "\n").TrimEnd(), Is.EqualTo(json));

            var mask = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                Assert.That(mask.LoadImage(File.ReadAllBytes(Face + "Maps/Zones.png")), Is.True);
                var ids = new HashSet<int>();
                var triangles = mesh.triangles;
                var vertices = mesh.vertices;
                var uv = mesh.uv;
                float closest = float.PositiveInfinity;
                for (int i = 0; i < layout.Count; i++)
                {
                    var p = layout[i];
                    Assert.That(p.Id, Is.GreaterThan(3));
                    Assert.That(ids.Add(p.Id), Is.True);
                    int k = 3 * p.Triangle;
                    int a = triangles[k], b = triangles[k + 1], c = triangles[k + 2];
                    var w = p.Weights;
                    var point = vertices[a] * w.x + vertices[b] * w.y + vertices[c] * w.z;
                    var texel = uv[a] * w.x + uv[b] * w.y + uv[c] * w.z;
                    Assert.That(p.Position, Is.EqualTo(point));
                    Assert.That(p.UV, Is.EqualTo(texel));
                    Assert.That(mask.GetPixelBilinear(texel.x, texel.y).r, Is.GreaterThanOrEqualTo(.5f));
                    for (int j = 0; j < i; j++)
                        closest = Mathf.Min(closest, Vector3.Distance(point, layout[j].Position));
                }
                TestContext.WriteLine($"Closest pair {closest * 1000:F5} mm.");
                Assert.That(closest, Is.GreaterThanOrEqualTo(.001f));
            }
            finally { Object.DestroyImmediate(mask); }
        }

        [Test]
        public void EmptyMaskSpendsOnlyTheBudgetAndAddsNoControls()
        {
            int seen = 0;
            var json = NoseLayoutBaker.Generate(_ => { seen++; return false; }, maxAttempts: 37);
            Assert.That(seen, Is.EqualTo(37));
            var empty = NoseLayout.Load(mesh, hash, json);
            Assert.That(empty.Count, Is.Zero);
            var router = new GestureRouter();
            int rotations = 0;
            router.Rotate += _ => rotations++;
            for (int run = 0; run < 2; run++)
            {
                Assert.That(empty.TryCreateSession(out var session), Is.False);
                Assert.That(session, Is.Null);
                router.Handle(1, Phase.Began, Vector2.zero, run);
                router.Handle(1, Phase.Moved, Vector2.right * 80, run + .1);
                router.Handle(1, Phase.Ended, Vector2.right * 80, run + .2);
                Assert.That(rotations, Is.EqualTo(run + 1));
            }
        }

        [Test]
        public void SavedLayoutClearsAndRestartsWithAll430Ids()
        {
            var saved = NoseLayout.Load(mesh, hash, File.ReadAllText(Saved));
            Assert.That(saved.Count, Is.EqualTo(430));
            CheckLastPoreAndRestart(saved);
        }

        private static void CheckLastPoreAndRestart(NoseLayout layout)
        {
            Assert.That(layout.TryCreateSession(out var session), Is.True);
            // The first saved ID is deliberately the last to detach.
            int last = layout[0].Id;
            var completed = new List<int>();
            var point = System.Numerics.Vector3.Zero;
            for (int run = 0; run < 2; run++)
            {
                if (run > 0) session = session.CreateRestarted();
                session.Completed += completed.Add;
                Assert.That(session.InitialCount, Is.EqualTo(layout.Count));
                Assert.That(session.Journal.Count, Is.EqualTo(1));
                Assert.That(session.Journal[0].InitialCount, Is.EqualTo(layout.Count));
                Assert.That(session.Score, Is.Zero);
                Assert.That(session.RemainingCount, Is.EqualTo(layout.Count));
                Assert.That(session.LastStep, Is.EqualTo(default(LoopResult)));
                for (int i = layout.Count - 1; i >= 0; i--)
                {
                    int id = layout[i].Id;
                    Assert.That(session.IsComplete, Is.False);
                    Assert.That(session.GetPlugState(id), Is.EqualTo(PlugState.InPore));
                    Assert.That(session.Step(id, 1, 1, false).DetachedThisStep, Is.True);
                    Assert.That(session.RemainingCount, Is.EqualTo(i));
                    Assert.That(completed.Count, Is.EqualTo(i == 0 ? run + 1 : run));
                }
                Assert.That(session.IsComplete, Is.True);
                Assert.That(completed[run], Is.EqualTo(last));
                Assert.That(session.TryTrackPlug(last, point), Is.True);
                CollectionAssert.AreEqual(new[] { last }, session.CollectWithTissue(point, point, .001f));
                Assert.That(session.Step(last, 1, 1, false).DetachedThisStep, Is.False);
                Assert.That(session.Score, Is.EqualTo(layout.Count));
                Assert.That(completed.Count, Is.EqualTo(run + 1));
                Assert.That(session.Journal.Count, Is.EqualTo(layout.Count + 3));
                var pickup = session.Journal[session.Journal.Count - 1];
                Assert.That((pickup.PoreId, pickup.LooseCount, pickup.CollectedCount),
                    Is.EqualTo((last, layout.Count - 1, 1)));
            }
        }

        [Test]
        public void BudgetFor424Of430CountsOnlyPlacedPoresAndPickupDoesNotClearAnother()
        {
            int budget = 0;
            string first = NoseLayoutBaker.Generate(_ => { budget++; return true; }, requested: 424);
            var json = NoseLayoutBaker.Generate(_ => true, requested: 430, maxAttempts: budget);
            Assert.That(json, Is.EqualTo(first));
            var layout = NoseLayout.Load(mesh, hash, json);
            Assert.That(layout.Count, Is.EqualTo(424));
            var saved = NoseLayout.Load(mesh, hash, File.ReadAllText(Saved));
            for (int i = 0; i < layout.Count; i++) Assert.That(layout[i], Is.EqualTo(saved[i]));
            TestContext.WriteLine($"424 placed on Nose_Game in {budget} attempts.");
            Assert.That(layout.TryCreateSession(out var session), Is.True);
            Assert.That(session.Score, Is.Zero);
            Assert.That(session.RemainingCount, Is.EqualTo(424));
            Assert.That(session.GetPlugState(1), Is.Null);
            int id = layout[423].Id;
            Assert.That(session.Step(id, 1, 1, false).DetachedThisStep, Is.True);
            Assert.That(session.RemainingCount, Is.EqualTo(423));
            var point = System.Numerics.Vector3.Zero;
            Assert.That(session.TryTrackPlug(id, point), Is.True);
            CollectionAssert.AreEqual(new[] { id }, session.CollectWithTissue(point, point, .001f));
            Assert.That(session.Score, Is.EqualTo(1));
            Assert.That(session.RemainingCount, Is.EqualTo(423));
            CheckLastPoreAndRestart(layout);
        }

        [Test]
        public void CannotReuseBindingsAfterMeshChanges()
        {
            var json = NoseLayoutBaker.Generate(requested: 1);
            Assert.Throws<InvalidDataException>(() => NoseLayout.Load(mesh, "different", json));
        }

        [Test]
        public void InvalidBindingsCannotBecomeExtraTargets()
        {
            var table = JsonUtility.FromJson<NoseLayout.Table>(File.ReadAllText(Saved));
            table.entries[1].id = table.entries[0].id;
            Assert.Throws<InvalidDataException>(() => NoseLayout.Load(mesh, hash, JsonUtility.ToJson(table)));
            table.entries[1].id = 2;
            Assert.Throws<InvalidDataException>(() => NoseLayout.Load(mesh, hash, JsonUtility.ToJson(table)));
            table.entries[1].id = 5;
            table.entries[1].weights = Vector3.zero;
            Assert.Throws<InvalidDataException>(() => NoseLayout.Load(mesh, hash, JsonUtility.ToJson(table)));
        }
    }
}
