using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // ToolsV2 uses the same head-local sheet convention as the diagnostic adapter.
    internal sealed partial class TissueStroke : IToolHandler
    {
        readonly TissuePad pad;
        readonly HashSet<PartKey> found = new();
        readonly List<Pickup> entries = new();
        Target? previous;
        ToolPose? released;
        double began;
        bool preview;
        internal double LastSample { get; private set; }
        double measuredEnd, commitStart, commitEnd;

        internal TissueStroke(LoopSession session, MeshCollider rest, Camera view, GestureInput input,
            SupportQuery support, NoseLayout.Surface mesh)
            : this(session, rest.transform, rest, view, TissueInput.NoseRadiusM)
        {
            pad = new TissuePad(rest, view, input, support, mesh);
        }

        readonly struct Pickup
        {
            internal readonly PartKey Key;
            internal readonly double At, InputAt;
            internal readonly Vector2 Sheet;
            internal readonly Target Center;
            internal readonly Vector3 Point;
            internal Pickup(in LandingData landing, double at, Vector2 sheet, in Target center)
            {
                Key = landing.Key;
                InputAt = at;
                At = Math.Round(at * 1e9, MidpointRounding.AwayFromZero) / 1e9;
                Sheet = sheet;
                Center = center;
                Point = new Vector3(landing.PointM.X, landing.PointM.Y, landing.PointM.Z);
            }
        }

        public void Process(in ToolSpan span, ToolFrame output)
        {
            released = null;
            preview = span.Preview;
            var phase = span.Current[0].Phase;
            // Ended can have left the live path before this queued event is consumed.
            if (!view || !head || !view.worldToCameraMatrix.Equals(span.View.View) ||
                !view.projectionMatrix.Equals(span.View.Projection) || !view.pixelRect.Equals(span.View.Rect) ||
                !head.localToWorldMatrix.Equals(span.View.HeadToWorld) || !Screen.safeArea.Equals(span.View.SafeArea))
            {
                previous = null;
                output.Reason = "view";
                return;
            }
            if (span.Cancel && !span.VisiblePrefix)
            {
                previous = null;
                return;
            }
            var px = span.WorkingPx[0];
            float distance = 0;
            Vector3 shift = default;
            if (phase == Phase.Began)
            {
                previous = null;
                began = span.To;
            }

            if (phase != Phase.Stationary)
            {
                var origin = previousScreen;
                bool point = phase == Phase.Began || origin.Equals(px);
                int steps = point ? 1 : pad.Steps(origin, px, radius);
                if (point) LastSample = span.MeasuredTo;
                double from = LastSample;
                measuredEnd = span.MeasuredTo;
                commitStart = span.From;
                commitEnd = span.To;
                for (int i = 1; i <= steps; i++)
                {
                    Vector2 to = Vector2.Lerp(origin, px, (float)i / steps);
                    double at = i == steps ? measuredEnd : LastSample + (measuredEnd - LastSample) * i / steps;
                    Target? next = pad.TryCenter(to, out var end) ? end : null;
                    if (point) previous = null;
                    Travel(previousScreen, to, previous, next, from, at, point ? 0 : 14,
                        ref distance, ref shift);
                    previous = next;
                    previousScreen = to;
                    from = at;
                }
                LastSample = measuredEnd;
            }
            if (previous is Target current && !span.Cancel)
            {
                float speed = span.To > span.From ? distance / (float)(span.To - span.From) : 0;
                var pose = Contact(current, span.To, speed, shift);
                output.Poses = new[] { pose };
                if (phase == Phase.Ended) released = pose;
            }
            else output.Reason = span.Cancel ? null : "tissue support";
            if (phase == Phase.Ended || span.Cancel) previous = null;
        }

        // Split an uncertain interval from both ends. Retain the last certified
        // prefix and start a fresh patch on re-entry, never a chord through the gap.
        void Travel(Vector2 a, Vector2 b, Target? last, Target? next, double from, double at,
            int depth, ref float distance, ref Vector3 shift)
        {
            if (!last.HasValue && !next.HasValue)
            {
                // Two excluded rays can bracket an isolated landing. Probe its
                // actual projection, then certify each side independently.
                if (depth > 0 && (Island(a, b, session.Current.Landings, out float t, out var island) ||
                    Island(a, b, session.ScheduledLandings, out t, out island)))
                {
                    var px = Vector2.Lerp(a, b, t);
                    double time = from + (at-from)*t;
                    Travel(a, px, null, island, from, time, depth-1, ref distance, ref shift);
                    Travel(px, b, island, null, time, at, depth-1, ref distance, ref shift);
                }
                return;
            }
            bool connected = last.HasValue && next.HasValue && pad.Connected(last.Value, next.Value, radius);
            if (!connected && depth > 0)
            {
                var mid = (a + b) * .5f;
                double time = (from + at) / 2;
                if (!mid.Equals(a) && !mid.Equals(b))
                {
                    Target? center = pad.TryCenter(mid, out var sample) ? sample : null;
                    Travel(a, mid, last, center, from, time, depth-1, ref distance, ref shift);
                    Travel(mid, b, center, next, time, at, depth-1, ref distance, ref shift);
                    return;
                }
            }
            if (!next.HasValue) return;
            var end = next.Value;
            var start = connected ? last.Value : end;
            var delta = end.Position - start.Position;
            distance += delta.magnitude;
            shift += delta;
            var line = new Segment(start, end, a, b, connected ? from : at, at);
            Probe(line, session.Current.Landings);
            Probe(line, session.ScheduledLandings);
        }

        bool Island(Vector2 a, Vector2 b, IEnumerable<LandingData> parts, out float t, out Target island)
        {
            t = 0;
            island = default;
            var delta = b - a;
            if (delta.sqrMagnitude == 0) return false;
            foreach (var landing in parts)
            {
                if (found.Contains(landing.Key)) continue;
                var p = landing.PointM;
                Vector2 pixel = view.WorldToScreenPoint(head.TransformPoint(new Vector3(p.X, p.Y, p.Z)));
                t = Vector2.Dot(pixel - a, delta) / delta.sqrMagnitude;
                if (t > 0 && t < 1 && pad.TryCenter(Vector2.Lerp(a, b, t), out island)) return true;
            }
            return false;
        }

        readonly struct Segment
        {
            internal readonly Target A, B;
            internal readonly Vector2 Start, End;
            internal readonly double From, To;
            internal Segment(Target a, Target b, Vector2 start, Vector2 end, double from, double to) =>
                (A, B, Start, End, From, To) = (a, b, start, end, from, to);
        }

        void Probe(in Segment line, IEnumerable<LandingData> parts)
        {
            foreach (var landing in parts)
            {
                if (landing.Triangle < 0 || landing.At > line.To && !ToolDriver.SameStamp(landing.At, line.To) ||
                    found.Contains(landing.Key) ||
                    !TissueSweep.Interval(Meters(line.A.Position), Meters(line.B.Position), landing.PointM,
                        radius, out double enter, out double exit)) continue;
                double dt = line.To - line.From;
                if (dt > 0) enter = Math.Max(enter, Math.Min(1, (landing.At - line.From) / dt));
                if (enter > exit) continue;
                // A failed binding at the previous sample may be retried on fresh input,
                // but no event may be inserted into a closed K3 group.
                if (dt > 0 && enter == 0 && line.From == LastSample) enter = 1;
                if (enter > exit || !FindContact(line, landing, enter, exit, out var pickup)) continue;
                found.Add(landing.Key);
                entries.Add(pickup);
            }
        }

        // The spherical entry may be on the wrong side of a fold. Search the remaining
        // inside interval for the first supported strip, then refine that boundary.
        bool FindContact(in Segment line, in LandingData landing, double enter, double exit, out Pickup pickup)
        {
            pickup = default;
            double lo = enter;
            for (int step = 0; step <= 4; step++)
            {
                double t = enter + (exit - enter) * step / 4;
                if (TryPickup(line, landing, t, out pickup))
                {
                    for (int i = 0; i < 12 && t > lo; i++)
                    {
                        double mid = (lo + t) / 2;
                        if (TryPickup(line, landing, mid, out var earlier)) { t = mid; pickup = earlier; }
                        else lo = mid;
                    }
                    return true;
                }
                if (enter == exit) break;
                lo = t;
            }
            return false;
        }

        bool TryPickup(in Segment line, in LandingData landing, double t, out Pickup hit)
        {
            hit = default;
            var center = t == 0 ? line.A : line.B;
            if (t > 0 && t < 1 && !pad.TryCenter(Vector2.Lerp(line.Start, line.End, (float)t), out center))
                return false;
            if (System.Numerics.Vector3.Distance(Meters(center.Position), landing.PointM) > radius + 1e-8f ||
                !pad.OnSheet(center, landing, out var sheet)) return false;
            double at = line.From + t * (line.To - line.From);
            // Landing and position use physical time. Compress only the delivery of a
            // late batch into still-open K3 time, preserving its order and offsets.
            if (LastSample < commitStart && measuredEnd > LastSample)
                at = commitStart + (commitEnd - commitStart) * ((at - LastSample) / (measuredEnd - LastSample));
            hit = new Pickup(landing, at, sheet, center);
            return true;
        }

        internal void Submit(ToolDriver.BindCarrier bind, double closed)
        {
            entries.Sort((a,b) =>
            {
                int time = a.At.CompareTo(b.At);
                if (time != 0) return time;
                int id = a.Key.Id.CompareTo(b.Key.Id);
                return id != 0 ? id : a.Key.Part.CompareTo(b.Key.Part);
            });
            foreach (var entry in entries)
                if (entry.At > closed && !ToolDriver.SameStamp(entry.At, closed))
                    session.Timeline.PushPickup(entry.InputAt, entry.Key,
                        () => bind != null && bind(entry.Key, entry.Sheet, out var mount) ? mount : null);
        }

        internal void Publish(List<ToolPose> poses, int firstMount)
        {
            if (!preview) found.Clear();
            if (entries.Count == 0) return;
            var mounts = session.Current.Mounts;
            var accepted = new Dictionary<PartKey, int>();
            for (int i = firstMount; i < mounts.Count; i++)
                accepted[mounts[i].Key] = mounts[i].CarrierId;
            entries.RemoveAll(entry => !accepted.ContainsKey(entry.Key));
            int index = 0;
            for (int i = 0, end; i < entries.Count; i = end)
            {
                var first = entries[i];
                end = i + 1;
                while (end < entries.Count && entries[end].At == first.At) end++;
                int match = poses.FindIndex(p => p.Tool == ToolCode.Tissue && p.Valid &&
                    ToolDriver.SameStamp(p.At, first.At));
                var pose = match >= 0 ? poses[match] : Contact(first.Center, first.At, 0, default);
                var keys = new PartKey[end - i];
                var points = new Vector3[pose.Points.Length + keys.Length];
                pose.Points.CopyTo(points, 0);
                for (int j = i; j < end; j++)
                {
                    keys[j-i] = entries[j].Key;
                    points[pose.Points.Length + j-i] = entries[j].Point;
                }
                var batch = new ToolPose(pose.Run, first.At, pose.Tool, first.Key, pose.Center, pose.Normal,
                    pose.Tangent, points, pose.Factors, pose.Speed, accepted[first.Key], true, keys);
                if (match >= 0) poses[match] = batch;
                else poses.Insert(index++, batch);
            }
            entries.Clear();
        }

        ToolPose Contact(in Target target, double at, float speed, Vector3 shift)
        {
            var pose = pad.Pose(target);
            var points = pad.Outline(target, radius);
            float pressure = Mathf.SmoothStep(0, 1, (float)(at - began - .12) / .26f);
            var factors = new[] { pressure, Vector3.Dot(shift, pose.Right), Vector3.Dot(shift, pose.Up), 0 };
            return new ToolPose(session.Current.Run, at, ToolCode.Tissue, null, pose.Center,
                pose.Normal, pose.Right, points, factors, speed, 0, true);
        }

        internal void StopFlip() => released = null;

        internal ToolPose? Flip(double at)
        {
            if (released is not ToolPose pose || at <= pose.At) return null;
            float phase = Mathf.Clamp01((float)(at - pose.At) * 24 / (184 - 48));
            if (phase == 1) released = null;
            return new ToolPose(pose.Run, at, ToolCode.Tissue, null, pose.Center, pose.Normal, pose.Tangent,
                pose.Points, new[] { 0f, 0f, 0f, phase }, 0, 0, false);
        }
    }
}
