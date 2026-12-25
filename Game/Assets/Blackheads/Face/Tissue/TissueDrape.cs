using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Blackheads.Face
{
    // One projection of the imported collider per change of contact frame, shared
    // by all four plies. Coordinates in the working plane and heights are in mm.
    [BurstCompile(CompileSynchronously = true)]
    internal partial struct TissueDrape : IJob
    {
        internal const int Side = 129;
        const float Step = .3125f;
        const int Origin = Side / 2;

        internal struct Sample
        {
            public float3 rest, press;
            public float2 drag;
            public float peel, working;
        }

        internal struct Vertex
        {
            public float3 position, normal;
            public float shadow;
        }

        [ReadOnly] public NativeArray<float3> skin;
        [ReadOnly] public NativeArray<int> faces, indices;
        [ReadOnly] public NativeArray<Sample> samples;
        [ReadOnly] public NativeArray<short> modes;
        [ReadOnly] public NativeArray<float> weights;
        public NativeArray<Vertex> output;
        public NativeArray<float3> projected;
        public NativeArray<float> heights, smooth;
        public float3 right, up, axis, centre;
        public float pressure, lift, peel, frame;
        public float2 velocity;
        public float3x3 rotation;
        public float3 origin, approach;
        public bool refresh, free;

        public void Execute()
        {
            if (refresh) Project();
            for (int i = 0; i < samples.Length; i++)
            {
                float3 p = free ? Airborne(i) : Contact(samples[i])+approach;
                output[i] = new Vertex { position = p };
            }

            FitPlugs();

            // Weight by face direction so a 0.11 mm cut rim stays rounded
            // beside a much larger panel. Normalize before converting to metres.
            for (int i = 0; i < indices.Length; i += 3)
            {
                int a = indices[i], b = indices[i+1], c = indices[i+2];
                Vertex x = output[a], y = output[b], z = output[c];
                float3 n = normalizesafe(cross(y.position-x.position, z.position-x.position));
                x.normal += n;
                y.normal += n;
                z.normal += n;
                output[a] = x;
                output[b] = y;
                output[c] = z;
            }
            for (int i = 0; i < output.Length; i++)
            {
                Vertex v = output[i];
                v.position *= .001f;
                v.normal = normalizesafe(v.normal);
                output[i] = v;
            }
        }

        float3 Airborne(int i)
        {
            float3 p = samples[i].rest;
            float2 bend = 0;
            int k = (int)frame;
            for (int j = 0; j < modes.Length / (2*samples.Length); j++)
            {
                int offset = 2*(j*samples.Length+i);
                float w = lerp(weights[j*73+k], weights[j*73+min(72,k+1)], frame-k);
                bend += w * new float2(modes[offset], modes[offset+1]);
            }
            p.xy += bend;
            float3 point = origin + mul(rotation,p);
            if (frame < 22)
            {
                float3 d = point-centre;
                float2 xy = float2(dot(d,right),dot(d,up));
                float h = Height(xy);
                float rise = dot(d,axis)-p.y;
                float width = .04f+.5f*smoothstep(3,8,length(xy));
                float extra = max(0,width-abs(rise-h));
                float margin = .036f+.15f*smoothstep(3,8,length(xy));
                point += axis*(max(0,h-rise)+extra*extra/(4*width)+margin)*(1-smoothstep(0,22,frame));
            }
            return point;
        }

        float3 Contact(Sample s)
        {
            float3 p = s.rest + pressure*s.press;
            float speed = length(velocity);
            float2 direction = velocity / max(speed, .0001f);
            float r = length(s.rest.xz);
            float leading = smoothstep(2, 13, dot(s.rest.xz,direction));
            float drag = lerp(s.drag.y, smoothstep(5,11,r)*(.2f+1.35f*leading),
                1-saturate(direction.x));
            p.xz -= s.drag.x*velocity;
            // Press the air out of the folds away from the contact centre.
            // A narrow free hem can still curl and lead the stroke. When the
            // pressure falls, restore the original curl before peeling away.
            float wrap = pressure*smoothstep(3.5f,8.5f,r);
            float hem = smoothstep(11,17,r);
            p.y *= 1-wrap*(.48f-.13f*hem);
            p.y += drag*speed*(1-.76f*wrap) + peel*s.peel;

            // Spend the projected span on *both* slopes of the ridge. All
            // four plies share this map, including the downhill side where
            // the undeformed sheet used to bridge over the tip and ala.
            if (r > .25f)
            {
                float last = max(0,Height(0)-lift);
                float excess = 0;
                for (int j = 1; j <= 4; ++j)
                {
                    float h = Height(p.xz*(j*.25f))-lift;
                    float h0 = max(0,h) + wrap*min(0,h);
                    float slope = clamp(4*(h0-last)/r,-1.2f,1.2f);
                    excess += 1-rsqrt(1+slope*slope);
                    last = h0;
                }
                p.xz *= 1-.17f*excess*smoothstep(.25f,1.5f,r)*(1-smoothstep(0,4.5f,lift));
            }
            float surface = Height(p.xz);
            // Do not pull the hem into the steep drop at a silhouette.
            // The projection already spans narrow creases between ridges.
            float drop = max(0,-surface-.64f*r);
            float pad = surface + drop*drop/(drop+1.6f) + hem*.42f;
            float clearance = .036f + .15f*smoothstep(3,8,r);
            float rest = lift + pressure*pad;
            float width = .04f + .5f*smoothstep(3,8,r);
            float d = max(0,width-abs(rest-surface));
            p.y += max(rest,surface) + d*d/(4*width) + clearance;
            return centre + right*p.x + up*p.z + axis*p.y;
        }

        float Height(float2 xy)
        {
            float2 cell = clamp(xy/Step + Origin, 0, Side-1.001f);
            int2 ij = (int2)cell;
            int a = ij.y*Side+ij.x;
            float2 t = frac(cell);
            return lerp(lerp(heights[a],heights[a+1],t.x),
                        lerp(heights[a+Side],heights[a+Side+1],t.x),t.y);
        }

        void Project()
        {
            for (int i = 0; i < heights.Length; ++i) heights[i] = -30;
            for (int i = 0; i < skin.Length; ++i)
            {
                float3 d = skin[i]*1000 - centre;
                projected[i] = new float3(dot(d,right)/Step+Origin, dot(d,up)/Step+Origin, dot(d,axis));
            }
            for (int i = 0; i < faces.Length; i += 3)
            {
                float3 a = projected[faces[i]], b = projected[faces[i+1]], c = projected[faces[i+2]];
                float3 u = b-a, v = c-a;
                float det = u.x*v.y-u.y*v.x;
                if (det >= -1e-7f) continue;
                int2 lo = (int2)max(0,ceil(min(a.xy,min(b.xy,c.xy))));
                int2 hi = (int2)min(Side-1,floor(max(a.xy,max(b.xy,c.xy))));
                if (any(lo > hi)) continue;
                float2 dx = new float2(v.y,-u.y)/det;
                float2 dy = new float2(-v.x,u.x)/det;
                for (int y = lo.y; y <= hi.y; y++)
                for (int x = lo.x; x <= hi.x; x++)
                {
                    float2 w = (x-a.x)*dx + (y-a.y)*dy;
                    if (any(w < -.00001f) || w.x+w.y > 1.00001f) continue;
                    int at = y*Side+x;
                    heights[at] = max(heights[at], a.z + w.x*u.z + w.y*v.z);
                }
            }

            // Two chamfer sweeps bound the slope, including at the silhouette.
            for (int i = 0; i < heights.Length; ++i) Propagate(i,1);
            for (int i = heights.Length-1; i >= 0; --i) Propagate(i,-1);
            for (int i = 0; i < heights.Length; ++i)
            {
                if (i < Side || i >= heights.Length-Side || i%Side == 0 || i%Side == Side-1)
                    smooth[i] = heights[i];
                else
                {
                    float average = .25f*(heights[i-1]+heights[i+1]+heights[i-Side]+heights[i+Side]);
                    smooth[i] = max(heights[i], average);
                }
            }
            // A folded sheet bends across several fibres. Soften the sharp
            // angle of the chamfer above a crease before all plies sample it.
            // Keep the original inner pad and the collision envelope intact.
            for (int i = 0; i < heights.Length; i++)
            {
                int x = i%Side, y = i/Side;
                float radius2 = lengthsq(float2(x-Origin,y-Origin)*Step);
                if (radius2 < 16 || min(min(x,y),Side-1-max(x,y)) < 4)
                {
                    heights[i] = smooth[i];
                    continue;
                }
                float mean = .25f*smooth[i]
                    + .125f*(smooth[i-4]+smooth[i+4]+smooth[i-4*Side]+smooth[i+4*Side])
                    + .0625f*(smooth[i-3*Side-3]+smooth[i-3*Side+3]+smooth[i+3*Side-3]+smooth[i+3*Side+3]);
                heights[i] = lerp(smooth[i],max(mean,smooth[i]-.10f),smoothstep(16,49,radius2));
            }
        }

        void Propagate(int i, int dir)
        {
            const float fall = Step*1.08f;
            int x = i%Side, row = i-Side*dir;
            float h = heights[i];
            if (x-dir >= 0 && x-dir < Side) h = max(h,heights[i-dir]-fall);
            if (row >= 0 && row < heights.Length)
            {
                h = max(h,heights[row]-fall);
                if (x > 0) h = max(h,heights[row-1]-1.4142f*fall);
                if (x < Side-1) h = max(h,heights[row+1]-1.4142f*fall);
            }
            heights[i] = h;
        }
    }
}
