using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // One gesture can arm one apex. Only a physical release emits a K3 command.
    internal sealed class VidalNeedleInput : IToolHandler
    {
        const double HoldSeconds = .20;
        const float EnterM = .00040f, ExitM = .00055f, StillMps = .001f;
        const float MarginM = .00008f, GapM = .00035f, RetreatM = .00020f;
        const float EpsilonM = 1e-8f;
        readonly GestureInput input;
        readonly MeshCollider rest;
        readonly Camera camera;
        readonly ToolDriver driver;
        readonly List<float> stops = new();

        struct Sample
        {
            public Vector2 Pixel;
            public Target Hit;
            public double At, Since;
            public int Index;
            public Vector3[] Trail;
        }

        Sample measured;
        bool lost;

        internal VidalNeedleInput(GestureInput input, MeshCollider rest, Camera camera, ToolDriver driver) =>
            (this.input,this.rest,this.camera,this.driver) = (input,rest,camera,driver);

        // Render holds must not change the time or distance of the next measured stroke.
        internal Vector2 Interpolate(in ToolPath.Knot end, double at) =>
            Vector2.Lerp(measured.Pixel,end.Points[0],(float)((at-measured.At)/(end.At-measured.At)));

        public void Process(in ToolSpan span, ToolFrame output)
        {
            if (span.Cancel) return;
            var phase = span.Current[0].Phase;
            bool first = phase == Phase.Began;
            if (first) lost = false;
            var sample = first ? new Sample { Index = -1 } : measured;
            if (lost || !rest || !rest.enabled || !camera || !Matches(span.View) ||
                !Trace(span,ref sample,out var pose))
            {
                if (!lost) output.Reason = "needle support";
                lost = true;
                output.Poses = new[] { new ToolPose(span.Character.Loop.Current.Run,span.To,span.Tool,
                    null,default,default,default,null,null,0,0,false) };
                return;
            }
            // A previously hidden apex can first become selectable during a real hold.
            // A preview along a queued stroke must not advance the physical cursor.
            if (phase != Phase.Stationary || sample.Pixel == measured.Pixel && sample.Index != measured.Index)
                measured = sample;
            output.Poses = new[] { pose };
            if (phase == Phase.Ended && pose.Key is PartKey key &&
                (span.To >= sample.Since + HoldSeconds || ToolDriver.SameStamp(span.To,sample.Since + HoldSeconds)))
                output.Drives = new[] { new Drive(key,span.Tool,action:ActionKind.Confirm) };
        }

        // The next queued Began may already have changed the cursor correction.
        // Each knot retains its own corrected pixels, only compare physical view state.
        bool Matches(in ViewSample view) =>
            camera.worldToCameraMatrix.Equals(view.View) && camera.projectionMatrix.Equals(view.Projection) &&
            rest.transform.localToWorldMatrix.Equals(view.HeadToWorld) && camera.pixelRect.Equals(view.Rect) &&
            Screen.safeArea.Equals(view.SafeArea) && Screen.dpi.Equals(view.Dpi);

        bool Trace(in ToolSpan span, ref Sample sample, out ToolPose pose)
        {
            pose = default;
            var pixel = span.WorkingPx[0];
            var mesh = span.Character.Layout.Support.Geometry;
            if (!Hit(mesh,pixel,out var end)) return false;
            var start = sample;
            bool moving = start.Trail != null && start.Pixel != pixel;
            int steps = moving ? Mathf.CeilToInt(Vector3.Distance(start.Hit.Position,end.Position)/MarginM) : 1;
            if (steps > 1024) return false;
            steps = Math.Max(steps,1);
            stops.Clear();
            if (moving) AddApproaches(span.Character,start.Hit,end);
            for (int i = 1; i < steps; i++) stops.Add((float)i/steps);
            stops.Sort();
            stops.Add(1);
            foreach (float t in stops)
            {
                var point = t == 1 ? pixel : Vector2.Lerp(start.Pixel,pixel,t);
                if (t < 1 && (point == sample.Pixel || point == pixel)) continue;
                var hit = end;
                if (t < 1 && !Hit(mesh,point,out hit)) return false;
                double at = t == 1 ? span.To : start.At + (span.To-start.At)*t;
                if (!Visit(span,ref sample,point,hit,at,out pose)) return false;
            }
            return true;
        }

        // A short chord can graze an inner radius or a neighboring base while both
        // endpoints are outside. Visit each closest approach in time order. Visit
        // still checks the actual hit and connected K6 distance, Entry refines time.
        void AddApproaches(CharacterSession character, Target start, Target end)
        {
            var delta = end.Position-start.Position;
            if (delta.sqrMagnitude <= EpsilonM*EpsilonM) return;
            var layout = character.Layout;
            for (int i = 0; i < layout.Count; i++)
            {
                var apex = layout[i];
                if (!character.CanContinueAfterAccess(apex.Id)) continue;
                float t = Vector3.Dot(apex.Position-start.Position,delta)/delta.sqrMagnitude;
                if (t <= 0 || t >= 1) continue;
                float radius = Mathf.Max(EnterM,layout.SiteRadiiM[i]);
                if (Vector3.Distance(start.Position+t*delta,apex.Position) <= radius+EpsilonM)
                    stops.Add(t);
            }
        }

        bool Visit(in ToolSpan span, ref Sample sample, Vector2 pixel, Target hit, double at, out ToolPose pose)
        {
            pose = default;
            if (!Axis(hit,out var axis)) return false;
            var trail = Disc(hit,axis,MarginM);
            if (!Supported(span,hit,trail,sample.Trail)) return false;
            float speed = 0;
            if (sample.Trail != null && pixel != sample.Pixel)
            {
                if (at <= sample.At || !span.Support.TryDistance(sample.Hit,hit,camera,out float d)) return false;
                speed = (float)(d/(at-sample.At));
            }

            var layout = span.Character.Layout;
            var session = span.Character.Loop;
            int best = -1;
            float nearest = float.PositiveInfinity;
            bool locked = sample.Index >= 0;
            int under = DomeAt(span,hit);
            if (locked && under >= 0 && under != sample.Index) return false;
            for (int i = 0; i < layout.Count; i++)
            {
                if (locked && sample.Index != i || under >= 0 && under != i) continue;
                var apex = layout[i];
                float limit = locked ? ExitM : EnterM;
                if (Vector3.Distance(hit.Position,apex.Position) > limit+EpsilonM) continue;
                var key = new PartKey(session.Current.Run,apex.Id,0);
                if (!Eligible(span.Character,key) || !Axis(apex,out var right) ||
                    !span.Support.TryDistance(hit,apex,camera,out float r) || r > limit+EpsilonM ||
                    r > nearest+EpsilonM || best >= 0 && Mathf.Abs(nearest-r) <= EpsilonM && apex.Id > layout[best].Id)
                    continue;

                double since = locked ? sample.Since : at;
                if (speed > StillMps) since = at;
                else if (!locked && sample.Trail != null)
                    since = Entry(span,sample,apex,pixel,at);
                float fraction = Mathf.Clamp01((float)((at-since)/HoldSeconds));
                var candidate = Pose(session.Current.Run,at,key,hit,apex,right,speed,fraction);
                float radius = layout.SiteRadiiM[i]+MarginM;
                if (!Supported(span,apex,Disc(apex,right,radius),null) ||
                    !Clear(span,hit,candidate) || driver.NeedleClear?.Invoke(candidate) == false) continue;
                nearest = r;
                best = i;
                pose = candidate;
                sample.Since = since;
            }
            if (best < 0)
            {
                if (locked) return false;
                pose = Pose(session.Current.Run,at,null,hit,hit,axis,speed,0);
            }
            sample.Index = best;
            sample.Pixel = pixel;
            sample.Hit = hit;
            sample.Trail = trail;
            sample.At = at;
            return true;
        }

        // The outer tolerance can span the free space between two sites, but not
        // a different dome. K7 guarantees that the two bases do not overlap.
        int DomeAt(in ToolSpan span, Target hit)
        {
            var layout = span.Character.Layout;
            for (int i = 0; i < layout.Count; i++)
            {
                var apex = layout[i];
                if (!span.Character.CanContinueAfterAccess(apex.Id)) continue;
                float radius = layout.SiteRadiiM[i];
                if (Vector3.Distance(hit.Position,apex.Position) <= radius+EpsilonM &&
                    span.Support.TryDistance(hit,apex,camera,out float d) && d <= radius+EpsilonM)
                    return i;
            }
            return -1;
        }

        static bool Eligible(CharacterSession character, PartKey key)
        {
            if (!character.Loop.TryRead(key,out var part) || part.Kind is not (2 or 3) ||
                part.Phase != PhaseKind.Rest || part.Preload != 0 || part.ShoulderPassed) return false;
            return SkinRules.Allows(Role.Access,new EligibilityState
            {
                Tool = ToolCode.VidalNeedle, Kind = part.Kind, Active = true, Supported = true,
                Linked = part.Linked, Owner = part.Owner, AccessB = part.AccessB, Path = part.Path,
                Continuation = character.CanContinueAfterAccess(key.Id)
            });
        }

        // Resolve slow entry between touches. Time outside the inner radius earns no dwell.
        double Entry(in ToolSpan span, in Sample start, Target apex, Vector2 pixel, double at)
        {
            if (!span.Support.TryDistance(start.Hit,apex,camera,out float r) || r <= EnterM) return at;
            float lo = 0, hi = 1;
            for (int i = 0; i < 20; i++)
            {
                float t = (lo+hi)*.5f;
                if (!Hit(span.Character.Layout.Support.Geometry,Vector2.Lerp(start.Pixel,pixel,t),out var hit) ||
                    !span.Support.TryDistance(hit,apex,camera,out float distance)) return at;
                if (distance <= EnterM) hi = t;
                else lo = t;
            }
            return start.At + (at-start.At)*hi;
        }

        bool Hit(NoseLayout.Surface mesh, Vector2 pixel, out Target hit)
        {
            hit = default;
            if (!driver.InViewport(pixel) || !rest.Raycast(camera.ScreenPointToRay(pixel),out var contact,
                camera.farClipPlane) || !NoseLayout.Surface.ValidWeights(contact.barycentricCoordinate)) return false;
            hit = LoopSupport.Resolve(mesh,contact);
            return true;
        }

        Vector3 ScreenPoint(Vector3 p) => camera.WorldToScreenPoint(rest.transform.TransformPoint(p));

        bool Axis(Target point, out Vector3 axis)
        {
            var head = rest.transform;
            var ray = camera.ScreenPointToRay(ScreenPoint(point.Position));
            axis = Vector3.ProjectOnPlane(head.InverseTransformVector(camera.transform.right),point.Normal).normalized;
            return axis.sqrMagnitude > .5f &&
                Vector3.Dot(point.Normal,-head.InverseTransformVector(ray.direction).normalized) >= FaceContact.MinCosine;
        }

        static Vector3[] Disc(Target center, Vector3 x, float radius)
        {
            const int count = 16;
            var y = Vector3.Cross(center.Normal,x);
            var rim = new Vector3[count];
            radius /= Mathf.Cos(Mathf.PI/count);
            for (int i = 0; i < count; i++)
            {
                float angle = 2*Mathf.PI*i/count;
                rim[i] = center.Position + radius*(Mathf.Cos(angle)*x+Mathf.Sin(angle)*y);
            }
            return rim;
        }

        bool Supported(in ToolSpan span, Target center, Vector3[] rim, Vector3[] previous)
        {
            var area = new Footprint(new Anchor(center.Triangle,center.Weights),new[] { rim },.0002f,
                previous == null ? null : new[] { previous });
            if (!span.Support.Check(area,camera).Valid) return false;
            Vector2 min = ScreenPoint(center.Position), max = min;
            for (int i = 0; i < rim.Length; i++)
            {
                Vector2 edge = ScreenPoint(rim[i]);
                min = Vector2.Min(min,edge);
                max = Vector2.Max(max,edge);
                if (previous == null) continue;
                Vector2 prior = ScreenPoint(previous[i]);
                min = Vector2.Min(min,prior);
                max = Vector2.Max(max,prior);
            }
            return driver.InViewport(min) && driver.InViewport(max) && !input.CoversButton(min,max);
        }

        static ToolPose Pose(long run, double at, PartKey? key, Target hit, Target apex, Vector3 right,
            float speed, float fraction)
        {
            float weight = fraction*fraction*(3-2*fraction);
            var retreat = hit.Position + right*(RetreatM*weight);
            var tip = retreat + apex.Normal*GapM;
            return new ToolPose(run,at,ToolCode.VidalNeedle,key,hit.Position,apex.Normal,right,
                new[] { tip,apex.Position,retreat },new[] { GapM,weight,fraction },speed,0,true);
        }

        bool Clear(in ToolSpan span, Target hit, ToolPose pose)
        {
            Vector2 tip = ScreenPoint(pose.Points[0]);
            Vector2 apex = ScreenPoint(pose.Points[1]);
            if (!driver.InViewport(tip) || input.FirstButton(apex,tip) <= 1) return false;
            var offset = pose.Tangent*RetreatM;
            var side = Vector3.Cross(pose.Normal,pose.Tangent)*MarginM;
            var a = pose.Center;
            var b = a+offset;
            if (!Hit(span.Character.Layout.Support.Geometry,tip,out var shadow)) return false;
            var path = new[] { a+side,a-side,b+side,b-side,shadow.Position+side,shadow.Position-side };
            if (!Supported(span,hit,path,null)) return false;
            foreach (var landing in span.Character.Loop.Current.Landings)
            {
                var p = landing.PointM;
                Vector2 center = ScreenPoint(new Vector3(p.X,p.Y,p.Z));
                float radius = 0;
                foreach (var vertex in landing.FootprintM)
                    radius = Mathf.Max(radius,Vector2.Distance(center,
                        ScreenPoint(new Vector3(vertex.X,vertex.Y,vertex.Z))));
                if (Vector2.Distance(center,apex) <= radius) return false;
            }
            return true;
        }
    }
}
