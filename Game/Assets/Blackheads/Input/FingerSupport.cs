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
            internal Vector3[] Points = new Vector3[3+2*ContourSize];
        }

        bool Matches(in ToolSpan span) => camera && head && rest && rest.enabled &&
            rest.sharedMesh==span.Character.Layout.RestMesh &&
            camera.worldToCameraMatrix.Equals(span.View.View) && camera.projectionMatrix.Equals(span.View.Projection) &&
            head.localToWorldMatrix.Equals(span.View.HeadToWorld) && camera.pixelRect.Equals(span.View.Rect) &&
            Screen.safeArea.Equals(span.View.SafeArea) && Screen.dpi.Equals(span.View.Dpi);

        float Scale(Vector2 center)
        {
            if (!camera || !head || !rest) return 0;
            float z = rest.Raycast(camera.ScreenPointToRay(center),out var hit,camera.farClipPlane)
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

        bool Ray(in ToolSpan span,int i,out Target point)
        {
            point = default;
            var px = span.WorkingPx[i];
            if (!span.View.Rect.Contains(px) || !span.View.SafeArea.Contains(px) || input.BlockingUi(px) ||
                !rest.Raycast(camera.ScreenPointToRay(px),out var hit,camera.farClipPlane)) return false;
            point = LoopSupport.Resolve(span.Character.Layout.Support.Geometry,hit);
            return true;
        }

        bool Patch(in ToolSpan span,in Target origin,Vector3[] contour)
        {
            var min = new Vector2(float.PositiveInfinity,float.PositiveInfinity);
            var max = -min;
            foreach (var vertex in contour)
            {
                Vector2 pixel = camera.WorldToScreenPoint(head.TransformPoint(vertex));
                min = Vector2.Min(min,pixel);
                max = Vector2.Max(max,pixel);
            }
            if (!span.View.Rect.Contains(min) || !span.View.Rect.Contains(max) ||
                !span.View.SafeArea.Contains(min) || !span.View.SafeArea.Contains(max) ||
                input.CoversButton(min,max)) return false;
            var area = new Footprint(new Anchor(origin.Triangle,origin.Weights),new[]{contour},Gap);
            var result = span.Support.Check(area,camera);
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
            return Patch(span,origin,contour);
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
            int n = Mathf.CeilToInt(chord.magnitude/.001f);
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
                if (!Patch(span,prev,new[]{prev.Position-last,prev.Position+last,
                    next.Position+width,next.Position-width})) return false;
                last = width;
            }
            return true;
        }
    }
}
