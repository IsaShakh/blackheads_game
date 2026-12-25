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
        private readonly Dictionary<Button, ToolKind> toolChoices = new();
        private GestureRouter router;
        private Rect safeArea;
        private Vector2Int resolution;

        internal RectTransform SafeAreaPanel => safeAreaPanel;

        public GestureRouter Router => router ??= new GestureRouter(
            Screen.dpi > 0 ? Screen.dpi * 0.08f : 16f);

        private void OnEnable()
        {
            FitControls();
            Router.SelectionChanged += RefreshButtons;
            RefreshButtons();
            EnhancedTouchSupport.Enable();
            // The callbacks also deliver short taps that begin and end in one frame.
            Touch.onFingerDown += ReadTouch;
            Touch.onFingerMove += ReadTouch;
            Touch.onFingerUp += ReadTouch;
        }

        private void OnDisable()
        {
            Router.SelectionChanged -= RefreshButtons;
            Touch.onFingerDown -= ReadTouch;
            Touch.onFingerMove -= ReadTouch;
            Touch.onFingerUp -= ReadTouch;
            EnhancedTouchSupport.Disable();
            ResetInput();
        }

        internal void ResetInput()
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
                if (button && button.IsInteractable() &&
                    (diagnostics || button == cameraButton || button == toolButton || toolChoices.ContainsKey(button)))
                    buttonPresses[id] = button;
                if (diagnostics) Router.BeginPassiveTouch(id);
                else Router.Handle(id, phase, point, time, overUi: target != null);
                return;
            }

            Router.Handle(id, phase, point, time);
            if (phase != Phase.Ended && phase != Phase.Canceled) return;
            if (!buttonPresses.Remove(id, out var pressed) || phase == Phase.Canceled) return;
            var released = InterfaceAt(point);
            if (!pressed || !pressed.IsInteractable() || !released || released.GetComponentInParent<Button>() != pressed)
                return;
            if (pressed == cameraButton) Router.SetMode(GestureMode.Camera);
            else if (pressed == toolButton) Router.SetMode(GestureMode.Tool);
            else if (toolChoices.TryGetValue(pressed, out var tool)) Router.SelectTool(tool);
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

        // Only scenes that support multiple tools opt in. Keep the prefab's two mode buttons.
        internal void AddToolChoice(ToolKind tool, string label)
        {
            var button = Instantiate(toolButton, safeAreaPanel, false);
            button.name = $"{tool} Tool";
            button.GetComponentInChildren<Text>().text = label;
            var rect = (RectTransform)button.transform;
            int index = toolChoices.Count;
            var column = (RectTransform)(index % 2 == 0 ? cameraButton : toolButton).transform;
            rect.anchoredPosition = column.anchoredPosition + Vector2.up * ((index / 2 + 1) * (rect.sizeDelta.y + 8));
            toolChoices.Add(button, tool);
            RefreshButtons();
        }

        internal void RemoveToolChoice(ToolKind tool)
        {
            foreach (var entry in toolChoices)
            {
                if (entry.Value != tool) continue;
                toolChoices.Remove(entry.Key);
                if (entry.Key) Destroy(entry.Key.gameObject);
                break;
            }
        }

        internal void RemoveToolChoices()
        {
            foreach (var button in toolChoices.Keys)
                if (button) Destroy(button.gameObject);
            toolChoices.Clear();
        }

        private void RefreshButtons()
        {
            var active = new Color32(27, 128, 125, 255);
            var idle = new Color32(44, 58, 76, 255);
            cameraButton.image.color = Router.Mode == GestureMode.Camera ? active : idle;
            toolButton.image.color = Router.Mode == GestureMode.Tool ? active : idle;
            foreach (var choice in toolChoices)
                choice.Key.image.color = choice.Value == Router.SelectedTool ? active : idle;
        }
    }
}
