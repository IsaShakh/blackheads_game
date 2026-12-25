using System.Collections.Generic;
using Blackheads.Gestures;
using UnityEngine;

namespace Blackheads.Face
{
    // Sweep a closed, bevelled steel section from a flexible 3 mm lip to the
    // rigid tray and neck. The rest collider remains the sole raycast target.
    internal sealed class SpatulaMesh
    {
        internal const float Deck = .22f;
        const int Steps = 32, Columns = Steps+1;
        // Distance back, half width, upper and lower surfaces, raised rim (mm).
        static readonly (float y, float width, float top, float bottom, float rail)[] Rows =
        {
            (0,1.50f,.008f,-.062f,0), (.045f,1.51f,.080f,-.084f,0),
            (.14f,1.54f,.146f,-.084f,0), (.33f,1.63f,.19f,-.080f,.025f),
            (.65f,1.76f,Deck,-.068f,.085f), (.96f,1.81f,Deck,-.065f,.13f),
            (1.32f,1.83f,Deck,-.065f,.15f), (7.50f,1.83f,Deck,-.065f,.15f),
            (7.91f,1.80f,Deck,-.065f,.14f), (8.36f,1.68f,.24f,-.09f,.09f),
            (9.20f,1.21f,.31f,-.16f,.03f), (9.72f,1.07f,.38f,-.23f,0),
            (10.4f,1.04f,.42f,-.27f,0), (11.4f,1.04f,.42f,-.27f,0),
            (11.6f,1.16f,.54f,-.39f,0), (11.8f,1.18f,.56f,-.41f,0),
            (12,1.16f,.54f,-.39f,0), (12.36f,1.48f,.78f,-.63f,0),
            (32,1.58f,.86f,-.71f,0)
        };

        internal readonly Mesh Mesh = new() { name = "Spatula" };
        internal readonly Vector3[] Contacts = new Vector3[Columns];
        internal Vector3 Across { get; private set; }
        internal Vector3 Forward { get; private set; }
        internal Vector3 Normal { get; private set; }
        readonly Vector3[] vertices = new Vector3[Columns*Rows.Length*2];
        readonly Vector4[] anchors = new Vector4[Columns*Rows.Length*2];
        readonly Vector4[] axes = new Vector4[Columns*Rows.Length*2];
        readonly Vector3[] normals = new Vector3[Columns];

        internal SpatulaMesh()
        {
            var triangles = new List<int>();
            var uv = new Vector2[vertices.Length];
            int bottom = vertices.Length/2;
            void Quad(int a,int b,int c,int d)
            {
                triangles.Add(a); triangles.Add(b); triangles.Add(c);
                triangles.Add(c); triangles.Add(b); triangles.Add(d);
            }
            for (int j=0; j<Rows.Length; ++j)
            for (int i=0; i<Columns; ++i)
            {
                int a = j*Columns+i, b = a+bottom;
                uv[a] = uv[b] = new Vector2(i*2f/Steps-1,Rows[j].y);
                if (i<Steps && j<Rows.Length-1)
                {
                    Quad(a,a+Columns,a+1,a+Columns+1);
                    Quad(b,b+1,b+Columns,b+Columns+1);
                }
                if (i<Steps && j==0) Quad(a,a+1,b,b+1);
                if (i<Steps && j==Rows.Length-1) Quad(a,b,a+1,b+1);
                if (j<Rows.Length-1 && i==0) Quad(a,b,a+Columns,b+Columns);
                if (j<Rows.Length-1 && i==Steps) Quad(a,a+Columns,b,b+Columns);
            }
            Mesh.MarkDynamic();
            Mesh.vertices = vertices;
            Mesh.uv = uv;
            Mesh.SetTriangles(triangles,0);
        }

        internal bool Seat(LoopView loop, LoopRim surface, SpatulaSample sample, out Quaternion frame)
        {
            frame = Quaternion.identity;
            var head = loop.transform;
            var camera = loop.Camera;
            for (int i=0; i<Columns; ++i)
            {
                float u = i*2f/Steps-1;
                Vector3 expected = Vector3.Lerp(sample.Center,u<0 ? sample.Left : sample.Right,Mathf.Abs(u));
                var ray = camera.ScreenPointToRay(camera.WorldToScreenPoint(head.TransformPoint(expected)));
                if (!loop.Rest.Raycast(ray,out var hit,camera.farClipPlane) || !loop.Allowed(hit.triangleIndex))
                    return false;
                Vector3 support = head.InverseTransformPoint(hit.point);
                if ((support-expected).sqrMagnitude > .00035f*.00035f) return false;
                Contacts[i] = support;
                normals[i] = surface.Normal(hit);
            }
            Normal = normals[Steps/2];
            Across = Vector3.ProjectOnPlane(sample.Right-sample.Left,Normal).normalized;
            Forward = Vector3.Cross(Normal,Across);
            // The input defines left/right in the plane normal to travel.
            // Use the interpolated skin normal for the blade's pitch.
            var back = Normal*.55f - Forward*.835165f;
            var up = Vector3.Cross(back,Across);
            frame = Quaternion.LookRotation(up,back);
            for (int j=0; j<Rows.Length; ++j)
            {
                var row = Rows[j];
                float flex = 1-PoreMotion.Ease(0,.82f,row.y);
                for (int i=0; i<Columns; ++i)
                {
                    float u = i*2f/Steps-1;
                    float rail = PoreMotion.Ease(.76f,.95f,Mathf.Abs(u));
                    float bevel = Mathf.Abs(u)==1 ? .042f : 0;
                    var basePoint = sample.Center + .001f*(u*row.width*Across + row.y*back)
                        + flex*(Contacts[i]-sample.Center-u*.0015f*Across);
                    int a = j*Columns+i, b = a+vertices.Length/2;
                    vertices[a] = basePoint+.001f*up*(row.top+rail*row.rail-bevel);
                    vertices[b] = basePoint+.001f*up*(row.bottom+bevel*.5f);
                    anchors[a] = anchors[b] = Contacts[i];
                    axes[a] = axes[b] = normals[i];
                    anchors[a].w = anchors[b].w = flex;
                }
            }
            Mesh.vertices = vertices;
            Mesh.SetUVs(1,anchors);
            Mesh.tangents = axes;
            Mesh.RecalculateNormals();
            Mesh.RecalculateBounds();
            return true;
        }
    }
}
