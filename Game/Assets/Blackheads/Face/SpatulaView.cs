using System.Collections.Generic;
using Blackheads.Gestures;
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
        SpatulaSample pose;
        bool dirty, touching;
        float lift;
        Vector3 centre, across, forward, height;
        Quaternion frame;

        internal bool Visible => renderer && renderer.enabled;
        internal int Count => loads.Count;
        internal int Id(int i) => loads[i].Pore.Target.Id;
        internal SpatulaMesh Geometry => blade;

        internal SpatulaView(LoopView loop, SpatulaInput input, GestureRouter router,
            LoopRim surface, Material steel, Material hair)
        {
            this.loop = loop;
            this.input = input;
            this.router = router;
            this.surface = surface;
            this.hair = hair;
            metal = new Material(steel);
            metal.SetFloat("_Part",5);
            metal.SetTexture("_Micro",loop.Skin.GetTexture("_Micro"));
            renderer = loop.AddMesh(blade.Mesh,metal);
            renderer.enabled = false;
            input.Sampled += Sample;
        }

        void Sample(SpatulaSample sample)
        {
            touching = sample.Touching;
            if (!touching)
            {
                Contact(false);
                // Lift the last supported pose, never interpolate across a gap.
                lift = 0;
                return;
            }
            pose = sample;
            dirty = true;
            lift = 0;
            for (int i=0; i<sample.Ids.Count; i++)
            {
                var pore = loop.Pore(sample.Ids[i]);
                pore.Scrape();
                loads.Add(new Load(pore,loads.Count));
            }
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
            loop.Dense.SetBlade(point,side,travel);
        }

        internal void Draw(float seconds)
        {
            if (!loop.isActiveAndEnabled || !input || !input.isActiveAndEnabled ||
                router.Mode != GestureMode.Tool || router.SelectedTool != ToolKind.Spatula)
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
            if (loop.Skin && hair) Contact(false);
            foreach (var load in loads) load.Pore.Show(false);
        }

        internal void Dispose()
        {
            if (input)
            {
                input.Sampled -= Sample;
                input.gameObject.SetActive(false);
                LoopView.Free(input.gameObject);
            }
            Hide();
            if (renderer) LoopView.Free(renderer.gameObject);
            LoopView.Free(blade.Mesh);
            LoopView.Free(metal);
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
                // Three lanes, three rows, then rest on the preceding layer.
                float lane = index%3 == 0 ? -.98f : index%3 == 1 ? .98f : 0;
                root = new Vector3(lane*.001f-bounds.center.x,
                    (.86f + 2.32f*(index/3%3))*.001f-bounds.min.y,
                    (SpatulaMesh.Deck + .95f*(index/9))*.001f-bounds.min.z);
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
                var centre = (position+bounds.center)*1000;
                return new Vector4(-centre.x,centre.y,bounds.extents.x*1000,bounds.extents.y*1000);
            }
        }
    }
}
