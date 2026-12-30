using System;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    // One writer for the receiving surface and both soles. No gesture history
    // or extraction clock here. A released pair retains only its visual frame.
    internal sealed class FingerPairView : IToolView, IDisposable
    {
        [Serializable] sealed class Profile { public Vector4[] rings = null; }
        readonly Material satin, skin, fibres;
        readonly SkinAppearance appearance;
        readonly Pad left, right;
        readonly long run;
        ToolPose seat;
        PartKey? key;
        float a, b, goalA, goalB, bias, contact, withdrawal;
        bool active, hover, dirty;
        internal bool Loaded => active && (goalA > 0 || goalB > 0);

        internal FingerPairView(LoopView loop,Material hair,Shader shader,TextAsset source)
        {
            var rings = JsonUtility.FromJson<Profile>(source.text).rings;
            appearance = loop.Appearance;
            skin = loop.Skin;
            fibres = hair;
            run = loop.Session.Current.Run;
            satin = new Material(shader) { name = "Milk satin" };
            left = new Pad(loop,satin,rings,-1);
            right = new Pad(loop,satin,rings,1);
        }

        static bool Attached(PartKey target,Snapshot current)
        {
            for (int i=0;i<current.Parts.Count;i++)
            {
                var part = current.Parts[i];
                if (part.Key.Equals(target)) return part.Linked && part.Owner == Owner.Target;
            }
            return false;
        }

        public void Apply(in ToolPose pose,in Snapshot current)
        {
            if (current.Run != run || pose.Run != run) return;
            if (pose.Tool != ToolCode.Fingers || !pose.Valid) { Release(); return; }
            bool single = pose.Points.Length == 1 && pose.Factors.Length == 0;
            if (!single && (pose.Points.Length != 51 || pose.Factors.Length != 4 ||
                pose.Key is PartKey target && !Attached(target,current))) { Release(); return; }

            // T8 reuses the fitted contour for stationary touches. A clock
            // tick still updates the K4 bodies, but needs no new pad geometry.
            if (active && seat.Points == pose.Points && single == hover &&
                (single || goalA==pose.Factors[0] && goalB==pose.Factors[1] && bias==pose.Factors[2]) &&
                Nullable.Equals(key,pose.Key)) return;

            if (single || !active && (seat.Center-pose.Center).sqrMagnitude > .000004f)
                a = b = 0;
            hover = single;
            active = dirty = true;
            withdrawal = 0;
            key = single ? null : pose.Key;
            seat = pose;
            goalA = single ? 0 : pose.Factors[0];
            goalB = single ? 0 : pose.Factors[1];
            bias = single ? 0 : pose.Factors[2];
        }

        void Release()
        {
            if (!active) return;
            key = null;
            goalA = goalB = 0;
            active = false;
            dirty = true;
        }

        static float Follow(float value,float goal,float dt,float recovery)
        {
            float x = goal+(value-goal)*Mathf.Exp(-dt/(goal>value ? .024f : .054f*recovery));
            return Mathf.Abs(x-goal)<.0005f ? goal : x;
        }

        internal void Render(float dt,Snapshot current,bool selected)
        {
            if (current.Run != run) { Clear(run); return; }
            if (!selected || key is PartKey target && !Attached(target,current)) Release();
            if (!dirty && !active && a+b == 0 && contact == 0) return;
            // One filtered displacement drives the skin, the moving crest and
            // both soles. The pressures recorded by T8 remain untouched.
            float compliance = appearance.Compliance;
            float leftLoad = goalA*compliance, rightLoad = goalB*compliance;
            if (!dirty && active && leftLoad == a && rightLoad == b && contact == 1) return;
            dt = Mathf.Max(dt,0);
            float recovery = appearance.RecoveryTime;
            a = Follow(a,leftLoad,dt,recovery);
            b = Follow(b,rightLoad,dt,recovery);
            contact = active ? 1 : Mathf.MoveTowards(contact,0,dt/.25f);
            dirty = false;
            if (!active)
            {
                withdrawal += dt;
                if (contact == 0) left.Visible = right.Visible = false;
                if (contact == 0 && a+b == 0) { Clear(run); return; }
            }

            var n = seat.Normal;
            var x = hover ? Vector3.Cross(n,Vector3.up).normalized : seat.Tangent;
            var l = seat.Points[0];
            var r = hover ? l : seat.Points[1];
            float gap = Mathf.Max(.1f,Vector3.Dot(r-l,x)*1000-4);
            float offset = bias*gap*.125f;
            float width = Mathf.Max(.05f,gap*.5f-Mathf.Abs(offset));
            // Integral of (1-r²)² over an ellipse is pi*a*b/3. Limit
            // the crest to the volume displaced by the two growing dents.
            float Volume(float p) => .39f*p*(1.55f+.65f*p)*(1.27f+.51f*p);
            float load = a+b>0 ? 2*a*b/(a+b) : 0;
            float crest = Mathf.Min(.32f*load,.78f*(Volume(a)+Volume(b))/(width*2.7f));
            // The penumbra vanishes near the seat. Keep the opaque shells
            // moving until their tips leave even the 46 mm view.
            float near = Mathf.Clamp01(1-withdrawal/.14f);
            float shade = near*near*(hover ? .36f : 1);
            Write("_PadA",l,a);
            Write("_PadB",r,b);
            Write("_PadMid",seat.Center,crest);
            Write("_PadAxis",x,offset);
            Write("_PadNormal",n,width);
            Write("_PadLight",new Vector3(shade,hover ? 0 : shade,0),1);
            if (contact == 0) return;
            float lift = (hover ? .34f : 0)+withdrawal*withdrawal*215;
            left.Fit(seat,hover ? 0 : 3,l,x,n,a,lift);
            if (hover) right.Visible = false;
            else right.Fit(seat,27,r,x,n,b,lift);
        }

        void Write(string name,Vector3 p,float w)
        {
            Vector4 v = new(p.x,p.y,p.z,w);
            if (skin) skin.SetVector(name,v);
            if (fibres) fibres.SetVector(name,v);
        }

        public void Clear(long previous)
        {
            if (run != previous) return;
            key = null;
            seat = default;
            active = dirty = hover = false;
            left.Visible = right.Visible = false;
            a = b = goalA = goalB = contact = withdrawal = 0;
            Write("_PadA",default,0);
            Write("_PadB",default,0);
            Write("_PadMid",default,0);
            Write("_PadLight",default,0);
        }

        public void Dispose()
        {
            Clear(run);
            left.Dispose();
            right.Dispose();
            LoopView.Free(satin);
        }

        sealed class Pad : IDisposable
        {
            const int Steps = 48;
            readonly Vector4[] rings;
            readonly Mesh mesh;
            readonly MeshRenderer renderer;
            readonly Vector3[] vertices;
            readonly Vector2[] circle = new Vector2[Steps];
            readonly int side;
            internal bool Visible { set { if (renderer) renderer.enabled = value; } }

            public Pad(LoopView loop,Material satin,Vector4[] rings,int side)
            {
                this.side = side;
                this.rings = rings;
                int count = rings.Length-2;
                vertices = new Vector3[count*Steps+2];
                var rest = new Vector3[vertices.Length];
                var triangles = new int[6*count*Steps];
                int index = 0;
                void Face(int a,int b,int c)
                {
                    triangles[index++] = a;
                    triangles[index++] = b;
                    triangles[index++] = c;
                }
                for (int j=0;j<Steps;j++)
                {
                    float t = j*(2*Mathf.PI/Steps);
                    circle[j] = new Vector2(Mathf.Cos(t),Mathf.Sin(t));
                    for (int i=1;i<=count;i++)
                    {
                        int k = 1+(i-1)*Steps+j, next = 1+(i-1)*Steps+(j+1)%Steps;
                        var ring = rings[i];
                        rest[k] = new Vector3(side*ring.w+ring.x*circle[j].x,ring.y*circle[j].y,ring.z);
                        if (i==1) Face(0,next,k);
                        if (i==count) Face(k,next,vertices.Length-1);
                        else { Face(k,next,k+Steps); Face(k+Steps,next,next+Steps); }
                    }
                }
                rest[^1] = new Vector3(side*rings[^1].w,0,rings[^1].z);
                mesh = new Mesh { name = side<0 ? "Finger pad A" : "Finger pad B" };
                mesh.MarkDynamic();
                mesh.vertices = vertices;
                mesh.SetUVs(0,rest);
                mesh.triangles = triangles;
                renderer = loop.AddMesh(mesh,satin);
                Visible = false;
            }

            // Preserve the actual curvature of the two seats. Adjacent contour
            // samples share a half-step. No additional rays during a hold.
            public void Fit(in ToolPose pose,int start,Vector3 center,Vector3 axis,Vector3 normal,float p,float lift)
            {
                var points = pose.Points;
                if (start != 0)
                {
                    axis = (points[start]-points[start+12]).normalized;
                    normal = Vector3.Cross(axis,points[start+6]-points[start+18]).normalized;
                }
                var across = Vector3.Cross(normal,axis);
                var origin = center + .001f*lift*(normal+side*axis*(1.35f+.20f*lift));
                vertices[0] = origin - (.00039f*p)*normal;
                for (int j=0;j<Steps;j++)
                {
                    Vector2 uv = circle[j];
                    float bend = 0;
                    if (start != 0)
                    {
                        Vector3 edge = points[start+j/2];
                        if ((j&1)!=0) edge = .5f*(edge+points[start+(j/2+1)%24]);
                        bend = Vector3.Dot(edge-center,normal)*1000;
                    }
                    for (int i=1;i<rings.Length-1;i++)
                    {
                        var ring = rings[i];
                        float u = ring.x*uv.x, v = ring.y*uv.y;
                        float r = Mathf.Min(1,ring.x*.5f);
                        float ease = 1-Mathf.SmoothStep(0,1,(ring.z-.54f)/2.6f);
                        float height = ring.z + ease*(bend*r*r-.48f*p*r*r);
                        float dx = u/(1.55f+.65f*p), dy = v/(1.27f+.51f*p);
                        float dent = Mathf.Max(0,1-dx*dx-dy*dy);
                        height -= .39f*p*dent*dent*ease;
                        vertices[1+(i-1)*Steps+j] = origin + .001f*(
                            axis*(u+side*ring.w)+across*v+normal*height);
                    }
                }
                vertices[^1] = origin + .001f*(side*axis*rings[^1].w+normal*rings[^1].z);
                mesh.vertices = vertices;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                Visible = true;
            }

            public void Dispose()
            {
                if (renderer) LoopView.Free(renderer.gameObject);
                LoopView.Free(mesh);
            }
        }
    }
}
