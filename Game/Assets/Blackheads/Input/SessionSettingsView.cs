using System;
using Blackheads.Session;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Blackheads.Gestures
{
    // ToolsV2 only. The draft belongs to the menu, not to the running character.
    [DisallowMultipleComponent]
    public sealed class SessionSettingsView : MonoBehaviour
    {
        static readonly Color Ink = new Color32(24, 39, 55, 255);
        static readonly Color Slate = new Color32(45, 64, 83, 255);
        static readonly Color Teal = new Color32(22, 124, 120, 255);
        static readonly Color Mint = new Color32(115, 237, 211, 255);
        static readonly Color Amber = new Color32(255, 202, 125, 255);

        // GestureInput verifies down/up ownership and cancellation in device order.
        // Ignore the UI module's second click, including a canceled touch.
        internal sealed class Choice : Button
        {
            public override void OnPointerClick(PointerEventData eventData) { }
        }

        GestureInput input;
        ToolDriver driver;
        LoopSession loop;
        RectTransform open, shade, card, details, footer;
        RectTransform measurements;
        Choice start;
        Text openLabel, forecast, advanced, sound, haptics, status;
        readonly Slider[] sliders = new Slider[7];
        readonly Text[] values = new Text[7];
        SkinSettings draft;
        bool initialized, useRunDefaults, dirty;
        bool? useSound, useHaptics;
        string folder;
        public SkinSettings Draft => draft;
        public bool Saved { get; private set; } = true;
#if UNITY_EDITOR
        public static string EditorStorageDirectory { get; set; }
#endif
        public string StorageDirectory
        {
            get
            {
#if UNITY_EDITOR
                if (folder == null && EditorStorageDirectory != null) return EditorStorageDirectory;
#endif
                return folder ?? Application.persistentDataPath;
            }
            set { folder = value; initialized = false; }
        }

        internal void Bind(ToolDriver owner, GestureInput source, LoopSession session)
        {
            driver = owner;
            input = source;
            loop = session;
            if (!initialized)
            {
                var file = SkinPreferences.Load(StorageDirectory);
                useRunDefaults = file == null;
                if (file != null) draft = file.Settings;
                useSound = !file?.Mute;
                useHaptics = !file?.DisableHaptics;
                initialized = true;
            }
            if (useRunDefaults) draft = owner.AppliedSettings;
            if (useSound.HasValue) loop.SoundEnabled = useSound.Value;
            if (useHaptics.HasValue) loop.HapticsEnabled = useHaptics.Value;
            if (!open)
            {
                var button = Action(input.SafeAreaPanel, "Session Settings", "Настройки", 0, 0, 110, Open);
                open = (RectTransform)button.transform;
                open.anchorMin = open.anchorMax = new Vector2(.5f, 0);
                openLabel = button.GetComponentInChildren<Text>();
                openLabel.rectTransform.anchorMin = Vector2.zero;
                openLabel.rectTransform.anchorMax = Vector2.one;
                openLabel.rectTransform.sizeDelta = new Vector2(-4, -4);
                openLabel.resizeTextForBestFit = true;
                openLabel.resizeTextMaxSize = 16;
            }
            open.gameObject.SetActive(true);
            input.FitModes(open);
        }

        internal void Unbind(bool replacing)
        {
            // Applied saves the confirmed values once the replacement is connected.
            if (dirty && !replacing) Save();
            if (shade) shade.gameObject.SetActive(false);
            if (open) open.gameObject.SetActive(false);
            if (input) input.FitModes(null);
            loop = null;
            driver = null;
        }

        void OnApplicationPause(bool paused) { if (paused && dirty) Save(); }
        void OnApplicationQuit() { if (dirty) Save(); }

        void Save()
        {
            if (loop == null) return;
            useRunDefaults = false;
            useSound = loop.SoundEnabled;
            useHaptics = loop.HapticsEnabled;
            Saved = SkinPreferences.Save(StorageDirectory, draft, loop.SoundEnabled, loop.HapticsEnabled);
            dirty = !Saved;
            if (openLabel)
            {
                openLabel.text = Saved ? "Настройки" : "Настройки\nНе сохранено";
                openLabel.color = Saved ? Color.white : Amber;
            }
            if (status) status.text = Saved ? "" : "Не удалось сохранить выбор на устройстве";
        }

        internal void Applied(SkinSettings settings)
        {
            draft = settings;
            Save();
            if (shade) shade.gameObject.SetActive(false);
        }

        void Open()
        {
            if (!shade) Build();
            shade.SetAsLastSibling();
            shade.gameObject.SetActive(true);
            bool measuring = MeasurementPanel();
            if (measuring && !measurements) BuildMeasurements();
            if (measurements) measurements.gameObject.SetActive(measuring);
            SetExpanded(false);
            float[] fields = {draft.Density,draft.Size,draft.Depth,draft.Hardness,draft.Elasticity,draft.Oil,draft.Tone};
            for (int i = 0; i < fields.Length; ++i) sliders[i].SetValueWithoutNotify(fields[i]);
            Refresh();
            Signals();
        }

        void Close()
        {
            if (dirty) Save();
            shade.gameObject.SetActive(false);
        }

        void StartSession()
        {
            // Validate against the overlay the player will actually touch after
            // start. Keep the menu and the draft on every refusal.
            bool applied = false;
            shade.gameObject.SetActive(false);
            try
            {
                applied = driver.TryStart(draft, out var result);
                if (!applied)
                    status.text = result.Id == 0 ? "Не удалось запустить сеанс" : $"Нет доступного пути к цели {result.Id}";
            }
            finally { if (!applied && shade) shade.gameObject.SetActive(true); }
        }

        void Refresh()
        {
            status.text = Saved ? "" : "Не удалось сохранить выбор на устройстве";
            int count = driver.Forecast(draft);
            start.interactable = count >= 0;
            forecast.text = count >= 0 ? $"Целей на лице · {count}" : "Недостаточно места · уменьшите размер";
            for (int i = 0; i < sliders.Length; ++i)
                values[i].text = $"{Mathf.RoundToInt(sliders[i].value * 100)}%";
        }

        void Changed()
        {
            draft.Density = sliders[0].value;
            draft.Size = sliders[1].value;
            draft.Depth = sliders[2].value;
            draft.Hardness = sliders[3].value;
            draft.Elasticity = sliders[4].value;
            draft.Oil = sliders[5].value;
            draft.Tone = sliders[6].value;
            dirty = true;
            Refresh();
        }

        void Signals()
        {
            sound.text = loop.SoundEnabled ? "Звук вкл." : "Звук выкл.";
            haptics.text = loop.HapticsEnabled ? "Вибрация вкл." : "Вибрация выкл.";
            sound.transform.parent.GetComponent<Image>().color = loop.SoundEnabled ? Teal : Slate;
            haptics.transform.parent.GetComponent<Image>().color = loop.HapticsEnabled ? Teal : Slate;
        }

        void SetExpanded(bool expanded)
        {
            details.gameObject.SetActive(expanded);
            advanced.text = expanded ? "Скрыть дополнительные настройки" : "Расширенные настройки";
            float extra = expanded ? 6 * 44 : 0;
            float controls = measurements && measurements.gameObject.activeSelf ? measurements.rect.height : 0;
            card.sizeDelta = new Vector2(358, 314 + extra + controls);
            footer.anchoredPosition = new Vector2(0, -166 - extra);
            Fit();
        }

        void LateUpdate()
        {
            if (shade && shade.gameObject.activeSelf) Fit();
        }

        void Fit()
        {
            var area = input.SafeAreaPanel.rect;
            float scale = Mathf.Min((area.width - 12) / card.sizeDelta.x, (area.height - 12) / card.sizeDelta.y);
            card.localScale = Vector3.one * Mathf.Clamp01(scale);
        }

        void Build()
        {
            shade = Box(input.SafeAreaPanel, "Settings Overlay", 0, 0, 0, 0);
            shade.anchorMin = Vector2.zero;
            shade.anchorMax = Vector2.one;
            shade.pivot = new Vector2(.5f, .5f);
            Image(shade, new Color32(8, 19, 32, 207), true);
            card = Box(shade, "Session Card", 0, 0, 358, 314);
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(.5f,.5f);
            Image(card, Ink);
            Label(card, "Новый сеанс", 0, 24, 328, 21).fontStyle = FontStyle.Bold;
            forecast = Label(card, "", 0, 51, 328, 16);
            forecast.color = Mint;
            Field(card, 0, "Density", "Плотность", 86);
            advanced = Action(card, "Advanced", "", 0, 136, 326,
                () => SetExpanded(!details.gameObject.activeSelf)).GetComponentInChildren<Text>();
            details = Box(card, "Details", 0, 166, 358, 264);
            details.pivot = new Vector2(.5f, 1);
            Field(details, 1, "Size", "Размер", 22);
            Field(details, 2, "Depth", "Глубина", 66);
            Field(details, 3, "Hardness", "Жёсткость", 110);
            Field(details, 4, "Elasticity", "Эластичность", 154);
            Field(details, 5, "Oil", "Жирность", 198);
            Field(details, 6, "Tone", "Тон кожи", 242);
            footer = Box(card, "Actions", 0, 166, 358, 148);
            footer.pivot = new Vector2(.5f, 1);
            sound = Action(footer, "Sound", "", -84, 27, 158, () =>
            {
                loop.SoundEnabled = !loop.SoundEnabled;
                Signals();
                Save();
            }).GetComponentInChildren<Text>();
            haptics = Action(footer, "Haptics", "", 84, 27, 158, () =>
            {
                loop.HapticsEnabled = !loop.HapticsEnabled;
                Signals();
                Save();
            }).GetComponentInChildren<Text>();
            status = Label(footer, "", 0, 65, 328, 14);
            status.color = Amber;
            Action(footer, "Back", "Назад", -110, 108, 106, Close);
            start = Action(footer, "Start Session", "Начать сеанс", 57, 108, 212, StartSession);
            start.image.color = Teal;
        }

        // Only a performance export of Nose offers these explicit fixtures. Opening
        // settings alone must never replace a run or populate the stage 7 profile.
        LoopDiagnostics MeasurementPanel()
        {
            var diagnostics = input.SafeAreaPanel.GetComponentInChildren<LoopDiagnostics>();
            return diagnostics && diagnostics.PerformanceEnabled && diagnostics.Session == loop &&
                driver && driver.FaceScene != null ? diagnostics : null;
        }

        void BuildMeasurements()
        {
            measurements = Box(footer, "Device Layouts", 0, 148, 358, 282);
            measurements.pivot = new Vector2(.5f, 1);
            Label(measurements, "V4 · начать с настройками примера", 0, 12, 326, 16).color = Mint;
            void Example(string name, string title, float x, float y) =>
                Action(measurements, "V4 " + name, title, x, y, 158, () => StartExample(name));
            Example("v4-jaw", "Челюсть", -84, 52);
            Example("v4-vacuum", "Вакуум", 84, 52);
            Example("v4-face", "01 · все зоны", -84, 101);
            Example("v4-needle", "02 · все зоны", 84, 101);
            Example("strip", "Полоска", -84, 150);
            Example("01", "Одна цель", 84, 150);
            Action(measurements, "V4 empty", "Пустая сцена", 0, 199, 326, () => StartExample("empty"));
            Action(measurements, "V4 Window", "Вместо 10 мин · замер 90 + 240", 0, 248, 326, () =>
            {
                var diagnostics = MeasurementPanel();
                if (!diagnostics) return;
                Close();
                diagnostics.MeasureWindow();
            });
        }

        void StartExample(string name)
        {
            if (!MeasurementPanel()) return;
            var scene = driver.FaceScene;
            shade.gameObject.SetActive(false);
            bool applied = false;
            try
            {
                var result = scene.Examples(driver,driver.Character.Template.Profile).Open(name);
                applied = result.Valid;
                if (!applied)
                {
                    status.text = $"V4 · пример недоступен · цель {result.Id}";
                    Debug.LogWarning($"V4 {name} #{result.Id} {result.Reason}");
                }
            }
            finally { if (!applied && shade) shade.gameObject.SetActive(true); }
        }

        void Field(RectTransform parent, int i, string name, string title, float y)
        {
            Label(parent, title, -105, y, 116, 16).alignment = TextAnchor.MiddleLeft;
            values[i] = Label(parent, "", 139, y, 48, 15);
            values[i].alignment = TextAnchor.MiddleRight;
            var root = Box(parent, name, 32, y, 154, 44);
            Image(root, Color.clear, true);
            var track = Box(root, "Track", 0, 22, 134, 5);
            Image(track, Slate);
            var fill = Box(track, "Fill", 0, 0, 0, 0);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            Image(fill, Mint);
            var handle = Box(track, "Handle", 0, 0, 20, 17);
            var graphic = Image(handle, Color.white);
            var slider = sliders[i] = root.gameObject.AddComponent<Slider>();
            slider.targetGraphic = graphic;
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.onValueChanged.AddListener(_ => Changed());
        }

        static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
            rect.sizeDelta = new Vector2(w, h);
            rect.anchoredPosition = new Vector2(x, -y);
            return rect;
        }

        static Image Image(RectTransform rect, Color tint, bool raycast = false)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = tint;
            image.raycastTarget = raycast;
            return image;
        }

        static Text Label(RectTransform parent, string title, float x, float y, float w, int size)
        {
            var label = Box(parent, "Label", x, y, w, 26).gameObject.AddComponent<Text>();
            label.text = title;
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = size;
            label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false;
            return label;
        }

        static Choice Action(RectTransform parent, string name, string title, float x, float y, float w, Action click)
        {
            var rect = Box(parent, name, x, y, w, 44);
            var image = Image(rect, Slate, true);
            var button = rect.gameObject.AddComponent<Choice>();
            button.targetGraphic = image;
            button.onClick.AddListener(click.Invoke);
            var label = Label(rect, title, 0, 0, w - 4, 16);
            label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(.5f, .5f);
            return button;
        }
    }
}
