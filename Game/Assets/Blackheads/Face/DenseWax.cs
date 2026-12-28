using UnityEngine;
using UnityEngine.Rendering;

namespace Blackheads.Face
{
    // One point-sampled row per layout slot. Column 7 maps compact draw
    // indices to slots. Neither shader path ever interprets a game ID.
    internal sealed class DenseWax
    {
        readonly PoreMotion[] pores;
        readonly Texture2D state;
        readonly Vector4[] rows;
        readonly Batch caps, bodies;
        readonly Transform head;
        readonly Camera camera;
        internal readonly bool Combined;
        internal int Caps { get; private set; }
        internal int Bodies { get; private set; }
        internal int Vertices => caps.Vertices*Caps+bodies.Vertices*Bodies;
        internal int Triangles => caps.Indices*Caps/3+bodies.Indices*Bodies/3;
        internal long Bytes => UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(state)+caps.Bytes+bodies.Bytes;
        bool dirty = true;

        // ToolsV2 uses the same uncut Tip as Dense. Read it once, in the
        // local frame (right, down, outward) used by the exported sections.
        internal static Vector3[] ReadTip(WaxTemplate template, out Color[] colors, out int[] triangles)
        {
            var copy = template.Make(false,1);
            try
            {
                var points = copy.vertices;
                colors = copy.colors;
                triangles = copy.triangles;
                for (int i = 0; i < points.Length; i++)
                {
                    var p = template.InverseBasis * points[i];
                    points[i] = new Vector3(p.x,-p.y,-p.z);
                    // The matte cap and waxier side keep their imported pigment.
                    colors[i].a = Mathf.Lerp(.12f,.58f,Mathf.InverseLerp(.05f,.52f,colors[i].r));
                }
                return points;
            }
            finally { LoopView.Free(copy); }
        }

        internal DenseWax(LoopView view, WaxTemplate template, PoreMotion[] pores, Material material,
            Material skin, bool combined)
        {
            head = view.transform;
            camera = view.Camera;
            this.pores = pores;
            Combined = combined || !SystemInfo.supportsInstancing;
            int count = Mathf.Max(1,pores.Length);
            state = new Texture2D(8,count,TextureFormat.RGBAFloat,false,true)
                { name = "Nose poses", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            rows = new Vector4[8*count];
            skin.SetTexture("_Dense",state);
            skin.SetFloat("_DenseSkin",1);
            material = new Material(material);
            material.SetTexture("_Micro",skin.GetTexture("_Micro"));
            material.SetFloat("_Feather",skin.GetFloat("_Feather"));
            caps = new Batch(template,material,state,head,true,Combined);
            bodies = new Batch(template,material,state,head,false,Combined);
            LoopView.Free(material);
        }

        // Repack only on a visibility or detail change. A moving pore still
        // changes one row, irrespective of how many bodies are resting.
        internal void Refresh()
        {
            int nc = 0, nb = 0;
            for (int i = 0; i < pores.Length; i++)
            {
                var pore = pores[i];
                if (pore.Visible)
                {
                    if (pore.Detailed) WriteIndex(nb++,1,i);
                    else WriteIndex(nc++,0,i);
                }
                if (!pore.Changed) continue;
                pore.Changed = false;
                int k = i*8;
                var pose = pore.Rigid;
                var origin = pore.Target.Position;
                var n = pore.Target.Normal;
                float phase = Mathf.Min(.765f,pore.Phase);
                Vector3 shift = PoreMotion.ReleaseOffset(phase,1.95f);
                origin -= n*(pore.Setback*(1-PoreMotion.Ease(.08f,.50f,phase)));
                origin += .001f*pore.Scale*(pore.Right*shift.x+pore.Up*shift.y+n*shift.z);
                Set(k,pose.position+pose.rotation*origin,pore.Tint);
                var q = pose.rotation*pore.Orientation;
                Set(k+1,new Vector3(q.x,q.y,q.z),q.w);
                Set(k+2,new Vector3(pore.Opening,pore.Recovery,pore.WallDepthMm),pore.RadiusMm);
                Set(k+3,n,pore.Phase);
                Set(k+4,new Vector3(PoreMotion.Ease(.15f,.74f,phase),
                    PoreMotion.Ease(.50f,.625f,phase)*(1-PoreMotion.Ease(.64f,.765f,phase)),
                    pore.Scale),pore.Detached ? 1 : 0);
                if (pore.Detached && !pore.Carried)
                {
                    var drop = Vector3.ProjectOnPlane(new Vector3(.00016f,-.00019f,0),n);
                    var f = pore.Flight;
                    Set(k+5,Vector3.Lerp(f.Root,f.Support,.16f)+drop,Mathf.SmoothStep(0,1,(pore.SinceDetach-.065f)/.11f));
                    Set(k+6,f.Support+drop,pore.RadiusMm);
                }
                else Set(k+5,default,0);
            }
            Caps = nc;
            Bodies = nb;
            if (dirty)
            {
                state.SetPixelData(rows,0);
                state.Apply(false,false);
                dirty = false;
            }
        }

        void Set(int i, Vector3 v, float w)
        {
            var value = new Vector4(v.x,v.y,v.z,w);
            if (rows[i].Equals(value)) return;
            rows[i] = value;
            dirty = true;
        }

        void WriteIndex(int index, int channel, int slot)
        {
            int i = index*8+7;
            if (rows[i][channel] == slot) return;
            rows[i][channel] = slot;
            dirty = true;
        }

        internal void SetBlade(Vector4 centre, Vector4 across, Vector4 travel)
        {
            SpatulaView.SetContact(caps.Material,centre,across,travel);
            SpatulaView.SetContact(bodies.Material,centre,across,travel);
        }

        internal void Draw(Vector4 point, Vector4 axis)
        {
            caps.Draw(head,camera,Caps,point,axis);
            bodies.Draw(head,camera,Bodies,point,axis);
        }

        internal void Dispose()
        {
            caps.Dispose();
            bodies.Dispose();
            LoopView.Free(state);
        }

        sealed class Batch
        {
            const int Chunk = 128;
            readonly WaxTemplate template;
            readonly Material material;
            internal Material Material => material;
            readonly bool cap, combined;
            readonly Matrix4x4[] matrices;
            readonly MaterialPropertyBlock block;
            Mesh mesh;
            MeshRenderer renderer;
            int capacity, last;
            internal int Indices, Vertices;
            internal long Bytes => mesh ? UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(mesh) : 0;

            internal Batch(WaxTemplate template, Material source, Texture state, Transform head, bool cap, bool combined)
            {
                this.template = template;
                this.cap = cap;
                this.combined = combined;
                material = new Material(source) { enableInstancing = !combined };
                material.SetFloat("_Part",cap ? 3 : 4);
                material.SetTexture("_Dense",state);
                if (combined)
                {
                    var go = new GameObject(cap ? "Dense caps" : "Dense bodies",typeof(MeshFilter),typeof(MeshRenderer));
                    go.transform.SetParent(head,false);
                    renderer = go.GetComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                }
                else
                {
                    matrices = new Matrix4x4[Chunk];
                    block = new MaterialPropertyBlock();
                    Allocate(1);
                }
            }

            void Allocate(int copies)
            {
                if (mesh) LoopView.Free(mesh);
                mesh = template.Make(cap,copies);
                capacity = copies;
                Indices = (int)mesh.GetIndexCount(0)/copies;
                Vertices = mesh.vertexCount/copies;
                if (renderer) renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
            }

            internal void Draw(Transform head, Camera camera, int count, Vector4 point, Vector4 axis)
            {
                material.SetVector("_Contact",point);
                material.SetVector("_Axis",axis);
                if (combined)
                {
                    renderer.enabled = count > 0;
                    if (count == 0 || last == count) return;
                    if (count > capacity) Allocate(cap ? count : Mathf.NextPowerOfTwo(count));
                    var sub = new SubMeshDescriptor(0,Indices*count) { bounds = mesh.bounds, vertexCount = Vertices*count };
                    mesh.SetSubMesh(0,sub,MeshUpdateFlags.DontRecalculateBounds);
                    last = count;
                    return;
                }
                if (count == 0) return;
                var matrix = head.localToWorldMatrix;
                if (matrices[0] != matrix)
                    for (int i = 0; i < Chunk; ++i) matrices[i] = matrix;
                var rp = new RenderParams(material) { camera = camera, matProps = block,
                    worldBounds = new Bounds(head.position,Vector3.one*.20f),
                    shadowCastingMode = ShadowCastingMode.Off, lightProbeUsage = LightProbeUsage.Off };
                for (int start = 0; start < count; start += Chunk)
                {
                    block.SetFloat("_First",start);
                    Graphics.RenderMeshInstanced(rp,mesh,0,matrices,Mathf.Min(count-start,Chunk));
                }
            }

            internal void Dispose()
            {
                if (renderer) LoopView.Free(renderer.gameObject);
                if (mesh) LoopView.Free(mesh);
                LoopView.Free(material);
            }
        }
    }
}
