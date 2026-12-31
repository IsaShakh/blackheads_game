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
        private RectTransform settingsButton;
        private readonly Vector3[] corners = new Vector3[4];
        private bool paused, unfocused;
        private double origin, suspension;
        internal double ActiveTime => ActiveAt(Time.realtimeSinceStartupAsDouble);
        private double ActiveAt(double realtime) => System.Math.Max(0, (paused || unfocused ? suspension : realtime) - origin);
        internal void StartClock(double at)
        {
            Router.StartClock(at);
            origin = (paused || unfocused ? suspension : Time.realtimeSinceStartupAsDouble) - at;
        }
        private Rect safeArea;
        private Vector2Int resolution;

        internal EpisodeLog Capture { get; set; }
        internal RectTransform SafeAreaPanel => safeAreaPanel;

        public GestureRouter Router => router ??= new GestureRouter(
            Screen.dpi > 0 ? Screen.dpi * 0.08f : 16f);

        // A replay owns its router and clock. Read the actual overlay, never
        // subscribe it to hardware events or create another palette.
        internal GestureInput ReplayOverlay { get; set; }

        private void OnEnable()
        {
            if (ReplayOverlay) return;
            if (router?.Driver == null) StartClock(0);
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
            if (ReplayOverlay) return;
            Router.SelectionChanged -= RefreshButtons;
            Touch.onFingerDown -= ReadTouch;
            Touch.onFingerMove -= ReadTouch;
            Touch.onFingerUp -= ReadTouch;
            EnhancedTouchSupport.Disable();
            ResetInput();
        }

        internal void ClearPresses() => buttonPresses.Clear();

        internal void ResetInput()
        {
            buttonPresses.Clear();
            router?.Reset();
            router?.Driver?.Drain();
        }

        private void OnApplicationFocus(bool focused)
        {
            Suspend(paused, !focused, focused ? "focus" : "blur");
        }

        private void OnApplicationPause(bool paused)
        {
            Suspend(paused, unfocused, paused ? "pause" : "resume");
        }

        private void Suspend(bool pause, bool blur, string reason)
        {
            bool before = paused || unfocused;
            double now = Time.realtimeSinceStartupAsDouble;
            paused = pause;
            unfocused = blur;
            if (!before && (pause || blur)) suspension = now;
            if (before && !pause && !blur) origin += now - suspension;
            Router.Driver?.Record(reason, ActiveTime);
            if (!before && (pause || blur)) ResetInput();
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
            if (paused || unfocused) return;
            var target = InterfaceAt(point);
            var button = target ? target.GetComponentInParent<Button>() : null;
            bool diagnostics = button && button.GetComponentInParent<LoopDiagnostics>();
            if (Router.Driver)
            {
                time = ActiveAt(time);
                Router.Driver.Record("touch", time, new TouchSample(id, phase, point, time,
                    target != null, diagnostics, Time.realtimeSinceStartupAsDouble));
            }
            if (Router.PredatesCapture(id, time)) return;
            // Resolve releases in input order. uGUI may also send onClick for a canceled touch.
            if (phase == Phase.Began)
            {
                if (button && button.IsInteractable() &&
                    (diagnostics || button is SessionSettingsView.Choice || button == cameraButton ||
                     button == toolButton || toolChoices.ContainsKey(button)))
                    buttonPresses[id] = button;
                if (diagnostics) Router.BeginPassiveTouch(id, time);
                else Router.Handle(id, phase, point, time, overUi: target != null);
                return;
            }

            Router.Handle(id, phase, point, time, target && !diagnostics);
            if (phase != Phase.Ended && phase != Phase.Canceled) return;
            if (!buttonPresses.Remove(id, out var pressed) || phase == Phase.Canceled) return;
            var released = target;
            if (!pressed || !pressed.IsInteractable() || !released || released.GetComponentInParent<Button>() != pressed)
                return;
            if (pressed == cameraButton) Router.SetMode(GestureMode.Camera, time);
            else if (pressed == toolButton) Router.SetMode(GestureMode.Tool, time);
            else if (pressed is SessionSettingsView.Choice) pressed.onClick.Invoke();
            else if (toolChoices.TryGetValue(pressed, out var tool)) Router.SelectTool(tool, time);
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

        internal bool BlockingUi(Vector2 point)
        {
            var hit = InterfaceAt(point);
            return hit && !hit.GetComponentInParent<LoopDiagnostics>();
        }

        // A held tool can still drain its last samples while the canvas is being
        // torn down. Block new contact until the overlay can be queried again.
        Canvas ToolCanvas => toolButton && toolButton.image ? toolButton.image.canvas : null;

        // A small control can lie entirely inside a projected patch. Check its
        // overlap with the patch bounds even if no sampled edge crosses the control.
        internal bool CoversButton(Vector2 min, Vector2 max)
        {
            if (ReplayOverlay) return ReplayOverlay.CoversButton(min,max);
            var canvas = ToolCanvas;
            if (!canvas || !canvas.isActiveAndEnabled) return true;
            var graphics = GraphicRegistry.GetGraphicsForCanvas(canvas);
            for (int i = 0; i < graphics.Count; i++)
            {
                var graphic = graphics[i];
                if (!graphic || !graphic.raycastTarget || !graphic.isActiveAndEnabled) continue;
                graphic.rectTransform.GetWorldCorners(corners);
                var lo = Vector2.Max(min,corners[0]);
                var hi = Vector2.Min(max,corners[2]);
                if (lo.x <= hi.x && lo.y <= hi.y && !graphic.GetComponentInParent<LoopDiagnostics>() &&
                    graphic.Raycast((lo+hi)*.5f,null)) return true;
            }
            return false;
        }

        // Clip the whole segment against the overlay, including a fast stroke across a narrow button.
        internal float FirstButton(Vector2 from, Vector2 to)
        {
            if (ReplayOverlay) return ReplayOverlay.FirstButton(from,to);
            float first = float.PositiveInfinity;
            var delta = to - from;
            var canvas = ToolCanvas;
            if (!canvas || !canvas.isActiveAndEnabled) return 0;
            var graphics = GraphicRegistry.GetGraphicsForCanvas(canvas);
            for (int i = 0; i < graphics.Count; i++)
            {
                var graphic = graphics[i];
                if (!graphic || !graphic.raycastTarget || !graphic.isActiveAndEnabled) continue;
                graphic.rectTransform.GetWorldCorners(corners);
                float enter = 0, exit = 1;
                if (!Slab(from.x, delta.x, corners[0].x, corners[2].x, ref enter, ref exit) ||
                    !Slab(from.y, delta.y, corners[0].y, corners[2].y, ref enter, ref exit) ||
                    enter >= first || !BlockingUi(from + delta * ((enter + exit) * .5f))) continue;
                first = enter;
            }
            return first;
        }

        static bool Slab(float p, float d, float min, float max, ref float enter, ref float exit)
        {
            if (d == 0) return p >= min && p <= max;
            float a = (min - p) / d, b = (max - p) / d;
            enter = Mathf.Max(enter, Mathf.Min(a, b));
            exit = Mathf.Min(exit, Mathf.Max(a, b));
            return exit >= enter;
        }

        private void Update()
        {
            if (ReplayOverlay) return;
            FitControls();
#if UNITY_EDITOR || UNITY_STANDALONE
            var mouse = Mouse.current;
            if (mouse == null) return;
            var point = mouse.position.ReadValue();
            double now = Time.realtimeSinceStartupAsDouble;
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
            if (toolChoices.Count == 8) FitPalette();
        }

        internal void AddPalette()
        {
            AddToolChoice(ToolKind.Loop, "Петля");
            AddToolChoice(ToolKind.Tissue, "Салфетка");
            AddToolChoice(ToolKind.Spatula, "Лопатка");
            AddToolChoice(ToolKind.Vacuum, "Вакуум");
            AddToolChoice(ToolKind.Tweezers, "Пинцет");
            AddToolChoice(ToolKind.Strip, "Полоска");
            AddToolChoice(ToolKind.Fingers, "Пальцы");
            AddToolChoice(ToolKind.VidalNeedle, "Игла");
            FitPalette();
        }

        private void FitPalette()
        {
            if (settingsButton) FitModes(settingsButton);
            float width = Mathf.Min(358, safeAreaPanel.rect.width - 12) / 4;
            foreach (var entry in toolChoices)
            {
                var rect = (RectTransform)entry.Key.transform;
                int index = (int)entry.Value;
                rect.sizeDelta = new Vector2(width - 4, 44);
                rect.anchoredPosition = new Vector2((index % 4 - 1.5f) * width, 102 + 50 * (index / 4));
                var label = entry.Key.GetComponentInChildren<Text>();
                label.resizeTextForBestFit = true;
                label.resizeTextMaxSize = 17;
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
        }

        internal void FitModes(RectTransform settings)
        {
            settingsButton = settings;
            if (!safeAreaPanel || !cameraButton || !toolButton) return;
            float width = settings ? Mathf.Min(358, safeAreaPanel.rect.width - 12) / 3 : 166;
            void Place(Button button, float column)
            {
                var rect = (RectTransform)button.transform;
                rect.sizeDelta = new Vector2(width - 8, 52);
                rect.anchoredPosition = new Vector2(column * width, 46);
            }
            Place(cameraButton, settings ? -1 : -.5f);
            Place(toolButton, settings ? 0 : .5f);
            if (!settings) return;
            settings.sizeDelta = new Vector2(width - 8, 52);
            settings.anchoredPosition = new Vector2(width, 46);
        }

        // Only scenes that support multiple tools opt in. Keep the prefab's two mode buttons.
        internal void AddToolChoice(ToolKind tool, string label)
        {
            if (toolChoices.ContainsValue(tool)) return;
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
                if (button)
                {
                    button.gameObject.SetActive(false);
                    Destroy(button.gameObject);
                }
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
