using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blackheads.Face
{
    // Render-only refinement. The MeshCollider and the filter used by FaceBinding
    // retain the imported order. The same edge always gets the same midpoint.
    internal static class ContactSurface
    {
        public static Mesh Create(Mesh source, PoreMotion[] pores, byte[] visibility, string meshHash,
            bool dense = false, bool local = false, bool portrait = false, bool tools = false, int fieldSites = 0)
        {
            if (visibility.Length != meshHash.Length + source.vertexCount * 4 ||
                System.Text.Encoding.ASCII.GetString(visibility, 0, meshHash.Length) != meshHash)
                throw new System.IO.InvalidDataException("Stale studio shadows. Rebuild from the checked mesh.");
            var grid = new Dictionary<Vector2Int,List<int>>();
            Vector2Int Cell(Vector3 v) => new(Mathf.FloorToInt(v.x*500),Mathf.FloorToInt(v.y*500));
            Vector3 min = default, max = default;
            if (dense && pores.Length > 0)
            {
                var bounds = new Bounds(pores[0].Target.Position,Vector3.zero);
                for (int i = 0; i < pores.Length; i++)
                {
                    bounds.Encapsulate(pores[i].Target.Position);
                    var c = Cell(pores[i].Target.Position);
                    for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        var key = c+new Vector2Int(x,y);
                        if (!grid.TryGetValue(key,out var list)) grid.Add(key,list = new List<int>());
                        list.Add(i);
                    }
                }
                // Nearest accepts only points within 2 mm. Keep a 1 mm margin on
                // each side so the box never decides a borderline distance.
                bounds.Expand(.006f);
                min = bounds.min;
                max = bounds.max;
            }

            int Nearest(Vector3 point, out float distance)
            {
                int slot = -1;
                distance = .002f*.002f;
                if (point.x < min.x || point.x > max.x || point.y < min.y || point.y > max.y ||
                    point.z < min.z || point.z > max.z) return slot;
                if (!grid.TryGetValue(Cell(point),out var candidates)) return slot;
                foreach (int i in candidates)
                {
                    float d = (point-pores[i].Target.Position).sqrMagnitude;
                    if (d >= distance) continue;
                    distance = d;
                    slot = i;
                }
                return slot;
            }

            // Face02 measured ~280k vertices before dense placement and ~1.6k more
            // per 01. Reserve only within the measured range. Lists can still grow
            // for wider openings, other exports or more sites without changing Split.
            int capacity = source.vertexCount;
            if (fieldSites > 0) capacity = 3*capacity + 1600*Mathf.Min(fieldSites,600);
            var light = new List<Color32>(capacity);
            for (int i = meshHash.Length; i < visibility.Length; i += 4)
                light.Add(new Color32(visibility[i], visibility[i+1], visibility[i+2], visibility[i+3]));
            var v = new List<Vector3>(capacity);
            var n = new List<Vector3>(capacity);
            var uv = new List<Vector2>(capacity);
            var tangents = new List<Vector4>(capacity);
            source.GetVertices(v);
            source.GetNormals(n);
            source.GetUVs(0,uv);
            source.GetTangents(tangents);
            var midpoints = new Dictionary<(int, int), int>(capacity-source.vertexCount);
            var original = source.triangles;
            var triangles = new List<int>(fieldSites > 0 ? 6*capacity : original.Length*2);
            for (int i = 0; i < original.Length; i += 3)
                Split(original[i], original[i + 1], original[i + 2]);

            // Store the elliptical, slightly asymmetric radial profile and its
            // gradient in UV1. No texture seams are welded across the surface.
            // SkinField assigns rest positions to UV1 before the mesh can be shown.
            // Only standalone render meshes consume this radial profile.
            var profile = fieldSites > 0 ? System.Array.Empty<Vector4>() : new Vector4[v.Count];
            for (int i = 0; i < profile.Length; i++)
            {
                int first = dense ? Nearest(v[i],out _) : 0;
                if (first < 0) continue;
                for (int j = first; j < (dense ? first+1 : pores.Length); j++)
                {
                    var pore = pores[j];
                    var d = (v[i] - pore.Target.Position) * 1000;
                    if (d.sqrMagnitude > 2.25f || Vector3.Dot(n[i], pore.Target.Normal) < .7f) continue;
                    var right = Vector3.Cross(pore.Target.Normal,Vector3.up).normalized;
                    var up = Vector3.Cross(right,pore.Target.Normal);
                    float x = Vector3.Dot(d, right), y = Vector3.Dot(d, up);
                    float r = Radius(x, y);
                    const float h = .001f;
                    profile[i] = new Vector4((Radius(x+h, y)-Radius(x-h, y))/(2*h),
                        (Radius(x, y+h)-Radius(x, y-h))/(2*h), r, j+1);
                    break;

                    float Radius(float a, float b)
                    {
                        if (dense)
                        {
                            float c = Vector3.Dot(right,pore.Right), s = Vector3.Dot(up,pore.Right);
                            (a,b) = (a*c + b*s,b*c - a*s);
                        }
                        b /= .91f;
                        float angle = Mathf.Atan2(b, a);
                        return Mathf.Sqrt(a*a + b*b) / (pore.RadiusMm * .965f *
                            (1 + .038f * Mathf.Sin(3 * angle + pore.Target.Id * 2.3f)));
                    }
                }
            }

            var mesh = new Mesh();
            try
            {
                mesh.name = "Nose • local refinement";
                mesh.indexFormat = v.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.SetVertices(v);
                mesh.SetNormals(n);
                mesh.SetTangents(tangents);
                mesh.SetColors(light);
                mesh.SetUVs(0, uv);
                if (profile.Length != 0) mesh.SetUVs(1, profile);
                mesh.SetTriangles(triangles, 0);
                var bounds = mesh.bounds;
                bounds.Expand(.006f);
                mesh.bounds = bounds;
                return mesh;
            }
            catch
            {
                LoopView.Free(mesh);
                throw;
            }

            float Edge(int a, int b)
            {
                float sq = (v[a] - v[b]).sqrMagnitude;
                var mid = (v[a] + v[b]) * .5f;
                if (dense)
                {
                    float minimum = portrait ? .000048f : .000115f;
                    if (sq < minimum*minimum) return 0;
                    int slot = Nearest(mid,out float nearest);
                    // Resolve the steep Hermite wall through its outer lip even
                    // at 7.6 mm. Use the same pore refinement in both face modes.
                    // Keep the falloff continuous through the old 0.68 mm
                    // boundary. A hard jump to the coarser opening limit
                    // could bisect alternate edges of a 06 lip indefinitely.
                    if (portrait && slot >= 0)
                    {
                        float lip = minimum+Mathf.Max(0,Mathf.Sqrt(nearest)-.00051f)*.40f;
                        if (sq > lip*lip) return sq;
                    }
                    // In face mode refine the actual contact region, not every edge
                    // on the back of the head. Depend only on endpoints, including
                    // at UV splits. The ramps bound the change in edge length.
                    if (local)
                    {
                        float outside = Mathf.Max(Mathf.Abs(mid.x) - .063f,
                            Mathf.Max(Mathf.Abs(mid.y - .005f) - .023f, mid.z - .037f));
                        float contact = .00048f + Mathf.Max(0, outside) * .65f;
                        // The original face strip ends above the jaw. Keep the
                        // two 1 mm crest flanks resolved even on a bare profile.
                        if (tools)
                        {
                            float jaw = Mathf.Max(Mathf.Abs(Mathf.Abs(mid.x)-.032f)-.014f,
                                Mathf.Max(Mathf.Abs(mid.y+.038f)-.014f,mid.z-.026f));
                            contact = Mathf.Min(contact,.00032f+Mathf.Max(0,jaw)*.65f);
                        }
                        float opening = slot < 0 ? float.PositiveInfinity :
                            .000115f + Mathf.Max(0, Mathf.Sqrt(nearest) - .00042f) * .55f;
                        float length = Mathf.Min(contact, opening);
                        return sq > length * length ? sq : 0;
                    }
                    // Continuous falloff prevents alternating splits of a
                    // sliver straddling a sudden change in target edge size.
                    float limit = Mathf.Max(.000115f,.000115f+(Mathf.Sqrt(nearest)-.00042f)*.55f);
                    return sq > limit*limit ? sq : 0;
                }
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
