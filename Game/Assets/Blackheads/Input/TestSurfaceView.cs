using Blackheads.Session;
using UnityEngine;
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

        private TestLoop loop;
        public LoopSession Session => loop.Session;
        public LoopResult LastStep => Session.LastStep;
        public float Alignment => loop.Alignment;

        private void Awake()
        {
            pivot = surface.bounds.center;
            loop = new TestLoop(surface.transform, marker);
            gameObject.AddComponent<LoopFeedback>().Bind(Session);
            distance = Vector3.Distance(view.transform.position, pivot);
            var input = GetComponent<GestureInput>();
            router = input.Router;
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
            router.Rotate += Orbit;
            router.Zoom += Zoom;
            router.Focus += Focus;
            router.ToolContact += Mark;
        }

        private void OnDisable()
        {
            loop.Release();
            router.Rotate -= Orbit;
            router.Zoom -= Zoom;
            router.Focus -= Focus;
            router.ToolContact -= Mark;
            zoomRatio = 1f;
            HideMarker();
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
            MoveMarker(phase, point);
            if (marker && marker.gameObject.activeSelf)
                loop.Touch(marker.position);
            else
                loop.Release();
        }

        private void MoveMarker(Phase phase, Vector2 point)
        {
            if ((phase == Phase.Began || phase == Phase.Moved) && Hit(point, out var hit))
            {
                marker.position = hit.point;
                marker.gameObject.SetActive(true);
            }
            else HideMarker();
        }

        private void HideMarker()
        {
            // Scene unload can destroy the marker before the input prefab is disabled.
            if (marker) marker.gameObject.SetActive(false);
        }
    }
}
