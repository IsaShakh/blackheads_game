using System;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    // One instance per ToolsV2 run. Neither selection nor pressure is derived from a rendered mesh.
    public sealed class LoopContact : IToolHandler
    {
        public const float EntryRadiusM = .001f, HoldRadiusM = .00125f;
        const double Ramp = .4, SpeedScale = .08;
        readonly MeshCollider rest;
        readonly Camera camera;
        readonly GestureInput input;
        LoopSupport seat;
        PartKey? captured;
        double since;
        float alignment;
        Vector2 lastPixel;
        bool detached;

        public LoopContact(GestureInput input, MeshCollider rest, Camera camera) =>
            (this.input, this.rest, this.camera) = (input, rest, camera);

        public static Vector2 Offset(Rect rect, float dpi) => Vector2.up *
            Mathf.Min(.11f * rect.height, dpi > 0 ? .34f * dpi : .16f * rect.width);

        static double Load(float aim, float speed) => aim / (1 + speed / SpeedScale);

        static Drive Press(PartKey key, float aim, float speed, double elapsed) =>
            new(key, ToolCode.Loop, p: Load(aim, speed), c: 1, rampSeconds: Ramp,
                rampElapsed: Math.Clamp(elapsed, 0, Ramp));

        // Subdivide recorded movement only. Holds use the analytical clock, never a render delta.
        internal int Steps(Vector2 from, Vector2 to)
        {
            if (!camera || !rest || from == to) return 1;
            var ray = camera.ScreenPointToRay(from);
            float depth = rest.Raycast(ray, out var hit, camera.farClipPlane)
                ? camera.WorldToScreenPoint(hit.point).z : camera.WorldToScreenPoint(rest.bounds.center).z;
            Vector3 Local(Vector2 point) => rest.transform.InverseTransformPoint(
                camera.ScreenToWorldPoint(new Vector3(point.x, point.y, depth)));
            float length = Vector3.Distance(Local(from), Local(to));
            return Mathf.Clamp(Mathf.CeilToInt(length / (HoldRadiusM * .1f)), 1, 128);
        }

        public void Process(in ToolSpan span, ToolFrame output)
        {
            if (span.Cancel || span.Current[0].Phase == Phase.Ended)
            {
                Clear();
                return;
            }
            if (span.Previous.Length == 0) Clear();
            if (detached) return;
            var loop = span.Character.Loop;
            var old = captured;
            var previous = seat;
            float priorAim = alignment;
            var pixel = span.WorkingPx[0];
            bool valid = TrySeat(span, pixel, out var next, out var nextKey, out float aim, out string reason);
            if (old.HasValue && (!valid || !Nullable.Equals(old, nextKey)) &&
                span.Current[0].Phase == Phase.Moved && span.To > span.From && pixel != lastPixel)
                LocateBreak(span, old.Value, output);
            if (!valid)
            {
                output.Reason = reason;
                if (old.HasValue) output.Drives = new[] { Lost(old.Value) };
                output.Poses = new[] { new ToolPose(loop.Current.Run, span.To, ToolCode.Loop,
                    null, default, default, default, null, null, 0, 0, false) };
                Clear();
                return;
            }

            seat = next;
            captured = nextKey;
            alignment = aim;
            lastPixel = pixel;
            float speed = previous == null || span.To <= span.From ? 0 :
                (float)(Vector3.Distance(previous.Center.Position, seat.Center.Position) / (span.To - span.From));
            bool changed = previous == null || !Nullable.Equals(old, captured);
            if (changed) since = span.To;
            double age = span.To - since;
            if (changed)
            {
                if (old.HasValue) output.Drives = new[] { Lost(old.Value) };
                if (captured.HasValue)
                {
                    var enter = Press(captured.Value, alignment, 0, 0);
                    output.Drives = old.HasValue ? new[] { Lost(old.Value), enter } : new[] { enter };
                }
            }
            else if (captured.HasValue && (speed > 0 || alignment != priorAim))
            {
                // A move reports the interval that just ended. The next interval starts at rest.
                if (span.To > span.From)
                    output.Travel = Press(captured.Value, .5f * (priorAim + alignment), speed, span.From - since);
                output.Drives = new[] { Press(captured.Value, alignment, 0, age) };
            }

            float pressure = (float)(Math.Min(1, age / Ramp) * Load(1, speed));
            float compression = Mathf.Min(pressure, (float)(age / .43));
            output.Poses = new[] { new ToolPose(loop.Current.Run, span.To, ToolCode.Loop, captured,
                seat.Center.Position, seat.Axis, seat.Tangent, seat.Points,
                new[] { pressure, alignment, compression }, speed, 0, true) };
            if (!captured.HasValue) output.Reason = "surface";
        }

        // K3 commits the whole group first. F4 sees the new visible fraction on the same stamp.
        internal ToolPose Committed(ToolPose pose, Snapshot current)
        {
            if (!pose.Valid || !pose.Key.HasValue) return pose;
            foreach (var part in current.Parts)
            {
                if (!part.Key.Equals(pose.Key.Value)) continue;
                if (part.Linked)
                {
                    pose.Factors[2] *= Mathf.Lerp(1, .4f + .6f * (float)part.Volume, pose.Factors[1]);
                    return pose;
                }
                detached = true;
                return new ToolPose(pose.Run, pose.At, pose.Tool, null, pose.Center, pose.Normal,
                    pose.Tangent, pose.Points, new float[3], 0, 0, false);
            }
            return pose;
        }

        // Refine loss before the endpoint reaches K3. A deadline inside the final
        // unsupported fraction of a short movement must not produce an extraction.
        void LocateBreak(in ToolSpan span, PartKey key, ToolFrame output)
        {
            double duration = span.To - span.From;
            double low = 0, high = 1;
            var edge = seat;
            float edgeAim = alignment;
            while ((high - low) * duration > 1e-9)
            {
                double mid = (low + high) * .5;
                Vector2 pixel = Vector2.Lerp(lastPixel, span.WorkingPx[0], (float)mid);
                if (TrySeat(span, pixel, out var sample, out var selected, out float aim, out _) &&
                    selected.HasValue && selected.Value.Equals(key))
                {
                    low = mid;
                    edge = sample;
                    edgeAim = aim;
                }
                else high = mid;
            }
            output.LostAt = Math.Min(span.To, Math.Max(span.From + 1e-9, span.From + duration * high));
            if (low <= 0) return;
            float speed = (float)(Vector3.Distance(seat.Center.Position, edge.Center.Position) / (duration * low));
            output.Travel = Press(key, .5f * (alignment + edgeAim), speed, span.From - since);
        }

        bool TrySeat(in ToolSpan span, Vector2 pixel, out LoopSupport next, out PartKey? selected,
            out float aim, out string reason)
        {
            next = seat;
            selected = captured;
            aim = alignment;
            reason = "support";
            if (!rest || !rest.enabled || !camera || rest.sharedMesh != span.Character.Layout.RestMesh) return false;
            // The camera may have moved after input collection but before this batch ran.
            // Never project an old screen coordinate through a different view or head transform.
            if (!camera.worldToCameraMatrix.Equals(span.View.View) ||
                !camera.projectionMatrix.Equals(span.View.Projection) || !camera.pixelRect.Equals(span.View.Rect) ||
                !rest.transform.localToWorldMatrix.Equals(span.View.HeadToWorld))
            {
                reason = "view";
                return false;
            }
            if (span.Current[0].Phase == Phase.Stationary) return seat != null && seat.Clear(span.View);
            var ray = camera.ScreenPointToRay(pixel);
            if (!rest.Raycast(ray, out var contact, camera.farClipPlane)) return false;
            var layout = span.Character.Layout;
            var mesh = layout.Support.Geometry;
            var raw = LoopSupport.Resolve(mesh, contact);
            var center = raw;
            aim = 0;
            if (layout.PickLoop(raw, captured, span.Character.Loop, span.Support, camera,
                out var target, out var key, out float distance))
            {
                aim = 1 - Mathf.SmoothStep(0, 1, distance / HoldRadiusM);
                var point = Vector3.Lerp(raw.Position, target.Position, aim);
                var axis = Vector3.Slerp(raw.Normal, target.Normal, aim);
                if (!LoopSupport.Project(rest, mesh, point, axis, out center) ||
                    !span.Support.TryDistance(raw, center, camera, out _)) return false;
                selected = key;
            }
            else selected = null;

            next = new LoopSupport(rest, camera, input, mesh, center);
            if (!next.Seat(span.Support, seat, out reason)) return false;
            if (!next.Clear(span.View)) { reason = "ui"; return false; }
            return true;
        }

        static Drive Lost(PartKey key) => new(key, ToolCode.Loop, valid: false);

        void Clear()
        {
            detached = false;
            seat = null;
            captured = null;
            alignment = 0;
        }
    }
}
