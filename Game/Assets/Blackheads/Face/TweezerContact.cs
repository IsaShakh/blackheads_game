using System;
using System.Collections.Generic;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    // A translated box is the sum of its three axes and the segment of motion.
    // Extruding it towards the eye also rejects a hidden pad between input knots.
    internal readonly struct JawSweep
    {
        readonly Vector3 centre, x, y, z, half, first, travel, sight;
        readonly float radius;

        internal JawSweep(Vector3 from,Vector3 to,Vector3 x,Vector3 y,Vector3 z,Vector3 half,
            Vector3 eye = default,Vector3? initialHalf = null)
        {
            centre = (from+to)*.5f;
            this.x = x;
            this.y = y;
            this.z = z;
            this.half = half + Vector3.one * 1e-8f;
            first = (initialHalf ?? half) + Vector3.one * 1e-8f;
            Vector3 move = (to-from)*.5f;
            travel = new Vector3(Vector3.Dot(move,x),Vector3.Dot(move,y),Vector3.Dot(move,z));
            sight = new Vector3(Vector3.Dot(eye,x),Vector3.Dot(eye,y),Vector3.Dot(eye,z));
            radius = Mathf.Max(first.magnitude,this.half.magnitude)+move.magnitude;
        }

        // T6 supplies one candidate centre without a side index. Once the
        // boxes overlap a lateral step can cross the old centreline. Retain
        // both possible starts, avoiding a blind wedge behind the trailing tip.
        internal static (Vector3 first,Vector3? other) Starts(Vector3 left,Vector3 right,
            Vector3 tip,Vector3 side,float halfWidth)
        {
            bool negative = Vector3.Dot(tip-(left+right)*.5f,side) < 0;
            Vector3 first = negative ? left : right;
            if (Vector3.Dot(right-left,side) > 2*halfWidth) return (first,null);
            return (first,negative ? right : left);
        }

        Vector3 Local(Vector3 p)
        {
            p -= centre;
            return new Vector3(Vector3.Dot(p,x),Vector3.Dot(p,y),Vector3.Dot(p,z));
        }

        internal bool Near(Vector3 point,float size)
        {
            var delta = Local(point);
            delta -= Mathf.Max(0,Vector3.Dot(delta,sight))*sight;
            return delta.sqrMagnitude <= (radius+size)*(radius+size);
        }

        bool Separates(Vector3 axis,Vector3 a,Vector3 b,Vector3 c)
        {
            float d = Vector3.Dot(axis,a);
            var weights = new Vector3(Mathf.Abs(axis.x),Mathf.Abs(axis.y),Mathf.Abs(axis.z));
            float start = Vector3.Dot(first,weights), end = Vector3.Dot(half,weights);
            float step = Vector3.Dot(axis,travel);
            float high = Mathf.Max(start-step,end+step), low = Mathf.Min(-start-step,-end+step);
            if (d >= low && d <= high) return false;
            float e = Vector3.Dot(axis,b), f = Vector3.Dot(axis,c);
            float direction = Vector3.Dot(axis,sight);
            return d > high && e > high && f > high && direction <= 0 ||
                d < low && e < low && f < low && direction >= 0;
        }

        bool Edge(Vector3 edge,Vector3 a,Vector3 b,Vector3 c) =>
            Separates(new Vector3(0,edge.z,-edge.y),a,b,c) ||
            Separates(new Vector3(-edge.z,0,edge.x),a,b,c) ||
            Separates(new Vector3(edge.y,-edge.x,0),a,b,c) ||
            Separates(Vector3.Cross(edge,travel),a,b,c) ||
            Separates(Vector3.Cross(edge,sight),a,b,c);

        internal bool Hits(Vector3 a,Vector3 b,Vector3 c)
        {
            a = Local(a);
            b = Local(b);
            c = Local(c);
            // Separating axes of the two convex sets. This also covers a thin
            // triangle that crosses the pad with every vertex outside its hull.
            return !(Separates(Vector3.forward,a,b,c) || Separates(Vector3.right,a,b,c) ||
                Separates(Vector3.up,a,b,c) || Edge(travel,a,b,c) || Edge(sight,a,b,c) ||
                Separates(Vector3.Cross(b-a,c-a),a,b,c) ||
                Edge(b-a,a,b,c) || Edge(c-b,a,b,c) || Edge(a-c,a,b,c));
        }
    }

    internal static class JawSlice
    {
        // A rigid vertical pad may meet a sloping wax side several microns
        // before its centre touches. Seat the neighbouring vertices against
        // the finite face, with a soft falloff towards the uncompressed cap.
        internal static Vector3 Fit(Vector3 point,Vector3 centre,float half,float closure,byte face)
        {
            var d = point-centre;
            float y = Mathf.Abs(d.y), z = Mathf.Abs(d.z);
            if (face == 0 && (y >= .00021f || z >= .00021f)) return point;
            float influence = face > 0 ? 1 : (1-PoreMotion.Ease(.00011f,.00021f,y))*
                (1-PoreMotion.Ease(.00014f,.00021f,z));
            float side = Mathf.Abs(d.x);
            float limit = face > 0 ? half : half+Mathf.Max(0,d.z-.00014f)*.7f;
            float target = Mathf.Min(side,limit);
            if (side < half)
                target += (half-side)*PoreMotion.Ease(.8f,1,closure)*
                    (face == 2 ? 1 : 1-PoreMotion.Ease(.000056f,.000115f,half-side));
            point.x += Mathf.Sign(d.x)*(target-side)*influence;
            return point;
        }

        // A low-detail triangle can cover the entire pad with all its vertices
        // outside the working band. Constrain its vertices as a unit. The two
        // triangles pierced by the material line must touch the closed faces.
        internal static void Mark(List<Vector3> vertices,List<int> indices,Vector3 centre,byte[] flags)
        {
            Array.Clear(flags,0,vertices.Count);
            for (int i = 0; i < indices.Count; i += 3)
            {
                int ia = indices[i], ib = indices[i+1], ic = indices[i+2];
                var a = vertices[ia]-centre;
                var b = vertices[ib]-centre;
                var c = vertices[ic]-centre;
                const float y = .000042f, z = .000058f;
                if (a.y > y && b.y > y && c.y > y || a.y < -y && b.y < -y && c.y < -y ||
                    a.z > z && b.z > z && c.z > z || a.z < -z && b.z < -z && c.z < -z) continue;
                byte contact = Crosses(a,b,c,default,false,out _) ? (byte)2 : (byte)1;
                if (flags[ia] < contact) flags[ia] = contact;
                if (flags[ib] < contact) flags[ib] = contact;
                if (flags[ic] < contact) flags[ic] = contact;
            }
        }

        static bool Crosses(Vector3 a,Vector3 b,Vector3 c,Vector3 centre,bool hair,out float hit)
        {
            hit = 0;
            var edge = b-a;
            var next = c-a;
            var delta = centre-a;
            float u = hair ? edge.x : edge.y;
            float v = hair ? next.x : next.y;
            float w = hair ? delta.x : delta.y;
            float det = u*next.z-v*edge.z;
            if (Mathf.Abs(det) < 1e-16f) return false;
            float s = (w*next.z-v*delta.z)/det;
            float t = (u*delta.z-w*edge.z)/det;
            if (s < -1e-5f || t < -1e-5f || s+t > 1.00001f) return false;
            var point = a+s*edge+t*next;
            hit = hair ? point.y : point.x;
            return true;
        }

        // Intersect a single material line with the current F3 triangles. The
        // line runs along X for wax and along Y across the arch of a single hair.
        internal static bool Cut(List<Vector3> vertices,List<int> indices,Vector3 centre,bool hair,
            out Vector3 left,out Vector3 right)
        {
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            for (int i = 0; i < indices.Count; i += 3)
            {
                var a = vertices[indices[i]];
                var b = vertices[indices[i+1]];
                var c = vertices[indices[i+2]];
                if (a.z > centre.z && b.z > centre.z && c.z > centre.z ||
                    a.z < centre.z && b.z < centre.z && c.z < centre.z) continue;
                if (!Crosses(a,b,c,centre,hair,out float hit)) continue;
                low = Mathf.Min(low,hit);
                high = Mathf.Max(high,hit);
            }
            left = right = centre;
            if (!(high > low)) return false;
            if (hair) { left.y = low; right.y = high; }
            else { left.x = low; right.x = high; }
            return true;
        }
    }

    public sealed partial class SkinParts
    {
        TweezersInput tweezers;
        Func<PartState,Shape,JawSection> exported;
        ToolPose? opposed;
        PartKey? pulled;
        double relaxedAt;
        float load, sectionHeight;
        PartKey? pinched;
        Vector3 pinchCentre;
        float pinchHalf, closure, compression;
        byte[] pinchFaces = Array.Empty<byte>();

        internal void BindTweezers(TweezersInput input)
        {
            if (tweezers != null && tweezers != input)
            {
                // A stale driver must not fall through to its synthetic gauge.
                tweezers.Profile = (_,_) => default;
                tweezers.PadClear = (_,_) => false;
                tweezers.SeatClear = (_,_) => false;
                exported = null;
            }
            Grip(null);
            tweezers = input;
            if (input == null) return;
            if (input.Profile != Profile) exported = input.Profile;
            input.Profile = Profile;
            input.PadClear = PadClear;
            input.SeatClear = SeatClear;
        }

        FaceGeometry probe;
        Camera ContactCamera => probe == null ? loop.Camera : probe.Camera;

        bool Live(PartKey key,out SkinSite site)
        {
            site = null;
            if (disposed || !loop) return false;
            if (probe == null)
            {
                if (tweezers == null || Session == null || loop.Parts != this ||
                    key.Run != Session.Loop.Current.Run) return false;
            }
            else if (!probe.TryRead(key,out _)) return false;
            return active.TryGetValue(key.Id,out site) && (uint)key.Part < (site.Shape.Groups?.Count ?? 1);
        }

        bool ReadContact(PartKey key,out PartState part) => probe != null
            ? probe.TryRead(key,out part) : Session.Loop.TryRead(key,out part);

        internal JawSection Profile(PartState part,Shape shape)
        {
            if (exported == null || !Live(part.Key,out var site) || !part.Linked ||
                site.Kind != part.Kind || shape.Kind != part.Kind ||
                part.Kind == 8 && (shape.Groups?.Count != site.Shape.Groups.Count || !catalog.Fits(shape)) ||
                part.Kind is 2 or 3 && !part.AccessB ||
                part.Kind == 10 && part.Path < shape.InitialFree) return default;
            // T6 decides whether the catalogue permits a grip, including the
            // outgoing tangent when B is released. Only refine the two faces.
            var sample = exported(part,shape);
            if (!(sample.LandingRadiusM > 0) || sample.Left == sample.Right) return default;
            var centre = (sample.Left+sample.Right)*.5f;
            Vector3 left,right;
            bool cut = part.Kind is 7 or 8
                ? HairParts.TweezerSection(site,part,centre,out left,out right)
                : masses.TweezerSection(site,part,centre,out left,out right);
            if (!cut || Vector3.Dot(right-left,sample.Right-sample.Left) <= 0) return default;
            var axis = part.Kind == 10 ? (Vector3.forward+(right-left).normalized).normalized : sample.Axis;
            return new JawSection(left,right,sample.LandingRadiusM,axis,sample.AfterB);
        }

        // Consume every published knot. PadClear and SeatClear only read this
        // history, so a failed candidate or a repeated probe cannot move a pad.
        internal void Grip(ToolPose? pose)
        {
            if (pose is ToolPose p && (p.Tool != ToolCode.Tweezers ||
                p.Run != (probe?.Current?.Run ?? Session?.Loop.Current.Run) || p.Key is PartKey k && k.Run != p.Run)) return;
            if (pose is ToolPose valid && valid.Valid && valid.Key is PartKey key &&
                Live(key,out var site) && valid.Points is { Length: >= 4 } &&
                valid.Factors is { Length: >= 4 } && ReadContact(key,out var part) &&
                part.Owner is Owner.Target or Owner.Jaws)
            {
                if (pulled.HasValue && !pulled.Value.Equals(key)) Grip(null);
                opposed = valid;
                pulled = key;
                sectionHeight = Vector3.Dot(valid.Points[2]-site.Position,site.Normal);
                load = part.Linked ? Mathf.Clamp01(valid.Factors[1]*valid.Factors[2]) : 0;
                if (part.Kind == 8) load *= (float)site.Shape.Groups[key.Part].Share;
                if (part.Kind == 10) load *= (float)(1-part.Path);
                if (part.Kind is 1 or 2 or 3 or 6)
                {
                    var centre = Quaternion.Inverse(site.Rotation)*
                        ((part.Linked ? valid.Center : valid.Points[2])-site.Position);
                    dirty |= !centre.Equals(pinchCentre) || closure != valid.Factors[0] ||
                        pinchHalf != valid.Factors[3]*.5f || !pinched.HasValue;
                    pinchCentre = centre;
                    pinched = key;
                    pinchHalf = valid.Factors[3]*.5f;
                    closure = valid.Factors[0];
                }
                return;
            }
            if (opposed.HasValue && pose.HasValue) relaxedAt = pose.Value.At;
            opposed = null;
            if (!pose.HasValue && pulled is PartKey old)
            {
                if (active.TryGetValue(old.Id,out var prior)) SetLift(prior,0);
                pulled = null;
                dirty |= pinched.HasValue;
                pinched = null;
                compression = 0;
            }
        }

        void SetLift(SkinSite site,float lift)
        {
            if (site.GripLift == lift) return;
            site.GripLift = lift;
            dirty = true;
        }

        void RestoreGrip(Snapshot current)
        {
            if (pulled is not PartKey key) return;
            if (key.Run != current.Run || !ReadContact(key,out var part) ||
                part.Owner is not (Owner.Target or Owner.Jaws or Owner.InFlight))
            {
                Grip(null);
                return;
            }
            float amount = 1;
            if (!opposed.HasValue)
            {
                double elapsed = Math.Max(0,(probe?.ActiveSeconds ?? Session.Loop.Timeline.ActiveSeconds)-relaxedAt);
                amount = (float)Math.Exp(-elapsed/.045);
                if (amount < .001f) { Grip(null); return; }
            }
            // The open section has clearance. No clamp before actual closure.
            float next = amount*Mathf.SmoothStep(0,1,closure*3);
            dirty |= pinched.HasValue && next != compression;
            compression = next;
            SetLift(active[key.Id],part.Linked ? .000034f*load*amount : 0);
        }

        // The root follows the skin while a narrow band of wax stretches below
        // the grip. Keep the actual cut still. K4/K5 remain the only travel source.
        void Stretch(Body body,SkinSite site)
        {
            if (pinched is not PartKey key || !key.Equals(body.State.Key)) return;
            body.Mesh.GetTriangles(neighbourFaces,0);
            StretchSection(site,vertices);
            body.Mesh.SetVertices(vertices);
            body.Mesh.RecalculateNormals();
        }

        void StretchSection(SkinSite site,List<Vector3> vertices)
        {
            float span = sectionHeight-.00012f;
            if (pinchFaces.Length < vertices.Count) pinchFaces = new byte[vertices.Count];
            JawSlice.Mark(vertices,neighbourFaces,pinchCentre,pinchFaces);
            for (int i = 0; i < vertices.Count; i++)
            {
                var p = vertices[i];
                if (p.z > 0 && p.z < span && site.GripLift > 0)
                {
                    float t = p.z/span;
                    float stretch = 4*t*(1-t)*Mathf.Min(.065f,site.GripLift/span);
                    p = new Vector3(p.x*(1-stretch),p.y*(1-stretch),p.z+span*stretch*.32f);
                }
                vertices[i] = Vector3.Lerp(p,JawSlice.Fit(p,pinchCentre,pinchHalf,closure,pinchFaces[i]),compression);
            }
        }

        internal Pose HeldPose(PartState part,ToolPose pose)
        {
            var site = active[part.Key.Id];
            if (!pose.Valid || pose.Tool != ToolCode.Tweezers || pose.Run != part.Key.Run ||
                pose.Key is not PartKey key || !key.Equals(part.Key) || pose.Points is not { Length: >= 3 })
                return PartFlight.First(site,part);
            // Points[2] remains at the original final material section in carry.
            return new Pose(site.Position+(pose.Center-pose.Points[2]),site.Rotation);
        }

        readonly List<int> contactFaces = new(), displaced = new(), neighbourFaces = new();
        readonly List<Vector3> contactShell = new(), neighbourVertices = new();
        ReliefBlock[] contactBlocks;
        int contactRevision = -1, blocks;

        // K6 already covers all triangles of the rest collider. Index only the
        // changed patches of the visible F3 skin, once per displayed revision.
        void RefreshContact()
        {
            if (contactRevision == field.Revision) return;
            contactShell.Clear();
            displaced.Clear();
            var points = field.Positions;
            var rest = RestPoints;
            const int count = 24*3;
            contactBlocks ??= new ReliefBlock[(contactFaces.Count+count-1)/count];
            for (int i = 0; i < contactFaces.Count; i += 3)
            {
                int a = contactFaces[i], b = contactFaces[i+1], c = contactFaces[i+2];
                if (points[a].Equals(rest[a]) && points[b].Equals(rest[b]) && points[c].Equals(rest[c]))
                    continue;
                displaced.Add(a);
                displaced.Add(b);
                displaced.Add(c);
                contactShell.Add(points[a]);
                contactShell.Add(points[b]);
                contactShell.Add(points[c]);
            }
            blocks = (contactShell.Count+count-1)/count;
            for (int i = 0; i < blocks; ++i)
                contactBlocks[i] = new ReliefBlock(contactShell,i*count,Math.Min(contactShell.Count,(i+1)*count));
            contactRevision = field.Revision;
        }

        bool SkinClear(in JawSweep sweep,SkinSite cover = null)
        {
            RefreshContact();
            for (int b = 0; b < blocks; ++b)
            {
                var block = contactBlocks[b];
                if (!sweep.Near(block.Center,block.Radius)) continue;
                for (int i = block.First; i < block.End; i += 3)
                {
                    if (!sweep.Hits(contactShell[i],contactShell[i+1],contactShell[i+2])) continue;
                    if (cover == null || sweep.Hits(field.WithoutCover(displaced[i],cover),
                        field.WithoutCover(displaced[i+1],cover),field.WithoutCover(displaced[i+2],cover)))
                        return false;
                }
            }
            return true;
        }

        // A coarser outline can expose the far pad even with the correct jaw
        // width. Probe the full section in scratch space only for nearby bodies.
        // Blood beads and material already wrapped onto a sheet have their own mesh.
        void ContactTriangles(Body body)
        {
            var site = body.Site;
            if (site == null || !site.LowDetail || body.WrappedGrid != null)
            {
                body.Mesh.GetVertices(neighbourVertices);
                body.Mesh.GetTriangles(neighbourFaces,0);
                return;
            }
            var part = body.State;
            var key = part.Key;
            if (site.Kind is 7 or 8)
                HairParts.Occluder(site,part,splits.Contains(new PartKey(key.Run,key.Id,key.Part-1)),
                    splits.Contains(key),seamTravel.TryGetValue(key.Id,out float seam) ? seam : -1f,
                    neighbourVertices,neighbourFaces);
            else
                masses.Occluder(site,part,neighbourVertices,neighbourFaces,body.Fold);
            if (pinched is PartKey held && held.Equals(key)) StretchSection(site,neighbourVertices);
        }

        bool Outside(Body body,in JawSweep sweep)
        {
            if (body == null || !body.Renderer.enabled || body.Mesh.vertexCount == 0) return true;
            var tr = body.Renderer.transform;
            var matrix = Matrix4x4.TRS(tr.localPosition,tr.localRotation,tr.localScale);
            var bounds = body.Mesh.bounds;
            // Allow one extra extent for vertices omitted by the display mesh.
            float radius = Vector3.Scale(bounds.extents,tr.localScale).magnitude;
            if (!sweep.Near(matrix.MultiplyPoint3x4(bounds.center),
                body.Site?.LowDetail == true ? 2*radius : radius)) return true;
            ContactTriangles(body);
            for (int i = 0; i < neighbourVertices.Count; i++)
                neighbourVertices[i] = matrix.MultiplyPoint3x4(neighbourVertices[i]);
            for (int i = 0; i < neighbourFaces.Count; i += 3)
                if (sweep.Hits(neighbourVertices[neighbourFaces[i]],neighbourVertices[neighbourFaces[i+1]],
                    neighbourVertices[neighbourFaces[i+2]])) return false;
            return true;
        }

        bool NeighboursClear(PartKey key,in JawSweep sweep)
        {
            // Compare the entire key. The second fan at the same mouth is a
            // real obstacle. A blood bead can occlude a pad without owning a key.
            foreach (var pair in bodies)
                if (!pair.Key.Equals(key) && !Outside(pair.Value,sweep)) return false;
            foreach (var body in background.Values)
                if (!Outside(body,sweep)) return false;
            if (spots != null)
                foreach (var spot in spots)
                    if (!Outside(spot.Bead,sweep)) return false;
            return true;
        }

        // NeighboursClear deliberately excludes this key. Its own cap can still
        // hide the entire far tip. Probe the exposed outer edge, not the inner
        // contact plane that is supposed to touch the body. Sight uses the
        // current camera and the full F3 outline at the last displayed pose.
        bool VisibleEdge(Body body,SkinSite site,PartState part,Vector3 centre,Vector3 side,Vector3 n,bool folded)
        {
            if (body == null || !body.Renderer.enabled || body.Mesh.vertexCount == 0) return false;
            var t = body.Renderer.transform;
            var matrix = Matrix4x4.TRS(t.localPosition,t.localRotation,t.localScale);
            if (part.Kind is not (7 or 8) && part.Path != body.State.Path)
                masses.Occluder(site,part,neighbourVertices,neighbourFaces);
            else ContactTriangles(body);
            for (int i = 0; i < neighbourVertices.Count; ++i)
                neighbourVertices[i] = matrix.MultiplyPoint3x4(neighbourVertices[i]);
            bool Seen(Vector3 point)
            {
                var ray = new Sight(loop,ContactCamera,point);
                if (ray.Direction == default) return false;
                for (int i = 0; i < neighbourFaces.Count; i += 3)
                    if (ray.Blocked(neighbourVertices[neighbourFaces[i]],neighbourVertices[neighbourFaces[i+1]],
                        neighbourVertices[neighbourFaces[i+2]])) return false;
                return true;
            }
            var outer = centre+side*.000050f;
            if (Seen(outer)) return true;
            var end = Vector3.Cross(n,side)*.000034f;
            var dz = n*(folded ? .000004f : .000026f);
            return Seen(outer+end+dz) || Seen(outer-end+dz) ||
                Seen(outer+end-dz) || Seen(outer-end-dz);
        }

        internal bool PadClear(PartKey key,Vector3 tip)
        {
            if (!Live(key,out var site) || !ContactCamera || !loop.Rest || !loop.Rest.enabled ||
                !float.IsFinite(tip.sqrMagnitude) || !ReadContact(key,out var part) ||
                !part.Linked) return false;
            var sight = new Sight(loop,ContactCamera,tip);
            var n = site.Normal;
            if (Vector3.Dot(n,sight.Direction) < .7f) return false;
            var half = new Vector3(part.Kind == 10 ? .000060f : .000050f,.000042f,.000035f);
            Vector3 from = tip, side, centre;
            Vector3? alternateStart = null;
            if (opposed is ToolPose p && p.Key is PartKey prior && prior.Equals(key))
            {
                centre = p.Center;
                side = Vector3.ProjectOnPlane(p.Tangent,n).normalized;
                (from,alternateStart) = JawSweep.Starts(p.Points[0],p.Points[1],tip,side,half.x);
            }
            else
            {
                var cut = Profile(part,site.Shape);
                centre = site.Position+site.Rotation*((cut.Left+cut.Right)*.5f);
                side = Vector3.ProjectOnPlane(site.Rotation*(cut.Right-cut.Left),n).normalized;
            }
            if (side.sqrMagnitude < .99f) return false;
            var sweep = new JawSweep(from,tip,side,Vector3.Cross(n,side),n,half,sight.Direction);
            if (alternateStart is Vector3 other)
            {
                var alternate = new JawSweep(other,tip,side,Vector3.Cross(n,side),n,half,sight.Direction);
                if (!SkinClear(alternate) || !NeighboursClear(key,alternate)) return false;
            }
            return SkinClear(sweep) && NeighboursClear(key,sweep) &&
                bodies.TryGetValue(key,out var body) &&
                VisibleEdge(body,site,part,tip,Vector3.Dot(tip-centre,side) < 0 ? -side : side,n,part.Kind == 10);
        }

        static Vector3 Centre(Vector3[] points)
        {
            Vector3 sum = default;
            foreach (var p in points) sum += p-points[0];
            return points[0]+sum/points.Length;
        }

        internal bool SeatClear(PartKey key,Footprint area)
        {
            if (!Live(key,out var site) || !ReadContact(key,out var part) ||
                part.Owner is not (Owner.Target or Owner.Jaws) ||
                area.ContoursM is not { Length: 1 } || area.PreviousM is not { Length: 1 } ||
                area.ContoursM[0] is not { Length: >= 3 } outline ||
                area.PreviousM[0] is not { Length: >= 3 } start) return false;
            var to = Centre(outline);
            var from = Centre(start);
            var x = (outline[0]-to).normalized;
            var n = Vector3.Cross(x,(outline[1]-to).normalized).normalized;
            if (!(Vector3.Dot(n,site.Normal) > 0) || !float.IsFinite(from.sqrMagnitude)) return false;
            var y = Vector3.Cross(n,x);
            float radius = 0;
            foreach (var point in outline) radius = Mathf.Max(radius,(point-to).magnitude);
            if (!(radius > 0 && radius < .05f)) return false;
            // The landing transform places its lowest point 4 µm above this
            // plane. Reserve one micrometre for the numerical error of F3.
            var half = new Vector3(radius,radius,radius);
            var basePoint = to+n*(radius+.000003f);
            // 06 lies along the landing tangent (PartFlight.Orientation).
            // Its tall body clears the lip, but the corners of the square
            // circumscribing T6's disk can fall inside the funnel itself.
            var footprint = half;
            if (part.Kind == 6)
            {
                footprint.x = footprint.y = 0;
                foreach (var corner in site.Data.landing)
                {
                    footprint.x = Mathf.Max(footprint.x,Mathf.Abs(corner.x));
                    footprint.y = Mathf.Max(footprint.y,Mathf.Abs(corner.y));
                }
                if (!(footprint.x > 0 && footprint.y > 0)) return false;
            }
            var landing = new JawSweep(basePoint,basePoint,x,y,n,footprint);
            var cover = part.Linked && part.Kind is 2 or 3 ? site : null;
            if (!SkinClear(landing,cover) || !NeighboursClear(key,landing)) return false;

            // T6 supplies a narrow start while extracting and a full footprint
            // in carry. A landing-sized box at the mouth would reject both 08
            // groups. Test the convex hull of the two different envelopes.
            float initial = 0;
            foreach (var point in start) initial = Mathf.Max(initial,(point-from).magnitude);
            if (!(initial > 0 && initial < .05f)) return false;
            // Both groups share the K6 anchor. The narrow end of the actual
            // transfer starts at the selected shaft, not between the two fans.
            if (part.Linked && part.Kind == 8)
            {
                foreach (var grip in site.Data.grips)
                {
                    if (grip.part != key.Part) continue;
                    from += Vector3.ProjectOnPlane(site.Rotation*grip.center,site.Normal);
                    break;
                }
            }
            var lift = n*(radius+.00012f);
            var route = new JawSweep(from+lift,to+lift,x,y,n,half,
                initialHalf:new Vector3(initial,initial,radius));
            return NeighboursClear(key,route) && SkinClear(route,cover);
        }
    }
}
