using System;
using UnityEngine;
using Target = Blackheads.Gestures.NoseLayout.Target;

namespace Blackheads.Gestures
{
    // Geometry belongs to the rest mesh. Never measure the animated ridge.
    public sealed partial class FingerPairInput
    {
        public const int ContourSize = 24;
        public const float LongRadius = .002f, CrossRadius = .0015f;
        const float Gap = .00035f;
        readonly MeshCollider rest;
        readonly Camera camera;
        readonly GestureInput input;
        readonly Transform head;

        internal FingerPairInput(GestureInput input,MeshCollider rest,Camera camera) =>
            (this.input,this.rest,this.camera,head) = (input,rest,camera,rest.transform);

        sealed class Seat
        {
            internal Target A,B,Middle;
            internal Vector3 Axis,Across;
            internal double Distance;
            internal Vector3[][] Patches;
            internal Vector2[] Pixels;
            internal Vector3[] Points = new Vector3[3+2*ContourSize];
        }

        internal bool Matches(in ViewSample view,NoseLayout layout) => camera && head && rest && rest.enabled &&
            rest.gameObject.activeInHierarchy && !rest.convex &&
            rest.sharedMesh==layout.RestMesh && camera.worldToCameraMatrix.Equals(view.View) &&
            camera.projectionMatrix.Equals(view.Projection) && head.localToWorldMatrix.Equals(view.HeadToWorld) &&
            camera.pixelRect.Equals(view.Rect) && Screen.safeArea.Equals(view.SafeArea) && Screen.dpi.Equals(view.Dpi);

        // In a tilted orthographic view, unprojecting through a distant far
        // plane loses precision relative to a millimetre-sized pad. Construct
        // the near-plane origin in camera space before rotating to world space.
        Ray Pointer(Vector2 px)
        {
            if (!camera.orthographic) return camera.ScreenPointToRay(px);
            var rect = camera.pixelRect;
            var ndc = 2*Rect.PointToNormalized(rect,px)-Vector2.one;
            var origin = camera.projectionMatrix.inverse.MultiplyPoint(ndc);
            origin.z = -camera.nearClipPlane;
            var world = camera.cameraToWorldMatrix;
            return new Ray(world.MultiplyPoint3x4(origin),world.MultiplyVector(Vector3.back));
        }

        float Scale(Vector2 center)
        {
            if (!camera || !head || !rest) return 0;
            float z = rest.Raycast(Pointer(center),out var hit,camera.farClipPlane)
                ? camera.WorldToScreenPoint(hit.point).z : camera.WorldToScreenPoint(rest.bounds.center).z;
            Vector3 a = camera.ScreenToWorldPoint(new Vector3(center.x,center.y,z));
            Vector3 b = camera.ScreenToWorldPoint(new Vector3(center.x+100,center.y,z));
            return head.InverseTransformVector(b-a).magnitude/100;
        }

        internal float Gain(Vector2 a,Vector2 b)
        {
            float length = Vector2.Distance(a,b)*Scale((a+b)*.5f);
            return length>.008f ? .008f/length : 1;
        }

        internal int Steps(Vector2[] a,Vector2[] b)
        {
            float move = Mathf.Max(Vector2.Distance(a[0],b[0]),Vector2.Distance(a[1],b[1]));
            float units = Mathf.Round(move*Scale((a[0]+a[1])*.5f)*1e7f);
            return Mathf.Clamp(Mathf.CeilToInt(units/1250),1,256);
        }

        // A screen-space chord can shorten even a rigid turn on a tilted
        // cheek. Interpolate the measured span in head space before projecting.
        internal bool Turn(Vector2[] a,Vector2[] b,out Vector3[] ends)
        {
            ends = null;
            if (!camera || !rest || !head || Vector2.Angle(a[1]-a[0],b[1]-b[0])<.01f) return false;
            ends = new Vector3[5];
            for (int i=0;i<4;i++)
            {
                var ray = Pointer(i<2 ? a[i] : b[i-2]);
                if (!rest.Raycast(ray,out var hit,camera.farClipPlane)) return false;
                ends[i] = head.InverseTransformPoint(hit.point);
                if (i==0) ends[4] = head.InverseTransformDirection(hit.normal);
            }
            return true;
        }

        internal void Rotate(Vector3[] ends,float t,Vector2[] points)
        {
            var before = ends[1]-ends[0];
            var after = ends[3]-ends[2];
            var axis = Vector3.Cross(before.normalized,after.normalized);
            // Antipodal spans have no unique arc. Stay on the first tangent plane.
            if (axis.sqrMagnitude<1e-8f) axis = ends[4];
            var rotation = Quaternion.AngleAxis(t*Vector3.Angle(before,after),axis.normalized);
            var d = rotation*before.normalized*(.5f*Mathf.Lerp(before.magnitude,after.magnitude,t));
            var center = Vector3.Lerp(ends[0]+ends[1],ends[2]+ends[3],t)*.5f;
            if (ends[0].Equals(ends[2])) center = ends[0]+d;
            else if (ends[1].Equals(ends[3])) center = ends[1]-d;
            points[0] = camera.WorldToScreenPoint(head.TransformPoint(center-d));
            points[1] = camera.WorldToScreenPoint(head.TransformPoint(center+d));
        }

        bool Ray(in ToolSpan span,int i,out Target point)
        {
            point = default;
            var px = span.WorkingPx[i];
            if (!span.View.Rect.Contains(px) || !span.View.SafeArea.Contains(px) || input.BlockingUi(px) ||
                !rest.Raycast(Pointer(px),out var hit,camera.farClipPlane)) return false;
            point = LoopSupport.Resolve(span.Character.Layout.Support.Geometry,hit);
            return true;
        }

        bool Clear(in ViewSample view,Vector3[] contour)
        {
            var min = new Vector2(float.PositiveInfinity,float.PositiveInfinity);
            var max = -min;
            foreach (var vertex in contour)
            {
                Vector2 pixel = camera.WorldToScreenPoint(head.TransformPoint(vertex));
                min = Vector2.Min(min,pixel);
                max = Vector2.Max(max,pixel);
            }
            return view.Rect.Contains(min) && view.Rect.Contains(max) &&
                view.SafeArea.Contains(min) && view.SafeArea.Contains(max) && !input.CoversButton(min,max);
        }

        bool Patch(in ToolSpan span,Seat seat,int index,in Target origin,Vector3[] contour)
        {
            if (!Clear(span.View,contour)) return false;
            seat.Patches[index] = contour;
            // Swept convex hulls include the interior between samples even at
            // grazing angles where a tiny screen motion covers a large patch.
            var prior = previous==null ? null : new[]{previous.Patches[index]};
            var area = new Footprint(new Anchor(origin.Triangle,origin.Weights),new[]{contour},Gap,prior);
            var result = span.Support.Check(area,camera);
            if (prior!=null && result.Reason=="gap")
            {
                // Two almost coincident edges on different tangents can give
                // K6 an ill-conditioned height plane. Check the actual end
                // patch and the entire swept area on one tangent, at the same tolerance.
                if (!span.Support.Check(new Footprint(area.Origin,area.ContoursM,Gap),camera).Valid) return false;
                var plane = new Plane(origin.Normal,origin.Position);
                var from = System.Array.ConvertAll(prior[0],plane.ClosestPointOnPlane);
                var to = System.Array.ConvertAll(contour,plane.ClosestPointOnPlane);
                result = span.Support.Check(new Footprint(area.Origin,new[]{to},Gap,new[]{from}),camera);
            }
            if (!result.Valid) return false;
            foreach (var sample in result.Supports)
                if (Vector3.Dot(origin.Normal,sample.Normal)<.7f) return false;
            return true;
        }

        bool Pad(in ToolSpan span,Seat seat,in Target origin,int offset)
        {
            var axis = Vector3.ProjectOnPlane(seat.Axis,origin.Normal).normalized;
            var across = Vector3.Cross(origin.Normal,axis);
            var contour = new Vector3[ContourSize];
            // Circumscribe the ellipse for K6 so an edge between vertices cannot go unchecked.
            float scale = 1/Mathf.Cos(Mathf.PI/ContourSize);
            for (int i=0;i<ContourSize;i++)
            {
                float angle = 2*Mathf.PI*i/ContourSize;
                var d = axis*(LongRadius*Mathf.Cos(angle))+across*(CrossRadius*Mathf.Sin(angle));
                contour[i] = origin.Position+d*scale;
                if (!LoopSupport.Project(rest,span.Character.Layout.Support.Geometry,origin.Position+d,
                    origin.Normal,out var hit) || Vector3.Dot(origin.Normal,hit.Normal)<.7f) return false;
                seat.Points[offset+i] = hit.Position;
            }
            return Patch(span,seat,offset==3 ? 0 : 1,origin,contour);
        }

        // Join short connected patches, checking the whole visible band even
        // when there is no target. A single chord could cross a hidden fold.
        bool Fit(in ToolSpan span,Seat seat)
        {
            if (!Ray(span,left,out seat.A) || !Ray(span,1-left,out seat.B)) return false;
            var a = seat.A;
            var b = seat.B;
            var chord = b.Position-a.Position;
            if (chord.magnitude<.004f || Vector3.Dot(a.Normal,b.Normal)<.7f) return false;
            var normal = (a.Normal+b.Normal).normalized;
            var mesh = span.Character.Layout.Support.Geometry;
            int n = previous?.Patches.Length-2 ?? Mathf.Clamp(Mathf.CeilToInt(chord.magnitude/.001f),8,64);
            seat.Patches = new Vector3[n+2][];
            seat.Pixels = span.WorkingPx;
            var path = new Target[n+1];
            var lengths = new double[n+1];
            path[0] = a;
            path[n] = b;
            for (int i=1;i<=n;i++)
            {
                if (i<n && !LoopSupport.Project(rest,mesh,a.Position+chord*((float)i/n),normal,out path[i]))
                    return false;
                if (Vector3.Dot(normal,path[i].Normal)<.7f ||
                    !span.Support.TryDistance(path[i-1],path[i],camera,out float distance) ||
                    distance>1.5f*chord.magnitude/n) return false;
                lengths[i] = lengths[i-1]+distance;
            }
            double half = lengths[n]*.5;
            int mid = 1;
            while (mid<n && lengths[mid]<half) mid++;
            var center = Vector3.Lerp(path[mid-1].Position,path[mid].Position,
                (float)((half-lengths[mid-1])/(lengths[mid]-lengths[mid-1])));
            if (!LoopSupport.Project(rest,mesh,center,normal,out seat.Middle)) return false;
            seat.Axis = Vector3.ProjectOnPlane(chord,seat.Middle.Normal).normalized;
            if (seat.Axis.sqrMagnitude<.99f) return false;
            seat.Across = Vector3.Cross(seat.Middle.Normal,seat.Axis);
            seat.Distance = Math.Round(lengths[n],7);
            seat.Points[0] = a.Position;
            seat.Points[1] = b.Position;
            seat.Points[2] = seat.Middle.Position;
            if (!Pad(span,seat,a,3) || !Pad(span,seat,b,3+ContourSize)) return false;
            Vector3 last = Vector3.Cross(a.Normal,seat.Axis).normalized*CrossRadius;
            for (int i=1;i<=n;i++)
            {
                var prev = path[i-1];
                var next = path[i];
                var width = Vector3.Cross(next.Normal,seat.Axis).normalized*CrossRadius;
                if (!Patch(span,seat,i+1,prev,new[]{prev.Position-last,prev.Position+last,
                    next.Position+width,next.Position-width})) return false;
                last = width;
            }
            return true;
        }
    }
}
