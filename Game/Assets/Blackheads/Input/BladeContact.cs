using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Knot = Blackheads.Gestures.ToolPath.Knot;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // ToolsV2. The diagnostic Attach route remains independent of the session clock.
    internal sealed partial class SpatulaStroke : IToolHandler
    {
        readonly Dictionary<int, PartState> parts = new();
        readonly HashSet<PartKey> crossings = new();
        readonly List<(double At, SpatulaSample Pose, Contact Contact)> stepCrossings = new();
        readonly Dictionary<PartKey, Mount?> seats = new();
        readonly SortedList<double, Tick> path = new();
        readonly List<Tick> ready = new();
        int cursor;
        bool previewing;
        double measuredRate;

        internal SpatulaStroke(CharacterSession character, MeshCollider rest, Camera camera, GestureInput input,
            ToolDriver driver, SupportQuery support)
        {
            this.character = character;
            this.rest = rest;
            this.camera = camera;
            this.input = input;
            this.driver = driver;
            this.support = support;
            head = rest.transform;
        }

        sealed class Tick
        {
            internal double At;
            internal SpatulaSample Pose;
            internal List<Contact> Contacts;
        }

        readonly struct Contact
        {
            internal readonly Drive Drive;
            internal readonly Vector3 Point;
            internal readonly float Coverage;
            internal readonly string Rejection;
            internal Contact(Drive drive, Vector3 point, float coverage, string rejection = null) =>
                (Drive, Point, Coverage, Rejection) = (drive, point, coverage, rejection);
        }

        static double Stamp(double at) => Math.Round(at*1e9, MidpointRounding.AwayFromZero)/1e9;

        Tick At(double at, SpatulaSample sample)
        {
            at = Stamp(at);
            if (!path.TryGetValue(at, out var tick))
            {
                tick = new Tick { At = at, Pose = sample };
                path.Add(at,tick);
            }
            return tick;
        }

        void Break(double at) => At(at, SpatulaSample.Released);

        void Cross(double at, in SpatulaSample pose, in PartState part, in Shape shape, bool center,
            bool edge, Vector3 point)
        {
            if (!crossings.Add(part.Key)) return;
            var state = new EligibilityState {
                Kind = 1, Tool = ToolCode.Spatula, Active = true, Supported = true, Owner = part.Owner,
                Linked = part.Linked, Path = part.Path, CanScrapeFromRest = shape.CanScrapeFromRest,
                CenterCrossed = center, EdgeReachable = edge
            };
            bool allowed = SkinRules.Allows(SkinRules.Get(ToolCode.Spatula,1), state);
            var drive = new Drive(part.Key, ToolCode.Spatula, action:ActionKind.Cross,
                centerCrossed:center, edgeReachable:edge);
            stepCrossings.Add((at,pose,new Contact(drive,point,1,
                allowed ? null : part.Path > 0 ? "edge" : "rest")));
        }

        void OrderCrossings()
        {
            if (stepCrossings.Count == 0) return;
            // Within K6's spatial tolerance, two barycentric anchors define one
            // cross-section. Choose the earliest time independently of layout order.
            stepCrossings.Sort((a,b) => a.At.CompareTo(b.At));
            var first = stepCrossings[0];
            foreach (var hit in stepCrossings)
            {
                if ((hit.Pose.Center-first.Pose.Center).sqrMagnitude > EpsilonM*EpsilonM) first = hit;
                (At(first.At,first.Pose).Contacts ??= new()).Add(hit.Contact);
            }
            stepCrossings.Clear();
        }

        void Load(double from, double to, SpatulaSample start, SpatulaSample end, Drive load,
            float coverage, Vector3 point)
        {
            if (Stamp(from) >= Stamp(to)) return;
            var changes = At(from,start).Contacts ??= new();
            // Adjacent strips share their boundary. Replace the provisional release
            // with the next load, otherwise K3 would end the grip on every step.
            changes.RemoveAll(c => c.Drive.Key.Equals(load.Key) && c.Drive.Action == ActionKind.Release);
            changes.Add(new Contact(load,point,coverage));
            var stop = new Drive(load.Key,ToolCode.Spatula,action:ActionKind.Release);
            (At(to,end).Contacts ??= new()).Add(new Contact(stop,default,0));
        }

        internal void Preview(in Knot start, in Knot end, double through)
        {
            var span = new ToolSpan(through,end.At,start.Contacts,end.Contacts,end.View,end.Tool,
                end.Phase == Phase.Canceled,end.Points,character,support,end.Clipped,true,end.MeasuredAt);
            Process(span,new ToolFrame());
        }

        public void Process(in ToolSpan span, ToolFrame output)
        {
            bool valid = camera && head && camera.worldToCameraMatrix.Equals(span.View.View) &&
                camera.projectionMatrix.Equals(span.View.Projection) && camera.pixelRect.Equals(span.View.Rect) &&
                head.localToWorldMatrix.Equals(span.View.HeadToWorld) && Screen.safeArea.Equals(span.View.SafeArea);
            if (!valid || span.Cancel && !span.VisiblePrefix)
            {
                if (previewing)
                {
                    ClearPath();
                    var timeline = character.Loop.Timeline;
                    timeline.Flush(timeline.ActiveSeconds,timeline.ActiveSeconds);
                }
                if (!valid) output.Reason = "view";
                previewing = false;
                return;
            }
            if (previewing)
            {
                previewing = span.Preview;
                return; // the remaining measured suffix is already queued
            }

            var phase = span.Current[0].Phase;
            if (cursor == path.Count) ClearPath();
            previewing = span.Preview;
            var px = span.WorkingPx[0];
            if (phase == Phase.Began)
            {
                lastScreen = px;
                lastTime = span.MeasuredTo;
                if (Raycast(px,out var center))
                {
                    var side = Vector3.ProjectOnPlane(head.InverseTransformVector(camera.transform.right),
                        center.Normal).normalized;
                    if (side != Vector3.zero && Seat(center,side,out var edge) && Supported(center,edge))
                    {
                        At(span.To,new SpatulaSample(center.Position,center.Normal,Vector3.zero,
                            edge[0],edge[1],0,0,Array.Empty<int>()));
                        return;
                    }
                }
                Break(span.To);
                return;
            }
            if (phase == Phase.Stationary || px.Equals(lastScreen))
            {
                if (phase != Phase.Stationary) lastTime = span.MeasuredTo;
                if (Current.Touching)
                    At(span.To,new SpatulaSample(Current.Center,Current.Normal,Current.Direction,
                        Current.Left,Current.Right,0,0,Array.Empty<int>()));
                return;
            }

            var start = lastScreen;
            double seconds = span.MeasuredTo - lastTime;
            lastTime = span.MeasuredTo;
            lastScreen = px;
            bool hit = Raycast(start,out var previous);
            float depth = camera.WorldToScreenPoint(head.TransformPoint(hit ? previous.Position : Vector3.zero)).z;
            Vector3 Local(Vector2 p) => head.InverseTransformPoint(camera.ScreenToWorldPoint(new Vector3(p.x,p.y,depth)));
            float length = Vector3.Distance(Local(start),Local(px));
            if (!float.IsFinite(length) || length > MaxSteps*StepMeters || !(seconds > 0) ||
                ToolDriver.SameStamp(span.From,span.To))
            {
                Break(span.To);
                return;
            }

            parts.Clear();
            measuredRate = seconds / (span.To-span.From);
            crossings.Clear();
            seats.Clear();
            foreach (var part in character.Loop.Current.Parts)
                if (part.Linked && part.Kind is 1 or 9 or 10) parts.Add(part.Key.Id,part);

            int count = Mathf.Max(1,Mathf.CeilToInt(length/StepMeters));
            Vector3 priorSide = Current.Touching && Current.Direction != Vector3.zero
                ? (Current.Right - Current.Left).normalized : Vector3.zero;
            double from = span.From;
            for (int i = 1; i <= count; i++)
            {
                double to = span.From + (span.To-span.From)*i/count;
                bool next = Raycast(Vector2.Lerp(start,px,(float)i/count),out var point);
                if (hit && next) priorSide = Sweep(previous,point,from,to,seconds/count,priorSide);
                else
                {
                    Break(to);
                    priorSide = Vector3.zero;
                }
                hit = next;
                previous = point;
                from = to;
            }
        }

        void ClearPath()
        {
            path.Clear();
            cursor = 0;
        }

        static int Compare(Contact a, Contact b)
        {
            int order = a.Drive.Key.Id.CompareTo(b.Drive.Key.Id);
            return order != 0 ? order : a.Drive.Key.Part.CompareTo(b.Drive.Key.Part);
        }

        internal void Submit(double until, double through)
        {
            var session = character.Loop;
            while (cursor < path.Count && path.Keys[cursor] <= Stamp(until))
            {
                var tick = path.Values[cursor++];
                ready.Add(tick);
                if (tick.Contacts == null) continue;
                // The first non-zero movement may start exactly over a target. The
                // previous input stamp is closed, so use the first open nanosecond.
                double at = Math.Max(tick.At,Stamp(through+1e-9));
                if (at > Stamp(until)) continue;
                tick.Contacts.Sort(Compare);
                foreach (var c in tick.Contacts)
                {
                    var d = c.Drive;
                    if (!session.TryRead(d.Key, out var current) || !current.Linked) continue;
                    if (d.Action == ActionKind.Release)
                    {
                        session.Timeline.Push(at,d);
                        continue;
                    }
                    if (c.Rejection == null && !seats.ContainsKey(d.Key))
                    {
                        // K2 assigns each slot only when committing the transfer. F4 may
                        // reject the proposed mount if the real tray cannot seat the part.
                        seats[d.Key] = driver.BladeCarrier == null
                            ? new Mount(d.Key,0,default,System.Numerics.Quaternion.Identity) : driver.BladeCarrier(d.Key);
                    }
                    if (c.Rejection != null || !seats[d.Key].HasValue)
                    {
                        if (d.Action == ActionKind.Cross)
                            input.Capture?.WriteBladeCheck(d.Key,at,current.Path,
                                session.ShapeFor(d.Key.Id).CanScrapeFromRest,d.CenterCrossed,d.EdgeReachable,
                                c.Rejection ?? "mount");
                        continue;
                    }
                    session.Timeline.Push(at,d,seats[d.Key]);
                }
                if (at < Stamp(until) && (cursor == path.Count || path.Keys[cursor] > at))
                    session.Timeline.Flush(at);
            }
        }

        // K3 can finish a portion between sections, even when the next section
        // belongs to a later frame. Interpolate the view only, never replay a load.
        void IncludeTransfer(double at)
        {
            if (path.Count == 0 || path.ContainsKey(at)) return;
            int i = 0;
            while (i < path.Count && path.Keys[i] < at) i++;
            if (i == 0 || i == path.Count) return;
            var a = path.Values[i-1];
            var b = path.Values[i];
            float t = (float)((at-a.At)/(b.At-a.At));
            Vector3 shift = (b.Pose.Center-a.Pose.Center)*t;
            var pose = new SpatulaSample(a.Pose.Center+shift,b.Pose.Normal,b.Pose.Direction,
                Vector3.Lerp(a.Pose.Left,b.Pose.Left,t),Vector3.Lerp(a.Pose.Right,b.Pose.Right,t),
                b.Pose.Speed,b.Pose.Force,Array.Empty<int>());
            var tick = new Tick { At = at, Pose = pose };
            if (a.Contacts != null)
                foreach (var c in a.Contacts)
                    if (c.Drive.Action == ActionKind.Load)
                        (tick.Contacts ??= new()).Add(new Contact(c.Drive,c.Point+shift,c.Coverage));
            int index = ready.FindIndex(p => p.At >= at);
            if (index < 0) ready.Add(tick);
            else if (ready[index].At != at) ready.Insert(index,tick);
        }

        internal void Publish(List<ToolPose> output, int first)
        {
            var session = character.Loop;
            for (int i = first; i < session.Transitions.Count; i++)
            {
                var item = session.Transitions[i];
                if (item.Event == EventKind.Collected && item.After == Owner.Tray) IncludeTransfer(item.At);
            }
            if (ready.Count == 0) return;
            int index = 0;
            foreach (var tick in ready)
            {
                var pose = tick.Pose;
                if (!pose.Touching)
                {
                    Current = SpatulaSample.Released;
                    output.Insert(index++,new ToolPose(session.Current.Run,tick.At,ToolCode.Spatula,null,
                        default,default,default,null,null,0,0,false,blade:Current));
                    continue;
                }

                List<int> ids = null;
                PartKey? key = null;
                int carrier = 0;
                while (first < session.Transitions.Count)
                {
                    var item = session.Transitions[first];
                    if (item.At > tick.At) break;
                    first++;
                    if (item.Event != EventKind.Collected || item.After != Owner.Tray) continue;
                    key ??= item.Key;
                    carrier = item.State.CarrierId;
                    if (item.State.Kind == 1) (ids ??= new()).Add(item.Key.Id);
                }
                var points = new List<Vector3> { pose.Left, pose.Right };
                float coverage = 0;
                if (tick.Contacts != null)
                    foreach (var c in tick.Contacts)
                        if (c.Drive.Action != ActionKind.Release)
                        {
                            points.Add(c.Point);
                            coverage = Mathf.Max(coverage,c.Coverage);
                        }
                Current = new SpatulaSample(pose.Center,pose.Normal,pose.Direction,pose.Left,pose.Right,
                    pose.Speed,pose.Force,ids == null ? Array.Empty<int>() : ids.AsReadOnly());
                output.Insert(index++,new ToolPose(session.Current.Run,tick.At,ToolCode.Spatula,key,
                    pose.Center,pose.Normal,pose.Direction,points.ToArray(),new[] { pose.Force,coverage },
                    pose.Speed,carrier,true,blade:Current));
            }
            ready.Clear();
        }
    }
}
