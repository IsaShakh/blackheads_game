using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    // One scratch buffer for the whole view. Only SkinParts owns the output
    // meshes and chooses the carrier. All lengths here are local metres.
    internal sealed class DropAndFlake : IDisposable
    {
        readonly List<Vector3> points = new(1152);
        readonly List<Color> colors = new(1152);
        readonly List<int> indices = new(6720);
        readonly Vector2[] circle = new Vector2[32];
        WaxTemplate template;
        Vector3[] tip;
        Color[] pigment;
        int[] faces, compactTip, compactFaces;
        int sides, previous, count;

        internal DropAndFlake(WaxTemplate template)
        {
            this.template = template;
            for (int i = 0; i < circle.Length; ++i)
            {
                float a = i * (2 * Mathf.PI / circle.Length);
                circle[i] = new Vector2(Mathf.Cos(a),Mathf.Sin(a));
            }
        }

        public void Dispose()
        {
            template = null;
            tip = null;
            pigment = null;
            faces = compactTip = compactFaces = null;
        }

        internal void Build(Mesh mesh, in SkinSite site, in PartState part,float fold = 1)
        {
            // The closed cover and the weak fill belong to SkinField.
            if (!site.Active && site.Kind != 10) return;
            if (part.Linked && part.Path == 0 && site.Kind is 2 or 3 or 4 or 5 or 9) return;
            Generate(site,part,fold,site.LowDetail);
            mesh.SetVertices(points);
            if (site.Kind == 10) mesh.SetUVs(0,FlakeUV);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();
        }

        // The driver can preview several new sections before Restore uploads the
        // next mesh. Always cut the full profile, independent of display quality.
        internal bool TweezerSection(SkinSite site,PartState part,Vector3 centre,
            out Vector3 left,out Vector3 right)
        {
            Generate(site,part);
            if (site.Kind == 10)
            {
                // First row, t = 0. This pair follows both the moving fold and
                // residual flattening from the previous tool, including in low LOD.
                int corner = FlakeAcross.Length-1;
                left = points[corner];
                right = points[corner+1];
                return left.z > .000035f && right.x > left.x;
            }
            return JawSlice.Cut(points,indices,centre,false,out left,out right);
        }

        // Rendering can lag the committed input by several samples. Refresh
        // the occluding material in the scratch buffer without moving its mesh.
        internal void Occluder(SkinSite site,PartState part,List<Vector3> vertices,List<int> facesToCheck,float fold = 1)
        {
            Generate(site,part,fold);
            vertices.Clear();
            vertices.AddRange(points);
            facesToCheck.Clear();
            facesToCheck.AddRange(indices);
        }

        // pores.py exports Tip as two poles and fifteen rings. FBX import
        // can reorder vertices, so recover each ring by edge distance from
        // the root. Keep the odd angular samples, including the landing point.
        // Cache only indices, once per layout. T6 cuts still use the full Tip.
        void PrepareCompactTip()
        {
            const int rings = 15, columns = 32;
            if (tip.Length != 2+rings*columns) return;
            var level = new int[tip.Length];
            int root = 0;
            for (int i=1;i<tip.Length;i++) if (tip[i].z < tip[root].z) root = i;
            level[root] = 1;
            var subset = new int[2+rings*columns/2];
            var remap = new int[tip.Length];
            subset[0] = root;
            for (int row=1;row<=rings+1;row++)
            {
                for (int i=0;i<faces.Length;i+=3)
                {
                    int a = faces[i], b = faces[i+1], c = faces[i+2];
                    if (level[a] != row && level[b] != row && level[c] != row) continue;
                    if (level[a] == 0) level[a] = row+1;
                    if (level[b] == 0) level[b] = row+1;
                    if (level[c] == 0) level[c] = row+1;
                }
                var centre = Vector3.zero;
                int size = 0, last = 0;
                for (int i=0;i<tip.Length;i++)
                {
                    if (level[i] != row+1) continue;
                    centre += tip[i];
                    last = i;
                    ++size;
                }
                if (row > rings && size == 1)
                {
                    subset[^1] = last;
                    remap[last] = subset.Length-1;
                    break;
                }
                if (size != columns || row > rings) return;
                centre /= size;
                uint occupied = 0;
                for (int i=0;i<tip.Length;i++)
                {
                    if (level[i] != row+1) continue;
                    var d = tip[i]-centre;
                    float angle = Mathf.Atan2(d.y/.91f,d.x);
                    int k = (columns+Mathf.RoundToInt(angle*columns/(2*Mathf.PI)))%columns;
                    occupied |= 1u << k;
                    remap[i] = 1+((row-1)*columns+k)/2;
                    if ((k&1) != 0) subset[remap[i]] = i;
                }
                // With 32 samples, a repeated sector also leaves one empty.
                // Keep the full mesh for any export with a different layout.
                if (occupied != uint.MaxValue) return;
            }

            // Collapse neighbouring pairs in the original winding.
            for (int i=0;i<faces.Length;i+=3)
            {
                int a = remap[faces[i]], b = remap[faces[i+1]], c = remap[faces[i+2]];
                if (a != b && b != c && c != a) Triangle(a,b,c);
            }
            if (indices.Count == 3*rings*columns)
            {
                compactTip = subset;
                compactFaces = indices.ToArray();
            }
            indices.Clear();
        }

        void Generate(in SkinSite site,in PartState part,float fold = 1,bool compact = false)
        {
            points.Clear();
            colors.Clear();
            indices.Clear();
            count = 0;
            sides = compact ? 16 : 32;
            float lip = part.Linked ? SkinRelief.ExitM(site,part) : 0;
            switch (site.Kind)
            {
                case 1:
                    if (tip == null)
                    {
                        tip = DenseWax.ReadTip(template,out pigment,out faces);
                        PrepareCompactTip();
                    }
                    var selection = compact ? compactTip : null;
                    int size = selection?.Length ?? tip.Length;
                    for (int j = 0; j < size; j++)
                    {
                        int i = selection == null ? j : selection[j];
                        points.Add(PoreMotion.RetainedTip(tip[i],site.Shape,(float)part.Volume) + Vector3.forward * lip);
                        colors.Add(pigment[i]);
                    }
                    indices.AddRange(selection == null ? faces : compactFaces);
                    break;
                case 2:
                case 3:
                case 4:
                    Ovoid(site,part,lip,compact);
                    break;
                case 5:
                    Drop(site,part,lip,compact);
                    break;
                case 6:
                    Funnel(site,part,lip);
                    break;
                case 9:
                    Filament(site,part,lip,compact);
                    break;
                case 10:
                    Flake(site,part,fold,compact);
                    break;
                default: return;
            }
        }

        void Triangle(int a, int b, int c)
        {
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }

        // Join complete rings. A pole is a single shared vertex, including
        // when a filament loses its neck at the last ownership transition.
        void Section(Vector3 centre, Vector3 x, Vector3 y, Color color, bool pole = false)
        {
            int first = points.Count;
            int size = pole ? 1 : sides;
            for (int j = 0; j < size; j++)
            {
                var dir = circle[j * circle.Length / sides];
                points.Add(pole ? centre : centre + dir.x * x + dir.y * y);
                colors.Add(color);
            }
            if (count > 0)
                for (int j = 0; j < sides; j++)
                {
                    int k = (j + 1) % sides;
                    if (count == 1) Triangle(previous,first+k,first+j);
                    else if (pole) Triangle(previous+j,previous+k,first);
                    else
                    {
                        Triangle(previous+j,previous+k,first+k);
                        Triangle(previous+j,first+k,first+j);
                    }
                }
            previous = first;
            count = size;
        }

        void Ring(float z, float x, float y, Color color) =>
            Section(Vector3.forward*z,Vector3.right*x,Vector3.up*y,color,x == 0);

        // A sessile bead with a wet footprint inside the opening. The initial
        // pole sits inside the skin. Positive local Y follows the cheek down.
        internal void Blood(Mesh mesh)
        {
            points.Clear();
            indices.Clear();
            colors.Clear();
            count = 0;
            sides = 32;
            var dark = new Color(.073f,.0015f,.003f,.85f);
            var red = new Color(.39f,.007f,.009f,1);
            Ring(-.86f,0,0,dark);
            Ring(-.36f,.72f,.66f,dark);
            for (int i=0;i<=16;i++)
            {
                float a = i*(Mathf.PI*.5f/16);
                float z = Mathf.Sin(a), radius = Mathf.Cos(a);
                var center = new Vector3(-.052f*z,.16f*z,z-.09f);
                Section(center,.91f*radius*Vector3.right,radius*Vector3.up,
                    Color.Lerp(dark,red,Mathf.Sqrt(z)),i==16);
            }
            mesh.SetVertices(points);
            mesh.SetTriangles(indices,0);
            mesh.SetColors(colors);
            mesh.RecalculateNormals();
        }

        void Ovoid(SkinSite site, in PartState part, float lip, bool compact)
        {
            bool rigid = site.Kind == 4;
            bool macro = site.Kind == 3;
            var grain = site.Shape.GrainAxesM;
            float radius = rigid ? grain.X : (float)site.Data.mouthDiameterM * .5f;
            float length = rigid ? 2 * grain.Z : (float)site.Shape.DepthMeters;
            // An ellipsoid exposes x²(3−2x) of its volume. K4 gives x for
            // 02 and 04, but the accumulated volume itself for 03.
            double x = macro ? .5 - Math.Sin(Math.Asin(1 - 2*part.Volume)/3) : part.Path;
            float bottom = rigid ? (float)MassMotion.GrainCenterM(part,site.Shape) - grain.Z :
                (float)((x - 1) * length);
            int rows = compact ? 12 : 24;
            for (int i = 0; i <= rows; ++i)
            {
                float t = .5f * (1 - Mathf.Cos(i * Mathf.PI / rows));
                float r = Mathf.Sqrt(4*t*(1-t));
                // Narrow the leading face of 03 while conserving each area.
                float front = Mathf.Max(0,2*t-1);
                float d = macro ? 1 - .18f * front * front : 1;
                Color pigment = rigid ? new Color(.93f,.81f,.58f,.44f) :
                    macro ? new Color(.83f,.62f,.39f,.39f) : new Color(.88f,.69f,.48f,.51f);
                if (rigid) Ring(lip+bottom+length*t,radius*r,grain.Y*r,pigment);
                else
                {
                    // Reshape the material along its exit axis. Divide both radii
                    // by sqrt(stretch) so the motion cannot create extra volume.
                    float u = bottom/length+t;
                    float progress = (float)part.Volume;
                    float pull = 1-progress;
                    float give = 1+.6f*(.5f-(float)site.Shape.Hardness);
                    float stretch = 1+(macro ? 1.10f : .52f)*pull*give;
                    float reach = Mathf.Max(0,u);
                    float roll = Mathf.Sin(7*t-1.6f);
                    float lift = reach*reach;
                    float bend = (macro ? .86f : .51f)*lift + .24f*reach*roll;
                    float dx = radius*(bend+.12f*reach*Mathf.Sin(12*t))*(.45f+.55f*pull);
                    float dy = radius*reach*(.10f*(roll+1)+(macro ? 1.56f : .59f)*lift*(.29f+pull));
                    float ridge = 1+.115f*Mathf.Sin(13*t-.22f)+.048f*Mathf.Sin(24*t);
                    float width = r/Mathf.Sqrt(stretch);
                    float tall = Mathf.Min(width/d/ridge,1+dy/(radius*(macro ? .81f : .87f)));
                    var center = new Vector3(dx,dy,lip+length*u*stretch);
                    pigment *= .80f+.21f*t+.04f*Mathf.Sin(15*t);
                    int start = points.Count;
                    Section(center,Vector3.right*(radius*width*d*ridge),
                        Vector3.up*(radius*(macro ? .81f : .87f)*tall),pigment,r==0);
                    // Uneven folds carried along with each section, including the
                    // detached body. Leave the underside flat at the landing plane.
                    for (int j=start;j<points.Count && r>0;j++)
                    {
                        float a = (j-start)*(2*Mathf.PI/sides);
                        float crease = .069f*Mathf.Sin(3*a+6*t)+.042f*Mathf.Sin(5*a-11*t)
                            + .023f*Mathf.Sin(9*a+8*t);
                        points[j] += (points[j]-center)*(crease*r*(.5f+.5f*Mathf.Sin(a)));
                    }
                }
            }
            // Keep the seat used by LandingOffset when the plug tips over.
            if (!rigid && part.Volume >= 1)
            {
                float bottomY = 0;
                foreach (var vertex in points) bottomY = Mathf.Min(bottomY,vertex.y);
                float support = radius*(macro ? .81f : .87f);
                if (bottomY < 0)
                    for (int i=0;i<points.Count;i++)
                    {
                        var vertex = points[i];
                        if (vertex.y < 0) vertex.y *= -support/bottomY;
                        points[i] = vertex;
                    }
            }
        }

        // The soft end of 06 is broad. Its last point follows the remaining
        // travel, independently of the depth of the permanent funnel.
        void Funnel(SkinSite site, in PartState part, float lip)
        {
            float bottom = lip - (float)MassMotion.FunnelRemainingM(part,site.Shape);
            float length = (float)site.Shape.DepthMeters;
            var cuts = site.Data.sections;
            // Correct the area of each inscribed polygon along Y only. X is
            // the measured jaw axis at every section, including the broad foot.
            float step = 2 * Mathf.PI / sides;
            float ratio = .86f * step / Mathf.Sin(step);
            for (int i = cuts.Length - 1; i >= 0; --i)
            {
                var from = cuts[i];
                var to = i == 0 ? null : cuts[i-1];
                float start = 1 - (float)from.u;
                float end = to == null ? (float)site.Data.exitM/length : 1 - (float)to.u;
                int rows = Mathf.CeilToInt((end-start)*24);
                for (int row = 0; row < rows; ++row)
                {
                    float f = (float)row / rows;
                    float t = Mathf.Lerp(start,end,f);
                    float radius = Mathf.Lerp((float)from.radiusM,(float)(to?.radiusM ?? 0),f);
                    FunnelSection(bottom + length*t, t, radius, ratio);
                }
            }
            FunnelSection(bottom + (float)site.Data.exitM, (float)site.Data.exitM/length, 0, ratio);
        }

        void FunnelSection(float z, float t, float radius, float ratio)
        {
            int first = points.Count;
            Ring(z,radius,ratio*radius,default);
            float offset = .038f*Mathf.Sin(16*t+.7f) - .026f*Mathf.Cos(8*t);
            float skew = .081f*Mathf.Cos(12*t-1) + .039f*Mathf.Sin(29*t);
            float fold = .021f*Mathf.Sin(36*t+1);
            for (int j = 0; j < count; ++j)
            {
                var d = count == 1 ? default : circle[j * circle.Length / sides];
                // Bend each vertical chord without changing its length. The
                // third harmonic redistributes area without moving either jaw.
                var p = points[first+j];
                p.y += ratio*radius*(d.y*d.y*(offset + skew*d.x) + fold*d.y*(1-4*d.x*d.x));
                p.z += .063f*p.y;
                points[first+j] = p;

                // Long, gently twisting streaks interrupt the short keratin
                // layers. Oxidation follows their edges partway down the side.
                float streak = Mathf.Sin(6.7f*d.x - 2.5f*d.y + 2.2f*t);
                float seam = Mathf.Cos(3.1f*d.x + 4.8f*d.y - 1.4f*t);
                float layer = t + .035f*d.x - .058f*d.x*d.y + .023f*streak;
                float light = .45f + .14f*streak + .12f*seam
                    + .108f*Mathf.Cos(27*layer + 8*t*t + 1.8f*d.y)
                    + .078f*Mathf.Sin(53*layer - 3*d.x);
                var wax = Color.Lerp(new Color(.415f,.235f,.122f,.16f),
                    new Color(.82f,.654f,.41f,.29f),light);
                var oxide = Color.Lerp(new Color(.031f,.014f,.009f,.055f),
                    new Color(.124f,.065f,.038f,.125f),light);
                float edge = t + .047f*seam - .036f*streak + .021f*d.x
                    + .026f*Mathf.Sin(7*d.y + 4*d.x);
                colors[first+j] = Color.Lerp(wax,oxide,PoreMotion.Ease(.72f,.932f,edge));
            }
        }

        // Keep a finite contact ring on a cancelled last sample, even when
        // converting the session's double-precision neck to render vertices.
        const float MinimumNeckM = .000001f;

        void Drop(SkinSite site, in PartState part, float lip, bool compact)
        {
            var fractions = MassMotion.DropFractions(part,site.Shape);
            double volume = site.Data.volumeM3;
            float radius = (float)Math.Pow(3 * volume * fractions.Outside / (4*Math.PI),1d/3);
            float length = part.Linked ? (float)(site.Data.bridgeLengthM * Math.Pow(part.Path,1d/3)) : 0;
            float neck = part.Linked ? (float)Math.Sqrt(volume * fractions.Bridge / (Math.PI * length)) : 0;
            if (part.Linked && part.Neck > 0) neck = Mathf.Max(MinimumNeckM,neck);
            var baseColor = new Color(.71f,.49f,.25f,.73f);
            var tipColor = new Color(.94f,.82f,.57f,.9f);
            Ring(lip,0,0,baseColor);
            if (part.Linked)
            {
                Ring(lip,neck,neck,baseColor);
                Ring(lip+length,neck,neck,baseColor);
            }
            // r²(t) = (a² + (4R² − 3a²)t)(1−t). The integral over height
            // 2R gives exactly 4πR³/3 outside the cylindrical bridge.
            int rows = compact ? 12 : 24;
            for (int i = 1; i <= rows; ++i)
            {
                float t = .5f * (1 - Mathf.Cos(i * Mathf.PI / rows));
                float a2 = neck * neck;
                float r = Mathf.Sqrt((a2 + (4*radius*radius - 3*a2)*t) * (1-t));
                Ring(lip+length+2*radius*t,r,r,Color.Lerp(baseColor,tipColor,Mathf.Sqrt(t)));
            }
        }

        // Circular arc of a given length and end deflection. Restrict its
        // angle to keep the surface from turning back through its support.
        static float Rise(float angle)
        {
            float half = Mathf.Sin(.5f*angle);
            return 2*half*half;
        }

        static float ArcAngle(float length, float lift)
        {
            if (lift <= 0 || length <= 0) return 0;
            float lo = 0, hi = 1.5f;
            for (int i = 0; i < 18; ++i)
            {
                float mid = (lo + hi) * .5f;
                if (Rise(mid)*length < mid*lift) lo = mid;
                else hi = mid;
            }
            return .5f*(lo+hi);
        }

        void Filament(SkinSite site, in PartState part, float lip, bool compact)
        {
            var shape = site.Shape;
            float length = (float)(shape.LengthM * part.Path);
            float b = (float)shape.BodyRadiusM(part);
            // RadiusM is recorded only on reaching full flow. Before then
            // the initial ratio gives the same base with no jump at f=1.
            float a = part.Path < 1 ? b*(float)shape.BaseRatio :
                part.Linked ? Mathf.Max(MinimumNeckM,(float)part.NeckRadiusM) : 0;
            if (length < b)
            {
                // A tiny portion starts as a cap, not a wide, paper-thin disk.
                float scale = Mathf.Pow(length/b,1f/3);
                a *= scale;
                b *= scale;
                length /= scale*scale;
            }
            var offset = new Vector3(part.Bend.X,part.Bend.Y,part.Bend.Z);
            var bend = new Vector3(Vector3.Dot(offset,site.Right),Vector3.Dot(offset,site.Down),0);
            float shift = bend.magnitude;
            var along = shift > 0 ? bend/shift : Vector3.right;
            var across = Vector3.Cross(Vector3.forward,along);
            float angle = Mathf.Min(ArcAngle(length,shift),.8f*length/b);
            float curveRadius = angle > 0 ? length/angle : 0;
            var start = Vector3.forward*lip;
            var creamy = new Color(.67f,.5f,.29f,.42f);
            var pale = new Color(.86f,.72f,.49f,.69f);
            if (a > 0) Section(start,default,default,creamy,true);
            int rows = compact ? 8 : 16;
            for (int i = 0; i <= 2*rows; ++i)
            {
                // Half-length frustum and paraboloid, with denser rings at
                // the rounded end. Each frame stays normal to the bent axis.
                float u = (float)i/rows;
                float t = i <= rows ? .5f*u : 1 - .5f*(2-u)*(2-u);
                float radius = i <= rows ? Mathf.Lerp(a,b,u) : b*(2-u);
                float turn = t*angle;
                float forward = angle > 0 ? curveRadius*Mathf.Sin(turn) : length*t;
                var centre = start + along*(curveRadius*Rise(turn)) + Vector3.forward*forward;
                var normal = along*Mathf.Cos(turn) - Vector3.forward*Mathf.Sin(turn);
                Section(centre,normal*radius,across*radius,Color.Lerp(creamy,pale,t),radius == 0);
            }
        }

        // Half-widths of the torn margins, sampled along the unbent sheet.
        // Both LODs keep each notch and the centre of the gripping edge.
        static readonly Vector2[] FlakeMargins =
        {
            new(.44f,.41f), new(.58f,.44f), new(.67f,.52f), new(.79f,.55f), new(.77f,.72f),
            new(.95f,.79f), new(.99f,.85f), new(.89f,.94f), new(.93f,.99f), new(1,.90f),
            new(.97f,.68f), new(.96f,.93f), new(.79f,.98f), new(.82f,1), new(.95f,.94f),
            new(.99f,.96f), new(1,.99f), new(.95f,.92f), new(.88f,.96f), new(.81f,.98f),
            new(.72f,.99f), new(.64f,.95f), new(.58f,.84f), new(.50f,.77f), new(.42f,.61f)
        };
        static readonly float[] FlakeAcross = { -1, -.85f, -.5f, -.25f, 0, .25f, .5f, .85f, 1 };
        readonly List<Vector2> FlakeUV = new(882);

        void Flake(SkinSite site, in PartState part,float fold, bool compact)
        {
            var data = site.Data;
            float length = (float)data.lengthM;
            float width = (float)data.widthM;
            float thickness = (float)data.thicknessM;
            float f = site.Active ? (float)part.Path : 0;
            float raised = part.Linked ? 1 - (float)site.Pose.Pressure :
                part.Owner is Owner.Jaws or Owner.Strip ? 1 : part.Owner == Owner.InFlight ? fold : 0;
            float angle = ArcAngle(length*f, (float)data.heightM*raised);
            float phase = (site.Site & 15) * (Mathf.PI / 8);
            int steps = compact ? 1 : 2;
            int rows = (FlakeMargins.Length-1) * steps;
            int stride = 2 * FlakeAcross.Length;
            FlakeUV.Clear();
            for (int i = 0; i <= rows; ++i)
            {
                float u = (float)i/rows;
                int k = i/steps;
                var margin = i%steps == 0 ? FlakeMargins[k] : (FlakeMargins[k] + FlakeMargins[k+1]) * .5f;
                for (int j = 0; j < FlakeAcross.Length; ++j)
                {
                    float t = FlakeAcross[j], t2 = t*t;
                    float y = .5f*width*t*(t < 0 ? margin.x : margin.y);
                    // Trim opposite corners. At t=0 the arc and the pair of
                    // grip points are precisely those exported by Blender.
                    float cut = t < 0 ? Mathf.Lerp(.003f,-.069f,u) : Mathf.Lerp(.026f,-.010f,u);
                    float s = u + t2*cut;
                    float free = s < f ? 1 - s/f : 0;
                    float sweep = angle * (1 - .115f*t2*(.72f+.65f*t));
                    float radius = sweep > 0 ? length*f/sweep : 0;
                    float turn = sweep*free;
                    var normal = new Vector3(Mathf.Sin(turn),0,Mathf.Cos(turn));
                    float x = turn > 0 ? (f-.5f)*length - radius*normal.x : (s-.5f)*length;
                    var bottom = new Vector3(x,y,radius*Rise(turn));

                    // The folds stay in material coordinates. Their underside
                    // settles on the skin at the front and under full pressure.
                    float wave = .55f*Mathf.Sin(22*s+4*t+phase) + .45f*Mathf.Sin(44*s-7*t+phase);
                    float run = Mathf.Min(1,8*s);
                    bottom += normal * (thickness*.17f*(1+wave)*run*free*raised);
                    float depth = thickness * (1-.76f*t2*t2*t2) * (1+(.15f*wave-.026f)*run);
                    float density = site.Active ? .39f + .38f*raised*free + .24f*wave - .24f*t2 :
                        .12f + .12f*wave;
                    var tone = Color.Lerp(new Color(.68f,.46f,.37f,.06f),new Color(.94f,.865f,.75f,.18f),density);
                    int n = points.Count;
                    points.Add(bottom);
                    points.Add(bottom + normal*depth);
                    colors.Add(tone * new Color(.93f,.90f,.88f,.72f));
                    colors.Add(tone);
                    FlakeUV.Add(new Vector2(s,t));
                    FlakeUV.Add(new Vector2(s,t));

                    // Paired vertices, opposite winding, shared closed rim.
                    if (i > 0 && j > 0)
                    {
                        int a = n-2-stride;
                        Triangle(a,n-stride,n);
                        Triangle(a,n,n-2);
                        Triangle(a+1,n-1,n+1);
                        Triangle(a+1,n+1,n-stride+1);
                    }
                    if (i == 0 && j > 0) FlakeRim(n,n-2);
                    if (i == rows && j > 0) FlakeRim(n-2,n);
                    if (i > 0 && j == 0) FlakeRim(n-stride,n);
                    if (i > 0 && j == FlakeAcross.Length-1) FlakeRim(n,n-stride);
                }
            }
        }

        void FlakeRim(int a, int b)
        {
            Triangle(a,b,b+1);
            Triangle(a,b+1,a+1);
        }
    }
}
