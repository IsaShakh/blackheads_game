using System;
using System.Linq;
using System.Numerics;
using Blackheads.Session;
using NUnit.Framework;

namespace Blackheads.Tests
{
    public class PoreLayoutTests
    {
        // A 40 mm patch with one corner lifted. The mask cuts through both faces.
        private static readonly Vector3[] Patch =
        {
            Vector3.Zero, new(0.04f, 0, 0), new(0, 0.04f, 0), new(0.04f, 0.04f, 0.012f)
        };
        private static readonly int[] Faces = { 0, 1, 2, 2, 1, 3 };
        private const float Spacing = 0.001f;

        private static bool Allowed(PoreSite site) => site.Position.X >= 0.005f && site.Position.Y < 0.035f;

        [TestCase(430)]
        [TestCase(600)]
        public void ReplaysMaskedLayoutWithValidBindingsAndSpacingAcrossFaces(int requested)
        {
            int attempts = 0;
            var sites = PoreLayout.Generate(Patch, Faces, s => { attempts++; return Allowed(s); },
                requested, 42, Spacing, 10000);
            Assert.That(sites.Count, Is.EqualTo(requested));
            var replay = PoreLayout.Generate(Patch, Faces, Allowed, requested, 42, Spacing, 10000);
            CollectionAssert.AreEqual(sites, replay);

            float closest = float.PositiveInfinity;
            for (int i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                Assert.That(Allowed(site), Is.True);
                Assert.That(site.TriangleIndex, Is.InRange(0, 1));
                int k = 3 * site.TriangleIndex;
                var w = site.Barycentric;
                Assert.That(w.X >= 0 && w.Y >= 0 && w.Z >= 0, Is.True);
                Assert.That(w.X + w.Y + w.Z, Is.EqualTo(1).Within(1e-6));
                var point = Patch[Faces[k]] * w.X + Patch[Faces[k + 1]] * w.Y + Patch[Faces[k + 2]] * w.Z;
                Assert.That(Vector3.Distance(point, site.Position), Is.LessThan(1e-8f));
                for (int j = 0; j < i; j++)
                    closest = Math.Min(closest, Vector3.Distance(site.Position, sites[j].Position));
            }

            Assert.That(closest, Is.GreaterThanOrEqualTo(Spacing));
            TestContext.WriteLine($"Placed {sites.Count} in {attempts} attempts, closest pair {closest * 1000:F5} mm.");
        }

        [Test]
        public void HigherDensityKeepsExistingSitesAndChangingSeedMovesThem()
        {
            var first = PoreLayout.Generate(Patch, Faces, Allowed, 430, 0, Spacing, 10000);
            var more = PoreLayout.Generate(Patch, Faces, Allowed, 600, 0, Spacing, 10000);
            var other = PoreLayout.Generate(Patch, Faces, Allowed, 430, 1, Spacing, 10000);
            CollectionAssert.AreEqual(first, more.Take(430));
            Assert.That(other[0].Position, Is.Not.EqualTo(first[0].Position));
        }

        [Test]
        public void SamplesByThreeDimensionalAreaAndUniformlyInsideEachTriangle()
        {
            // An XY triangle, a degenerate face and a vertical YZ triangle with four times the area.
            Vector3[] vertices = { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, 2 * Vector3.UnitY, 2 * Vector3.UnitZ };
            int[] indices = { 0, 1, 2, 0, 0, 0, 0, 3, 4 };
            var sites = PoreLayout.Generate(vertices, indices, _ => true, 600, 87, 0, 600);
            Assert.That(sites.Count, Is.EqualTo(600));
            Assert.That(sites.Count(s => s.TriangleIndex == 1), Is.Zero);
            int large = sites.Count(s => s.TriangleIndex == 2);
            Assert.That(large, Is.InRange(440, 520));
            foreach (int face in new[] { 0, 2 })
            {
                var weights = sites.Where(s => s.TriangleIndex == face).Select(s => s.Barycentric).ToArray();
                var mean = weights.Aggregate(Vector3.Zero, (sum, w) => sum + w) / weights.Length;
                Assert.That(Vector3.Distance(mean, new Vector3(1f / 3)), Is.LessThan(0.09f));
            }
            TestContext.WriteLine($"Area ratio 1:4, placed {600 - large} and {large}.");
        }

        [Test]
        public void EmptyMaskConsumesOnlyTheGivenBudget()
        {
            int calls = 0;
            var sites = PoreLayout.Generate(Patch, Faces, _ => { calls++; return false; }, 600, 1, Spacing, 25);
            Assert.That(sites, Is.Empty);
            Assert.That(calls, Is.EqualTo(25));
        }

        [Test]
        public void PatchSmallerThanSpacingReturnsOnlyOneSiteAcrossBothFaces()
        {
            int calls = 0;
            var sites = PoreLayout.Generate(Patch, Faces, _ => { calls++; return true; }, 430, 42, 0.06f, 100);
            Assert.That(sites.Count, Is.EqualTo(1));
            Assert.That(calls, Is.EqualTo(100));
        }

        [Test]
        public void AttemptLimitReturnsJustThePlacedSites()
        {
            var sites = PoreLayout.Generate(Patch, Faces, _ => true, 430, 42, 0, 424);
            Assert.That(sites.Count, Is.EqualTo(424));
        }

        [Test]
        public void SpacingIncludesDepthOnTwoOverlappingProjections()
        {
            var x = Vector3.UnitX * 0.0001f;
            var y = Vector3.UnitY * 0.0001f;
            var z = Vector3.UnitZ * 0.002f;
            Vector3[] layers = { Vector3.Zero, x, y, z, z + x, z + y };
            var sites = PoreLayout.Generate(layers, new[] { 0, 1, 2, 3, 4, 5 }, _ => true, 430, 42, Spacing, 100);
            CollectionAssert.AreEquivalent(new[] { 0, 1 }, sites.Select(s => s.TriangleIndex));
        }

        [Test]
        public void NoAreaOrNoWorkSkipsTheMask()
        {
            bool Unexpected(PoreSite _) => throw new AssertionException("No candidate should be sampled.");
            Assert.That(PoreLayout.Generate(Patch, Array.Empty<int>(), Unexpected, 600, 42, Spacing, 25), Is.Empty);
            Assert.That(PoreLayout.Generate(Patch, new[] { 1, 0, 1 }, Unexpected, 600, 42, Spacing, 25), Is.Empty);
            Assert.That(PoreLayout.Generate(Patch, Faces, Unexpected, 0, 42, Spacing, 25), Is.Empty);
            Assert.That(PoreLayout.Generate(Patch, Faces, Unexpected, 600, 42, Spacing, 0), Is.Empty);
        }

        [Test]
        public void CollinearVerticesNeverGenerateSitesRegardlessOfIndexOrder()
        {
            // All three vertices lie on y = 3x. Subtracting the first one in float can break collinearity.
            Vector3[] line = { new(0.0014f, 0.0042f, 0), new(0.015625f, 0.046875f, 0), Vector3.Zero };
            foreach (var order in new[] { new[] { 0, 1, 2 }, new[] { 2, 0, 1 }, new[] { 1, 2, 0 } })
                Assert.That(PoreLayout.Generate(line, order, _ => true, 430, 42, Spacing, 10000), Is.Empty);
        }

        [Test]
        public void RejectsInvalidLimitsAndMissingMask()
        {
            Assert.Throws<ArgumentNullException>(() => PoreLayout.Generate(Patch, Faces, null, 1, 0, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => PoreLayout.Generate(Patch, Faces, Allowed, -1, 0, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => PoreLayout.Generate(Patch, Faces, Allowed, 1, 0, 0, -1));
            foreach (float distance in new[] { -1f, float.NaN, float.PositiveInfinity })
                Assert.Throws<ArgumentOutOfRangeException>(() =>
                    PoreLayout.Generate(Patch, Faces, Allowed, 1, 0, distance, 1));
        }

        [Test]
        public void RejectsIncompleteFacesBadIndicesAndNonFiniteGeometryBeforeSampling()
        {
            Assert.Throws<ArgumentException>(() => PoreLayout.Generate(Patch, new[] { 0, 1 }, Allowed, 1, 0, 0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                PoreLayout.Generate(Patch, new[] { 0, 1, Patch.Length }, Allowed, 1, 0, 0, 1));
            var invalid = (Vector3[])Patch.Clone();
            invalid[3] = new Vector3(float.NaN, 0, 0);
            Assert.Throws<ArgumentException>(() => PoreLayout.Generate(invalid, Faces, Allowed, 1, 0, 0, 1));
        }
    }
}
