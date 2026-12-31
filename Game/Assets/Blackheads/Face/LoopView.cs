using Blackheads.Gestures;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.InputSystem;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Face
{
    // One instance for the shared scene. The collider remains at rest. Only the
    // display copies receive deformation. LoopSession owns every extraction.
    [DefaultExecutionOrder(50)]
    public sealed partial class LoopView : MonoBehaviour
    {
        [SerializeField] GestureInput input;
        [SerializeField] MeshCollider surface;
        [SerializeField] Camera view;
        [SerializeField] TextAsset anchors, bindings, studio;
        [SerializeField] LoopFeedback feedback;
        [SerializeField] Material skin, wax, metal;

        public enum LayoutMode { GameOnLaunch, Dense, Controls, Face }
        [Tooltip("Launch with variant 02. Controls and Dense retain the A2.3 surface.")]
        [SerializeField] LayoutMode mode;
        [SerializeField] TextAsset denseBindings;
        [SerializeField] Material denseMaterial;
        [SerializeField] bool combined;

        const float PickRadius = .00125f;
        const float InitialStroke = .4f; // Fraction of indentation before extraction.
        const float CompressionSeconds = .43f;
        PoreMotion[] pores;
        readonly System.Collections.Generic.Dictionary<int,int> slots = new();
        internal NoseLayout Layout { get; private set; }
        internal DenseWax Dense { get; private set; }
        internal SpatulaView Blade { get; private set; }
        internal int Count => pores.Length;
        internal PoreMotion At(int slot) => pores[slot];
        internal int Slot(int id) => slots[id];
        Landing landing;
        bool launch, restarting, tools, connected;

#if UNITY_EDITOR
        // Explicit opt-in for programmatic Editor loads (e.g. a truncated
        // table for checking the last extraction). Consumed exactly once.
        public static string EditorLayoutForNextLoad { get; set; }
        public static bool EditorFaceForNextLoad { get; set; }
        // Combine with EditorFaceForNextLoad to run the diagnostic blade registration.
        internal static bool EditorLaunchForNextLoad { get; set; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void MarkLaunchScene()
        {
            foreach (var view in FindObjectsByType<LoopView>(FindObjectsInactive.Include,FindObjectsSortMode.None))
                view.launch = true;
        }
#endif
        readonly Vector4[] shapes = new Vector4[3], normals = new Vector4[3];
        readonly Mesh[] plugs = new Mesh[3];
        readonly Vector4[] feet = new Vector4[3], caps = new Vector4[3];
        float retreat;
        Vector3 exitAxis, exitSide, exitStart;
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
        public PoreMotion Pore(int id) => pores[Slot(id)];
        public bool LoopVisible => touching && wire && wire.enabled;
        internal int SelectedId => selected;
        internal LoopRim Rim => rim;
        public float Width => width;
        public const float CloseWidth = .0076f;

        void Awake()
        {
#if UNITY_EDITOR
            launch |= EditorLaunchForNextLoad;
            EditorLaunchForNextLoad = false;
#endif
            bool dense = mode == LayoutMode.Dense ||
                (mode == LayoutMode.GameOnLaunch && (!Application.isEditor || launch));
#if UNITY_STANDALONE_WIN && DEVELOPMENT_BUILD
            var args = System.Environment.GetCommandLineArgs();
            if (System.Array.IndexOf(args,"-tissueBench") >= 0 ||
                System.Array.IndexOf(args,"-controls") >= 0) dense = false;
            if (System.Array.IndexOf(args,"-combined") >= 0) combined = true;
#endif
            string table = null;
#if UNITY_EDITOR
            table = EditorLayoutForNextLoad;
            EditorLayoutForNextLoad = null;
#endif
            bool fullFace = mode == LayoutMode.Face || (mode == LayoutMode.GameOnLaunch && dense);
            bool diagnostic = mode == LayoutMode.Face;
#if UNITY_EDITOR
            diagnostic |= EditorFaceForNextLoad;
            fullFace = (fullFace || EditorFaceForNextLoad) && table == null;
            EditorFaceForNextLoad = false;
#endif
            bool reference = false;
#if UNITY_STANDALONE_WIN && DEVELOPMENT_BUILD && !UNITY_EDITOR
            if (System.Array.IndexOf(args,"-denseBench") >= 0 ||
                System.Array.IndexOf(args,"-legacy") >= 0) fullFace = false;
            reference = System.Array.IndexOf(args,"-reference") >= 0;
            diagnostic |= reference || System.Array.IndexOf(args,"-faceBench") >= 0 ||
                System.Array.IndexOf(args,"-bladeProbe") >= 0;
#endif
            tools = fullFace && !diagnostic;
            if (tools) GetComponent<TissueView>().enabled = false; // ToolDriver owns the V2 handlers.
            Initialize(dense || table != null,table,useFace:fullFace,reference:reference);
            BindSession();
        }

        void BindSession()
        {
            feedback.Bind(Session);
            if (Session != null) LoopDiagnostics.Attach(input,Session);
        }

        // Also used on a disposable instance for offline camera captures.
        internal void Initialize(bool dense = false, string table = null, bool? merge = null,
            bool useFace = false, bool reference = false)
        {
            if (rim != null) return;
            face = FaceBinding.Load(transform, anchors.text, bindings.text);
            if (face.MeshHash != PlugFlight.MeshHash)
                throw new System.IO.InvalidDataException("Recalculate plug landings for this surface.");
            if (variantSurface)
            {
                variantSurface.transform.parent.gameObject.SetActive(useFace);
                foreach (var renderer in surface.transform.parent.GetComponentsInChildren<MeshRenderer>())
                    if (renderer.transform != variantSurface.transform && renderer != fibres) renderer.enabled = !useFace;
            }
            if (useFace)
            {
                surface.enabled = false;
                surface = variantSurface;
                skin = variantSkin;
                studio = variantLight;
                dense = true;
                // The blade samples the same triangle gates as the current
                // input profile. The 22-point diagnostic map predates ToolsV2.
                gates = (tools ? toolsEligibility : eligibility).bytes;
                Physics.SyncTransforms();
                if (tools) TryOpenTools(toolsProfile);
                else
                {
                    Character = OpenCharacter();
                    Session = Character.Loop;
                    Layout = Character.Layout;
                    width = .023f;
                    Navigate(Control(2).Position, width, true);
                }
            }
            rim = new LoopRim(surface);
            skin = new Material(skin);
            wax = new Material(wax);
            metal = new Material(metal);
            if (useFace)
            {
                skin.SetFloat("_Reference",reference ? 1 : 0);
                metal.SetFloat("_Feather",1);
                hair = new Material(fibres.sharedMaterial);
                fibres.sharedMaterial = hair;
                if (tools) Appearance = new SkinAppearance(skin,hair);
            }
            if (dense)
            {
                // The imported facial patch ends above the bridge. At launch
                // keep its upper edge off tall portrait displays. Subsequent
                // zoom and focus use the same bounds as the control scene.
                if (!useFace)
                {
                    width = Mathf.Clamp(.08666667f*view.aspect,.039f,width);
                    Layout = NoseLayout.Load(surface.sharedMesh,face.MeshHash,table ?? denseBindings.text);
                    Layout.TryCreateSession(out var session);
                    Session = session;
                }
                pores = new PoreMotion[Layout?.Count ?? 0];
                for (int i = 1; i <= face.Count; i++)
                {
                    face.TryGetTarget(i,out var marker);
                    marker.Plug.GetComponent<MeshRenderer>().enabled = false;
                }
                if (!tools)
                {
                    face.TryGetTarget(2,out var tip);
                    var template = new WaxTemplate(tip);
                    for (int i = 0; i < Layout.Count; i++)
                        pores[i] = new PoreMotion(Layout[i],template);
                    Dense = new DenseWax(this,template,pores,denseMaterial,skin,merge ?? combined);
                    landing = new Landing(surface,pores);
                }
            }
            else InitializeControls();
            for (int i = 0; i < pores.Length; i++) slots.Add(pores[i].Target.Id,i);
            display = ContactSurface.Create(surface.sharedMesh, pores, studio.bytes,
                useFace ? variantHash : face.MeshHash, dense, useFace && !reference, useFace, tools);
            surface.GetComponent<MeshRenderer>().enabled = false;
            AddMesh(display, skin);
            // The shader owns motion. No CPU writes to this copy after construction.
            if (useFace && !reference && Application.isPlaying) display.UploadMeshData(true);
            wire = AddMesh(rim.Mesh, metal);
            wire.enabled = false;
            UpdateCamera();
            Draw();
        }

        void InitializeControls()
        {
            pores = new PoreMotion[face.Count];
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
            Session = new LoopSession(new LoopState(1), new LoopState(2), new LoopState(3));
        }

        // Register after TissueInput so the existing tool buttons keep their slots.
        internal void AttachBlade()
        {
            if (Character == null || Blade != null || !Application.isPlaying) return;
#if UNITY_EDITOR
            if (!launch && mode != LayoutMode.Face) return;
#endif
            Blade = new SpatulaView(this, SpatulaInput.Attach(input,Character,surface,view,eligibility),
                input.Router, rim, metal, hair);
        }

        internal GameObject CreateStagedObject(string label)
        {
            var obj = new GameObject(label);
            obj.SetActive(false);
            if (obj.scene != gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(obj,gameObject.scene);
            return obj;
        }

        internal MeshRenderer AddMesh(Mesh mesh, Material material, bool detached = false)
        {
            var obj = detached ? CreateStagedObject(mesh.name) : new GameObject(mesh.name);
            if (!detached) obj.transform.SetParent(transform, false);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        void OnEnable() => Connect();
        internal void Connect(VacuumView preparedNozzle = null)
        {
            if (connected || (tools && Character == null)) return;
            connected = true;
            input.Router.Rotate += Orbit;
            input.Router.Zoom += Zoom;
            input.Router.Focus += Focus;
            if (tools) { ConnectTools(preparedNozzle); return; }
            input.Router.ToolContact += Contact;
            if (Session != null) Session.Stepped += Apply;
        }

        void OnDisable()
        {
            if (rim == null) return;
            if (tools) { Disconnect(); return; }
            Blade?.Hide();
            Release();
            retreat = 0;
            wire.enabled = false;
            Pressure = 0;
            zoom = 1;
            Draw();
            Disconnect();
        }

        internal void Disconnect()
        {
            if (!connected) return;
            connected = false;
            input.Router.Rotate -= Orbit;
            input.Router.Zoom -= Zoom;
            input.Router.Focus -= Focus;
            if (tools) { DisconnectTools(); return; }
            input.Router.ToolContact -= Contact;
            if (Session != null) Session.Stepped -= Apply;
        }

        void OnDestroy()
        {
            if (tools) { DiscardCandidates(); ReleaseParts(); RemoveProfileControls(); }
            DisposeCopies();
        }
        internal void DisposeCopies()
        {
            if (rim == null) return;
            Blade?.Dispose();
            Blade = null;
            Dense?.Dispose();
            foreach (var mesh in plugs) if (mesh) Free(mesh);
            Free(display);
            Free(rim.Mesh);
            Free(skin);
            Free(wax);
            Free(metal);
            if (hair) Free(hair);
            rim = null;

        }

        internal static void Free(Object item)
        {
            if (Application.isPlaying) Destroy(item);
            else DestroyImmediate(item);
        }

        void Orbit(Vector2 delta)
        {
            if (tools) { orbit.Rotate(delta); return; }
            if (Character != null)
            {
                float move = width / Mathf.Max(1,view.pixelWidth);
                Navigate(destination - new Vector3(delta.x,delta.y,0)*move,width);
                return;
            }
            float scale = 120f / Mathf.Max(1, view.pixelWidth);
            yaw = Mathf.Clamp(yaw - delta.x * scale, -60, 60);
            pitch = Mathf.Clamp(pitch + delta.y * scale, -45, 45);
            UpdateCamera();
        }

        void Zoom(float ratio)
        {
            if (tools) orbit?.Zoom(ratio);
            else zoom *= ratio;
        }

        void Focus(Vector2 screen)
        {
            if (!surface.Raycast(view.ScreenPointToRay(screen), out var hit, view.farClipPlane)) return;
            if (tools) { orbit.Focus(hit); return; }
            if (Character != null) { Navigate(transform.InverseTransformPoint(hit.point),width); return; }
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
        internal void InspectTissue(Vector3 centre, float blend, float inspectionWidth = .043f, bool fitPatch = false)
        {
            UpdateCamera();
            if (blend <= 0) return;
            float span = Mathf.Lerp(width, inspectionWidth, blend);
            float distance = Mathf.Min(.146f, span / .4f);
            if (Character != null)
            {
                // The inspected pad sits up to 35 mm in front of the rest
                // mesh. Budget extra field for the more distant background.
                float inspection = Mathf.Min(.016f,Mathf.Min(.024f*view.aspect,inspectionWidth));
                span = Mathf.Lerp(width,inspection,blend);
                centre.y = Mathf.Min(centre.y,.018f-.72f*inspection/view.aspect);
                distance = .116f;
            }
            else if (fitPatch)
            {
                // In the inspection pose the sheet is 30 mm closer than the
                // skin. Reduce perspective on the background and keep the
                // lower boundary of the cropped model below the screen.
                distance = Mathf.Lerp(distance,.205f,blend);
                float rise = Mathf.Max(0,inspectionWidth/(2*view.aspect)-.021f);
                centre += transform.InverseTransformDirection(view.transform.up)*rise;
            }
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
            float distance = orbit?.Radius ?? (Character != null ? .116f : Mathf.Min(.146f, width / .4f));
            var rotation = transform.rotation * Quaternion.Euler(pitch, yaw, 0);
            view.transform.SetPositionAndRotation(transform.TransformPoint(pivot) - rotation * Vector3.forward * distance, rotation);
            // The chord between cheek anchors runs behind the tip. Use the first visible
            // surface for the projection so it keeps the requested number of pixels per mm.
            if (tools && surface.Raycast(new Ray(view.transform.position,view.transform.forward),
                    out var hit,view.farClipPlane))
                distance = hit.distance;
            view.fieldOfView = Camera.FocalLengthToFieldOfView(distance, width / lastAspect);
        }

        void Contact(int finger, Phase phase, Vector2 screen)
        {
            if (Session == null || restarting) return;
            if (phase == Phase.Canceled || phase == Phase.Ended)
            {
                var pore = selected > 0 ? Pore(selected) : null;
                bool lift = phase == Phase.Ended && touching;
                Release();
                if (lift && Character != null)
                {
                    // Start at the current wire transform. The release clock
                    // is independent of when the plug detached or landed.
                    retreat = .000001f;
                    exitStart = wire.transform.localPosition;
                    exitAxis = axis;
                    float side = point.x < 0 ? -1 : 1;
                    exitSide = transform.InverseTransformDirection(
                        (view.transform.right*side-view.transform.up*.55f)*(width+.007f));
                }
                else if (lift && pore != null && pore.Detached && !pore.Landed)
                {
                    retreat = pore.SinceDetach + .000001f;
                    exitAxis = axis;
                    exitSide = .008f*pore.Right-.013f*pore.Up;
                }
                if (phase == Phase.Canceled) Pressure = 0;
                return;
            }
            // Keep the tip clear of a real fingertip. A mouse aims at the cursor.
            if (finger >= 0)
                screen.y += Mathf.Min(view.pixelHeight * .11f, Screen.dpi > 0 ? Screen.dpi * .34f : view.pixelWidth * .16f);
            var ray = view.ScreenPointToRay(screen);
            if (!surface.Raycast(ray, out var hit, view.farClipPlane)) { Release(); return; }

            if (Character != null && !Allowed(hit.triangleIndex)) { Release(); return; }
            int id = Layout == null ? face.Pick(surface,ray,PickRadius)
                : Layout.TryPick(surface,ray,PickRadius,out var picked) ? picked.Id : 0;
            var next = transform.InverseTransformPoint(hit.point);
            var normal = rim.Normal(hit);
            alignment = 1;
            if (id > 0)
            {
                var target = Pore(id).Target;
                float distance = Vector3.Distance(next, target.Position) / PickRadius;
                alignment = 1 - Mathf.SmoothStep(0, 1, distance);
                next = Vector3.Lerp(next, target.Position, alignment);
                normal = Vector3.Slerp(normal, target.Normal, alignment);
            }
            bool adapt = Character != null;
#if UNITY_EDITOR
            adapt &= !OriginalSeat;
#endif
            bool seated = adapt ? rim.Seat(next,ref normal) : rim.Fit(next,normal);
            if (!seated) { Release(); return; }
            if (touching)
            {
                float travel = Vector3.Distance(point, next);
                path += travel;
                // When a ray crosses a silhouette, its first intersection can
                // jump to another layer. Rebuild pressure at the new support
                // instead of teleporting a fully pressed dent across the gap.
                if (Character != null && travel > .0005f && Mathf.Abs(point.z-next.z) > .9f*travel)
                    Pressure *= 1-Mathf.SmoothStep(0,1,(travel-.0005f)/.0007f);
                // Preserve intermediate target changes even between two frames.
                if (selected != id) Session.Step(id, Session.LastStep.Pressure, 0, false);
            }
            if (Character != null && !touching && (point-next).sqrMagnitude > .0005f*.0005f)
                Pressure = 0;
            selected = id;
            retreat = 0;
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
            if (result.PoreId > 0)
            {
                var pore = Pore(result.PoreId);
                pore.Apply(result);
                if (landing != null && result.DetachedThisStep) pore.Flight = landing.Solve(pore);
            }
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
            if (tools)
            {
                if (connected) TickTools(seconds);
                return;
            }
            if (Character != null) MoveCamera(seconds);
            else if (zoom != 1 || lastAspect != view.aspect)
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
            if (retreat > 0) retreat += seconds;
            // The skin takes a little longer to compress than the input force
            // takes to ramp up. Keep moving through the end of initial resistance.
            if (touching) Pressure = Mathf.Min(Session.LastStep.Pressure, Pressure + seconds / CompressionSeconds);
            else Pressure = Mathf.MoveTowards(Pressure, 0, seconds / .16f);
            foreach (var pore in pores)
                pore.Advance(seconds, touching && selected == pore.Target.Id ? Pressure * alignment : 0);
            Draw();
        }

        Vector4 densePoint, denseAxis;
        internal void Submit()
        {
            if (Dense == null) return;
            Dense.Refresh();
            Dense.Draw(densePoint,denseAxis);
        }

        [ContextMenu("Restart dense session")]
        public void RestartSession()
        {
            if (tools)
            {
                if (reopen == null) TryOpenTools(toolsProfile);
                else reopen();
                return;
            }
            if (Layout == null || restarting || Session == null) return;
            input.Router.Reset();
            Release();
            Blade?.Dispose();
            Blade = null;
            var tissue = GetComponent<TissueView>();
            tissue.DisposeCopies();
            var previous = input.GetComponentInChildren<TissueInput>(true);
            if (previous)
            {
                previous.gameObject.SetActive(false);
                Free(previous.gameObject);
            }
            Session.Stepped -= Apply;
            if (Character != null)
            {
                var zone = Character.ActiveZoneId;
                Character = OpenCharacter();
                Character.SelectZone(zone);
                Session = Character.Loop;
                Layout = Character.Layout;
            }
            else Session = Session.CreateRestarted();
            if (isActiveAndEnabled || !Application.isPlaying) Session.Stepped += Apply;
            foreach (var p in pores) p.Reset();
            Pressure = retreat = path = held = 0;
            point = axis = default;
            wire.enabled = false;
            wire.transform.localPosition = default;
            Draw();
            if (!Application.isPlaying) { tissue.Initialize(); return; }
            BindSession();
            // TissueInput owns the router callback until OnDestroy.
            long run = Session.Current.Run;
            restarting = true;
            StartCoroutine(Reattach());

            System.Collections.IEnumerator Reattach()
            {
                yield return null;
                if (Session.Current.Run != run) yield break;
                tissue.Initialize();
                restarting = false;
            }
        }

        void Draw()
        {
            float clearance = 0;
            for (int i = 0; i < pores.Length; i++)
            {
                var p = pores[i];
                if (Dense == null)
                {
                    shapes[i] = new Vector4(p.Opening, p.Recovery, p.WallDepthMm, p.RadiusMm);
                    normals[i].w = p.Phase;
                }
                if (!p.Detached) continue;
                // A held loop is unweighted near a released plug. Keep routing
                // the gesture, including a slide to the next control pore.
                float d = Vector3.Distance(point,p.Target.Position);
                float unload = Mathf.SmoothStep(0,1,p.SinceDetach/.135f);
                if (Dense != null && selected != p.Target.Id && selected != 0) continue;
                clearance = Mathf.Max(clearance,unload*(1-Mathf.SmoothStep(0,1,(d-.003f)/.002f)));
                if (Dense != null) continue;
                if (p.Carried) { feet[i] = caps[i] = default; continue; }
                float weight = Mathf.SmoothStep(0,1,(p.SinceDetach-.065f)/.11f);
                var drop = Vector3.ProjectOnPlane(new Vector3(.00016f,-.00019f,0),p.Target.Normal);
                var support = p.Flight.Support+drop;
                var toe = Vector3.Lerp(p.Flight.Root,p.Flight.Support,.16f)+drop;
                feet[i] = new Vector4(toe.x,toe.y,toe.z,weight);
                caps[i] = new Vector4(support.x,support.y,support.z,p.RadiusMm);
            }
            if (Dense == null)
            {
                skin.SetVectorArray("_Feet",feet);
                skin.SetVectorArray("_Caps",caps);
                skin.SetVectorArray("_Shapes", shapes);
                skin.SetVectorArray("_PoreNormals", normals);
                wax.SetVectorArray("_PoreNormals", normals);
            }
            var contact = new Vector4(point.x, point.y, point.z, Indentation*(1-clearance));
            var direction = new Vector4(axis.x, axis.y, axis.z, LoopVisible ? 1-clearance : 0);
            if (retreat > 0)
            {
                float rise = Mathf.SmoothStep(0,1,retreat*60/7);
                float slide = Mathf.SmoothStep(0,1,(retreat*60-4)/9);
                wire.transform.localPosition = Character == null
                    ? exitAxis*(.004f*rise+.002f*slide)+exitSide*slide
                    : exitStart+exitAxis*(.004f*rise)+exitSide*Mathf.SmoothStep(0,1,(retreat-.04f)/.26f);
                wire.enabled = retreat < (Character == null ? 13f/60 : .30f) && input.Router.Mode == GestureMode.Tool &&
                    input.Router.SelectedTool == ToolKind.Loop;
                if (!wire.enabled) retreat = 0;
            }
            else wire.transform.localPosition = touching ? axis*(.00165f*clearance) : default;
            densePoint = contact;
            denseAxis = direction;
            SetContact(skin);
            SetContact(wax);
            SetContact(metal);
            if (hair) SetContact(hair);
            void SetContact(Material material)
            {
                material.SetVector("_Contact", contact);
                material.SetVector("_Axis", direction);
            }
        }
    }
}
