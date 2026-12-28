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
        int[] faces;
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
            faces = null;
        }

        internal void Build(Mesh mesh, in SkinSite site, in PartState part)
        {
            // The closed cover and the weak fill belong to SkinField.
            if (!site.Active && site.Kind != 10) return;
            if (part.Linked && part.Path == 0 && site.Kind is 2 or 3 or 4 or 5 or 9) return;
            points.Clear();
            colors.Clear();
            indices.Clear();
            count = 0;
            sides = site.LowDetail ? 16 : 32;
            float lip = part.Linked ? SkinRelief.ExitM(site,part) : 0;
            switch (site.Kind)
            {
                case 1:
                    tip ??= DenseWax.ReadTip(template,out pigment,out faces);
                    for (int i = 0; i < tip.Length; i++)
                        points.Add(PoreMotion.RetainedTip(tip[i],site.Shape,(float)part.Volume) + Vector3.forward * lip);
                    colors.AddRange(pigment);
                    indices.AddRange(faces);
                    break;
                case 2:
                case 3:
                case 4:
                    Ovoid(site,part,lip);
                    break;
                case 6:
                    Funnel(site,part,lip);
                    break;
                default: return;
            }
            mesh.SetVertices(points);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();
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

        void Ovoid(SkinSite site, in PartState part, float lip)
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
            int rows = site.LowDetail ? 12 : 24;
            for (int i = 0; i <= rows; ++i)
            {
                float t = .5f * (1 - Mathf.Cos(i * Mathf.PI / rows));
                float r = Mathf.Sqrt(4*t*(1-t));
                // Narrow the leading face of 03 while conserving each area.
                float front = Mathf.Max(0,2*t-1);
                float d = macro ? 1 - .18f * front * front : 1;
                float b = rigid ? grain.Y : radius * (macro ? .81f : .87f) / d;
                Color pigment = rigid ? new Color(.93f,.81f,.58f,.44f) :
                    macro ? new Color(.83f,.62f,.39f,.39f) : new Color(.88f,.69f,.48f,.51f);
                Ring(lip+bottom+length*t,radius*r*d,b*r,pigment);
            }
        }

        // The soft end of 06 is broad. Its last point follows the remaining
        // travel, independently of the depth of the permanent funnel.
        static readonly (float t, float radius)[] FunnelSections =
        {
            (0,0),(.026f,.52f),(.065f,.76f),(.15f,.95f),(.25f,1),(.375f,.89f),
            (.5f,.86f),(.68f,.92f),(.77f,.89f),(.84f,.93f),(.93f,.90f),
            (.974f,.76f),(1,.52f),(1.02f,0)
        };

        void Funnel(SkinSite site, in PartState part, float lip)
        {
            float bottom = lip - (float)MassMotion.FunnelRemainingM(part,site.Shape);
            foreach (var (t,width) in FunnelSections)
            {
                float a = .5f * (float)site.Shape.BodyWidthM * width;
                float tone = .77f + .06f * Mathf.Cos(29*t);
                var color = Color.Lerp(new Color(tone,.69f*tone,.43f*tone,.29f),
                    new Color(.063f,.032f,.024f,.09f),PoreMotion.Ease(.83f,.98f,t));
                Ring(bottom + t*(float)site.Shape.DepthMeters,a,.86f*a,color);
            }
        }
    }
}
