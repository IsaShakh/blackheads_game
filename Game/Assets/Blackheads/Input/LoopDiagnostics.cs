using Blackheads.Session;
using UnityEngine;
using UnityEngine.UI;

namespace Blackheads.Gestures
{
    // Opt in from a test scene. The shared Tools prefab has no diagnostics by default.
    public sealed class LoopDiagnostics : MonoBehaviour
    {
        private static readonly Color Mint = new Color32(96, 231, 201, 255);
        private static readonly Color Amber = new Color32(255, 199, 109, 255);
        private static readonly Color Track = new Color32(54, 74, 94, 255);

        private GestureRouter router;
        private LoopSession session;
        private Font font;
        private GameObject panel;
        private Text toggleLabel, fps, mode, pore, score, detach;
        private Meter pressure, progress;
        private int lastDetached;
        private int displayedId = -1, displayedScore = -1, displayedDetach = -1;
        private double sampleStart;
        private int sampleFrame;

        public static LoopDiagnostics Attach(GestureInput input, LoopSession session)
        {
            var root = Rect(input.SafeAreaPanel, "Loop Diagnostics", 0, 10, 358, 140);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 1);
            root.gameObject.SetActive(false);
            var diagnostics = root.gameObject.AddComponent<LoopDiagnostics>();
            diagnostics.session = session;
            diagnostics.router = input.Router;
            diagnostics.Build(root);
            root.gameObject.SetActive(true);
            return diagnostics;
        }

        internal void Bind(LoopSession next)
        {
            session.Stepped -= RememberDetach;
            session = next;
            lastDetached = 0;
            if (isActiveAndEnabled) session.Stepped += RememberDetach;
            if (panel.activeSelf) RefreshReadings();
        }

        private void OnEnable() => session.Stepped += RememberDetach;
        private void OnDisable() => session.Stepped -= RememberDetach;

        private void RememberDetach(LoopResult step)
        {
            // A release can replace LastStep in the same frame, even while folded.
            if (step.DetachedThisStep) lastDetached = step.PoreId;
        }

        internal void Toggle()
        {
            panel.SetActive(!panel.activeSelf);
            toggleLabel.text = panel.activeSelf ? "Скрыть" : "Данные";
            if (!panel.activeSelf) return;
            RefreshReadings();
            fps.text = "— FPS";
            sampleFrame = Time.frameCount;
            sampleStart = Time.realtimeSinceStartupAsDouble;
        }

        private void LateUpdate()
        {
            if (!panel.activeSelf) return;

            double now = Time.realtimeSinceStartupAsDouble;
            if (now - sampleStart >= 0.5)
            {
                fps.text = $"{(Time.frameCount - sampleFrame) / (now - sampleStart):F0} FPS";
                sampleStart = now;
                sampleFrame = Time.frameCount;
            }
            RefreshReadings();
        }

        private void RefreshReadings()
        {
            var step = session.LastStep;
            mode.text = router.Mode == GestureMode.Camera ? "Камера" : "Инструмент";
            if (displayedId != step.PoreId)
            {
                displayedId = step.PoreId;
                pore.text = displayedId switch
                {
                    0 => "ID —",
                    1 => "ID 1  Bridge",
                    2 => "ID 2  Tip",
                    3 => "ID 3  Wing",
                    _ => $"ID {displayedId}"
                };
            }
            if (displayedScore != session.Score)
            {
                displayedScore = session.Score;
                score.text = $"Счёт {displayedScore}";
            }
            if (displayedDetach != lastDetached)
            {
                displayedDetach = lastDetached;
                detach.text = lastDetached == 0 ? "Отрыв —" : $"Отрыв ID {lastDetached}";
            }
            pressure.Show(Mathf.RoundToInt(step.Pressure * 100));
            // Rounding a nearly complete pull to 100% would suggest an unearned point.
            int percent = Mathf.RoundToInt(step.Progress * 100);
            progress.Show(step.Progress < 1 ? Mathf.Min(percent, 99) : 100);
        }

        private void Build(RectTransform root)
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var body = Box(root, "Diagnostics Panel", 0, 0, 358, 140, new Color32(19, 33, 49, 245));
            panel = body.gameObject;
            mode = Label(body, "Mode", 16, 10, 132, 17, Color.white);
            fps = Label(body, "FPS", 152, 10, 84, 15, Mint, TextAnchor.MiddleRight);
            Box(body, "Divider", 16, 47, 326, 1, Track);
            pore = Label(body, "Pore", 16, 56, 110, 16, Color.white);
            detach = Label(body, "Detach", 128, 56, 128, 15, Amber, TextAnchor.MiddleCenter);
            score = Label(body, "Score", 256, 56, 86, 16, Color.white, TextAnchor.MiddleRight);
            pressure = BuildMeter(body, "Pressure", "Давление", 16, Mint);
            progress = BuildMeter(body, "Progress", "Прогресс", 190, Amber);
            panel.SetActive(false);

            var tab = Box(root, "Diagnostics Toggle", 250, 0, 108, 44, new Color32(44, 58, 76, 255));
            var button = tab.gameObject.AddComponent<Button>();
            button.targetGraphic = tab.GetComponent<Image>();
            button.targetGraphic.raycastTarget = true;
            for (int i = 0; i < 3; i++)
                Box(tab, "Bar", 13 + 6 * i, 24 - 5 * i, 3, 6 + 5 * i, Mint);
            toggleLabel = Label(tab, "Toggle Label", 39, 10, 68, 15, Color.white);
            toggleLabel.text = "Данные";
        }

        private Meter BuildMeter(Transform parent, string name, string caption, float x, Color color)
        {
            Label(parent, name + " Label", x, 88, 98, 15, Color.white).text = caption;
            var value = Label(parent, name, x + 98, 88, 54, 15, color, TextAnchor.MiddleRight);
            var track = Box(parent, name + " Track", x, 117, 152, 6, Track);
            return new Meter(value, Box(track, name + " Fill", 0, 0, 152, 6, color));
        }

        private sealed class Meter
        {
            private readonly Text value;
            private readonly RectTransform fill;
            private int percent = -1;

            public Meter(Text value, RectTransform fill)
            {
                this.value = value;
                this.fill = fill;
            }

            public void Show(int next)
            {
                if (next == percent) return;
                percent = next;
                value.text = $"{percent}%";
                fill.localScale = new Vector3(percent / 100f, 1, 1);
            }
        }

        private Text Label(Transform parent, string name, float x, float y, float width, int size,
            Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            var label = Rect(parent, "Diagnostic " + name, x, y, width, 24).gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size;
            label.fontStyle = FontStyle.Bold;
            label.alignment = alignment;
            label.color = color;
            label.raycastTarget = false;
            return label;
        }

        private static RectTransform Box(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            var rect = Rect(parent, name, x, y, w, h);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return rect;
        }

        private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }
    }
}
