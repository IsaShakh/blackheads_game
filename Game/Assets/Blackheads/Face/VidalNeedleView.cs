using System;
using System.Collections.Generic;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blackheads.Face
{
    internal sealed class VidalNeedleView : IToolView, IDisposable
    {
        const int Sides = 40;
        const string Shade = "_VidalShade";
        static readonly Vector2[] sections = Sections();
        internal static ReadOnlySpan<Vector2> Profile => sections;

        readonly LoopView loop;
        readonly Mesh mesh;
        readonly Material grip;
        readonly Texture2D shadow;
        readonly Vector4[] projection = new Vector4[2];
        internal MeshRenderer Metal { get; }

        ToolPose pending;
        long run;
        bool dirty, disposed;

        internal VidalNeedleView(LoopView loop,Material metal)
        {
            this.loop = loop;
            mesh = Revolve();
            grip = new Material(metal);
            grip.SetFloat("_Part",5); // Brushed steel on the grip, polished steel on the cone.
            Metal = loop.AddMesh(mesh,metal);
            Metal.sharedMaterials = new[] { metal,grip };
            Metal.shadowCastingMode = ShadowCastingMode.Off;
            Metal.enabled = false;
            shadow = new Texture2D(2,1,TextureFormat.RGBAFloat,false,true)
            {
                name = "Vidal shade", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
        }

        // Head-local metres. T9 has already raised the tip and applied the lateral retreat.
        internal static bool TryFrame(in ToolPose pose,out Vector3 tip,out Quaternion frame)
        {
            tip = default;
            frame = Quaternion.identity;
            if (!pose.Valid || pose.Tool != ToolCode.VidalNeedle || pose.Key is PartKey key && key.Run != pose.Run ||
                pose.Points == null || pose.Points.Length != 3 || pose.Factors == null || pose.Factors.Length != 3 ||
                !float.IsFinite(pose.Center.sqrMagnitude) || !(pose.Factors[0] > 0) ||
                !(Mathf.Abs(pose.Normal.sqrMagnitude-1) < .001f) ||
                !(Mathf.Abs(pose.Tangent.sqrMagnitude-1) < .001f) ||
                !(Mathf.Abs(Vector3.Dot(pose.Normal,pose.Tangent)) < .001f)) return false;
            for (int i=0; i<3; i++)
                if (!float.IsFinite(pose.Points[i].sqrMagnitude) || !float.IsFinite(pose.Factors[i]) ||
                    i>0 && (pose.Factors[i]<0 || pose.Factors[i]>1)) return false;
            var up = -Vector3.Cross(pose.Normal,pose.Tangent);
            frame = Quaternion.LookRotation(.75f*pose.Tangent+.30f*up+.74f*pose.Normal,up);
            tip = pose.Points[0];
            return true;
        }

        public void Apply(in ToolPose pose,in Snapshot current)
        {
            if (disposed || current == null || pose.Run != current.Run) return;
            run = pose.Run;
            pending = pose;
            dirty = true;
        }

        internal void Render()
        {
            if (disposed || !dirty) return;
            dirty = false;
            if (!TryFrame(pending,out var tip,out var frame))
            {
                Hide();
                return;
            }

            Place(tip,frame,pending.Points[2],pending.Tangent,pending.Normal,1);
        }

        // Seconds on the session clock, shared with the deformation in SkinParts.
        internal const float Duration = .47f;
        internal static float Ease(float from,float to,float t) =>
            Mathf.SmoothStep(0,1,Mathf.InverseLerp(from,to,t));

        internal static float Indent(float t) => Ease(.095f,.176f,t)*(1-Ease(.196f,.325f,t));
        internal static float Breach(float t) => Ease(.156f,.196f,t);

        internal void Strike(SkinSite site,long current,float t,ToolPose? approach)
        {
            run = current;
            var n = site.Normal;
            var right = site.Right;
            var up = -site.Down;
            float height = (float)site.Data.heightM;
            bool large = site.Kind == 3;
            var start = site.Position + .00042f*right + .00022f*up + (height+.00013f)*n;
            var frame = Quaternion.LookRotation(.75f*right+.30f*up+.74f*n,up);
            var held = frame;
            if (approach is ToolPose p && TryFrame(p,out var tip,out var rotation))
            {
                start = tip;
                held = rotation;
            }

            // Arc over the summit, press the intact cover, then slip through
            // along the shaft. Pull back through the same point before lifting.
            float aim = Ease(0,.095f,t);
            float lift = Ease(.245f,Duration,t);
            float depth = Indent(t)*(large ? .00018f : .000125f);
            float entry = Breach(t)*(1-Ease(.204f,.275f,t));
            var crest = site.Position + (height-depth)*n;
            var axis = frame*Vector3.forward;
            var position = Vector3.Lerp(start,crest,aim) + aim*(1-aim)*.00057f*n
                + axis*(.00068f*Ease(.245f,.34f,t) + .015f*lift*lift - entry*(large ? .00035f : .00024f));
            var projected = position-Vector3.Dot(position-site.Position,n)*n;
            Place(position,Quaternion.Slerp(held,frame,aim),projected,right,n,1-lift);
        }

        void Place(Vector3 tip,Quaternion frame,Vector3 foot,Vector3 right,Vector3 normal,float opacity)
        {
            Metal.transform.SetLocalPositionAndRotation(tip,frame);
            var down = Vector3.Cross(normal,right);
            // Soft projection on the rest surface away from the upper-left portrait key.
            var start = foot+.00016f*right+.00021f*down;
            var span = .00155f*right+.00017f*down;
            var a = new Vector4(start.x,start.y,start.z,.17f*opacity);
            var b = new Vector4(span.x,span.y,span.z,.00019f);
            if (!Metal.enabled || !a.Equals(projection[0]) || !b.Equals(projection[1]))
            {
                projection[0] = a;
                projection[1] = b;
                shadow.SetPixelData(projection,0);
                shadow.Apply(false,false);
            }
            if (!Metal.enabled) loop.Skin.SetTexture(Shade,shadow);
            Metal.enabled = true;
        }

        void Hide()
        {
            if (Metal) Metal.enabled = false;
            if (loop && loop.Skin && loop.Skin.GetTexture(Shade) == shadow)
                loop.Skin.SetTexture(Shade,null);
        }

        public void Clear(long run)
        {
            if (disposed || run != this.run) return;
            pending = default;
            dirty = false;
            Hide();
        }

        public void Dispose()
        {
            if (disposed) return;
            Clear(run);
            disposed = true;
            if (Metal) LoopView.Free(Metal.gameObject);
            LoopView.Free(mesh);
            LoopView.Free(grip);
            LoopView.Free(shadow);
        }

        // Axial distance and radius in mm. Each straight segment bounds every triangle
        // between its two rings, including the rounded tip, groove flanks and closed cap.
        static Vector2[] Sections()
        {
            var mm = new List<Vector2>
            {
                new(0,0), new(.00268f,.010f), new(.010f,.01732f), new(.018f,.01990f),
                new(.12f,.030f), new(.55f,.071f), new(1.6f,.165f), new(4,.365f),
                new(7.5f,.615f), new(10.80f,.820f), new(11.13f,.872f), new(11.42f,1.01f),
                new(12.58f,1.86f), new(13,2), new(13.20f,2.105f), new(13.28f,2.12f)
            };
            for (int i=0; i<6; i++)
            {
                float z = 14+i*.94f;
                mm.Add(new Vector2(z-.26f,2.12f));
                mm.Add(new Vector2(z-.13f,2.106f));
                mm.Add(new Vector2(z,2.092f));
                mm.Add(new Vector2(z+.13f,2.106f));
                mm.Add(new Vector2(z+.26f,2.12f));
            }
            mm.Add(new Vector2(91.4f,2.12f));
            mm.Add(new Vector2(91.70f,2.04f));
            mm.Add(new Vector2(91.92f,1.82f));
            mm.Add(new Vector2(91.99f,1.52f));
            mm.Add(new Vector2(92,0));
            for (int i=0; i<mm.Count; i++) mm[i] *= .001f;
            return mm.ToArray();
        }

        static Mesh Revolve()
        {
            int rings = sections.Length-2;
            var vertices = new Vector3[rings*Sides+2];
            var normals = new Vector3[vertices.Length];
            var uv = new Vector2[vertices.Length];
            var cone = new List<int>();
            var handle = new List<int>();
            int end = vertices.Length-1;
            vertices[end] = sections[rings+1].x*Vector3.forward;
            normals[0] = Vector3.back;
            normals[end] = Vector3.forward;
            uv[end] = new Vector2(0,9);
            for (int i=1; i<=rings; i++)
            {
                var s = sections[i];
                // Average directions in mm. The first intervals approach Vector2.kEpsilon in metres.
                var before = (1000*(s-sections[i-1])).normalized;
                var after = (1000*(sections[i+1]-s)).normalized;
                var slope = (before+after).normalized;
                var strip = s.x < .0135f ? cone : handle;
                for (int j=0; j<Sides; j++)
                {
                    float angle = 2*Mathf.PI*j/Sides;
                    var radial = new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0);
                    int a = 1+(i-1)*Sides+j, b = 1+(i-1)*Sides+(j+1)%Sides;
                    vertices[a] = radial*s.y+Vector3.forward*s.x;
                    normals[a] = radial*slope.x-Vector3.forward*slope.y;
                    // Continuous across the wrap. Stay on the satin portion of the steel shader.
                    uv[a] = new Vector2(.42f*radial.y,s.x*100);
                    if (i==1)
                    {
                        cone.Add(0); cone.Add(b); cone.Add(a);
                    }
                    else
                    {
                        strip.Add(a-Sides); strip.Add(b-Sides); strip.Add(a);
                        strip.Add(a); strip.Add(b-Sides); strip.Add(b);
                    }
                    if (i==rings)
                    {
                        handle.Add(a); handle.Add(b); handle.Add(end);
                    }
                }
            }
            var mesh = new Mesh { name = "Vidal needle", vertices = vertices, normals = normals, uv = uv, subMeshCount = 2 };
            mesh.SetTriangles(cone,0);
            mesh.SetTriangles(handle,1);
            return mesh;
        }
    }
}
