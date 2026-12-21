using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.InputSystem;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face
{
    // One instance for the shared scene. The collider remains at rest. Only the
    // display copies receive deformation. LoopSession owns every extraction.
    public sealed class LoopView : MonoBehaviour
    {
        [SerializeField] GestureInput input;
        [SerializeField] MeshCollider surface;
        [SerializeField] Camera view;
        [SerializeField] TextAsset anchors, bindings, studio;
        [SerializeField] LoopFeedback feedback;
        [SerializeField] Material skin, wax, metal;

        const float PickRadius = .00125f;
        const float InitialStroke = .4f; // Fraction of indentation before extraction.
        const float CompressionSeconds = .43f;
        readonly PoreMotion[] pores = new PoreMotion[3];
        readonly Vector4[] shapes = new Vector4[3], normals = new Vector4[3];
        readonly Mesh[] plugs = new Mesh[3];
        FaceBinding face;
        LoopRim rim;
        Mesh display;
        MeshRenderer wire;
        Vector3 point, axis;
        float held, path, alignment, strokeScale = 1;
        bool touching;
        int selected;
        Vector3 pivot = new(0, .007f, -.011f);
        float pitch = -6.277f, yaw, width = .052f, zoom = 1;
        float lastAspect;

        public LoopSession Session { get; private set; }
        public Camera Camera => view;
        public float Pressure { get; private set; }
        internal float Indentation => Pressure * strokeScale;
        public PoreMotion Pore(int id) => pores[id - 1];
        public bool LoopVisible => wire && wire.enabled;
        internal int SelectedId => selected;
        internal LoopRim Rim => rim;
        public float Width => width;
        public const float CloseWidth = .0076f;

        void Awake()
        {
            Initialize();
            feedback.Bind(Session);
            LoopDiagnostics.Attach(input, Session);
        }

        // Also used on a disposable instance for offline camera captures.
        internal void Initialize()
        {
            if (Session != null) return;
            face = FaceBinding.Load(transform, anchors.text, bindings.text);
            rim = new LoopRim(surface);
            skin = new Material(skin);
            wax = new Material(wax);
            metal = new Material(metal);
            for (int i = 0; i < pores.Length; i++)
            {
                if (!face.TryGetTarget(i + 1, out var target))
                    throw new System.IO.InvalidDataException("Missing control pore");
                var filter = target.Plug.GetComponent<MeshFilter>();
                var copy = plugs[i] = Instantiate(filter.sharedMesh);
                copy.MarkDynamic();
                filter.sharedMesh = copy;
                filter.GetComponent<MeshRenderer>().sharedMaterial = wax;
                pores[i] = new PoreMotion(target, copy);
                normals[i] = target.Normal;
            }
            display = ContactSurface.Create(surface.sharedMesh, pores, studio.bytes, face.MeshHash);
            surface.GetComponent<MeshRenderer>().enabled = false;
            AddMesh(display, skin);
            wire = AddMesh(rim.Mesh, metal);
            wire.enabled = false;
            Session = new LoopSession(new LoopState(1), new LoopState(2), new LoopState(3));
            UpdateCamera();
            Draw();
        }

        MeshRenderer AddMesh(Mesh mesh, Material material)
        {
            var obj = new GameObject(mesh.name);
            obj.transform.SetParent(transform, false);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        void OnEnable() => Connect();
        internal void Connect()
        {
            input.Router.Rotate += Orbit;
            input.Router.Zoom += Zoom;
            input.Router.Focus += Focus;
            input.Router.ToolContact += Contact;
            Session.Stepped += Apply;
        }

        void OnDisable()
        {
            if (Session == null) return;
            Release();
            Pressure = 0;
            zoom = 1;
            Draw();
            Disconnect();
        }

        internal void Disconnect()
        {
            input.Router.Rotate -= Orbit;
            input.Router.Zoom -= Zoom;
            input.Router.Focus -= Focus;
            input.Router.ToolContact -= Contact;
            Session.Stepped -= Apply;
        }

        void OnDestroy() => DisposeCopies();
        internal void DisposeCopies()
        {
            if (rim == null) return;
            foreach (var mesh in plugs) Free(mesh);
            Free(display);
            Free(rim.Mesh);
            Free(skin);
            Free(wax);
            Free(metal);
            rim = null;

            static void Free(Object item)
            {
                if (Application.isPlaying) Destroy(item);
                else DestroyImmediate(item);
            }
        }

        void Orbit(Vector2 delta)
        {
            float scale = 120f / Mathf.Max(1, view.pixelWidth);
            yaw = Mathf.Clamp(yaw - delta.x * scale, -60, 60);
            pitch = Mathf.Clamp(pitch + delta.y * scale, -45, 45);
            UpdateCamera();
        }

        void Zoom(float ratio) => zoom *= ratio;

        void Focus(Vector2 screen)
        {
            if (!surface.Raycast(view.ScreenPointToRay(screen), out var hit, view.farClipPlane)) return;
            pivot = transform.InverseTransformPoint(hit.point);
            UpdateCamera();
        }

        internal void Frame(Vector3 center, float angle, float widthMeters)
        {
            pivot = center;
            yaw = -angle;
            width = widthMeters;
            UpdateCamera();
        }

        // A temporary inspection shot. The player's focus, pitch, yaw and zoom
        // remain authoritative and are restored even on an interrupted turn.
        internal void InspectTissue(Vector3 centre, float blend)
        {
            UpdateCamera();
            if (blend <= 0) return;
            float span = Mathf.Lerp(width, .043f, blend);
            float distance = Mathf.Min(.146f, span / .4f);
            view.transform.position = transform.TransformPoint(Vector3.Lerp(pivot, centre, blend))
                - view.transform.forward * distance;
            view.fieldOfView = Camera.FocalLengthToFieldOfView(distance, span / view.aspect);
        }

        internal void TissueShadow(Vector3 centre, float weight)
        {
            if (skin && rim != null)
                skin.SetVector("_Tissue", new Vector4(centre.x, centre.y, centre.z, weight));
        }

        void UpdateCamera()
        {
            lastAspect = view.aspect;
            float distance = Mathf.Min(.146f, width / .4f);
            var rotation = transform.rotation * Quaternion.Euler(pitch, yaw, 0);
            view.transform.SetPositionAndRotation(transform.TransformPoint(pivot) - rotation * Vector3.forward * distance, rotation);
            view.fieldOfView = Camera.FocalLengthToFieldOfView(distance, width / lastAspect);
        }

        void Contact(int finger, Phase phase, Vector2 screen)
        {
            if (phase == Phase.Canceled || phase == Phase.Ended)
            {
                Release();
                if (phase == Phase.Canceled) Pressure = 0;
                return;
            }
            // Keep the tip clear of a real fingertip. A mouse aims at the cursor.
            if (finger >= 0)
                screen.y += Mathf.Min(view.pixelHeight * .11f, Screen.dpi > 0 ? Screen.dpi * .34f : view.pixelWidth * .16f);
            var ray = view.ScreenPointToRay(screen);
            if (!surface.Raycast(ray, out var hit, view.farClipPlane)) { Release(); return; }

            int id = face.Pick(surface, ray, PickRadius);
            var next = transform.InverseTransformPoint(hit.point);
            var normal = rim.Normal(hit);
            alignment = 1;
            if (face.TryGetTarget(id, out var target))
            {
                float distance = Vector3.Distance(next, target.Position) / PickRadius;
                alignment = 1 - Mathf.SmoothStep(0, 1, distance);
                next = Vector3.Lerp(next, target.Position, alignment);
                normal = Vector3.Slerp(normal, target.Normal, alignment);
            }
            if (!rim.Fit(next, normal)) { Release(); return; }
            if (touching)
            {
                path += Vector3.Distance(point, next);
                // Preserve intermediate target changes even between two frames.
                if (selected != id) Session.Step(id, Session.LastStep.Pressure, 0, false);
            }
            selected = id;
            touching = wire.enabled = true;
            point = next;
            axis = normal;
        }

        void Release()
        {
            if (!touching) return;
            touching = false;
            if (wire) wire.enabled = false;
            Session.Step(selected, 0, 0, true);
            selected = 0;
            held = path = 0;
        }

        void Apply(LoopResult result)
        {
            if (result.PoreId > 0) Pore(result.PoreId).Apply(result);
            if (!touching) return;
            // Force reaches its maximum before the skin finishes yielding.
            // Reserve travel for extraction, fading to a normal press on a miss.
            float stroke = Mathf.Lerp(InitialStroke, 1, result.Progress);
            strokeScale = result.PoreId == 0 ? 1 : Mathf.Lerp(1, stroke, alignment);
        }

        void LateUpdate()
        {
#if UNITY_EDITOR || UNITY_STANDALONE
            if (input.Router.Mode == GestureMode.Camera && Mouse.current != null)
                Zoom(Mathf.Pow(1.16f, Mathf.Clamp(Mouse.current.scroll.ReadValue().y, -1, 1)));
#endif
            Tick(Time.deltaTime);
        }

        internal void Tick(float seconds)
        {
            if (zoom != 1 || lastAspect != view.aspect)
            {
                width = Mathf.Clamp(width / zoom, CloseWidth, .064f);
                zoom = 1;
                UpdateCamera();
            }

            // Same hold and slide calibration as the input team's TestLoop.
            if (touching && seconds <= 0)
                Session.Step(selected, Session.LastStep.Pressure, 0, false);
            else if (touching)
            {
                held += seconds;
                float pressure = Mathf.Clamp01(held / .4f) / (1 + path / seconds / .08f);
                path = 0;
                Session.Step(selected, pressure, seconds, false, alignment);
            }
            Advance(seconds);
        }

        internal void Advance(float seconds)
        {
            // The skin takes a little longer to compress than the input force
            // takes to ramp up. Keep moving through the end of initial resistance.
            if (touching) Pressure = Mathf.Min(Session.LastStep.Pressure, Pressure + seconds / CompressionSeconds);
            else Pressure = Mathf.MoveTowards(Pressure, 0, seconds / .16f);
            foreach (var pore in pores)
                pore.Advance(seconds, touching && selected == pore.Target.Id ? Pressure * alignment : 0);
            Draw();
        }

        void Draw()
        {
            for (int i = 0; i < pores.Length; i++)
            {
                var p = pores[i];
                shapes[i] = new Vector4(p.Opening, p.Recovery, p.WallDepthMm, p.RadiusMm);
                normals[i].w = p.Phase;
            }
            skin.SetVectorArray("_Shapes", shapes);
            skin.SetVectorArray("_PoreNormals", normals);
            var contact = new Vector4(point.x, point.y, point.z, Indentation);
            var direction = new Vector4(axis.x, axis.y, axis.z, LoopVisible ? 1 : 0);
            SetContact(skin);
            SetContact(wax);
            SetContact(metal);
            void SetContact(Material material)
            {
                material.SetVector("_Contact", contact);
                material.SetVector("_Axis", direction);
            }
        }
    }
}
