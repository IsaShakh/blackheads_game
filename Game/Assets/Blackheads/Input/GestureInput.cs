using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.UI;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace Blackheads.Gestures
{
    public sealed class GestureInput : MonoBehaviour
    {
        [SerializeField] private Button cameraButton;
        [SerializeField] private Button toolButton;
        [SerializeField] private RectTransform safeAreaPanel;

        private readonly List<RaycastResult> uiHits = new();
        private GestureRouter router;
        private Rect safeArea;
        private Vector2Int resolution;

        public GestureRouter Router => router ??= new GestureRouter(
            Screen.dpi > 0 ? Screen.dpi * 0.08f : 16f);

        private void OnEnable()
        {
            FitControls();
            cameraButton.onClick.AddListener(SelectCamera);
            toolButton.onClick.AddListener(SelectTool);
            SelectMode(Router.Mode);
            EnhancedTouchSupport.Enable();
            // The callbacks also deliver short taps that begin and end in one frame.
            Touch.onFingerDown += ReadTouch;
            Touch.onFingerMove += ReadTouch;
            Touch.onFingerUp += ReadTouch;
        }

        private void OnDisable()
        {
            Touch.onFingerDown -= ReadTouch;
            Touch.onFingerMove -= ReadTouch;
            Touch.onFingerUp -= ReadTouch;
            EnhancedTouchSupport.Disable();
            cameraButton.onClick.RemoveListener(SelectCamera);
            toolButton.onClick.RemoveListener(SelectTool);
            Router.Reset();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) router?.Reset();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) router?.Reset();
        }

        private void ReadTouch(Finger finger)
        {
            var touch = finger.lastTouch;
            if (touch.valid) Forward(touch.touchId, touch.phase, touch.screenPosition, touch.time);
        }

        private void Forward(int id, Phase phase, Vector2 point, double time)
        {
            bool overUi = phase == Phase.Began && HitsInterface(point);
            Router.Handle(id, phase, point, time, overUi);
        }

        private bool HitsInterface(Vector2 point)
        {
            var system = EventSystem.current;
            if (!system) return false;
            // Raycast the new position. The UI module may still have the previous frame's data.
            system.RaycastAll(new PointerEventData(system) { position = point }, uiHits);
            foreach (var hit in uiHits)
                if (hit.module is GraphicRaycaster) return true;
            return false;
        }

        private void Update()
        {
            FitControls();
#if UNITY_EDITOR || UNITY_STANDALONE
            var mouse = Mouse.current;
            if (mouse == null) return;
            var point = mouse.position.ReadValue();
            double now = Time.unscaledTimeAsDouble;
            if (mouse.leftButton.wasPressedThisFrame) Forward(-1, Phase.Began, point, now);
            if (mouse.leftButton.isPressed && mouse.delta.ReadValue() != Vector2.zero)
                Forward(-1, Phase.Moved, point, now);
            if (mouse.leftButton.wasReleasedThisFrame) Forward(-1, Phase.Ended, point, now);
#endif
        }

        private void FitControls()
        {
            var size = new Vector2Int(Screen.width, Screen.height);
            var area = Screen.safeArea;
            if (size == resolution && area == safeArea) return;
            if (size.x <= 0 || size.y <= 0) return;
            resolution = size;
            safeArea = area;
            safeAreaPanel.anchorMin = area.min / (Vector2)size;
            safeAreaPanel.anchorMax = area.max / (Vector2)size;
        }

        private void SelectCamera() => SelectMode(GestureMode.Camera);
        private void SelectTool() => SelectMode(GestureMode.Tool);

        private void SelectMode(GestureMode mode)
        {
            Router.SetMode(mode);
            var active = new Color32(27, 128, 125, 255);
            var idle = new Color32(44, 58, 76, 255);
            cameraButton.image.color = mode == GestureMode.Camera ? active : idle;
            toolButton.image.color = mode == GestureMode.Tool ? active : idle;
        }
    }
}
