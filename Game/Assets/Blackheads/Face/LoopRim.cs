using Blackheads.Gestures;
using Blackheads.Session;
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
        Vector3[] fitted;
        SupportQuery query;
        SurfacePackage package;

        // The visibility index belongs to the rest mesh and its mask package, not to
        // each released fragment. Never reuse an index after changing that package.
        internal SupportQuery Support(SurfacePackage source)
        {
            if (source != package)
            {
                query = new SupportQuery(skin,source);
                package = source;
            }
            return query;
        }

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

        // Tilt the wire towards the steepest sector before it loses support.
        // Never translate its centre or weaken the 96-ray acceptance criterion.
        internal bool Seat(Vector3 center, ref Vector3 axis)
        {
            var original = axis;
            for (int step=0; step<3; step++)
            {
                if (!Sample(center,axis,out var worst,out float cosine,true)) break;
                if (cosine >= .765f || step==2)
                {
                    if (cosine < .7f) break;
                    Upload();
                    return true;
                }
                var next = (axis + worst * (1.1f * (.765f-cosine))).normalized;
                if (Vector3.Dot(next,original) < .94f) break;
                axis = next;
            }
            axis = original;
            if (!Sample(center,axis,out _,out float fallback,true) || fallback < .7f) return false;
            Upload();
            return true;
        }

        public bool Fit(Vector3 center, Vector3 axis)
        {
            if (!Sample(center,axis,out _,out float cosine) || cosine < .7f) return false;
            Upload();
            return true;
        }

        // T2 has already fitted the rim and accepted the entire band. Recover only the
        // smooth normals missing from ToolPose. Never aim, tilt or indent the points here.
        internal bool Fit(in ToolPose pose)
        {
            if (!pose.Valid || pose.Tool != ToolCode.Loop || pose.Points?.Length != Samples) return false;
            if (ReferenceEquals(fitted,pose.Points)) return true; // T2 reuses one seat throughout a hold.
            var head = skin.transform;
            var axis = pose.Normal;
            var across = Vector3.Cross(axis,pose.Tangent);
            var direction = head.TransformVector(-axis);
            for (int i = 0; i < Samples; ++i)
            {
                var p = pose.Points[i];
                var ray = new Ray(head.TransformPoint(p + axis*.0001f),direction);
                if (!skin.Raycast(ray,out var hit,direction.magnitude*.0002f)) return false;
                var n = Normal(hit);
                float angle = 2*Mathf.PI*i/Samples;
                var radial = pose.Tangent*Mathf.Cos(angle) + across*Mathf.Sin(angle);
                Section(i,p+n*Wire,Vector3.ProjectOnPlane(radial,n).normalized,n,Wire,p,n);
            }
            Handle(pose.Tangent,across,pose.Points[0],directions[0]);
            pose.Points.CopyTo(Contacts,0);
            fitted = pose.Points;
            Upload();
            return true;
        }

        bool Sample(Vector3 center, Vector3 axis, out Vector3 worst, out float cosine, bool adaptive = false)
        {
            fitted = null;
            worst = axis;
            cosine = 1;
            var head = skin.transform;
            var right = Vector3.Cross(axis, Vector3.up).normalized;
            var down = Vector3.Cross(axis, right);
            // Approach from the outside of either wing. An inward handle
            // would pivot over the steepest sector at the right crease.
            float bias = adaptive ? Mathf.SmoothStep(-.46f,.46f,(center.x+.010f)/.020f) : .46f;
            var handle = (down + right * bias).normalized;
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
                float dot = Vector3.Dot(n,axis);
                if (dot < cosine) { worst = n; cosine = dot; }
                var p = Contacts[i] = head.InverseTransformPoint(hit.point);
                if (i == 0) { foot = p; footNormal = n; }
                var side = Vector3.ProjectOnPlane(radial, n).normalized;
                Section(i, p + n * Wire, side, n, Wire, p, n);
            }
            Handle(handle, across, foot, footNormal);
            return true;
        }

        void Handle(Vector3 handle, Vector3 across, Vector3 foot, Vector3 footNormal)
        {
            var stem = (Vector3.ProjectOnPlane(handle, footNormal).normalized + footNormal * .6f).normalized;
            var outward = Vector3.Cross(stem, across).normalized;
            Neck(0, 0, .13f);
            Neck(1, .52f, .18f);
            Neck(2, 1.4f, .25f);
            Neck(3, 1.55f, .31f);
            Neck(4, 3.2f, .4f);
            Neck(5, 3.35f, .55f);
            Neck(6, 48, .55f);

            void Neck(int i, float lengthMm, float widthMm) =>
                Section(Samples + i, foot + footNormal * Wire + stem * (.001f * lengthMm),
                    -across, outward, .001f * widthMm, foot, footNormal);
        }

        void Upload()
        {
            Mesh.vertices = vertices;
            Mesh.normals = shading;
            Mesh.tangents = directions;
            Mesh.SetUVs(1, anchors);
            Mesh.RecalculateBounds();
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
