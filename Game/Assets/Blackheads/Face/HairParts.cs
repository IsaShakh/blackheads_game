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
            bool splitBefore, bool splitAfter, float seamTravelM = -1f)
        {
            Prepare(site,part,splitBefore,splitAfter,seamTravelM,site.LowDetail);
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices, 0);
        }

        internal static void Occluder(SkinSite site,PartState part,bool before,bool after,float seam,
            List<Vector3> points,List<int> faces)
        {
            Prepare(site,part,before,after,seam,false);
            points.Clear();
            points.AddRange(vertices);
            faces.Clear();
            faces.AddRange(indices);
        }

        internal static bool TweezerSection(SkinSite site,PartState part,Vector3 centre,
            out Vector3 left,out Vector3 right)
        {
            left = right = default;
            if (site.Kind == 7)
            {
                Prepare(site,part,false,false,-1,false);
                return JawSlice.Cut(vertices,indices,curve[Segments/2],true,out left,out right);
            }
            if ((uint)part.Key.Part >= site.Shape.Groups.Count) return false;
            var group = site.Shape.Groups[part.Key.Part];
            if (group.Indices.Count < 2) return false;
            int index = group.Indices[1];
            if (site.Shape.LengthsM[index] < group.DepthM+site.Data.visibleM) return false;
            GripRing(site.Data,index,(float)(group.DepthM*part.Path),out left,out right);
            return ((left+right)*.5f-centre).sqrMagnitude < 1e-12f;
        }

        internal static bool MatchesGrip(ShapeData row,int index,Grip grip)
        {
            GripRing(row,index,0,out var left,out var right);
            var offset = grip.axis*(float)(grip.widthM*.5);
            return (left-(grip.center-offset)).sqrMagnitude < 1e-18f &&
                (right-(grip.center+offset)).sqrMagnitude < 1e-18f;
        }

        static void GripRing(ShapeData row,int index,float travel,out Vector3 left,out Vector3 right)
        {
            const int sides = 8;
            float free = (float)(row.lengthsM[index]-row.depthM);
            vertices.Clear();
            normals.Clear();
            colors.Clear();
            indices.Clear();
            BundleStrand(Angle(row,index),.5f*(float)row.mouthDiameterM,
                (float)row.strandRadiusM,free,travel,(float)row.depthM,index,true,sides);
            // Exactly two segments beyond the collar, on the second shaft of
            // this sector. A neighbour can never supply the opposite endpoint.
            int ring = (travel > 0 ? 3 : 2)*sides;
            left = vertices[ring+sides/2];
            right = vertices[ring];
        }

        // A change of owner count cannot relocate the exported fan.
        static float Angle(ShapeData row,int shaft) => Tau*((shaft+.5f)/row.lengthsM.Length);

        static void Prepare(in SkinSite site,in PartState part,bool splitBefore,bool splitAfter,float seamTravelM,bool compact)
        {
            vertices.Clear();
            normals.Clear();
            colors.Clear();
            indices.Clear();
            int sides = compact ? 6 : 8;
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
                    float angle = Angle(site.Data,strand);
                    bool grip = strand == site.Data.groups[0].indices[1] || strand == site.Data.groups[1].indices[1];
                    BundleStrand(angle, outer, radius, free, travel, (float)group.DepthM, strand, grip, sides);
                }

                // Parts are in linear order. A split in a two-sector ring opens
                // both interfaces. Never draw internal end faces on an intact fan.
                bool pair = site.Shape.Groups.Count == 2 && (splitBefore || splitAfter);
                BundleSheath((float)start, (float)(start + group.Share), outer, (float)group.DepthM,
                    travel, seamTravelM < 0 || pair ? travel : seamTravelM,
                    splitBefore || pair, splitAfter || pair, compact, site.Shape);
            }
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

        // The second hair of each sector carries the exported grip. Keep its
        // first 0.1 mm radial, with a pair of opposed vertices on the grip axis.
        static void BundleStrand(float angle, float outer, float radius, float free, float travel,
            float depth, int strand, bool grip, int sides)
        {
            Vector3 radial = new(Mathf.Cos(angle), Mathf.Sin(angle), 0);
            Vector3 across = new(-radial.y, radial.x, 0);
            float offset = outer * (grip ? .75f : .39f + .14f * Mathf.Cos(1.72f * strand));
            // Converge under the collar. The inclined segment still measures
            // exactly travel and terminates at the start of the exported fan.
            float lean = (offset - .21f * outer) / depth;
            var embedded = lean * radial + Mathf.Sqrt(1 - lean * lean) * Vector3.forward;
            int last = 0;
            curve[0] = radial * offset + travel * Vector3.forward;
            if (travel > 0)
            {
                // The shortest shaft emerges from a recess. Limit the taper
                // to its last 60 microns even when the full root is exposed.
                if (free == 0) curve[++last] = curve[0] - Mathf.Min(.00006f, travel*.5f) * embedded;
                curve[++last] = curve[0];
                curve[0] -= travel * embedded;
            }
            int collar = last;
            float turn = -.93f * Mathf.Sin(2.3f * strand + 2.4f);
            float bow = -.34f * Mathf.Cos(2.8f * strand + .85f);
            int steps = Mathf.Min(Segments - last, Mathf.CeilToInt(free / .00005f - 1e-5f));
            for (int i = 0; i < steps; ++i)
            {
                // Rotate only the azimuth, preserving each link's axial rise
                // and length from skin_shapes.bundle in both detail levels.
                float spread = .22f + .073f * Mathf.Min(i / 2, 5) * (1 + .26f * Mathf.Sin(2.4f * strand));
                float t = PoreMotion.Ease(grip ? 2 : 0, steps, i + .5f);
                float a = t * turn + 4 * t * (1 - t) * bow;
                var heading = Mathf.Cos(a) * radial + Mathf.Sin(a) * across;
                var direction = spread * heading + Mathf.Sqrt(1 - spread * spread) * Vector3.forward;
                curve[last + 1] = curve[last] + direction * (free / steps);
                last++;
            }

            int first = vertices.Count;
            float tone = .77f + .18f * Mathf.Cos(4.2f * strand);
            for (int i = 0; i <= last; ++i)
            {
                var axis = curve[Mathf.Min(last,i+1)] - curve[Mathf.Max(0,i-1)];
                Vector3 tangent = i <= collar ? embedded : (axis * 1e6f).normalized;
                if (!grip || i != collar + 2) across = Vector3.ProjectOnPlane(across, tangent).normalized;
                var up = Vector3.Cross(tangent, across).normalized;
                float u = steps == 0 ? (float)i / last : Mathf.Max(0, i - collar) / (float)steps;
                float r = radius * (1 - .92f * PoreMotion.Ease(.5f, 1, u));
                float brown = tone * (.071f + .038f * u);
                Color pigment = new(brown, .43f * brown, .21f * brown, .4f + .16f * u);
                for (int j = 0; j < sides; ++j)
                {
                    float a = Tau * j / sides;
                    var n = Mathf.Cos(a) * across + Mathf.Sin(a) * up;
                    Vertex(curve[i] + r*n, n, pigment);
                    if (i == 0) continue;
                    int from = first + (i-1)*sides + j;
                    int next = first + (i-1)*sides + (j+1)%sides;
                    Quad(from, next, next+sides, from+sides);
                }
            }
            // Close both ends with their own axial normals.
            for (int end = 0; end < 2; ++end)
            {
                int ring = first + end*last*sides;
                int pole = vertices.Count;
                var n = end == 0 ? -embedded : steps == 0 ? embedded :
                    ((curve[last] - curve[last-1]) * 1e6f).normalized;
                Vertex(curve[end*last], n, colors[ring]);
                for (int j = 0; j < sides; ++j)
                {
                    Vertex(vertices[ring+j], n, colors[ring]);
                    int a = pole + 1 + j, b = pole + 1 + (j+1)%sides;
                    indices.Add(pole);
                    indices.Add(end == 0 ? b : a);
                    indices.Add(end == 0 ? a : b);
                }
            }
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

        // Meridian of the filled sheath in fractions of the depth and mouth
        // radius. A fuller lower third compensates for both rounded ends.
        static readonly (float height, float width, float slope)[] BundleProfile =
        {
            (.010f,.63f,-3.0f), (.040f,.92f,-.89f), (.110f,1.05f,-.24f),
            (.230f,1.12f,0), (.410f,1.085f,.05f), (.560f,1.04f,.05f),
            (.700f,1.015f,.07f), (.815f,.95f,.16f), (.900f,.84f,.30f),
            (.956f,.73f,.57f), (.980f,.48f,1.75f)
        };

        static void BundleSheath(float start, float end, float radius, float depth,
            float travel, float seamTravel, bool splitBefore, bool splitAfter, bool lowDetail, in Shape shape)
        {
            int count = shape.LengthsM.Count;
            int steps = Mathf.Max(3, Mathf.RoundToInt((end-start) * count) * (lowDetail ? 6 : 10));
            float gap = Mathf.Min(.003f, .12f * (end-start));
            if (splitBefore) start += gap;
            if (splitAfter) end -= gap;
            int bottom = vertices.Count, top = bottom + 1;
            Vertex(Vector3.forward * (seamTravel - depth), Vector3.back, new Color(.42f,.29f,.19f,.17f));
            Vertex(Vector3.forward * BundleCrown(seamTravel, depth, .977f), Vector3.forward,
                new Color(.155f,.077f,.036f,.16f));
            int rows = BundleProfile.Length;
            for (int i = 0; i <= steps; i++)
            {
                // Both ends of the ring use exactly the same angle, including
                // the wrap at one turn. Before a split the two sides share the
                // average travel at the seam, fading to their own at each hair.
                float turns = i == steps ? end : Mathf.Lerp(start, end, (float)i / steps);
                float angle = turns == 1 ? 0 : Tau * turns;
                Vector3 radial = new(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                float distance = count * Mathf.Min(turns-start, end-turns);
                float slide = Mathf.Lerp(seamTravel, travel, PoreMotion.Ease(0, .48f, distance));
                float ridge = .5f - .5f * Mathf.Cos(angle * count);
                float fold = Mathf.Sin(2*angle + .3f);
                int strand = Mathf.Min(count-1, (int)(turns * count));
                float recess = (float)shape.LengthsM[strand] == depth ?
                    .32f * ridge * PoreMotion.Ease(0, .15f*depth, slide) : 0;

                int current = vertices.Count, previous = current - rows;
                foreach (var (h, width, slope) in BundleProfile)
                {
                    float crown = PoreMotion.Ease(.71f, 1, h);
                    float wave = Mathf.Sin(3*angle + 5*h);
                    float lobe = (ridge - .5f) * (.066f + .23f*crown);
                    float r = radius * width * (1 + lobe + .038f*fold + .027f*wave);
                    float z = BundleCrown(slide, depth, h) +
                        crown * radius * (.071f*(ridge-.5f) + .038f*wave - recess);
                    // Soft brown tracks under the keratin line up with the
                    // emerging shafts. The root and exposed folds catch light.
                    float shade = .08f + .28f*h + .28f*ridge*ridge + .27f*crown + .08f*wave + .04f*fold;
                    var tint = Color.Lerp(new Color(.54f,.39f,.245f,.2f), new Color(.14f,.07f,.031f,.13f), shade);
                    Vertex(r*radial + z*Vector3.forward, (radial + slope*Vector3.forward).normalized, tint);
                }
                if (i > 0)
                {
                    indices.Add(bottom); indices.Add(current); indices.Add(previous);
                    for (int j = 0; j < rows-1; ++j)
                        Quad(previous+j, current+j, current+j+1, previous+j+1);
                    indices.Add(top); indices.Add(previous+rows-1); indices.Add(current+rows-1);
                }
            }
            if (splitBefore) BundleCut(top+1, rows, bottom, -1);
            if (splitAfter) BundleCut(top+1 + steps*rows, rows, bottom, 1);
        }

        // The small flared lip sits at the opening at rest. The entire root
        // stays behind the skin until it has physically travelled out.
        static float BundleCrown(float travel, float depth, float height) =>
            travel - depth*(1-height) + .061f*(depth-travel)*PoreMotion.Ease(.76f, .98f, height);

        static void BundleCut(int from, int rows, int bottom, int sign)
        {
            var n = sign * Vector3.Cross(Vector3.forward, normals[from]).normalized;
            int middle = vertices.Count;
            Vertex((vertices[bottom] + vertices[bottom+1]) * .5f, n, new Color(.29f,.165f,.081f,.13f));
            for (int i = -1; i <= rows; ++i)
            {
                int v = i < 0 ? bottom : i == rows ? bottom+1 : from+i;
                int k = vertices.Count;
                Vertex(vertices[v], n, colors[v]);
                if (i < 0) continue;
                indices.Add(middle);
                indices.Add(sign < 0 ? k-1 : k);
                indices.Add(sign < 0 ? k : k-1);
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
        readonly Vector3[] bundleSectors;
        PartState part;
        float pressure, stretch, flatten, retained, tipX, gripLift;
        Vector3 projection;
        float contactRadius, bodyRadius, coverage, aspect;
        bool ready;
        internal readonly float Range;
        internal readonly List<int> Vertices = new(), Fibres = new();
        internal Vector3 Normal => site.Normal;
        internal SkinSite Site => site;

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
            if (site.Kind == 8)
            {
                linked = new bool[site.Shape.Groups.Count];
                bundleSectors = new Vector3[linked.Length];
                Range = Mathf.Max(Range, 1.25f * (float)site.Data.depthM + 1.4f * radius);
                // Centre of area of each circular sector in the mouth plane.
                float start = 0;
                for (int i = 0; i < linked.Length; ++i)
                {
                    float half = Mathf.PI * (float)site.Shape.Groups[i].Share;
                    float r = (float)site.Data.mouthDiameterM * Mathf.Sin(half) / (3 * half);
                    bundleSectors[i] = new Vector3(r * Mathf.Cos(start+half), r * Mathf.Sin(start+half), 0);
                    start += 2*half;
                }
            }
        }

        internal bool Bind(in Snapshot snapshot, SurfacePose[] poses)
        {
            var pose = poses == null ? site.Pose : poses[siteIndex];
            float load = (float)pose.Pressure, relief = (float)pose.Relief;
            float hollowLoad = hollow == null ? 0 :
                (float)(poses == null ? hollow.Pose : poses[hollowIndex]).Pressure;
            bool changed = !ready || pressure != load || stretch != relief || flatten != hollowLoad ||
                gripLift != site.GripLift;
            gripLift = site.GripLift;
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
                    float lift = p.Linked ? (float)(p.Path * site.Shape.Groups[group].DepthM) : 0;
                    changed |= linked[group] != p.Linked || bundleSectors[group].z != lift;
                    linked[group] = p.Linked;
                    bundleSectors[group].z = lift;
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
                    float full = grain ? data.semiAxesM.x : .5f*(float)data.mouthDiameterM;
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

        // A small positive pull at the surviving attachment. There is no
        // contact pressure. The same displacement moves the adjacent vellus.
        float Lift(Vector3 d)
        {
            if (gripLift == 0) return 0;
            if (site.Kind == 7 && part.EndBM < site.Shape.HiddenBM) d.x -= (float)site.Data.spanM;
            if (site.Kind == 10) d.x -= (float)((part.Path-.5)*site.Data.lengthM);
            float radius = Mathf.Clamp((float)site.Data.radiusM*1.27f,.00032f,.00092f);
            return gripLift*Oval(d.x,d.y,radius);
        }

        internal void Evaluate(Vector3 point, ref Vector3 position, ref Vector3 normal,
            ref Vector4 tint, ref Vector4 surface)
        {
            var d = Local(point);
            const float dx = .000008f;
            if (gripLift > 0)
            {
                position += Lift(d)*Normal;
                float xSlope = Lift(d+Vector3.right*dx)-Lift(d-Vector3.right*dx);
                float ySlope = Lift(d+Vector3.up*dx)-Lift(d-Vector3.up*dx);
                normal -= (xSlope*site.Right+ySlope*site.Down)/(2*dx);
            }
            if (site.Kind == 6)
            {
                var p = FunnelPoint(d, out var wall);
                if (p.Equals(d)) return;
                var shift = p - d;
                position += shift.x*site.Right + shift.y*site.Down + shift.z*Normal;
                // The deep lining is curved in all three axes. Differentiate
                // along the original cheek, including its local slope at the rim.
                float scale = dx/Vector3.Dot(normal,Normal);
                var x = new Vector3(dx,0,-scale*Vector3.Dot(normal,site.Right));
                var y = new Vector3(0,dx,-scale*Vector3.Dot(normal,site.Down));
                var tx = (FunnelPoint(d+x,out _) - FunnelPoint(d-x,out _))/(2*dx);
                var ty = (FunnelPoint(d+y,out _) - FunnelPoint(d-y,out _))/(2*dx);
                var n = Vector3.Cross(tx,ty);
                normal = n.x*site.Right + n.y*site.Down + n.z*Normal;
                surface = Vector4.Max(surface,wall);
                return;
            }
            float h = Height(d.x, d.y, d.z, out var color, out var finish);
            float slopeX = Height(d.x+dx, d.y, d.z, out _, out _) - Height(d.x-dx, d.y, d.z, out _, out _);
            float slopeY = Height(d.x, d.y+dx, d.z, out _, out _) - Height(d.x, d.y-dx, d.z, out _, out _);
            position += h * Normal;
            normal -= (slopeX * site.Right + slopeY * site.Down) / (2 * dx);
            if (coverage > 0) finish.z = Mathf.Max(finish.z, BodyShadow(d));
            if (site.Kind == 7 && part.Linked) finish.z = ArcShadow(d);
            if (site.Kind == 8 && retained > 0) finish.z = Mathf.Max(finish.z, BundleShadow(d));
            tint = Vector4.Max(tint, color);
            surface = Vector4.Max(surface, finish);
        }

        internal Vector3 Displacement(Vector3 point)
        {
            var d = Local(point);
            if (site.Kind == 6)
            {
                var shift = FunnelPoint(d,out _) - d;
                return shift.x*site.Right + shift.y*site.Down + (shift.z+Lift(d))*Normal;
            }
            return Normal * (Height(d.x, d.y, d.z, out _, out _)+Lift(d));
        }

        // Spread the existing samples over the lining instead of stretching
        // one row of triangles down the entire depth. The bottom and the
        // surrounding face stay fixed when the broad end passes the mouth.
        Vector3 FunnelPoint(Vector3 d, out Vector4 surface)
        {
            surface = default;
            var data = site.Data;
            float radius = Mathf.Sqrt(Sq(d.x) + Sq(d.y/.86f));
            float u = radius/(float)data.radiusM;
            if (u >= 1) return d;
            float x = d.x/Mathf.Max(radius,1e-9f);
            float y = d.y/Mathf.Max(.86f*radius,1e-9f);
            float arc = y*(3-4*y*y);
            float crease = x*(4*x*x-3)*2*x*y;
            float tilt = .48f*x - .29f*y + .37f*arc - .26f*crease;
            float gather = Mathf.Sin(4.5f*x + 3.4f*y - .8f);
            float lip = .704f + .018f*tilt + .009f*gather;
            float s = Mathf.Sin(.5f*Mathf.PI*Mathf.Clamp01(u/lip));
            float level = s*s;
            float path = (float)part.Path;
            // Same axial coordinate as FunnelSection. Pass the widest ring
            // at t=.25, then relax the empty portion behind the moving mass.
            float section = level-path;
            float fill = site.Active && part.Linked ?
                PoreMotion.Ease(-.32f,.03f,section)*(1-PoreMotion.Ease(.83f,1,path)) : 0;
            float wide = 1-PoreMotion.Ease(.25f,.48f,section);
            float cap = PoreMotion.Ease(.90f,.99f,section);
            float foot = 1-level;
            foot = Sq(Sq(Sq(Sq(foot))));
            float expanded = Mathf.Sqrt(1-foot)*(1.033f + .102f*wide - .084f*cap);
            float empty = s*(.57f+.38f*level);
            float lining = .5f*(float)data.mouthDiameterM*Mathf.Lerp(empty,expanded,fill);
            float roll = PoreMotion.Ease(lip-.094f,1,u);
            // The broad body smooths the shallow folds around the opening.
            float wrinkle = .04f*gather*(1-fill*(1-cap));
            lining *= 1 + s*(.026f*tilt + .018f*crease + .011f*arc + level*wrinkle);
            float r = Mathf.Lerp(lining,radius,roll);

            float crest = PoreMotion.Ease(lip-.154f,lip+.038f,u)
                * (1-PoreMotion.Ease(lip+.038f,1,u));
            float lift = (float)data.heightM*crest*(.62f+.27f*tilt-.18f*crease+.08f*wide*fill);
            // A level seat through the first edge keeps the rear pole on the
            // lining even if the anchor lies between refined skin vertices.
            float h = -(float)data.wallDepthM*(1-level*PoreMotion.Ease(.067f,.16f,u)) + lift;
            float inside = 1-PoreMotion.Ease(lip-.147f,lip+.06f,u);
            float deep = 1-PoreMotion.Ease(.19f,lip,u);
            float shade = inside*(.28f+.24f*fill) + .27f*deep;
            float side = Mathf.Clamp01(.43f+.41f*x+.48f*y);
            shade += .24f*side*crest*fill*PoreMotion.Ease(0,.51f,path);
            surface.x = inside*(.62f+.13f*tilt*s) + .14f*deep;
            surface.y = .47f*inside + .38f*deep;
            surface.z = shade;
            surface.w = .68f*inside + .28f*deep;
            return new Vector3(r*x,.86f*r*y,h + d.z*roll);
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
                    float cover = radius;
                    if (data.crownRadius > 0)
                    {
                        float r = Mathf.Sqrt(x*x+y*y);
                        cover = Mathf.Lerp(data.crownRadius,radius,
                            PoreMotion.Ease(.00048f,data.crownRadius,r));
                    }
                    float dome = Oval(x, y, cover, large ? .89f : .94f);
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
                    float width = Mathf.Sqrt(path * (1 - path)) * (float)data.mouthDiameterM;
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
                        // Separate matte strokes, with ordinary skin between them.
                        float first = Oval(x+.23f*length, y+.06f*width, .21f*length, .31f);
                        float next = Oval(x-.14f*length, y-.13f*width, .26f*length, .28f);
                        surface.w = (.44f - pressure*.16f) * Mathf.Max(first, next);
                        return 0;
                    }
                    if (!held || pressure >= 1) return 0;
                    float front = (path - .5f) * length;
                    float u = (x - tipX) / Mathf.Max(front - tipX, .000001f);
                    if (u > 0 && u < 1)
                    {
                        // The open corner casts a diffuse shadow. As the gap
                        // closes its penumbra contracts towards the attached row.
                        float air = (1-pressure)*Sq(1-u);
                        float lift = (float)data.heightM * air;
                        float span = width * (.22f + .25f*PoreMotion.Ease(0,.32f,path*u));
                        float edge = span + .000055f + .72f*lift;
                        float shade = 1-PoreMotion.Ease(.39f*span,edge,Mathf.Abs(y-.90f*lift));
                        surface.z = (.53f-.26f*air) * (1-pressure) * shade
                            * PoreMotion.Ease(0,.19f,u) * (1-PoreMotion.Ease(.36f,1,u));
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
                float mouth = (float)data.mouthDiameterM;
                float r = Mathf.Sqrt(x*x + y*y);
                float cover = BundleCoverage(x, y, r, mouth);
                float shade = cover * Oval(x, y, mouth*.77f, .94f);
                surface.z = .54f * shade;
                surface.y = shade;
                // Keep a shallow pocket below the collar. Its soft edge sits
                // in the same wall even when only one sector remains.
                fillHeight = .73f * cover * (1 - PoreMotion.Ease(.31f, .75f, r/mouth));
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

        const float Fade = .00014f;

        void CoverAxis(out float radius, out float start, out float end)
        {
            radius = site.Kind == 7 ? .0001f :
                site.Kind == 10 ? (float)site.Data.widthM * .5f : (float)site.Data.radiusM;
            start = site.Kind == 10 ? (float)site.Data.lengthM * -.5f + radius : 0;
            end = site.Kind == 7 ? (float)site.Data.spanM : -start;
        }

        internal float CoverRange
        {
            get
            {
                CoverAxis(out float radius,out float start,out float end);
                return Mathf.Max(Mathf.Abs(start),Mathf.Abs(end)) + radius + Fade;
            }
        }

        internal float Coverage(Vector3 a, Vector3 b)
        {
            if (site.Kind is 11 or 12 || (TemporaryCover && (!site.Active || (ready && !part.Linked)))) return 1;
            CoverAxis(out float radius,out float start,out float end);
            var d = b - a;
            // End points against the other segment, plus their 2D crossing.
            float clearance = Mathf.Min(ToAxis(a), ToAxis(b));
            clearance = Mathf.Min(clearance, Mathf.Min(ToPoint(start), ToPoint(end)));
            if (Mathf.Abs(d.y) > 1e-10f)
            {
                float t = -a.y/d.y;
                if (t > 0 && t < 1) clearance = Mathf.Min(clearance, ToAxis(a+t*d));
            }
            return PoreMotion.Ease(radius, radius + Fade, Mathf.Sqrt(clearance));

            float ToPoint(float x)
            {
                var v = new Vector3(x,0,0) - a;
                return (v - d * Mathf.Clamp01(Vector3.Dot(v,d) / Mathf.Max(d.sqrMagnitude, 1e-14f))).sqrMagnitude;
            }
            float ToAxis(Vector3 p) => Sq(p.y) + Sq(p.z) + Sq(p.x-Mathf.Clamp(p.x, start, end));
        }

        // Project each retained sector along the studio key's shadow direction.
        // The soft footprint widens and loses contrast away from the contact.
        float BundleShadow(Vector3 point)
        {
            const float dx = .45f, dy = .65f;
            float shadow = 0;
            for (int i = 0; i < bundleSectors.Length; ++i)
            {
                var sector = bundleSectors[i];
                if (sector.z <= 0) continue;
                float x = point.x - sector.x, y = point.y - sector.y;
                float h = Mathf.Clamp((dx*x + dy*y) / (dx*dx + dy*dy), 0, sector.z);
                float width = .000065f + .8f * (float)site.Data.mouthDiameterM + .32f*h;
                float mask = Oval(x - dx*h, y - dy*h, width);
                float opacity = Mathf.Min(.85f, 1.12f * (float)site.Shape.Groups[i].Share);
                shadow += (1 - shadow) * opacity * PoreMotion.Ease(0, .00011f, sector.z) * mask / (1 + 1050*h);
            }
            return shadow;
        }

        float BundleCoverage(float x, float y, float r, float mouth)
        {
            if (retained >= 1) return 1;
            float angle = Mathf.Atan2(y, x) / (2 * Mathf.PI);
            if (angle < 0) angle += 1;
            double end = 0;
            for (int i = 0; i < linked.Length; ++i)
            {
                float start = (float)end;
                end += site.Shape.Groups[i].Share;
                if (angle >= end) continue;
                float arc = Mathf.Min(angle - start, (float)end - angle);
                float edge = r * Mathf.Sin(2 * Mathf.PI * Mathf.Min(.25f, arc));
                float side = PoreMotion.Ease(0, .14f * mouth, edge);
                return Mathf.Lerp(retained, linked[i] ? 1 : 0, side);
            }
            return 0;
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
        float previousSkin, previousHair;
        bool activated;
        internal Mesh SourceFibres => sourceFibres;
        internal bool CanActivate => !activated && display && fibres && sourceFibres && fuzz && skin && hair;
        readonly Vector3[] rest, baseNormals, positions, normals, hairRest, hairPoints;
        readonly Vector4[] tint, finish;
        readonly Vector2[] hairUv;
        readonly List<int> flakeStrands = new();
        readonly List<SkinPatch> patches = new();
        readonly HashSet<int> affected = new(), strands = new();
        internal Vector3[] RestPoints => rest;
        internal Vector3[] Positions => positions;
        internal bool Affected(int index) => affected.Contains(index);
        internal int Revision { get; private set; }
        internal int PatchCount => patches.Count;

        // Only a broad phase. Keep layout order within each cell and run the original
        // 3D tests on every candidate, including opposite sides of a fold and UV seams.
        static Vector2Int Cell(Vector3 p) => new(Mathf.FloorToInt(p.x*1000),Mathf.FloorToInt(p.y*1000));

        Dictionary<Vector2Int,List<SkinPatch>> IndexPatches(float strandReach = 0)
        {
            if (patches.Count < 2) return null;
            var index = new Dictionary<Vector2Int,List<SkinPatch>>();
            foreach (var patch in patches)
            {
                // Accepted frames have squared normal length >= .99. Enlarge the
                // projected box beyond 1/sqrt(.99) to cover normalization roundoff.
                float radius = Mathf.Max(patch.Range,patch.CoverRange)*1.01f + strandReach;
                if (!(radius < .02f) || !(patch.Normal.sqrMagnitude >= .99f)) return null;
                var center = patch.Site.Position;
                var min = Cell(center-Vector3.one*radius);
                var max = Cell(center+Vector3.one*radius);
                for (int y=min.y;y<=max.y;++y)
                for (int x=min.x;x<=max.x;++x)
                {
                    var key = new Vector2Int(x,y);
                    if (!index.TryGetValue(key,out var list)) index.Add(key,list = new List<SkinPatch>());
                    list.Add(patch);
                }
            }
            return index;
        }

        // The cover of a 02/03 recedes before the loose body arrives. Remove
        // its contribution only, retaining the actual neighbouring relief.
        internal Vector3 WithoutCover(int index,SkinSite site)
        {
            foreach (var patch in patches)
                if (patch.Site == site && patch.Vertices.Contains(index))
                    return positions[index]-patch.Displacement(rest[index]);
            return positions[index];
        }

        internal SkinField(Mesh display,MeshFilter fibres,Mesh sourceFibres,Material skin,Material hair,SkinSite[] sites)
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
            var index = IndexPatches();
            for (int i = 0; i < rest.Length; ++i)
            {
                var nearby = patches;
                if (index != null && !index.TryGetValue(Cell(rest[i]),out nearby)) continue;
                foreach (var patch in nearby)
                {
                    if (Vector3.Dot(baseNormals[i], patch.Normal) < .7f) continue;
                    var d = patch.Local(rest[i]);
                    if (Mathf.Abs(d.z) > .00018f + patch.Range * .22f ||
                        d.sqrMagnitude > patch.Range * patch.Range) continue;
                    patch.Vertices.Add(i);
                    affected.Add(i);
                }
            }

            this.sourceFibres = sourceFibres;
            fuzz = UnityEngine.Object.Instantiate(sourceFibres);
            try
            {
                hairRest = fuzz.vertices;
                hairPoints = (Vector3[])hairRest.Clone();
                var roots = new Vector3[hairRest.Length];
                hairUv = fuzz.uv;
                // A segment can cross an opening even if its root is in another cell.
                // Bound both segments by their farthest endpoint from the root.
                float reachSquared = 0;
                for (int i = 0; i < hairRest.Length; i += 6)
                {
                    reachSquared = Mathf.Max(reachSquared,(hairRest[i+2]-hairRest[i]).sqrMagnitude);
                    reachSquared = Mathf.Max(reachSquared,(hairRest[i+4]-hairRest[i]).sqrMagnitude);
                }
                index = IndexPatches(Mathf.Sqrt(reachSquared));
                var empty = new List<SkinPatch>();
                // FacialHair.Install stores three ascending pairs per tapered strip.
                for (int i = 0; i < hairRest.Length; i += 6)
                {
                    var nearby = patches;
                    if (index != null && !index.TryGetValue(Cell(hairRest[i]),out nearby)) nearby = empty;
                    UpdateStrip(i,true,nearby);
                    for (int j = i; j < i+6; ++j) roots[j] = hairRest[i];
                }
                fuzz.uv = hairUv;
                fuzz.SetUVs(2, roots);
            }
            catch
            {
                LoopView.Free(fuzz);
                throw;
            }
        }

        internal void Activate()
        {
            previousSkin = skin.GetFloat("_Part");
            previousHair = hair.GetFloat("_Part");
            activated = true;
            skin.SetFloat("_Part",7);
            fibres.sharedMesh = fuzz;
            hair.SetFloat("_Part", 7);
        }

        void UpdateStrip(int i, bool register,List<SkinPatch> candidates)
        {
            float weight = 1;
            bool temporary = false;
            foreach (var patch in candidates)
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
            Revision++;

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
                foreach (int i in flakeStrands) UpdateStrip(i,false,patches);
                fuzz.uv = hairUv;
            }
        }

        public void Dispose()
        {
            if (activated && fibres && fibres.sharedMesh == fuzz)
            {
                if (skin) skin.SetFloat("_Part",previousSkin);
                if (hair) hair.SetFloat("_Part",previousHair);
                fibres.sharedMesh = sourceFibres;
            }
            if (fuzz) LoopView.Free(fuzz);
        }
    }
}
