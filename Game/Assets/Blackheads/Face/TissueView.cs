using Blackheads.Gestures;
using UnityEngine;
using Unity.Mathematics;

namespace Blackheads.Face
{
    // One observer of the pose and pickup events owned by Tools.
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class TissueView : MonoBehaviour
    {
        [SerializeField] LoopView loop;
        [SerializeField] GestureInput input;
        [SerializeField] MeshCollider surface;
        [SerializeField] Material cotton;
        [SerializeField] TextAsset sheet;
        [SerializeField] bool showRegistration;

        TissueInput tissue;
        MeshRenderer cloth;
        Material material;
        internal TissueSheet Sheet { get; private set; }
        internal TissueTransfer Transfer { get; private set; }
        internal const float Radius = .0035f;
        Vector3 centre;
        Quaternion orientation;
        Vector2 drift;
        float interruption, arrival;
        float contactTime, releaseTime, pressure, lift, releasePressure, releaseHeight, nearClip;
        bool touching, inspecting, marker;
        public bool Visible => cloth && cloth.enabled;
        public bool ShowRegistration { get => showRegistration; set => showRegistration = value; }
        public TissueAnchor Registration => Sheet.Ink;
        internal Vector3 Axis => Sheet.job.axis;
        internal Vector3 Centre => centre;
        internal Vector3 SheetOrigin => (Vector3)Sheet.job.origin*.001f;
        internal Vector3 Right => Sheet.job.right;
        internal Vector3 Up => Sheet.job.up;
        public bool TryBind(Vector2 tissueMeters, out TissueAnchor anchor) => Sheet.TryBind(tissueMeters, out anchor);
        public Vector3 Resolve(TissueAnchor anchor, out Vector3 normal) => Sheet.Resolve(anchor, out normal);

        void Start() => Initialize();

        internal void Initialize(float radiusMeters = Radius)
        {
            if (Sheet != null || loop.Session == null) return;
            if (loop.Character != null) surface = loop.Rest;
            tissue = input.GetComponentInChildren<TissueInput>(true);
            if (!tissue) tissue = TissueInput.Attach(input,loop.Session,loop.transform,surface,loop.Camera,radiusMeters);
            loop.AttachBlade();
            Sheet = new TissueSheet(sheet,surface.sharedMesh,loop.Count);
            Transfer = new TissueTransfer(loop,Sheet,surface,tissue);
            var obj = new GameObject(Sheet.Mesh.name);
            obj.transform.SetParent(transform,false);
            obj.AddComponent<MeshFilter>().sharedMesh = Sheet.Mesh;
            cloth = obj.AddComponent<MeshRenderer>();
            cloth.enabled = false;
            material = new Material(cotton);
            cloth.sharedMaterial = material;
            SetMarker();
        }

        void SetMarker()
        {
            marker = showRegistration;
            var point = Sheet.InkMm;
            material.SetVector("_Ink",new Vector4(point.x,point.y,marker ? 1 : 0,0));
        }

        void LateUpdate()
        {
            Tick(Time.deltaTime);
            loop.Blade?.Draw(Time.deltaTime);
            loop.Submit();
        }

        internal void Tick(float dt)
        {
            if (Sheet == null) return;
            if (marker != showRegistration) SetMarker();
            bool landed = tissue && Transfer.Register();
            if (!tissue || !tissue.isActiveAndEnabled || !input.isActiveAndEnabled ||
                input.Router.Mode != GestureMode.Tool || input.Router.SelectedTool != ToolKind.Tissue)
            {
                Hide();
                return;
            }
            if (Transfer.Pending) Touch(Transfer.Centre,Transfer.Normal,dt,true);
            else if (tissue.Pose is TissuePose pose) Touch(pose.Center,pose.Normal,dt,landed);
            else if (Visible) Release(dt);
        }

        void Touch(Vector3 next, Vector3 normal, float dt, bool refresh)
        {
            // A second pass can start while the pad is still pressed down.
            // Resume the same compression instead of replaying the 4.5 mm drop.
            if (!touching && Visible && !inspecting && lift < .05f &&
                (next-centre).sqrMagnitude < .008f*.008f)
            {
                touching = true;
                float lo = .12f, hi = .38f;
                for (int i = 0; i < 10; i++)
                {
                    float t = (lo+hi)*.5f;
                    if (Ease(.12f,.38f,t) < pressure) lo = t;
                    else hi = t;
                }
                contactTime = lo;
                refresh = true;
            }
            // A silhouette can put the next ray on the far cheek for a few
            // frames. Never carry the pad through the head on such a jump.
            if (touching && (next-centre).sqrMagnitude > .008f*.008f)
            {
                var through = Vector3.MoveTowards(centre,next,.052f*dt);
                if ((Transfer.Pending || Transfer.Count > 0) && (next-centre).sqrMagnitude < .023f*.023f &&
                    Transfer.Project(through,Axis,out var step,out var local) &&
                    (next-step).sqrMagnitude < (next-centre).sqrMagnitude)
                {
                    next = step;
                    normal = local;
                }
                else
                {
                    interruption += dt;
                    if (interruption < .10f) return;
                    Hide(false);
                }
            }
            interruption = 0;
            // Tilt the stack by less than the local triangle: at the alar
            // crease the triangle can point almost parallel to the cheek.
            // The pad itself still conforms to the full change of slope.
            float side = Mathf.InverseLerp(.012f,.016f,Mathf.Abs(next.x))
                * Mathf.InverseLerp(-.013f,-.006f,next.z);
            // The broad normal at the transition into the cheek is tilted
            // upwards. This keeps both lips of the fold below the free edges.
            var outward = new Vector3(Mathf.Clamp(next.x*48,-.72f,.72f),.37f*side,-1).normalized;
            Vector3 axis = Vector3.Slerp(outward,normal,.46f*(1-side));
            if (loop.Character != null) axis = Vector3.Slerp(normal,
                -transform.InverseTransformDirection(loop.Camera.transform.forward),.35f);
            var target = Quaternion.LookRotation(-axis,transform.InverseTransformDirection(loop.Camera.transform.up));
            bool first = !touching;
            if (first)
            {
                if (Visible) Hide(false);
                nearClip = loop.Camera.nearClipPlane;
                loop.Camera.nearClipPlane = Mathf.Min(.001f,nearClip);
                cloth.enabled = touching = true;
                contactTime = arrival = 0;
                centre = next;
                orientation = target;
            }
            float blend = 1-Mathf.Exp(-dt/.056f);
            var motion = Quaternion.Inverse(orientation)*(next-centre);
            Vector2 speed = Vector2.ClampMagnitude((Vector2)motion / Mathf.Max(dt*.023f,1e-6f),1);
            drift = Vector2.Lerp(drift,speed,blend);
            if (drift.sqrMagnitude < 1e-6f) drift = default;
            bool rotate = Quaternion.Angle(orientation,target) > .05f;
            bool moved = !next.Equals(centre);
            if (!refresh && !first && !rotate && !moved && drift == Vector2.zero && contactTime >= .38f) return;
            if (rotate) orientation = Quaternion.Slerp(orientation,target,blend);
            centre = Vector3.MoveTowards(centre,next,.052f*dt);
            arrival += dt;
            contactTime += dt;
            // A fast swipe needs the pad down sooner than a stationary press.
            if (moved) contactTime += dt*drift.magnitude*2;
            // Switching tools during flight is legal. The pad can approach,
            // but must leave room for the plug until it settles.
            if (Transfer.InFlightNear(centre)) contactTime = Mathf.Min(contactTime,.029f);
            lift = 4.5f*(1-Ease(0,.12f,contactTime));
            pressure = Ease(.12f,.38f,contactTime);
            if (!first && (loop.Character == null || arrival >= .18f))
                Transfer.Approach(dt,centre,pressure);
            Draw(first || moved || rotate,0,0);
        }

        void Release(float dt)
        {
            if (touching)
            {
                touching = false;
                releaseTime = 0;
                releasePressure = pressure;
                releaseHeight = lift;
            }
            // Source timeline, 24 fps. Release begins at frame 48.
            arrival += dt;
            float f = 48 + (releaseTime += dt)*24;
            if (f >= 184 || (releasePressure == 0 && Transfer.Count == 0 && f >= 73)) { Hide(); return; }
            drift *= Mathf.Exp(-dt/.065f);
            pressure = releasePressure*(1-Ease(48,64,f));
            lift = Mathf.Lerp(releaseHeight,4.5f,Ease(55,73,f));
            if (f < 145 || (loop.Character != null && f >= 158))
                Draw(false,releasePressure*Ease(48,58,f)*(1-Ease(58,73,f)),f);
            if (f < 70) return;
            inspecting = true;
            float blend = Ease(70,105,f)*(1-Ease(172,184,f));
            float detail = Transfer.Count == 0 ? 0 : Ease(108,142,f)*(1-Ease(169,182,f));
            var focus = SheetOrigin;
            if (detail > 0) focus = Vector3.Lerp(focus,Transfer.Focus(),detail);
            if (loop.Character != null) focus -= ExitOffset(f);
            bool fit = loop.Layout != null;
            float wide = fit ? Mathf.Clamp(.075f*loop.Camera.aspect,.034f,.038f) : .043f;
            loop.InspectTissue(focus,blend,Mathf.Lerp(wide,Transfer.Count == 1 ? .009f : .017f,detail),fit);
        }

        // At macro scale the pad is wider than the viewport. Carry the whole
        // sheet and its attached plugs out of shot before hiding the renderer.
        Vector3 ExitOffset(float f) =>
            transform.InverseTransformDirection(loop.Camera.transform.right) * (.048f*Ease(158,183,f));

        void Draw(bool refresh, float peel, float f)
        {
            ref var job = ref Sheet.job;
            job.centre = centre*1000;
            job.right = orientation*Vector3.right;
            job.up = orientation*Vector3.up;
            job.axis = orientation*Vector3.back;
            job.velocity = drift;
            job.pressure = pressure;
            job.peel = peel;
            job.lift = lift;
            job.refresh = refresh;
            job.free = f >= 73;
            // Enter from the side above the skin. Use the same offset for
            // every layer, bound plug and bounds until the sheet is seated.
            float enter = loop.Character == null ? 0 : 1-Ease(0,.18f,arrival);
            job.approach = enter*(36*job.right+18*job.axis);
            job.origin = job.centre+job.approach;
            if (job.free)
            {
                // A2.0.4 Bend keys are in the sheet's own axes. Direct the
                // final inspection towards the player's current camera.
                float rise = Ease(73,101,f), turn = Ease(82,124,f), settle = Ease(124,144,f);
                float height = 4.5f + 25.4f*rise + 4.5f*Ease(87,111,f) - 5*Ease(104,128,f) + .65f*settle;
                var camera = Quaternion.Inverse(transform.rotation)*loop.Camera.transform.rotation;
                var facing = Quaternion.Slerp(orientation,camera,rise);
                var rotation = facing * Quaternion.Euler(12*Ease(94,126,f)-6*settle,
                    168*turn-9*settle,-9*rise+15*turn-4*settle);
                job.rotation = new float3x3(rotation*Vector3.right,rotation*Vector3.back,rotation*Vector3.up);
                job.origin += height*job.axis + (1.6f*Ease(73,88,f)-9.5f*turn+.85f*settle)*job.right
                    + 2.2f*turn*job.up;
                if (loop.Character != null)
                {
                    // Bring the airborne sheet down into the approved cheek
                    // band before rotating it towards the portrait camera.
                    job.origin.y -= Mathf.Max(0,job.origin.y-1)*Ease(74,105,f);
                    job.origin += (float3)(1000*ExitOffset(f));
                }
                job.frame = Mathf.Clamp(f-73,0,72);
            }
            Sheet.Upload();
            if (Transfer.Count > 0) Transfer.Show(material);
            loop.TissueShadow(centre,(1-Ease(0,7,lift))*(1-Ease(73,92,f))*(1-enter));
        }

        static float Ease(float from, float to, float t)
        {
            float x = Mathf.Clamp01((t-from)/(to-from));
            return x*x*x*(10+x*(6*x-15));
        }

        void Hide(bool interrupt = true)
        {
            interruption = 0;
            if (interrupt && Transfer != null && (Visible || Transfer.Pending)) Transfer.Hide();
            if (!Visible) return;
            cloth.enabled = touching = false;
            drift = default;
            if (loop && loop.Camera)
            {
                loop.TissueShadow(default,0);
                if (inspecting) loop.InspectTissue(default,0);
                loop.Camera.nearClipPlane = nearClip;
            }
            inspecting = false;
        }

        void OnDisable() => Hide();
        void OnApplicationFocus(bool focused) { if (!focused) Hide(); }
        void OnApplicationPause(bool paused) { if (paused) Hide(); }
        void OnDestroy() => DisposeCopies();

        internal void DisposeCopies()
        {
            Hide();
            if (Sheet == null) return;
            Transfer.Disconnect();
            Sheet.Dispose();
            Sheet = null;
            Transfer = null;
            centre = default;
            orientation = Quaternion.identity;
            contactTime = releaseTime = pressure = lift = interruption = 0;
            if (Application.isPlaying)
            {
                Destroy(material);
                if (cloth) Destroy(cloth.gameObject);
            }
            else
            {
                DestroyImmediate(material);
                if (cloth) DestroyImmediate(cloth.gameObject);
            }
        }
    }
}
