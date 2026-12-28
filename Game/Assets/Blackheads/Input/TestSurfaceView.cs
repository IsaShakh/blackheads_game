using Blackheads.Session;
using UnityEngine;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    // Only the calibration scene owns this camera. The shared scene provides its own view.
    [RequireComponent(typeof(GestureInput))]
    public sealed class TestSurfaceView : MonoBehaviour, IToolHandler
    {
        [SerializeField] private Camera view;
        [SerializeField] private Collider surface;
        [SerializeField] private Transform marker;
        [SerializeField] private Transform[] probeAnchors;
        [SerializeField, Range(2f, 4.5f), Tooltip("Радиус подбора на сфере в мм. Действует со следующего касания.")]
        private float tissueRadiusMm = 4f;

        private GestureRouter router;
        private Vector3 pivot;
        private float distance;
        private float yaw, pitch;
        private float zoomRatio = 1f;

        private float contactRadius;
        private TestLoop loop;
        private LoopDiagnostics diagnostics;
        private Transform tissueOutline;
        private Mesh tissueRing;
        private readonly Vector3[] ringVertices = new Vector3[64 * 2];
        private TissueRustle rustle;
        private float tissueTravel;
        private Vector3? previousContact;
        private Vector2 previousScreen;
        private ToolDriver driver;
        public LoopSession Session => loop.Session;
        public LoopResult LastStep => Session.LastStep;
        public float Alignment => loop.Alignment;

        [ContextMenu("Перезапустить сеанс")]
        public void RestartSession()
        {
            if (!Application.isPlaying || loop == null) return;
            GetComponent<GestureInput>().ResetInput();
            StopTissue();
            HideMarker();
            driver.Unbind();
            loop.Restart();
            ConnectProbe();
            GetComponent<LoopFeedback>().Bind(Session);
            diagnostics.Bind(Session);
        }

        private void Awake()
        {
            pivot = surface.bounds.center;
            loop = new TestLoop(surface, marker);
            CreateTissueOutline();
            gameObject.AddComponent<LoopFeedback>().Bind(Session);
            var audio = new GameObject("Tissue Rustle");
            audio.transform.SetParent(transform, false);
            rustle = audio.AddComponent<TissueRustle>();
            distance = Vector3.Distance(view.transform.position, pivot);
            var input = GetComponent<GestureInput>();
            router = input.Router;
            driver = GetComponent<ToolDriver>();
            diagnostics = LoopDiagnostics.Attach(input, Session);
        }

        private void Start()
        {
            // InputTest uses the full viewport at URP render scale 1.
            Debug.Log($"[InputTest] {Application.version} | {SystemInfo.deviceModel} | " +
                      $"{SystemInfo.operatingSystem} | {SystemInfo.systemMemorySize} MB RAM | " +
                      $"{SystemInfo.graphicsDeviceName} | {view.scaledPixelWidth}x{view.scaledPixelHeight}");
        }

        private void OnEnable()
        {
            ConnectProbe();
            router.Rotate += Orbit;
            router.Zoom += Zoom;
            router.Focus += Focus;
            router.ToolContact += Mark;
        }

        private void OnDisable()
        {
            if (driver) driver.Unbind();
            StopTissue();
            loop.Release();
            router.Rotate -= Orbit;
            router.Zoom -= Zoom;
            router.Focus -= Focus;
            router.ToolContact -= Mark;
            zoomRatio = 1f;
            HideMarker();
        }

        private void ConnectProbe()
        {
            driver.BindProbe(GetComponent<GestureInput>(), Session, surface.transform, view, this);
            driver.Posed += ShowProbe;
        }

        // Calibration only. Use the same authored supports as TestLoop and never change the score.
        public void Process(in ToolSpan span, ToolFrame output)
        {
            if (span.Cancel || !view || !surface || !marker) return;
            var points = new Vector3[span.WorkingPx.Length];
            Vector3 normal = default;
            bool valid = true;
            for (int i = 0; i < points.Length; i++)
            {
                if (!Hit(span.WorkingPx[i], out var hit)) { valid = false; break; }
                points[i] = hit.point - surface.transform.position;
                normal += hit.normal;
            }
            Vector3 center = (points[0] + points[^1]) * .5f;
            normal.Normalize();
            var tangent = Vector3.Cross(view.transform.up, normal).normalized;
            PartKey? key = null;
            if (valid)
            {
                for (int i = 0; i < probeAnchors.Length; i++)
                    if (Vector3.Distance(probeAnchors[i].position, center + surface.transform.position) <= .006f)
                        key = new PartKey(Session.Current.Run, i + 1, 0);
            }
            else output.Reason = "outside";
            output.Poses = new[] { new ToolPose(Session.Current.Run, span.To, span.Tool, key, center,
                normal, tangent, points, null, 0, 0, valid) };
        }

        private void ShowProbe(ToolPose pose)
        {
            if (!marker || !surface || !pose.Valid) { HideMarker(); return; }
            marker.position = surface.transform.position + pose.Center;
            tissueOutline.gameObject.SetActive(false);
            marker.gameObject.SetActive(true);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) StopTissue();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) StopTissue();
        }

        private void StopTissue()
        {
            // The next frame may be suspended, so there is no time for a release envelope.
            previousContact = null;
            tissueTravel = 0;
            if (rustle) rustle.Stop();
        }

        private void Orbit(Vector2 pixels)
        {
            float degreesPerPixel = 120f / Mathf.Max(1, view.pixelWidth);
            yaw = Mathf.Clamp(yaw - pixels.x * degreesPerPixel, -60f, 60f);
            pitch = Mathf.Clamp(pitch + pixels.y * degreesPerPixel, -45f, 45f);
            var rotation = Quaternion.Euler(pitch, yaw, 0);
            view.transform.SetPositionAndRotation(pivot - rotation * Vector3.forward * distance, rotation);
        }

        private void Zoom(float ratio) => zoomRatio *= ratio;

        private void Update()
        {
            driver.AdvanceTo(driver.Now);
            loop.Tick(Time.deltaTime);
            rustle.Tick(tissueTravel, Time.deltaTime, Session.SoundEnabled);
            tissueTravel = 0;
            // Both fingers may move in the same frame. Clamp only their combined scale.
            if (zoomRatio == 1f) return;
            view.fieldOfView = Mathf.Clamp(view.fieldOfView / zoomRatio, 12f, 45f);
            zoomRatio = 1f;
        }

        private bool Hit(Vector2 point, out RaycastHit hit) =>
            surface.Raycast(view.ScreenPointToRay(point), out hit, view.farClipPlane);

        private void Focus(Vector2 point)
        {
            if (!Hit(point, out var hit)) return;
            pivot = hit.point;
            var forward = view.transform.forward;
            distance = Vector3.Dot(pivot - view.transform.position, forward);
            view.transform.position = pivot - forward * distance;
        }

        private void Mark(int id, Phase phase, Vector2 point)
        {
            bool tissue = router.SelectedTool == ToolKind.Tissue;
            if (tissue && phase == Phase.Began) SetContactRadius();
            bool active = phase == Phase.Began || phase == Phase.Moved;
            // A fast swipe may report its final movement only on finger-up. Never sweep a cancellation.
            bool finish = tissue && phase == Phase.Ended && previousContact.HasValue && point != previousScreen;
            if ((active || finish) && Hit(point, out var hit))
            {
                if (tissue) SweepTo(point, hit.point);
                if (active)
                {
                    ShowMarker(hit, tissue);
                    if (router.SelectedTool == ToolKind.Loop) loop.Touch(hit.point);
                    return;
                }
            }
            else if (tissue && (phase != Phase.Ended || finish))
            {
                // A miss or cancellation can follow a move before Update consumes the path.
                tissueTravel = 0;
            }

            previousContact = null;
            HideMarker();
            if (router.SelectedTool == ToolKind.Loop) loop.Release();
        }

        private void SweepTo(Vector2 screen, Vector3 position)
        {
            // A long chord cuts through the sphere. Follow the screen stroke on its surface.
            if (previousContact.HasValue)
            {
                int parts = Mathf.CeilToInt(Vector3.Distance(previousContact.Value, position) / contactRadius);
                for (int i = 1; i < parts; i++)
                {
                    var sample = Vector2.Lerp(previousScreen, screen, (float)i / parts);
                    if (Hit(sample, out var hit)) SweepSample(hit.point);
                    else
                    {
                        previousContact = null;
                        tissueTravel = 0;
                    }
                }
            }
            SweepSample(position);
            previousScreen = screen;
        }

        private void SweepSample(Vector3 point)
        {
            if (previousContact.HasValue) tissueTravel += Vector3.Distance(previousContact.Value, point);
            loop.Sweep(previousContact ?? point, point, contactRadius);
            previousContact = point;
        }

        // Test cue only. Keep the target visible inside the outline, even on a direct hit.
        private void CreateTissueOutline()
        {
            var outline = new GameObject("Tissue Outline");
            tissueOutline = outline.transform;
            tissueOutline.SetParent(marker, false);
            tissueOutline.localScale = Vector3.one / marker.lossyScale.x;
            outline.AddComponent<MeshRenderer>().sharedMaterial = marker.GetComponent<Renderer>().sharedMaterial;
            tissueRing = new Mesh { name = "Tissue pickup radius" };
            outline.AddComponent<MeshFilter>().sharedMesh = tissueRing;

            // Wind both triangles of every segment toward the outside of the sphere (local -Z).
            var indices = new int[ringVertices.Length * 3];
            for (int i = 0; i < ringVertices.Length; i += 2)
            {
                int next = (i + 2) % ringVertices.Length;
                int k = i * 3;
                indices[k] = i;
                indices[k + 1] = next;
                indices[k + 2] = i + 1;
                indices[k + 3] = i + 1;
                indices[k + 4] = next;
                indices[k + 5] = next + 1;
            }
            tissueRing.vertices = ringVertices;
            tissueRing.triangles = indices;
            SetContactRadius();
        }

        private void OnDestroy()
        {
            if (tissueRing) Destroy(tissueRing);
        }

        // Freeze the inspector value for the entire stroke, including the final finger-up sample.
        private void SetContactRadius()
        {
            float radius = Mathf.Clamp(tissueRadiusMm, 2f, 4.5f) / 1000f;
            if (contactRadius == radius) return;
            contactRadius = radius;

            // The sweep measures a chord in 3D. Intersect the pickup sphere with the test sphere.
            float diameter = surface.bounds.size.x;
            const float lift = .000025f, halfWidth = .0002f;
            for (int i = 0; i < ringVertices.Length; i += 2)
            {
                float angle = 2 * Mathf.PI * i / ringVertices.Length;
                var radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                ringVertices[i] = Edge(radial, radius - halfWidth);
                ringVertices[i + 1] = Edge(radial, radius + halfWidth);
            }
            tissueRing.vertices = ringVertices;
            tissueRing.RecalculateNormals();
            tissueRing.RecalculateBounds();

            Vector3 Edge(Vector3 radial, float chord)
            {
                float depth = chord * chord / diameter;
                return radial * Mathf.Sqrt(chord * chord - depth * depth) + Vector3.forward * (depth - lift);
            }
        }

        private void ShowMarker(RaycastHit hit, bool tissue)
        {
            marker.position = hit.point;
            tissueOutline.gameObject.SetActive(tissue);
            if (tissue) tissueOutline.rotation = Quaternion.FromToRotation(Vector3.back, hit.normal);
            marker.gameObject.SetActive(true);
        }

        private void HideMarker()
        {
            // Scene unload can destroy the marker before the input prefab is disabled.
            if (marker) marker.gameObject.SetActive(false);
        }
    }
}
