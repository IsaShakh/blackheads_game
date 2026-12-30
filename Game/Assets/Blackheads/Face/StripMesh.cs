using System.Collections.Generic;
using Blackheads.Gestures;
using UnityEngine;

namespace Blackheads.Face
{
    // One connected piece. Each T7 triangle is subdivided on its original B-C diagonal.
    // Material coordinates (u,v) and section calculations are in mm. Positions stay in m.
    internal sealed class StripMesh
    {
        const int Div = 8, Tongue = 2*Div;
        const int Width = StripSheet.Columns*Div+Tongue+1, Height = StripSheet.Rows*Div+1;
        internal const int Layer = Width*Height;
        const int Rim = 2*(Width+Height-2), Count = 2*(Layer+Rim);
        const float Half = .049f; // half thickness

        internal readonly Vector3[] Positions = new Vector3[Count], Normals = new Vector3[Count];
        internal readonly int[] Indices = new int[12*(Width-1)*(Height-1)+6*Rim];
        internal readonly List<Vector3> UV = new(Count);
        internal Vector3 Tab => Positions[Div*Width+Tongue/2] - Half*.001f*Normals[Div*Width+Tongue/2];
        internal Vector3 Node(int row,int column) => Positions[row*Div*Width+Tongue+column*Div];

        // The extra samples resolve curvature between the 39 fixed supports. Project once
        // per placement, never while the sheet dries, bends or is inspected.
        const int Step = 4, U = 12*Step+1, V = 2*Step+1;
        readonly float[] height = new float[U*V];
        StripSheet sampled;
        readonly float[] beyond = new float[13];
        float releaseHeight;
        internal int SupportRays { get; private set; }
        internal void Clear() => sampled = null;

        internal StripMesh()
        {
            for (int layer=0;layer<2;layer++)
            for (int row=0;row<Height;row++)
            for (int col=0;col<Width;col++)
            {
                float u = (col-Tongue)/(float)Div, v = (row-Div)*(2f/Div);
                float corner = Mathf.Clamp01(Mathf.Abs(v)-1);
                // Cut one rounded tab in the backing. The two sides share its UV.
                u += .32f*corner*corner*Mathf.Clamp01(-u-1);
                UV.Add(new Vector3(u,v,layer));
            }

            int k = 0;
            void Tri(int a,int b,int c)
            {
                Indices[k++] = a;
                Indices[k++] = b;
                Indices[k++] = c;
            }
            for (int row=0;row<Height-1;row++)
            for (int col=0;col<Width-1;col++)
            {
                int a = row*Width+col, b = a+1, c = a+Width, d = c+1;
                Tri(a,c,b);
                Tri(d,b,c);
                Tri(a+Layer,b+Layer,c+Layer);
                Tri(d+Layer,c+Layer,b+Layer);
            }
            for (int i=0;i<Rim;i++)
            {
                var uv = UV[Edge(i)];
                UV.Add(new Vector3(uv.x,uv.y,2));
                UV.Add(new Vector3(uv.x,uv.y,2));
                int a = 2*(Layer+i), b = 2*(Layer+(i+1)%Rim);
                Tri(a,b,a+1);
                Tri(b+1,a+1,b);
            }
        }

        static int Edge(int k)
        {
            const int w = Width-1, h = Height-1;
            if (k<w) return k;
            if (k<w+h) return w+(k-w)*Width;
            if (k<2*w+h) return Layer-1-(k-w-h);
            return (Rim-k)*Width;
        }

        void Sample(LoopView loop,in ToolPose pose,StripSheet sheet)
        {
            if (sheet != null && sampled == sheet) return;
            sampled = sheet;
            var surface = loop.Rest;
            var t = surface.transform;
            var axis = pose.Normal;
            var direction = t.TransformVector(-axis);
            for (int y=0;y<V;y++)
            for (int x=0;x<U;x++)
            {
                int i = Mathf.Min(x/Step,11), j = Mathf.Min(y/Step,1);
                int a = j*13+i;
                var grid = pose.Points;
                float u = (float)x/Step-i, v = (float)y/Step-j;
                var p = Vector3.Lerp(Vector3.Lerp(grid[a],grid[a+1],u),
                    Vector3.Lerp(grid[a+13],grid[a+14],u),v);
                if (sheet != null && (y%Step != 0 || x%Step != 0))
                {
                    var ray = new Ray(t.TransformPoint(p+axis*.0005f),direction);
                    SupportRays++;
                    if (surface.Raycast(ray,out var hit,.001f*direction.magnitude))
                        p = t.InverseTransformPoint(hit.point);
                }
                height[y*U+x] = Vector3.Dot(p-pose.Center,axis)*1000;
            }
            if (sheet == null) return;

            // The moving tab can reach another relief beyond the footprint
            // (e.g. towards the lip). Only the free end needs this clearance.
            // These samples do not participate in placement or adhesion.
            var across = Vector3.Cross(axis,pose.Tangent);
            releaseHeight = 1.65f;
            for (int i=1;i<beyond.Length;i++)
            {
                beyond[i] = -8;
                for (int j=-2;j<=2;j++)
                {
                    var p = pose.Center+.001f*((6+i)*pose.Tangent+j*across);
                    var ray = new Ray(t.TransformPoint(p+axis*.008f),direction);
                    SupportRays++;
                    if (!surface.Raycast(ray,out var hit,.016f*direction.magnitude)) continue;
                    float h = Vector3.Dot(t.InverseTransformPoint(hit.point)-p,axis)*1000;
                    beyond[i] = Mathf.Max(beyond[i],h+.18f);
                    releaseHeight = Mathf.Max(releaseHeight,beyond[i]);
                }
            }
        }

        float Rest(float u,float v)
        {
            float x = Mathf.Clamp(u*Step,0,U-1);
            float y = Mathf.Clamp((v+2)*(.5f*Step),0,V-1);
            int i = Mathf.Min((int)x,U-2), j = Mathf.Min((int)y,V-2), a = j*U+i;
            return Mathf.Lerp(Mathf.Lerp(height[a],height[a+1],x-i),
                Mathf.Lerp(height[a+U],height[a+U+1],x-i),y-j);
        }

        // A circular turn is tangent to the face at F. On the flat, reversing a
        // 2 mm arc puts the tab centre at 2F-1, matching Points[39] without scaling.
        // On short pulls solve for the angle before the tab has rounded the bend.
        readonly struct Bend
        {
            readonly float start, end, radius, heel, lift, cosTail, sinTail;

            internal Bend(float front,float grade,float curl,float skew,float tail)
            {
                start = Mathf.Atan(grade);
                end = Mathf.PI+start-tail;
                heel = Mathf.Sin(start);
                lift = Mathf.Cos(start);
                cosTail = Mathf.Cos(tail);
                sinTail = Mathf.Sin(tail);
                float tab = front+1;
                float arc = Mathf.Max(1.25f,2+skew-tab*(1-cosTail));
                radius = arc/(end*cosTail+Mathf.Sin(tail)+heel);
                if (radius*end <= tab) return;
                float lo = Mathf.Max(.12f,curl+2*start), hi = end;
                for (int n=0;n<10;n++)
                {
                    float q = .5f*(lo+hi);
                    if (tab*(Mathf.Sin(q-start)+heel) > q*(1-front+skew)) lo = q;
                    else hi = q;
                }
                radius = tab/hi;
            }

            internal Vector2 Point(float distance)
            {
                float angle = Mathf.Min(end,distance/radius)-start;
                float free = Mathf.Max(0,distance-end*radius);
                return new Vector2(-radius*(Mathf.Sin(angle)+heel)+free*cosTail,
                    radius*(lift-Mathf.Cos(angle))+free*sinTail);
            }
        }

        internal void Update(LoopView loop,in ToolPose pose,StripSheet sheet)
        {
            Sample(loop,pose,sheet);
            var axis = pose.Normal;
            var across = Vector3.Cross(axis,pose.Tangent);
            var start = pose.Center-.006f*pose.Tangent;
            var parts = loop.Parts;
            parts?.PrepareStrip(pose,sheet);
            var f = pose.Factors;
            float mean = (f[1]+f[5])*500;
            bool back = sheet?.Back == true;
            for (int row=0;row<Height;row++)
            {
                float t = row/(float)(Height-1), v = 4*t-2;
                float front = 1000*Mathf.Lerp(f[1],f[5],t);
                float slack = Mathf.Clamp01(1000*Mathf.Lerp(f[2],f[6],t));
                float tension = sheet?.Held == true ? Mathf.Lerp(f[3],f[7],t) : 0;
                float adhesion = Mathf.Lerp(f[4],f[8],t);
                float h = Rest(front,v);
                float a = Mathf.Max(0,front-.5f), b = Mathf.Min(12,front+.5f);
                float slope = (Rest(b,v)-Rest(a,v))/(b-a);
                float skew = .8f*(front-mean)*Mathf.SmoothStep(0,1,Mathf.Min(f[1],f[5])*800);
                float tail = .050f*tension-.023f*slack+Mathf.Clamp(-h/Mathf.Max(front,4),-.04f,.14f);
                if (!back && front>5)
                {
                    // Angle the free straight segment up before it encounters
                    // a neighbouring surface, keeping its length under load.
                    float grade = 0;
                    for (int j=1;j<beyond.Length;j++)
                    {
                        float reach = Mathf.SmoothStep(0,1,(2*front-9-j)*.5f);
                        grade = Mathf.Max(grade,reach*(beyond[j]-h-.60f)/(12+j-front));
                    }
                    if (grade>0) tail = Mathf.Max(tail,Mathf.Min(.65f,Mathf.Atan(grade)));
                }
                var bend = new Bend(front,slope,.18f+.41f*f[0]+.23f*tension,skew,tail);
                for (int col=0;col<Width;col++)
                {
                    int i = row*Width+col;
                    float u = UV[i].x;
                    float x = u, z;
                    float d = front-u;
                    if (back)
                    {
                        x = 22-u;
                        z = releaseHeight+.0035f*(u-6)*(u-6);
                    }
                    else
                    {
                        if (d>0)
                        {
                            var q = bend.Point(d);
                            x += d+q.x;
                            z = Mathf.Max(h+q.y,Rest(x,v));
                            if (x>12 && sheet != null)
                            {
                                int j = Mathf.Min(11,(int)(x-12));
                                float previous = j>0 ? beyond[j] : Rest(12,v);
                                z = Mathf.Max(z,Mathf.Lerp(previous,beyond[j+1],x-12-j));
                            }
                        }
                        else z = Rest(u,v);
                        z += Half+(sheet == null ? .35f : .018f);
                        if (sheet != null && Mathf.Abs(d)<1.5f)
                        {
                            float w = Mathf.Clamp01(1-4*d*d);
                            z += .025f*w*w*tension*adhesion;
                            if (parts != null)
                            {
                                var p = start+.001f*(u*pose.Tangent+v*across+Rest(u,v)*axis);
                                z += 1000*parts.StripLift(p);
                            }
                        }
                    }
                    Positions[i] = start+.001f*(x*pose.Tangent+v*across+z*axis);
                }
            }
            Thicken();
        }

        // T7 fixes the two in-plane coordinates. Its chord can sit inside the
        // rounded fold, so resolve the normal offset against the actual reverse.
        // Test a local patch only, to avoid picking up the opposite leg of a fold.
        internal float SeatHeight(Vector2 uv,Vector3 origin,Vector3 axis,List<Vector3> offsets)
        {
            float u = uv.x*1000, v = uv.y*1000;
            const float reach = 1.2f;
            int left = Mathf.Max(0,Tongue+Mathf.FloorToInt((u-reach)*Div));
            int right = Mathf.Min(Width-1,Tongue+Mathf.CeilToInt((u+reach)*Div));
            int bottom = Mathf.Max(0,Mathf.FloorToInt((v+2-reach)*Div*.5f));
            int top = Mathf.Min(Height-1,Mathf.CeilToInt((v+2+reach)*Div*.5f));
            float height = float.NegativeInfinity;
            for (int row=bottom;row<top;row++)
            for (int col=left;col<right;col++)
            {
                int i = row*Width+col;
                Check(i,i+Width,i+1);
                Check(i+Width+1,i+1,i+Width);
            }
            if (float.IsNegativeInfinity(height))
                foreach (var p in offsets) height = Mathf.Max(height,-Vector3.Dot(p,axis));
            return height*.001f;

            // Intersect parallel lines through the plug vertices with each face.
            // Use mm throughout to keep sub-millimetre cross products well scaled.
            void Check(int i,int j,int k)
            {
                var a = (Positions[i]-origin)*1000;
                var b = (Positions[j]-Positions[i])*1000;
                var c = (Positions[k]-Positions[i])*1000;
                var n = Vector3.Cross(b,c);
                float det = Vector3.Dot(n,axis);
                if (det<=.15f*n.magnitude) return;
                var x = Vector3.Cross(c,axis)/det;
                var y = Vector3.Cross(axis,b)/det;
                var depth = n/det;
                for (int h=0;h<offsets.Count;h++)
                {
                    var r = offsets[h]-a;
                    float s = Vector3.Dot(r,x);
                    if (s<-.0001f || s>1.0001f) continue;
                    float t = Vector3.Dot(r,y);
                    if (t>=-.0001f && s+t<=1.0001f)
                        height = Mathf.Max(height,-Vector3.Dot(r,depth));
                }
            }
        }

        void Thicken()
        {
            for (int i=0;i<Layer;i++)
            {
                int col = i%Width;
                var du = Positions[col<Width-1 ? i+1 : i]-Positions[col>0 ? i-1 : i];
                var dv = Positions[i<Layer-Width ? i+Width : i]-Positions[i>=Width ? i-Width : i];
                // Vector3.normalized drops cross products of sub-millimetre edges to zero.
                var n = Vector3.Cross(du*1000,dv*1000).normalized;
                Normals[i] = -n;
                Normals[i+Layer] = n;
            }
            for (int i=0;i<Layer;i++)
            {
                var offset = Half*.001f*Normals[i+Layer];
                Positions[i+Layer] = Positions[i]+offset;
                // Bevel just the exposed face at the far corners. All 39
                // underside supports, including the last two corners, stay put.
                if (i%Width == Width-1)
                {
                    float corner = Mathf.Clamp01((Mathf.Abs(UV[i].y)-1.5f)*2);
                    var retreat = (Positions[i-1]+Positions[i-1+Layer])*.5f-Positions[i];
                    Positions[i+Layer] += .000045f*corner*corner*retreat.normalized;
                }
                Positions[i] -= offset;
            }
            for (int i=0;i<Rim;i++)
            {
                int k = 2*(Layer+i), e = Edge(i);
                Positions[k] = Positions[e];
                Positions[k+1] = Positions[e+Layer];
                var tangent = Positions[Edge((i+1)%Rim)]-Positions[Edge((i+Rim-1)%Rim)];
                Normals[k] = Normals[k+1] = Vector3.Cross(tangent,Normals[e+Layer]).normalized;
            }
        }
    }
}
