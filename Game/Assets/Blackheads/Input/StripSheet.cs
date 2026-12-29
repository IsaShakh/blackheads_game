using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;
using Target = Blackheads.Gestures.NoseLayout.Target;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Gestures
{
    // One visible end or corner in head-local metres. Returning default vetoes that part.
    public readonly struct StripPatch
    {
        public readonly Vector3 OffsetM, Axis;
        public readonly float RadiusM;
        public StripPatch(Vector3 offsetM, float radiusM, Vector3 axis) =>
            (OffsetM,RadiusM,Axis) = (offsetM,radiusM,axis.normalized);
    }

    // One K7 run owns the sheet, including the material coordinates of its underside.
    public sealed class StripSheet
    {
        public const int Rows = 2, Columns = 12;
        public const float Length = .012f, Width = .004f, TabLength = .002f;
        internal const double Step = .001, RowWidth = .002;
        internal readonly Target Site;
        internal readonly Vector3 Along, Across;
        internal readonly Vector3[] Grid = new Vector3[(Columns+1)*(Rows+1)];
        internal readonly Target[] Anchors = new Target[Rows*Columns];
        internal readonly double[,] Contact = new double[Rows,Columns];
        internal readonly PeelFront Front = new();
        public readonly string Zone;
        public readonly int Id;
        public IReadOnlyList<Vector3> Nodes { get; }
        public double Ready { get; internal set; }
        public bool Back { get; internal set; }
        public bool Held { get; internal set; }
        public double Position(int row) => Front.Lines[row].Position;
        public double Slack(int row) => Front.Lines[row].Slack;
        public double Tension(int row) => Front.Lines[row].Tension;
        public double Adhesion(int row,int column) => Contact[row,column];

        internal StripSheet(in Target site,Vector3 along,string zone,int id)
        {
            Site = site;
            Along = along;
            Across = Vector3.Cross(site.Normal,along).normalized;
            Zone = zone;
            Id = id;
            Nodes = Array.AsReadOnly(Grid);
        }

        internal static int Index(int row,int column) => row*(Columns+1)+column;
        internal Vector3 Node(int row,int column) => Grid[Index(row,column)];

        // Map a projected target into the two triangles of its material cell.
        // The diagonal joins (u+1,v) and (u,v+1). A shared edge belongs to the lower index.
        internal bool Locate(Vector3 p,PartKey key,out Mount seat)
        {
            seat = default;
            for (int row=0;row<Rows;row++)
            for (int col=0;col<Columns;col++)
            for (int half=0;half<2;half++)
            {
                var a = Node(row+half,col+half);
                var b = Node(row+half,col+1-half);
                var c = Node(row+1-half,col+half);
                var normal = Site.Normal;
                double det = Vector3.Dot(Vector3.Cross(b-a,c-a),normal);
                if (det<1e-10) return false;
                double x = Vector3.Dot(Vector3.Cross(p-a,c-a),normal)/det;
                double y = Vector3.Dot(Vector3.Cross(b-a,p-a),normal)/det;
                if (x<-.00001 || y<-.00001 || x+y>1.00001) continue;
                x = Math.Clamp(x,0,1);
                y = Math.Clamp(y,0,1-x);
                var weights = new V3((float)(1-x-y),(float)x,(float)y);
                double u = (col+(half==0 ? x : 1-x))*Step;
                double v = (row+(half==0 ? y : 1-y)-1)*RowWidth;
                // Remove sub-micron raycast noise at equal K3 crossings.
                var local = new V3((float)Math.Round(u,7),(float)Math.Round(v,7),0);
                int triangle = 2*(row*Columns+col)+half;
                seat = new Mount(key,Id,local,System.Numerics.Quaternion.Identity,triangle,weights);
                return true;
            }
            return false;
        }

        // Integral of a disk in the oriented rectangle between its centre and (x,y).
        static double Quarter(double x,double y,double radius)
        {
            double sign = Math.Sign(x)*Math.Sign(y);
            x = Math.Min(radius,Math.Abs(x));
            y = Math.Min(radius,Math.Abs(y));
            double r2 = radius*radius;
            double split = Math.Min(x,Math.Sqrt(Math.Max(0,r2-y*y)));
            double Arc(double d) => .5*(d*Math.Sqrt(Math.Max(0,r2-d*d))+r2*Math.Asin(d/radius));
            return sign*(split*y+Arc(x)-Arc(split));
        }

        internal double Coverage(double u,double v,double radius)
        {
            double covered = 0;
            for (int row=0;row<Rows;row++)
            for (int col=0;col<Columns;col++)
            {
                double x = col*Step-u, y = (row-1)*RowWidth-v;
                if (x>=radius || y>=radius || x+Step<=-radius || y+RowWidth<=-radius) continue;
                double area = Quarter(x+Step,y+RowWidth,radius)-Quarter(x,y+RowWidth,radius)
                    -Quarter(x+Step,y,radius)+Quarter(x,y,radius);
                covered += area*Contact[row,col];
            }
            return Math.Clamp(covered/(Math.PI*radius*radius),0,1);
        }
    }
}
