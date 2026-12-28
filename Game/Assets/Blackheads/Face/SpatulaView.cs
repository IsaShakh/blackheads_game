using System.Collections.Generic;
using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Face
{
    // One observer for the lifetime of the character session. Only the last
    // supported pose is drawn, but even a sub-frame section can deliver a plug.
    internal sealed class SpatulaView
    {
        readonly LoopView loop;
        readonly SpatulaInput input;
        readonly GestureRouter router;
        readonly LoopRim surface;
        readonly Material metal, hair;
        readonly MeshRenderer renderer;
        readonly SpatulaMesh blade = new();
        readonly List<Load> loads = new();
        readonly Vector4[] tray = new Vector4[9];
        readonly List<Cargo> cargo = new();
        readonly List<Vector3> vertices = new();
        readonly bool tools = true;
        long run;
        int readMounts;
        double activeTime;
        SpatulaSample pose;
        bool dirty, touching, disposed;
        float lift;
        Vector3 centre, across, forward, height;
        Quaternion frame;

        internal bool Visible => renderer && renderer.enabled;
        internal int Count => tools ? cargo.Count : loads.Count;
        internal int Id(int i) => tools ? cargo[i].Mount.Key.Id : loads[i].Pore.Target.Id;
        internal SpatulaMesh Geometry => blade;

        internal SpatulaView(LoopView loop, SpatulaInput input, GestureRouter router,
            LoopRim surface, Material steel, Material hair)
            : this(loop,router,surface,steel,hair)
        {
            tools = false;
            this.input = input;
            input.Sampled += Sample;
        }

        internal SpatulaView(LoopView loop, GestureRouter router, LoopRim surface, Material steel, Material hair)
        {
            this.loop = loop;
            this.router = router;
            this.surface = surface;
            this.hair = hair;
            metal = new Material(steel);
            metal.SetFloat("_Part",5);
            metal.SetTexture("_Micro",loop.Skin.GetTexture("_Micro"));
            renderer = loop.AddMesh(blade.Mesh,metal);
            renderer.enabled = false;
        }

        void Sample(SpatulaSample sample)
        {
            Section(sample);
            if (!touching) return;
            for (int i=0; i<sample.Ids.Count; i++)
            {
                var pore = loop.Pore(sample.Ids[i]);
                pore.Scrape();
                loads.Add(new Load(pore,loads.Count));
            }
        }

        void Section(SpatulaSample sample)
        {
            touching = sample.Touching;
            lift = 0;
            if (!touching)
            {
                // A release can follow the last moving section in the same frame.
                // Keep its pending mesh but remove the fold at once.
                Contact(false);
                return;
            }
            pose = sample;
            dirty = true;
        }

        internal static void SetContact(Material material, Vector4 centre, Vector4 across, Vector4 travel)
        {
            material.SetVector("_Blade",centre);
            material.SetVector("_Across",across);
            material.SetVector("_Travel",travel);
        }

        void Contact(bool active)
        {
            Vector4 point = centre, side = across, travel = forward;
            point.w = active ? Mathf.Sqrt(pose.Force) : 0;
            side.w = active ? 1 : 0;
            travel.w = Mathf.SmoothStep(0,1,(Mathf.Abs(centre.x)-.012f)/.016f);
            SetContact(loop.Skin,point,side,travel);
            SetContact(metal,point,side,travel);
            SetContact(hair,point,side,travel);
            loop.Dense?.SetBlade(point,side,travel);
        }

        internal void Draw(float seconds)
        {
            if (tools || disposed) return;
            Draw(seconds,input && input.isActiveAndEnabled && router.Mode == GestureMode.Tool &&
                router.SelectedTool == ToolKind.Spatula);
        }

        void Draw(float seconds, bool selected)
        {
            if (!loop.isActiveAndEnabled || !selected)
            {
                if (Visible || dirty) Hide();
                return;
            }
            if (dirty)
            {
                dirty = false;
                centre = pose.Center;
                if (!blade.Seat(loop, surface, pose, out frame))
                {
                    Hide();
                    return;
                }
                across = blade.Across;
                forward = blade.Forward;
                height = blade.Normal;
                Contact(touching);
                renderer.enabled = true;
            }
            if (!Visible) return;
            lift = touching ? 0 : lift + seconds;
            if (lift >= .64f) { Hide(); return; }
            var offset = height * (.002f * PoreMotion.Ease(0,.15f,lift))
                - loop.transform.InverseTransformDirection(loop.Camera.transform.up)
                    * (loop.Width * 2.5f * PoreMotion.Ease(.32f,.64f,lift));
            renderer.transform.localPosition = offset;
            if (tools) return; // SkinParts places each committed body via ResolveCarrier.
            for (int i=0; i<loads.Count; i++)
            {
                var shadow = loads[i].Place(centre+offset,frame,seconds);
                if (i<tray.Length) tray[i] = shadow;
            }
            if (loads.Count>0) metal.SetVectorArray("_Tray",tray);
        }

        internal void Hide()
        {
            if (renderer) renderer.enabled = false;
            dirty = touching = false;
            if (loop && loop.Skin && hair && metal) Contact(false);
            foreach (var load in loads) load.Pore.Show(false);
        }

        internal void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (input)
            {
                input.Sampled -= Sample;
                input.gameObject.SetActive(false);
                LoopView.Free(input.gameObject);
            }
            Hide();
            cargo.Clear();
            if (renderer) LoopView.Free(renderer.gameObject);
            LoopView.Free(blade.Mesh);
            LoopView.Free(metal);
        }

        // Three lanes, three rows, then rest on the preceding layer.
        static Vector3 Cell(int slot)
        {
            float lane = slot%3 == 0 ? -.98f : slot%3 == 1 ? .98f : 0;
            return new Vector3(lane,2.32f*(slot/3%3),.95f*(slot/9))*.001f;
        }

        static Vector4 Shadow(Vector3 position, Bounds bounds)
        {
            var p = (position+bounds.center)*1000;
            return new Vector4(-p.x,p.y,bounds.extents.x*1000,bounds.extents.y*1000);
        }

        // A mount describes the contact point in one tray cell. K2 assigns the
        // cell only at commit, so even simultaneous candidates can use this pose.
        internal Mount? BladeCarrier(PartKey key)
        {
            if (!tools || disposed || loop.Parts == null || !loop.Session.TryRead(key,out var part) ||
                !part.Linked || part.Kind is not (1 or 9 or 10)) return null;

            var site = loop.Site(key.Id);
            var shape = site.Shape;
            Quaternion rotation;
            double width, length;
            if (part.Kind == 1)
            {
                // Lay the curved axis along the tray and keep its narrower side
                // across the lane, clear of the raised rails.
                var axis = PoreMotion.RetainedTip(Vector3.zero,shape,1);
                rotation = Quaternion.AngleAxis(90,Vector3.up)*Quaternion.FromToRotation(axis,Vector3.down);
                width = shape.MouthDiameterMeters;
                length = axis.magnitude+site.Data.heightM;
            }
            else if (part.Kind == 9)
            {
                rotation = Quaternion.FromToRotation(Vector3.forward,Vector3.down);
                var bend = Quaternion.Inverse(site.Rotation)*new Vector3(part.Bend.X,part.Bend.Y,part.Bend.Z);
                bend.z = 0;
                if (bend.sqrMagnitude > 1e-12f) rotation *= Quaternion.FromToRotation(bend,Vector3.up);
                // BodyRadiusM at the instant the neck reaches zero.
                width = 2*System.Math.Sqrt(2.4)*shape.PortionRadiusM;
                length = shape.LengthM;
            }
            else
            {
                rotation = Quaternion.AngleAxis(-90,Vector3.forward);
                width = site.Data.widthM;
                length = site.Data.lengthM;
            }
            // Rails begin at 76% of the 1.83 mm half-width. The two outer
            // lanes are 0.98 mm off centre, leaving 0.41 mm on either side.
            if (!(width > 0 && width <= .00082 && length > 0 && length <= .00232)) return null;
            return new Mount(key,0,new System.Numerics.Vector3(0,.00086f,SpatulaMesh.Deck*.001f),
                new System.Numerics.Quaternion(rotation.x,rotation.y,rotation.z,rotation.w));
        }

        internal void Apply(in ToolPose pose,in Snapshot current)
        {
            if (disposed || pose.Tool != ToolCode.Spatula || pose.Run != current.Run ||
                current.Run != loop.Session.Current.Run) return;
            Restore(current);
            Section(pose.Valid && pose.Blade.HasValue ? pose.Blade.Value : default);
        }

        internal void Advance(float dt,double active,bool selected,Snapshot current)
        {
            if (disposed || current.Run != loop.Session.Current.Run) return;
            Restore(current);
            activeTime = active;
            Draw(dt,selected);
        }

        internal void Clear(long run)
        {
            if (disposed || run != this.run) return;
            Hide();
            pose = default;
            lift = 0;
            cargo.Clear();
            readMounts = 0;
            System.Array.Clear(tray,0,tray.Length);
            metal.SetVectorArray("_Tray",tray);
        }

        // K2 mounts are append-only for one run. Blade.Ids contains only 01,
        // whereas the manifest must also include released filaments and flakes.
        void Restore(Snapshot current)
        {
            if (run != current.Run)
            {
                Clear(run);
                run = current.Run;
            }
            if (loop.Parts == null) return;
            while (readMounts < current.Mounts.Count)
            {
                var mount = current.Mounts[readMounts++];
                if (!loop.Session.TryRead(mount.Key,out var part) || part.Owner != Owner.Tray ||
                    mount.CarrierId != part.CarrierId) continue;
                foreach (var body in loop.Parts.Bodies)
                {
                    if (!body.State.Key.Equals(mount.Key)) continue;
                    cargo.Add(new Cargo(mount,body.Mesh,part.Kind,CollectedAt(mount.Key)));
                    break;
                }
            }
        }

        double CollectedAt(PartKey key)
        {
            var history = loop.Session.Transitions;
            for (int i=history.Count-1; i>=0; --i)
            {
                var t = history[i];
                if (t.Event == EventKind.Collected && t.Key.Equals(key)) return t.At;
            }
            return double.NegativeInfinity;
        }

        internal Pose? ResolveCarrier(in Mount mount,SkinSite site,PartState part,Snapshot current)
        {
            if (!Visible || run != current.Run || part.Owner != Owner.Tray ||
                !mount.Key.Equals(part.Key) || mount.CarrierId != part.CarrierId ||
                (uint)mount.Slot >= cargo.Count) return null;
            var item = cargo[mount.Slot];
            if (!item.Mount.Key.Equals(mount.Key)) return null;

            // SkinParts has now rebuilt the original mesh in its released pose.
            // Measure that mesh, including its curved tip, again after an LOD change.
            var bounds = item.Fit(vertices);
            int slot = mount.Slot;
            var root = Cell(slot)+new Vector3(mount.LocalM.X-bounds.center.x,
                mount.LocalM.Y-bounds.min.y,mount.LocalM.Z-bounds.min.z);
            float slide = 1-PoreMotion.Ease(0,.14f,(float)(activeTime-item.At));
            // Leave room for a 2 mm filament in the preceding row.
            root.y -= (slot%9 >= 3 && cargo[slot-3].Kind == 9 ? .00030f : .00068f)*slide;
            root.z += .00013f*slide;
            if (slot < tray.Length)
            {
                var shadow = Shadow(root,bounds);
                if (tray[slot] != shadow)
                {
                    tray[slot] = shadow;
                    metal.SetVectorArray("_Tray",tray);
                }
            }
            return new Pose(centre+renderer.transform.localPosition+frame*root,frame*item.Rotation);
        }

        // Keep only measurements of the existing F3 mesh. Visibility and the
        // single renderer per key are owned by SkinParts, including on rebind.
        sealed class Cargo
        {
            internal readonly Mount Mount;
            internal readonly byte Kind;
            internal readonly Quaternion Rotation;
            internal readonly double At;
            readonly Mesh mesh;
            Bounds bounds;
            int count;

            internal Cargo(Mount mount, Mesh mesh, byte kind, double at)
            {
                Mount = mount;
                Kind = kind;
                this.mesh = mesh;
                At = at;
                var q = mount.Rotation;
                Rotation = new Quaternion(q.X,q.Y,q.Z,q.W);
            }

            internal Bounds Fit(List<Vector3> vertices)
            {
                if (count == mesh.vertexCount) return bounds;
                mesh.GetVertices(vertices);
                count = vertices.Count;
                bounds = new Bounds(Rotation*vertices[0],Vector3.zero);
                for (int i=1; i<count; ++i) bounds.Encapsulate(Rotation*vertices[i]);
                return bounds;
            }
        }

        // Fit the actual released shape, including its bent tip, once per ID.
        // Coordinates in this frame are width, distance up the tray and height.
        sealed class Load
        {
            internal readonly PoreMotion Pore;
            readonly Quaternion rotation;
            readonly Vector3 root;
            readonly Bounds bounds;
            float age;

            internal Load(PoreMotion pore, int index)
            {
                Pore = pore;
                Vector3 axis = default;
                for (int i=0; i<pore.VertexCount; i++) axis += pore.Point(i)-pore.ClearRoot;
                rotation = Quaternion.FromToRotation(axis,Vector3.down);
                var shape = new Bounds(Vector3.zero,Vector3.zero);
                for (int i=0; i<pore.VertexCount; i++)
                    shape.Encapsulate(rotation*(pore.Point(i)-pore.ClearRoot));
                bounds = shape;
                root = Cell(index)+new Vector3(-bounds.center.x,.00086f-bounds.min.y,
                    SpatulaMesh.Deck*.001f-bounds.min.z);
            }

            internal Vector4 Place(Vector3 origin, Quaternion tray, float seconds)
            {
                age += seconds;
                float t = PoreMotion.Ease(0,.14f,age);
                Vector3 position = root;
                position.y -= .00068f*(1-t);
                position.z += .00013f*(1-t);
                Pore.Place(origin+tray*position,tray*rotation);
                Pore.Show(true);
                return Shadow(position,bounds);
            }
        }
    }
}
