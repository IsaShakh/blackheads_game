using System;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blackheads.Face
{
    // One renderer for the shell, reverse and common edge. This view never owns
    // parts. CarrierSlots resolves the snapshot against the mesh of this frame.
    internal sealed class StripView : IDisposable
    {
        readonly LoopView loop;
        readonly StripMesh body = new();
        readonly Mesh mesh = new() { name = "Strip" };
        readonly Material paper;
        readonly MeshRenderer renderer;
        readonly Color32[] contact;
        Vector3[] last;
        long run, sequence;
        int carrier, shaded = -1;

        internal bool Visible => renderer && renderer.enabled;
        internal Vector3 Tab => body.Tab;
        internal Vector3 Node(int row,int col) => body.Node(row,col);
        internal int SupportRays => body.SupportRays;
        internal float SeatHeight(Vector2 uv,Vector3 point,Vector3 normal,System.Collections.Generic.List<Vector3> offsets) =>
            body.SeatHeight(uv,point,normal,offsets);

        internal StripView(LoopView loop,Shader shader)
        {
            this.loop = loop;
            paper = new Material(shader) { name = "Strip" };
            mesh.MarkDynamic();
            mesh.vertices = body.Positions;
            mesh.SetUVs(0,body.UV);
            mesh.triangles = body.Indices;
            contact = new Color32[body.Positions.Length];
            renderer = loop.AddMesh(mesh,paper);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
        }

        internal void Apply(in ToolPose pose,StripSheet sheet)
        {
            var current = loop.Session.Current;
            if (!renderer || !pose.Valid || pose.Tool != ToolCode.Strip || pose.Run != current.Run ||
                pose.Points?.Length != 40 || pose.Factors?.Length != 9 ||
                sheet != null && (sheet.Id != pose.CarrierId || sheet.Zone != loop.Character.ActiveZoneId))
            {
                Clear();
                return;
            }
            int id = sheet?.Id ?? 0;
            if (Visible && run == pose.Run && carrier == id && last == pose.Points &&
                sequence == current.Sequence) return;
            if (run != pose.Run || carrier != id) shaded = -1;
            run = pose.Run;
            carrier = id;
            sequence = current.Sequence;
            last = pose.Points;
            body.Update(loop,pose,sheet);
            mesh.vertices = body.Positions;
            mesh.normals = body.Normals;
            mesh.RecalculateBounds();
            ShadeMounts(current);
            var f = pose.Factors;
            paper.SetVector("_Fold",new Vector4(f[1]*1000,f[5]*1000,f[0],sheet?.Back == true ? 1 : 0));
            renderer.enabled = true;
        }

        // The small contact shadows travel in material space. A mount persists
        // after dismissal, so exclude archived sheets as well as other tools.
        void ShadeMounts(Snapshot current)
        {
            if (shaded == current.Mounts.Count) return;
            shaded = current.Mounts.Count;
            Array.Clear(contact,0,contact.Length);
            for (int n=0;carrier != 0 && n<shaded;n++)
            {
                var m = current.Mounts[n];
                if (m.CarrierId != carrier || !loop.Session.TryRead(m.Key,out var part) ||
                    part.Owner != Owner.Strip || part.CarrierId != carrier) continue;
                float r = part.Kind == 8 ? .36f : .64f;
                for (int i=0;i<StripMesh.Layer;i++)
                {
                    var uv = body.UV[i];
                    float x = uv.x-m.LocalM.X*1000, y = uv.y-m.LocalM.Y*1000;
                    float weight = 1-(x*x+y*y)/(r*r);
                    if (weight>0) contact[i].r = (byte)Mathf.Max(contact[i].r,255*weight*weight);
                }
            }
            mesh.colors32 = contact;
        }

        // Use the original 48 T7 triangles and their stored barycentric weights.
        // On the second half B is one step back, hence the reversed tangent.
        internal bool TryMount(in Mount seat,out Vector3 point,out Vector3 normal,out Vector3 along)
        {
            point = normal = along = default;
            var w = seat.Weights;
            if (!Visible || carrier == 0 || seat.CarrierId != carrier || seat.Key.Run != run ||
                (uint)seat.Triangle>=48 || !(w.X>=0 && w.Y>=0 && w.Z>=0) ||
                !(Mathf.Abs(w.X+w.Y+w.Z-1)<.0001f)) return false;
            Resolve(seat.Triangle,w.X,w.Y,w.Z,out point,out normal,out along);
            return normal.sqrMagnitude>.99f && along.sqrMagnitude>.99f;
        }

        // A linked part can meet the reverse before it has a confirmed Mount.
        internal void Sample(Vector2 uvM,out Vector3 point,out Vector3 normal,out Vector3 along)
        {
            float u = Mathf.Clamp(1000*uvM.x,0,12), v = Mathf.Clamp(500*uvM.y+1,0,2);
            int col = Mathf.Max(0,Mathf.CeilToInt(u)-1), row = Mathf.Max(0,Mathf.CeilToInt(v)-1);
            float x = u-col, y = v-row;
            int half = x+y>1 ? 1 : 0;
            if (half != 0) { x = 1-x; y = 1-y; }
            Resolve(2*(12*row+col)+half,1-x-y,x,y,out point,out normal,out along);
        }

        void Resolve(int triangle,float a,float b,float c,out Vector3 point,out Vector3 normal,out Vector3 along)
        {
            int row = triangle/24, col = triangle/2%12, half = triangle%2;
            var first = Node(row+half,col+half);
            var second = Node(row+half,col+1-half);
            var third = Node(row+1-half,col+half);
            point = a*first+b*second+c*third;
            along = (half == 0 ? second-first : first-second).normalized;
            normal = Vector3.Cross((third-first)*1000,(second-first)*1000).normalized;
        }

        internal void Clear()
        {
            if (renderer) renderer.enabled = false;
            body.Clear();
            carrier = 0;
            shaded = -1;
            last = null;
        }

        public void Dispose()
        {
            Clear();
            if (renderer) LoopView.Free(renderer.gameObject);
            LoopView.Free(mesh);
            LoopView.Free(paper);
        }
    }
}
