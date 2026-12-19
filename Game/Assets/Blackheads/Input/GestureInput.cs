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
        private readonly Dictionary<int, Button> buttonPresses = new();
        private GestureRouter router;
        private Rect safeArea;
        private Vector2Int resolution;

        internal RectTransform SafeAreaPanel => safeAreaPanel;

        public GestureRouter Router => router ??= new GestureRouter(
            Screen.dpi > 0 ? Screen.dpi * 0.08f : 16f);

        private void OnEnable()
        {
            FitControls();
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
            ResetInput();
        }

        private void ResetInput()
        {
            buttonPresses.Clear();
            router?.Reset();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) ResetInput();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) ResetInput();
        }

        private void ReadTouch(Finger finger)
        {
#if UNITY_EDITOR
            if (UnityEngine.InputSystem.LowLevel.InputState.currentUpdateType ==
                UnityEngine.InputSystem.LowLevel.InputUpdateType.Editor) return;
#endif
            var touch = finger.lastTouch;
            if (touch.valid) Forward(touch.touchId, touch.phase, touch.screenPosition, touch.time);
        }

        private void Forward(int id, Phase phase, Vector2 point, double time)
        {
            // Resolve releases in input order. uGUI may also send onClick for a canceled touch.
            if (phase == Phase.Began)
            {
                var target = InterfaceAt(point);
                var button = target ? target.GetComponentInParent<Button>() : null;
                bool diagnostics = button && button.GetComponentInParent<LoopDiagnostics>();
                if (button && button.IsInteractable() && (diagnostics || button == cameraButton || button == toolButton))
                    buttonPresses[id] = button;
                // The router ignores moves and releases for fingers it never registered.
                if (!diagnostics) Router.Handle(id, phase, point, time, overUi: target != null);
                return;
            }

            Router.Handle(id, phase, point, time);
            if (phase != Phase.Ended && phase != Phase.Canceled) return;
            if (!buttonPresses.Remove(id, out var pressed) || phase == Phase.Canceled) return;
            var released = InterfaceAt(point);
            if (!pressed || !pressed.IsInteractable() || !released || released.GetComponentInParent<Button>() != pressed)
                return;
            if (pressed == cameraButton) SelectMode(GestureMode.Camera);
            else if (pressed == toolButton) SelectMode(GestureMode.Tool);
            else pressed.GetComponentInParent<LoopDiagnostics>().Toggle();
        }

        private GameObject InterfaceAt(Vector2 point)
        {
            var system = EventSystem.current;
            if (!system) return null;
            // Raycast the new position. The UI module may still have the previous frame's data.
            system.RaycastAll(new PointerEventData(system) { position = point }, uiHits);
            foreach (var hit in uiHits)
                if (hit.module is GraphicRaycaster) return hit.gameObject;
            return null;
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
