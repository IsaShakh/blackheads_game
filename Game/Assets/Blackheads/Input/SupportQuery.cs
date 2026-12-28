using System;
using System.Collections.Generic;
using UnityEngine;

namespace Blackheads.Gestures
{
    public readonly struct Anchor
    {
        public readonly int Triangle;
        public readonly Vector3 Weights;
        public Anchor(int triangle, Vector3 weights) => (Triangle, Weights) = (triangle, weights);
    }

    // Head-local metres. Separate contours have separate contact areas.
    public readonly struct Footprint
    {
        public readonly Anchor Origin;
        public readonly Vector3[][] ContoursM, PreviousM;
        public readonly float MaxGapM;
        public Footprint(Anchor origin, Vector3[][] contoursM, float maxGapM, Vector3[][] previousM = null)
        {
            Origin = origin;
            ContoursM = contoursM;
            PreviousM = previousM;
            MaxGapM = maxGapM;
        }
    }

    public readonly struct SupportPoint
    {
        public readonly int Triangle;
        public readonly Vector3 PointM, Normal;
        public readonly float GapM;
        internal SupportPoint(int triangle, Vector3 point, Vector3 normal, float gap) =>
            (Triangle, PointM, Normal, GapM) = (triangle, point, normal, gap);
    }

    public readonly struct SupportResult
    {
        public readonly bool Valid;
        public readonly string Reason;
        public readonly int Triangle;
        public readonly SupportPoint[] Supports;

        internal SupportResult(string reason, int triangle = -1, SupportPoint[] points = null)
        {
            Reason = reason;
            Valid = reason == null;
            Triangle = triangle;
            Supports = points ?? Array.Empty<SupportPoint>();
        }
    }

    // Work in one tangent chart per footprint. A folded or incomplete chart fails closed.
    public sealed class SupportQuery
    {
        const float ToleranceM = 1e-8f;
        readonly MeshCollider rest;
        readonly SurfacePackage package;
        readonly NoseLayout.Surface mesh;
        readonly List<SupportPoint> samples = new();
        readonly List<Vector2> texels = new();
        readonly List<Vector3> scratch = new(), clipped = new(), patch = new(), screen = new();
        readonly List<Vector3> hull = new(), reach = new(), vertices = new();
        readonly Queue<int> pending = new();
        readonly HashSet<int> visited = new();
        readonly Visibility visibility;
        Vector3 origin, axisX, axisY, outward;
        HeightRange heights;
        Matrix4x4 projection, eye;
        Camera camera;

        public SupportQuery(MeshCollider rest, SurfacePackage package)
        {
            this.rest = rest;
            this.package = package ?? throw new ArgumentNullException(nameof(package));
            mesh = package.Geometry;
            visibility = new Visibility(mesh);
        }

        // The clipped segment supplies ordered edge crossings on this local chart.
        // A short chord alone cannot establish that the other endpoint is on the same sheet.
        internal bool TryDistance(in NoseLayout.Target from, in NoseLayout.Target to, Camera camera, out float distance)
        {
            distance = 0;
            var start = from.Position;
            var direction = to.Position - start;
            var segment = new Footprint(new Anchor(from.Triangle, from.Weights),
                new[] { new[] { start, to.Position } }, .0002f);
            var result = Check(segment, camera);
            if (!result.Valid) return false;
            var points = result.Supports;
            Array.Sort(points, (a, b) => Vector3.Dot(a.PointM - start, direction)
                .CompareTo(Vector3.Dot(b.PointM - start, direction)));
            Vector3 last = start;
            foreach (var point in points)
            {
                distance += Vector3.Distance(last, point.PointM);
                last = point.PointM;
            }
            return (last - to.Position).sqrMagnitude <= 1e-12f;
        }

        public SupportResult Check(in Footprint area, Camera camera)
        {
            int face = area.Origin.Triangle;
            if (!rest || rest.convex || rest.sharedMesh != package.Rest || !package.Rest)
                return new SupportResult("mesh", face);
            if (!camera || !camera.orthographic && camera.nearClipPlane <= 0) return new SupportResult("camera", face);
            if (face < 0 || face >= mesh.FaceCount) return new SupportResult("triangle", face);
            if (!NoseLayout.Surface.ValidWeights(area.Origin.Weights)) return new SupportResult("weights", face);
            if (area.ContoursM == null || area.ContoursM.Length == 0 ||
                (area.PreviousM != null && area.PreviousM.Length != area.ContoursM.Length) ||
                !(area.MaxGapM >= 0 && float.IsFinite(area.MaxGapM))) return new SupportResult("contour", face);

            this.camera = camera;
            eye = camera.worldToCameraMatrix * rest.transform.localToWorldMatrix;
            projection = camera.projectionMatrix * eye;
            var w = area.Origin.Weights;
            int k = 3 * face;
            origin = mesh.Vertex(k)*w.x + mesh.Vertex(k+1)*w.y + mesh.Vertex(k+2)*w.z;
            outward = FaceNormal(k);
            if (outward.sqrMagnitude < .5f) return new SupportResult("degenerate", face);
            axisX = Unit(mesh.Vertex(k+1) - mesh.Vertex(k));
            axisY = Vector3.Cross(outward, axisX);
            samples.Clear();
            hull.Clear();
            hull.Add(Vector3.zero);
            heights = default;
            var result = Walk(face, area.MaxGapM);
            if (!result.Valid) return result;

            float travel = 0;
            for (int i = 0; i < area.ContoursM.Length; i++)
            {
                var current = area.ContoursM[i];
                var previous = area.PreviousM?[i];
                if (current == null || current.Length == 0 ||
                    (area.PreviousM != null && (previous == null || previous.Length != current.Length)))
                    return new SupportResult("contour", face);
                for (int j = 0; j < current.Length; j++)
                {
                    if (!float.IsFinite(current[j].sqrMagnitude)) return new SupportResult("contour", face);
                    if (previous == null) continue;
                    float step = Vector3.Distance(current[j], previous[j]);
                    if (!float.IsFinite(step)) return new SupportResult("contour", face);
                    travel = Mathf.Max(travel, step);
                }
            }

            result = Sweep(area, 1);
            if (result.Valid) return new SupportResult(null, points: samples.ToArray());
            if (travel <= ToleranceM) return result;

            // BFS order is not time order. Only on a failed sweep, find the shortest failing
            // prefix across all contours. Each prefix still tests the entire swept area.
            float low = 0, high = 1;
            while ((high - low)*travel > ToleranceM)
            {
                float mid = (low + high) * .5f;
                if (mid == low || mid == high) break;
                samples.Clear();
                var prefix = Sweep(area, mid);
                if (prefix.Valid) low = mid;
                else { high = mid; result = prefix; }
            }
            return result;
        }

        SupportResult Sweep(in Footprint area, float fraction)
        {
            for (int i = 0; i < area.ContoursM.Length; i++)
            {
                // The convex envelope contains the complete linear sweep, including the interior
                // between corresponding edges. Use separate contours for disjoint contact patches.
                var current = area.ContoursM[i];
                var previous = area.PreviousM?[i];
                vertices.Clear();
                for (int j = 0; j < current.Length; j++)
                {
                    if (previous != null) vertices.Add(InChart(previous[j]));
                    vertices.Add(InChart(fraction == 1 ? current[j] :
                        Vector3.LerpUnclamped(previous[j], current[j], fraction)));
                }
                Hull(vertices, hull);
                heights = new HeightRange(vertices, hull);
                var result = Walk(area.Origin.Triangle, area.MaxGapM);
                if (!result.Valid) return result;
            }
            return new SupportResult(null);
        }

        Vector3 InChart(Vector3 point)
        {
            var v = point - origin;
            return new Vector3(Vector3.Dot(axisX, v), Vector3.Dot(axisY, v), Vector3.Dot(outward, v));
        }

        // Projecting the sweep to XY can drop vertices with distinct heights. Bound both
        // sides of the sweep relative to a fitted plane. For a flat tool this bound is exact.
        readonly struct HeightRange
        {
            readonly Vector3 origin;
            readonly double dx, dy, min, max;

            internal HeightRange(List<Vector3> points, List<Vector3> outline)
            {
                origin = outline[0];
                dx = dy = min = max = 0;
                if (outline.Count > 1)
                {
                    var u = outline[1] - origin;
                    var v = outline[outline.Count-1] - origin;
                    double det = (double)u.x*v.y - (double)u.y*v.x;
                    if (det != 0)
                    {
                        dx = ((double)u.z*v.y - (double)u.y*v.z) / det;
                        dy = ((double)u.x*v.z - (double)u.z*v.x) / det;
                    }
                    else if (Math.Abs(u.x) > Math.Abs(u.y)) dx = (double)u.z/u.x;
                    else if (u.y != 0) dy = (double)u.z/u.y;
                }
                foreach (var p in points)
                {
                    double difference = p.z - Height(p);
                    min = Math.Min(min, difference);
                    max = Math.Max(max, difference);
                }
            }

            double Height(Vector3 p) => origin.z + dx*(p.x-origin.x) + dy*(p.y-origin.y);

            internal float Gap(Vector3 p, float surface)
            {
                double d = Height(p) - surface;
                return (float)Math.Max(Math.Abs(d+min), Math.Abs(d+max));
            }
        }

        // Unity's Vector3.normalized treats the cross product of small triangles as zero.
        static Vector3 Unit(Vector3 v) => v.sqrMagnitude > 0 ? v / v.magnitude : Vector3.zero;
        Vector3 FaceNormal(int k) => Unit(Vector3.Cross(mesh.Vertex(k+1) - mesh.Vertex(k),
            mesh.Vertex(k+2) - mesh.Vertex(k)));

        SupportResult Walk(int start, float maxGap)
        {
            // Traverse from the anchor even if the tool has separate pads. Only the actual
            // footprint is tested against the masks; a missing connecting edge is never bridged.
            vertices.Clear();
            vertices.AddRange(hull);
            vertices.Add(Vector3.zero);
            Hull(vertices, reach);
            pending.Clear();
            visited.Clear();
            visited.Add(start);
            pending.Enqueue(start);
            int initial = samples.Count;
            while (pending.Count != 0)
            {
                int face = pending.Dequeue(), k = 3*face;
                var a = InChart(mesh.Vertex(k));
                var b = InChart(mesh.Vertex(k+1));
                var c = InChart(mesh.Vertex(k+2));
                double area = Side(a, b, c);
                if (!(area > 0)) return new SupportResult("fold", face);

                clipped.Clear();
                clipped.AddRange(reach);
                patch.Clear();
                patch.AddRange(hull);
                for (int j = k; j < k+3; j++)
                {
                    var plane = Inward(InChart(mesh.Vertex(j)), InChart(mesh.Vertex(SurfacePackage.Next(j))));
                    Clip(clipped, scratch, plane, ToleranceM);
                    Clip(patch, scratch, plane, ToleranceM);
                }
                if (clipped.Count == 0) continue;
                if (patch.Count != 0)
                {
                    string reason = package.GateError(face);
                    if (reason != null) return new SupportResult(reason, face);
                    var result = CheckPatch(face, a, b, c, area, maxGap);
                    if (!result.Valid) return result;
                }
                for (int j = k; j < k+3; j++)
                {
                    var plane = Inward(InChart(mesh.Vertex(j)), InChart(mesh.Vertex(SurfacePackage.Next(j))));
                    if (!Touches(clipped, plane)) continue;
                    int twin = package.Twin(j);
                    if (twin < 0)
                    {
                        foreach (var p in reach)
                            if (Distance(plane, p) < -ToleranceM) return new SupportResult("boundary", face);
                    }
                    else if (visited.Add(twin/3)) pending.Enqueue(twin/3);
                }
            }
            return samples.Count > initial ? new SupportResult(null) : new SupportResult("disconnected", start);
        }

        SupportResult CheckPatch(int face, Vector3 a, Vector3 b, Vector3 c, double area, float maxGap)
        {
            int k = 3 * face;
            var normal = FaceNormal(k);
            var towardCamera = camera.orthographic ? rest.transform.InverseTransformVector(-camera.transform.forward) :
                rest.transform.InverseTransformPoint(camera.transform.position) - mesh.Vertex(k);
            if (!(Vector3.Dot(normal, towardCamera) > 0)) return new SupportResult("backface", face);

            texels.Clear();
            screen.Clear();
            foreach (var p in patch)
            {
                double x = Math.Max(0, Side(b, c, p) / area);
                double y = Math.Max(0, Side(c, a, p) / area);
                double z = Math.Max(0, Side(a, b, p) / area);
                double sum = x+y+z;
                var w = new Vector3((float)(x/sum), (float)(y/sum), (float)(z/sum));
                var target = mesh.Resolve(new NoseLayout.Binding { triangle = face, weights = w });
                if (!(Vector3.Dot(normal, target.Normal) > 0)) return new SupportResult("normal", face);
                float gap = heights.Gap(p, w.x*a.z + w.y*b.z + w.z*c.z);
                if (gap > maxGap + ToleranceM) return new SupportResult("gap", face);
                float depth = -eye.MultiplyPoint3x4(target.Position).z;
                var ndc = projection.MultiplyPoint(target.Position);
                if (!(depth >= camera.nearClipPlane && depth <= camera.farClipPlane &&
                    Mathf.Abs(ndc.x) <= 1 && Mathf.Abs(ndc.y) <= 1)) return new SupportResult("viewport", face);
                screen.Add(ndc);
                texels.Add(target.UV);
                samples.Add(new SupportPoint(face, target.Position, target.Normal, gap));
            }
            string error = package.CoverageError(face, texels);
            if (error != null) return new SupportResult(error, face);
            return visibility.Check(face, normal, screen, projection, eye, camera.nearClipPlane);
        }

        static double Side(Vector3 a, Vector3 b, Vector3 p) =>
            ((double)b.x - a.x) * ((double)p.y - a.y) - ((double)b.y - a.y) * ((double)p.x - a.x);

        static Vector4 Inward(Vector3 a, Vector3 b)
        {
            var n = Unit(new Vector3(a.y-b.y, b.x-a.x, 0));
            return new Vector4(n.x, n.y, 0, -Vector3.Dot(a, n));
        }

        static bool Touches(List<Vector3> polygon, Vector4 plane)
        {
            foreach (var p in polygon) if (Distance(plane, p) <= ToleranceM) return true;
            return false;
        }

        static float Distance(Vector4 plane, Vector3 p) =>
            plane.x*p.x + plane.y*p.y + plane.z*p.z + plane.w;

        // Sutherland-Hodgman also works for closed segments and single points.
        static void Clip(List<Vector3> polygon, List<Vector3> temp, Vector4 plane, float tolerance = 0)
        {
            if (polygon.Count == 0) return;
            temp.Clear();
            var a = polygon[polygon.Count-1];
            float da = Distance(plane, a);
            if (Mathf.Abs(da) <= tolerance) da = 0;
            foreach (var b in polygon)
            {
                float db = Distance(plane, b);
                if (Mathf.Abs(db) <= tolerance) db = 0;
                if ((da < 0) != (db < 0)) temp.Add(Vector3.LerpUnclamped(a, b, da / (da - db)));
                if (db >= 0) temp.Add(b);
                a = b;
                da = db;
            }
            polygon.Clear();
            polygon.AddRange(temp);
        }

        static void Hull(List<Vector3> source, List<Vector3> result)
        {
            source.Sort((a, b) => a.x == b.x ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
            result.Clear();
            void Add(Vector3 v, int limit)
            {
                while (result.Count >= limit && Side(result[result.Count-2], result[result.Count-1], v) <= 0)
                    result.RemoveAt(result.Count-1);
                result.Add(v);
            }
            foreach (var v in source) Add(v, 2);
            if (source.Count < 2) return;
            int lower = result.Count + 1;
            for (int i = source.Count-2; i >= 0; i--) Add(source[i], lower);
            result.RemoveAt(result.Count-1);
        }

        // A ray at the centre cannot prove visibility. Pull the screen polygon's half-planes
        // back into local space, then clip potential blockers against the entire viewing beam.
        sealed class Visibility
        {
            const int BlockSize = 8;
            readonly NoseLayout.Surface mesh;
            readonly Bounds[] blocks;
            readonly int leaves, count;
            readonly int[] faces;
            readonly List<int> candidates = new();
            readonly List<Vector4> planes = new();
            readonly List<Vector3> outline = new(), polygon = new(), temp = new();

            internal Visibility(NoseLayout.Surface mesh)
            {
                this.mesh = mesh;
                faces = new int[mesh.FaceCount];
                for (int i = 0; i < faces.Length; i++) faces[i] = i;
                if (faces.Length > BlockSize) SortSpatially();
                count = (mesh.FaceCount + BlockSize - 1) / BlockSize;
                leaves = Mathf.NextPowerOfTwo(Math.Max(1, count));
                blocks = new Bounds[leaves*2];
                for (int i = 0; i < count; i++)
                {
                    int start = i*BlockSize, end = Math.Min(mesh.FaceCount, start+BlockSize);
                    var bounds = new Bounds(mesh.Vertex(3*faces[start]), Vector3.zero);
                    for (int j = start; j < end; j++)
                        for (int k = 0; k < 3; k++) bounds.Encapsulate(mesh.Vertex(3*faces[j]+k));
                    blocks[leaves+i] = bounds;
                }
                for (int i = leaves-1; i > 0; i--)
                {
                    var bounds = blocks[2*i];
                    bounds.Encapsulate(blocks[2*i+1]);
                    bounds.Expand(2*ToleranceM);
                    blocks[i] = bounds;
                }
            }

            // Imported index order can interleave the two cheeks. Group nearby triangles
            // by Morton code. Quantisation only orders the leaves, never bounds geometry.
            void SortSpatially()
            {
                var box = new Bounds(mesh.Vertex(0), Vector3.zero);
                for (int i = 0; i < faces.Length*3; i++) box.Encapsulate(mesh.Vertex(i));
                var min = box.min;
                var max = box.max;
                var codes = new int[faces.Length];
                for (int i = 0; i < faces.Length; i++)
                {
                    var p = (mesh.Vertex(3*i)+mesh.Vertex(3*i+1)+mesh.Vertex(3*i+2))/3;
                    codes[i] = Spread(p.x,min.x,max.x) | (Spread(p.y,min.y,max.y)<<1) |
                        (Spread(p.z,min.z,max.z)<<2);
                }
                Array.Sort(codes,faces);

                static int Spread(float value, float low, float high)
                {
                    int x = (int)(Mathf.InverseLerp(low,high,value)*1023);
                    x = (x | x<<16) & 0x030000ff;
                    x = (x | x<<8) & 0x0300f00f;
                    x = (x | x<<4) & 0x030c30c3;
                    return (x | x<<2) & 0x09249249;
                }
            }

            // A 3 mm sweep clips many tiny patches. Cull entire ranges before testing
            // individual blocks, preserving the original face order and exact beam test.
            void Visit(int node)
            {
                if (!Intersects(blocks[node])) return;
                if (node >= leaves)
                {
                    int start = (node-leaves)*BlockSize;
                    for (int j = start; j < Math.Min(start+BlockSize,faces.Length); j++) candidates.Add(faces[j]);
                    return;
                }
                Visit(2*node);
                Visit(2*node+1);
            }

            internal SupportResult Check(int face, Vector3 normal, List<Vector3> screen,
                Matrix4x4 projection, Matrix4x4 eye, float near)
            {
                Hull(screen, outline);
                planes.Clear();
                Vector3 a = mesh.Vertex(face*3);
                planes.Add(new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, a)));
                planes.Add(-eye.GetRow(2) - near * eye.GetRow(3));
                // Bounding planes also cap the ends of a segment or define the ray for a point.
                Vector3 min = outline[0], max = min;
                foreach (var p in outline) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
                var w = projection.GetRow(3);
                planes.Add(projection.GetRow(0) - min.x*w);
                planes.Add(max.x*w - projection.GetRow(0));
                planes.Add(projection.GetRow(1) - min.y*w);
                planes.Add(max.y*w - projection.GetRow(1));
                if (outline.Count > 1)
                    for (int i = 0; i < outline.Count; i++)
                    {
                        var n = Inward(outline[i], outline[(i+1)%outline.Count]);
                        planes.Add(n.x*projection.GetRow(0) + n.y*projection.GetRow(1) + n.w*w);
                    }

                // Round outward. For a point or line the two opposite half-planes coincide,
                // and rounding the first cut inward could otherwise erase the whole ray.
                for (int i = 2; i < planes.Count; i++)
                {
                    var plane = planes[i];
                    plane.w += ToleranceM * ((Vector3)plane).magnitude;
                    planes[i] = plane;
                }
                candidates.Clear();
                Visit(1);
                candidates.Sort();
                foreach (int j in candidates)
                {
                    if (j == face) continue;
                    polygon.Clear();
                    for (int k = 3*j; k < 3*j+3; k++) polygon.Add(mesh.Vertex(k));
                    // Depth in front of the support is linear on the clipped polygon.
                    for (int k = 1; k < planes.Count && polygon.Count > 0; k++)
                        Clip(polygon, temp, planes[k]);
                    bool sameDepth = false;
                    foreach (var p in polygon)
                    {
                        float depth = Vector3.Dot(normal, p-a);
                        if (depth > ToleranceM) return new SupportResult("occluded", j);
                        if (depth >= -ToleranceM) sameDepth = true;
                    }
                    if (sameDepth && OverlapsInterior(face, normal))
                        return new SupportResult("ambiguous", j);
                }
                return new SupportResult(null);
            }

            // Shared edges and vertices are legitimate depth ties. Reject an additional
            // surface at the same depth strictly inside the supporting triangle.
            bool OverlapsInterior(int face, Vector3 normal)
            {
                int start = 3*face;
                for (int i = start; i < start+3 && polygon.Count != 0; i++)
                {
                    var a = mesh.Vertex(i);
                    var inward = Unit(Vector3.Cross(normal, mesh.Vertex(SurfacePackage.Next(i))-a));
                    Clip(polygon, temp, new Vector4(inward.x, inward.y, inward.z,
                        -Vector3.Dot(inward, a) - 2*ToleranceM));
                }
                foreach (var p in polygon)
                    if (Vector3.Dot(normal, p - mesh.Vertex(start)) >= -ToleranceM) return true;
                return false;
            }

            bool Intersects(Bounds bounds)
            {
                var e = bounds.extents;
                foreach (var plane in planes)
                {
                    float radius = Mathf.Abs(plane.x)*e.x + Mathf.Abs(plane.y)*e.y + Mathf.Abs(plane.z)*e.z;
                    if (Distance(plane, bounds.center) + radius < -ToleranceM) return false;
                }
                return true;
            }
        }
    }
}
