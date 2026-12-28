using System;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Rendering.VertexAttribute;

namespace Blackheads.Face
{
    // Barycentrics refer to this export, never to the Blender vertex numbering.
    public readonly struct TissueAnchor
    {
        public readonly int Triangle;
        public readonly Vector3 Weights;

        internal TissueAnchor(int triangle, Vector3 weights)
        {
            Triangle = triangle;
            Weights = weights;
        }
    }

    internal sealed class TissueSheet : IDisposable
    {
        struct Surface
        {
            public Vector4 rest, normal;
        }

        public readonly Mesh Mesh;
        public readonly Vector2 InkMm;
        public readonly TissueAnchor Ink;
        readonly Surface[] reference;
        internal TissueDrape job;

        public TissueSheet(TextAsset sheet, Mesh collider, int capacity = 3)
        {
            using var file = new BinaryReader(new MemoryStream(sheet.bytes, false));
            if (file.ReadUInt32() != 0x31324842) throw new InvalidDataException("Unknown tissue export");
            int count = file.ReadInt32(), faces = file.ReadInt32(), modes = file.ReadInt32();
            InkMm = new Vector2(file.ReadSingle(), file.ReadSingle());
            if (count < 3 || count > 65535 || faces != 2*count-4 || modes < 1 || modes > 32 ||
                file.BaseStream.Length != 24 + count*56 + faces*6 + modes*(73*4 + count*4))
                throw new InvalidDataException("Damaged tissue export");

            reference = new Surface[count];
            Mesh = new Mesh { name = "Folded tissue" };
            Mesh.MarkDynamic();
            Mesh.SetVertexBufferParams(count, new VertexAttributeDescriptor(Position),
                new VertexAttributeDescriptor(Normal), new VertexAttributeDescriptor(VertexAttribute.Color,dimension:1), new VertexAttributeDescriptor(TexCoord0, dimension:4, stream:1),
                new VertexAttributeDescriptor(TexCoord1, dimension:4, stream:1));
            try
            {
                job.samples = Buffer<TissueDrape.Sample>(count);
                job.output = Buffer<TissueDrape.Vertex>(count);
                job.plugs = Buffer<TissueDrape.Plug>(capacity);
                job.wax = Buffer<float3>(capacity*TissueDrape.PlugSize);
                job.patch = Buffer<TissueDrape.Triangle>(faces);
                job.cells = Buffer<int2>(TissueDrape.Cells*TissueDrape.Cells);
                job.vertNext = Buffer<int>(count);
                job.triNext = Buffer<int>(faces);
                job.feather = Buffer<float>(count);
                job.indices = Buffer<int>(faces*3);
                job.modes = Buffer<short>(modes*count*2);
                job.weights = Buffer<float>(modes*73);
                job.skin = Buffer<float3>(collider.vertexCount);
                job.projected = Buffer<float3>(collider.vertexCount);
                job.faces = new NativeArray<int>(collider.triangles, Allocator.Persistent);
                job.smooth = Buffer<float>(TissueDrape.Side*TissueDrape.Side);
                job.heights = Buffer<float>(job.smooth.Length);
                job.skin.Reinterpret<Vector3>().CopyFrom(collider.vertices);
                for (int i = 0; i < count; ++i)
                {
                    var p = new TissueDrape.Sample { rest = Read(), press = Read(),
                        drag = new float2(file.ReadSingle(),file.ReadSingle()), peel = file.ReadSingle() };
                    var n = Read();
                    reference[i].rest = new Vector4(p.rest.x,p.rest.y,p.rest.z,file.ReadSingle());
                    reference[i].normal = new Vector4(n.x,n.y,n.z,file.ReadSingle());
                    p.working = reference[i].normal.w;
                    job.samples[i] = p;
                }
                var triangles = new int[faces*3];
                for (int i = 0; i < triangles.Length; i++) triangles[i] = file.ReadUInt16();
                job.indices.CopyFrom(triangles);
                for (int i = 0; i < 73; i++)
                for (int j = 0; j < modes; j++)
                    job.weights[j*73 + i] = file.ReadSingle();
                var raw = file.ReadBytes(modes*count*4);
                job.modes.Reinterpret<byte>(2).CopyFrom(raw);
                Mesh.SetVertexBufferData(reference,0,0,count,1);
                Mesh.SetTriangles(triangles, 0, false);
                if (!TryBind(InkMm*.001f, out Ink)) throw new InvalidDataException("Missing working face");
            }
            catch { Dispose(); throw; }

            float3 Read() => new(file.ReadSingle(), file.ReadSingle(), file.ReadSingle());
            static NativeArray<T> Buffer<T>(int n) where T : struct => new(n, Allocator.Persistent);
        }

        internal void Upload()
        {
            job.Run();
            Mesh.SetVertexBufferData(job.output,0,0,job.output.Length,0,MeshUpdateFlags.DontRecalculateBounds);
            Mesh.bounds = new Bounds((Vector3)job.origin*.001f, Vector3.one*.065f);
        }

        public bool TryBind(Vector2 metres, out TissueAnchor anchor)
        {
            Vector2 point = metres*1000;
            anchor = default;
            if (!float.IsFinite(point.sqrMagnitude)) return false;
            for (int i = 0; i < job.indices.Length; i += 3)
            {
                int a = job.indices[i], b = job.indices[i+1], c = job.indices[i+2];
                if (reference[a].normal.w*reference[b].normal.w*reference[c].normal.w == 0) continue;
                var origin = Plane(a);
                var u = Plane(b)-origin;
                var v = Plane(c)-origin;
                float det = Cross(u,v);
                if (Mathf.Abs(det) < 1e-7f) continue;
                float y = Cross(point-origin,v)/det, z = Cross(u,point-origin)/det;
                if (y < -1e-5f || z < -1e-5f || y+z > 1.00001f) continue;
                // A point exactly on a shared edge may round just outside it.
                // K2 accepts only non-negative barycentric coordinates.
                var w = Vector3.Max(Vector3.zero,new Vector3(1-y-z,y,z));
                anchor = new TissueAnchor(i/3,w/(w.x+w.y+w.z));
                return true;
            }
            return false;

            Vector2 Plane(int j) => new(reference[j].rest.x, reference[j].rest.z);
            static float Cross(Vector2 a, Vector2 b) => a.x*b.y-a.y*b.x;
        }

        internal Vector3 Resolve(TissueAnchor anchor, out Vector3 normal)
        {
            int k = anchor.Triangle*3;
            var w = anchor.Weights;
            var a = job.output[job.indices[k]];
            var b = job.output[job.indices[k+1]];
            var c = job.output[job.indices[k+2]];
            normal = math.normalizesafe(a.normal*w.x+b.normal*w.y+c.normal*w.z);
            return a.position*w.x+b.position*w.y+c.position*w.z;
        }

        // Feed the existing four-ply contact solver in its own space (mm).
        // SkinParts retains its full render mesh. The contact buffer has a
        // fixed size, so sample longer ring grids across the entire body
        // and retain both extreme heights, including the thin flake edges.
        internal Vector3 FitBody(int slot,Quaternion local,List<Vector3> vertices,ref TissueDrape.Plug plug)
        {
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            int low = 0, high = 0, near = 0, far = 0;
            for (int i = 0; i < vertices.Count; ++i)
            {
                var p = local*vertices[i]*1000;
                vertices[i] = p;
                if (p.x < min.x) near = i;
                if (p.x > max.x) far = i;
                if (p.z < min.z) low = i;
                if (p.z > max.z) high = i;
                min = Vector3.Min(min,p);
                max = Vector3.Max(max,p);
            }
            plug.thickness = max.z-min.z;
            var pivot = new Vector3(Mathf.Lerp(min.x,max.x,.27f),(min.y+max.y)*.5f,min.z);
            // Seat compares wax.x to fractions of the reach from this pivot.
            plug.span = Mathf.Max(1e-5f,max.x-pivot.x);
            const int size = TissueDrape.PlugSize;
            int start = slot*size;
            for (int i = 0; i < size; ++i)
            {
                int k = vertices.Count <= size ? i%vertices.Count : i*(vertices.Count-1)/(size-1);
                job.wax[start+i] = vertices[k]-pivot;
            }
            if (vertices.Count > size)
            {
                job.wax[start+1] = vertices[low]-pivot;
                job.wax[start+2] = vertices[near]-pivot;
                job.wax[start+size-3] = vertices[far]-pivot;
                job.wax[start+size-2] = vertices[high]-pivot;
            }
            return pivot;
        }

        public void Dispose()
        {
            job.samples.Dispose();
            job.plugs.Dispose();
            job.wax.Dispose();
            job.patch.Dispose();
            job.output.Dispose();
            job.indices.Dispose();
            job.cells.Dispose();
            job.vertNext.Dispose();
            job.triNext.Dispose();
            job.feather.Dispose();
            job.modes.Dispose();
            job.weights.Dispose();
            job.skin.Dispose();
            job.projected.Dispose();
            job.faces.Dispose();
            job.smooth.Dispose();
            job.heights.Dispose();
            if (Application.isPlaying) UnityEngine.Object.Destroy(Mesh);
            else UnityEngine.Object.DestroyImmediate(Mesh);
        }
    }
}
