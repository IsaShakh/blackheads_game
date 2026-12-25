using System.Collections.Generic;
using Blackheads.Gestures;
using Unity.Mathematics;
using UnityEngine;

namespace Blackheads.Face
{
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
