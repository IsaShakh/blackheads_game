using System.IO;
using Blackheads.Gestures;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Blackheads.Face
{
    public sealed partial class LoopView
    {
        [Header("Variant 02")]
        [SerializeField] CharacterProfile profile;
        [SerializeField] MeshCollider variantSurface;
        [SerializeField] TextAsset variantLight, eligibility;
        [SerializeField] Material variantSkin;
        [SerializeField] MeshRenderer fibres;
        Material hair;
        [SerializeField] string variantHash, variantMesh, variantMasks, variantControls;

        public CharacterSession Character { get; private set; }
        internal MeshCollider Rest => surface;
        internal Mesh Display => display;
        internal Material Skin => skin;
        byte[] gates;
        Vector3 destination;
        bool moving, pendingZone;
#if UNITY_EDITOR
        internal bool OriginalSeat { get; set; }
#endif

        internal bool Allowed(int triangle) => triangle >= 0 && triangle < gates.Length/2 &&
            gates[triangle] > 0 && gates[triangle] <= 3 && gates[gates.Length/2+triangle] == 0;

        CharacterSession OpenCharacter()
        {
            var mesh = surface.sharedMesh;
            if (gates.Length != 2 * (mesh.GetIndexCount(0)/3) ||
                !surface.transform.localToWorldMatrix.Equals(transform.localToWorldMatrix))
                throw new InvalidDataException("Face collider or triangle gates changed.");
            var session = profile.CreateSession(surface,input.Router);
            if (session.MeshVersion != variantMesh || session.MasksVersion != variantMasks ||
                session.ControlPointsVersion != variantControls || session.Loop == null ||
                session.Zones.Count != 3 || session.Zones[0].Id != "nose" ||
                session.Zones[1].Id != "left-cheek" || session.Zones[2].Id != "right-cheek")
                throw new InvalidDataException("Rebuild the diagnostic profile.");
            for (int i = 0; i < session.Layout.Count; i++)
            {
                var t = session.Layout[i];
                if (!Allowed(t.Triangle) || !session.TryGetPoreZone(t.Id,out var zone)
                    || zone != session.Zones[gates[t.Triangle]-1].Id)
                    throw new InvalidDataException("Excluded or misplaced pore " + t.Id);
            }
            return session;
        }

        internal NoseLayout.Target Control(int id)
        {
            foreach (var zone in Character.Zones)
                for (int i = 0; i < zone.ControlPoints.Count; ++i)
                    if (zone.ControlPoints[i].Id == id) return zone.ControlPoints[i];
            throw new InvalidDataException("Missing camera anchor " + id);
        }

        // Restrict the window in physical units. Do not pan into unfinished eyes.
        // Leave the projection at a constant distance even at the 7.6 mm stop.
        float Top(float x) => .0205f + .005f * (1 - Mathf.SmoothStep(0,1,Mathf.Abs(x)/.015f))
            - .5f*width/view.aspect;

        internal void Navigate(Vector3 local, float span, bool immediate = false)
        {
            width = Mathf.Clamp(span, CloseWidth, Mathf.Min(.028f,.037f * view.aspect));
            float x = Mathf.Clamp(local.x,-.059f,.059f);
            float y = Mathf.Clamp(local.y,-.008f,Top(x));
            var ray = new Ray(transform.TransformPoint(new Vector3(x,y,-.065f)),transform.forward);
            if (!surface.Raycast(ray,out var hit,.22f)) return;
            destination = transform.InverseTransformPoint(hit.point);
            moving = pendingZone = true;
            if (immediate) SetPivot(destination);
        }

        void SetPivot(Vector3 next)
        {
            // A fast pinch can widen the field before the pan catches up.
            // Keep the entire interpolated trajectory below the eyelids.
            next.y = Mathf.Min(next.y,Top(next.x));
            pivot = next;
            moving = (pivot-destination).sqrMagnitude > 1e-12f;
            float mm = Mathf.Abs(pivot.x)*1000;
            // Broad orientation, independent of the sharp normals at a fold.
            yaw = -Mathf.Sign(pivot.x) * (22*Mathf.SmoothStep(0,1,mm/17)
                + 36*Mathf.SmoothStep(0,1,(mm-23)/38));
            pitch = -3;
            UpdateCamera();
        }

        void MoveCamera(float seconds)
        {
            if (zoom != 1 || lastAspect != view.aspect)
            {
                Navigate(destination,width/zoom);
                zoom = 1;
                UpdateCamera();
            }
            if (moving)
            {
                var next = Vector3.Lerp(pivot,destination,1-Mathf.Exp(-seconds/.065f));
                SetPivot((next-destination).sqrMagnitude < 1e-10f ? destination : next);
            }
            // SelectZone cancels the router. A held drag or pinch may pause
            // on a boundary, so wait for both camera settling and release.
            if (moving || !pendingZone || input.Router.Mode != GestureMode.Camera) return;
            if (Mouse.current != null && Mouse.current.leftButton.isPressed) return;
            if (Touchscreen.current != null)
                foreach (var touch in Touchscreen.current.touches)
                    if (touch.press.isPressed) return;

            pendingZone = false;
            var ray = view.ViewportPointToRay(new Vector3(.5f,.5f));
            if (surface.Raycast(ray,out var hit,.3f) && Allowed(hit.triangleIndex))
            {
                var zone = Character.Zones[gates[hit.triangleIndex]-1].Id;
                if (zone != Character.ActiveZoneId) Character.SelectZone(zone);
            }
        }
    }
}
