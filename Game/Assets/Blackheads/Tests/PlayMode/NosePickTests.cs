using Blackheads.Gestures;
using NUnit.Framework;
using UnityEngine;

namespace Blackheads.Tests
{
    public class NosePickTests
    {
        // Binary fractions keep the two distances at the midpoint exactly equal.
        private const float Offset = 1f / 1024;
        private const float Radius = .00125f;
        private Mesh mesh;
        private MeshCollider skin;

        [SetUp]
        public void SetUp()
        {
            // Two overlapping patches of a fold. Both face the camera.
            mesh = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-4, -4, 0) * Offset, new Vector3(0, 4, 0) * Offset, new Vector3(4, -4, 0) * Offset,
                    new Vector3(-4, -4, .25f) * Offset, new Vector3(0, 4, .25f) * Offset, new Vector3(4, -4, .25f) * Offset
                },
                uv = new Vector2[6],
                triangles = new[] { 0, 1, 2, 3, 4, 5 }
            };
            mesh.RecalculateNormals();
            skin = new GameObject("Fold").AddComponent<MeshCollider>();
            skin.sharedMesh = mesh;
            Physics.SyncTransforms();
        }

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(skin.gameObject);
            Object.Destroy(mesh);
        }

        private static Ray At(float x) => new(new Vector3(x, 0, -.1f), Vector3.forward);

        private static NoseLayout.Binding Pore(int id, int x, int triangle = 0) => new()
        {
            id = id, triangle = triangle, weights = new Vector3(.25f - x * .125f, .5f, .25f + x * .125f)
        };

        private NoseLayout Layout(params NoseLayout.Binding[] entries) =>
            NoseLayout.Load(mesh, "fold", JsonUtility.ToJson(new NoseLayout.Table
            {
                unityMeshSha256 = "fold", entries = entries
            }));

        [TestCase(40, 9)]
        [TestCase(9, 40)]
        public void CloserSideWinsAndOnlyExactTieUsesLowerId(int left, int right)
        {
            var layout = Layout(Pore(left, -1), Pore(right, 1));
            Assert.That(layout.TryPick(skin, At(-Offset / 8), Radius, out var a), Is.True);
            Assert.That(a.Id, Is.EqualTo(left));
            Assert.That(layout.TryPick(skin, At(0), Offset, out var middle), Is.True);
            Assert.That(middle.Id, Is.EqualTo(9));
            Assert.That(layout.TryPick(skin, At(Offset / 8), Radius, out var b), Is.True);
            Assert.That(b.Id, Is.EqualTo(right));
            Assert.That(layout.TryPick(skin, At(0), Offset * .99f, out _), Is.False);
        }

        [Test]
        public void HiddenCenterCannotStealContactFromFartherVisibleNeighbor()
        {
            var hidden = Pore(4, 0, 1);
            var layout = Layout(hidden, Pore(8, 1));
            Assert.That(layout.TryPick(skin, At(0), Radius, out var picked), Is.True);
            Assert.That(picked.Id, Is.EqualTo(8));
            Assert.That(Layout(hidden).TryPick(skin, At(0), Radius, out picked), Is.False);
            Assert.That(picked.Id, Is.Zero);
        }

        [Test]
        public void RejectsSteepNormalEvenOnVisibleTriangle()
        {
            // Still front-facing. Only the dot product with the hit normal (0.6 < 0.7) excludes it.
            var steep = new Vector3(.8f, 0, -.6f);
            mesh.normals = new[] { steep, steep, steep, Vector3.back, Vector3.back, Vector3.back };
            Assert.That(Layout(Pore(4, 0)).TryPick(skin, At(0), Radius, out _), Is.False);
        }

        [Test]
        public void TurningTheSurfaceKeepsLocalRadiusAndRejectsBackFacingCenter()
        {
            var t = skin.transform;
            t.SetPositionAndRotation(new Vector3(0, .1f, 0), Quaternion.Euler(0, 60, 0));
            t.localScale = new Vector3(2, 1, 1);
            Physics.SyncTransforms();
            var ray = new Ray(t.TransformPoint(At(0).origin), t.forward);
            Assert.That(Layout(Pore(8, 1)).TryPick(skin, ray, Radius, out _), Is.True);

            // Within the normal cone of the hit, but facing away from this oblique ray.
            var tilted = new Vector3(.6f, 0, -.8f);
            mesh.normals = new[] { tilted, tilted, tilted, Vector3.back, Vector3.back, Vector3.back };
            var origin = t.TransformPoint(new Vector3(-.2f, 0, -.1f));
            var oblique = new Ray(origin, t.position - origin);
            Assert.That(skin.Raycast(oblique, out _, 1), Is.True);
            Assert.That(Layout(Pore(4, 0)).TryPick(skin, oblique, Radius, out _), Is.False);
        }

        [Test]
        public void MissEmptyLayoutInvalidRadiusOrDifferentMeshGiveNoTarget()
        {
            var layout = Layout(Pore(4, 0));
            Assert.That(layout.TryPick(skin, At(0), Radius, out _), Is.True);
            Assert.That(layout.TryPick(skin, At(1), Radius, out _), Is.False);
            Assert.That(Layout().TryPick(skin, At(0), Radius, out _), Is.False);
            Assert.That(layout.TryPick(skin, At(0), 0, out _), Is.False);
            Assert.That(layout.TryPick(skin, At(0), float.NaN, out _), Is.False);
            var other = Object.Instantiate(mesh);
            try
            {
                skin.sharedMesh = other;
                Assert.That(layout.TryPick(skin, At(0), Radius, out _), Is.False);
            }
            finally { Object.Destroy(other); }
        }
    }
}
