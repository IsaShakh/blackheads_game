using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blackheads.Face
{
    // One copy of the Tip shape keys. The cap contains the original triangles
    // above the cut plus a submerged skirt. No decimation at the silhouette.
    internal sealed class WaxTemplate
    {
        internal readonly Quaternion InverseBasis;
        internal readonly Vector3[] Clear;
        internal readonly int Root;
        readonly Vector3[] rest, normals, lifted, emerge, seat;
        readonly Color[] pigment;
        readonly int[] triangles;
        readonly Vector3 normal;

        internal WaxTemplate(FaceBinding.Target tip)
        {
            Mesh copy = Object.Instantiate(tip.Plug.GetComponent<MeshFilter>().sharedMesh);
            try
            {
                var source = new PoreMotion(tip,copy);
                InverseBasis = Quaternion.Inverse(Quaternion.LookRotation(-tip.Normal,source.Up));
                normal = tip.Normal;
                rest = copy.vertices;
                normals = copy.normals;
                pigment = copy.colors;
                triangles = copy.triangles;
                Root = source.RootIndex;
                emerge = source.Emerge;
                seat = source.Seat;
                var release = PoreMotion.ReleaseOffset(.765f,source.LengthMm);
                var shift = (source.Right*release.x+source.Up*release.y+normal*release.z)*.001f;
                Clear = new Vector3[rest.Length];
                for (int i = 0; i < rest.Length; ++i)
                {
                    rest[i] -= tip.Position;
                    Clear[i] = rest[i]+emerge[i]+shift;
                }
                copy.vertices = Clear;
                copy.RecalculateNormals();
                lifted = copy.normals;
            }
            finally { LoopView.Free(copy); }
        }

        internal Mesh Make(bool cap, int copies)
        {
            var remap = new Dictionary<int,int>();
            var indices = new List<int>();
            for (int k = 0; k < triangles.Length; k+=3)
            {
                if (cap && Below(k) && Below(k+1) && Below(k+2)) continue;
                for (int j = k; j < k+3; ++j)
                {
                    int v = triangles[j];
                    if (!remap.ContainsKey(v)) remap.Add(v,remap.Count);
                    indices.Add(remap[v]);
                }
            }
            int size = remap.Count*copies;
            var positions = new Vector3[size];
            var n = new Vector3[size];
            var colors = new Color[size];
            var key = new Vector4[size];
            var tail = new Vector3[size];
            var end = new Vector3[size];
            var faces = new int[copies*indices.Count];
            for (int j = 0; j < copies; ++j)
            {
                int offset = j*remap.Count;
                foreach (var kv in remap)
                {
                    int v = kv.Key, i = offset+kv.Value;
                    positions[i] = rest[v];
                    n[i] = normals[v];
                    colors[i] = pigment[v];
                    key[i] = emerge[v];
                    key[i].w = j;
                    tail[i] = seat[v];
                    end[i] = lifted[v];
                }
                for (int k = 0; k < indices.Count; ++k)
                    faces[j*indices.Count+k] = offset+indices[k];
            }
            var mesh = new Mesh();
            try
            {
                mesh.name = cap ? "Wax caps" : "Wax bodies";
                mesh.indexFormat = size > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.vertices = positions;
                mesh.normals = n;
                mesh.colors = colors;
                mesh.SetUVs(1,key);
                mesh.SetUVs(2,tail);
                mesh.SetUVs(3,end);
                mesh.triangles = faces;
                mesh.bounds = new Bounds(Vector3.zero,Vector3.one*.16f);
                return mesh;
            }
            catch
            {
                LoopView.Free(mesh);
                throw;
            }

            bool Below(int k) => Vector3.Dot(rest[triangles[k]],normal) < -.00025f;
        }
    }
}
