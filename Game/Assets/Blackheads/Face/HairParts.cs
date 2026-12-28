using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    // The owner supplies a mesh per key. Only the scratch buffers are shared,
    // on Unity's main thread. A change of LOD leaves every ring centre intact.
    internal static class HairParts
    {
        const int Segments = 32;
        const float Tau = 2 * Mathf.PI;
        static readonly List<Vector3> vertices = new(), normals = new();
        static readonly List<Color> colors = new();
        static readonly List<int> indices = new();
        static readonly Vector3[] curve = new Vector3[Segments + 1];

        internal static void Build(Mesh mesh, in SkinSite site, in PartState part,
            bool splitBefore, bool splitAfter)
        {
            vertices.Clear();
            normals.Clear();
            colors.Clear();
            indices.Clear();
            int sides = site.LowDetail ? 6 : 8;
            float radius = (float)site.Data.strandRadiusM;
            if (site.Kind == 7)
            {
                Arch(site, part, curve);
                Tube(Segments, sides, radius, new Color(.042f, .018f, .011f, .57f));
            }
            else
            {
                var group = site.Shape.Groups[part.Key.Part];
                double start = 0;
                for (int i = 0; i < part.Key.Part; i++) start += site.Shape.Groups[i].Share;
                float travel = (float)(group.DepthM * part.Path);
                float outer = (float)site.Data.mouthDiameterM * .5f;
                for (int i = 0; i < group.Indices.Count; ++i)
                {
                    int strand = group.Indices[i];
                    float free = (float)(site.Shape.LengthsM[strand] - group.DepthM);
                    if (free + travel <= 0) continue;
                    float angle = Tau * (float)(start + group.Share * (i + .5) / group.Indices.Count);
                    int last = Strand(angle, outer, free, travel, strand);
                    float warmth = .75f + .23f * Mathf.Cos(4.2f * strand);
                    Tube(last, sides, radius, new Color(.092f * warmth, .041f * warmth, .020f * warmth, .42f));
                }

                // Parts are in linear order. A split in a two-sector ring opens
                // both interfaces. Never draw internal end faces on an intact fan.
                bool pair = site.Shape.Groups.Count == 2 && (splitBefore || splitAfter);
                Sheath(Tau * (float)start, Tau * (float)(start + group.Share), outer,
                    travel, splitBefore || pair, splitAfter || pair, site.LowDetail);
            }
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
        }

        internal static float TipHeight(in SkinSite site, in PartState part) =>
            part.EndBM < site.Shape.HiddenBM ? (float)site.Data.heightM : .000045f;

        // Solve for the actual polyline length, not the Bezier control polygon
        // or the chord. B holds until the tip has emerged. Only A remains then.
        internal static void Arch(in SkinSite site, in PartState part, Vector3[] points)
        {
            float a = (float)part.EndAM;
            var end = new Vector3((float)site.Data.spanM + .6f * a, 0, TipHeight(site, part) + .9f * a);
            float visible = (float)site.Shape.VisibleHairM(part);
            float lo = 0, hi = visible;
            for (int i = 0; i <= Segments; ++i)
            {
                float t = (float)i / Segments;
                points[i] = end * t;
                points[i].y = .00012f * Mathf.Sin(Mathf.PI * t) * (1.12f - .24f * t);
            }
            points[Segments] = end;
            for (int pass = 0; pass < 22; pass++)
            {
                float height = (lo + hi) * .5f;
                float length = 0;
                for (int i = 1; i <= Segments; ++i)
                {
                    points[i].z = end.z * i / Segments + height * (points[i].y / .00012f);
                    length += (points[i] - points[i-1]).magnitude;
                }
                if (length < visible) lo = height;
                else hi = height;
            }
        }

        // The extracted length stays parallel inside the sheath. Each additional
        // link has unit tangent and a fixed length, including the last short link.
        static int Strand(float angle, float outer, float free, float travel, int strand)
        {
            Vector3 radial = new(Mathf.Cos(angle), Mathf.Sin(angle), 0);
            int last = 0;
            curve[0] = radial * (.75f * outer);
            if (travel > 0) curve[++last] = curve[0] + Vector3.forward * travel;
            int links = Mathf.Min(Segments - 1, Mathf.CeilToInt(free / .0001f - 1e-5f));
            for (int j = 0; j < links; ++j)
            {
                float length = j == links-1 ? free : Mathf.Min(.0001f, free);
                float spread = .22f + .073f * Mathf.Min(j, 5) * (1 + .26f * Mathf.Sin(2.4f * strand));
                var direction = spread * radial + Mathf.Sqrt(1 - spread * spread) * Vector3.forward;
                curve[last + 1] = curve[last] + direction * length;
                last++;
                free -= length;
            }
            return last;
        }

        static void Vertex(Vector3 p, Vector3 n, Color c)
        {
            vertices.Add(p);
            normals.Add(n);
            colors.Add(c);
        }

        static void Quad(int a, int b, int c, int d)
        {
            indices.Add(a); indices.Add(b); indices.Add(c);
            indices.Add(a); indices.Add(c); indices.Add(d);
        }

        // Use the previous transverse axis to avoid flipping a near-vertical
        // section. Normalise in mm since Unity treats very short vectors as zero.
        static void Tube(int last, int sides, float radius, Color pigment)
        {
            int first = vertices.Count;
            var right = Vector3.up;
            for (int i = 0; i <= last; ++i)
            {
                Vector3 tangent = ((curve[Mathf.Min(i+1, last)] - curve[Mathf.Max(0, i-1)]) * 1000).normalized;
                right = Vector3.ProjectOnPlane(right, tangent).normalized;
                var up = Vector3.Cross(tangent, right);
                float r = radius * (1 - .63f * PoreMotion.Ease(.66f, 1, (float)i / last));
                for (int j = 0; j < sides; ++j)
                {
                    float angle = Tau * j / sides;
                    var n = Mathf.Cos(angle) * right + Mathf.Sin(angle) * up;
                    Vertex(curve[i] + r * n, n, pigment);
                    if (i == 0) continue;
                    int a = first + (i-1) * sides + j;
                    int b = j+1 < sides ? a+1 : a+1-sides;
                    Quad(a, b, b+sides, a+sides);
                }
            }
            Cap(first, curve[0], curve[0] - curve[1], true);
            Cap(first + last*sides, curve[last], curve[last] - curve[last-1], false);

            void Cap(int from, Vector3 centre, Vector3 direction, bool reverse)
            {
                int start = vertices.Count;
                var n = (direction * 1000).normalized;
                Vertex(centre, n, pigment);
                for (int j = 0; j < sides; ++j)
                {
                    Vertex(vertices[from+j], n, pigment);
                    int a = start + 1 + j, b = start + 1 + (j+1) % sides;
                    indices.Add(start);
                    indices.Add(reverse ? b : a);
                    indices.Add(reverse ? a : b);
                }
            }
        }

        // An open-centred band of keratin, never a wax cap. The same angle is
        // used on shared boundaries until the ledger records a permanent seam.
        static void Sheath(float start, float end, float radius, float travel,
            bool splitBefore, bool splitAfter, bool lowDetail)
        {
            float gap = Mathf.Min(.044f, .12f * (end - start));
            if (splitBefore) start += gap;
            if (splitAfter) end -= gap;
            int steps = Mathf.Max(3, Mathf.CeilToInt((end-start) / Tau * (lowDetail ? 20 : 40)));
            int first = vertices.Count;
            var keratin = new Color(.37f, .224f, .108f, .17f);
            for (int i = 0; i <= steps; i++)
            {
                float angle = Mathf.Lerp(start, end, (float)i / steps);
                Vector3 radial = new(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                Vector3 outer = radius * radial, inner = .87f * outer;
                Vector3 bottom = Vector3.forward * Mathf.Min(0, travel - .00005f);
                Vector3 top = Vector3.forward * (.000021f + .91f * travel + .000007f * Mathf.Cos(3 * angle));
                Vertex(outer + bottom, radial, keratin);
                Vertex(outer + top, radial, keratin);
                Vertex(outer + top, Vector3.forward, keratin);
                Vertex(inner + top, Vector3.forward, keratin);
                Vertex(inner + top, -radial, keratin);
                Vertex(inner + bottom, -radial, keratin);
                Vertex(inner + bottom, Vector3.back, keratin);
                Vertex(outer + bottom, Vector3.back, keratin);
                if (i == 0) continue;
                for (int j = first + 8*(i-1); j < first + 8*i; j+=2)
                    Quad(j, j+8, j+9, j+1);
            }
            if (splitBefore) Edge(first, -1);
            if (splitAfter) Edge(first + 8*steps, 1);

            void Edge(int from, int sign)
            {
                var normal = sign * Vector3.Cross(Vector3.forward, normals[from]);
                int j = vertices.Count;
                for (int i = 0; i < 4; i++) Vertex(vertices[from + i*2], normal, keratin);
                if (sign < 0) Quad(j, j+1, j+2, j+3);
                else Quad(j, j+3, j+2, j+1);
            }
        }
    }
}
