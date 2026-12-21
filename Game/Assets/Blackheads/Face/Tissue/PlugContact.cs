using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Blackheads.Face
{
    // Part of the drape job. Solve in mm, before reconstructing fabric normals.
    // In the plug frame X points towards the thin end, Z into the cloth.
    internal partial struct TissueDrape
    {
        internal const int PlugSize = 482;
        internal struct Plug
        {
            public float3 support, position;
            public quaternion basis, rotation;
            public TissueAnchor anchor, toe, side;
            public float blend, depth, heel, gap, raise, span, thickness, skinGap;
            public int active;
        }

        internal struct Triangle
        {
            public float3 a, u, v;
            public float2 minXY, maxXY;
        }

        public NativeArray<Plug> plugs;
        [ReadOnly] public NativeArray<float3> wax;
        public NativeArray<Triangle> patch;

        // Project the working triangles and all four plies into the current
        // cloth frame once. Bucket links are reused between jobs.
        internal const int Cells = 24;
        internal NativeArray<int2> cells;
        internal NativeArray<int> vertNext, triNext;
        internal NativeArray<float> feather;
        bool indexed;

        int2 Cell(float3 p)
        {
            float3 d = p-origin;
            float2 xy = free ? float2(dot(d,rotation.c0),dot(d,rotation.c2)) :
                float2(dot(d,right),dot(d,up));
            return clamp((int2)floor(xy*.5f)+Cells/2,0,Cells-1);
        }

        int Bucket(float3 p)
        {
            int2 cell = Cell(p);
            return cell.x+cell.y*Cells;
        }

        void Index()
        {
            for (int i = 0; i < cells.Length; ++i) cells[i] = -1;
            for (int i = output.Length-1; i >= 0; --i)
            {
                int k = Bucket(output[i].position);
                int2 head = cells[k];
                vertNext[i] = head.x;
                head.x = i;
                cells[k] = head;
                feather[i] = 1000;
            }
            for (int i = indices.Length-3; i >= 0; i -= 3)
            {
                int a = indices[i];
                if (samples[a].working == 0) continue;
                int k = Bucket(output[a].position);
                int2 head = cells[k];
                triNext[i/3] = head.y;
                head.y = i;
                cells[k] = head;
            }
        }

        float3 Point(TissueAnchor a)
        {
            int k = a.Triangle*3;
            return output[indices[k]].position*a.Weights.x + output[indices[k+1]].position*a.Weights.y
                + output[indices[k+2]].position*a.Weights.z;
        }

        // Restrict projection to the nearest working ply. Other layers and
        // folds must never contribute a support even when the pad is inverted.
        int Patch(float3 origin, quaternion frame)
        {
            int count = 0;
            quaternion inv = inverse(frame);
            int2 cell = Cell(origin);
            int2 lo = indexed ? max(0,cell-3) : int2(0);
            int2 hi = indexed ? min(Cells-1,cell+3) : int2(0);
            for (int y = lo.y; y <= hi.y; ++y)
            for (int x = lo.x; x <= hi.x; ++x)
            for (int i = indexed ? cells[x+y*Cells].y : 0; i >= 0 && i < indices.Length;
                i = indexed ? triNext[i/3] : i+3)
            {
                int ia = indices[i];
                float3 d = output[ia].position-origin;
                if (lengthsq(d) > 16 || samples[ia].working == 0) continue;
                int ib = indices[i+1], ic = indices[i+2];
                if (samples[ib].working*samples[ic].working == 0) continue;
                float3 a = mul(inv,d), b = mul(inv,output[ib].position-origin);
                float3 c = mul(inv,output[ic].position-origin);
                float3 u = b-a, v = c-a;
                float det = u.x*v.y-v.x*u.y;
                if (det >= -1e-7f) continue;
                patch[count++] = new Triangle
                {
                    minXY = min(a.xy,min(b.xy,c.xy)), maxXY = max(a.xy,max(b.xy,c.xy)),
                    a = a, u = float3(v.y,-v.x,u.z*det)/det, v = float3(-u.y,u.x,v.z*det)/det
                };
            }
            return count;
        }

        float Distance(float3 p, int count)
        {
            for (int i = 0; i < count; ++i)
            {
                Triangle t = patch[i];
                if (any(p.xy < t.minXY) || any(p.xy > t.maxXY)) continue;
                float2 d = p.xy-t.a.xy;
                float x = dot(t.u.xy,d), y = dot(t.v.xy,d);
                if (min(x,y) >= -1e-5f && x+y <= 1.00001f)
                    return t.a.z+x*t.u.z+y*t.v.z-p.z;
            }
            return 100;
        }

        // Adjust pitch about the transverse axis until the taper and the
        // cap both touch. The final normal offset bounds ALL 482 vertices.
        const float Clearance = .024f;

        void Seat(int begin, ref Plug plug)
        {
            float3 a = Point(plug.anchor);
            float3 x = normalizesafe(Point(plug.toe)-a);
            float3 z = normalizesafe(cross(x,Point(plug.side)-a));
            quaternion basis = new quaternion(new float3x3(x,cross(z,x),z));
            // A stacked body rests on wax. Its pitch follows the same three
            // barycentric anchors, with no possible fibre contact at depth.
            bool stacked = indexed && plug.depth > 0;
            int count = stacked ? 0 : Patch(a,basis);
            float slope = 0, gap = 0;
            var grip = float3(0,0,plug.thickness);
            quaternion pitch = Unity.Mathematics.quaternion.identity;
            for (int step = 0; !stacked && step < 4; step++)
            {
                pitch = Unity.Mathematics.quaternion.RotateY(-slope);
                float2 low = 100, at = 0;
                gap = 100;
                for (int i = begin; i < begin+PlugSize; i++)
                {
                    float3 p = mul(pitch,wax[i]-grip);
                    // The clearance for a neighbouring taper ends on the
                    // broad part. Keep the final 40% seated on the fabric.
                    float g = Distance(p,count)-plug.heel*saturate(1-wax[i].x/(.6f*plug.span));
                    gap = min(gap,g);
                    if (wax[i].x < .14f*plug.span)
                    {
                        if (g < low.x) { low.x = g; at.x = p.x; }
                    }
                    else if (wax[i].x > .85f*plug.span && g < low.y) { low.y = g; at.y = p.x; }
                }
                if (abs(low.y-low.x) < .003f || max(low.x,low.y) > 10) break;
                slope = clamp(slope+(low.y-low.x)/max(.6f,at.y-at.x),-.64f,.64f);
            }
            var rotation = mul(basis,pitch);
            var position = a+z*(clamp(gap,-3,1)-Clearance-plug.depth)-mul(rotation,grip);
            // During press, displace the entire pile just enough to make
            // room for the rigid object above the curved skin.
            float raise = 0;
            if (!free)
            {
                for (int i = begin; i < begin+PlugSize; i++)
                {
                    float3 d = position+mul(rotation,wax[i])-centre;
                    float h = Height(float2(dot(d,right),dot(d,up)));
                    raise = max(raise,h+.036f-dot(d,axis));
                }
            }
            plug.raise = raise;
            plug.position = position+axis*raise;
            plug.rotation = rotation;
        }

        // Let the fibres cup the convex spine instead of balancing the
        // entire piece at its middle. Apply the same warp to all four plies.
        void Cup(Plug plug)
        {
            float3 a = Point(plug.anchor);
            float3 axisX = normalizesafe(Point(plug.toe)-a);
            float3 axisZ = normalizesafe(cross(axisX,Point(plug.side)-a));
            float3 axisY = cross(axisZ,axisX);
            float3 mid = a+axisX*(.48f*plug.span);
            float height = plug.thickness*.24f*plug.blend;
            int2 cell = Cell(mid);
            int2 lo = indexed ? max(0,cell-3) : int2(0);
            int2 hi = indexed ? min(Cells-1,cell+3) : int2(0);
            for (int y = lo.y; y <= hi.y; ++y)
            for (int x = lo.x; x <= hi.x; ++x)
            for (int i = indexed ? cells[x+y*Cells].x : 0; i >= 0 && i < output.Length;
                i = indexed ? vertNext[i] : i+1)
            {
                var v = output[i];
                var d = v.position-mid;
                if (lengthsq(d) > 25) continue;
                float2 s = float2(dot(d,axisX)/(.57f*plug.span),dot(d,axisY)/1.3f);
                v.position += height*axisZ*exp(-dot(s,s)*2);
                output[i] = v;
            }
        }

        void FitPlugs()
        {
            bool occupied = false;
            for (int i = 0; i < plugs.Length; i++) occupied |= plugs[i].active != 0;
            if (!occupied) return;
            indexed = plugs.Length > 3;
            if (indexed) Index();
            float pad = 0;
            for (int i = 0; i < plugs.Length; i++)
                if (plugs[i].blend > 0 && (!indexed || plugs[i].depth == 0)) Cup(plugs[i]);
            for (int j = 0; j < plugs.Length; j++)
            {
                var plug = plugs[j];
                if (plug.active == 0) continue;
                int begin = j*PlugSize;
                float loose = 0;
                plug.gap = 100;
                plug.skinGap = 100;
                if (!free && plug.blend < 1 && lengthsq(centre-plug.support) < 225)
                {
                    var direction = new quaternion(new float3x3(right,-up,axis));
                    var local = mul(inverse(direction),plug.basis);
                    int count = Patch(plug.support,direction);
                    plug.skinGap = Distance(float3(0),count);
                    for (int i = begin; i < begin+PlugSize; i++)
                        plug.gap = min(plug.gap,Distance(mul(local,wax[i]),count));
                    // A previously collected piece may be the first object
                    // to touch the loose one. Reserve its thickness throughout
                    // the approach, including the frame *before* blend starts.
                    loose = max(0,Clearance+plug.depth-plug.gap);
                }
                if (plug.blend > 0)
                {
                    Seat(begin,ref plug);
                }
                pad = max(pad,lerp(loose,plug.raise,plug.blend));
                plugs[j] = plug;
            }
            // A common height over the attached pieces prevents a neighbouring
            // mound from changing a solved anchor. Feather to the free edge.
            for (int j = 0; j < plugs.Length; j++)
            {
                var p = plugs[j];
                if (p.active == 0 || p.blend <= 0) continue;
                p.position = lerp(p.support,p.position,p.blend)+axis*(p.blend*max(0,pad-p.raise));
                p.rotation = slerp(p.basis,p.rotation,p.blend);
                plugs[j] = p;
            }
            if (indexed)
            {
                Stamp(pad);
                return;
            }
            if (pad <= 0) return;
            for (int i = 0; i < output.Length; i++)
            {
                var v = output[i];
                float r2 = 1000;
                for (int j = 0; j < plugs.Length; j++)
                {
                    var p = plugs[j];
                    if (p.active == 0 || (p.gap > Clearance && p.blend == 0)) continue;
                    float3 d = v.position-(p.blend > 0 ? p.position : p.support);
                    r2 = min(r2,lengthsq(float2(dot(d,right),dot(d,up))));
                }
                v.position += axis*(pad*(1-smoothstep(3.6f,6.8f,sqrt(r2))));
                output[i] = v;
            }
        }

        // Minimum distance and projected contact shadow only within the
        // footprint. No loop over all IDs at each fabric vertex or pixel.
        void Stamp(float pad)
        {
            for (int j = 0; j < plugs.Length; j++)
            {
                var p = plugs[j];
                if (p.active == 0 || (p.gap > Clearance && p.blend == 0)) continue;
                bool shadow = p.blend > 0 && p.depth == 0;
                if (!shadow && (pad <= 0 || p.depth > 0)) continue;
                var a = p.blend > 0 ? Point(p.anchor) : p.support;
                var segment = shadow ? Point(p.toe)-a : float3(0);
                float inv = 1/max(.001f,lengthsq(segment));
                int2 cell = Cell(a);
                int2 lo = max(0,cell-4), hi = min(Cells-1,cell+4);
                for (int y = lo.y; y <= hi.y; ++y)
                for (int x = lo.x; x <= hi.x; ++x)
                for (int i = cells[x+y*Cells].x; i >= 0; i = vertNext[i])
                {
                    var v = output[i];
                    float3 d = v.position-a;
                    if (pad > 0)
                        feather[i] = min(feather[i],lengthsq(float2(dot(d,right),dot(d,up))));
                    if (!shadow || samples[i].working == 0 || lengthsq(d) > 16) continue;
                    float t = saturate(dot(segment,d)*inv);
                    float u = lengthsq(d-t*segment)/max(.01f,p.thickness*p.thickness*.38f);
                    v.shadow = max(v.shadow,p.blend*(.56f*exp(-1.2f*u)+.25f*exp(-.32f*u)));
                    output[i] = v;
                }
            }
            if (pad <= 0) return;
            for (int i = 0; i < output.Length; i++)
            {
                var v = output[i];
                v.position += axis*(pad*(1-smoothstep(3.6f,6.8f,sqrt(feather[i]))));
                output[i] = v;
            }
        }
    }
}
