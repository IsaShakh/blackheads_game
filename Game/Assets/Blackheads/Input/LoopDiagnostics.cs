using Blackheads.Session;
using UnityEngine;
using UnityEngine.UI;

namespace Blackheads.Gestures
{
    // Opt in from a test scene. The shared Tools prefab has no diagnostics by default.
    // Sample after ToolDriver has published this frame's pose, before LoopView (50).
    [DefaultExecutionOrder(25)]
    public sealed class LoopDiagnostics : MonoBehaviour
    {
        private static readonly Color Mint = new Color32(96, 231, 201, 255);
        private static readonly Color Amber = new Color32(255, 199, 109, 255);
        private static readonly Color Track = new Color32(54, 74, 94, 255);
        private const int Width = 358, Height = 222;

        private GestureRouter router;
        private LoopSession session;
        internal LoopSession Session => session;
        internal bool PerformanceEnabled => performance != null && isActiveAndEnabled;
        internal bool ShortWindow => performance?.FramesPath != null;
        private PerformanceRun performance;
        private EpisodeLog episode;
        private GestureInput source;

        public EpisodeLog BeginEpisode(string caseId, string profile, string sha, CharacterSession character = null,
            string parameters = "")
        {
            if (!isActiveAndEnabled || performance != null)
                throw new System.InvalidOperationException("Capture an episode separately from performance measurement.");
            EndEpisode();
            return source.Capture = episode = new EpisodeLog(session, caseId, profile, sha, character: character, parameters: parameters);
        }

        public void EndEpisode()
        {
            if (source && source.Capture == episode) source.Capture = null;
            episode?.Dispose();
            episode = null;
        }

        internal string PerformanceConfig { get; set; }
        private Font font;
        private GameObject panel;
        private Text toggleLabel, fps, mode, pore, elapsed;
        private Text initial, score, remaining, loose, collected, detach, pickup;
        private Meter pressure, progress;
        private int displayedId = -1, displayedEvents = -1, loggedEvents;
        private long displayedSeconds = -1;
        private double sampleStart;
        private int sampleFrame;

        public static LoopDiagnostics Attach(GestureInput input, LoopSession session)
        {
            // The shared scene can replace its session through the same public entry point.
            var existing = input.SafeAreaPanel.GetComponentInChildren<LoopDiagnostics>(true);
            if (existing)
            {
                existing.Bind(session);
                return existing;
            }
            var root = Rect(input.SafeAreaPanel, "Loop Diagnostics", 0, 10, Width, Height);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 1);
            root.gameObject.SetActive(false);
            var diagnostics = root.gameObject.AddComponent<LoopDiagnostics>();
            diagnostics.source = input;
            diagnostics.session = session;
            diagnostics.PerformanceConfig = Resources.Load<TextAsset>("BlackheadsPerformance")?.text;
            diagnostics.router = input.Router;
            diagnostics.Build(root);
            root.gameObject.SetActive(true);
            return diagnostics;
        }

        internal void Bind(LoopSession next)
        {
            if (next == session) return;
            EndEpisode();
            FlushJournal();
            performance?.Stop();
            performance = null;
            session = next;
            if (isActiveAndEnabled) BeginMeasurement();
            loggedEvents = 0;
            displayedEvents = -1;
            if (panel.activeSelf) RefreshReadings();
        }

        private void OnEnable() => BeginMeasurement();

        internal void MeasureWindow()
        {
            if (!isActiveAndEnabled || performance == null) return;
            // One clock and frame-rate owner. A short sample explicitly replaces
            // the ten-minute run and can never produce a complete long report.
            performance.Stop();
            performance = PerformanceRun.Start(session, PerformanceConfig, Application.persistentDataPath, shortWindow:true);
        }

        private void BeginMeasurement()
        {
            // Re-enabling diagnostics must not record a second run on the old counters.
            if (session.Score != 0 || performance != null) return;
            performance = PerformanceRun.Start(session, PerformanceConfig, Application.persistentDataPath);
            if (performance != null)
                Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, this,
                    "[V4] run={0} targets={1}", session.Current.Run, session.InitialCount);
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused) return;
            episode?.Flush();
            performance?.Stop();
        }

        private void OnDisable()
        {
            EndEpisode();
            performance?.Stop();
            FlushJournal();
        }

        // Flush even while folded and before replacing the session mid-frame.
        private void FlushJournal()
        {
            var entries = session.Journal;
            while (loggedEvents < entries.Count)
            {
                var e = entries[loggedEvents++];
                Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, this,
                    "[LoopSession] t={0}ms event={1} id={2} initial={3} score={4} remaining={5} loose={6} collected={7}",
                    e.ElapsedMilliseconds, e.Kind, e.PoreId, e.InitialCount, e.Score, e.RemainingCount,
                    e.LooseCount, e.CollectedCount);
            }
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
            performance?.CaptureFrame(router);
            episode?.Flush();
            FlushJournal();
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
            long seconds = session.ElapsedMilliseconds / 1000;
            if (displayedSeconds != seconds)
            {
                displayedSeconds = seconds;
                elapsed.text = $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";
            }
            if (displayedEvents != session.Journal.Count)
            {
                displayedEvents = session.Journal.Count;
                initial.text = $"Старт {session.InitialCount}";
                score.text = $"Счёт {session.Score}";
                remaining.text = $"Осталось {session.RemainingCount}";
                loose.text = $"Свободно {session.LooseCount}";
                collected.text = $"Собрано {session.CollectedCount}";
                detach.text = session.LastDetachedId == 0 ? "Отрыв —" : $"Отрыв ID {session.LastDetachedId}";
                pickup.text = session.LastCollectedId == 0 ? "Подбор —" : $"Подбор ID {session.LastCollectedId}";
            }
            pressure.Show(Mathf.RoundToInt(step.Pressure * 100));
            // Rounding a nearly complete pull to 100% would suggest an unearned point.
            int percent = Mathf.RoundToInt(step.Progress * 100);
            progress.Show(step.Progress < 1 ? Mathf.Min(percent, 99) : 100);
        }

        private void Build(RectTransform root)
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var body = Box(root, "Diagnostics Panel", 0, 0, Width, Height, new Color32(19, 33, 49, 245));
            panel = body.gameObject;
            mode = Label(body, "Mode", 16, 10, 132, 17, Color.white);
            fps = Label(body, "FPS", 152, 10, 84, 15, Mint, TextAnchor.MiddleRight);
            Box(body, "Divider", 16, 47, 326, 1, Track);
            pore = Label(body, "Pore", 16, 55, 152, 16, Color.white);
            elapsed = Label(body, "Time", 190, 55, 152, 16, Color.white, TextAnchor.MiddleRight);
            pressure = BuildMeter(body, "Pressure", "Давление", 16, Mint);
            progress = BuildMeter(body, "Progress", "Прогресс", 190, Amber);
            Box(body, "Session Divider", 16, 135, 326, 1, Track);
            initial = Label(body, "Initial", 16, 141, 94, 15, Color.white);
            score = Label(body, "Score", 112, 141, 98, 15, Mint, TextAnchor.MiddleCenter);
            remaining = Label(body, "Remaining", 212, 141, 130, 15, Color.white, TextAnchor.MiddleRight);
            loose = Label(body, "Loose", 16, 165, 152, 15, Color.white);
            collected = Label(body, "Collected", 190, 165, 152, 15, Color.white, TextAnchor.MiddleRight);
            detach = Label(body, "Detach", 16, 189, 152, 15, Amber);
            pickup = Label(body, "Pickup", 190, 189, 152, 15, Mint, TextAnchor.MiddleRight);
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
