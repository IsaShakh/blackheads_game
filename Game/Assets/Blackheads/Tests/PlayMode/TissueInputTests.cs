using System.Collections;
using System.IO;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public class TissueInputTests : TouchInputFixture
    {
        private static readonly int[] FrameRates = { 30, 60 };
        private float previousDelta;

        [SetUp]
        public void SetFrameTime()
        {
            previousDelta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60;
        }

        [TearDown]
        public void RestoreFrameTime() => Time.captureDeltaTime = previousDelta;

        private Vector2 ScreenPoint(string name) =>
            view.WorldToScreenPoint(GameObject.Find(name).transform.position);

        private IEnumerator Extract(LoopSession session, int id)
        {
            var pore = ScreenPoint($"Reference {id}");
            Send(2, Phase.Began, pore);
            for (int i = 0; i < 120 && session.GetPlugState(id) != PlugState.Loose; i++)
                yield return null;
            Send(2, Phase.Ended, pore);
            yield return null;
            Assert.That(session.GetPlugState(id), Is.EqualTo(PlugState.Loose), $"Pore {id}");
        }

        private static AudioSource Rustle(TestSurfaceView scene)
        {
            var source = scene.transform.Find("Tissue Rustle")?.GetComponent<AudioSource>();
            Assert.That(source, Is.Not.Null, "The tissue needs its own audio source");
            Assert.That(source, Is.Not.SameAs(scene.GetComponent<AudioSource>()));
            return source;
        }

        [UnityTest]
        public IEnumerator CalibrationUsesSupportOnSphereInsteadOfRaisedPlugCenter()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            yield return TapToolButton(1);
            yield return Extract(scene.Session, 2);
            Assert.That(scene.Session.TryGetLoosePosition(2, out var stored), Is.True);
            var sphere = GameObject.Find("Test Surface").GetComponent<SphereCollider>();
            var plug = GameObject.Find("Tip Plug").transform;
            var support = sphere.ClosestPoint(plug.position);
            var actual = sphere.transform.position +
                sphere.transform.TransformDirection(new Vector3(stored.X, stored.Y, stored.Z));
            Assert.That(Vector3.Distance(actual, support), Is.LessThan(.00001f));
        }

        [UnityTest]
        public IEnumerator CalibrationOutlineMatchesDistanceAndPickup(
            [ValueSource(nameof(RadiiMm))] float mm)
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
#if UNITY_EDITOR
            using var settings = new UnityEditor.SerializedObject(scene);
            var radius = settings.FindProperty("tissueRadiusMm");
            Assert.That(radius, Is.Not.Null, "InputTest needs an adjustable pickup radius");
            Assert.That(radius.floatValue, Is.EqualTo(4f));
            radius.floatValue = mm;
            settings.ApplyModifiedPropertiesWithoutUndo();
#endif
            var sphere = GameObject.Find("Test Surface").GetComponent<SphereCollider>();
            var ray = view.ScreenPointToRay(center);
            Assert.That(sphere.Raycast(ray, out var hit, view.farClipPlane), Is.True);
            var session = scene.Session;
            // Place test supports 0.1 mm to either side of the selected perimeter.
            for (int id = 1; id <= 2; id++)
            {
                Assert.That(session.Step(id, 1, 1, false).DetachedThisStep, Is.True);
                float chord = (mm + (id == 1 ? -.1f : .1f)) * .001f;
                float r = sphere.bounds.extents.x;
                float angle = 2 * Mathf.Asin(chord / (2 * r)) * Mathf.Rad2Deg;
                Vector3 local = sphere.transform.InverseTransformDirection(
                    Quaternion.AngleAxis(angle, Vector3.up) * hit.normal * r);
                Assert.That(session.TryTrackPlug(id, new(local.x, local.y, local.z)), Is.True);
            }

            yield return TapToolButton(1);
            yield return TapButton(2, "Tissue Tool");
            Send(3, Phase.Began, center);
            yield return null;
            var outline = GameObject.Find("Tissue Outline").GetComponent<MeshFilter>();
            Assert.That(outline, Is.Not.Null, "Use a closed band with a front face around the entire circle");
            var mesh = outline.sharedMesh;
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            Assert.That(vertices.Length, Is.GreaterThanOrEqualTo(64));
            Assert.That(triangles.Length, Is.EqualTo(vertices.Length * 3));
            Vector3 World(int i) => outline.transform.TransformPoint(vertices[i]);
            for (int i = 0; i < vertices.Length; i += 2)
            {
                var edge = (World(i) + World(i + 1)) * .5f;
                Assert.That(Vector3.Distance(hit.point, edge) * 1000, Is.EqualTo(mm).Within(.01f));
                Assert.That(Vector3.Distance(sphere.bounds.center, edge),
                    Is.EqualTo(sphere.bounds.extents.x).Within(.00006f));
            }
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var a = World(triangles[i]);
                var normal = Vector3.Cross(World(triangles[i + 1]) - a, World(triangles[i + 2]) - a);
                Assert.That(Vector3.Dot(normal, hit.normal), Is.Positive, $"Back-facing triangle {i / 3}");
            }
            Assert.That(session.GetPlugState(1), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
            Send(3, Phase.Ended, center);
            yield return null;
            Assert.That(GameObject.Find("Tissue Outline"), Is.Null);
        }

#if UNITY_EDITOR
        private static readonly float[] RadiiMm = { 2, 4, 4.5f };

        [UnityTest]
        public IEnumerator CalibrationChangesOnlyOnTheNextTouch()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            using var settings = new UnityEditor.SerializedObject(scene);
            var radius = settings.FindProperty("tissueRadiusMm");
            radius.floatValue = 2;
            settings.ApplyModifiedPropertiesWithoutUndo();
            var surface = GameObject.Find("Test Surface").GetComponent<SphereCollider>();
            var support = surface.ClosestPoint(new Vector3(.003f, 0, -.045f));
            var session = scene.Session;
            session.Step(2, 1, 1, false);
            Assert.That(session.TryTrackPlug(2, new(support.x, support.y, support.z)), Is.True);
            yield return TapToolButton(1);
            yield return TapButton(2, "Tissue Tool");
            Send(3, Phase.Began, center);
            yield return null;
            radius.floatValue = 4.5f;
            settings.ApplyModifiedPropertiesWithoutUndo();
            Send(3, Phase.Ended, center + Vector2.up);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
            Send(4, Phase.Began, center);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Send(4, Phase.Ended, center);
            yield return null;
        }
#else
        private static readonly float[] RadiiMm = { 4 };
#endif

        [UnityTest]
        public IEnumerator TissueRustleFollowsSpeedAndFadesWhileHeld(
            [ValueSource(nameof(FrameRates))] int fps)
        {
            Time.captureDeltaTime = 1f / fps;
            var rustle = Rustle(Object.FindFirstObjectByType<TestSurfaceView>());
            yield return TapToolButton(1);
            yield return TapButton(2, "Tissue Tool");
            Send(3, Phase.Began, center);
            yield return null;
            Assert.That(rustle.isPlaying, Is.False, "Touch without motion");

            // Project a slow stroke, then a faster return over the central part of the sphere.
            Vector2 At(float meters) => view.WorldToScreenPoint(new Vector3(meters, 0, -0.045f));
            float first = 0;
            for (int i = 1; i <= fps / 5; i++)
            {
                Send(3, Phase.Moved, At(0.020f * i / fps));
                yield return null;
                if (i == 1) first = rustle.volume;
            }
            float slow = rustle.volume;
            Assert.That(rustle.isPlaying && rustle.loop && !rustle.mute, Is.True);
            Assert.That(first, Is.GreaterThan(0).And.LessThan(slow), "Soft attack");
            for (int i = 1; i <= fps / 5; i++)
            {
                Send(3, Phase.Moved, At(0.004f - 0.100f * i / fps));
                yield return null;
            }
            float fast = rustle.volume;
            Assert.That(fast, Is.GreaterThan(2 * slow));
            yield return null;
            Assert.That(rustle.volume, Is.GreaterThan(0).And.LessThan(fast), "Soft release");
            for (int i = 0; i < fps / 3; i++) yield return null;
            Assert.That(rustle.volume, Is.Zero);
            Assert.That(rustle.isPlaying, Is.False, "Stopped finger must release the audio voice");
            Send(3, Phase.Ended, At(-0.016f));
            yield return null;
            TestContext.WriteLine($"{fps} fps, first {first:F3}, slow {slow:F3}, fast {fast:F3}");
        }

        [UnityTest]
        public IEnumerator TissueRustleHasAudibleMonoSamplesWithoutClipping()
        {
            var rustle = Rustle(Object.FindFirstObjectByType<TestSurfaceView>());
            Assert.That(rustle.playOnAwake, Is.False);
            Assert.That(rustle.isPlaying, Is.False);
            var clip = rustle.clip;
            Assert.That(clip, Is.Not.Null);
            Assert.That(clip.channels, Is.EqualTo(1));
            var samples = new float[clip.samples];
            Assert.That(clip.GetData(samples, 0), Is.True);
            float peak = 0, power = 0;
            foreach (float value in samples)
            {
                peak = Mathf.Max(peak, Mathf.Abs(value));
                power += value * value;
            }
            Assert.That(peak, Is.LessThan(1));
            Assert.That(Mathf.Sqrt(power / samples.Length), Is.GreaterThan(0.03f));
            yield return null;
        }

        [UnityTest]
        public IEnumerator TissueRustleUsesContactTravelAndRespectsSoundSetting()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var rustle = Rustle(scene);
            var session = scene.Session;
            session.HapticsEnabled = false;
            yield return TapToolButton(1);
            yield return TapButton(2, "Tissue Tool");
            var tip = ScreenPoint("Reference 2");
            Send(3, Phase.Began, center);
            yield return null;
            // Out and back within one frame has zero displacement but non-zero travel.
            Send(3, Phase.Moved, tip);
            Send(3, Phase.Moved, center);
            yield return null;
            Assert.That(rustle.isPlaying, Is.True);
            session.SoundEnabled = false;
            Send(3, Phase.Moved, tip);
            yield return null;
            Assert.That(rustle.isPlaying, Is.False);
            Assert.That(rustle.volume, Is.Zero);
            session.SoundEnabled = true;
            yield return null;
            Assert.That(rustle.isPlaying, Is.False, "No replay of muted travel");
            Send(3, Phase.Moved, Vector2.zero);
            Send(3, Phase.Moved, center);
            yield return null;
            Assert.That(rustle.isPlaying, Is.False, "Re-entry starts at zero distance");
            Send(3, Phase.Ended, tip);
            yield return null;
            Assert.That(rustle.isPlaying, Is.True, "Final movement only on release");
            Assert.That(session.HapticsEnabled, Is.False);
        }

        private static readonly string[] Interruptions =
            { "Miss", "Cancel", "Release", "Loop Tool", "Camera Mode", "Disable", "Focus", "Pause" };

        [UnityTest]
        public IEnumerator TissueRustleStopsAfterInterruption([ValueSource(nameof(Interruptions))] string kind)
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var rustle = Rustle(scene);
            yield return TapToolButton(1);
            yield return TapButton(2, "Tissue Tool");
            var tip = ScreenPoint("Reference 2");
            Send(3, Phase.Began, center);
            yield return null;
            Send(3, Phase.Moved, tip);
            yield return null;
            float moving = rustle.volume;
            Assert.That(moving, Is.Positive);
            // Do not play an extra attack from travel queued just before contact was lost.
            if (kind == "Miss" || kind == "Cancel" || kind == "Loop Tool" || kind == "Camera Mode")
                Send(3, Phase.Moved, center);
            switch (kind)
            {
                case "Miss": Send(3, Phase.Moved, Vector2.zero); break;
                case "Cancel": Send(3, Phase.Canceled, tip); break;
                case "Release": Send(3, Phase.Ended, tip); break;
                case "Loop Tool":
                case "Camera Mode": Send(4, Phase.Began, ButtonCenter(kind)); break;
                case "Disable": scene.enabled = false; break;
                case "Focus": scene.SendMessage("OnApplicationFocus", false); break;
                case "Pause": scene.SendMessage("OnApplicationPause", true); break;
            }

            // A suspended or disabled view may not receive another Update.
            if (kind == "Disable" || kind == "Focus" || kind == "Pause")
                Assert.That(rustle.isPlaying, Is.False, kind);
            yield return null;
            Assert.That(rustle.volume, Is.LessThan(moving), kind);
            if (kind == "Loop Tool" || kind == "Camera Mode")
            {
                Send(4, Phase.Ended, ButtonCenter(kind));
                Send(3, Phase.Ended, center);
            }
            for (int i = 0; i < 18; i++) yield return null;
            Assert.That(rustle.volume, Is.Zero, kind);
            Assert.That(rustle.isPlaying, Is.False, kind);
            if (kind == "Disable") scene.enabled = true;
            if (kind == "Focus") scene.SendMessage("OnApplicationFocus", true);
            if (kind == "Pause") scene.SendMessage("OnApplicationPause", false);
            yield return null;
            Assert.That(rustle.isPlaying, Is.False, "No delayed restart");
        }

        [UnityTest]
        public IEnumerator ReenablingDiagnosticsCannotStartASecondRunForTheSameSession()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var diagnostics = Object.FindFirstObjectByType<LoopDiagnostics>();
            int previous = Application.targetFrameRate;
            int target = previous == 60 ? 30 : 60;
            diagnostics.PerformanceConfig = "{\"targetFps\":" + target + "}";
            try
            {
                scene.RestartSession();
                Assert.That(Application.targetFrameRate, Is.EqualTo(target));
                yield return TapToolButton(1);
                yield return Extract(scene.Session, 2);
                diagnostics.enabled = false;
                Assert.That(Application.targetFrameRate, Is.EqualTo(previous));
                diagnostics.enabled = true;
                Assert.That(Application.targetFrameRate, Is.EqualTo(previous));
                diagnostics.enabled = false;
                scene.RestartSession();
                Assert.That((scene.Session.Score, scene.Session.CollectedCount), Is.EqualTo((0, 0)));
                Assert.That(Application.targetFrameRate, Is.EqualTo(previous));
                diagnostics.enabled = true;
                Assert.That(Application.targetFrameRate, Is.EqualTo(target));
                diagnostics.SendMessage("OnApplicationPause", true);
                diagnostics.enabled = false;
                diagnostics.enabled = true;
                Assert.That(Application.targetFrameRate, Is.EqualTo(previous));
            }
            finally
            {
                diagnostics.enabled = false;
                Application.targetFrameRate = previous;
            }
        }

        [UnityTest]
        public IEnumerator PerformanceReportTracksTipAndPickupInInputTest(
            [ValueSource(nameof(FrameRates))] int fps)
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var run = PerformanceRun.Start(scene.Session, "{\"targetFps\":" + fps +
                ",\"gitSha\":\"simulated\"}", Application.temporaryCachePath);
            Assert.That(run, Is.Not.Null);
            try
            {
                run.Sample(0, 0);
                yield return TapToolButton(1);
                yield return Extract(scene.Session, 2);
                yield return TapButton(3, "Tissue Tool");
                Send(4, Phase.Began, ScreenPoint("Reference 2"));
                yield return null;
                var tip = ScreenPoint("Tip Plug");
                Send(4, Phase.Moved, tip);
                yield return null;
                Send(4, Phase.Ended, tip);
                yield return null;
                Assert.That(scene.Session.CollectedCount, Is.EqualTo(1));
                // Feed a repeatable ten-minute clock without waiting on the test machine.
                for (int i = 1; i <= 600 * fps; i++) run.Sample((double)i / fps, 0);
                var rows = File.ReadAllLines(run.FilePath);
                Assert.That(rows.Length, Is.EqualTo(3));
                foreach (var row in rows[1..])
                    Assert.That(row, Does.Contain($",NA,NA,NA,{fps},3,NA,1,1,simulated,"));
                Assert.That(rows[1], Does.StartWith($"first,{60 * fps},{fps}.000,"));
                Assert.That(rows[2], Does.StartWith($"last,{60 * fps},{fps}.000,"));
                Assert.That(File.ReadAllLines(run.IntervalsPath), Has.Length.EqualTo(1));
                Assert.That(rows[1], Does.EndWith(",0"));
                Assert.That(rows[2], Does.EndWith(",0"));
                Debug.Log("[Simulated performance]\n" + File.ReadAllText(run.FilePath));
            }
            finally
            {
                run.Stop();
                if (File.Exists(run.FilePath)) File.Delete(run.FilePath);
                if (File.Exists(run.IntervalsPath)) File.Delete(run.IntervalsPath);
            }
        }

        [UnityTest]
        public IEnumerator TissueRustleDoesNotReplayThePopOnPickup()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var rustle = Rustle(scene);
            var pop = scene.GetComponent<AudioSource>();
            int pops = 0;
            scene.Session.SoundRequested += () => pops++;
            yield return TapToolButton(1);
            yield return Extract(scene.Session, 2);
            Assert.That(rustle.isPlaying, Is.False);
            pop.Stop();
            yield return TapButton(3, "Tissue Tool");
            Send(4, Phase.Began, ScreenPoint("Reference 2"));
            yield return null;
            Send(4, Phase.Moved, ScreenPoint("Tip Plug"));
            yield return null;
            Assert.That(scene.Session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That(rustle.isPlaying, Is.True);
            Assert.That(pop.isPlaying, Is.False);
            Assert.That((pops, scene.Session.Score), Is.EqualTo((1, 1)));
        }

        [UnityTest]
        public IEnumerator LastPickupThenRestartRestoresGuidesAndReconnectsInput(
            [ValueSource(nameof(FrameRates))] int fps)
        {
            Time.captureDeltaTime = 1f / fps;
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var session = scene.Session;
            int last = 0, completions = 0;
            session.Completed += id => { last = id; completions++; };
            var tip = GameObject.Find("Reference 2").transform;
            var initialScale = tip.localScale;
            yield return TapToolButton(1);
            yield return Extract(session, 1);
            yield return Extract(session, 3);
            Assert.That(completions, Is.Zero);
            yield return Extract(session, 2);
            Assert.That((last, completions), Is.EqualTo((2, 1)));
            yield return TapButton(3, "Tissue Tool");
            var end = ScreenPoint("Tip Plug");
            Send(4, Phase.Began, ScreenPoint("Reference 2"));
            yield return null;
            Send(4, Phase.Moved, end);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That((session.Score, completions), Is.EqualTo((3, 1)));

            scene.RestartSession();
            Send(4, Phase.Moved, center);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Assert.That(Rustle(scene).isPlaying, Is.False);
            Send(4, Phase.Ended, center);
            yield return null;
            Assert.That(scene.Session, Is.Not.SameAs(session));
            Assert.That(scene.Session.RemainingCount, Is.EqualTo(3));
            Assert.That(tip.localScale, Is.EqualTo(initialScale));
            foreach (var name in new[] { "Bridge Plug", "Tip Plug", "Wing Plug" })
                Assert.That(GameObject.Find(name), Is.Null, name);
            yield return TapButton(5, "Diagnostics Toggle");
            string Readout(string name) => GameObject.Find("Diagnostic " + name).GetComponent<Text>().text;
            Assert.That(Readout("Score"), Is.EqualTo("Счёт 0"));
            Assert.That(Readout("Detach"), Is.EqualTo("Отрыв —"));
            yield return TapButton(6, "Loop Tool");
            yield return Extract(scene.Session, 2);
            Assert.That(Readout("Score"), Is.EqualTo("Счёт 1"));
            Assert.That(Readout("Detach"), Is.EqualTo("Отрыв ID 2"));
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That(GameObject.Find("Tip Plug"), Is.Not.Null);
        }

        [UnityTest]
        public IEnumerator DiagnosticsTogglesLeaveTissueStrokeAndFeedbackIntact(
            [ValueSource(nameof(FrameRates))] int fps)
        {
            Time.captureDeltaTime = 1f / fps;
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var session = scene.Session;
            int sounds = 0, haptics = 0;
            session.SoundRequested += () => sounds++;
            session.HapticRequested += () => haptics++;
            yield return TapToolButton(1);
            yield return Extract(session, 2);
            yield return TapButton(3, "Tissue Tool");
            var tip = ScreenPoint("Tip Plug");
            Send(4, Phase.Began, ScreenPoint("Reference 2"));
            yield return null;
            yield return TapButton(5, "Diagnostics Toggle");
            string Readout(string name) => GameObject.Find("Diagnostic " + name).GetComponent<Text>().text;
            Assert.That(Readout("Loose"), Is.EqualTo("Свободно 1"));
            yield return TapButton(6, "Diagnostics Toggle");
            Assert.That(GameObject.Find("Tissue Outline"), Is.Not.Null);
            Send(4, Phase.Moved, tip);
            yield return null;
            Assert.That(Rustle(scene).isPlaying, Is.True);
            Send(4, Phase.Ended, tip);
            yield return null;
            yield return TapButton(7, "Diagnostics Toggle");
            Assert.That(Readout("Pickup"), Is.EqualTo("Подбор ID 2"));
            Assert.That(Readout("Loose"), Is.EqualTo("Свободно 0"));
            Assert.That(Readout("Collected"), Is.EqualTo("Собрано 1"));
            Assert.That((session.Score, sounds, haptics), Is.EqualTo((1, 1, 1)));
            Assert.That(session.Journal.Count, Is.EqualTo(3));
        }

        [UnityTest]
        public IEnumerator CompletionCanSwitchToTissueBeforeLastFingerLifts()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var router = scene.GetComponent<GestureInput>().Router;
            var session = scene.Session;
            session.Completed += _ => router.SelectTool(ToolKind.Tissue);
            yield return TapToolButton(1);
            yield return Extract(session, 1);
            yield return Extract(session, 3);
            yield return Extract(session, 2);
            Assert.That(router.SelectedTool, Is.EqualTo(ToolKind.Tissue));
            Assert.That(session.TryGetLoosePosition(2, out _), Is.True);
            var tip = ScreenPoint("Tip Plug");
            Send(3, Phase.Began, tip);
            yield return null;
            Send(3, Phase.Ended, tip);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.Score, Is.EqualTo(3));
        }

        [UnityTest]
        public IEnumerator RestartDuringPressureIgnoresRemainderOfOldTouch()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            yield return TapToolButton(1);
            var point = ScreenPoint("Reference 2");
            Send(2, Phase.Began, point);
            for (int i = 0; i < 40; i++) yield return null;
            Assert.That(scene.Session.GetPlugState(2), Is.EqualTo(PlugState.PartiallyExtracted));
            scene.RestartSession();
            Send(2, Phase.Moved, point + Vector2.right);
            for (int i = 0; i < 60; i++) yield return null;
            Send(2, Phase.Ended, point);
            yield return null;
            Assert.That(scene.LastStep, Is.EqualTo(default(LoopResult)));
            Assert.That(GameObject.Find("Tip Plug"), Is.Null);
            Assert.That(GameObject.Find("Loop Rim"), Is.Null);
            yield return Extract(scene.Session, 2);
        }

        [UnityTest]
        public IEnumerator FastTissueStrokeCollectsTwoLoosePlugsAndLeavesWing(
            [ValueSource(nameof(FrameRates))] int fps)
        {
            Time.captureDeltaTime = 1f / fps;
            var session = Object.FindFirstObjectByType<TestSurfaceView>().Session;
            int sounds = 0, haptics = 0;
            session.SoundRequested += () => sounds++;
            session.HapticRequested += () => haptics++;
            yield return TapToolButton(1);
            for (int id = 1; id <= 3; id++) yield return Extract(session, id);
            yield return TapButton(3, "Tissue Tool");

            // Both plugs are between events, well outside the two endpoint footprints.
            var bridge = ScreenPoint("Bridge Plug");
            var tip = ScreenPoint("Tip Plug");
            var wing = ScreenPoint("Wing Plug");
            var margin = (tip - bridge) * 0.45f;
            var start = bridge - margin;
            var end = tip + margin;
            int steps = 0;
            session.Stepped += _ => steps++;
            Send(4, Phase.Began, start);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Assert.That(session.GetPlugState(1), Is.EqualTo(PlugState.Loose));
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
            Send(4, Phase.Moved, end);
            yield return null;
            Assert.That(session.GetPlugState(1), Is.EqualTo(PlugState.OnTissue), "Bridge");
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue), "Tip");
            Assert.That(GameObject.Find("Bridge Plug"), Is.Null);
            Assert.That(GameObject.Find("Tip Plug"), Is.Null);
            Send(4, Phase.Moved, start);
            Send(4, Phase.Ended, start);
            yield return null;
            Assert.That(session.GetPlugState(3), Is.EqualTo(PlugState.Loose));
            Assert.That(GameObject.Find("Wing Plug"), Is.Not.Null);
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);

            // A fresh, stationary contact can still pick up the neighbour.
            Send(5, Phase.Began, wing);
            yield return null;
            Assert.That(session.GetPlugState(3), Is.EqualTo(PlugState.OnTissue));
            Assert.That(GameObject.Find("Wing Plug"), Is.Null);
            Send(5, Phase.Ended, wing);
            yield return null;
            Assert.That((session.Score, sounds, haptics, steps), Is.EqualTo((3, 3, 3, 0)));
        }

        [UnityTest]
        public IEnumerator TissueDoesNotBridgeReleaseCancellationOrMiss()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            var session = scene.Session;
            yield return TapToolButton(1);
            yield return Extract(session, 2);
            yield return TapButton(3, "Tissue Tool");

            var left = ScreenPoint("Reference 2");
            var plug = ScreenPoint("Tip Plug");
            var right = plug + (plug - left);
            Send(4, Phase.Began, left);
            Send(4, Phase.Ended, left);
            Send(5, Phase.Began, right);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Separate touches");

            Send(5, Phase.Canceled, left);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Send(6, Phase.Began, left);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Cancellation");
            Send(6, Phase.Moved, Vector2.zero);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Send(6, Phase.Moved, right);
            yield return null;
            Assert.That(GameObject.Find("Contact Marker"), Is.Not.Null);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Lost surface contact");
            scene.enabled = false;
            scene.enabled = true;
            Send(6, Phase.Moved, left);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Disabled view");

            // The same two points connected without interruption must collect the plug.
            Send(6, Phase.Moved, right);
            Send(6, Phase.Ended, right);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.Score, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator TissueFollowsTurnsAndMissesWithinOneFrame()
        {
            var session = Object.FindFirstObjectByType<TestSurfaceView>().Session;
            yield return TapToolButton(1);
            yield return Extract(session, 2);
            yield return TapButton(3, "Tissue Tool");
            var left = ScreenPoint("Reference 2");
            var plug = ScreenPoint("Tip Plug");
            var right = plug + (plug - left);
            Send(4, Phase.Began, left);
            yield return null;

            // Each pair of moves arrives before Update. Joining just the frame endpoints would hit Tip.
            var router = Object.FindFirstObjectByType<GestureInput>().Router;
            int moves = 0;
            router.ToolContact += (_, phase, _) => { if (phase == Phase.Moved) moves++; };
            Send(4, Phase.Moved, plug + Vector2.up * (right.x - left.x));
            Send(4, Phase.Moved, right);
            yield return null;
            Assert.That(moves, Is.EqualTo(2), "Both touch samples must reach ToolContact");
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Bent stroke");
            Send(4, Phase.Moved, Vector2.zero);
            Send(4, Phase.Moved, left);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose), "Miss between samples");
            Send(4, Phase.Moved, right);
            Send(4, Phase.Ended, right);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
        }

        [UnityTest]
        public IEnumerator InputTestRestoresEventMergingOnDisable()
        {
            var scene = Object.FindFirstObjectByType<TestSurfaceView>();
            scene.enabled = false;
            var settings = InputSystem.settings;
            bool previous = settings.disableRedundantEventsMerging;
            try
            {
                foreach (bool disabled in new[] { false, true })
                {
                    settings.disableRedundantEventsMerging = disabled;
                    scene.enabled = true;
                    Assert.That(settings.disableRedundantEventsMerging, Is.True);
                    scene.enabled = false;
                    Assert.That(settings.disableRedundantEventsMerging, Is.EqualTo(disabled));
                }
            }
            finally
            {
                scene.enabled = false;
                settings.disableRedundantEventsMerging = previous;
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator TissueUsesFinalPositionEvenWithoutAMoveEvent()
        {
            var session = Object.FindFirstObjectByType<TestSurfaceView>().Session;
            yield return TapToolButton(1);
            yield return Extract(session, 2);
            yield return TapButton(3, "Tissue Tool");
            var left = ScreenPoint("Reference 2");
            var plug = ScreenPoint("Tip Plug");
            Send(4, Phase.Began, left);
            Send(4, Phase.Ended, plug + (plug - left));
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That(GameObject.Find("Contact Marker"), Is.Null);
            Assert.That(session.Score, Is.EqualTo(1));
        }
    }
}
