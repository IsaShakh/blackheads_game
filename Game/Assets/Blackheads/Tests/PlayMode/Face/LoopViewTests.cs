#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Blackheads.Face;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public class LoopViewTests
    {
        LoopView loop;
        GestureRouter router;
        const float Dt = 1f / 60;

        [UnitySetUp]
        public IEnumerator Load()
        {
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            router = Object.FindFirstObjectByType<GestureInput>().Router;
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
            Physics.SyncTransforms();
        }

        void Aim(int id, int angle)
        {
            Vector3 center = loop.Pore(id).Target.Position;
            loop.Frame(center, angle, LoopView.CloseWidth);
            router.SetMode(GestureMode.Tool);
            router.Handle(-1, Phase.Began, loop.Camera.WorldToScreenPoint(center), 0);
            Assert.That(loop.SelectedId, Is.EqualTo(id), $"ID {id}, {angle} degrees");
            Assert.IsTrue(loop.LoopVisible);
        }

        [Test]
        public void RimContactsTheOriginalColliderAtAllNineViews()
        {
            var collider = loop.GetComponentInChildren<MeshCollider>();
            Assert.AreSame(collider.GetComponent<MeshFilter>().sharedMesh, collider.sharedMesh);
            Assert.IsFalse(collider.GetComponent<MeshRenderer>().enabled);
            Assert.AreEqual(1, Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None).Length);
            float maxGap = 0;
            for (int id = 1; id <= 3; id++)
            foreach (int angle in new[] { 0, 45, 60 })
            {
                Aim(id, angle);
                var axis = loop.Pore(id).Target.Normal;
                var mesh = loop.Rim.Mesh;
                var vertices = mesh.vertices;
                var uv = mesh.uv2;
                Assert.AreEqual(96, loop.Rim.Contacts.Length);
                for (int i = 0; i < loop.Rim.Contacts.Length; ++i)
                {
                    var p = loop.Rim.Contacts[i];
                    var ray = new Ray(p + axis * .003f, -axis);
                    Assert.IsTrue(collider.Raycast(ray, out var hit, .006f));
                    int bottom = i * 16 + 12;
                    Assert.That(Vector2.Distance(uv[bottom], p), Is.LessThan(1e-7f));
                    maxGap = Mathf.Max(maxGap, Vector3.Distance(hit.point, vertices[bottom]));
                }
                router.Handle(-1, Phase.Ended, Vector2.zero, 1);
            }
            Debug.Log($"Rim: 864 contact samples, max rest gap {maxGap * 1000:G4} mm");
            Assert.That(maxGap, Is.LessThan(.000001f));
        }

        [TestCase(1, 45)]
        [TestCase(2, 60)]
        [TestCase(3, 0)]
        public void RootStaysInsideUntilEventThenWallClosesOnce(int id, int angle)
        {
            Aim(id, angle);
            var active = loop.Pore(id);
            var t = active.Target;
            var mesh = t.Plug.GetComponent<MeshFilter>().sharedMesh;
            var renderer = t.Plug.GetComponent<MeshRenderer>();
            int frame = 0;
            while (frame < 75 && !active.Detached)
            {
                frame++;
                loop.Tick(Dt);
                if (active.Detached) break;
                Assert.That(mesh.vertices.Min(p => Vector3.Dot(p - t.Position, t.Normal)), Is.LessThan(0));
                if (frame == 54) Assert.That(active.WallDepthMm, Is.GreaterThan(active.LengthMm * .9f));
            }
            Assert.That(loop.Session.LastStep.DetachedThisStep, Is.True);
            Assert.AreEqual(56, frame);
            Assert.IsTrue(renderer.enabled);
            for (int i = 0; i < 16; ++i) loop.Tick(Dt);
            Assert.IsTrue(renderer.enabled, "The original plug must survive the old hide phase");
            var landing = t.Plug.localToWorldMatrix;
            Assert.That(Vector3.Distance(landing.MultiplyPoint3x4(mesh.bounds.center),t.Position),
                Is.InRange(.0005f,.002f));
            Assert.That(active.Recovery, Is.Zero);
            Assert.That(loop.Pressure, Is.EqualTo(1));
            router.Handle(-1, Phase.Ended, Vector2.zero, 1.2);
            Assert.IsFalse(loop.LoopVisible);
            loop.Tick(.08f);
            Assert.That(loop.Pressure, Is.EqualTo(.5f).Within(.0001f));
            loop.Tick(.09f);
            Assert.That(loop.Pressure, Is.Zero);
            Assert.That(active.Opening, Is.EqualTo(1));
            Assert.That(active.Recovery, Is.Zero);
            loop.Tick(.8f);
            Assert.That(active.Recovery, Is.InRange(.1f, .9f));
            loop.Tick(1.2f);
            Assert.That(active.WallDepthMm, Is.Zero);
            Aim(id, angle);
            for (int i = 0; i < 80; ++i) loop.Tick(Dt);
            Assert.That(loop.Session.Score, Is.EqualTo(1));
            Assert.IsTrue(renderer.enabled);
            Assert.AreEqual(landing,t.Plug.localToWorldMatrix);
            Assert.AreSame(mesh,t.Plug.GetComponent<MeshFilter>().sharedMesh);
            for (int other = 1; other <= 3; ++other)
                if (other != id) Assert.That(loop.Pore(other).Phase, Is.Zero);
        }

        [TestCase(1, 30), TestCase(1, 60)]
        [TestCase(2, 30), TestCase(2, 60)]
        [TestCase(3, 30), TestCase(3, 60)]
        public void CapRisesAsTheRimPressesDown(int id, int fps)
        {
            Aim(id, 60);
            var target = loop.Pore(id).Target;
            var plug = target.Plug.GetComponent<MeshFilter>().sharedMesh;
            var wire = loop.GetComponentsInChildren<MeshFilter>().Single(f => f.sharedMesh == loop.Rim.Mesh)
                .GetComponent<MeshRenderer>().sharedMaterial;
            float TopMm() => plug.vertices.Max(p => Vector3.Dot(p - target.Position, target.Normal)) * 1000;
            float start = TopMm(), previousLift = 0, previousDepth = 0;
            for (int i = 1; i <= fps; ++i)
            {
                loop.Tick(1f / fps);
                var step = loop.Session.LastStep;
                float depth = wire.GetVector("_Contact").w;
                if (step.DetachedThisStep)
                {
                    Assert.AreEqual(56 * fps / 60, i);
                    Assert.That(depth, Is.EqualTo(1).Within(.0001f));
                    break;
                }
                float lift = TopMm() - start;
                Assert.That(lift, Is.GreaterThanOrEqualTo(previousLift - .0001f));
                Assert.That(depth, Is.InRange(previousDepth - .0001f, 1));
                if (i == fps * 3 / 10)
                {
                    Assert.Less(step.Pressure, 1);
                    Assert.AreEqual(0, step.Progress);
                    Assert.Greater(lift, .05f, "Tip must already rise during initial pressure");
                }
                if (i == fps * 4 / 10)
                {
                    Assert.That(lift, Is.InRange(.12f, .55f));
                    Assert.That(depth, Is.InRange(.25f, .6f));
                }
                if (i > fps / 5)
                {
                    Assert.Greater(depth, previousDepth, "Rim stopped before extraction");
                    Assert.Greater(lift, previousLift, "Plug stalled during compression");
                }
                if (i % (fps / 10) == 0)
                    Debug.Log($"Stroke ID {id} {fps}Hz frame {i}: lift {lift:F4} mm, indentation {depth * .32f:F4} mm");
                previousDepth = depth;
                previousLift = lift;
            }
            Assert.AreEqual(1, loop.Session.Score);
        }

        [TestCase(Phase.Ended)]
        [TestCase(Phase.Canceled)]
        public void ReleasingBeforeResistanceReturnsTheCapWithoutAnExtraction(Phase end)
        {
            Aim(2, 60);
            var mesh = loop.Pore(2).Target.Plug.GetComponent<MeshFilter>().sharedMesh;
            var rest = mesh.vertices;
            for (int i = 0; i < 21; ++i) loop.Tick(Dt);
            Assert.AreEqual(0, loop.Session.LastStep.Progress);
            Assert.Greater(loop.Pore(2).Phase, .15f);
            Assert.AreEqual(0, loop.Pore(2).Opening);
            Assert.AreEqual(0, loop.Pore(1).Phase);
            Assert.AreEqual(0, loop.Pore(3).Phase);
            router.Handle(-1, end, Vector2.zero, .35);
            loop.Tick(.2f);
            CollectionAssert.AreEqual(rest, mesh.vertices);
            Assert.AreEqual(0, loop.Session.Score);
            Assert.AreEqual(0, loop.Pore(2).Phase);
            Assert.IsFalse(loop.Pore(2).Detached);
        }

        [Test]
        public void SecondFingerCancelsButKeepsPartialExtraction()
        {
            Aim(2, 60);
            for (int i = 0; i < 44; ++i) loop.Tick(Dt);
            var phase = loop.Pore(2).Phase;
            Assert.That(phase, Is.InRange(.1f, .7f));
            router.Handle(2, Phase.Began, Vector2.one, .75);
            Assert.AreEqual(0, loop.Session.LastStep.Pressure);
            Assert.That(loop.Pressure, Is.Zero);
            loop.Tick(.2f);
            Assert.That(loop.Pressure, Is.Zero);
            Assert.That(loop.Session.Score, Is.Zero);
            Assert.IsFalse(loop.LoopVisible);
            Assert.AreEqual(phase, loop.Pore(2).Phase);
            router.Reset();
            Aim(2, 60);
            for (int i = 0; i < 38; ++i) loop.Tick(Dt);
            Assert.AreEqual(1, loop.Session.Score);
        }

        [TestCase(30)]
        [TestCase(60)]
        public void RepeatedHoldsOnThreePoresShareOneScore(int fps)
        {
            int pulses = 0;
            loop.Session.Stepped += step => { if (step.DetachedThisStep) pulses++; };
            for (int attempt = 0; attempt < 2; ++attempt)
            for (int id = 1; id <= 3; ++id)
            {
                Aim(id, 60);
                int detached = 0;
                for (int i = 1; i <= 1.2f * fps; ++i)
                {
                    loop.Tick(1f / fps);
                    if (loop.Session.LastStep.DetachedThisStep) detached = i;
                }
                Assert.AreEqual(attempt == 0 ? 56 * fps / 60 : 0, detached);
                router.Handle(-1, Phase.Ended, Vector2.zero, 1.2);
                loop.Tick(.2f);
            }
            Assert.AreEqual(3, loop.Session.Score);
            Assert.AreEqual(3, pulses);
        }

        [UnityTest]
        public IEnumerator TouchscreenSelectsToolAndContactsTipAboveTheFinger()
        {
            var original = InputSystem.settings;
            var settings = Object.Instantiate(original);
            settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings = settings;
            var screen = InputSystem.AddDevice<Touchscreen>();
            try
            {
                var button = (RectTransform)GameObject.Find("Tool Mode").transform;
                var tap = RectTransformUtility.WorldToScreenPoint(null, button.TransformPoint(button.rect.center));
                Send(1, Phase.Began, tap);
                yield return null;
                Send(1, Phase.Ended, tap);
                yield return null;
                Assert.AreEqual(GestureMode.Tool, router.Mode);
                var tip = loop.Pore(2).Target.Position;
                loop.Frame(tip, 60, LoopView.CloseWidth);
                Vector2 finger = loop.Camera.WorldToScreenPoint(tip);
                finger.y -= Mathf.Min(Screen.height * .11f, Screen.dpi > 0 ? Screen.dpi * .34f : Screen.width * .16f);
                Send(2, Phase.Began, finger);
                yield return null;
                yield return null;
                Assert.IsTrue(loop.LoopVisible);
                Assert.AreEqual(2, loop.Session.LastStep.PoreId);
                Assert.Greater(loop.Pressure, 0);
                Send(2, Phase.Ended, finger);
                yield return null;
                Assert.IsFalse(loop.LoopVisible);
                Assert.AreEqual(0, loop.Session.Score);
            }
            finally
            {
                InputSystem.RemoveDevice(screen);
                InputSystem.settings = original;
                Object.Destroy(settings);
            }

            void Send(int id, Phase phase, Vector2 position) => InputSystem.QueueStateEvent(screen,
                new TouchState { touchId = id, phase = phase, position = position });
        }

        [Test]
        public void SkinMissAndCameraSwitchCannotExtractOrDoubleStep()
        {
            Aim(2, 0);
            for (int i = 0; i < 21; ++i) loop.Tick(Dt);
            var center = loop.Pore(2).Target.Position;
            var offset = center + Vector3.right * .002f;
            router.Handle(-1, Phase.Moved, loop.Camera.WorldToScreenPoint(offset), .35);
            Assert.AreEqual(0, loop.SelectedId);
            router.Handle(-1, Phase.Moved, loop.Camera.WorldToScreenPoint(center), .351);
            for (int i = 0; i < 9; ++i) loop.Tick(Dt);
            // The cap may flex under load, but the interrupted hold earned no progress.
            Assert.AreEqual(0, loop.Session.LastStep.Progress);
            Assert.AreEqual(0, loop.Pore(2).Opening);
            router.Handle(-1, Phase.Moved, loop.Camera.WorldToScreenPoint(offset), .5);
            for (int i = 0; i < 75; ++i) loop.Tick(Dt);
            Assert.AreEqual(0, loop.Pore(2).Phase);
            Assert.AreEqual(1, loop.Pressure);
            Assert.AreEqual(0, loop.Session.LastStep.PoreId);
            Assert.AreEqual(0, loop.Session.Score);
            router.SetMode(GestureMode.Camera);
            loop.Tick(.2f);
            Assert.IsFalse(loop.LoopVisible);
            Assert.AreEqual(0, loop.Pressure);
        }

        [Test]
        public void CameraGesturesMoveFocusRotateAndClampZoomWithoutPressure()
        {
            var camera = loop.Camera;
            Assert.AreEqual(GestureMode.Camera, router.Mode);
            Vector3 center = loop.Pore(3).Target.Position;
            var point = camera.WorldToScreenPoint(center);
            for (int i = 0; i < 2; i++)
            {
                router.Handle(1, Phase.Began, point, i * .12);
                router.Handle(1, Phase.Ended, point, i * .12 + .04);
            }
            var rotation = camera.transform.rotation;
            router.Handle(1, Phase.Began, point, 1);
            router.Handle(1, Phase.Moved, point + Vector3.right * camera.pixelWidth, 1.1);
            router.Handle(1, Phase.Ended, point, 1.2);
            Assert.That(Quaternion.Angle(rotation, camera.transform.rotation), Is.InRange(59, 61));
            router.Handle(1, Phase.Began, Vector2.zero, 2);
            router.Handle(2, Phase.Began, Vector2.one * 10, 2.01);
            router.Handle(2, Phase.Moved, Vector2.one * 120, 2.1);
            loop.Tick(Dt);
            Assert.AreEqual(LoopView.CloseWidth, loop.Width);
            Assert.That(Vector2.Distance(camera.WorldToViewportPoint(center), new Vector2(.5f,.5f)), Is.LessThan(.001f));
            Assert.That(loop.Pressure, Is.Zero);
            Assert.IsFalse(loop.LoopVisible);
        }
    }
}
#endif
