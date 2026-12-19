using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blackheads.Face
{
    // Render-only refinement. The MeshCollider and the filter used by FaceBinding
    // retain the imported order. The same edge always gets the same midpoint.
    internal static class ContactSurface
    {
        public static Mesh Create(Mesh source, PoreMotion[] pores, byte[] visibility, string meshHash)
        {
            if (visibility.Length != meshHash.Length + source.vertexCount * 4 ||
                System.Text.Encoding.ASCII.GetString(visibility, 0, meshHash.Length) != meshHash)
                throw new System.IO.InvalidDataException("Stale studio shadows. Rebuild from the checked mesh.");
            var light = new List<Color32>(source.vertexCount);
            for (int i = meshHash.Length; i < visibility.Length; i += 4)
                light.Add(new Color32(visibility[i], visibility[i+1], visibility[i+2], visibility[i+3]));
            var v = new List<Vector3>(source.vertices);
            var n = new List<Vector3>(source.normals);
            var uv = new List<Vector2>(source.uv);
            var tangents = new List<Vector4>(source.tangents);
            var midpoints = new Dictionary<(int, int), int>();
            var original = source.triangles;
            var triangles = new List<int>(original.Length * 2);
            for (int i = 0; i < original.Length; i += 3)
                Split(original[i], original[i + 1], original[i + 2]);

            // Store the elliptical, slightly asymmetric radial profile and its
            // gradient in UV1. No texture seams are welded across the surface.
            var profile = new Vector4[v.Count];
            for (int i = 0; i < v.Count; i++)
            foreach (var pore in pores)
            {
                var d = (v[i] - pore.Target.Position) * 1000;
                if (d.sqrMagnitude > 2.25f || Vector3.Dot(n[i], pore.Target.Normal) < .7f) continue;
                float x = Vector3.Dot(d, pore.Right), y = Vector3.Dot(d, pore.Up);
                float r = Radius(x, y);
                const float h = .001f;
                profile[i] = new Vector4((Radius(x+h, y)-Radius(x-h, y))/(2*h),
                    (Radius(x, y+h)-Radius(x, y-h))/(2*h), r, pore.Target.Id);
                break;

                float Radius(float a, float b)
                {
                    b /= .91f;
                    float angle = Mathf.Atan2(b, a);
                    return Mathf.Sqrt(a*a + b*b) / (pore.RadiusMm * .965f *
                        (1 + .038f * Mathf.Sin(3 * angle + pore.Target.Id * 2.3f)));
                }
            }

            var mesh = new Mesh { name = "Nose • local refinement",
                indexFormat = v.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(v);
            mesh.SetNormals(n);
            mesh.SetTangents(tangents);
            mesh.SetColors(light);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, profile);
            mesh.SetTriangles(triangles, 0);
            var bounds = mesh.bounds;
            bounds.Expand(.006f);
            mesh.bounds = bounds;
            return mesh;

            float Edge(int a, int b)
            {
                float sq = (v[a] - v[b]).sqrMagnitude;
                var mid = (v[a] + v[b]) * .5f;
                foreach (var pore in pores)
                {
                    float d = (mid - pore.Target.Position).sqrMagnitude;
                    if (d > .004f * .004f) continue;
                    float limit = d < .00072f * .00072f ? .000026f :
                        d < .0012f * .0012f ? .000065f : .00018f;
                    if (sq > limit * limit) return sq;
                }
                return 0;
            }

            void Split(int a, int b, int c, int depth = 0)
            {
                if (depth > 24) throw new System.IO.InvalidDataException("Non-converging surface refinement");
                float ab = Edge(a,b), bc = Edge(b,c), ca = Edge(c,a);
                if (ab + bc + ca == 0)
                {
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    return;
                }
                if (bc > ab && bc >= ca) (a,b,c) = (b,c,a);
                else if (ca > ab && ca > bc) (a,b,c) = (c,a,b);
                var edge = a < b ? (a,b) : (b,a);
                if (!midpoints.TryGetValue(edge, out int m))
                {
                    m = v.Count;
                    midpoints.Add(edge, m);
                    v.Add((v[a] + v[b]) * .5f);
                    n.Add((n[a] + n[b]).normalized);
                    light.Add(Color32.Lerp(light[a], light[b], .5f));
                    uv.Add((uv[a] + uv[b]) * .5f);
                    tangents.Add((tangents[a] + tangents[b]) * .5f);
                }
                Split(a,m,c,depth+1);
                Split(m,b,c,depth+1);
            }
        }
    }
}
