using System;
using System.Collections.Generic;
using System.Numerics;

namespace Blackheads.Session
{
    // Standalone diagnostic for detached plugs. LoopSession owns no second tracker.
    public sealed class TissueSweep
    {
        private readonly Dictionary<int, Vector3> loose = new();
        private readonly HashSet<int> collected = new();

        public void Track(DetachedPlug plug, Vector3 position)
        {
            if (plug == null) throw new ArgumentNullException(nameof(plug));
            CheckPoint(position, nameof(position));
            if (collected.Contains(plug.PoreId)) return;
            loose[plug.PoreId] = position;
        }

        public IReadOnlyList<int> Collect(Vector3 from, Vector3 to, float radius) =>
            Collect(from, to, radius, null);

        // The surface can veto a nearby ID across a fold on this segment only.
        public IReadOnlyList<int> Collect(Vector3 from, Vector3 to, float radius, Predicate<int> isVisible)
        {
            var segment = new Segment(from, to, radius);
            List<int> hits = null;
            foreach (var entry in loose)
            {
                if (!segment.Touches(entry.Value)) continue;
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
        }

        // Inclusive interval inside a swept sphere. Use double precision at the tangent
        // so a short or zero-length stroke has the same edge as the diagnostic sweep.
        public static bool Interval(Vector3 from, Vector3 to, Vector3 point, float radius,
            out double enter, out double exit)
        {
            enter = 0;
            exit = 1;
            var segment = new Segment(from, to, radius);
            if (!segment.Touches(point)) return false;
            double x = (double)to.X - from.X, y = (double)to.Y - from.Y, z = (double)to.Z - from.Z;
            double length = x*x + y*y + z*z;
            if (length == 0) return true;
            double a = (double)point.X - from.X, b = (double)point.Y - from.Y, c = (double)point.Z - from.Z;
            double along = a*x + b*y + c*z;
            double half = Math.Sqrt(Math.Max(0, along*along - length*(a*a + b*b + c*c - (double)radius*radius)));
            enter = Math.Clamp((along-half)/length, 0, 1);
            exit = Math.Clamp((along+half)/length, 0, 1);
            return true;
        }

        // Shared geometry for detached plug diagnostics and part-aware session pickup.
        internal readonly struct Segment
        {
            readonly Vector3 from, to;
            readonly double dx, dy, dz, lengthSquared, radiusSquared;

            internal Segment(Vector3 from, Vector3 to, float radius)
            {
                this.from = from;
                this.to = to;
                CheckPoint(from, nameof(from));
                CheckPoint(to, nameof(to));
                if (!float.IsFinite(radius) || radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));

                dx = (double)to.X - from.X;
                dy = (double)to.Y - from.Y;
                dz = (double)to.Z - from.Z;
                lengthSquared = dx * dx + dy * dy + dz * dz;
                // A tangent can round differently in the cross product and at a segment end.
                // Allow eight double rounding units, well below one float step. Zero stays zero.
                const double edgeTolerance = 8.0 / (1L << 52);
                radiusSquared = (double)radius * radius * (1 + edgeTolerance);
            }

            internal bool Touches(Vector3 point)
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

        internal static void CheckPoint(Vector3 point, string name)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
                throw new ArgumentOutOfRangeException(name);
        }
    }
}
