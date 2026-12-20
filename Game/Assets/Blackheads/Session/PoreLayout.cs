using System;
using System.Collections.Generic;
using System.Numerics;

namespace Blackheads.Session
{
    // Weights follow the original vertex order. Position is in head-local metres.
    public readonly struct PoreSite
    {
        public readonly int TriangleIndex;
        public readonly Vector3 Barycentric;
        public readonly Vector3 Position;

        internal PoreSite(int triangleIndex, Vector3 barycentric, Vector3 position)
        {
            TriangleIndex = triangleIndex;
            Barycentric = barycentric;
            Position = position;
        }
    }

    public static class PoreLayout
    {
        // Every candidate costs one attempt, including mask and spacing rejections.
        // With a fixed mesh, pure mask, seed and spacing, larger requests keep the same prefix.
        public static IReadOnlyList<PoreSite> Generate(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles,
            Predicate<PoreSite> mask, int requested, int seed, float minDistanceMeters, int maxAttempts)
        {
            if (vertices == null) throw new ArgumentNullException(nameof(vertices));
            if (triangles == null) throw new ArgumentNullException(nameof(triangles));
            if (mask == null) throw new ArgumentNullException(nameof(mask));
            if (triangles.Count % 3 != 0) throw new ArgumentException("Expected index triples.", nameof(triangles));
            if (requested < 0) throw new ArgumentOutOfRangeException(nameof(requested));
            if (maxAttempts < 0) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
            if (!float.IsFinite(minDistanceMeters) || minDistanceMeters < 0)
                throw new ArgumentOutOfRangeException(nameof(minDistanceMeters));
            if (requested == 0 || maxAttempts == 0 || triangles.Count == 0) return Array.Empty<PoreSite>();

            var cumulative = CumulativeAreas(vertices, triangles);
            double total = cumulative[cumulative.Length - 1];
            if (total == 0) return Array.Empty<PoreSite>();

            var random = new Random(seed);
            var sites = new List<PoreSite>();
            double minSquared = (double)minDistanceMeters * minDistanceMeters;
            for (int attempt = 0; attempt < maxAttempts && sites.Count < requested; attempt++)
            {
                int face = FindFace(cumulative, random.NextDouble() * total);
                int i = 3 * face;
                // Two uniformly chosen cuts give three non-negative weights summing to one.
                float u = (float)random.NextDouble(), v = (float)random.NextDouble();
                if (u > v) (u, v) = (v, u);
                var w = new Vector3(u, v - u, 1 - v);
                var point = vertices[triangles[i]] * w.X + vertices[triangles[i + 1]] * w.Y
                    + vertices[triangles[i + 2]] * w.Z;
                var site = new PoreSite(face, w, point);
                if (mask(site) && IsSpaced(sites, point, minSquared)) sites.Add(site);
            }
            return sites.AsReadOnly();
        }

        private static double[] CumulativeAreas(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles)
        {
            var cumulative = new double[triangles.Count / 3];
            double total = 0;
            for (int face = 0; face < cumulative.Length; face++)
            {
                int i = 3 * face;
                var a = Vertex(triangles[i]);
                var b = Vertex(triangles[i + 1]);
                var c = Vertex(triangles[i + 2]);
                // Twice the area works as a weight. Keep zero-width intervals to preserve face indices.
                double weight = TwiceArea(a, b, c);
                if (!double.IsFinite(weight)) throw new ArgumentException("Non-finite face area.", nameof(vertices));
                total += weight;
                cumulative[face] = total;
            }
            return cumulative;

            Vector3 Vertex(int index)
            {
                if (index < 0 || index >= vertices.Count) throw new ArgumentOutOfRangeException(nameof(triangles));
                return vertices[index];
            }
        }

        // Widen before subtracting. Rounding the edges in float can give a line a nonzero area.
        private static double TwiceArea(Vector3 a, Vector3 b, Vector3 c)
        {
            double ux = (double)b.X - a.X, uy = (double)b.Y - a.Y, uz = (double)b.Z - a.Z;
            double vx = (double)c.X - a.X, vy = (double)c.Y - a.Y, vz = (double)c.Z - a.Z;
            double x = uy * vz - uz * vy;
            double y = uz * vx - ux * vz;
            double z = ux * vy - uy * vx;
            return Math.Sqrt(x * x + y * y + z * z);
        }

        // First upper bound strictly above the draw skips even a run of degenerate faces.
        private static int FindFace(double[] cumulative, double draw)
        {
            int low = 0, high = cumulative.Length - 1;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (cumulative[mid] <= draw) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        private static bool IsSpaced(List<PoreSite> sites, Vector3 point, double minSquared)
        {
            if (minSquared == 0) return true;
            foreach (var site in sites)
            {
                double dx = (double)point.X - site.Position.X;
                double dy = (double)point.Y - site.Position.Y;
                double dz = (double)point.Z - site.Position.Z;
                if (dx * dx + dy * dy + dz * dz < minSquared) return false;
            }
            return true;
        }
    }
}
