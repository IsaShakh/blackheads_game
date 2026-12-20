using System.Collections;
using System.Collections.Generic;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    // Exercise the real EnhancedTouch and uGUI paths in the same frames as a player.
    public abstract class TouchInputFixture
    {
        private Touchscreen screen;
        protected Camera view;
        protected Vector2 center;
#if UNITY_EDITOR
        private InputSettings originalSettings;
        private InputSettings testSettings;
#endif

        [UnitySetUp]
        public IEnumerator OpenScene()
        {
#if UNITY_EDITOR
            // Headless Unity has no focused Game view. Route the virtual pointer to
            // the player loop so uGUI and EnhancedTouch receive the same input.
            originalSettings = InputSystem.settings;
            testSettings = Object.Instantiate(originalSettings);
            testSettings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            testSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings = testSettings;
#endif
            screen = InputSystem.AddDevice<Touchscreen>();
            yield return SceneManager.LoadSceneAsync("Assets/Blackheads/Input/InputTest.unity");
            yield return null;
            Assert.That(screen.enabled, Is.True, "Virtual touchscreen is disabled");
            view = Camera.main;
            center = view.pixelRect.center;
        }

        [TearDown]
        public void RemoveScreen()
        {
            if (screen != null) InputSystem.RemoveDevice(screen);
#if UNITY_EDITOR
            InputSystem.settings = originalSettings;
            Object.Destroy(testSettings);
#endif
        }

        protected void Send(int id, Phase phase, Vector2 position)
        {
            InputSystem.QueueStateEvent(screen, new TouchState {
                touchId = id, phase = phase, position = position
            });
        }

        protected static Vector2 ButtonCenter(string name)
        {
            var button = GameObject.Find(name)?.GetComponent<Button>();
            Assert.That(button, Is.Not.Null, name);
            var rect = (RectTransform)button.transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            Assert.That(Screen.safeArea.Contains(point), Is.True);
            return point;
        }

        protected IEnumerator TapToolButton(int id) => TapButton(id, "Tool Mode");

        protected IEnumerator TapButton(int id, string name)
        {
            var button = ButtonCenter(name);
            Send(id, Phase.Began, button);
            yield return null;
            Send(id, Phase.Ended, button);
            yield return null;
        }
    }

    public class TouchInputTests : TouchInputFixture
    {
        [UnityTest]
        public IEnumerator TissueSelectionSurvivesCameraAndNeverDrivesTheLoop()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var router = scene.GetComponent<GestureInput>().Router;
            var tip = view.WorldToScreenPoint(GameObject.Find("Reference 2").transform.position);
            yield return TapButton(1, "Tissue Tool");
            Assert.That(router.Mode, Is.EqualTo(GestureMode.Camera));
            Assert.That(router.SelectedTool, Is.EqualTo(ToolKind.Tissue));
            yield return TapToolButton(2);
            yield return TapButton(3, "Camera Mode");
            yield return TapToolButton(4);

            int steps = 0;
            scene.Session.Stepped += _ => steps++;
            Send(5, Phase.Began, tip);
            yield return null;
            var marker = GameObject.Find("Contact Marker");
            Assert.That(marker, Is.Not.Null);
            Assert.That(GameObject.Find("Loop Rim"), Is.Null);
            // A dot at the hit point disappears inside the blue target. The cue must extend past it.
            var bounds = marker.GetComponent<Renderer>().bounds;
            foreach (var part in marker.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(part.bounds);
            var guide = GameObject.Find("Reference 2").GetComponent<Renderer>().bounds;
            Assert.That(bounds.size.x, Is.GreaterThan(guide.size.x));
            Assert.That(bounds.size.y, Is.GreaterThan(guide.size.y));
            Send(5, Phase.Moved, tip + Vector3.right);
            yield return null;
            Send(5, Phase.Ended, tip);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Assert.That(steps, Is.Zero);
            Assert.That(scene.Session.GetPlugState(2), Is.EqualTo(PlugState.InPore));

            yield return TapButton(6, "Loop Tool");
            Send(7, Phase.Began, tip);
            yield return null;
            Assert.That(GameObject.Find("Loop Rim"), Is.Not.Null);
            Assert.That(scene.LastStep.Pressure, Is.Positive);
            Send(7, Phase.Ended, tip);
            yield return null;
        }

        [UnityTest]
        public IEnumerator CanceledOrDraggedToolChoiceCannotSwitchOrPressSkin()
        {
            yield return TapToolButton(1);
            var router = Object.FindFirstObjectByType<GestureInput>().Router;
            int contacts = 0;
            router.ToolContact += (_, _, _) => contacts++;
            var tissue = ButtonCenter("Tissue Tool");
            Send(2, Phase.Began, tissue);
            Send(2, Phase.Canceled, tissue);
            yield return null;
            Send(3, Phase.Began, tissue);
            Send(3, Phase.Moved, center);
            Send(3, Phase.Ended, center);
            yield return null;
            Assert.That(router.SelectedTool, Is.EqualTo(ToolKind.Loop));
            Assert.That(contacts, Is.Zero);
        }

        private static readonly bool[] DiagnosticTouchOrders = { true, false };

        [UnityTest]
        public IEnumerator ToolSwitchWaitsForFingerOnDiagnostics(
            [ValueSource(nameof(DiagnosticTouchOrders))] bool diagnosticsFirst)
        {
            yield return TapToolButton(1);
            var toggle = ButtonCenter("Diagnostics Toggle");
            Send(2, Phase.Began, center);
            yield return null;
            if (diagnosticsFirst)
            {
                Send(3, Phase.Began, toggle);
                yield return null;
                Assert.That(GameObject.Find("Loop Rim"), Is.Not.Null);
            }
            yield return TapButton(4, "Tissue Tool");
            if (!diagnosticsFirst) Send(3, Phase.Began, toggle);
            Send(2, Phase.Ended, center);
            yield return null;
            Send(5, Phase.Began, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null, "Diagnostics finger still held");
            Send(3, Phase.Ended, toggle);
            Send(5, Phase.Moved, center + Vector2.right);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Send(5, Phase.Ended, center);
            Send(6, Phase.Began, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Send(6, Phase.Ended, center);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SwitchingToTissuePreservesPartialAndLoosePlugsUntilFreshTouch(
            [ValueSource(nameof(FrameRates))] int fps)
        {
            float previous = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / fps;
                yield return TapToolButton(1);
                var scene = Object.FindFirstObjectByType<TestSurfaceView>();
                var session = scene.Session;
                int sounds = 0, pulses = 0;
                session.SoundRequested += () => sounds++;
                session.HapticRequested += () => pulses++;
                var tip = view.WorldToScreenPoint(GameObject.Find("Reference 2").transform.position);
                var bridge = view.WorldToScreenPoint(GameObject.Find("Reference 1").transform.position);
                Send(2, Phase.Began, tip);
                for (int i = 0; i < fps; i++) yield return null;
                Send(2, Phase.Ended, tip);
                yield return null;
                Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
                Send(3, Phase.Began, bridge);
                for (int i = 0; i < fps * 2 / 3; i++) yield return null;
                float partial = scene.LastStep.Progress;
                Assert.That(partial, Is.InRange(0.01f, 0.99f));

                yield return TapButton(4, "Tissue Tool");
                Assert.That(scene.LastStep.Pressure, Is.Zero);
                Send(3, Phase.Moved, tip);
                yield return null;
                Assert.That(GameObject.Find("Contact Marker"), Is.Null);
                Send(3, Phase.Ended, tip);
                yield return null;
                Send(5, Phase.Began, bridge);
                yield return null;
                Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
                Assert.That(GameObject.Find("Loop Rim"), Is.Null);
                Assert.That(scene.LastStep.Progress, Is.EqualTo(partial));
                Assert.That(scene.LastStep.Pressure, Is.Zero);
                yield return TapButton(6, "Loop Tool");
                Send(5, Phase.Ended, bridge);
                yield return null;
                Assert.That(scene.Session, Is.SameAs(session));
                Assert.That(session.GetPlugState(1), Is.EqualTo(PlugState.PartiallyExtracted));
                Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
                Assert.That((session.Score, sounds, pulses), Is.EqualTo((1, 1, 1)));
                Send(7, Phase.Began, bridge);
                yield return null;
                Assert.That(scene.LastStep.Progress, Is.GreaterThanOrEqualTo(partial));
                Assert.That(scene.LastStep.Pressure, Is.Positive);
                Send(7, Phase.Ended, bridge);
                yield return null;
            }
            finally
            {
                Time.captureDeltaTime = previous;
            }
        }

        [UnityTest]
        public IEnumerator PinchAndSwitchThroughButtonKeepCameraFixedUntilFreshContact()
        {
            var offset = Vector2.right * Screen.width * 0.1f;
            float initialFov = view.fieldOfView;
            Send(1, Phase.Began, center);
            Send(2, Phase.Began, center + offset);
            yield return null;
            Send(2, Phase.Moved, center + offset * 2);
            yield return null;
            Assert.That(view.fieldOfView, Is.LessThan(initialFov));
            float zoomedFov = view.fieldOfView;
            var rotation = view.transform.rotation;
            Send(2, Phase.Ended, center + offset * 2);
            yield return null;
            yield return TapToolButton(3);
            Send(1, Phase.Moved, center + offset * 0.25f);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Send(1, Phase.Ended, center);
            yield return null;
            Send(4, Phase.Began, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Send(4, Phase.Moved, center + offset);
            yield return null;
            Assert.That(view.fieldOfView, Is.EqualTo(zoomedFov));
            Assert.That(view.transform.rotation, Is.EqualTo(rotation));
            Send(4, Phase.Canceled, center + offset);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
        }

        [UnityTest]
        public IEnumerator ButtonDragDoesNotApplyToolEvenWhenFingerReachesSurface()
        {
            var router = Object.FindFirstObjectByType<GestureInput>().Router;
            yield return TapToolButton(1);
            Send(2, Phase.Began, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Send(2, Phase.Ended, center);
            yield return null;
            int events = 0;
            router.ToolContact += (_, _, _) => events++;
            Send(3, Phase.Began, ButtonCenter("Camera Mode"));
            yield return null;
            Send(3, Phase.Moved, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Send(3, Phase.Ended, center);
            yield return null;
            Assert.That(events, Is.Zero);
        }

        [UnityTest]
        public IEnumerator LosingFocusClearsMarkerAndDoesNotResumeFromMotion()
        {
            yield return TapToolButton(1);
            Send(2, Phase.Began, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            var input = Object.FindFirstObjectByType<GestureInput>();
            input.SendMessage("OnApplicationFocus", false);
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            input.SendMessage("OnApplicationFocus", true);
            Send(2, Phase.Moved, center + Vector2.one);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Send(2, Phase.Ended, center);
            yield return null;
            Send(3, Phase.Began, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Send(3, Phase.Ended, center);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ButtonReleasePrecedesNextTouchInSameFrame()
        {
            var router = Object.FindFirstObjectByType<GestureInput>().Router;
            var contacts = new List<Phase>();
            router.ToolContact += (_, phase, _) => contacts.Add(phase);
            var toolButton = ButtonCenter("Tool Mode");

            Send(1, Phase.Began, toolButton);
            yield return null;
            Send(1, Phase.Ended, toolButton);
            Send(2, Phase.Began, center);
            Send(2, Phase.Ended, center);
            yield return null;
            CollectionAssert.AreEqual(new[] { Phase.Began, Phase.Ended }, contacts);
        }

        [UnityTest]
        public IEnumerator SwitchingToCameraDoesNotLeakFastTapIntoTool()
        {
            var router = Object.FindFirstObjectByType<GestureInput>().Router;
            int contacts = 0;
            router.ToolContact += (_, _, _) => contacts++;
            var cameraButton = ButtonCenter("Camera Mode");
            yield return TapToolButton(1);
            Assert.That(router.Mode, Is.EqualTo(GestureMode.Tool));
            Send(2, Phase.Began, cameraButton);
            yield return null;
            Send(2, Phase.Ended, cameraButton);
            Send(3, Phase.Began, center);
            Send(3, Phase.Ended, center);
            yield return null;
            Assert.That(router.Mode, Is.EqualTo(GestureMode.Camera));
            Assert.That(contacts, Is.Zero);
        }

        [UnityTest]
        public IEnumerator CanceledButtonPressDoesNotSelectTool()
        {
            var button = ButtonCenter("Tool Mode");
            Send(1, Phase.Began, button);
            yield return null;
            Send(1, Phase.Canceled, button);
            yield return null;
            Assert.That(Object.FindFirstObjectByType<GestureInput>().Router.Mode, Is.EqualTo(GestureMode.Camera));
        }

        [UnityTest]
        public IEnumerator ParallelMotionAtZoomLimitPreservesScaleInBothOrders()
        {
            var offset = Vector2.right * Screen.width * 0.1f;
            Send(1, Phase.Began, center);
            Send(2, Phase.Began, center + offset);
            yield return null;
            Send(2, Phase.Moved, center + 3 * offset);
            yield return null;
            float limit = view.fieldOfView;
            Assert.That(limit, Is.LessThan(30f));
            Send(1, Phase.Moved, center - offset);
            Send(2, Phase.Moved, center + 2 * offset);
            yield return null;
            Assert.That(view.fieldOfView, Is.EqualTo(limit).Within(0.001f));
            Send(2, Phase.Moved, center + 3 * offset);
            Send(1, Phase.Moved, center);
            yield return null;
            Assert.That(view.fieldOfView, Is.EqualTo(limit).Within(0.001f));
            Send(1, Phase.Ended, center);
            Send(2, Phase.Ended, center + 3 * offset);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ReleasingANewGuideBeforeUpdateReportsItsOwnId()
        {
            yield return TapToolButton(1);
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var router = scene.GetComponent<GestureInput>().Router;
            Vector2 bridge = view.WorldToScreenPoint(GameObject.Find("Reference 1").transform.position);
            Vector2 tip = view.WorldToScreenPoint(GameObject.Find("Reference 2").transform.position);
            router.Handle(2, Phase.Began, bridge, 0);
            yield return null;
            router.Handle(2, Phase.Ended, bridge, 0.1);
            Assert.That(scene.LastStep.PoreId, Is.EqualTo(1));

            // Both events reach the router before TestLoop.Tick can run.
            router.Handle(3, Phase.Began, tip, 0.2);
            router.Handle(3, Phase.Ended, tip, 0.21);
            Assert.That(scene.LastStep.PoreId, Is.EqualTo(2));
            Assert.That(scene.LastStep.Pressure, Is.Zero);
            Assert.That(scene.LastStep.Progress, Is.Zero);
            Assert.That(scene.Session.Score, Is.Zero);
        }

        private static string Readout(string name) => GameObject.Find("Diagnostic " + name).GetComponent<Text>().text;

        private IEnumerator ToggleDiagnostics(int finger)
        {
            var button = ButtonCenter("Diagnostics Toggle");
            Send(finger, Phase.Began, button);
            yield return null;
            Send(finger, Phase.Ended, button);
            yield return null;
        }

        [UnityTest]
        public IEnumerator DiagnosticsFollowSessionAndIgnoreTouchesOnReadouts()
        {
            Assert.That(GameObject.Find("Diagnostics Toggle"), Is.Not.Null, "Missing test diagnostics");
            Assert.That(GameObject.Find("Diagnostics Panel"), Is.Null);
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            yield return ToggleDiagnostics(1);
            Assert.That(GameObject.Find("Diagnostics Panel"), Is.Not.Null);
            Assert.That(Readout("Mode"), Is.EqualTo("Камера"));
            Assert.That(Readout("Score"), Is.EqualTo("Счёт 0"));
            Assert.That(Readout("Detach"), Is.EqualTo("Отрыв —"));

            // Drag across a readout. It must still reach the camera.
            var rotation = view.transform.rotation;
            var rect = (RectTransform)GameObject.Find("Diagnostic Pressure").transform;
            Vector2 start = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            Send(2, Phase.Began, start);
            yield return null;
            Send(2, Phase.Moved, start + Vector2.left * (Screen.width * 0.2f));
            yield return null;
            Send(2, Phase.Ended, start);
            yield return null;
            Assert.That(Quaternion.Angle(rotation, view.transform.rotation), Is.Positive);

            var result = scene.Session.Step(3, 0.75f, 0.6f, false);
            yield return null;
            Assert.That(Readout("Pore"), Is.EqualTo("ID 3  Wing"));
            Assert.That(Readout("Pressure"), Is.EqualTo("75%"));
            Assert.That(Readout("Progress"), Is.EqualTo($"{Mathf.RoundToInt(result.Progress * 100)}%"));
            Assert.That(scene.Session.LastStep.Progress, Is.EqualTo(result.Progress));

            // The detachment can be followed by a release before the next render.
            scene.Session.Step(3, 1, 1, false);
            scene.Session.Step(3, 0, 0, true);
            scene.Session.Step(0, 0.5f, 0, false);
            yield return null;
            Assert.That(Readout("Pore"), Is.EqualTo("ID —"));
            Assert.That(Readout("Progress"), Is.EqualTo("0%"));
            Assert.That(Readout("Detach"), Is.EqualTo("Отрыв ID 3"));
            Assert.That(Readout("Score"), Is.EqualTo("Счёт 1"));
            yield return ToggleDiagnostics(4);
            Assert.That(GameObject.Find("Diagnostics Panel"), Is.Null);
            scene.Session.Step(1, 1, 1, false);
            scene.Session.Step(1, 0, 0, true);
            yield return ToggleDiagnostics(5);
            Assert.That(Readout("Detach"), Is.EqualTo("Отрыв ID 1"));
            Assert.That(Readout("Score"), Is.EqualTo("Счёт 2"));
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.That(Readout("FPS"), Does.Match("^[1-9][0-9]* FPS$"));
        }

        [UnityTest]
        public IEnumerator DiagnosticsFitDenseReadoutsInsideSafeArea()
        {
            var input = Object.FindFirstObjectByType<GestureInput>();
            var existing = Object.FindFirstObjectByType<LoopDiagnostics>();
            var others = new LoopState[429];
            for (int i = 0; i < others.Length; i++) others[i] = new LoopState(i + 4);
            var dense = new LoopSession(new LoopState(433), others);
            dense.Step(433, 1, 1, false);
            dense.TryTrackPlug(433, System.Numerics.Vector3.Zero);
            dense.CollectWithTissue(System.Numerics.Vector3.Zero, System.Numerics.Vector3.Zero, .002f);
            var diagnostics = LoopDiagnostics.Attach(input, dense);
            Assert.That(diagnostics, Is.SameAs(existing), "A second panel would keep the old session visible.");
            yield return ToggleDiagnostics(1);
            Assert.That(Readout("Initial"), Is.EqualTo("Старт 430"));
            Assert.That(Readout("Remaining"), Is.EqualTo("Осталось 429"));
            Assert.That(Readout("Pickup"), Is.EqualTo("Подбор ID 433"));
            Assert.That(Readout("Detach"), Is.EqualTo("Отрыв ID 433"));
            Canvas.ForceUpdateCanvases();
            var corners = new Vector3[4];
            ((RectTransform)diagnostics.transform).GetWorldCorners(corners);
            foreach (var corner in corners)
                Assert.That(Screen.safeArea.Contains(RectTransformUtility.WorldToScreenPoint(null, corner)), Is.True);
            foreach (var label in diagnostics.GetComponentsInChildren<Text>())
            {
                Assert.That(label.preferredWidth, Is.LessThanOrEqualTo(label.rectTransform.rect.width + 1), label.name);
                Assert.That(label.raycastTarget, Is.False, label.name);
            }
            // Attach is also available to the face assembly. Keep one open panel across restarts.
            var next = dense.CreateRestarted();
            Assert.That(LoopDiagnostics.Attach(input, next), Is.SameAs(existing));
            Assert.That(Readout("Remaining"), Is.EqualTo("Осталось 430"));
            Assert.That(Readout("Pickup"), Is.EqualTo("Подбор —"));
            Assert.That(Readout("Detach"), Is.EqualTo("Отрыв —"));
            Assert.That(input.GetComponentsInChildren<LoopDiagnostics>(true).Length, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DiagnosticsMatchHiddenEventsAndRestartInTheSameFrame()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var session = scene.Session;
            var point = System.Numerics.Vector3.Zero;
            var messages = new List<string>();
            void Capture(string message, string trace, LogType type)
            {
                if (message.StartsWith("[LoopSession]")) messages.Add(message);
            }
            Application.logMessageReceived += Capture;
            try
            {
                foreach (int id in new[] { 3, 1 })
                {
                    session.Step(id, 1, 1, false);
                    session.TryTrackPlug(id, point);
                }
                var hits = session.CollectWithTissue(point, point, .002f);
                Assert.That(hits.Count, Is.EqualTo(2));
                yield return ToggleDiagnostics(1);
                Assert.That(Readout("Initial"), Is.EqualTo("Старт 3"));
                Assert.That(Readout("Score"), Is.EqualTo("Счёт 2"));
                Assert.That(Readout("Remaining"), Is.EqualTo("Осталось 1"));
                Assert.That(Readout("Loose"), Is.EqualTo("Свободно 0"));
                Assert.That(Readout("Collected"), Is.EqualTo("Собрано 2"));
                Assert.That(Readout("Detach"), Is.EqualTo("Отрыв ID 1"));
                Assert.That(Readout("Pickup"), Is.EqualTo($"Подбор ID {hits[1]}"));
                Assert.That(messages.Count, Is.EqualTo(4));
                yield return ToggleDiagnostics(2);
                yield return new WaitForSecondsRealtime(1.05f);
                yield return ToggleDiagnostics(3);
                Assert.That(Readout("Time"), Is.Not.EqualTo("00:00:00"));
                Assert.That(messages.Count, Is.EqualTo(4), "Opening the panel must not replay the log.");

                session.Step(2, 1, 1, false);
                scene.RestartSession();
                session.TryTrackPlug(2, point);
                session.CollectWithTissue(point, point, .002f);
                yield return null;
                yield return null;
                Assert.That(messages.Count, Is.EqualTo(7));
                Assert.That(messages[4], Does.Contain("event=Detached id=2"));
                Assert.That(messages[5], Does.Contain("event=Completed id=2"));
                Assert.That(messages[6], Does.Contain("t=0ms event=Restarted id=0"));
                Assert.That(messages[6], Does.Contain("initial=3 score=0 remaining=3 loose=0 collected=0"));
                Assert.That(Readout("Time"), Is.EqualTo("00:00:00"));
                Assert.That(Readout("Remaining"), Is.EqualTo("Осталось 3"));
                Assert.That(Readout("Collected"), Is.EqualTo("Собрано 0"));
                Assert.That(Readout("Pickup"), Is.EqualTo("Подбор —"));
                Assert.That(Readout("Detach"), Is.EqualTo("Отрыв —"));
                Assert.That(scene.Session.Journal.Count, Is.EqualTo(1));
            }
            finally { Application.logMessageReceived -= Capture; }
        }

        [UnityTest]
        public IEnumerator DiagnosticsReserveFullProgressForClearedPores()
        {
            var session = Object.FindFirstObjectByType<TestSurfaceView>().Session;
            yield return ToggleDiagnostics(1);
            var partial = session.Step(2, 1, 0.729f, false);
            Assert.That(partial.Progress, Is.GreaterThan(0.995f).And.LessThan(1f));
            session.Step(2, 0, 0, true);
            yield return null;
            Assert.That(Readout("Progress"), Is.EqualTo("99%"));
            Assert.That(Readout("Score"), Is.EqualTo("Счёт 0"));
            Assert.That(Readout("Detach"), Is.EqualTo("Отрыв —"));
            session.Step(2, 1, 0.01f, false);
            yield return null;
            Assert.That(Readout("Progress"), Is.EqualTo("100%"));
            Assert.That(Readout("Detach"), Is.EqualTo("Отрыв ID 2"));
        }

        [UnityTest]
        public IEnumerator DiagnosticsIgnoreCanceledButtonPress()
        {
            var button = ButtonCenter("Diagnostics Toggle");
            Send(1, Phase.Began, button);
            yield return null;
            Send(1, Phase.Canceled, button);
            yield return null;
            Assert.That(GameObject.Find("Diagnostics Panel"), Is.Null);
            yield return ToggleDiagnostics(2);
            Assert.That(GameObject.Find("Diagnostics Panel"), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator ToggleDuringHoldPreservesGestureAndFeedback([ValueSource(nameof(FrameRates))] int fps)
        {
            Assert.That(GameObject.Find("Diagnostics Toggle"), Is.Not.Null, "Missing test diagnostics");
            var previous = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / fps;
                yield return TapToolButton(1);
                var scene = Object.FindFirstObjectByType<TestSurfaceView>();
                int pulses = 0, sounds = 0, haptics = 0, detachedAt = 0;
                scene.Session.SoundRequested += () => sounds++;
                scene.Session.HapticRequested += () => haptics++;
                scene.Session.Stepped += step => { if (step.DetachedThisStep) pulses++; };
                var button = ButtonCenter("Diagnostics Toggle");
                Vector2 tip = view.WorldToScreenPoint(GameObject.Find("Reference 2").transform.position);
                Send(2, Phase.Began, tip);
                for (int frame = 1; frame <= fps * 6 / 5; frame++)
                {
                    if (frame == 3 || frame == 9 || frame == 15) Send(3, Phase.Began, button);
                    if (frame == 4 || frame == 10 || frame == 16) Send(3, Phase.Ended, button);
                    yield return null;
                    if (frame == 6 || frame == 18) Assert.That(Readout("Mode"), Is.EqualTo("Инструмент"));
                    if (frame == 12) Assert.That(GameObject.Find("Diagnostics Panel"), Is.Null);
                    Assert.That(scene.LastStep.PoreId, Is.EqualTo(2), $"Contact lost on frame {frame}");
                    Assert.That(scene.LastStep.Pressure, Is.Positive);
                    if (scene.LastStep.DetachedThisStep) detachedAt = frame;
                }
                Assert.That(detachedAt, Is.EqualTo(fps == 30 ? 28 : 56));
                Assert.That((pulses, sounds, haptics, scene.Session.Score), Is.EqualTo((1, 1, 1, 1)));
                Assert.That(Readout("Detach"), Is.EqualTo("Отрыв ID 2"));
                Assert.That(Readout("Pressure"), Is.EqualTo("100%"));
                Assert.That(Readout("Progress"), Is.EqualTo("100%"));
                Send(2, Phase.Ended, tip);
                yield return null;
                yield return null;
                Assert.That(Readout("Pressure"), Is.EqualTo("0%"));
                Assert.That(Readout("Score"), Is.EqualTo("Счёт 1"));
                TestContext.WriteLine($"{fps} Hz, three toggles, detached at frame {detachedAt}, " +
                                      $"score {scene.Session.Score}, sound {sounds}, haptics {haptics}");
            }
            finally
            {
                Time.captureDeltaTime = previous;
            }
        }

        private static readonly int[] FrameRates = { 30, 60 };

        [UnityTest]
        public IEnumerator AllThreeGuidesDetachIndependentlyAndRepeatIsSilent(
            [ValueSource(nameof(FrameRates))] int fps)
        {
            float previous = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / fps;
                yield return TapToolButton(1);
                var scene = Object.FindFirstObjectByType<TestSurfaceView>();
                var detached = new List<int>();
                int sounds = 0, haptics = 0;
                scene.Session.SoundRequested += () => sounds++;
                scene.Session.HapticRequested += () => haptics++;
                scene.Session.Stepped += step =>
                {
                    if (step.DetachedThisStep) detached.Add(step.PoreId);
                };

                // Cancel a partial Bridge extraction by switching to the camera.
                Vector2 bridge = view.WorldToScreenPoint(GameObject.Find("Reference 1").transform.position);
                Send(2, Phase.Began, bridge);
                for (int frame = 0; frame < fps * 2 / 3; frame++) yield return null;
                float partial = scene.LastStep.Progress;
                Assert.That(partial, Is.InRange(0.01f, 0.99f));
                var bridgePlug = GameObject.Find("Bridge Plug").transform;
                var before = bridgePlug.position;
                var router = scene.GetComponent<GestureInput>().Router;
                router.SetMode(GestureMode.Camera);
                Assert.That(scene.LastStep.Pressure, Is.Zero);
                Assert.That(scene.LastStep.Progress, Is.EqualTo(partial));
                Send(2, Phase.Ended, bridge);
                yield return null;
                Assert.That(sounds + haptics + scene.Session.Score, Is.Zero);
                yield return TapToolButton(3);

                foreach (int id in new[] { 3, 1, 2, 3 })
                {
                    var target = GameObject.Find($"Reference {id}").transform;
                    Vector2 position = view.WorldToScreenPoint(target.position);
                    if (id == 1) Assert.That(bridgePlug.position, Is.EqualTo(before));
                    Send(2, Phase.Began, position);
                    yield return null;
                    Assert.That(scene.LastStep.PoreId, Is.EqualTo(id));
                    if (id == 1)
                        Assert.That(scene.LastStep.Progress, Is.GreaterThanOrEqualTo(partial));
                    for (int frame = 0; frame < fps; frame++) yield return null;
                    Assert.That(scene.LastStep.Progress, Is.EqualTo(1));
                    Send(2, Phase.Ended, position);
                    yield return null;
                    Assert.That(scene.LastStep.Pressure, Is.Zero);
                }
                CollectionAssert.AreEqual(new[] { 3, 1, 2 }, detached);
                Assert.That(scene.Session.Score, Is.EqualTo(3));
                Assert.That(sounds, Is.EqualTo(3));
                Assert.That(haptics, Is.EqualTo(3));
                TestContext.WriteLine($"{fps} Hz, IDs {string.Join(",", detached)}, score {scene.Session.Score}, " +
                                      $"sound {sounds}, haptics {haptics}");
                foreach (string name in new[] { "Bridge Plug", "Tip Plug", "Wing Plug" })
                    Assert.That(GameObject.Find(name), Is.Not.Null, name);
            }
            finally
            {
                Time.captureDeltaTime = previous;
            }
        }

        [UnityTest]
        public IEnumerator LoopMissesBareSkinAndCancelsWhenSecondFingerArrives()
        {
            yield return TapToolButton(1);
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var target = GameObject.Find("Reference 2").transform;
            Vector2 other = view.WorldToScreenPoint(target.position + Vector3.right * 0.007f);
            Vector2 tip = view.WorldToScreenPoint(target.position);
            Send(2, Phase.Began, other);
            yield return null;
            Assert.That(scene.LastStep.PoreId, Is.Zero);
            Assert.That(scene.LastStep.Pressure, Is.Positive);
            Send(2, Phase.Ended, other);
            yield return null;

            Send(3, Phase.Began, tip);
            yield return null;
            Assert.That(scene.LastStep.PoreId, Is.EqualTo(2));
            Assert.That(scene.LastStep.Pressure, Is.Positive);
            Send(4, Phase.Began, other);
            yield return null;
            Assert.That(scene.LastStep.Pressure, Is.Zero);
            Assert.That(scene.LastStep.DetachedThisStep, Is.False);
            Send(4, Phase.Ended, other);
            Send(3, Phase.Moved, tip);
            yield return null;
            Assert.That(scene.LastStep.Pressure, Is.Zero);
            Send(3, Phase.Ended, tip);
            yield return null;
        }

        [UnityTest]
        public IEnumerator MovingOffTipResetsResistanceEvenWhenReturningInTheSameFrame()
        {
            yield return TapToolButton(1);
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var router = scene.GetComponent<GestureInput>().Router;
            var target = GameObject.Find("Reference 2").transform;
            Vector2 tip = view.WorldToScreenPoint(target.position);
            Vector2 bridge = view.WorldToScreenPoint(GameObject.Find("Reference 1").transform.position);
            Vector2 miss = view.WorldToScreenPoint(target.position + Vector3.right * 0.007f);
            float previous = Time.captureDeltaTime;
            try
            {
                foreach (int otherId in new[] { 0, 1 })
                foreach (int fps in new[] { 30, 60 })
                {
                    Time.captureDeltaTime = 1f / fps;
                    yield return null;
                    router.Handle(2, Phase.Began, tip, 0);
                    for (int frame = 0; frame < fps * 2 / 5; frame++) yield return null;
                    Assert.That(scene.LastStep.Pressure, Is.GreaterThan(0.99f));
                    Assert.That(scene.LastStep.Progress, Is.Zero);

                    // Same excursion at 0.410–0.425 s, sampled in one or two updates.
                    router.Handle(2, Phase.Moved, otherId == 1 ? bridge : miss, 0.410);
                    if (fps == 60)
                    {
                        yield return null;
                        Assert.That(scene.LastStep.PoreId, Is.EqualTo(otherId));
                    }
                    router.Handle(2, Phase.Moved, tip, 0.425);
                    for (int frame = 0; frame < fps / 10; frame++) yield return null;
                    Assert.That(scene.LastStep.PoreId, Is.EqualTo(2));
                    Assert.That(scene.LastStep.Progress, Is.Zero, $"Preload carried over at {fps} Hz");
                    router.Handle(2, Phase.Ended, tip, 0.55);
                }
            }
            finally
            {
                Time.captureDeltaTime = previous;
            }
        }

        [UnityTest]
        public IEnumerator PausingImmediatelyAfterExtractionDoesNotRepeatPulse()
        {
            yield return TapToolButton(1);
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            Vector2 tip = view.WorldToScreenPoint(GameObject.Find("Reference 2").transform.position);
            Send(2, Phase.Began, tip);
            float deadline = Time.time + 2;
            while (!scene.LastStep.DetachedThisStep && Time.time < deadline) yield return null;
            Assert.That(scene.LastStep.DetachedThisStep, Is.True);

            var previous = Time.timeScale;
            try
            {
                Time.timeScale = 0;
                yield return null;
                Assert.That(scene.LastStep.DetachedThisStep, Is.False);
                Assert.That(scene.LastStep.Progress, Is.EqualTo(1));
            }
            finally
            {
                Time.timeScale = previous;
            }
            Send(2, Phase.Ended, tip);
            yield return null;
        }

        [UnityTest]
        public IEnumerator FeedbackFollowsOnlyTheBoundSessionWhileEnabled()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var feedback = scene.GetComponent<LoopFeedback>();
            var source = scene.GetComponent<AudioSource>();
            LoopSession NewLoop() => new(new LoopState(2)) { HapticsEnabled = false };

            scene.Session.HapticsEnabled = false;
            scene.Session.Step(2, 1, 1, false);
            Assert.That(source.isPlaying, Is.True, "InputTest must bind the live loop");
            source.Stop();

            var previous = NewLoop();
            feedback.Bind(previous);
            var current = NewLoop();
            feedback.Bind(current);
            previous.Step(2, 1, 1, false);
            Assert.That(source.isPlaying, Is.False, "Unbound loop");
            feedback.enabled = false;
            current.Step(2, 1, 1, false);
            Assert.That(source.isPlaying, Is.False, "Disabled feedback");

            var next = NewLoop();
            feedback.Bind(next);
            feedback.enabled = true;
            Assert.That(source.isPlaying, Is.False, "No delayed pulse on re-enable");
            next.Step(2, 1, 1, false);
            Assert.That(source.isPlaying, Is.True, "Re-enabled feedback");
            yield return null;
        }

        [UnityTest]
        public IEnumerator RecordTipHoldAndCheckFeedback()
        {
            var previous = Time.captureDeltaTime;
            try
            {
                Time.captureDeltaTime = 1f / 60;
                yield return TapToolButton(1);
                var scene = Object.FindFirstObjectByType<TestSurfaceView>();
                Vector2 tip = view.WorldToScreenPoint(GameObject.Find("Reference 2").transform.position);
                int sounds = 0, haptics = 0, pulses = 0;
                scene.Session.SoundRequested += () => sounds++;
                scene.Session.HapticRequested += () => haptics++;
                scene.Session.Stepped += step =>
                {
                    if (step.DetachedThisStep) pulses++;
                };
                var samples = new List<string> { "frame60,poreId,pressure,alignment,released" };
                Send(2, Phase.Began, tip);
                for (int frame = 1; frame <= 72; frame++)
                {
                    yield return null;
                    var step = scene.LastStep;
                    Assert.That(step.PoreId, Is.EqualTo(2));
                    Assert.That(sounds, Is.EqualTo(pulses));
                    Assert.That(haptics, Is.EqualTo(pulses));
                    if (step.DetachedThisStep) TestContext.WriteLine($"Tip detached on frame {frame}");
                    samples.Add(System.FormattableString.Invariant(
                        $"{frame},{step.PoreId},{step.Pressure:R},{scene.Alignment:R},0"));
                }
                Send(2, Phase.Ended, tip);
                yield return null;
                Assert.That(scene.LastStep.Pressure, Is.Zero);
                samples.Add($"73,{scene.LastStep.PoreId},0,0,1");
                TestContext.WriteLine(string.Join("\n", samples));
                Assert.That(scene.GetComponent<AudioSource>(), Is.Not.Null);
                Assert.That(pulses, Is.EqualTo(1));
                Assert.That(scene.Session.Score, Is.EqualTo(1));
                Assert.That(sounds, Is.EqualTo(1));
                Assert.That(haptics, Is.EqualTo(1));
            }
            finally
            {
                Time.captureDeltaTime = previous;
            }
        }

        [UnityTest]
        public IEnumerator StationaryTouchExtractsOnceEvenAfterChangingMode()
        {
            yield return TapToolButton(1);
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var target = GameObject.Find("Reference 2").transform;
            Vector2 tip = view.WorldToScreenPoint(target.position);
            int pulses = 0;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Send(2, Phase.Began, tip);
                float until = Time.time + 1.5f;
                do
                {
                    yield return null;
                    if (scene.LastStep.DetachedThisStep) pulses++;
                } while (Time.time < until);
                Assert.That(scene.LastStep.Progress, Is.EqualTo(1));
                Assert.That(pulses, Is.EqualTo(1));
                Send(3, Phase.Began, ButtonCenter("Camera Mode"));
                yield return null;
                Assert.That(scene.LastStep.Pressure, Is.Zero);
                Send(2, Phase.Ended, tip);
                Send(3, Phase.Ended, ButtonCenter("Camera Mode"));
                yield return null;
                yield return TapToolButton(4);
            }
        }

        [UnityTest]
        public IEnumerator DragOrbitsAndDoubleTapCentersTheHitPoint()
        {
            var initial = view.transform.rotation;
            var end = center + Vector2.right * Screen.width * 0.2f;
            Send(1, Phase.Began, center);
            yield return null;
            Send(1, Phase.Moved, end);
            yield return null;
            Send(1, Phase.Ended, end);
            yield return null;
            Assert.That(Quaternion.Angle(initial, view.transform.rotation), Is.GreaterThan(1f));
            var target = center + Vector2.right * Screen.height * 0.06f;
            Assert.That(Physics.Raycast(view.ScreenPointToRay(target), out var hit), Is.True);
            // Fast pairs can arrive between two Update calls.
            Send(2, Phase.Began, target);
            Send(2, Phase.Ended, target);
            Send(3, Phase.Began, target);
            Send(3, Phase.Ended, target);
            yield return null;
            var projected = (Vector2)view.WorldToScreenPoint(hit.point);
            Assert.That(Vector2.Distance(projected, center), Is.LessThan(1f));
        }
    }
}
