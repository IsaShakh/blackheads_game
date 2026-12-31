using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Face
{
    // A2.0.5 in the current tangent frame. The direction also depends on the
    // pieces still on the skin, so a table of absolute poses cannot be reused.
    internal sealed class Landing
    {
        readonly MeshCollider skin;
        readonly PoreMotion[] all;
        readonly Vector3[] offsets = new Vector3[TissueDrape.PlugSize];
        readonly bool[] stem = new bool[TissueDrape.PlugSize];

        internal Landing(MeshCollider skin, PoreMotion[] pores)
        {
            this.skin = skin;
            all = pores;
        }

        internal PlugFlight Solve(PoreMotion p)
        {
            var n = p.Target.Normal;
            var centre = p.Target.Position;
            var tr = skin.transform;
            var root = p.ClearRoot;
            var tip = Vector3.zero;
            for (int i = 0; i < offsets.Length; ++i)
            {
                var d = offsets[i] = p.Point(i)-root;
                if (Vector3.Dot(d-tip,n) > 0) tip = d;
            }
            float length = tip.magnitude;
            for (int i = 0; i < stem.Length; ++i)
                stem[i] = Vector3.Dot(offsets[i],tip) < .36f*length*length;

            float best = float.NegativeInfinity;
            var direction = p.Right;
            for (int k = 0; k < 24; ++k)
            {
                var candidate = Quaternion.AngleAxis(15*k,n)*p.Right;
                var a = centre-candidate*.00018f;
                float clearance = .00045f;
                foreach (var other in all)
                {
                    if (other == p || other.Carried || (other.Target.Position-centre).sqrMagnitude > .005f*.005f) continue;
                    Score(other.Detached ? other.Flight.Support : other.Target.Position);
                    if (other.Detached)
                    {
                        Score(other.Flight.Root);
                        Score((other.Flight.Root+other.Flight.Support)*.5f);
                    }
                    void Score(Vector3 point)
                    {
                        var d = point-a;
                        float t = Mathf.Clamp(Vector3.Dot(d,candidate),0,length);
                        clearance = Mathf.Min(clearance,(d-t*candidate).magnitude-
                            other.RadiusMm*.001f-p.RadiusMm*.001f*Mathf.Lerp(.54f,1,t/length));
                    }
                }
                if (clearance <= best) continue;
                if (!Project(a+length*candidate,out var end) ||
                    Mathf.Abs(Vector3.Dot(end-centre,n)) > .0008f) continue;
                best = clearance;
                direction = candidate;
            }

            var across = Vector3.Cross(n,direction);
            var flat = Quaternion.FromToRotation(tip,direction);
            var basePoint = centre-direction*.00018f;
            float angle = 0, raise = 0;
            Quaternion rest = default;
            Vector3 support = default;
            // Balance the lowest cap and tail samples. Projection is against
            // the unchanged mesh, in metres. Only runs at the detach event.
            for (int step = 0; step < 7; ++step)
            {
                rest = Quaternion.AngleAxis(angle*Mathf.Rad2Deg,across)*flat;
                float tail = -1, cap = -1, tx = 0, cx = 0;
                for (int i = 0; i < offsets.Length; ++i)
                {
                    var q = rest*offsets[i];
                    var world = basePoint+q;
                    if (!Project(world,out var surface)) continue;
                    float h = Vector3.Dot(surface-world,n);
                    if (stem[i])
                    {
                        if (h > tail) { tail = h; tx = Vector3.Dot(q,direction); }
                    }
                    else if (h > cap)
                    {
                        cap = h;
                        cx = Vector3.Dot(q,direction);
                        support = surface;
                    }
                }
                raise = Mathf.Max(tail,cap)+.000004f;
                if (Mathf.Abs(tail-cap) < .0000005f || step == 6) break;
                angle = Mathf.Clamp(angle+(tail-cap)/Mathf.Max(.0005f,cx-tx),-.86f,.86f);
            }
            // The first point of contact can change on a convex ridge.
            // Solve the tilted pose as well, then ease the correction away.
            var final = basePoint+n*raise;
            var pivot = support+.000004f*n;
            var impact = Quaternion.AngleAxis(4,across)*rest;
            var start = pivot-impact*(Quaternion.Inverse(rest)*(pivot-final));
            float adjust = 0;
            foreach (var offset in offsets)
            {
                var point = start+impact*offset;
                if (Project(point,out var surface))
                    adjust = Mathf.Max(adjust,Vector3.Dot(surface-point,n)+.000004f);
            }
            return new PlugFlight(support*1000,pivot*1000,final*1000,impact,rest,n*adjust);

            bool Project(Vector3 point, out Vector3 surface)
            {
                var ray = new Ray(tr.TransformPoint(point+n*.004f),tr.TransformDirection(-n));
                bool ok = skin.Raycast(ray,out var hit,.008f);
                surface = tr.InverseTransformPoint(hit.point);
                return ok;
            }
        }
    }

    // ToolsV2. The K7 footprint is a conservative envelope of the whole body in the
    // tangent plane. A landing must pass the same K6 check as ToolDriver.Register.
    internal static class PartLanding
    {
        const float MaxGap = .0002f;
        static V3 Numeric(Vector3 v) => new(v.x,v.y,v.z);

        internal static bool Find(LoopView loop,SkinSite site,PartKey key,Snapshot current,double at,
            out LandingData seat,FaceGeometry probe = null)
        {
            float radius = (float)site.Data.landingRadiusM;
            float distance = radius + Mathf.Min(.00125f,(float)site.Data.radiusM) + .00008f;
            // Step round the opening in both directions. The second group of 08 starts
            // opposite the first, even if both groups lose their link in the same stamp.
            var first = key.Part == 0 ? site.Right : -site.Right;
            for (int i = 0; i < 16; ++i)
            {
                float angle = 22.5f*((i+1)/2)*(i%2 == 0 ? -1 : 1);
                var direction = Quaternion.AngleAxis(angle,site.Normal)*first;
                var point = site.Position + direction*distance;
                if (TrySeat(loop,site,key,current,at,point,direction,out seat,probe)) return true;
            }
            seat = default;
            return false;
        }

        internal static bool TrySeat(LoopView loop,SkinSite site,PartKey key,Snapshot current,double at,
            Vector3 candidate,Vector3 direction,out LandingData seat,FaceGeometry probe = null)
        {
            seat = default;
            var head = loop.Rest.transform;
            var axis = site.Normal;
            var ray = new Ray(head.TransformPoint(candidate+axis*.003f),head.TransformVector(-axis));
            if (!loop.Rest.Raycast(ray,out var hit,head.TransformVector(axis*.006f).magnitude)) return false;
            var normal = loop.Rim.Normal(hit);
            if (Vector3.Dot(normal,axis) < .7f) return false;
            var point = head.InverseTransformPoint(hit.point);
            float radius = (float)site.Data.landingRadiusM;
            var field = probe == null ? loop.Parts : probe.Field;
            if (field != null && field.BackgroundOccupied(site.Site,point,radius)) return false;
            if (Occupied(loop,current,key,point,radius,probe)) return false;

            var tangent = Vector3.ProjectOnPlane(direction,normal).normalized;
            if (tangent.sqrMagnitude < .99f) return false;
            var across = Vector3.Cross(normal,tangent);
            var data = site.Data.landing;
            var outline = new Vector3[data.Length];
            for (int i = 0; i < data.Length; ++i)
                outline[i] = point + tangent*data[i].x + across*data[i].y;
            var query = probe?.Support ?? loop.Rim.Support(loop.Layout.Support);
            var view = probe == null ? loop.Camera : probe.Camera;
            var anchor = new Anchor(hit.triangleIndex,hit.barycentricCoordinate);
            var area = new Footprint(anchor,new[]{outline},MaxGap);
            var check = query.Check(area,view);
            if (!check.Valid) return false;

            // The clipped patches cover edges and interior. A linear height reaches
            // its maximum at one of their vertices. Lift the support plane above that
            // crest while keeping PointM exactly on the indexed source triangle.
            float rise = 0;
            foreach (var sample in check.Supports)
                rise = Mathf.Max(rise,Vector3.Dot(sample.PointM-point,normal));
            if (rise > 0)
            {
                for (int i = 0; i < outline.Length; ++i) outline[i] += normal*rise;
                if (!query.Check(area,view).Valid) return false;
            }
            seat = new LandingData(key,at,anchor.Triangle,Numeric(anchor.Weights),Numeric(point),Numeric(normal),
                Numeric(tangent),System.Array.ConvertAll(outline,Numeric));
            return true;
        }

        static bool Occupied(LoopView loop,Snapshot current,PartKey key,Vector3 point,float radius,FaceGeometry probe)
        {
            var p = Numeric(point);
            foreach (var other in current.Landings)
                if (Overlaps(other)) return true;
            foreach (var other in probe == null ? loop.Session.ScheduledLandings : probe.Scheduled)
                if (Overlaps(other)) return true;
            // A K7 trial can have a different set of targets than the visible scene.
            foreach (var part in current.Parts)
            {
                int id = part.Key.Id;
                if (!part.Linked || id == key.Id) continue;
                var position = probe == null ? loop.Site(id).Position : probe.Site(id).Position;
                float r = probe == null ? loop.PlacementRadius(id) : probe.Radius(id);
                if (Vector3.Distance(position,point) < radius+r) return true;
            }
            return false;

            bool Overlaps(LandingData other)
            {
                if (other.Key.Equals(key)) return true;
                float r = 0;
                foreach (var vertex in other.FootprintM)
                    r = Mathf.Max(r,V3.Distance(vertex,other.PointM));
                return V3.Distance(p,other.PointM) <= r+radius;
            }
        }
    }
}
