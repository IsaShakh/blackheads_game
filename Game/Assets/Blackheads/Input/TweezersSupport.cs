using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Target = Blackheads.Gestures.NoseLayout.Target;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Gestures
{
    // Geometry from one material section of one part, in the local frame of its site.
    public readonly struct JawSection
    {
        public readonly Vector3 Left, Right, Axis, AfterB;
        public readonly float LandingRadiusM;

        public JawSection(Vector3 left, Vector3 right, float landingRadiusM,
            Vector3 axis = default, Vector3 afterB = default)
        {
            Left = left;
            Right = right;
            LandingRadiusM = landingRadiusM;
            Axis = axis == default ? Vector3.forward : axis.normalized;
            AfterB = afterB == default ? Axis : afterB.normalized;
        }
    }

    public sealed partial class TweezersInput
    {
        // Overrides for rendered shapes and occluders. Missing samples in a supplied
        // profile mean no grip. F6 can veto either pad or a swept landing footprint.
        public Func<PartState, Shape, JawSection> Profile { get; set; }
        public Func<PartKey, Vector3, bool> PadClear { get; set; }
        public Func<PartKey, Footprint, bool> SeatClear { get; set; }

        // F6 passes the two method groups from SkinCatalog after Bind. Keep the
        // dependency one-way and copy the samples once, outside the input loop.
        public void UseGrips(Func<int,IEnumerable<(int Part,double Travel,Vector3 Left,Vector3 Right)>> grips,
            Func<int,float> radius)
        {
            var sections = new Dictionary<(int kind,int group),SortedList<double,JawSection>>();
            foreach (int kind in new[]{1,2,3,6,7,8,10})
            {
                var r = radius(kind);
                foreach (var sample in grips(kind))
                {
                    var index = (kind,sample.Part);
                    if (!sections.TryGetValue(index,out var list)) sections.Add(index,list = new());
                    list.Add(sample.Travel,new JawSection(sample.Left,sample.Right,r));
                }
            }
            // The hair grip follows a different curve once B has come out.
            // Use the outgoing segment at the join so a single step can cross it.
            static Vector3 Tangent(SortedList<double,JawSection> list, double u)
            {
                for (int i=1;i<list.Count;++i)
                {
                    if (u+1e-9 >= list.Keys[i] && i+1<list.Count) continue;
                    var a = list.Values[i-1];
                    var b = list.Values[i];
                    return (b.Left+b.Right-a.Left-a.Right).normalized;
                }
                return Vector3.forward;
            }
            Profile = (p,shape) =>
            {
                if (!sections.TryGetValue((p.Kind,p.Key.Part),out var list)) return default;
                double u = p.Kind==10 ? (p.Path-shape.InitialFree)/(1-shape.InitialFree) : p.Path;
                if (u+1e-9<list.Keys[0]) return default;
                if (p.Kind==8)
                {
                    var grip = list.Values[0];
                    var lift = Vector3.forward*(float)(u*shape.Groups[p.Key.Part].DepthM);
                    return new JawSection(grip.Left+lift,grip.Right+lift,grip.LandingRadiusM);
                }
                var sample = list.Values[list.Count-1];
                for (int i=1;i<list.Count;++i)
                {
                    if (u>list.Keys[i]) continue;
                    var a = list.Values[i-1];
                    var b = list.Values[i];
                    float t = (float)((u-list.Keys[i-1])/(list.Keys[i]-list.Keys[i-1]));
                    sample = new JawSection(Vector3.Lerp(a.Left,b.Left,t),Vector3.Lerp(a.Right,b.Right,t),
                        a.LandingRadiusM);
                    break;
                }
                if (p.Kind==7)
                {
                    double join = shape.HiddenBM/(shape.HiddenAM+shape.HiddenBM);
                    return new JawSection(sample.Left,sample.Right,sample.LandingRadiusM,
                        Tangent(list,u),Tangent(list,Math.Max(u,join)));
                }
                if (p.Kind==10)
                {
                    // Lift away from the support and follow the local fold normal.
                    var normal = (sample.Right-sample.Left).normalized;
                    return new JawSection(sample.Left,sample.Right,sample.LandingRadiusM,
                        (Vector3.forward+normal).normalized);
                }
                return sample;
            };
        }

        readonly struct Section
        {
            public readonly Vector3 Center, Across, Axis, AfterB;
            public readonly float Width, Radius;
            public Section(in Target site, in JawSection sample)
            {
                var n = site.Normal;
                var x = Vector3.Cross(n,Mathf.Abs(n.y) > .999f ? Vector3.forward : Vector3.up).normalized;
                var rotation = Quaternion.LookRotation(n,Vector3.Cross(n,x));
                Center = site.Position + rotation*((sample.Left+sample.Right)*.5f);
                Width = (sample.Right-sample.Left).magnitude;
                Across = rotation*(sample.Right-sample.Left).normalized;
                Axis = rotation*sample.Axis;
                AfterB = rotation*sample.AfterB;
                Radius = sample.LandingRadiusM;
            }
        }

        // K4/K5 control profiles use the retained material, never reversible pressure.
        static JawSection Gauge(PartState part, Shape shape)
        {
            float depth = (float)shape.DepthMeters;
            float width = (float)shape.MouthDiameterMeters;
            float height = depth*(float)part.Volume*.5f;
            float x = 0;
            switch (part.Kind)
            {
                case 1:
                    if (width <= 0) width = .0008f;
                    break;
                case 2: case 3:
                    width = part.Kind == 2 ? .00084f : .0013f;
                    break;
                case 6:
                    if (part.Path < shape.Split) return default;
                    width = (float)shape.BodyWidthM;
                    break;
                case 7:
                    depth = (float)shape.LengthM;
                    height = (float)shape.VisibleHairM(part)*.3f;
                    width = .000058f;
                    break;
                case 8:
                    var group = shape.Groups[part.Key.Part];
                    foreach (var index in group.Indices) depth = Mathf.Max(depth,(float)shape.LengthsM[index]);
                    height = (depth-(float)(group.DepthM*(1-part.Path)))*.5f;
                    x = (part.Key.Part - (shape.Groups.Count-1)*.5f)*.00036f;
                    width = .000028f;
                    break;
                case 10:
                    if (part.Path <= 0) return default;
                    x = -.00055f;
                    height = .00015f;
                    depth = .00135f;
                    width = .00002f;
                    break;
                default: return default;
            }
            var center = new Vector3(x,0,height);
            var side = Vector3.right*(.5f*width);
            return new JawSection(center-side,center+side,.5f*Mathf.Sqrt(depth*depth+width*width)+.0001f);
        }

        bool SectionFor(in Target site, in PartState part, out Section section)
        {
            section = default;
            var state = new EligibilityState { Tool = Code, Kind = part.Kind, Active = true,
                Supported = true, SideVisible = true, Linked = part.Linked, Owner = part.Owner,
                AccessB = part.AccessB, Path = part.Path };
            if (!SkinRules.Allows(SkinRules.Get(Code,part.Kind),state)) return false;
            var form = session.ShapeFor(part.Key.Id);
            var grip = Profile != null ? Profile(part,form) : Gauge(part,form);
            section = new Section(site,grip);
            return section.Width is > 0 and <= OpenGap && section.Radius is > 0 and < .05f &&
                section.Axis.sqrMagnitude > .99f && section.AfterB.sqrMagnitude > .99f &&
                section.Across.sqrMagnitude > .99f && float.IsFinite(section.Center.sqrMagnitude) &&
                (part.Kind != 6 || part.Path >= form.Split && form.BodyWidthM <= OpenGap) &&
                Vector3.Dot(section.Center-site.Position,site.Normal) > PadHeight;
        }

        Vector3 Pixel(Vector3 point) => camera.WorldToScreenPoint(head.TransformPoint(point));
        Vector3 Local(Vector2 point,float z) => head.InverseTransformPoint(
            camera.ScreenToWorldPoint(new Vector3(point.x,point.y,z)));

        bool Visible(Vector3 p)
        {
            Vector3 pixel = Pixel(p);
            if (pixel.z < camera.nearClipPlane || pixel.z > camera.farClipPlane ||
                !camera.pixelRect.Contains(pixel) || !Screen.safeArea.Contains(pixel) || input.BlockingUi(pixel))
                return false;
            var ray = camera.ScreenPointToRay(pixel);
            float distance = Vector3.Distance(ray.origin,head.TransformPoint(p));
            return !rest.Raycast(ray,out _,distance-1e-7f);
        }

        static Anchor AnchorOf(in Target site) => new(site.Triangle,site.Weights);

        bool Pads(in Target site, in Section s, PartKey key, float gap, Vector3[][] previous,
            out Vector3[][] pads)
        {
            pads = new Vector3[2][];
            var sweep = new Vector3[2][];
            var n = site.Normal;
            var side = Vector3.ProjectOnPlane(s.Across,n).normalized;
            var along = Vector3.Cross(n,side)*PadHalf;
            if (side.sqrMagnitude < .9f) return false;
            var edge = s.Across*(gap*.5f);
            if (input.FirstButton(Pixel(s.Center+slip-edge),Pixel(s.Center+slip+edge)) <= 1) return false;
            for (int i=0;i<2;++i)
            {
                float sign = i==0 ? -1 : 1;
                Vector3 tip = s.Center+slip+sign*edge;
                Vector3 outer = tip+sign*side*PadThickness;
                if (PadClear != null && !PadClear(key,tip)) return false;
                var points = pads[i] = new[]{tip-along,tip+along,outer+along,outer-along};
                for (int j=0;j<points.Length;++j)
                {
                    var p = points[j];
                    if (!Visible(p) || Vector3.Dot(p-site.Position,n) < PadHeight) return false;
                    points[j] = p - Vector3.Dot(p-site.Position,n)*n;
                }
                var middle = (points[0]+points[2])*.5f;
                var from = previous == null ? middle : (previous[i][0]+previous[i][2])*.5f;
                if (!Unoccupied(key,from,middle,Mathf.Sqrt(PadHalf*PadHalf+PadThickness*PadThickness*.25f))) return false;
                // Fit one conservative rectangle to both projected pads. Vertical
                // motion by itself can otherwise produce nanometre-wide slivers
                // in the hull and an ill-conditioned slope on the forehead.
                Vector3 across = side*(.5f*PadThickness);
                var length = along;
                if (previous != null)
                {
                    var y = along.normalized;
                    foreach (var corner in previous[i])
                    {
                        var delta = corner-middle;
                        across = side*Mathf.Max(across.magnitude,Mathf.Abs(Vector3.Dot(delta,side)));
                        length = y*Mathf.Max(length.magnitude,Mathf.Abs(Vector3.Dot(delta,y)));
                    }
                }
                sweep[i] = new[]{middle-across-length,middle-across+length,
                    middle+across+length,middle+across-length};
            }
            // K6 checks the full swept rectangles, including the space between samples.
            var result = support.Check(new Footprint(AnchorOf(site),sweep,.0002f),camera);
            if (!result.Valid)
            {
                LastRejection = $"pad {result.Reason} ({result.Triangle})";
                return false;
            }
            foreach (var hit in result.Supports)
                if (Vector3.Dot(hit.Normal,n)<.7f ||
                    Vector3.Dot(s.Center-hit.PointM,n)-Mathf.Abs(Vector3.Dot(edge,n)) < PadHeight) return false;
            return true;
        }

        static float SegmentDistance(Vector3 p,Vector3 a,Vector3 b)
        {
            Vector3 delta = b-a;
            float t = delta.sqrMagnitude > 0 ? Mathf.Clamp01(Vector3.Dot(p-a,delta)/delta.sqrMagnitude) : 0;
            return Vector3.Distance(p,a+t*delta);
        }

        static Vector3 Local(V3 v) => new(v.X,v.Y,v.Z);
        static V3 Metric(Vector3 v) => new(v.x,v.y,v.z);

        bool RemainingGroup(PartKey held)
        {
            foreach (var part in session.Current.Parts)
                if (part.Linked && part.Key.Id==held.Id && part.Key.Part!=held.Part) return true;
            return false;
        }

        float SiteRadius(int index) => layout.SiteRadiiM?[index] ?? .0004f;

        bool Unoccupied(PartKey key, Vector3 a, Vector3 b, float radius, bool protectSiblings = false)
        {
            for (int i=0;i<layout.Count;++i)
            {
                var other = layout[i];
                if (other.Id==key.Id && (!protectSiblings || !RemainingGroup(key))) continue;
                if (SegmentDistance(other.Position,a,b) < radius+SiteRadius(i)) return false;
            }
            bool Clear(in LandingData seat)
            {
                if (seat.Key.Equals(key)) return true;
                var center = Local(seat.PointM);
                float r = 0;
                foreach (var corner in seat.FootprintM) r = Mathf.Max(r,Vector3.Distance(Local(corner),center));
                return SegmentDistance(center,a,b) >= radius+r;
            }
            foreach (var seat in session.Current.Landings) if (!Clear(seat)) return false;
            foreach (var seat in session.ScheduledLandings) if (!Clear(seat)) return false;
            return true;
        }

        const int Corners = 12;
        static float OuterRadius(float radius) => radius/Mathf.Cos(Mathf.PI/Corners);
        static Vector3[] Outline(Vector3 center,Vector3 n,Vector3 right,float radius)
        {
            var points = new Vector3[Corners];
            var up = Vector3.Cross(n,right);
            float r = OuterRadius(radius);
            for (int i=0;i<Corners;i++)
            {
                float angle = 2*Mathf.PI*i/Corners;
                points[i] = center+r*(right*Mathf.Cos(angle)+up*Mathf.Sin(angle));
            }
            return points;
        }

        readonly struct Seat
        {
            public readonly Target Site;
            public readonly Vector3 Axis;
            public readonly Vector3[] CornersM;
            public readonly float Radius;

            public Seat(in Target site,Vector3 axis,Vector3[] points,float radius) =>
                (Site,Axis,CornersM,Radius) = (site,axis,points,radius);

            public LandingData At(PartKey key,double time) => new(key,time,Site.Triangle,Metric(Site.Weights),
                Metric(Site.Position),Metric(Site.Normal),Metric(Axis),Array.ConvertAll(CornersM,Metric));
        }

        bool TrySeat(Vector3 desired, bool carrying, out Seat next)
        {
            next = default;
            float radius = section.Radius;
            var origin = carrying ? seat.Site : site;
            if (!LoopSupport.Project(rest,layout.Support.Geometry,desired,origin.Normal,out var hit) ||
                Vector3.Dot(hit.Normal,origin.Normal)<.7f) return false;
            var right = Vector3.ProjectOnPlane(rightAtGrip,hit.Normal).normalized;
            if (right.sqrMagnitude < .99f) return false;
            var outline = Outline(hit.Position,hit.Normal,right,radius);
            float outer = Vector3.Distance(outline[0],hit.Position);
            float travel = carrying ? outer : Mathf.Min(outer,.5f*section.Width+PadThickness);
            if (!Unoccupied(key,origin.Position,hit.Position,travel,carrying) ||
                !Unoccupied(key,hit.Position,hit.Position,outer,true)) return false;
            // Keep the triangle anchor on the mesh. As in PartFlight.Rest, the
            // supporting plane must clear every clipped patch under the object.
            var area = new Footprint(AnchorOf(hit),new[]{outline},.0002f);
            var floor = support.Check(area,camera);
            if (!floor.Valid) return false;
            float rise = 0;
            foreach (var patch in floor.Supports)
                rise = Mathf.Max(rise,Vector3.Dot(patch.PointM-hit.Position,hit.Normal));
            if (rise>0)
            {
                for (int i=0;i<outline.Length;i++) outline[i] += hit.Normal*rise;
                if (!support.Check(area,camera).Valid) return false;
            }
            var start = carrying ? seat.CornersM : Outline(origin.Position,origin.Normal,rightAtGrip,travel);
            var sweep = new Footprint(AnchorOf(origin),new[]{outline},.0002f,new[]{start});
            if (SeatClear != null && !SeatClear(key,sweep) || !support.Check(sweep,camera).Valid) return false;
            foreach (var corner in outline)
                if (input.FirstButton(Pixel(hit.Position),Pixel(corner)) <= 1) return false;
            next = new Seat(hit,right,outline,radius);
            return true;
        }

        bool Reserve()
        {
            var up = Vector3.Cross(site.Normal,rightAtGrip);
            float distance = section.Radius + Mathf.Max(.0005f,section.Width*.5f) + .0002f;
            // Start the search outside the whole K7 site when another group
            // remains. Even the outer vertices of the resting outline must fit.
            if (RemainingGroup(key))
                for (int i=0;i<layout.Count;i++)
                    if (layout[i].Id==key.Id)
                    {
                        distance = Mathf.Max(distance,OuterRadius(section.Radius)+SiteRadius(i)+.0002f);
                        break;
                    }
            for (int i=0;i<8;i++)
            {
                float theta = i*Mathf.PI*.25f;
                var offset = distance*(up*Mathf.Cos(theta)+rightAtGrip*Mathf.Sin(theta));
                if (TrySeat(site.Position+offset,false,out seat)) return true;
            }
            return false;
        }
    }
}
