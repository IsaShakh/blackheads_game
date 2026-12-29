using Blackheads.Gestures;
using Blackheads.Session;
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
        TissueMounts mounts;
        ToolPose contact;
        double began, ended;
        float flip, resumedPressure;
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
        internal bool Covers(Vector3 site) => Visible && contact.Valid && lift < .05f && pressure > .05f &&
            (site-centre).sqrMagnitude <= Radius*Radius;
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
            CreateSheet(loop.Count);
            Transfer = new TissueTransfer(loop,Sheet,surface,tissue);
        }

        void CreateSheet(int capacity)
        {
            Sheet = new TissueSheet(sheet,surface.sharedMesh,capacity);
            var obj = new GameObject(Sheet.Mesh.name);
            obj.transform.SetParent(transform,false);
            obj.AddComponent<MeshFilter>().sharedMesh = Sheet.Mesh;
            cloth = obj.AddComponent<MeshRenderer>();
            cloth.enabled = false;
            material = new Material(cotton);
            cloth.sharedMaterial = material;
            SetMarker();
        }

        // ToolsV2 drives this disabled component explicitly. Never attach a
        // second gesture listener or change the camera used for sampling.
        internal void InitializeCarrier()
        {
            var current = loop.Session.Current;
            if (mounts?.Run == current.Run) return;
            if (mounts != null) Clear(mounts.Run);
            if (Sheet != null && (Transfer != null || Sheet.job.plugs.Length < current.Parts.Count))
                DisposeCopies();
            surface = loop.Rest;
            // Four slots minimum selects the indexed, per-vertex shadow pass.
            if (Sheet == null) CreateSheet(Mathf.Max(4,current.Parts.Count));
            mounts = new TissueMounts(loop,Sheet,current.Run);
        }

        internal bool BindCarrier(PartKey key,Vector2 sheetM,out Mount mount)
        {
            mount = default;
            const float limit = Radius + 1e-8f; // Same round-off as TissueStroke.TryPickup.
            return mounts != null && key.Run == mounts.Run && sheetM.sqrMagnitude <= limit*limit &&
                TryBind(sheetM,out var anchor) && mounts.TryBind(key,sheetM,anchor,out mount);
        }

        internal void Apply(in ToolPose pose,in Snapshot current)
        {
            if (pose.Tool != ToolCode.Tissue || pose.Run != current.Run || mounts?.Run != pose.Run) return;
            if (!pose.Valid)
            {
                if (pose.Factors.Length == 4 && pose.Factors[3] > 0) flip = pose.Factors[3];
                // Ended publishes its last contact and an empty pose at the
                // same stamp. Only a subsequent Flip sustains the inspection.
                else if (contact.Valid && System.Math.Abs(contact.At-pose.At) <= 1e-9) ended = pose.At;
                else Hide();
                return;
            }
            if (pose.Points.Length != 16+pose.PickupKeys.Length || pose.Factors.Length != 4) { Hide(); return; }
            if (!contact.Valid || ended >= 0 || flip > 0)
            {
                mounts.Finish();
                // A close new stroke during the first peel can keep the
                // existing compression. A turned pad has to enter again.
                bool resume = Visible && lift < .05f && (pose.Center-centre).sqrMagnitude < .008f*.008f;
                began = pose.At-(resume ? .18 : 0);
                resumedPressure = resume ? pressure : 0;
                ended = -1;
                flip = 0;
                drift = default;
            }
            else
            {
                float step = Mathf.Max(.0001f,(float)(pose.At-contact.At));
                var motion = new Vector2(pose.Factors[1],pose.Factors[2]);
                var speed = Vector2.ClampMagnitude(motion/(.023f*step),1);
                drift = Vector2.Lerp(drift,speed,1-Mathf.Exp(-step/.056f));
            }
            contact = pose;
            mounts.Accept(pose,current,began+.18);
        }

        internal void Advance(float dt,double active,bool selected,Snapshot current)
        {
            if (mounts?.Run != current.Run) return;
            if (!selected || (ended >= 0 && active > ended+1e-9 && flip == 0) || flip >= 1)
            {
                Hide();
                return;
            }
            if (!contact.Valid) return;
            if (marker != showRegistration) SetMarker();
            bool moving = mounts.Moving(current);
            var waypoint = mounts.Prepare(current,active);
            var pose = waypoint ?? contact;
            var rotation = Quaternion.LookRotation(-pose.Normal,Vector3.Cross(pose.Tangent,pose.Normal));
            bool refresh = !Visible || !centre.Equals(pose.Center) || !orientation.Equals(rotation);
            cloth.enabled = true;
            centre = pose.Center;
            orientation = rotation;
            arrival = (float)(active-began);
            float f = waypoint.HasValue || flip == 0 ? 0 : 48+136*flip;
            if (f > 0) drift *= Mathf.Exp(-dt/.065f);
            if (drift.sqrMagnitude < 1e-6f) drift = default;
            float press = Mathf.Max(pose.Factors[0],resumedPressure*(1-Ease(.3f,.56f,arrival)));
            pressure = press*(1-Ease(48,64,f));
            lift = 4.5f*Mathf.Max(1-Ease(0,.12f,arrival),Ease(55,73,f));
            if (f < 73) lift = Mathf.Max(lift,mounts.Clearance(current,centre));
            // T3 clips individual sectors near a fold. A narrower supported
            // patch leaves more curl in the free hem, never another pickup.
            float width = 0;
            for (int i = 0; i < 16; ++i) width += Vector3.Distance(pose.Center,pose.Points[i]);
            float curl = .35f*Mathf.Clamp01(1-width/(16*Radius));
            ref var job = ref Sheet.job;
            if (!moving && !refresh && f == 0 && !job.free && arrival >= .18f &&
                math.lengthsq(job.approach) == 0 && math.lengthsq(job.velocity) == 0 &&
                drift == Vector2.zero && pressure == job.pressure && lift == job.lift && curl == job.peel) return;
            Draw(refresh,Mathf.Max(curl,press*Ease(48,58,f))*(1-Ease(58,73,f)),f);
        }

        internal Pose? ResolveCarrier(in Mount mount,SkinSite site,PartState part,Snapshot current) =>
            Visible && mounts?.Run == current.Run && site.Id == part.Key.Id && part.Owner == Owner.Tissue &&
            part.Key.Equals(mount.Key) ? mounts.Resolve(mount) : null;

        internal void Clear(long run)
        {
            if (mounts?.Run != run) return;
            Hide();
            mounts.Clear();
            mounts = null;
            centre = default;
            orientation = Quaternion.identity;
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
            if (Transfer == null) return;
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
                if (mounts != null)
                {
                    // The T3 camera stays fixed. Centre the inspection on
                    // the sampled ray instead of moving the camera to the pad.
                    var eye = transform.InverseTransformPoint(loop.Camera.transform.position);
                    var towards = (eye-centre).normalized;
                    var aim = Vector3.Slerp((Vector3)job.axis,towards,rise);
                    job.origin = job.centre + (float3)(height*aim + 1000*ExitOffset(f));
                }
                else if (loop.Character != null)
                {
                    // Bring the airborne sheet down into the approved cheek
                    // band before rotating it towards the portrait camera.
                    job.origin.y -= Mathf.Max(0,job.origin.y-1)*Ease(74,105,f);
                    job.origin += (float3)(1000*ExitOffset(f));
                }
                job.frame = Mathf.Clamp(f-73,0,72);
            }
            Sheet.Upload();
            if (Transfer != null && Transfer.Count > 0) Transfer.Show(material);
            loop.TissueShadow(centre,(1-Ease(0,7,lift))*(1-Ease(73,92,f))*(1-enter));
        }

        static float Ease(float from, float to, float t)
        {
            float x = Mathf.Clamp01((t-from)/(to-from));
            return x*x*x*(10+x*(6*x-15));
        }

        void Hide(bool interrupt = true)
        {
            if (mounts != null)
            {
                mounts.Finish();
                contact = default;
                resumedPressure = flip = 0;
                began = ended = -1;
                drift = default;
            }
            interruption = 0;
            if (interrupt && Transfer != null && (Visible || Transfer.Pending)) Transfer.Hide();
            if (!Visible) return;
            cloth.enabled = touching = false;
            drift = default;
            if (loop && loop.Camera)
            {
                loop.TissueShadow(default,0);
                if (Transfer != null)
                {
                    if (inspecting) loop.InspectTissue(default,0);
                    loop.Camera.nearClipPlane = nearClip;
                }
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
            Transfer?.Disconnect();
            mounts = null;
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
