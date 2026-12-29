using System;
using System.Collections.Generic;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.Rendering;

namespace Blackheads.Face
{
    // One spring in the head frame. T6 supplies both inner faces, including slip.
    // The part between them remains the responsibility of SkinParts and the ledger.
    internal sealed class TweezersView : IToolView, IDisposable
    {
        readonly LoopView loop;
        readonly Material satin;
        readonly Branch left, right;
        ToolPose last;
        double released;
        long run;
        bool dirty, retracting, carrying, disposed;

        internal Vector3 Left { get; private set; }
        internal Vector3 Right { get; private set; }
        internal bool Visible => left.Metal && left.Metal.enabled && right.Metal && right.Metal.enabled;

        internal TweezersView(LoopView loop, Material metal)
        {
            this.loop = loop;
            satin = new Material(metal) { name = "Tweezer satin" };
            satin.SetFloat("_Part",5);
            left = new Branch(loop,metal,satin,-1);
            right = new Branch(loop,metal,satin,1);
        }

        public void Apply(in ToolPose pose, in Snapshot current)
        {
            if (disposed || pose.Tool != ToolCode.Tweezers || current == null || pose.Run != current.Run) return;
            if (run != pose.Run) Clear(run);
            run = pose.Run;
            if (!pose.Valid)
            {
                if (!last.Valid || retracting) return;
                released = pose.At;
                retracting = true;
                return;
            }

            if (pose.Key is not PartKey key || key.Run != run || !loop.Session.TryRead(key,out var part) ||
                !(part.Linked || part.Owner == Owner.Jaws || part.Owner == Owner.InFlight) ||
                pose.Points == null || pose.Points.Length != 4 || pose.Factors == null || pose.Factors.Length != 4 ||
                !(Mathf.Abs(pose.Normal.sqrMagnitude-1) < .001f) ||
                !(Mathf.Abs(pose.Tangent.sqrMagnitude-1) < .001f) ||
                !(Vector3.Cross(pose.Normal,pose.Tangent).sqrMagnitude > 1e-6f) ||
                !(pose.Factors[0] >= 0 && pose.Factors[0] <= 1) ||
                !(pose.Factors[3] > 0) || !float.IsFinite(pose.Factors[3])) return;
            var edge = pose.Tangent*(.5f*pose.Factors[3]);
            if (!((pose.Center-edge-pose.Points[0]).sqrMagnitude < 1e-14f) ||
                !((pose.Center+edge-pose.Points[1]).sqrMagnitude < 1e-14f)) return;
            carrying = !part.Linked;
            last = pose;
            retracting = false;
            dirty = true;
        }

        internal void Render()
        {
            if (disposed || !dirty && !retracting) return;
            dirty = false;
            var n = last.Normal;
            var side = Vector3.ProjectOnPlane(last.Tangent,n).normalized;
            var down = Vector3.Cross(n,side);
            var centre = last.Center;
            Left = last.Points[0];
            Right = last.Points[1];
            if (retracting)
            {
                // Invalid T6 poses carry no position. Release at the last accepted
                // section, open within the approach allowance, then lift away.
                float t = (float)(loop.Session.Timeline.ActiveSeconds-released);
                if (t >= .24f) { Clear(run); return; }
                float open = Mathf.SmoothStep(0,1,t/.055f);
                float rise = Mathf.Clamp01(t/.24f);
                // A just-released body rises out of the rim before it turns.
                // Withdraw along the tangent first so the shoulder clears its arc.
                // A slip leaves the body in the pore and keeps the slower retreat.
                float back = carrying ? rise*rise : rise*rise*rise;
                var retreat = .013f*rise*rise*rise*n-.016f*back*down;
                var spread = .000060f*last.Factors[0]*open*side;
                centre += retreat;
                Left += retreat-spread;
                Right += retreat+spread;
            }
            var frame = Quaternion.LookRotation(n,down);
            float tilt = Vector3.Dot(last.Tangent,n);
            left.Place(centre,frame,Left,side,n,tilt);
            right.Place(centre,frame,Right,side,n,tilt);
        }

        public void Clear(long run)
        {
            if (disposed || this.run != run) return;
            dirty = retracting = false;
            last = default;
            Left = Right = default;
            if (left.Metal) left.Metal.enabled = false;
            if (right.Metal) right.Metal.enabled = false;
        }

        public void Dispose()
        {
            if (disposed) return;
            Clear(run);
            disposed = true;
            left.Dispose();
            right.Dispose();
            LoopView.Free(satin);
        }

        // Millimetres from the inner pad centre along the bent spine. The two
        // strips converge into a common heel at 82 mm. The spine is 95 mm long.
        static readonly (float arc, float inner, float outer, float halfWidth, float bevel)[] Rows =
        {
            (-.035f,.009f,.041f,.032f,.006f), (-.032f,.003f,.047f,.039f,.007f),
            (-.026f,0,.050f,.042f,.008f), (0,0,.050f,.042f,.008f),
            (.026f,0,.050f,.042f,.008f), (.035f,.003f,.050f,.042f,.008f),
            // Flare clear of the bowed wax shoulder just above the T6 footprint.
            (.065f,.084f,.134f,.047f,.010f), (.12f,.170f,.237f,.056f,.012f),
            (.20f,.276f,.370f,.073f,.018f), (.28f,.347f,.459f,.095f,.022f),
            (.35f,.395f,.521f,.113f,.026f), (.62f,.462f,.630f,.152f,.034f),
            (1,.494f,.699f,.198f,.045f), (1.7f,.531f,.780f,.266f,.063f),
            (2.8f,.584f,.880f,.379f,.078f), (4.6f,.746f,1.10f,.612f,.094f),
            (7,.920f,1.36f,.954f,.104f), (10,1.06f,1.58f,1.41f,.112f),
            (16,1.19f,1.81f,2.13f,.120f), (22,1.225f,1.93f,2.52f,.125f),
            (31,1.18f,1.94f,2.73f,.13f), (45,.936f,1.72f,2.8f,.13f),
            (58,.537f,1.33f,2.8f,.13f), (70,.171f,.97f,2.8f,.13f),
            (77,.035f,.835f,2.8f,.13f), (82,0,.80f,2.8f,.13f),
            (92,0,.80f,2.8f,.13f), (93.4f,0,.79f,2.45f,.13f),
            (94.32f,0,.758f,1.78f,.127f), (94.8f,0,.693f,.932f,.12f),
            (94.965f,0,.57f,.30f,.105f)
        };

        // Rounded rectangular perimeter. The flat inside starts at vertex zero.
        const float C = .70710678f;
        static readonly (int x, int y, float nx, float ny)[] Rim =
        {
            (-1,0,-1,0), (-1,-1,-1,0), (-1,-1,-C,-C), (-1,-1,0,-1),
            (0,-1,0,-1), (1,-1,0,-1), (1,-1,C,-C), (1,-1,1,0),
            (1,0,1,0), (1,1,1,0), (1,1,C,C), (1,1,0,1),
            (0,1,0,1), (-1,1,0,1), (-1,1,-C,C), (-1,1,-1,0)
        };

        sealed class Branch : IDisposable
        {
            readonly int sign;
            readonly Mesh mesh;
            readonly Vector3[] points = new Vector3[Rows.Length*Rim.Length+2];
            readonly Vector3[] normals = new Vector3[Rows.Length*Rim.Length+2];
            internal readonly MeshRenderer Metal;
            Vector3 shape;

            internal Branch(LoopView loop, Material metal, Material satin, int sign)
            {
                this.sign = sign;
                mesh = new Mesh { name = sign < 0 ? "Tweezer Left" : "Tweezer Right" };
                mesh.MarkDynamic();
                var polished = new List<int>();
                var brushed = new List<int>();
                var uv = new Vector2[points.Length];
                void Face(List<int> to,int a,int b,int c)
                {
                    to.Add(a);
                    to.Add(sign > 0 ? b : c);
                    to.Add(sign > 0 ? c : b);
                }
                int step = Rim.Length;
                for (int i=0;i<Rows.Length;i++)
                for (int j=0;j<step;j++)
                {
                    int a = i*step+j, b = i*step+(j+1)%step;
                    // Keep the entire heel on the steel portion of Skin.shader.
                    uv[a] = new Vector2(.42f*Rim[j].nx,.4f+.10f*Rows[i].arc);
                    if (i==0) Face(polished,points.Length-2,b,a);
                    if (i==Rows.Length-1) { Face(brushed,points.Length-1,a,b); continue; }
                    var finish = Rows[i].arc < 2.8f && j>=2 && j<step-2 ? polished : brushed;
                    Face(finish,a,b,a+step);
                    Face(finish,a+step,b,b+step);
                }
                uv[^1] = new Vector2(0,10);
                mesh.vertices = points;
                mesh.uv = uv;
                mesh.subMeshCount = 2;
                mesh.SetTriangles(polished,0);
                mesh.SetTriangles(brushed,1);
                Metal = loop.AddMesh(mesh,metal);
                Metal.sharedMaterials = new[] { metal,satin };
                Metal.shadowCastingMode = ShadowCastingMode.Off;
                Metal.enabled = false;
            }

            internal void Place(Vector3 centre, Quaternion rotation, Vector3 pad,
                Vector3 side, Vector3 normal, float tilt)
            {
                Metal.transform.SetLocalPositionAndRotation(centre,rotation);
                var delta = 1000*(pad-centre);
                var next = new Vector3(Vector3.Dot(delta,side),Vector3.Dot(delta,normal),tilt);
                if (!Metal.enabled || !next.Equals(shape))
                {
                    Bend(next.x,next.y,tilt);
                    shape = next;
                }
                Metal.enabled = true;
            }

            void Bend(float x, float height, float tilt)
            {
                // Local X opens the jaws, Y = cross(N,X), Z follows the skin normal.
                // Integrate a short circular bend into the straight 0.68 N - 0.733 Y shaft.
                float turn = Mathf.Acos(.68f);
                float radius = .315f/turn;
                int step = Rim.Length;
                for (int i=0;i<Rows.Length;i++)
                {
                    var r = Rows[i];
                    float angle = turn*Mathf.Clamp01((r.arc-.035f)/.315f);
                    float sin = Mathf.Sin(angle), cos = Mathf.Cos(angle);
                    float straight = Mathf.Max(0,r.arc-.35f);
                    float y = -radius*(1-cos)-straight*sin;
                    float z = Mathf.Min(.035f,r.arc)+radius*sin+straight*cos;
                    // End-loaded cantilever. Both displacement and slope vanish at the heel.
                    float t = Mathf.Clamp01((82-r.arc)/(82-.035f));
                    float flex = .5f*t*t*(3-t);
                    float inner = r.inner;
                    if (Mathf.Abs(tilt) > .001f && r.arc < .035f)
                    {
                        // Folded 10: shorten the face to +/-10 microns along the fold.
                        // Shear the inside only, leaving the outer T6 envelope fixed.
                        float q = r.arc*(.010f/.035f);
                        inner = inner*(1-tilt*tilt)-sign*q*tilt;
                        z = q*Mathf.Sqrt(Mathf.Max(0,1-tilt*tilt));
                    }
                    // The lower arm has to turn around the free corner before it
                    // can rise alongside the opposite end on a steep fold.
                    if (r.arc == .035f) inner += .017f*Mathf.Max(0,-sign*tilt);
                    float half = .5f*(r.outer-inner);
                    for (int j=0;j<step;j++)
                    {
                        var v = Rim[j];
                        float u = inner+half+v.x*(half-r.bevel)+v.nx*r.bevel;
                        float w = v.y*(r.halfWidth-r.bevel)+v.ny*r.bevel;
                        int k = i*step+j;
                        points[k] = new Vector3(x*flex+sign*u,y+w*cos,height*flex+z+w*sin);
                        normals[k] = new Vector3(-sign*v.ny,v.nx*cos,v.nx*sin);
                    }
                }
                int end = points.Length-2;
                points[end] = .5f*(points[0]+points[step/2]);
                points[end+1] = .5f*(points[end-step]+points[end-step/2]);
                normals[end] = Vector3.back;
                normals[end+1] = new Vector3(0,-Mathf.Sin(turn),Mathf.Cos(turn));
                // Form normals in millimetres. Tiny edges in metres would fall
                // below Vector3.Normalize's epsilon, especially at the last bevel.
                for (int k=0;k<end;k++)
                {
                    var along = points[k+step<end ? k+step : k]-points[k>=step ? k-step : k];
                    var face = sign*Vector3.Cross(normals[k],along).normalized;
                    if (k<step) face += normals[end];
                    if (k>=end-step) face += normals[end+1];
                    normals[k] = face.normalized;
                }
                for (int k=0;k<points.Length;k++) points[k] *= .001f;
                mesh.vertices = points;
                mesh.normals = normals;
                mesh.RecalculateBounds();
            }

            public void Dispose()
            {
                if (Metal) LoopView.Free(Metal.gameObject);
                LoopView.Free(mesh);
            }
        }
    }
}
