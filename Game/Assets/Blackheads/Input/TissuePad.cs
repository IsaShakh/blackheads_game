using Blackheads.Session;
using UnityEngine;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // A soft pad may hang over an edge. Prove each loaded strip from the centre
    // independently, using exactly the rest surface, coverage and first-hit test of K6.
    internal sealed class TissuePad
    {
        const float Gap = .0001f, MinDot = .7f;
        readonly MeshCollider rest;
        readonly Camera camera;
        readonly GestureInput input;
        readonly SupportQuery support;
        readonly NoseLayout.Surface mesh;
        readonly Transform head;

        internal TissuePad(MeshCollider rest, Camera camera, GestureInput input, SupportQuery support,
            NoseLayout.Surface mesh)
        {
            this.rest = rest;
            this.camera = camera;
            this.input = input;
            this.support = support;
            this.mesh = mesh;
            head = rest.transform;
        }

        internal TissuePose Pose(in Target p) => new(p.Position, p.Normal,
            head.InverseTransformDirection(camera.transform.up), head.InverseTransformDirection(camera.transform.right));

        internal int Steps(Vector2 a, Vector2 b, float radius)
        {
            float depth = camera.WorldToScreenPoint(rest.bounds.center).z;
            Vector3 Local(Vector2 px) => head.InverseTransformPoint(camera.ScreenToWorldPoint(new Vector3(px.x, px.y, depth)));
            return Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(Local(a), Local(b)) / (.25f * radius)), 1, 256);
        }

        internal bool TryCenter(Vector2 px, out Target center)
        {
            center = default;
            if (!camera.pixelRect.Contains(px) || !Screen.safeArea.Contains(px) || input.BlockingUi(px) ||
                !rest.Raycast(camera.ScreenPointToRay(px), out var hit, camera.farClipPlane)) return false;
            center = LoopSupport.Resolve(mesh, hit);
            return Supported(center, new[] { center.Position });
        }

        internal bool Connected(in Target a, in Target b, float radius) =>
            Vector3.Distance(a.Position, b.Position) <= radius && Vector3.Dot(a.Normal, b.Normal) >= MinDot &&
            support.TryDistance(a, b, camera, out _);

        static Vector3 Local(System.Numerics.Vector3 p) => new(p.X, p.Y, p.Z);

        internal bool OnSheet(in Target center, in LandingData landing, out Vector2 sheet)
        {
            sheet = default;
            Vector3 point = Local(landing.PointM);
            var pixel = camera.WorldToScreenPoint(head.TransformPoint(point));
            if (pixel.z < camera.nearClipPlane || pixel.z > camera.farClipPlane ||
                !TryCenter(pixel, out var actual) || Vector3.Distance(actual.Position, point) > .00005f ||
                Vector3.Dot(actual.Normal, center.Normal) < MinDot) return false;

            // Project the same tangent strip as the outline. A sharp drop, occluder
            // or invalid texel along it narrows the patch even for visible endpoints.
            var pose = Pose(center);
            var offset = point - center.Position;
            var edge = center.Position + Vector3.ProjectOnPlane(offset, center.Normal);
            if (!Clear(center.Position, point) || !Supported(center, new[] { center.Position, edge }) ||
                !support.TryDistance(center, actual, camera, out _)) return false;
            var contour = new Vector3[landing.FootprintM.Count];
            for (int i = 0; i < contour.Length; i++) contour[i] = Local(landing.FootprintM[i]);
            var anchor = new Anchor(landing.Triangle, Local(landing.Weights));
            if (!support.Check(new Footprint(anchor, new[] { contour }, .0002f), camera).Valid) return false;
            sheet = new Vector2(Vector3.Dot(offset, pose.Right), Vector3.Dot(offset, pose.Up));
            return true;
        }

        bool Supported(in Target center, Vector3[] contour)
        {
            var anchor = new Anchor(center.Triangle, center.Weights);
            var result = support.Check(new Footprint(anchor, new[] { contour }, Gap), camera);
            if (!result.Valid) return false;
            foreach (var sample in result.Supports)
                if (Vector3.Dot(center.Normal, sample.Normal) < MinDot) return false;
            return true;
        }

        bool Clear(Vector3 center, Vector3 edge)
        {
            var px = camera.WorldToScreenPoint(head.TransformPoint(edge));
            return Screen.safeArea.Contains(px) &&
                input.FirstButton(camera.WorldToScreenPoint(head.TransformPoint(center)), px) > 1;
        }

        internal Vector3[] Outline(in Target center, float radius)
        {
            const int count = 16;
            var pose = Pose(center);
            var points = new Vector3[count];
            bool clear = true;
            for (int i = 0; i < count; i++)
            {
                float angle = 2 * Mathf.PI * i / count;
                points[i] = pose.Center + radius * (pose.Right * Mathf.Cos(angle) + pose.Up * Mathf.Sin(angle));
                clear &= Clear(pose.Center, points[i]);
            }
            if (clear && Supported(center, points)) return points;

            // Clip both rays of each fan triangle together. The minimum of adjacent
            // limits yields a subset of both certified sectors, with no bridge over a hole.
            var limits = new float[count];
            for (int i = 0; i < count; i++)
            {
                int j = (i + 1) % count;
                float lo = 0, hi = 1;
                for (int n = 0; n < 7; n++)
                {
                    float t = n == 0 ? 1 : (lo + hi) / 2;
                    var a = Vector3.Lerp(pose.Center, points[i], t);
                    var b = Vector3.Lerp(pose.Center, points[j], t);
                    if (Clear(pose.Center, a) && Clear(pose.Center, b) &&
                        Supported(center, new[] { pose.Center, a, b })) lo = t;
                    else hi = t;
                    if (lo == 1) break;
                }
                limits[i] = lo;
            }
            for (int i = 0; i < count; i++)
                points[i] = Vector3.Lerp(pose.Center, points[i], Mathf.Min(limits[i], limits[(i+count-1)%count]));
            return points;
        }
    }
}
