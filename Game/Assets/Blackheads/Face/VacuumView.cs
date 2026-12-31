using System;
using System.Collections.Generic;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.Rendering;
using V3 = System.Numerics.Vector3;
using Q = System.Numerics.Quaternion;

namespace Blackheads.Face
{
    // One instance for a ToolsV2 run. K2 owns every seat, including those
    // inside the opaque tank. Only the visible part of a transfer needs a clock.
    internal sealed class VacuumView : IToolView, IDisposable
    {
        const float Radius = VacuumInput.Radius;
        const double LiftSeconds = .1, Speed = .03;
        const double ElbowEnd = LiftSeconds + Math.PI * .0015 / Speed;
        const double Exit = ElbowEnd + .003 / Speed;
        const double ReturnArc = .00055 * Math.PI / 2;
        const double Runout = .0061;
        const double Covered = Exit + (ReturnArc + Runout) / Speed;
        readonly LoopView loop;
        readonly long run;
        readonly Wall window, bore, handle;
        readonly Vector2[] slopes = new Vector2[Sides];
        readonly Dictionary<PartKey,Transfer> moving = new();
        ToolPose? previous;
        Pose frame, fitted;
        double active;
        int read, layers = 2, fittedMask = -1;
        bool disposed;

        internal bool Visible { get; private set; }

        internal int Layers
        {
            get => layers;
            set
            {
                if (disposed) return;
                layers = Mathf.Clamp(value,0,2);
                window.Material.SetFloat("_Single",layers == 1 ? 1 : 0);
                Show(Visible);
            }
        }

        internal VacuumView(LoopView loop,Shader shader,LoopSession session)
        {
            this.loop = loop;
            run = session.Current.Run;
            read = session.Transitions.Count;
            try
            {
                window = new Wall(loop,shader,Shell(false),3010,11);
                bore = new Wall(loop,shader,Shell(true),3009,2);
                handle = new Wall(loop,shader,Handle(),2000);
                bore.Renderer.transform.SetParent(window.Renderer.transform,false);
                handle.Renderer.transform.SetParent(window.Renderer.transform,false);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal bool CanActivate => !disposed && window.Intact && bore.Intact && handle.Intact;

        internal void Activate()
        {
            window.Renderer.transform.SetParent(loop.transform,false);
            bore.Renderer.gameObject.SetActive(true);
            handle.Renderer.gameObject.SetActive(true);
            window.Renderer.gameObject.SetActive(true);
        }

        void Show(bool visible)
        {
            Visible = visible;
            window.Renderer.enabled = visible && layers > 0;
            bore.Renderer.enabled = visible && layers > 1;
            handle.Renderer.enabled = visible;
        }

        // Test the whole guide, not just the key. A valid empty contact has
        // exactly 24 probes and remains visible with zero suction.
        static bool Read(in ToolPose pose,out Pose basis)
        {
            basis = default;
            if (!pose.Valid || pose.Points == null || pose.Points.Length != (pose.Key.HasValue ? 33 : 24) ||
                pose.Factors == null || pose.Factors.Length < 6 ||
                !(pose.Factors[5] >= 0 && pose.Factors[5] <= 0xffffff) ||
                !(Mathf.Abs(pose.Normal.sqrMagnitude-1) < .001f) ||
                !(Mathf.Abs(pose.Tangent.sqrMagnitude-1) < .001f) ||
                !(Mathf.Abs(Vector3.Dot(pose.Normal,pose.Tangent)) < .001f)) return false;
            basis = Basis(pose);
            if (!((pose.Points[0]-pose.Center-Radius*pose.Tangent).sqrMagnitude < 1e-12f)) return false;
            if (pose.Key is not PartKey key) return true;
            if (key.Run != pose.Run || !float.IsFinite(pose.Points[24].sqrMagnitude)) return false;
            for (int i = 0; i <= 6; i++)
            {
                var point = pose.Center + basis.rotation*Bend(i*Mathf.PI/12);
                if (!((pose.Points[25+i]-point).sqrMagnitude < 1e-12f)) return false;
            }
            return (pose.Points[32]-pose.Points[31]-Radius*pose.Tangent).sqrMagnitude < 1e-12f;
        }

        public void Apply(in ToolPose pose,in Snapshot current)
        {
            if (disposed || pose.Tool != ToolCode.Vacuum || pose.Run != run || current.Run != run) return;
            bool valid = Read(pose,out frame);
            var log = loop.Session.Transitions;
            while (read < log.Count && log[read].At <= pose.At + 1e-9)
            {
                var item = log[read++];
                // Direct collection has the same timestamp as Detached, even
                // with Completed between them. Never depend on Sampled.
                if (!valid || item.Event != EventKind.Collected || item.After != Owner.Reservoir ||
                    item.Key.Run != run || loop.Parts == null || pose.At-item.At >= Covered) continue;
                if (pose.Key is PartKey key && key.Equals(item.Key))
                    moving[item.Key] = Start(item,pose,frame);
                else if (previous is ToolPose prior && prior.Key is PartKey old && old.Equals(item.Key))
                    moving[item.Key] = Start(item,prior,Basis(prior));
            }
            // A break can precede another contact in the same driver flush.
            if (valid) previous = pose;
            else ReleaseContact();
        }

        static Pose Basis(in ToolPose pose) => new(pose.Center,
            Quaternion.LookRotation(pose.Normal,Vector3.Cross(pose.Normal,pose.Tangent)));

        Transfer Start(in Transition item,in ToolPose pose,Pose at)
        {
            var site = loop.Site(item.Key.Id);
            // Recover the nozzle at E, between the last two spatial knots.
            // A later tool move then transports exactly that local pose.
            if (previous is ToolPose prior && pose.At > prior.At && item.At >= prior.At)
            {
                float t = (float)((item.At-prior.At)/(pose.At-prior.At));
                at.position = Vector3.Lerp(prior.Center,at.position,t);
                at.rotation = Quaternion.Slerp(Basis(prior).rotation,at.rotation,t);
            }
            var inverse = Quaternion.Inverse(at.rotation);
            float lift = loop.VacuumLift(site.Position,site.Normal);
            var first = new Pose(inverse*(pose.Points[24]-at.position+lift*site.Normal),inverse*site.Rotation);
            return new Transfer(item.At,first,Align(site,item.State));
        }

        internal void Advance(double active,bool selected,Snapshot current)
        {
            if (disposed) return;
            if (!selected || current.Run != run)
            {
                Clear(run);
                return;
            }
            if (previous == null) return;
            this.active = active;
            int mask = (int)previous.Value.Factors[5];
            if (mask != fittedMask || !fitted.position.Equals(frame.position) || !fitted.rotation.Equals(frame.rotation))
                Fit(mask);
            Show(true);
        }

        // T5 stays on a rigid plane. Sample the resting slope at both edges
        // of the skirt, twice per sector, only for the final pose of the tick.
        void Fit(int mask)
        {
            fitted = frame;
            fittedMask = mask;
            window.Renderer.transform.SetLocalPositionAndRotation(frame.position,frame.rotation);
            var head = loop.Rest.transform;
            var axis = head.TransformVector(frame.rotation*Vector3.forward);
            float scale = axis.magnitude;
            var origin = head.TransformPoint(frame.position) + axis*.002f;
            var down = -axis/scale;
            float Height(Vector3 offset)
            {
                var ray = new Ray(origin+offset,down);
                return loop.Rest.Raycast(ray,out var hit,.003f*scale) ? .002f-hit.distance/scale : 0;
            }

            for (int i = 0; i < Sides; i += 2)
            {
                var radial = head.TransformVector(frame.rotation*new Vector3(Mathf.Cos(i*Step),Mathf.Sin(i*Step),0));
                slopes[i] = new Vector2(Height(radial*Radius),Height(radial*.0034f));
            }
            for (int i = 1; i < Sides; i += 2)
                slopes[i] = (slopes[i-1]+slopes[(i+1)%Sides])*.5f;
            window.Fit(mask,slopes);
            bore.Fit(mask,slopes);
        }

        // Orient the chord, not the last section. The 01 tip leans at q=1.
        // On 09 the tangent of the arc at half length is parallel to its chord.
        static Quaternion Align(SkinSite site,PartState part)
        {
            if (part.Kind == 1)
                return Quaternion.FromToRotation(PoreMotion.RetainedTip(Vector3.zero,site.Shape,1),Vector3.forward);
            var bend = Quaternion.Inverse(site.Rotation)*new Vector3(part.Bend.X,part.Bend.Y,part.Bend.Z);
            bend.z = 0;
            if (bend.sqrMagnitude < 1e-12f) return Quaternion.identity;
            var mid = PoreMotion.LandingOffset(site,part) -
                (float)site.Shape.BodyRadiusM(part)*Vector3.Cross(bend.normalized,Vector3.forward);
            var half = Quaternion.FromToRotation(mid,Vector3.forward);
            return half*half;
        }

        // Local poses in tank cells. K2, not this proposal, assigns the slot.
        internal Mount? Carrier(PartKey key)
        {
            if (disposed || key.Run != run || loop.Parts == null || !loop.Session.TryRead(key,out var part) ||
                !part.Linked || part.Kind is not (1 or 9)) return null;
            var site = loop.Site(key.Id);
            // The T5 callback receives no orientation and may be followed by
            // motion while the key stays captured. Require a K7 envelope that
            // contains the whole released mesh in any projection, including the
            // tilted tip. A radius measured only at the pore is insufficient.
            if (loop.PlacementRadius(key.Id) < (part.Kind == 1 ? .0013f : .0021f)) return null;
            int used = 0;
            var mounts = loop.Session.Current.Mounts;
            for (int i = 0; i < mounts.Count; i++)
                if (loop.Session.TryRead(mounts[i].Key,out var prior) && prior.Owner == Owner.Reservoir &&
                    prior.CarrierId == 0) used++;
            if (used >= 27 || !(site.Data.exitM > 0 && site.Data.exitM <= .0022)) return null;
            var rotation = Align(site,part);
            return new Mount(key,0,new V3(0,0,.0001f),new Q(rotation.x,rotation.y,rotation.z,rotation.w));
        }

        internal Pose? Seat(PartState part,Snapshot current)
        {
            if (disposed || current.Run != run || part.Key.Run != run || part.Owner != Owner.Reservoir) return null;
            for (int i = 0; i < current.Mounts.Count; i++)
            {
                var m = current.Mounts[i];
                if (!m.Key.Equals(part.Key) || m.CarrierId != part.CarrierId || (uint)m.Slot >= 27) continue;
                var cell = new Vector3((m.Slot%3-1)*.00165f,(m.Slot/3%3-1)*.00165f,(m.Slot/9)*.0024f);
                var p = m.LocalM;
                var q = m.Rotation;
                return new Pose(Tank + TankRotation*(cell+new Vector3(p.X,p.Y,p.Z)),
                    TankRotation*new Quaternion(q.X,q.Y,q.Z,q.W));
            }
            return null;
        }

        internal Pose? Receive(PartState part,Snapshot current)
        {
            if (!Visible || !moving.TryGetValue(part.Key,out var transfer) || !Seat(part,current).HasValue) return null;
            double age = active-transfer.At;
            if (age >= Covered)
            {
                moving.Remove(part.Key);
                return null;
            }
            if (age < 0) return null;
            var local = transfer.Evaluate(age);
            return new Pose(frame.position+frame.rotation*local.position,frame.rotation*local.rotation);
        }

        static Vector3 Bend(float angle) =>
            new(Radius*(1-Mathf.Cos(angle)),0,Radius*(1+Mathf.Sin(angle)));

        readonly struct Transfer
        {
            internal readonly double At;
            readonly Pose first;
            readonly Quaternion straight;

            internal Transfer(double at,Pose first,Quaternion straight) =>
                (At,this.first,this.straight) = (at,first,straight);

            internal Pose Evaluate(double seconds)
            {
                if (seconds < LiftSeconds)
                {
                    float t = (float)(seconds/LiftSeconds);
                    float ease = t*t*(3-2*t);
                    var point = Vector3.Lerp(first.position,Vector3.forward*Radius,ease);
                    // Match the constant arc speed at the first bend.
                    point.z -= Radius*t*t*(1-t);
                    return new Pose(point,Quaternion.Slerp(first.rotation,straight,ease));
                }
                if (seconds < ElbowEnd)
                {
                    float angle = (float)((seconds-LiftSeconds)*Speed/Radius);
                    return new Pose(Bend(angle),Quaternion.AngleAxis(angle*Mathf.Rad2Deg,Vector3.up)*straight);
                }

                // Points[31..32] run along X. Lead the smaller outlet bend
                // with the tip so the 2 mm filament clears its outside wall.
                double s = (seconds-Exit)*Speed;
                float tilt = 90*Mathf.Clamp01((.0015f-(float)s)/.0039f);
                var axis = Quaternion.AngleAxis(tilt,Vector3.up)*straight;
                Vector3 p;
                if (s < 0) p = new Vector3(.006f+(float)s,0,.006f);
                else if (s < ReturnArc)
                {
                    float a = (float)(s/.00055);
                    p = new Vector3(.006f+.00055f*Mathf.Sin(a),0,.00655f-.00055f*Mathf.Cos(a));
                }
                else
                {
                    // Enter at the same speed, then accelerate into the sleeve.
                    float t = (float)((s-ReturnArc)/Runout);
                    float distance = t*Mathf.Lerp((float)Runout,.00195f+OutletArc+.0044f,t);
                    var end = Outlet(distance-.00195f);
                    return new Pose(end.position,end.rotation*axis);
                }
                return new Pose(p,axis);
            }
        }

        public void Clear(long run)
        {
            if (disposed || run != this.run) return;
            read = loop.Session.Transitions.Count;
            ReleaseContact();
        }

        void ReleaseContact()
        {
            previous = null;
            moving.Clear();
            Show(false);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            bore?.Release();
            handle?.Release();
            window?.Release();
        }

        sealed class Wall
        {
            const int Shoulder = 3;
            readonly GameObject obj;
            readonly Mesh mesh;
            readonly Vector3[] vertices;
            readonly Vector2[] skirt;
            internal readonly Material Material;
            internal readonly MeshRenderer Renderer;

            internal Wall(LoopView loop,Shader shader,Mesh mesh,int queue,int rings = 0)
            {
                this.mesh = mesh;
                try
                {
                    if (rings > 0)
                    {
                        mesh.MarkDynamic();
                        vertices = mesh.vertices;
                        // The first bend rings have a different Z at each angle.
                        skirt = new Vector2[(rings+Shoulder)*Sides];
                        for (int j = 0; j < rings+Shoulder; ++j)
                        {
                            float radius = vertices[Mathf.Min(j,rings-1)*Sides].x;
                            float weight = Mathf.InverseLerp(Radius,.0034f,radius);
                            for (int k = j*Sides; k < (j+1)*Sides; k++)
                                skirt[k] = new Vector2(weight,vertices[k].z);
                        }
                    }
                    Material = new Material(shader) { renderQueue = queue };
                    if (queue < 3000)
                    {
                        Material.SetFloat("_Solid",1);
                        Material.SetInt("_ZWrite",1);
                        Material.SetInt("_Src",(int)BlendMode.One);
                        Material.SetInt("_Dst",(int)BlendMode.Zero);
                        Material.SetInt("_Cull",(int)CullMode.Back);
                        Material.SetOverrideTag("RenderType","Opaque");
                    }
                    Renderer = loop.AddMesh(mesh,Material,detached:true);
                    obj = Renderer.gameObject;
                    Renderer.enabled = false;
                    Renderer.shadowCastingMode = ShadowCastingMode.Off;
                }
                catch
                {
                    Release();
                    throw;
                }
            }

            internal void Fit(int mask,Vector2[] slopes)
            {
                Material.SetFloat("_Support",mask);
                for (int i = 0; i < Sides; i++)
                {
                    int bit = i/4;
                    float seat = Mathf.SmoothStep((mask>>bit)&1,(mask>>((bit+1)%24))&1,(i%4)*.25f);
                    var slope = slopes[i];
                    for (int j = 0; j < skirt.Length; j += Sides)
                    {
                        var ring = skirt[j+i];
                        float h = Mathf.Lerp(slope.x,slope.y,ring.x);
                        // Keep a visible air gap over a rising, unsupported
                        // slope. On supported arcs allow for skin tessellation.
                        float z = Mathf.Lerp(Mathf.Max(0,h)+.000125f,h+.00003f,seat);
                        // Keep 0.09 mm of straight wall. On a steep wing the
                        // excess lifts the shoulder, tapering over three rings.
                        const float limit = .00131f;
                        float recess = Mathf.Clamp(h,0,limit);
                        float shift = recess+Mathf.Clamp(z-recess,-.0004f,.0004f);
                        float rise = Mathf.Max(0,shift-limit);
                        float taper = Mathf.Clamp01((skirt.Length-j)/(float)(Shoulder*Sides));
                        vertices[j+i].z = ring.y + (shift-rise)*Mathf.Max(0,1-ring.y/.0014f) + rise*taper;
                    }
                }
                mesh.SetVertices(vertices);
                mesh.RecalculateNormals();
            }

            internal bool Intact => Renderer && Material && mesh &&
                Renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh == mesh;

            internal void Release()
            {
                if (Renderer) Renderer.enabled = false;
                if (obj) LoopView.Free(obj);
                LoopView.Free(mesh);
                LoopView.Free(Material);
            }
        }

        // All sections below are in millimetres. Four edges per T5 sector.
        const int Sides = 96;
        const float Step = 2*Mathf.PI/Sides;

        sealed class Strip
        {
            readonly List<Vector3> vertices = new();
            readonly List<Color> colors = new();
            readonly List<Vector2> uv = new();
            readonly List<int> indices = new();

            internal void Vertex(Vector3 p,Color color = default)
            {
                int i = vertices.Count%Sides;
                vertices.Add(p*.001f);
                colors.Add(color);
                // Knurl phase on the handle, undeformed height on the skirt.
                uv.Add(new Vector2(i*.25f,color.a > 0 ? Mathf.Cos(32*i*Step) : p.z));
            }

            internal Mesh Finish(string name,bool invert = false)
            {
                for (int i = Sides; i < vertices.Count; ++i)
                {
                    int j = (i+1)%Sides == 0 ? i+1-Sides : i+1;
                    indices.Add(i-Sides);
                    indices.Add(j-Sides);
                    indices.Add(j);
                    indices.Add(i-Sides);
                    indices.Add(j);
                    indices.Add(i);
                }
                if (invert) indices.Reverse();
                var mesh = new Mesh { name = name };
                mesh.SetVertices(vertices);
                mesh.SetColors(colors);
                mesh.SetUVs(0,uv);
                mesh.SetTriangles(indices,0);
                mesh.RecalculateNormals();
                return mesh;
            }
        }

        static Mesh Shell(bool inner)
        {
            var strip = new Strip();
            void Ring(float radius,float z)
            {
                for (int i = 0; i < Sides; ++i)
                    strip.Vertex(new Vector3(radius*Mathf.Cos(i*Step),radius*Mathf.Sin(i*Step),z));
            }
            Ring(3,0);
            if (!inner)
            {
                Ring(3.22f,0);
                for (int j = 1; j <= 8; j++)
                {
                    float a = j*Mathf.PI/16;
                    Ring(3.22f+.18f*Mathf.Sin(a),.18f*(1-Mathf.Cos(a)));
                }
            }

            // A torus swept with 3.4 mm outside radius around a 3 mm bend
            // would fold through itself. Loft the two tangent sections instead.
            float throat = inner ? 3 : 3.4f, outlet = inner ? 1.32f : 1.65f;
            Ring(throat,.65f);
            for (int j = 0; j <= 32; ++j)
            for (int i = 0; i < Sides; ++i)
            {
                float c = Mathf.Cos(i*Step), s = Mathf.Sin(i*Step);
                var a = new Vector3(throat*c,throat*s,1.4f);
                var d = new Vector3(4.7f,outlet*s,6-outlet*c);
                var b = a + Vector3.forward*(.67f*(d.z-a.z));
                var e = d - Vector3.right*(.56f*(d.x-a.x));
                float t = j/32f, u = 1-t;
                strip.Vertex(u*u*u*a + 3*t*u*u*b + 3*t*t*u*e + t*t*t*d);
            }

            // Turn upwards again before the handle can reach the opposite
            // nasal slope. The last T5 point (6,0,6) lies inside this section.
            for (int j = 1; j <= 24; ++j)
            for (int i = 0; i < Sides; ++i)
            {
                float t = j*Mathf.PI/48, r = 1.85f+outlet*Mathf.Cos(i*Step);
                strip.Vertex(new Vector3(4.7f+r*Mathf.Sin(t),outlet*Mathf.Sin(i*Step),7.85f-r*Mathf.Cos(t)));
            }
            for (int j = 0; j <= 17; ++j)
            {
                var pose = Outlet(j == 17 ? OutletArc+.00316f : j*OutletArc/16);
                for (int i = 0; i < Sides; ++i)
                {
                    var p = new Vector3(outlet*Mathf.Cos(i*Step),outlet*Mathf.Sin(i*Step),0);
                    strip.Vertex(pose.position*1000 + pose.rotation*p);
                }
            }
            return strip.Finish(inner ? "Vacuum bore" : "Vacuum window",inner);
        }

        // Continue in the YZ plane so an oblique view along X sees the whole
        // T5 bend. Frame shared by the swept wall, the moving body and the tank.
        static readonly float OutletArc = .006f*Mathf.Acos(.6f);
        static readonly Pose Sleeve = Outlet(OutletArc+.003f);
        static readonly Quaternion TankRotation = Sleeve.rotation;
        static readonly Vector3 Tank = Sleeve.position + TankRotation*Vector3.forward*.00786f;

        static Pose Outlet(float distance)
        {
            float a = Mathf.Clamp(distance,0,OutletArc)/.006f;
            var rotation = Quaternion.AngleAxis(-a*Mathf.Rad2Deg,Vector3.right);
            var position = new Vector3(.00655f,.006f*(1-Mathf.Cos(a)),
                .0085f+Mathf.Min(0,distance)+.006f*Mathf.Sin(a));
            position += rotation*Vector3.forward*Mathf.Max(0,distance-OutletArc);
            return new Pose(position,rotation);
        }

        static Mesh Handle()
        {
            var strip = new Strip();
            var jade = new Color(.13f,.29f,.30f);
            var gasket = new Color(.015f,.033f,.038f);
            var pearl = new Color(.71f,.79f,.76f);
            var knurl = new Color(.24f,.40f,.40f);
            var satin = new Color(.56f,.38f,.19f);

            void Section(Vector3 center,Quaternion rotation,float radius,Color tint,bool ridges = false)
            {
                tint.a = ridges ? 1 : 0;
                for (int i = 0; i < Sides; ++i)
                {
                    var p = new Vector3(radius*Mathf.Cos(i*Step),radius*Mathf.Sin(i*Step),0);
                    strip.Vertex(center+rotation*p,tint);
                }
            }
            void Collar(float length,float r,Color color,bool ribbed = false) =>
                Section(Sleeve.position*1000+TankRotation*(Vector3.forward*length),TankRotation,r,color,ribbed);
            void Body(float length,float r,Color color) =>
                Section(Tank*1000 + TankRotation*(Vector3.forward*length),TankRotation,r,color);

            // Recess the end past the leading tip at the last visible pose.
            Collar(4.16f,.001f,gasket);
            Collar(4.16f,1.31f,gasket);
            Collar(.11f,1.31f,gasket);
            Collar(0,1.7f,gasket);
            Collar(.05f,1.82f,jade);
            Collar(.18f,1.88f,knurl);
            Collar(.36f,1.9f,knurl,true);
            Collar(1.40f,2.01f,knurl,true);
            Collar(1.58f,2.02f,jade);
            Collar(1.64f,1.93f,gasket);
            Collar(1.76f,1.93f,gasket);
            Collar(1.82f,2.04f,satin);
            Collar(1.86f,2.05f,satin);
            for (int i = 1; i <= 16; ++i)
            {
                float t = i/16f;
                Collar(1.86f+6*t,2.05f+1.85f*t*t,pearl);
            }
            Body(.55f,4.14f,pearl);
            Body(.72f,4.12f,jade);
            Body(.8f,4.06f,gasket);
            Body(.94f,4.06f,gasket);
            Body(1.05f,4.18f,jade);
            Body(1.5f,4.36f,jade);
            Body(7.7f,4.56f,jade);
            Body(8.1f,4.47f,jade);
            Body(8.22f,4.37f,gasket);
            Body(8.36f,4.37f,gasket);
            Body(8.48f,4.6f,satin);
            Body(8.86f,4.68f,satin);
            Body(8.97f,4.72f,pearl);
            Body(10,4.96f,pearl);
            Body(15,5.23f,pearl);
            Body(24,5.05f,pearl);
            Body(32,4.52f,pearl);
            Body(34,4.18f,pearl);
            Body(34.85f,3.8f,pearl);
            Body(35.45f,3,pearl);
            Body(35.8f,1.9f,jade);
            Body(36,.001f,jade);
            return strip.Finish("Vacuum handle");
        }
    }
}
