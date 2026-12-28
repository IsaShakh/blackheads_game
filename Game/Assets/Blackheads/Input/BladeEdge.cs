using System;
using Blackheads.Session;
using UnityEngine;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // Circular section in the local tangent plane. Clearance is on the incoming side.
    // Opening is the head-local direction of release for a mobile flake.
    public readonly struct BladeSection
    {
        public readonly float RadiusM, HeightM, ClearanceM;
        public readonly Vector3 Opening;
        // From the anchor to the flake grip, in head-local metres. Only its
        // tangent component moves the footprint on the resting skin.
        public readonly Vector3 CenterOffsetM;

        public BladeSection(float radiusM, float heightM, float clearanceM, Vector3 opening)
            : this(radiusM,heightM,clearanceM,opening,default) { }

        public BladeSection(float radiusM, float heightM, float clearanceM, Vector3 opening, Vector3 centerOffsetM) =>
            (RadiusM, HeightM, ClearanceM, Opening, CenterOffsetM) =
            (radiusM, heightM, clearanceM, opening, centerOffsetM);
    }

    internal sealed partial class SpatulaStroke
    {
        const float EpsilonM = 1e-8f;
        const float HookGapM = .0001f; // Provisional K7 gauge until the F3 sections are calibrated.
        readonly MeshCollider rest;
        readonly GestureInput input;
        readonly ToolDriver driver;
        readonly SupportQuery support;
        NoseLayout.Surface Mesh => character.Layout.Support.Geometry;

        bool Raycast(Vector2 pixel, out Target hit)
        {
            hit = default;
            if (!camera.pixelRect.Contains(pixel) || !Screen.safeArea.Contains(pixel)) return false;
            var ray = camera.ScreenPointToRay(pixel);
            if (!rest.Raycast(ray, out var sample, camera.farClipPlane)) return false;
            var resolved = LoopSupport.Resolve(Mesh,sample);
            // Barycentric reconstruction adds transverse noise to consecutive short
            // steps. Keep the centre on the actual ray, retaining K6's mesh anchor.
            hit = new Target(new NoseLayout.Binding { triangle = resolved.Triangle, weights = resolved.Weights },
                head.InverseTransformPoint(ray.GetPoint(sample.distance)),resolved.Normal,resolved.UV);
            return Vector3.Dot(hit.Normal, -head.InverseTransformVector(ray.direction).normalized) >= MinCosine;
        }

        Vector2 Pixel(Vector3 point) => camera.WorldToScreenPoint(head.TransformPoint(point));

        bool Seat(in Target center, Vector3 side, out Vector3[] edge)
        {
            // The 13 ray hits check seating. The footprint itself is rigid. Fitting
            // a plane through the skin hits would bend the blade on a curved nose.
            edge = new[] { center.Position - side*HalfWidth, center.Position + side*HalfWidth };
            for (int i = 0; i <= 12; i++)
            {
                if (i == 6) continue;
                var expected = center.Position + side * ((i-6) * HalfWidth / 6);
                if (!Raycast(Pixel(expected), out var contact) ||
                    Vector3.Dot(center.Normal, contact.Normal) < MinCosine ||
                    (expected - contact.Position).sqrMagnitude > MaxGap * MaxGap) return false;
            }
            return input.FirstButton(Pixel(edge[0]), Pixel(edge[1])) > 1;
        }

        bool Supported(in Target origin, Vector3[] edge, Vector3[] previous = null)
        {
            if (!Covers(origin,new[] { edge },previous == null ? null : new[] { previous })) return false;
            return previous == null || input.FirstButton(Pixel(previous[0]), Pixel(edge[0])) > 1 &&
                input.FirstButton(Pixel(previous[1]), Pixel(edge[1])) > 1;
        }

        bool Covers(in Target origin, Vector3[][] contours, Vector3[][] previous = null)
        {
            var anchor = new Anchor(origin.Triangle, origin.Weights);
            var area = support.Check(new Footprint(anchor,contours,MaxGap,previous), camera);
            if (!area.Valid) return false;
            foreach (var p in area.Supports)
                if (Vector3.Dot(p.Normal, origin.Normal) < MinCosine) return false;
            return true;
        }

        bool Turn(in Target pivot, Vector3 before, Vector3 after)
        {
            if (before == Vector3.zero || (before-after).magnitude*HalfWidth <= EpsilonM) return true;
            // A reversal has no unique tangent. Lift and start a fresh strip.
            if (Vector3.Dot(before,after) <= -.99999f) return false;
            float angle = Vector3.Angle(before,after)*Mathf.Deg2Rad;
            int count = Mathf.Max(1,Mathf.CeilToInt(angle*HalfWidth/StepMeters));
            var left = new Vector3[count+3];
            var right = new Vector3[count+3];
            left[0] = right[0] = pivot.Position;
            left[1] = pivot.Position - before*HalfWidth;
            right[1] = pivot.Position + before*HalfWidth;
            // Intersections of adjacent tangents enclose the arcs, including the
            // thin region outside each chord. The two sectors carry no travel.
            float outer = HalfWidth/Mathf.Cos(angle/(2*count));
            for (int i = 0; i < count; i++)
            {
                var axis = Vector3.Slerp(before,after,(i+.5f)/count);
                if (!Seat(pivot,axis,out _)) return false;
                left[i+2] = pivot.Position - axis*outer;
                right[i+2] = pivot.Position + axis*outer;
            }
            left[^1] = pivot.Position - after*HalfWidth;
            right[^1] = pivot.Position + after*HalfWidth;
            return Covers(pivot,new[] { left,right });
        }

        // Test a straight segment against the swept strip. A circle only describes the
        // target, never the blade tips. Fractions are measured along this physical step.
        readonly struct Strip
        {
            internal readonly Vector3 Start, Direction, Side, Normal;
            internal readonly float Length, Speed, Force;
            internal readonly double From, To;
            readonly Vector3 left, right, leftEnd, rightEnd;

            internal Strip(in Target a, in Target b, Vector3[] first, Vector3[] last, Vector3 side,
                double from, double to, double seconds)
            {
                Start = a.Position;
                Length = (b.Position - a.Position).magnitude;
                Direction = (b.Position - a.Position) / Length;
                Side = side;
                Normal = b.Normal;
                Speed = (float)(Length / seconds);
                // A screen round-trip can move the two endpoints by nanometres.
                Force = Length + EpsilonM >= .1 * seconds ? 1 : Speed / .1f;
                From = from;
                To = to;
                left = first[0];
                right = first[1];
                leftEnd = last[0];
                rightEnd = last[1];
            }

            internal float Fraction(float distance) => distance <= EpsilonM ? 0 :
                distance >= Length-EpsilonM ? 1 : distance / Length;
            internal double At(float t) => From + (To-From)*t;
            internal SpatulaSample Pose(float t) => new(Start + Direction * (Length*t), Normal, Direction,
                Vector3.Lerp(left,leftEnd,t), Vector3.Lerp(right,rightEnd,t), Speed, Force, Array.Empty<int>());
        }

        Vector3 Sweep(in Target a, in Target b, double from, double to, double seconds, Vector3 priorSide)
        {
            var delta = b.Position - a.Position;
            float distance = delta.magnitude;
            if (distance <= EpsilonM) return priorSide;
            var direction = delta / distance;
            var across = Vector3.Cross(direction, b.Normal).normalized;
            if (distance > MaxGap || Vector3.Dot(a.Normal,b.Normal) < MinCosine ||
                Mathf.Abs(Vector3.Dot(direction,b.Normal)) > .7f || across == Vector3.zero ||
                !Seat(a, across, out var first) || !Seat(b, across, out var last) ||
                !Turn(a,priorSide,across) || !Supported(a, last, first))
            {
                Break(to);
                return Vector3.zero;
            }
            var strip = new Strip(a,b,first,last,across,from,to,seconds);
            At(to, strip.Pose(1));
            for (int i = 0; i < character.Layout.Count; i++)
            {
                var target = character.Layout[i];
                if (!parts.TryGetValue(target.Id, out var part)) continue;
                var shape = character.Loop.ShapeFor(target.Id);
                var section = Section(part,shape,direction,character.Layout.SiteRadiiM[i]);
                var shift = part.Kind == 10 ? Vector3.ProjectOnPlane(section.CenterOffsetM,target.Normal) : default;
                if (!float.IsFinite(shift.sqrMagnitude)) continue;
                var center = target.Position + shift;
                var offset = center - a.Position;
                float along = Vector3.Dot(direction, offset), side = Vector3.Dot(across, offset);
                // A retained protrusion or active portion can exceed the placement.
                float radius = float.IsFinite(section.RadiusM) ? Mathf.Max(0,section.RadiusM) : 0;
                if (along < -radius-EpsilonM || along > distance+radius+EpsilonM ||
                    Mathf.Abs(side) > HalfWidth+radius+EpsilonM ||
                    Mathf.Abs(Vector3.Dot(b.Normal,offset)) > MaxGap ||
                    Vector3.Dot(b.Normal,target.Normal) < MinCosine) continue;
                // The circle stays in the tangent frame. Resolve its support on
                // the rest mesh only for candidates within reach of the blade.
                var contact = target;
                if (shift.sqrMagnitude > EpsilonM*EpsilonM &&
                    (!LoopSupport.Project(rest, Mesh, center, target.Normal, out contact) ||
                     (contact.Position-center).sqrMagnitude > MaxGap*MaxGap ||
                     Vector3.Dot(b.Normal,contact.Normal) < MinCosine ||
                     !support.TryDistance(target,contact,camera,out _))) continue;
                if (!Raycast(Pixel(contact.Position), out var visible) ||
                    (visible.Position-contact.Position).sqrMagnitude > .00005f*.00005f ||
                    !support.TryDistance(a, contact, camera, out _)) continue;
                Intersect(strip,target,part,shape,section,along,side);
            }
            OrderCrossings();
            return across;
        }

        BladeSection Section(in PartState part, in Shape shape, Vector3 direction, float radius)
        {
            if (driver.BladeProfile != null) return driver.BladeProfile(part, shape, direction);
            // K7 control geometry. Only retained travel contributes to the exposed height.
            if (part.Kind == 1)
            {
                float height = (float)(part.Volume * shape.DepthMeters);
                return new BladeSection((float)shape.MouthDiameterMeters * .5f, height, height, default);
            }
            return new BladeSection(part.Kind == 9 ? (float)shape.PortionRadiusM : radius,
                0, 0, Vector3.right);
        }

        void Intersect(in Strip strip, in Target target, in PartState part, in Shape shape,
            in BladeSection section, float along, float side)
        {
            float outside = Mathf.Max(0, Mathf.Abs(side) - HalfWidth);
            float r = section.RadiusM;
            float reach = r > outside+EpsilonM && float.IsFinite(r) ? Mathf.Sqrt((r-outside)*(r+outside)) : 0;
            float entry = along - reach;
            if (part.Kind == 1)
            {
                bool center = outside <= EpsilonM && along >= -EpsilonM && along <= strip.Length+EpsilonM;
                bool edge = part.Path > 0 && reach > 0 && entry >= -EpsilonM && entry <= strip.Length+EpsilonM &&
                    float.IsFinite(section.HeightM) && section.HeightM >= HookGapM &&
                    float.IsFinite(section.ClearanceM) && section.ClearanceM >= HookGapM;
                if (!edge && !center) return;
                float t = strip.Fraction(edge ? entry : along);
                var sample = strip.Pose(t);
                Vector3 contact = edge ? sample.Center + strip.Side * Mathf.Clamp(side,-HalfWidth,HalfWidth)
                    + target.Normal * section.HeightM : target.Position;
                Cross(strip.At(t),sample,part,shape,center && (!edge || reach <= EpsilonM),edge,contact);
                return;
            }

            float start = Mathf.Max(entry, 0), end = Mathf.Min(along + reach, strip.Length);
            if (reach <= EpsilonM || end-start <= EpsilonM) return;
            float u = strip.Fraction(start), v = strip.Fraction(end);
            float x = (start+end)*.5f - along;
            float half = Mathf.Sqrt(Mathf.Max(0,r*r-x*x));
            if (half <= EpsilonM) return;
            float lo = Mathf.Max(-HalfWidth, side-half), hi = Mathf.Min(HalfWidth, side+half);
            float coverage = Mathf.Clamp01((hi-lo)/(2*half));
            if (coverage <= 0) return;
            var axis = Vector3.ProjectOnPlane(section.Opening,target.Normal).normalized;
            float opening = Mathf.Clamp01(Vector3.Dot(axis,strip.Direction));
            if (part.Kind == 10 && (opening <= 0 || strip.Force >= 1)) return;
            var load = part.Kind == 9
                ? new Drive(part.Key,ToolCode.Spatula,p:strip.Force,c:coverage,measuredRate:measuredRate)
                : new Drive(part.Key,ToolCode.Spatula,p:strip.Force,t:coverage,c:opening,freeCorner:true,
                    measuredRate:measuredRate);
            var pose = strip.Pose(u);
            Load(strip.At(u),strip.At(v),pose,strip.Pose(v),load,coverage,
                pose.Center + strip.Side * ((lo+hi)*.5f));
        }
    }
}
