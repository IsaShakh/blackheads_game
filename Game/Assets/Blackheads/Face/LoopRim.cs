using UnityEngine;

namespace Blackheads.Face
{
    // Sweep a round wire over ray samples of the *actual* base surface. The
    // bottom of each section sits on its sample. UV1 carries that point to
    // Contact.hlsl so every section travels with the skin instead of flattening.
    internal sealed class LoopRim
    {
        const int Samples = 96, Sides = 16, Stem = 7;
        const float Radius = .00212f, Wire = .000135f;
        readonly MeshCollider skin;
        readonly Vector3[] normals;
        readonly int[] indices;
        readonly Vector3[] vertices = new Vector3[(Samples + Stem) * Sides];
        readonly Vector3[] shading = new Vector3[(Samples + Stem) * Sides];
        readonly Vector4[] anchors = new Vector4[(Samples + Stem) * Sides];
        readonly Vector4[] directions = new Vector4[(Samples + Stem) * Sides];
        public readonly Mesh Mesh = new() { name = "Conforming loop" };
        public readonly Vector3[] Contacts = new Vector3[Samples];

        public LoopRim(MeshCollider collider)
        {
            skin = collider;
            normals = skin.sharedMesh.normals;
            indices = skin.sharedMesh.triangles;
            var triangles = new int[(Samples + Stem - 1) * Sides * 6];
            int k = 0;
            for (int i = 0; i < Samples + Stem - 1; i++)
            for (int j = 0; j < Sides; j++)
            {
                int next = i == Samples - 1 ? 0 : i + 1;
                int a = i * Sides + j, b = i * Sides + (j + 1) % Sides;
                int c = next * Sides + j, d = next * Sides + (j + 1) % Sides;
                triangles[k++] = a; triangles[k++] = c; triangles[k++] = b;
                triangles[k++] = b; triangles[k++] = c; triangles[k++] = d;
            }
            Mesh.MarkDynamic();
            Mesh.vertices = vertices;
            Mesh.triangles = triangles;
        }

        public Vector3 Normal(RaycastHit hit)
        {
            int k = hit.triangleIndex * 3;
            var w = hit.barycentricCoordinate;
            return (normals[indices[k]] * w.x + normals[indices[k+1]] * w.y +
                    normals[indices[k+2]] * w.z).normalized;
        }

        public bool Fit(Vector3 center, Vector3 axis)
        {
            var head = skin.transform;
            var right = Vector3.Cross(axis, Vector3.up).normalized;
            var down = Vector3.Cross(axis, right);
            var handle = (down + right * .46f).normalized;
            var across = Vector3.Cross(axis, handle);
            Vector3 foot = default, footNormal = default;
            for (int i = 0; i < Samples; i++)
            {
                float a = i * 2 * Mathf.PI / Samples;
                var radial = handle * Mathf.Cos(a) + across * Mathf.Sin(a);
                var from = center + radial * Radius + axis * .003f;
                var ray = new Ray(head.TransformPoint(from), head.TransformVector(-axis));
                if (!skin.Raycast(ray, out var hit, head.TransformVector(axis * .006f).magnitude)) return false;
                var n = Normal(hit);
                if (Vector3.Dot(n, axis) < .7f) return false;
                var p = Contacts[i] = head.InverseTransformPoint(hit.point);
                if (i == 0) { foot = p; footNormal = n; }
                var side = Vector3.ProjectOnPlane(radial, n).normalized;
                Section(i, p + n * Wire, side, n, Wire, p, n);
            }
            var stem = (Vector3.ProjectOnPlane(handle, footNormal).normalized + footNormal * .6f).normalized;
            var outward = Vector3.Cross(stem, across).normalized;
            Neck(0, 0, .13f);
            Neck(1, .52f, .18f);
            Neck(2, 1.4f, .25f);
            Neck(3, 1.55f, .31f);
            Neck(4, 3.2f, .4f);
            Neck(5, 3.35f, .55f);
            Neck(6, 48, .55f);
            Mesh.vertices = vertices;
            Mesh.normals = shading;
            Mesh.tangents = directions;
            Mesh.SetUVs(1, anchors);
            Mesh.RecalculateBounds();
            return true;

            void Neck(int i, float lengthMm, float widthMm) =>
                Section(Samples + i, foot + footNormal * Wire + stem * (.001f * lengthMm),
                    -across, outward, .001f * widthMm, foot, footNormal);
        }

        void Section(int i, Vector3 p, Vector3 x, Vector3 y, float radius, Vector3 anchor, Vector3 normal)
        {
            for (int j = 0; j < Sides; j++)
            {
                int index = i * Sides + j;
                float a = j * 2 * Mathf.PI / Sides;
                var n = x * Mathf.Cos(a) + y * Mathf.Sin(a);
                vertices[index] = p + n * radius;
                shading[index] = n;
                anchors[index] = anchor;
                directions[index] = normal;
            }
        }
    }
}
