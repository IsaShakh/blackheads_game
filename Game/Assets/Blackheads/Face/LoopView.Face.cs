using System.IO;
using System.Collections.Generic;
using Blackheads.Gestures;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Blackheads.Face
{
    public sealed partial class LoopView
    {
        [Header("Variant 02")]
        [SerializeField] CharacterProfile profile, toolsProfile;
        [SerializeField] MeshCollider variantSurface;
        [SerializeField] TextAsset variantLight, eligibility, toolsEligibility;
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
            gates[triangle] > 0 && gates[gates.Length/2+triangle] == 0;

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
            if (tools) { orbit.Navigate(local,span,immediate); return; }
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

        // Camera landmarks are resolved on the same rest mesh as the driver. A control
        // point may describe anatomy outside the allowed patch (e.g. behind a fold).
        sealed class FaceOrbit
        {
            const float Distance = .116f;
            readonly LoopView owner;
            readonly MeshCollider rest;
            readonly Camera camera;
            readonly CharacterSession character;
            readonly SupportQuery support;
            readonly List<(string id,NoseLayout.Target center)> zones = new();
            Bounds bounds;
            int index;
            Vector3 target, normal;
            Vector2 angles, neutral;
            float span, zoomVelocity;
            Vector3 velocity;
            Vector2 angularVelocity;
            public int Count => zones.Count;
            public string First => zones[0].id;
            public string Zone => zones[index].id;
            public float Radius { get; private set; } = Distance;
            public bool RightJaw => Zone == "jaw" && zones[index].center.Position.x < 0;
            public bool Step(int step) => SelectIndex((index+step+Count)%Count,false);

            public FaceOrbit(LoopView owner, CharacterSession character)
            {
                this.owner = owner;
                rest = owner.surface;
                camera = owner.view;
                this.character = character;
                support = new SupportQuery(rest,character.Layout.Support);
                // Stage visibility without moving the live camera while validating a replacement.
                var probe = new GameObject("Landmark check").AddComponent<Camera>();
                probe.enabled = false;
                probe.nearClipPlane = camera.nearClipPlane;
                probe.farClipPlane = camera.farClipPlane;
                bool first = true;
                try
                {
                    foreach (var zone in character.Zones)
                    {
                        var available = new List<NoseLayout.Target>();
                        Vector3 sum = default;
                        foreach (var p in zone.ControlPoints)
                        {
                            var rotation = Quaternion.LookRotation(-p.Normal,Vector3.up);
                            Place(probe,p.Position,rotation);
                            if (!Visible(p.Position,rotation) || !Supported(p.Triangle,p.Weights,p.Position,probe)) continue;
                            if (first) bounds = new Bounds(p.Position,Vector3.zero);
                            first = false;
                            bounds.Encapsulate(p.Position);
                            sum += p.Position;
                            available.Add(p);
                        }
                        if (available.Count == 0) continue;
                        if (zone.Id == "jaw")
                        {
                            // One owner in K6, two camera stops. The average of the
                            // two disjoint islands would put the camera on the lips.
                            foreach (var p in available)
                                if (p.Id is 52 or 57) zones.Add((zone.Id,p));
                            continue;
                        }
                        var middle = sum / available.Count;
                        var best = available[0];
                        foreach (var p in available)
                        {
                            // Prefer the foremost point in the launch zone and a central point elsewhere.
                            if (zones.Count == 0 ? p.Position.z < best.Position.z :
                                (p.Position-middle).sqrMagnitude < (best.Position-middle).sqrMagnitude) best = p;
                        }
                        zones.Add((zone.Id,best));
                    }
                }
                finally { Free(probe.gameObject); }
            }

            bool Supported(int triangle,Vector3 weights,Vector3 position,Camera view)
            {
                var area = new Footprint(new Anchor(triangle,weights),new[]{new[]{position}},.0002f);
                return support.Check(area,view).Valid;
            }

            // The tab travels 24 mm before release. Leave room for the
            // finger to keep pulling while one row waits at a target.
            float Wide => WideFor(Zone,camera.aspect);

            float WideFor(string zone,float aspect) => Mathf.Max(CloseWidth,
                Mathf.Min(Mathf.Min(zone is "chin" or "jaw" ? .046f : .028f,bounds.size.x),
                    (bounds.size.y+.018f)*aspect));

            public bool Select(string id,bool initial=false)
            {
                int next = zones.FindIndex(z => z.id == id);
                return next >= 0 && SelectIndex(next,initial);
            }

            bool SelectIndex(int next,bool initial)
            {
                string id = zones[next].id;
                if (!initial && id == character.ActiveZoneId) owner.input.Router.Reset();
                character.SelectZone(id);
                index = next;
                var p = zones[index].center;
                Aim(p.Position,p.Normal,initial ? Wide : span,initial);
                return true;
            }

            public void Resume(FaceOrbit old)
            {
                index = zones.FindIndex(z => z.id == old.Zone && (z.id != "jaw" || (z.center.Position.x < 0) == old.RightJaw));
                if (index < 0) { Select(First,true); return; }
                character.SelectZone(Zone);
                normal = old.normal;
                neutral = old.neutral;
                target = old.target;
                angles = old.angles;
                span = old.span;
                Radius = old.Radius;
            }

            public void Focus(RaycastHit hit)
            {
                var p = rest.transform.InverseTransformPoint(hit.point);
                if (!Supported(hit.triangleIndex,hit.barycentricCoordinate,p,camera)) return;
                var axis = owner.rim.Normal(hit);
                var rotation = Quaternion.LookRotation(-axis);
                if (!Visible(p,rotation)) return;
                Aim(p,axis,span,false);
                // A tap changes the subject. Keep the current angle if it still faces the skin.
                var current = new Vector2(owner.yaw,owner.pitch);
                if ((current-neutral).magnitude < 39 && Visible(p,Quaternion.Euler(current.y,current.x,0)))
                    angles = current;
            }

            public void Navigate(Vector3 local,float width,bool immediate)
            {
                var ray = new Ray(rest.transform.TransformPoint(local+Vector3.back*Distance),rest.transform.forward);
                if (rest.Raycast(ray,out var hit,2*Distance))
                    Aim(rest.transform.InverseTransformPoint(hit.point),owner.rim.Normal(hit),width,immediate);
            }

            static Vector2 Angles(Vector3 axis) => new(Mathf.Atan2(-axis.x,-axis.z)*Mathf.Rad2Deg,
                Mathf.Asin(Mathf.Clamp(axis.y,-1,1))*Mathf.Rad2Deg);

            void Aim(Vector3 p,Vector3 axis,float width,bool immediate)
            {
                target = p;
                normal = axis;
                neutral = angles = Angles(axis);
                span = Mathf.Clamp(width,CloseWidth,Wide);
                if (!immediate) return;
                Radius = Distance;
                ResetVelocity();
                owner.pivot = target;
                owner.yaw = angles.x;
                owner.pitch = angles.y;
                owner.width = span;
                owner.UpdateCamera();
            }

            static Vector2 Limit(Vector2 neutral,Vector2 requested)
            {
                requested = neutral+Vector2.ClampMagnitude(requested-neutral,39);
                requested.y = Mathf.Clamp(requested.y,-50,50);
                return requested;
            }

            bool FacesSkin(Vector3 p,Vector3 n,Quaternion rotation) =>
                Vector3.Dot(rotation*Vector3.back,n) >= .7f && Visible(p,rotation);

            // K7 must test exactly the angle and scale that its route records.
            // Unlike a drag, an out-of-range request may not silently snap to a nearer pose.
            internal bool TryAim(Camera view,SupportQuery query,string zone,NoseLayout.Target point,
                float width,Vector2 delta)
            {
                if (!(width >= CloseWidth && width <= WideFor(zone,view.aspect)) ||
                    !float.IsFinite(delta.sqrMagnitude) || delta.sqrMagnitude > 39*39 ||
                    !zones.Exists(z => z.id == zone && (zone != "jaw" ||
                        (z.center.Position.x < 0) == (point.Position.x < 0)))) return false;
                var origin = Angles(point.Normal);
                var angle = origin+delta;
                if (Limit(origin,angle) != angle) return false;
                var rotation = Quaternion.Euler(angle.y,angle.x,0);
                if (!FacesSkin(point.Position,point.Normal,rotation)) return false;
                var old = new Pose(view.transform.position,view.transform.rotation);
                float fov = view.fieldOfView;
                Place(view,point.Position,rotation);
                float distance = Distance;
                if (rest.Raycast(new Ray(view.transform.position,view.transform.forward),out var hit,view.farClipPlane))
                    distance = hit.distance;
                view.fieldOfView = Camera.FocalLengthToFieldOfView(distance,width/view.aspect);
                var area = new Footprint(new Anchor(point.Triangle,point.Weights),new[]{new[]{point.Position}},.0002f);
                // A fixed symmetric projection can ignore the FOV assignment.
                // Require the requested scale in both axes before accepting the pose.
                var projection = view.projectionMatrix;
                float scale = 2*distance/width;
                if (Mathf.Approximately(projection.m00,scale) &&
                    Mathf.Approximately(projection.m11,scale*view.aspect) && query.Check(area,view).Valid) return true;
                view.transform.SetPositionAndRotation(old.position,old.rotation);
                view.fieldOfView = fov;
                return false;
            }

            public void Rotate(Vector2 delta)
            {
                var requested = angles+new Vector2(-delta.x,delta.y)*(95/Mathf.Max(1f,camera.pixelWidth));
                requested = Limit(neutral,requested);
                // Stop at the last visible angle instead of flipping onto the opposite slope.
                for (int i=0;i<8;i++)
                {
                    var q = Quaternion.Euler(requested.y,requested.x,0);
                    if (FacesSkin(target,normal,q))
                    {
                        angles = requested;
                        break;
                    }
                    requested = (angles+requested)*.5f;
                }
            }

            bool Visible(Vector3 p,Quaternion rotation)
            {
                Vector3 forward = rest.transform.TransformDirection(rotation*Vector3.forward);
                var ray = new Ray(rest.transform.TransformPoint(p)-forward*Distance,forward);
                return rest.Raycast(ray,out var hit,Distance+.00003f) && Mathf.Abs(hit.distance-Distance)<.00003f;
            }

            void Place(Camera view,Vector3 p,Quaternion rotation)
            {
                var world = rest.transform.rotation*rotation;
                view.transform.SetPositionAndRotation(rest.transform.TransformPoint(p)-world*Vector3.forward*Distance,world);
            }

            public void Zoom(float ratio)
            {
                if (ratio>0 && float.IsFinite(ratio)) span = Mathf.Clamp(span/ratio,CloseWidth,Wide);
            }

            public void Stop()
            {
                // A tool may interrupt a flight between landmarks. Keep the matrix untouched
                // and remember the visible skin under the crosshair for the next orbit.
                if (!target.Equals(owner.pivot) && rest.Raycast(new Ray(camera.transform.position,
                        camera.transform.forward),out var hit,camera.farClipPlane))
                {
                    owner.pivot = rest.transform.InverseTransformPoint(hit.point);
                    Radius = hit.distance;
                    normal = owner.rim.Normal(hit);
                    neutral = Angles(normal);
                }
                ResetVelocity();
                target = owner.pivot;
                angles = new Vector2(owner.yaw,owner.pitch);
                span = owner.width;
            }

            void ResetVelocity()
            {
                velocity = default;
                angularVelocity = default;
                zoomVelocity = 0;
            }

            public void Move(float seconds)
            {
                float dt = Mathf.Clamp(seconds,0,1f/30);
                span = Mathf.Clamp(span,CloseWidth,Wide);
                var previous = new Vector2(owner.yaw,owner.pitch);
                if (dt == 0 || (owner.pivot.Equals(target) && previous.Equals(angles) &&
                    owner.width == span && owner.lastAspect == camera.aspect)) return;
                Radius = Mathf.MoveTowards(Radius,Distance,.06f*dt);
                owner.width = Mathf.SmoothDamp(owner.width,span,ref zoomVelocity,.09f,.09f,dt);
                if (Mathf.Abs(span-owner.width)<1e-7f) { owner.width = span; zoomVelocity = 0; }
                owner.pivot = Vector3.SmoothDamp(owner.pivot,target,ref velocity,.12f,owner.width*3.4f,dt);
                if ((owner.pivot-target).sqrMagnitude<1e-12f) { owner.pivot = target; velocity = default; }
                var next = Vector2.SmoothDamp(previous,angles,ref angularVelocity,.1f,165,dt);
                if ((angles-next).sqrMagnitude<1e-6f) { next = angles; angularVelocity = default; }
                owner.yaw = next.x;
                owner.pitch = next.y;
                owner.UpdateCamera();
            }
        }
    }
}
