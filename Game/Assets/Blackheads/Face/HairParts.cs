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

    internal static class SkinRelief
    {
        // The contour under the exiting body, before the common tool indentation.
        internal static float ExitM(in SkinSite site, in PartState part)
        {
            float height = (float)site.Data.heightM;
            float left = Mathf.Clamp01(1 - (float)part.Volume);
            return site.Kind switch
            {
                2 => height * left,
                3 => height * Mathf.Pow(left, .65f),
                5 => height * (1 - .55f * (float)part.Path),
                _ => 0
            };
        }
    }

    // One profile in the tangent frame of a rest anchor, including when a
    // persistent hollow and an active filling have the same site identifier.
    internal sealed class SkinPatch
    {
        readonly SkinSite site, hollow;
        readonly int siteIndex, hollowIndex;
        readonly Vector3[] arch;
        readonly bool[] linked;
        PartState part;
        float pressure, stretch, flatten, retained, tipX;
        Vector3 projection;
        float contactRadius, bodyRadius, coverage, aspect;
        bool ready;
        internal readonly float Range;
        internal readonly List<int> Vertices = new(), Fibres = new();
        internal Vector3 Normal => site.Normal;

        internal SkinPatch(SkinSite[] sites, int index, int pore)
        {
            site = sites[siteIndex = index];
            hollowIndex = pore;
            hollow = pore < 0 ? null : sites[pore];
            float radius = Mathf.Max((float)site.Data.radiusM, (float)(hollow?.Data.radiusM ?? 0));
            Range = radius * 1.4f;
            if (site.Kind is 1 or 2 or 3 or 4 or 5 or 9)
                Range = Mathf.Max(Range, .0014f + (float)site.Data.exitM);
            if (site.Kind == 7)
            {
                arch = new Vector3[33];
                Range = Mathf.Max(Range, (float)site.Data.spanM + .0013f);
            }
            if (site.Kind == 8) linked = new bool[site.Shape.Groups.Count];
        }

        internal bool Bind(in Snapshot snapshot, SurfacePose[] poses)
        {
            var pose = poses == null ? site.Pose : poses[siteIndex];
            float load = (float)pose.Pressure, relief = (float)pose.Relief;
            float hollowLoad = hollow == null ? 0 :
                (float)(poses == null ? hollow.Pose : poses[hollowIndex]).Pressure;
            bool changed = !ready || pressure != load || stretch != relief || flatten != hollowLoad;
            (pressure, stretch, flatten) = (load, relief, hollowLoad);
            if (site.Active)
            {
                retained = 0;
                for (int i = 0; i < snapshot.Parts.Count; i++)
                {
                    var p = snapshot.Parts[i];
                    if (p.Key.Run != snapshot.Run || p.Key.Id != site.Id) continue;
                    if (p.Key.Part == 0)
                    {
                        changed |= p.Path != part.Path || p.Volume != part.Volume || p.Neck != part.Neck ||
                            p.EndAM != part.EndAM || p.EndBM != part.EndBM || p.Linked != part.Linked ||
                            p.AccessB != part.AccessB || p.Preload != part.Preload || p.Bend != part.Bend;
                        part = p;
                    }
                    if (linked == null) break;
                    int group = p.Key.Part;
                    changed |= linked[group] != p.Linked;
                    linked[group] = p.Linked;
                    if (p.Linked) retained += (float)site.Shape.Groups[group].Share;
                }
            }
            if (!changed) return false;
            ready = true;
            ProjectBody();
            if (site.Kind == 7 && part.Linked) HairParts.Arch(site, part, arch);
            if (site.Kind == 10 && site.Active && part.Linked)
            {
                float length = (float)(site.Data.lengthM * part.Path);
                float rise = (float)site.Data.heightM * (1 - pressure);
                float lo = 0, hi = Mathf.PI * .5f;
                for (int j = 0; j < 16; ++j)
                {
                    float a = (lo + hi) * .5f;
                    if (length * (1 - Mathf.Cos(a)) < a * rise) lo = a;
                    else hi = a;
                }
                tipX = length * (1 - Mathf.Sin(hi) / hi) - .5f * (float)site.Data.lengthM;
            }
            return true;
        }

        // Project the visible section toward +Right,+Down, away from the
        // studio key. Keep a narrower contact at the root of a lifted body.
        // This is prepared once per pose, never on a hidden carrier.
        void ProjectBody()
        {
            coverage = 0;
            if (!site.Active || !part.Linked || part.Path <= 0) return;
            var data = site.Data;
            float path = (float)part.Path;
            float height;
            float bendX = 0, bendY = 0;
            aspect = 1;
            switch (site.Kind)
            {
                case 1:
                    height = (float)(data.depthM * part.Volume) * .68f;
                    bodyRadius = .5f * (float)data.mouthDiameterM;
                    contactRadius = bodyRadius * (1 - .5f * path);
                    break;
                case 2:
                case 3:
                case 4:
                    bool grain = site.Kind == 4;
                    float full = grain ? data.semiAxesM.x : site.Kind == 3 ? .00065f : .00042f;
                    aspect = grain ? data.semiAxesM.y/full : site.Kind == 3 ? .81f : .87f;
                    height = (grain ? 2 * data.semiAxesM.z : (float)data.depthM) * path * .6f;
                    contactRadius = full * 2 * Mathf.Sqrt(path*(1-path));
                    bodyRadius = path < .5f ? contactRadius : full;
                    break;
                case 5:
                    bodyRadius = Mathf.Pow((float)(data.volumeM3*part.Volume)*.75f/Mathf.PI, 1f/3);
                    height = (float)data.bridgeLengthM * Mathf.Pow(path, 1f/3) + bodyRadius;
                    contactRadius = .000225f * Mathf.Pow(path, 1f/3) * Mathf.Sqrt(1-(float)part.Neck);
                    break;
                case 9:
                    bodyRadius = (float)site.Shape.BodyRadiusM(part);
                    contactRadius = path < 1 ? bodyRadius * (float)site.Shape.BaseRatio : (float)part.NeckRadiusM;
                    // The widest section is halfway along the bent filament.
                    var bend = new Vector3(part.Bend.X, part.Bend.Y, part.Bend.Z);
                    bendX = Vector3.Dot(bend, site.Right) * .25f;
                    bendY = Vector3.Dot(bend, site.Down) * .25f;
                    height = .5f * path * (float)site.Shape.LengthM;
                    break;
                default: return;
            }
            projection = new Vector3(.45f*height + bendX, .65f*height + bendY, height);
            coverage = .74f * PoreMotion.Ease(0, .00011f, height);
        }

        float BodyShadow(Vector3 d)
        {
            float t = Mathf.Clamp01((d.x*projection.x + d.y*projection.y) /
                Mathf.Max(1e-14f, Sq(projection.x) + Sq(projection.y)));
            float h = t * projection.z;
            float width = .00009f + 1.85f * Mathf.Lerp(contactRadius, bodyRadius, t) + .38f*h;
            float mask = Oval(d.x - projection.x*t, d.y - projection.y*t, width, aspect);
            return coverage * mask / (1 + 1100*h);
        }

        internal Vector3 Local(Vector3 point)
        {
            var d = point - site.Position;
            return new Vector3(Vector3.Dot(d, site.Right), Vector3.Dot(d, site.Down), Vector3.Dot(d, site.Normal));
        }

        static float Sq(float x) => x*x;
        static float Bowl(float r2) => Sq(Mathf.Max(0, 1 - r2));
        static float Oval(float x, float y, float radius, float aspect = 1) =>
            Bowl((x*x + Sq(y/aspect)) / (radius*radius));

        internal void Evaluate(Vector3 point, ref Vector3 position, ref Vector3 normal,
            ref Vector4 tint, ref Vector4 surface)
        {
            var d = Local(point);
            const float dx = .000008f;
            float h = Height(d.x, d.y, d.z, out var color, out var finish);
            float slopeX = Height(d.x+dx, d.y, d.z, out _, out _) - Height(d.x-dx, d.y, d.z, out _, out _);
            float slopeY = Height(d.x, d.y+dx, d.z, out _, out _) - Height(d.x, d.y-dx, d.z, out _, out _);
            position += h * Normal;
            normal -= (slopeX * site.Right + slopeY * site.Down) / (2 * dx);
            if (coverage > 0) finish.z = Mathf.Max(finish.z, BodyShadow(d));
            if (site.Kind == 7 && part.Linked) finish.z = ArcShadow(d);
            tint = Vector4.Max(tint, color);
            surface = Vector4.Max(surface, finish);
        }

        internal Vector3 Displacement(Vector3 point)
        {
            var d = Local(point);
            return Normal * Height(d.x, d.y, d.z, out _, out _);
        }

        // All lengths are metres. The render mesh carries the large profile.
        // uv2 = stable pigment, pressure-sensitive redness, buried tip, light fill.
        // uv3 = warm wall, replaced microdetail, contact shadow, coat loss.
        float Height(float x, float y, float z, out Vector4 tint, out Vector4 surface)
        {
            tint = surface = default;
            var data = site.Data;
            float radius = (float)data.radiusM;
            float depth = (float)data.wallDepthM;
            float path = (float)part.Path;
            bool held = site.Active && part.Linked;
            float exit = SkinRelief.ExitM(site, part);
            switch (site.Kind)
            {
                case 2:
                case 3:
                {
                    bool large = site.Kind == 3;
                    float dome = Oval(x, y, radius, large ? .89f : .94f);
                    float centre = Oval(x, y, radius * .57f, .8f);
                    // B splits just the upper cover into two arcs. It cannot
                    // lower the dome or reveal mass before actual travel.
                    float split = held && part.AccessB ?
                        Oval(x, y, .46f * radius, .11f) * PoreMotion.Ease(.01f, .12f, Mathf.Abs(x)/radius) : 0;
                    tint.w = .37f * centre * (1 - (float)part.Volume);
                    surface.z = .57f * split;
                    surface.w = .23f * dome;
                    if (!held) return -depth * Oval(x, y, radius*.34f, .38f);
                    if (path <= 0) return exit * dome;
                    float width = 2 * Mathf.Sqrt(path * (1 - path)) * (large ? .00065f : .00042f);
                    float mouth = Oval(x, y, width + .000055f, large ? .81f : .87f);
                    surface.x = mouth * .5f;
                    surface.y = mouth;
                    surface.z += .22f * mouth;
                    return exit * dome - mouth * depth;
                }
                case 4:
                {
                    if (site.Active && !held) return -depth * Oval(x, y, radius * .36f, .74f);
                    var axes = data.semiAxesM;
                    float centre = Oval(x, y, .84f * radius, .73f);
                    float exposed = PoreMotion.Ease(0, depth, 2 * axes.z * path);
                    tint.w = .97f * centre * (1 - exposed);
                    surface.w = .54f * centre * (1 - exposed);
                    if (path <= 0)
                    {
                        // Lower the cover during preload, while the grain is still hidden.
                        float load = held ? PoreMotion.Ease(0, (float)site.Shape.Delay, (float)part.Preload) : 0;
                        return Oval(x, y, radius, .82f) * (float)data.heightM * (1 - load);
                    }
                    // The rigid grain crosses z=0. Clear its entire current section,
                    // even if the load falls to zero mid-stroke on a curved cheek.
                    float edge = axes.x * 2 * Mathf.Sqrt(path * (1 - path));
                    float margin2 = Sq(edge + .00006f);
                    float r2 = x*x + Sq(y * axes.x / axes.y);
                    float plane = 1 - PoreMotion.Ease(Sq(edge), margin2, r2);
                    float inner = exposed * Bowl(r2 / margin2);
                    surface.y = inner;
                    surface.z = .26f * inner;
                    return -z * plane - depth * inner;
                }
                case 5:
                {
                    float hill = Oval(x, y, radius, .91f);
                    float lens = Oval(x, y, .00045f, .95f);
                    tint.y = .82f * hill;
                    tint.w = lens * (1 - path);
                    surface.z = held ? .24f * lens * path * (1 - (float)part.Neck) : 0;
                    surface.w = .29f * hill;
                    return hill * exit;
                }
                case 6:
                {
                    float r = Mathf.Sqrt(x*x + Sq(y/.86f)) / radius;
                    float edge = PoreMotion.Ease(.56f, .83f, r);
                    float inside = 1 - edge;
                    float lip = edge * (1 - PoreMotion.Ease(.83f, 1, r));
                    surface.x = .86f * inside;
                    surface.y = inside;
                    surface.z = inside * (held ? .19f : .08f);
                    return (float)data.heightM * lip - depth * inside * (1 - .45f * r*r);
                }
                case 7:
                {
                    float bx = x - (float)data.spanM;
                    float mark = Oval(bx, y, .001f, .78f);
                    tint.y = .46f * mark;
                    float hidden = (float)(site.Shape.HiddenBM - part.EndBM);
                    if (hidden > 0 && held)
                    {
                        float t = Mathf.Clamp01(bx / hidden);
                        tint.z = (1 - t*.87f) * Oval(bx - t*hidden, y + .14f * bx, .000072f + t * .000051f);
                    }
                    float root = Oval(x, y, .00018f, .88f);
                    surface.w = .24f * root;
                    return mark * (HairParts.TipHeight(site, part) - z) - (held ? 0 : depth * root);
                }
                case 10:
                {
                    float length = (float)data.lengthM, width = (float)data.widthM;
                    if (!site.Active)
                    {
                        surface.w = (.6f - pressure*.24f) * Oval(x, y, length*.5f, width/length);
                        return 0;
                    }
                    if (!held) return 0;
                    float front = (path - .5f) * length;
                    float u = (x - tipX) / Mathf.Max(front - tipX, .000001f);
                    if (u > 0 && u < 1)
                    {
                        // Clearance falls quadratically towards the attached
                        // edge. Only the free corner casts a soft lateral fringe.
                        float lift = (float)data.heightM * (1-pressure) * Sq(1-u);
                        float span = width * Mathf.Lerp(.25f, .5f, u) + .0001f + .6f*lift;
                        surface.z = .74f * Bowl(Sq((y-.95f*lift)/span)) * (1-pressure)
                            * PoreMotion.Ease(0, .09f, u) * (1-PoreMotion.Ease(.48f,1,u));
                    }
                    return 0;
                }
                case 12:
                {
                    // Masks stay in rest space, independent of the stretch term.
                    tint.x = .67f * Oval(x, y, radius, .72f);
                    tint.y = .78f * Oval(x-.09f*radius, y+.1f*radius, radius, .78f) * (1-.62f*pressure);
                    return site.Flat ? 0 : (float)data.heightM * Oval(x, y, radius, .76f) * (1-.48f*stretch);
                }
            }

            // 01, 08 and 09 use the permanent 11 profile if present. Its radius
            // and depth survive changes of owner. There is only one cavity.
            if (hollow != null)
            {
                radius = (float)hollow.Data.radiusM;
                depth = (float)hollow.Data.wallDepthM * (1-.52f*flatten);
            }
            else if (site.Kind == 1)
            {
                depth *= held ? .08f + .92f * (float)part.Volume : .087f;
            }
            float bowl = Oval(x, y, radius, .93f);
            float fillHeight = 0;
            // A warm inner slope belongs to the persistent wall. Removing the
            // bundle or filament removes its shadow, not this skin response.
            if (hollow != null) surface.x = .14f * (1-.52f*flatten) * bowl;
            surface.w = .68f * bowl;
            if (site.Kind == 1)
            {
                surface.x = Mathf.Max(surface.x, (held ? .44f * path : .57f) * bowl);
                surface.y = held ? bowl : 0;
                surface.z = held ? .33f * bowl : 0;
            }
            if (site.Kind == 8 && retained > 0)
            {
                bool covered = CoveredSector(x, y);
                float shade = Oval(x, y, (float)data.mouthDiameterM * .66f);
                surface.z = covered ? .57f * shade : 0;
                surface.y = covered ? shade : 0;
                if (covered)
                    fillHeight = 1 - PoreMotion.Ease(.52f, .71f, Mathf.Sqrt(x*x+y*y)/(float)data.mouthDiameterM);
            }
            if (site.Kind == 9)
            {
                float centre = Oval(x, y, (float)data.mouthDiameterM * .5f, .89f);
                tint.w = centre * (held ? .41f * (1 - path) : .22f) * (1 - .31f * pressure);
                surface.z = held ? centre * .24f * path : 0;
                if (held) fillHeight = 1 - PoreMotion.Ease(.39f, .64f, Mathf.Sqrt(x*x+y*y)/(float)data.mouthDiameterM);
            }
            return Mathf.Lerp(-depth*bowl, -z, fillHeight);
        }

        // A whole fuzzy strand fades together. Its root can be outside an
        // opening even when the middle of its second segment crosses the rim.
        internal bool TemporaryCover => site.Kind == 10;

        internal float Coverage(Vector3 a, Vector3 b)
        {
            if (site.Kind is 11 or 12 || (TemporaryCover && (!site.Active || (ready && !part.Linked)))) return 1;
            float radius = site.Kind == 7 ? .0001f :
                site.Kind == 10 ? (float)site.Data.widthM * .5f : (float)site.Data.radiusM;
            float start = site.Kind == 10 ? (float)site.Data.lengthM * -.5f + radius : 0;
            float end = site.Kind == 7 ? (float)site.Data.spanM : -start;
            var d = b - a;
            // End points against the other segment, plus their 2D crossing.
            float clearance = Mathf.Min(ToAxis(a), ToAxis(b));
            clearance = Mathf.Min(clearance, Mathf.Min(ToPoint(start), ToPoint(end)));
            if (Mathf.Abs(d.y) > 1e-10f)
            {
                float t = -a.y/d.y;
                if (t > 0 && t < 1) clearance = Mathf.Min(clearance, ToAxis(a+t*d));
            }
            return PoreMotion.Ease(radius, radius + .00014f, Mathf.Sqrt(clearance));

            float ToPoint(float x)
            {
                var v = new Vector3(x,0,0) - a;
                return (v - d * Mathf.Clamp01(Vector3.Dot(v,d) / Mathf.Max(d.sqrMagnitude, 1e-14f))).sqrMagnitude;
            }
            float ToAxis(Vector3 p) => Sq(p.y) + Sq(p.z) + Sq(p.x-Mathf.Clamp(p.x, start, end));
        }

        bool CoveredSector(float x, float y)
        {
            float angle = Mathf.Atan2(y, x) / (2 * Mathf.PI);
            if (angle < 0) angle += 1;
            double end = 0;
            for (int i = 0; i < linked.Length; ++i)
            {
                end += site.Shape.Groups[i].Share;
                if (angle < end) return linked[i];
            }
            return false;
        }

        float ArcShadow(Vector3 point)
        {
            float value = 0;
            for (int i = 1; i < arch.Length; i++)
            {
                var a = arch[i-1];
                var edge = arch[i] - a;
                float t = Mathf.Clamp01(Vector3.Dot(new Vector3(point.x-a.x, point.y-a.y, 0), edge)
                    / Mathf.Max(1e-14f, Sq(edge.x) + Sq(edge.y)));
                var p = a + edge*t;
                float h = Mathf.Max(0, p.z);
                float r = .00009f + h*.41f;
                float falloff = Bowl((Sq(point.x - p.x - h*.23f) + Sq(point.y - p.y - h*.26f)) / (r*r));
                value = Mathf.Max(value, .54f * falloff / (1 + 5400*h));
            }
            return value;
        }
    }

    // Owns only the render copy supplied by SkinParts and a private copy of
    // Vellus. Rest positions, original UVs, the collider and snapshots are read-only.
    internal sealed class SkinField : IDisposable
    {
        readonly Mesh display, sourceFibres, fuzz;
        readonly MeshFilter fibres;
        readonly Material skin, hair;
        readonly float previousSkin, previousHair;
        readonly Vector3[] rest, baseNormals, positions, normals, hairRest, hairPoints;
        readonly Vector4[] tint, finish;
        readonly Vector2[] hairUv;
        readonly List<int> flakeStrands = new();
        readonly List<SkinPatch> patches = new();
        readonly HashSet<int> affected = new(), strands = new();
        internal Vector3[] RestPoints => rest;
        internal int PatchCount => patches.Count;

        internal SkinField(Mesh display, MeshFilter fibres, Material skin, Material hair, SkinSite[] sites)
        {
            this.display = display;
            this.fibres = fibres;
            this.skin = skin;
            this.hair = hair;
            var anchors = new Dictionary<int, (int site, int hollow)>();
            for (int i = 0; i < sites.Length; ++i)
            {
                var s = sites[i];
                if (!anchors.TryGetValue(s.Site, out var item)) item = (i,-1);
                if (s.Kind == 11) item.hollow = i;
                else if (s.Active || !sites[item.site].Active) item.site = i;
                anchors[s.Site] = item;
            }
            foreach (var item in anchors.Values) patches.Add(new SkinPatch(sites, item.site, item.hollow));

            rest = display.vertices;
            baseNormals = display.normals;
            positions = (Vector3[])rest.Clone();
            normals = (Vector3[])baseNormals.Clone();
            tint = new Vector4[rest.Length];
            finish = new Vector4[rest.Length];
            // Pressure is sampled at the original position, along the original
            // normal. Replace the legacy UV1 slot only on the F3 render copy.
            display.SetUVs(1, rest);
            display.SetUVs(4, baseNormals);
            for (int i = 0; i < rest.Length; ++i)
            {
                foreach (var patch in patches)
                {
                    if (Vector3.Dot(baseNormals[i], patch.Normal) < .7f) continue;
                    var d = patch.Local(rest[i]);
                    if (Mathf.Abs(d.z) > .00018f + patch.Range * .22f ||
                        d.sqrMagnitude > patch.Range * patch.Range) continue;
                    patch.Vertices.Add(i);
                    affected.Add(i);
                }
            }

            previousSkin = skin.GetFloat("_Part");
            skin.SetFloat("_Part", 7);
            if (!fibres || !hair || !fibres.sharedMesh) return;
            previousHair = hair.GetFloat("_Part");
            sourceFibres = fibres.sharedMesh;
            fuzz = UnityEngine.Object.Instantiate(sourceFibres);
            hairRest = fuzz.vertices;
            hairPoints = (Vector3[])hairRest.Clone();
            var roots = new Vector3[hairRest.Length];
            hairUv = fuzz.uv;
            // FacialHair.Install stores three ascending pairs per tapered strip.
            for (int i = 0; i < hairRest.Length; i += 6)
            {
                UpdateStrip(i, true);
                for (int j = i; j < i+6; ++j) roots[j] = hairRest[i];
            }
            fuzz.uv = hairUv;
            fuzz.SetUVs(2, roots);
            fibres.sharedMesh = fuzz;
            hair.SetFloat("_Part", 7);
        }

        void UpdateStrip(int i, bool register)
        {
            float weight = 1;
            bool temporary = false;
            foreach (var patch in patches)
            {
                var a = patch.Local(hairRest[i]);
                var b = patch.Local(hairRest[i+2]);
                var c = patch.Local(hairRest[i+4]);
                float cover = Mathf.Min(patch.Coverage(a,b), patch.Coverage(b,c));
                weight = Mathf.Min(weight, cover);
                temporary |= patch.TemporaryCover && cover < 1;
                if (!register || a.sqrMagnitude > patch.Range * patch.Range) continue;
                patch.Fibres.Add(i);
                strands.Add(i);
            }
            if (register && temporary) flakeStrands.Add(i);
            for (int j = i; j < i+6; ++j) hairUv[j].y = weight;
        }

        internal void Restore(in Snapshot current, SurfacePose[] poses)
        {
            bool changed = false;
            foreach (var patch in patches) changed |= patch.Bind(current, poses);
            if (!changed) return;

            // Recompose overlapping edges from rest once, including at a UV
            // split. Never integrate over a previously displaced surface.
            foreach (int i in affected)
            {
                positions[i] = rest[i];
                normals[i] = baseNormals[i];
                tint[i] = finish[i] = default;
            }
            foreach (int i in strands)
                for (int j = i; j < i+6; ++j) hairPoints[j] = hairRest[j];
            foreach (var patch in patches)
            {
                foreach (int i in patch.Vertices)
                    patch.Evaluate(rest[i], ref positions[i], ref normals[i], ref tint[i], ref finish[i]);
                foreach (int i in patch.Fibres)
                {
                    Vector3 delta = patch.Displacement(hairRest[i]);
                    for (int j = i; j < i+6; ++j) hairPoints[j] += delta;
                }
            }
            foreach (int i in affected) normals[i] = normals[i].normalized;
            display.SetVertices(positions);
            display.SetNormals(normals);
            display.SetUVs(2, tint);
            display.SetUVs(3, finish);
            if (fuzz && strands.Count > 0) fuzz.SetVertices(hairPoints);
            if (fuzz && flakeStrands.Count > 0)
            {
                // Only reconsider the few strips a movable flake could mask.
                // A neighbouring permanent opening still takes precedence.
                foreach (int i in flakeStrands) UpdateStrip(i, false);
                fuzz.uv = hairUv;
            }
        }

        public void Dispose()
        {
            if (skin) skin.SetFloat("_Part", previousSkin);
            if (fuzz)
            {
                if (hair) hair.SetFloat("_Part", previousHair);
                if (fibres && fibres.sharedMesh == fuzz) fibres.sharedMesh = sourceFibres;
                LoopView.Free(fuzz);
            }
        }
    }
}
