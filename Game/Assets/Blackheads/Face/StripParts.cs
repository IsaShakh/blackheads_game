using System.Collections.Generic;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    public sealed partial class SkinParts
    {
        // Only a per-mesh sample cache. Travel, the two fronts and ownership
        // come from the same T7 pose and K3 snapshot, including after a rebind.
        readonly List<(Vector3 point,float height)> stripRelief = new();
        ToolPose? stripContact;
        Vector3[] stripGrid;
        int cornerSheet;
        readonly Dictionary<PartKey,Vector3> corners = new();

        // T7 locates a flake once, at placement. A previous tool may already
        // have lifted it. Keep that point fixed while its path on this sheet grows.
        internal void CaptureCorners(StripSheet sheet,Snapshot current)
        {
            if (sheet == null || sheet.Id == cornerSheet) return;
            corners.Clear();
            cornerSheet = sheet.Id;
            for (int i=0;i<current.Parts.Count;i++)
            {
                var part = current.Parts[i];
                if (part.Kind != 10 || !part.Linked) continue;
                var site = active[part.Key.Id];
                var section = BladeProfile(part,site.Shape,default);
                corners.Add(part.Key,site.Position+section.CenterOffsetM);
            }
        }

        internal bool Intact(PartKey key) => !splits.Contains(new PartKey(key.Run,key.Id,0));

        static float TipHeight(SkinSite site,PartState part) =>
            (float)(site.Data.heightM + site.Shape.DepthMeters*part.Volume);

        internal void PrepareStrip(in ToolPose pose,StripSheet sheet)
        {
            stripRelief.Clear();
            stripGrid = pose.Points;
            stripContact = null;
            if (sheet == null || sheet.Back || !pose.Valid || pose.CarrierId != sheet.Id ||
                Session == null || pose.Run != Session.Loop.Current.Run) return;
            stripContact = pose;
            var parts = Session.Loop.Current.Parts;
            for (int i=0;i<parts.Count;i++)
            {
                var part = parts[i];
                if (part.Kind is not (1 or 8 or 10) ||
                    !(part.Linked || part.Owner == Owner.Strip && part.CarrierId == sheet.Id)) continue;
                var site = active[part.Key.Id];
                var point = site.Position;
                if (part.Kind == 10 && !corners.TryGetValue(part.Key,out point)) continue;
                if (!UnderSheet(pose,point,out _,out float d)) continue;
                float weight = 1-PoreMotion.Ease(.00017f,.00060f,Mathf.Abs(d));
                if (weight <= 0) continue;
                // The last attached section and first released section hold
                // the same small pocket open. It goes away with the fold.
                float height = part.Kind == 1 ? Mathf.Min(.00020f,TipHeight(site,part))
                    : part.Kind == 8 ? .00020f : .00017f;
                stripRelief.Add((point,height*weight));
            }
        }

        static bool UnderSheet(in ToolPose pose,Vector3 point,out Vector2 uv,out float distance)
        {
            var delta = point-pose.Center;
            float u = Vector3.Dot(delta,pose.Tangent)+.006f;
            float v = Vector3.Dot(delta,Vector3.Cross(pose.Normal,pose.Tangent));
            uv = new Vector2(u,v);
            distance = pose.Factors[v<=0 ? 1 : 5]-u;
            return u>=0 && u<=StripSheet.Length && Mathf.Abs(v)<=StripSheet.Width*.5f &&
                Mathf.Abs(Vector3.Dot(delta,pose.Normal))<.003f;
        }

        internal float StripLift(Vector3 rest)
        {
            if (stripRelief.Count == 0) return 0;
            var axis = stripContact.Value.Tangent;
            float lift = 0;
            foreach (var sample in stripRelief)
            {
                var delta = (sample.point-rest)*1000;
                float x = Vector3.Dot(delta,axis);
                // Span the adjacent 2 mm rows. The finer longitudinal profile
                // dies out before the next 1 mm support station.
                float w = Mathf.Max(0,1-x*x/(.9f*.9f)-(delta.sqrMagnitude-x*x)/(1.6f*1.6f));
                lift = Mathf.Max(lift,sample.height*w*w);
            }
            return lift;
        }

        // At the fold the material normal looks into the skin. Lean the
        // emerging section into the open wedge, then stand it up on the back.
        // Neither the tilt nor the clearance depends on a previous render.
        internal Pose OnStrip(SkinSite site,PartState part,Vector3 point,Vector3 normal,Vector3 along,Vector2 uv)
        {
            const float clearance = .000004f;
            if (site.Kind == 10)
            {
                var rotation = Quaternion.LookRotation(-normal,Vector3.Cross(along,normal));
                var corner = SkinCatalog.FlakeCenter(site.Data.grips,1);
                var edge = (float)site.Data.thicknessM*.5f;
                return new Pose(point+normal*(clearance+edge)-rotation*corner,rotation);
            }
            float tilt = Mathf.Clamp01(.5f*(1-Vector3.Dot(normal,site.Normal)));
            var axis = normal*Mathf.Sqrt(1-tilt)-along*Mathf.Sqrt(tilt);
            var turn = Quaternion.FromToRotation(site.Normal,axis)*site.Rotation;
            var scale = StripScale(site,turn);
            float rise = .00024f*scale.x*tilt;
            if (site.Kind == 1)
            {
                // Use the same footprint during the last linked pose and after transfer.
                bodies[part.Key].Mesh.GetVertices(vertices);
                for (int i=0;i<vertices.Count;i++)
                    vertices[i] = turn*Vector3.Scale(scale,vertices[i])*1000;
                rise = loop.Strip.SeatHeight(uv,point,normal,vertices);
            }
            return new Pose(point+normal*(clearance+rise),turn);
        }

        static Vector3 StripScale(SkinSite site,Quaternion turn)
        {
            float upright = Vector3.Dot(turn*Vector3.forward,site.Normal);
            float width = Mathf.Lerp(site.Kind == 1 ? .15f : .34f,1,PoreMotion.Ease(.15f,.78f,upright));
            return new Vector3(width,width,1);
        }

        // Until K3 transfers this key the same mesh stays anchored at the
        // opening. No proposed Mount or duplicate on the underside is needed.
        void FitUnderStrip(Transform tr,SkinSite site,PartState part)
        {
            tr.localScale = Vector3.one;
            if (stripContact is not ToolPose pose || pose.Run != part.Key.Run ||
                loop.Strip?.Visible != true) return;
            var point = site.Position;
            if (part.Kind == 10 && !corners.TryGetValue(part.Key,out point)) return;
            if (part.Kind == 8 && !Intact(part.Key))
                point += site.Right*((part.Key.Part-.5f)*.00036f);
            if (!UnderSheet(pose,point,out var uv,out float d) || d>=.00060f) return;
            float fold = 1-PoreMotion.Ease(.00017f,.00060f,Mathf.Abs(d));
            float cover = 1-PoreMotion.Ease(0,.00060f,d);
            float weight = Mathf.Clamp01((float)part.Path);
            if (part.Kind == 8 && seamTravel.TryGetValue(site.Id,out float travel))
                weight = Mathf.Clamp01(travel/(float)site.Shape.Groups[part.Key.Part].DepthM);
            if (part.Kind == 10)
                weight = Mathf.InverseLerp((float)site.Shape.InitialFree,1,weight);
            float height = part.Kind == 1 ? TipHeight(site,part)
                : part.Kind == 8 ? .00050f+.001f*weight : .00017f;
            float bend = fold*PoreMotion.Ease(0,.58f,weight);
            var dim = Vector3.one;
            float room = Mathf.Lerp(.000016f,part.Kind==10 ? .00017f : .00018f,fold);
            dim.z = Mathf.Lerp(1,Mathf.Min(1,room/height),cover);
            if (bend > 0)
            {
                loop.Strip.Sample(uv,out var sample,out var n,out var tangent);
                var contact = OnStrip(site,part,sample,n,tangent,uv);
                var rotation = Quaternion.Slerp(site.Rotation,contact.rotation,bend);
                float release = fold*PoreMotion.Ease(.88f,1,weight);
                if (part.LimitPending && part.Kind != 1) release = 0;
                tr.SetLocalPositionAndRotation(Vector3.Lerp(site.Position,contact.position,release),rotation);
                if (part.Kind != 10)
                    dim = Vector3.Lerp(dim,StripScale(site,contact.rotation),bend);
            }
            tr.localScale = dim;
            if (part.Kind == 1 && tr.localPosition != site.Position)
                KeepRoot(bodies[part.Key],site,tr);
        }

        // Even a full path can still belong to the skin on an exact cancel.
        // Let the exposed end follow the fold, but keep the tapered root in
        // the opening until the snapshot actually assigns the mount.
        void KeepRoot(Body body,SkinSite site,Transform tr)
        {
            var mesh = body.Mesh;
            mesh.GetVertices(vertices);
            var offset = tr.InverseTransformPoint(loop.transform.TransformPoint(site.Position));
            float depth = (float)site.Shape.DepthMeters;
            for (int i=0;i<vertices.Count;i++)
            {
                var v = vertices[i];
                float free = PoreMotion.Ease(.1f,.72f,v.z/depth);
                vertices[i] = v+offset*(1-free);
            }
            mesh.SetVertices(vertices);
            mesh.RecalculateNormals();
            body.WrappedGrid = stripGrid;
        }

        // A rigid tangent at the lifted corner would send the far edge through
        // the skin during the turn. Re-fit from the material coordinates saved
        // by Build, never the positions written by the preceding render.
        internal void FitFlake(SkinSite site,in Mount seat,StripView sheet,in Pose pose)
        {
            var body = bodies[seat.Key];
            if (body.WrappedGrid == stripGrid) return;
            var mesh = body.Mesh;
            mesh.GetUVs(2,surfaceCoordinates);
            vertices.Clear();
            var corner = SkinCatalog.FlakeCenter(site.Data.grips,1);
            float height = corner.z+.5f*(float)site.Data.thicknessM+.000004f;
            var inverse = Quaternion.Inverse(pose.rotation);
            foreach (var material in surfaceCoordinates)
            {
                var uv = new Vector2(seat.LocalM.X+.001f*material.x-corner.x,seat.LocalM.Y+.001f*material.y);
                sheet.Sample(uv,out var point,out var normal,out var tangent);
                // A corner can be caught at the edge. Preserve an overhanging margin.
                point += tangent*(uv.x-Mathf.Clamp(uv.x,0,StripSheet.Length)) +
                    Vector3.Cross(tangent,normal)*(uv.y-Mathf.Clamp(uv.y,-.002f,.002f));
                float gap = height-.001f*material.z;
                float facing = -Vector3.Dot(normal,site.Normal);
                if (facing > 0)
                    gap = Mathf.Min(gap,Mathf.Max(.000004f,(Vector3.Dot(point-site.Position,site.Normal)-.00001f)/facing));
                vertices.Add(inverse*(point+normal*gap-pose.position));
            }
            mesh.SetVertices(vertices);
            mesh.RecalculateNormals();
            body.WrappedGrid = stripGrid;
        }
    }
}
