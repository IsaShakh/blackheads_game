using System;
using System.Collections.Generic;
using System.Numerics;

namespace Blackheads.Session
{
    // One tracker per session. All coordinates are head-local, in metres.
    public sealed class TissueSweep
    {
        private readonly Dictionary<int, Vector3> loose = new();
        private readonly HashSet<int> collected = new();

        internal int CollectedCount => collected.Count;
        internal bool IsCollected(int poreId) => collected.Contains(poreId);

        internal bool TryGetLoosePosition(int poreId, out Vector3 position) =>
            loose.TryGetValue(poreId, out position);

        public void Track(DetachedPlug plug, Vector3 position) => TryTrack(plug, position);

        // The plug may move after detachment. A late position update cannot undo pickup.
        internal bool TryTrack(DetachedPlug plug, Vector3 position)
        {
            if (plug == null) throw new ArgumentNullException(nameof(plug));
            CheckPoint(position, nameof(position));
            if (IsCollected(plug.PoreId)) return false;
            loose[plug.PoreId] = position;
            return true;
        }

        public IReadOnlyList<int> Collect(Vector3 from, Vector3 to, float radius) =>
            Collect(from, to, radius, null);

        // The surface can veto a nearby ID across a fold on this segment only.
        public IReadOnlyList<int> Collect(Vector3 from, Vector3 to, float radius, Predicate<int> isVisible)
        {
            CheckPoint(from, nameof(from));
            CheckPoint(to, nameof(to));
            if (!float.IsFinite(radius) || radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));

            double dx = (double)to.X - from.X, dy = (double)to.Y - from.Y, dz = (double)to.Z - from.Z;
            double lengthSquared = dx * dx + dy * dy + dz * dz;
            // A tangent can round differently in the cross product and at a segment end.
            // Allow eight double rounding units, well below one float step. Zero stays zero.
            const double edgeTolerance = 8.0 / (1L << 52);
            double radiusSquared = (double)radius * radius * (1 + edgeTolerance);
            List<int> hits = null;
            foreach (var entry in loose)
            {
                if (!Touches(entry.Value)) continue;
                if (isVisible != null && !isVisible(entry.Key)) continue;
                (hits ??= new List<int>()).Add(entry.Key);
            }

            if (hits == null) return Array.Empty<int>();
            foreach (int id in hits)
            {
                loose.Remove(id);
                collected.Add(id);
            }
            return hits;

            bool Touches(Vector3 point)
            {
                // Use doubles on both sides of the inclusive edge test.
                double x = (double)point.X - from.X, y = (double)point.Y - from.Y, z = (double)point.Z - from.Z;
                double projection = x * dx + y * dy + z * dz;
                if (projection <= 0) return x * x + y * y + z * z <= radiusSquared; // Also a stationary touch.
                if (projection >= lengthSquared)
                {
                    x = (double)point.X - to.X;
                    y = (double)point.Y - to.Y;
                    z = (double)point.Z - to.Z;
                    return x * x + y * y + z * z <= radiusSquared;
                }

                // Between the caps, |offset x path| is distance to the line times path length.
                double cx = y * dz - z * dy, cy = z * dx - x * dz, cz = x * dy - y * dx;
                return cx * cx + cy * cy + cz * cz <= radiusSquared * lengthSquared;
            }
        }

        private static void CheckPoint(Vector3 point, string name)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
                throw new ArgumentOutOfRangeException(name);
        }
    }
}
