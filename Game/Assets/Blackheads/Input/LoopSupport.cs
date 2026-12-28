using UnityEngine;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // One rigid wire. The 96 returned contacts and the two edges checked by K6 share an axis.
    internal sealed class LoopSupport
    {
        const int Count = 96;
        const float Radius = .00212f, Wire = .000135f;
        readonly MeshCollider rest;
        readonly Camera camera;
        readonly GestureInput input;
        readonly NoseLayout.Surface mesh;
        readonly Vector3[] rays = new Vector3[Count];

        internal readonly Target Center;
        internal Vector3 Axis { get; private set; }
        internal Vector3 Tangent { get; private set; }
        internal Vector3[] Points { get; } = new Vector3[Count];
        readonly Vector3[][] band = new Vector3[Count + 1][];

        internal LoopSupport(MeshCollider rest, Camera camera, GestureInput input,
            NoseLayout.Surface mesh, in Target center)
        {
            this.rest = rest;
            this.camera = camera;
            this.input = input;
            this.mesh = mesh;
            Center = center;
        }

        internal static Target Resolve(NoseLayout.Surface mesh, in RaycastHit hit) =>
            mesh.Resolve(new NoseLayout.Binding { triangle = hit.triangleIndex, weights = hit.barycentricCoordinate });

        internal static bool Project(MeshCollider rest, NoseLayout.Surface mesh, Vector3 p,
            Vector3 axis, out Target hit)
        {
            var head = rest.transform;
            var ray = new Ray(head.TransformPoint(p + axis * .003f), head.TransformVector(-axis));
            hit = default;
            if (!rest.Raycast(ray, out var sample, head.TransformVector(axis * .006f).magnitude)) return false;
            hit = Resolve(mesh, sample);
            return true;
        }

        internal bool Seat(SupportQuery support, LoopSupport previous, out string reason)
        {
            reason = "rim";
            if (!Fit()) return false;
            band[Count] = new[] { Center.Position };
            // Circumscribe the outer edge so the spaces between samples are covered as well.
            float outer = (Radius + Wire) / Mathf.Cos(Mathf.PI / Count) - Radius;
            for (int i = 0; i < Count; ++i)
            {
                int j = (i + 1) % Count;
                band[i] = new[] { Points[i] - rays[i] * Wire, Points[i] + rays[i] * outer,
                    Points[j] + rays[j] * outer, Points[j] - rays[j] * Wire };
            }
            var footprint = new Footprint(new Anchor(Center.Triangle, Center.Weights), band, .0002f, previous?.band);
            var check = support.Check(footprint, camera);
            if (!check.Valid) { reason = check.Reason; return false; }
            foreach (var p in check.Supports)
                if (Vector3.Dot(p.Normal, Axis) < .7f) return false;
            reason = null;
            return true;
        }

        // Screen-space buttons can cover the wire even when the finger and centre are clear.
        internal bool Clear(in ViewSample view)
        {
            var projection = view.Projection * view.View * view.HeadToWorld;
            Vector2 ScreenPoint(Vector3 p)
            {
                var clip = projection.MultiplyPoint(p);
                return camera.pixelRect.min + Vector2.Scale(camera.pixelRect.size,
                    new Vector2(clip.x + 1, clip.y + 1) * .5f);
            }
            var center = ScreenPoint(Center.Position);
            if (!view.SafeArea.Contains(center) || input.BlockingUi(center)) return false;
            for (int i = 0; i < Count; i++)
            {
                var edge = ScreenPoint(band[i][1]);
                if (!view.SafeArea.Contains(edge) || input.FirstButton(center, edge) <= 1) return false;
            }
            return true;
        }

        bool Fit()
        {
            Vector3 axis = Center.Normal;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (!Sample(axis, out var worst, out float cosine)) break;
                if (cosine >= .765f || attempt == 2 && cosine >= .7f) return true;
                var next = (axis + worst * (1.1f * (.765f - cosine))).normalized;
                if (Vector3.Dot(next, Center.Normal) < .94f) break;
                axis = next;
            }
            return Sample(Center.Normal, out _, out float dot) && dot >= .7f;
        }

        bool Sample(Vector3 axis, out Vector3 worst, out float cosine)
        {
            Axis = axis;
            Vector3 right = Vector3.Cross(axis, Mathf.Abs(axis.y) < .99f ? Vector3.up : Vector3.forward).normalized;
            float bias = Mathf.SmoothStep(-.46f, .46f, (Center.Position.x + .010f) / .020f);
            Tangent = (Vector3.Cross(axis, right) + right * bias).normalized;
            var across = Vector3.Cross(axis, Tangent);
            worst = axis;
            cosine = 1;
            for (int i = 0; i < Count; i++)
            {
                float angle = 2 * Mathf.PI * i / Count;
                var radial = Tangent * Mathf.Cos(angle) + across * Mathf.Sin(angle);
                if (!Project(rest, mesh, Center.Position + radial * Radius, axis, out var hit)) return false;
                float dot = Vector3.Dot(axis, hit.Normal);
                if (dot < cosine) { worst = hit.Normal; cosine = dot; }
                Points[i] = hit.Position;
                rays[i] = Vector3.ProjectOnPlane(radial, hit.Normal).normalized;
            }
            return true;
        }
    }
}
