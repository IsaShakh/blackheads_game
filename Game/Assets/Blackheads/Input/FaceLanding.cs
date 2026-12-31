using System;
using Blackheads.Session;
using UnityEngine;
using Target = Blackheads.Gestures.NoseLayout.Target;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Gestures
{
    // Match the F3 rest-surface seat without instantiating a mesh or flight.
    // Register performs the final K6 check and schedules the real K3 transition.
    internal static class FaceLanding
    {
        static V3 Numeric(Vector3 p) => new(p.x,p.y,p.z);

        // PoreMotion.RetainedTip(Vector3.zero, shape, 1) in the site's local frame.
        static Vector3 ReleasedAxis(Shape shape)
        {
            var depth = (float)shape.DepthMeters;
            var scale = (float)shape.MouthDiameterMeters/(2*.00045f);
            return new Vector3(-depth*.31f,-.001f*.31f*scale,depth);
        }

        internal static Mount? Tray(LoopSession session,FaceExamples face,PartKey key)
        {
            if (!session.TryRead(key,out var part) || !part.Linked || part.Kind!=1) return null;
            var shape = session.ShapeFor(key.Id);
            var axis = ReleasedAxis(shape);
            var height = face.Data(1).heightM*(shape.DepthMeters/face.Original(1).DepthMeters);
            if (shape.MouthDiameterMeters is <=0 or >.00082 || axis.magnitude+height > .00232) return null;
            var q = Quaternion.AngleAxis(90,Vector3.up)*Quaternion.FromToRotation(axis,Vector3.down);
            return new Mount(key,0,new V3(0,.00086f,.22f*.001f),new System.Numerics.Quaternion(q.x,q.y,q.z,q.w));
        }

        // Mirror VacuumView.Carrier for a fresh stroke. The envelope includes
        // the tilted 01 tip or the full length of a straight 09 filament.
        internal static Mount? Tank(LoopSession session,FaceExamples face,Placement[] active,PartKey key)
        {
            if (!session.TryRead(key,out var part) || !part.Linked || part.Kind is not (1 or 9) ||
                part.Bend.LengthSquared()!=0 || face.Data(part.Kind).exitM is <=0 or >.0022) return null;
            var site = Array.Find(active,s=>s.Id==key.Id);
            if (site == null || site.RadiusM < (part.Kind==1 ? .0013f : .0021f)) return null;
            int used = 0;
            foreach (var m in session.Current.Mounts)
                if (session.TryRead(m.Key,out var prior) && prior.Owner==Owner.Reservoir && prior.CarrierId==0)
                    used++;
            if (used>=27) return null;
            var q = part.Kind==1 ? Quaternion.FromToRotation(ReleasedAxis(site.Shape),Vector3.forward)
                : Quaternion.identity;
            return new Mount(key,0,new V3(0,0,.0001f),new System.Numerics.Quaternion(q.x,q.y,q.z,q.w));
        }

        static Vector2[] Contour(FaceExamples face, Placement site)
        {
            var data = face.Data(site.Kind);
            float across = 1, depth = 1;
            if (site.Kind<=3)
            {
                var original = face.Original(site.Kind);
                across = site.Kind==1 ? (float)(site.Shape.MouthDiameterMeters/original.MouthDiameterMeters)
                    : site.RadiusM/data.radiusM;
                depth = (float)(site.Shape.DepthMeters/original.DepthMeters);
                if (site.Kind==1) across = Mathf.Max(across,depth);
            }
            return Array.ConvertAll(data.landing,v=>new Vector2(v.x*depth,v.y*across));
        }

        internal static float Radius(FaceExamples face,Placement site) => Radius(Contour(face,site));

        static float Radius(Vector2[] shape)
        {
            float radius = 0;
            foreach (var vertex in shape) radius = Mathf.Max(radius,vertex.magnitude);
            return radius;
        }

        internal static bool TryLand(MeshCollider rest, ToolDriver driver, SupportQuery support,
            FaceExamples face, Placement[] sites, Placement site, Target p, PartKey key, double at)
        {
            var shape = Contour(face,site);
            float radius = Radius(shape);
            // A 01 reservation may be larger than its actual body. Only
            // neighbours use that clearance, exactly as in F3 PartLanding.
            float body = site.Kind switch
            {
                1 => face.Data(1).radiusM*(float)(site.Shape.MouthDiameterMeters/face.Original(1).MouthDiameterMeters),
                2 or 3 => site.RadiusM,
                _ => face.Data(site.Kind).radiusM
            };
            float distance = radius+Mathf.Min(.00125f,body)+.00008f;
            var first = Vector3.Cross(p.Normal,Vector3.up).normalized;
            var mesh = driver.Character.Layout.Support.Geometry;
            var snapshot = driver.Current;
            for (int i=0;i<16;++i)
            {
                float angle = 22.5f*((i+1)/2)*(i%2==0 ? -1 : 1);
                var direction = Quaternion.AngleAxis(angle,p.Normal)*first;
                if (!LoopSupport.Project(rest,mesh,p.Position+direction*distance,p.Normal,out var hit) ||
                    Vector3.Dot(hit.Normal,p.Normal)<.7f || Occupied(hit.Position)) continue;
                var tangent = Vector3.ProjectOnPlane(direction,hit.Normal).normalized;
                var up = Vector3.Cross(hit.Normal,tangent);
                var outline = Array.ConvertAll(shape,v=>hit.Position+tangent*v.x+up*v.y);
                var area = new Footprint(new Anchor(hit.Triangle,hit.Weights),new[]{outline},.0002f);
                var check = support.Check(area,driver.Camera);
                if (!check.Valid) continue;
                float rise = 0;
                foreach (var sample in check.Supports)
                    rise = Mathf.Max(rise,Vector3.Dot(sample.PointM-hit.Position,hit.Normal));
                for (int j=0;j<outline.Length;++j) outline[j] += rise*hit.Normal;
                if (driver.Register(new LandingData(key,at,hit.Triangle,Numeric(hit.Weights),Numeric(hit.Position),
                    Numeric(hit.Normal),Numeric(tangent),Array.ConvertAll(outline,Numeric)))) return true;
            }
            return false;

            bool Occupied(Vector3 point)
            {
                bool Overlaps(LandingData other)
                {
                    float r = 0;
                    foreach (var vertex in other.FootprintM) r = Mathf.Max(r,V3.Distance(vertex,other.PointM));
                    return V3.Distance(other.PointM,Numeric(point))<=radius+r;
                }
                foreach (var other in snapshot.Landings) if (Overlaps(other)) return true;
                foreach (var other in driver.Character.Loop.ScheduledLandings) if (Overlaps(other)) return true;
                foreach (var neighbor in sites)
                {
                    if (neighbor.Site==site.Site || neighbor.RadiusM==0 ||
                        Vector3.Distance(mesh.Resolve(neighbor.Binding).Position,point)>=radius+neighbor.RadiusM) continue;
                    if (!neighbor.Active) return true;
                    foreach (var part in snapshot.Parts)
                        if (part.Linked && part.Key.Id==neighbor.Id) return true;
                }
                return false;
            }
        }
    }
}
