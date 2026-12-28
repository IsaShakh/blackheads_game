using System.Collections.Generic;
using Blackheads.Gestures;
using Blackheads.Session;
using Unity.Mathematics;
using UnityEngine;
using V3 = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace Blackheads.Face
{
    // ToolsV2. A proposal only remembers where the body was lying. The cloth
    // solver receives a slot exclusively from a confirmed K2 mount.
    internal sealed class TissueMounts
    {
        const int Carrier = (int)ToolCode.Tissue;
        const double Capture = .083;
        const float LayerGapMm = .035f;
        readonly LoopView loop;
        readonly TissueSheet sheet;
        readonly Dictionary<PartKey,Pose> proposals = new();
        readonly List<(PartKey key,int slot,Pose start,ToolPose hit,double at)> pending = new();
        readonly List<Vector3> vertices = new();
        readonly Slot[] slots;
        int restored;
        internal long Run { get; }
        internal bool Moving(Snapshot current) => pending.Count != 0 || current.Mounts.Count != restored;

        struct Slot
        {
            public PartKey key;
            public Quaternion rotation;
            public Vector3 pivot;
            public Vector2 uv;
            public float radius;
            public Mesh mesh;
        }

        internal TissueMounts(LoopView loop,TissueSheet sheet,long run)
        {
            this.loop = loop;
            this.sheet = sheet;
            Run = run;
            slots = new Slot[sheet.job.plugs.Length];
        }

        static Vector3 Point(V3 p) => new(p.X,p.Y,p.Z);

        internal bool TryBind(PartKey key,Vector2 uv,TissueAnchor anchor,out Mount mount)
        {
            mount = default;
            var current = loop.Session.Current;
            if (current.Run != Run) return false;
            foreach (var landing in current.Landings)
            {
                if (!landing.Key.Equals(key)) continue;
                var site = loop.Site(key.Id);
                // Check the outline on the unloaded working ply, including
                // long curved bodies, before K2 can commit the pickup.
                float radius = (float)site.Data.landingRadiusM;
                for (int i = 0; i < 8; ++i)
                {
                    float a = i*Mathf.PI/4;
                    if (!sheet.TryBind(uv+radius*new Vector2(Mathf.Cos(a),Mathf.Sin(a)),out _)) return false;
                }
                foreach (var part in current.Parts)
                {
                    if (!part.Key.Equals(key) || part.Owner != Owner.Landed) continue;
                    var rest = PartFlight.Rest(site,part,landing);
                    var n = Point(landing.Normal);
                    var up = loop.transform.InverseTransformDirection(loop.Camera.transform.up);
                    var right = Vector3.Cross(n,up).normalized;
                    if (right == Vector3.zero)
                        right = loop.transform.InverseTransformDirection(loop.Camera.transform.right);
                    // The drape's local Z points into the cloth, Y opposite Up.
                    var local = Quaternion.Inverse(Quaternion.LookRotation(n,Vector3.Cross(n,right)))*rest.rotation;
                    var w = anchor.Weights;
                    mount = new Mount(key,Carrier,new V3(uv.x,uv.y,0),new Q(local.x,local.y,local.z,local.w),
                        anchor.Triangle,new V3(w.x,w.y,w.z));
                    proposals[key] = rest;
                    return true;
                }
            }
            return false;
        }

        internal void Accept(in ToolPose pose,Snapshot current,double earliest)
        {
            double at = System.Math.Max(pose.At,earliest);
            if (pending.Count > 0) at = System.Math.Max(at,pending[^1].at+Capture);
            for (int i = 0; i < pose.PickupKeys.Length; ++i)
            {
                var key = pose.PickupKeys[i];
                if (!proposals.Remove(key,out var start)) continue;
                foreach (var mount in current.Mounts)
                {
                    if (!mount.Key.Equals(key) || mount.CarrierId != Carrier) continue;
                    // Distinct times have distinct waypoints. Simultaneous
                    // pickups share one pad pose, but keep their own supports.
                    var point = pose.Points[16+i];
                    var uv = mount.LocalM;
                    var up = Vector3.Cross(pose.Tangent,pose.Normal);
                    var center = point - uv.X*pose.Tangent - uv.Y*up;
                    center -= pose.Normal*Vector3.Dot(center-pose.Center,pose.Normal);
                    var hit = new ToolPose(pose.Run,pose.At,pose.Tool,key,center,pose.Normal,pose.Tangent,
                        pose.Points,pose.Factors,pose.Speed,Carrier,true,pose.PickupKeys);
                    pending.Add((key,mount.Slot,start,hit,at));
                    break;
                }
            }
        }

        internal float Clearance(Snapshot current,Vector3 centre)
        {
            for (int i = 0; i < current.Parts.Count; ++i)
            {
                var part = current.Parts[i];
                if (part.Owner == Owner.InFlight && (loop.Site(part.Key.Id).Position-centre).sqrMagnitude < .015f*.015f)
                    return 4.1f;
            }
            // Landing underneath a stationary pad is not a pickup. Keep
            // room for the visible body until another measured sample.
            float lift = 0;
            for (int i = 0; i < current.Landings.Count; ++i)
            {
                var seat = current.Landings[i];
                if ((Point(seat.PointM)-centre).sqrMagnitude > TissueView.Radius*TissueView.Radius) continue;
                foreach (var body in loop.Parts.Bodies)
                {
                    if (!body.State.Key.Equals(seat.Key) || body.State.Linked) continue;
                    var rest = PartFlight.Rest(loop.Site(seat.Key.Id),body.State,seat);
                    var box = body.Mesh.bounds;
                    var n = Point(seat.Normal);
                    var axis = Quaternion.Inverse(rest.rotation)*n;
                    var direction = new Vector3(Mathf.Abs(axis.x),Mathf.Abs(axis.y),Mathf.Abs(axis.z));
                    float height = Vector3.Dot(rest.position-Point(seat.PointM),n) +
                        Vector3.Dot(box.center,axis)+Vector3.Dot(box.extents,direction);
                    lift = Mathf.Max(lift,height*1000);
                    break;
                }
            }
            return lift;
        }

        static bool OnTissue(in Mount mount,Snapshot current)
        {
            if (mount.CarrierId != Carrier) return false;
            for (int i = 0; i < current.Parts.Count; i++)
            {
                var p = current.Parts[i];
                if (p.Key.Equals(mount.Key)) return p.Owner == Owner.Tissue && p.CarrierId == Carrier;
            }
            return false;
        }

        // The F3 mesh is shared with the one visible body. A long input
        // frame can finish the flight before F3 has built that free shape.
        // In that case keep the actual landing pose until Restore builds it.
        internal ToolPose? Prepare(Snapshot current,double active)
        {
            proposals.Clear();
            for (; restored < current.Mounts.Count; ++restored)
            {
                var mount = current.Mounts[restored];
                if (!OnTissue(mount,current)) continue;
                if (!Fit(mount)) break;
            }
            for (int i = pending.Count-1; i >= 0; --i)
            {
                var item = pending[i];
                if (!slots[item.slot].key.Equals(item.key)) continue;
                var plug = sheet.job.plugs[item.slot];
                plug.blend = Mathf.SmoothStep(0,1,(float)((active-item.at)/Capture));
                sheet.job.plugs[item.slot] = plug;
                if (plug.blend >= 1) pending.RemoveAt(i);
            }
            return pending.Count > 0 ? pending[0].hit : null;
        }

        bool Fit(in Mount mount)
        {
            foreach (var body in loop.Parts.Bodies)
            {
                if (!body.State.Key.Equals(mount.Key)) continue;
                if (body.State.Owner is not (Owner.Landed or Owner.Tissue) || body.Mesh.vertexCount == 0)
                    return false;
                body.Mesh.GetVertices(vertices);
                var q = mount.Rotation;
                var local = new Quaternion(q.X,q.Y,q.Z,q.W);
                var uv = new Vector2(mount.LocalM.X,mount.LocalM.Y);
                var anchor = new TissueAnchor(mount.Triangle,Point(mount.Weights));
                int j = mount.Slot;
                ref var job = ref sheet.job;
                var plug = new TissueDrape.Plug { active = 1, anchor = anchor, blend = 1, basis = quaternion.identity };
                var r = (float)loop.Site(mount.Key.Id).Data.landingRadiusM;
                int layer = 0;
                for (int k = 0; k < j; ++k)
                {
                    if (Vector2.Distance(uv,slots[k].uv) >= r+slots[k].radius) continue;
                    var lower = job.plugs[k];
                    plug.depth = Mathf.Max(plug.depth,lower.depth+lower.thickness+LayerGapMm);
                    layer++;
                }
                // Fan successive silhouettes about their *same* fibre.
                float angle = layer*1.13f;
                var along = new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                if (!sheet.TryBind(uv+.001f*along,out plug.toe) ||
                    !sheet.TryBind(uv+.00085f*new Vector2(along.y,-along.x),out plug.side)) return false;
                var pivot = sheet.FitBody(j,local,vertices,ref plug);
                foreach (var item in pending)
                {
                    if (!item.key.Equals(mount.Key)) continue;
                    plug.basis = item.start.rotation*Quaternion.Inverse(local);
                    plug.support = item.start.position*1000 + (Quaternion)plug.basis*pivot;
                    plug.blend = 0;
                    break;
                }
                job.plugs[j] = plug;
                slots[j] = new Slot { key = mount.Key, rotation = local, pivot = pivot, uv = uv, radius = r,
                    mesh = body.Mesh };
                return true;
            }
            return false;
        }

        Pose Solved(int index)
        {
            var plug = sheet.job.plugs[index];
            var slot = slots[index];
            var rotation = (Quaternion)plug.rotation;
            return new Pose(((Vector3)plug.position-rotation*slot.pivot)*.001f,rotation*slot.rotation);
        }

        // The drape reserves thickness before it pitches the lowest body.
        // At a shared fibre, measure the resulting full F3 meshes along its
        // actual normal, in slot order independent of renderer traversal.
        Pose Stack(int index)
        {
            var plug = sheet.job.plugs[index];
            var pose = Solved(index);
            if (plug.depth == 0 || plug.blend < 1) return pose;
            var origin = sheet.Resolve(plug.anchor,out var normal);
            float top = float.NegativeInfinity;
            for (int i = 0; i <= index; ++i)
            {
                if (slots[i].uv != slots[index].uv || sheet.job.plugs[i].blend < 1) continue;
                var placed = i == index ? pose : Solved(i);
                var axis = Quaternion.Inverse(placed.rotation)*normal;
                slots[i].mesh.GetVertices(vertices);
                float low = float.PositiveInfinity, high = float.NegativeInfinity;
                foreach (var vertex in vertices)
                {
                    float h = Vector3.Dot(axis,vertex);
                    low = Mathf.Min(low,h);
                    high = Mathf.Max(high,h);
                }
                float height = Vector3.Dot(placed.position-origin,normal);
                float lift = Mathf.Max(0,top+LayerGapMm*.001f-(height+low));
                if (i == index) pose.position += normal*lift;
                top = height+high+lift;
            }
            return pose;
        }

        internal Pose? Resolve(in Mount mount)
        {
            if (mount.CarrierId != Carrier || mount.Key.Run != Run || (uint)mount.Slot >= slots.Length) return null;
            var slot = slots[mount.Slot];
            var plug = sheet.job.plugs[mount.Slot];
            if (slot.key.Equals(mount.Key) && plug.blend > 0) return Stack(mount.Slot);
            foreach (var item in pending)
                if (mount.Key.Equals(item.key)) return item.start;
            return null;
        }

        internal void Finish()
        {
            if (pending.Count == 0) return;
            pending.Clear();
            for (int j = 0; j < slots.Length; ++j)
            {
                var plug = sheet.job.plugs[j];
                if (plug.active == 0 || plug.blend == 1) continue;
                plug.blend = 1;
                sheet.job.plugs[j] = plug;
            }
        }

        internal void Clear()
        {
            for (int i = 0; i < slots.Length; i++) sheet.job.plugs[i] = default;
        }
    }

    // Visual follow-through only. TissueInput already owns the result, even
    // when the entire swipe (and its final sample) occurs between two draws.
    internal sealed class TissueTransfer
    {
        readonly LoopView loop;
        readonly TissueSheet sheet;
        readonly MeshCollider skin;
        readonly TissueInput input;
        readonly Transform head;
        readonly int[] order;
        readonly Vector4[] feet = new Vector4[3], caps = new Vector4[3];
        readonly Vector3[] normals, centres;
        readonly Vector2[] offsets, alongSheet;
        int count, next;
        float capture;
        internal bool Pending => next < count;
        internal int Count => count;
        internal float MaxDepth { get; private set; }
        internal Vector3 Centre => centres[order[next]];
        internal Vector3 Normal => normals[order[next]];
        internal TissueAnchor Anchor(int id) => sheet.job.plugs[loop.Slot(id)].anchor;
        internal Vector2 Offset(int id) => offsets[loop.Slot(id)];
        internal float ClearanceMm(int id) => sheet.job.plugs[loop.Slot(id)].gap;
        internal float SkinGapMm(int id) => sheet.job.plugs[loop.Slot(id)].skinGap;
        internal float Blend(int id) => sheet.job.plugs[loop.Slot(id)].blend;

        internal bool InFlightNear(Vector3 point)
        {
            for (int i = 0; i < loop.Count; ++i)
            {
                var pore = loop.At(i);
                if (pore.Detached && !pore.Carried && !pore.Landed && (pore.Target.Position-point).sqrMagnitude < .015f*.015f)
                    return true;
            }
            return false;
        }

        internal TissueTransfer(LoopView loop, TissueSheet sheet, MeshCollider skin, TissueInput input)
        {
            order = new int[loop.Count];
            normals = new Vector3[loop.Count];
            centres = new Vector3[loop.Count];
            offsets = new Vector2[loop.Count];
            alongSheet = new Vector2[loop.Count];
            this.loop = loop;
            this.sheet = sheet;
            this.skin = skin;
            this.input = input;
            head = loop.transform;
            input.Collected += Collect;
        }

        internal void Disconnect()
        {
            if (input) input.Collected -= Collect;
        }

        internal bool Register()
        {
            bool changed = false;
            for (int j = 0; j < loop.Count; j++)
            {
                var pore = loop.At(j);
                if (!pore.Landed || sheet.job.plugs[j].active != 0) continue;
                var flight = pore.Flight;
                // The CSV is already in head coordinates. Verify it against
                // the unchanged first surface, never the detailed display mesh.
                if (!Project(flight.Support,pore.Target.Normal,out var point,out _) ||
                    Vector3.Distance(point,flight.Support) > .00001f)
                    throw new System.IO.InvalidDataException("Stale plug support");
                if (!input.TryTrackPlug(pore.Target.Id,point)) continue;
                var x = Vector3.ProjectOnPlane(flight.Root-flight.Support,pore.Target.Normal).normalized;
                var frame = Quaternion.LookRotation(pore.Target.Normal,Vector3.Cross(pore.Target.Normal,x));
                var inv = Quaternion.Inverse(frame);
                float height = 0;
                if (pore.VertexCount != TissueDrape.PlugSize)
                    throw new System.IO.InvalidDataException("Unexpected plug topology");
                for (int i = 0; i < pore.VertexCount; ++i)
                {
                    Vector3 p = flight.Root+flight.Rest*(pore.Point(i)-pore.ClearRoot);
                    var offset = inv*(p-flight.Support)*1000;
                    sheet.job.wax[j*TissueDrape.PlugSize+i] = offset;
                    height = Mathf.Max(height,offset.z);
                }
                sheet.job.plugs[j] = new TissueDrape.Plug { active = 1, support = flight.Support*1000,
                    basis = frame, position = flight.Support*1000, rotation = frame, thickness = height,
                    span = Vector3.Dot(flight.Root-flight.Support,x)*1000 };
                changed = true;
            }
            return changed;
        }

        internal bool Project(Vector3 origin, Vector3 normal, out Vector3 point, out Vector3 axis)
        {
            var ray = new Ray(head.TransformPoint(origin+.004f*normal),head.TransformDirection(-normal));
            if (skin.Raycast(ray,out var hit,.008f))
            {
                point = head.InverseTransformPoint(hit.point);
                axis = head.InverseTransformDirection(hit.normal);
                return true;
            }
            point = origin;
            axis = normal;
            return false;
        }

        void Collect(IReadOnlyList<TissuePickup> hits)
        {
            for (int k = 0; k < hits.Count; k++)
            {
                var hit = hits[k];
                int j = loop.Slot(hit.PoreId);
                var plug = sheet.job.plugs[j];
                if (plug.active == 0) continue; // External test fixtures can inject a loose position.
                var pore = loop.At(j);
                Vector2 uv = offsets[j] = hit.TissueMeters;
                // Reconstruct a visual waypoint from the accepted first offset.
                // No hit test here. The last event may no longer have a Pose.
                Vector3 n = pore.Target.Normal;
                Vector3 up = head.InverseTransformDirection(loop.Camera.transform.up);
                Vector3 right = Vector3.Cross(n,up).normalized;
                var centre = pore.Flight.Support-right*uv.x-Vector3.Cross(right,n)*uv.y;
                Project(centre,n,out centres[j],out normals[j]);
                var along = Vector3.ProjectOnPlane(pore.Flight.Root-pore.Flight.Support,n).normalized;
                Vector2 dir = new(Vector3.Dot(along,right),Vector3.Dot(along,Vector3.Cross(right,n)));
                alongSheet[j] = dir;
                if (!sheet.TryBind(uv,out plug.anchor) ||
                    !sheet.TryBind(uv+dir*.00135f,out plug.toe) ||
                    !sheet.TryBind(uv+new Vector2(dir.y,-dir.x)*.00085f,out plug.side))
                    throw new System.IO.InvalidDataException("Pickup outside the working ply");

                // Identical offsets are possible on successive strokes. Keep
                // both anchors. The later piece rests on the earlier one.
                for (int i = 0; i < count; ++i)
                {
                    int other = order[i];
                    Vector2 delta = (uv-offsets[other])*1000;
                    var previous = sheet.job.plugs[other];
                    if (delta.magnitude < 1.1f)
                        plug.depth = Mathf.Max(plug.depth,previous.depth+loop.At(other).RadiusMm*2.15f);
                    else
                    {
                        // The incoming cap can sit over a neighbour's narrow
                        // end when the bent sheet straightens. Pivot about the
                        // opposite end so both pieces still touch the fibres.
                        Vector2 d = alongSheet[other];
                        float t = Mathf.Clamp(Vector2.Dot(delta,d),0,previous.span);
                        float width = pore.RadiusMm + .65f*loop.At(other).RadiusMm;
                        float overlap = Mathf.Clamp01(1-(delta-d*t).sqrMagnitude/(width*width));
                        plug.heel = Mathf.Max(plug.heel,.6f*Mathf.Sqrt(overlap));
                    }
                }
                MaxDepth = Mathf.Max(MaxDepth,plug.depth);
                order[count++] = j;
                sheet.job.plugs[j] = plug;
            }
        }

        internal void Approach(float dt, Vector3 centre, float pressure)
        {
            if (!Pending) return;
            int j = order[next];
            var plug = sheet.job.plugs[j];
            if (capture == 0 && ((centre-Centre).sqrMagnitude > .0001f*.0001f ||
                (plug.gap > .03f+plug.depth && pressure < .96f))) return;
            capture += dt;
            plug.blend = Mathf.SmoothStep(0,1,capture/.083f);
            sheet.job.plugs[j] = plug;
            if (plug.blend < 1) return;
            loop.At(j).Carried = true;
            capture = 0;
            next++;
        }

        internal void Show(Material material)
        {
            for (int i = 0; i < count; i++)
            {
                int j = order[i];
                var plug = sheet.job.plugs[j];
                if (plug.blend <= 0) continue;
                var pore = loop.At(j);
                var rotation = (Quaternion)plug.rotation*Quaternion.Inverse(plug.basis);
                var support = (Vector3)plug.position*.001f;
                var root = support+rotation*(pore.Flight.Root-pore.Flight.Support);
                pore.Place(root,rotation*pore.Flight.Rest);
                pore.Show(true);
                if (loop.Dense != null) continue;
                // Project the shadow onto the receiving fibres. The tracked
                // support is on the opposite side of the wax after pickup.
                var cap = sheet.Resolve(plug.anchor,out var n);
                var drop = Vector3.ProjectOnPlane(new Vector3(.00012f,-.00016f,0),n);
                var toe = sheet.Resolve(plug.toe,out _)+drop;
                cap += drop;
                feet[j] = new Vector4(toe.x,toe.y,toe.z,plug.blend);
                caps[j] = new Vector4(cap.x,cap.y,cap.z,pore.RadiusMm);
            }
            material.SetVectorArray("_Feet",feet);
            material.SetVectorArray("_Caps",caps);
        }

        internal Vector3 Focus()
        {
            Vector3 p = default;
            for (int i = 0; i < count; i++)
                p += sheet.Resolve(sheet.job.plugs[order[i]].anchor,out _);
            return p/count;
        }

        internal void Hide()
        {
            for (int i = 0; i < count; i++)
            {
                int j = order[i];
                var plug = sheet.job.plugs[j];
                plug.blend = 1;
                sheet.job.plugs[j] = plug;
                loop.At(j).Carried = true;
                loop.At(j).Show(false);
            }
            next = count;
            capture = 0;
        }
    }
}
