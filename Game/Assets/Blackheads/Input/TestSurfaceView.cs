using Blackheads.Session;
using UnityEngine;
using UnityEngine.InputSystem;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Gestures
{
    // Only the calibration scene owns this camera. The shared scene provides its own view.
    [RequireComponent(typeof(GestureInput))]
    public sealed class TestSurfaceView : MonoBehaviour
    {
        [SerializeField] private Camera view;
        [SerializeField] private Collider surface;
        [SerializeField] private Transform marker;

        private GestureRouter router;
        private Vector3 pivot;
        private float distance;
        private float yaw, pitch;
        private float zoomRatio = 1f;

        private const float TissueRadius = 0.004f;
        private TestLoop loop;
        private Transform tissueOutline;
        private TissueRustle rustle;
        private float tissueTravel;
        private Vector3? previousContact;
        private Vector2 previousScreen;
        private InputSettings changedSettings;
        public LoopSession Session => loop.Session;
        public LoopResult LastStep => Session.LastStep;
        public float Alignment => loop.Alignment;

        private void Awake()
        {
            pivot = surface.bounds.center;
            loop = new TestLoop(surface.transform, marker);
            tissueOutline = CreateTissueOutline();
            gameObject.AddComponent<LoopFeedback>().Bind(Session);
            var audio = new GameObject("Tissue Rustle");
            audio.transform.SetParent(transform, false);
            rustle = audio.AddComponent<TissueRustle>();
            distance = Vector3.Distance(view.transform.position, pivot);
            var input = GetComponent<GestureInput>();
            router = input.Router;
            input.AddToolChoice(ToolKind.Loop, "Петля");
            input.AddToolChoice(ToolKind.Tissue, "Салфетка");
            LoopDiagnostics.Attach(input, Session);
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
            // Touchscreen can merge consecutive moves before EnhancedTouch sees a turn or a miss.
            var settings = InputSystem.settings;
            if (!settings.disableRedundantEventsMerging)
            {
                changedSettings = settings;
                settings.disableRedundantEventsMerging = true;
            }
            router.Rotate += Orbit;
            router.Zoom += Zoom;
            router.Focus += Focus;
            router.ToolContact += Mark;
        }

        private void OnDisable()
        {
            if (changedSettings) changedSettings.disableRedundantEventsMerging = false;
            changedSettings = null;
            StopTissue();
            loop.Release();
            router.Rotate -= Orbit;
            router.Zoom -= Zoom;
            router.Focus -= Focus;
            router.ToolContact -= Mark;
            zoomRatio = 1f;
            HideMarker();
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
                int parts = Mathf.CeilToInt(Vector3.Distance(previousContact.Value, position) / TissueRadius);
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
            loop.Sweep(previousContact ?? point, point, TissueRadius);
            previousContact = point;
        }

        // Test cue only. Keep the target visible inside the outline, even on a direct hit.
        private Transform CreateTissueOutline()
        {
            var outline = new GameObject("Tissue Outline").AddComponent<LineRenderer>();
            outline.transform.SetParent(marker, false);
            outline.sharedMaterial = marker.GetComponent<Renderer>().sharedMaterial;
            outline.useWorldSpace = false;
            outline.generateLightingData = true;
            outline.loop = true;
            outline.widthMultiplier = 0.0007f;
            outline.numCornerVertices = 3;
            float mm = 0.001f / marker.lossyScale.x;
            outline.positionCount = 5;
            outline.SetPositions(new[] {
                new Vector3(-5, -4, 0) * mm, new Vector3(5, -4, 0) * mm,
                new Vector3(5, 2, 0) * mm, new Vector3(3, 4, 0) * mm, new Vector3(-5, 4, 0) * mm
            });
            return outline.transform;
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
