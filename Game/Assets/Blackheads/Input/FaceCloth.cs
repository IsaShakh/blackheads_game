using System.IO;
using Blackheads.Session;
using UnityEngine;
using V3 = System.Numerics.Vector3;

namespace Blackheads.Gestures
{
    // Geometry-only reader for the unloaded working ply in Sheet.bytes (BH21).
    // No drape, material or visible slot is allocated during the isolated trial.
    internal sealed class FaceCloth
    {
        readonly Vector2[] vertices;
        readonly bool[] working;
        readonly ushort[] indices;

        internal FaceCloth(TextAsset sheet)
        {
            using var file = new BinaryReader(new MemoryStream(sheet.bytes,false));
            if (file.ReadUInt32()!=0x31324842) throw new InvalidDataException("sheet version");
            int count = file.ReadInt32(), faces = file.ReadInt32();
            vertices = new Vector2[count];
            working = new bool[count];
            for (int i=0;i<count;++i)
            {
                file.BaseStream.Position = 24+56*i;
                float x = file.ReadSingle();
                file.ReadSingle();
                vertices[i] = new Vector2(x,file.ReadSingle());
                file.BaseStream.Position += 40;
                working[i] = file.ReadSingle()!=0;
            }
            indices = new ushort[3*faces];
            for (int i=0;i<indices.Length;++i) indices[i] = file.ReadUInt16();
        }

        static float Cross(Vector2 u,Vector2 v) => u.x*v.y-u.y*v.x;
        int Triangle(Vector2 metres,out V3 weights)
        {
            weights = default;
            for (int i=0;i<indices.Length;i+=3)
            {
                int a = indices[i], b = indices[i+1], c = indices[i+2];
                if (!working[a] || !working[b] || !working[c]) continue;
                var u = vertices[b]-vertices[a];
                var v = vertices[c]-vertices[a];
                var delta = metres*1000-vertices[a];
                float det = Cross(u,v);
                if (Mathf.Abs(det)<1e-7f) continue;
                float y = Cross(delta,v)/det, z = Cross(u,delta)/det;
                if (y < -1e-5f || z < -1e-5f || y+z > 1.00001f) continue;
                var w = V3.Max(V3.Zero,new V3(1-y-z,y,z));
                weights = w/(w.X+w.Y+w.Z);
                return i/3;
            }
            return -1;
        }

        // The V1 tissue stroke picks up a landed 01. Preserve its rotation
        // relative to the reference ply, whose local +Z follows the skin normal.
        internal bool TryBind(LandingData landing,Vector2 point,float radius,Transform head,Camera view,out Mount mount)
        {
            mount = default;
            if (!(point.magnitude<=.00350001f)) return false;
            int face = Triangle(point,out var weights);
            if (face<0) return false;
            for (int i=0;i<8;i++)
            {
                float a = i*Mathf.PI/4;
                if (Triangle(point+radius*new Vector2(Mathf.Cos(a),Mathf.Sin(a)),out _)<0) return false;
            }
            var n = new Vector3(landing.Normal.X,landing.Normal.Y,landing.Normal.Z);
            var tangent = new Vector3(landing.Tangent.X,landing.Tangent.Y,landing.Tangent.Z);
            var right = Vector3.Cross(n,head.InverseTransformDirection(view.transform.up)).normalized;
            if (right==Vector3.zero) right = head.InverseTransformDirection(view.transform.right);
            var ply = Quaternion.LookRotation(n,Vector3.Cross(n,right));
            var q = Quaternion.Inverse(ply)*Quaternion.LookRotation(tangent,-n);
            mount = new Mount(landing.Key,(int)ToolCode.Tissue,new V3(point.x,point.y,0),
                new System.Numerics.Quaternion(q.x,q.y,q.z,q.w),face,weights);
            return true;
        }
    }
}
