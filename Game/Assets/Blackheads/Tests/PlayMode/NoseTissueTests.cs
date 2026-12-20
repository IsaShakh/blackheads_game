#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Blackheads.Face;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public class NoseTissueTests
    {
        private static readonly int[] FrameRates = { 30, 60 };
        private float previousDelta;
        private LoopView loop;
        private GestureRouter router;
        private GestureInput input;
        private MeshCollider skin;
        private TissueInput tissue;

        [UnitySetUp]
        public IEnumerator Load()
        {
            previousDelta = Time.captureDeltaTime;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            skin = loop.GetComponentInChildren<MeshCollider>();
            input = Object.FindFirstObjectByType<GestureInput>();
            tissue = BindTissue();
            router = input.Router;
            loop.Session.HapticsEnabled = false;
            Physics.SyncTransforms();
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Tissue);
        }

        [TearDown]
        public void RestoreFrameTime() => Time.captureDeltaTime = previousDelta;

        private Vector2 Screen(Vector3 local) =>
            loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(local));

        private Vector3 Tip => loop.Pore(2).Target.Position;

        // A2.2 can already have attached the scene's handler during Start.
        private TissueInput BindTissue() => input.GetComponentInChildren<TissueInput>(true) ??
            TissueInput.Attach(input, loop.Session, loop.transform, skin, loop.Camera);

        [Test]
        public void TissueCannotPressLoopEvenWhenAimedAtAnUntouchedPore()
        {
            router.Handle(-1, Phase.Began, Screen(Tip), 0);
            Assert.That(loop.LoopVisible, Is.False);
            router.SelectTool(ToolKind.Loop);
            router.Handle(-1, Phase.Ended, Screen(Tip), 1);
            router.Handle(-1, Phase.Began, Screen(Tip), 2);
            Assert.That(loop.LoopVisible, Is.True);
        }

        [Test]
        public void HiddenPlugStaysLooseUntilItMovesOntoVisibleSkin()
        {
            var session = loop.Session;
            session.Step(2, 1, 1, false);
            var buried = Tip + Vector3.forward * .001f;
            Assert.That(session.TryTrackPlug(2, new(buried.x, buried.y, buried.z)), Is.True);
            router.Handle(-1, Phase.Began, Screen(Tip), 0);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
            Assert.That(session.TryTrackPlug(2, new(Tip.x, Tip.y, Tip.z)), Is.True);
            router.Handle(-1, Phase.Moved, Screen(Tip), .01);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
        }

        [UnityTest]
        public IEnumerator SpeedDrivesSeparateVoiceAndMuteStopsIt()
        {
            router.Handle(-1, Phase.Began, Screen(Tip), 0);
            router.Handle(-1, Phase.Moved, Screen(Tip + .003f * Vector3.right), .01);
            yield return null;
            var rustle = tissue.GetComponentInChildren<TissueRustle>();
            Assert.That(rustle, Is.Not.Null);
            var source = rustle.GetComponent<AudioSource>();
            Assert.That(source.volume, Is.GreaterThan(0));
            loop.Session.SoundEnabled = false;
            router.Handle(-1, Phase.Moved, Screen(Tip), .02);
            yield return null;
            Assert.That(source.volume, Is.Zero);
        }

        [UnityTest]
        public IEnumerator ActualLoopDetachesOnceAndTissuePicksUpAtLandingAfterOrbit()
        {
            var session = loop.Session;
            session.SoundEnabled = false;
            router.SelectTool(ToolKind.Loop);
            router.Handle(-1, Phase.Began, Screen(Tip), 0);
            Time.captureDeltaTime = 1f / 60;
            for (int i = 0; i < 100 && session.Score == 0; i++) yield return null;
            router.Handle(-1, Phase.Ended, Screen(Tip), 2);
            Assert.That(session.Score, Is.EqualTo(1));
            var landing = Screen(Tip + .004f * Vector3.right);
            Assert.That(skin.Raycast(loop.Camera.ScreenPointToRay(landing), out var hit, 1), Is.True);
            var local = loop.transform.InverseTransformPoint(hit.point);
            Assert.That(tissue.TryTrackPlug(2, local), Is.True);

            router.SetMode(GestureMode.Camera);
            router.Handle(-1, Phase.Began, Screen(Tip), 3);
            router.Handle(-1, Phase.Moved, Screen(Tip) + Vector2.right * loop.Camera.pixelWidth * .15f, 3.1);
            router.Handle(-1, Phase.Ended, Screen(Tip), 3.2);
            Assert.That(Vector2.Distance(Screen(local), landing), Is.GreaterThan(1));
            router.SelectTool(ToolKind.Tissue);
            router.SetMode(GestureMode.Tool);
            router.Handle(-1, Phase.Began, Screen(Tip), 4);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
            router.Handle(-1, Phase.Moved, Screen(local), 4.1);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.Score, Is.EqualTo(1));
        }

        [Test]
        public void FastExitCoversVisiblePartOfStrokeButNeverConnectsReentry()
        {
            var session = loop.Session;
            session.Step(2, 1, 1, false);
            tissue.TryTrackPlug(2, Tip);
            var left = Screen(Tip - .006f * Vector3.right);
            router.Handle(-1, Phase.Began, left, 0);
            router.Handle(-1, Phase.Moved, new Vector2(loop.Camera.pixelRect.xMax + 1, left.y), .01);
            Assert.That(tissue.Pose.HasValue, Is.False);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue), "Crossed Tip before leaving the view");
            session.Step(3, 1, 1, false);
            tissue.TryTrackPlug(3, Tip);
            router.Handle(-1, Phase.Moved, left, .02);
            Assert.That(session.GetPlugState(3), Is.EqualTo(PlugState.Loose));
        }

        [Test]
        public void SwitchingAndLosingContactNeverJoinTwoStrokes()
        {
            var session = loop.Session;
            session.Step(2, 1, 1, false);
            Assert.That(tissue.TryTrackPlug(2, Tip), Is.True);
            var left = Screen(Tip - .006f * Vector3.right);
            var right = Screen(Tip + .006f * Vector3.right);
            router.Handle(-1, Phase.Began, left, 0);
            router.Handle(-1, Phase.Moved, new Vector2(-1, -1), .01);
            router.Handle(-1, Phase.Moved, right, .02);
            router.SelectTool(ToolKind.Loop);
            router.Handle(-1, Phase.Ended, left, .03);
            router.SelectTool(ToolKind.Tissue);
            router.Handle(-1, Phase.Began, left, .04);
            tissue.enabled = false;
            tissue.enabled = true;
            router.Handle(-1, Phase.Moved, right, .05);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
            router.Handle(-1, Phase.Ended, left, .06);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
        }

        [Test]
        public void ToolButtonsAndUnmergedTouchSamplesAreAvailableOnNose()
        {
            Assert.That(GameObject.Find("Tissue Tool"), Is.Not.Null);
            Assert.That(GameObject.Find("Loop Tool"), Is.Not.Null);
            Assert.That(UnityEngine.InputSystem.InputSystem.settings.disableRedundantEventsMerging, Is.True);
        }

        [Test]
        public void SetupReusesTheBindingInstalledByTheScene()
        {
            var existing = BindTissue();
            Assert.That(existing, Is.SameAs(tissue));
            Assert.That(input.GetComponentsInChildren<TissueRustle>(), Has.Length.EqualTo(1));
        }

        private Vector3 At(float x, float y, float z) => skin.transform.InverseTransformPoint(
            loop.transform.TransformPoint(Tip) + loop.Camera.transform.rotation * new Vector3(x, y, z));

        private Vector3 Local(float x, float z) =>
            loop.transform.InverseTransformPoint(skin.transform.TransformPoint(At(x, 0, z)));

        [Test]
        public void ShortReleaseFindsFirstAllowedNormalWhilePlugRemainsInsideRadius()
        {
            // Three visible faces at 0, 30 and 60 degrees. The stroke is shorter than one subdivision.
            var mesh = new Mesh();
            var original = skin.sharedMesh;
            try
            {
                const float bend = -.000173205f;
                mesh.vertices = new[] {
                    At(-.005f, -.005f, 0), At(-.005f, .005f, 0), At(0, -.005f, 0), At(0, .005f, 0),
                    At(.0003f, -.005f, bend), At(.0003f, .005f, bend),
                    At(.0023f, -.005f, bend - .0034641f), At(.0023f, .005f, bend - .0034641f)
                };
                mesh.triangles = new[] { 0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4, 4, 5, 6, 5, 7, 6 };
                skin.sharedMesh = mesh;
                var plug = Local(.0006f, bend - .000519615f);
                loop.Session.Step(2, 1, 1, false);
                Assert.That(tissue.TryTrackPlug(2, plug), Is.True);
                router.Handle(-1, Phase.Began, Screen(Local(-.00015f, 0)), 0);
                Assert.That(loop.Session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
                router.Handle(-1, Phase.Ended, Screen(Local(.00015f, bend / 2)), .01);
                Assert.That(loop.Session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            }
            finally
            {
                skin.sharedMesh = original;
                Object.Destroy(mesh);
            }
        }

        [Test]
        public void HorizontalLedgeStillHasTwoClothAxes()
        {
            var mesh = new Mesh();
            var original = skin.sharedMesh;
            try
            {
                mesh.vertices = new[] {
                    At(-.01f, -.005f, -.01f), At(-.01f, -.005f, .01f),
                    At(.01f, -.005f, -.01f), At(.01f, -.005f, .01f)
                };
                mesh.triangles = new[] { 0, 1, 2, 1, 3, 2 };
                skin.sharedMesh = mesh;
                var screen = loop.Camera.WorldToScreenPoint(skin.transform.TransformPoint(At(0, -.005f, 0)));
                router.Handle(-1, Phase.Began, screen, 0);
                Assert.That(tissue.Pose.HasValue, Is.True);
                var pose = tissue.Pose.Value;
                Assert.That(pose.Right.magnitude, Is.EqualTo(1).Within(.0001f));
                Assert.That(pose.Up.magnitude, Is.EqualTo(1).Within(.0001f));
                Assert.That(Vector3.Dot(pose.Up, pose.Right), Is.EqualTo(0).Within(.0001f));
            }
            finally
            {
                skin.sharedMesh = original;
                Object.Destroy(mesh);
            }
        }

        [Test]
        public void VisiblePointsAcrossASharpFoldAreNotOnTheSamePatch()
        {
            // Two visible faces, 63 degrees apart. Both points fit inside one 2 mm footprint.
            var mesh = new Mesh();
            var original = skin.sharedMesh;
            try
            {
                mesh.vertices = new[] {
                    At(-.005f, -.005f, 0), At(-.005f, .005f, 0), At(0, -.005f, 0),
                    At(0, .005f, 0), At(.005f, -.005f, -.010f), At(.005f, .005f, -.010f)
                };
                mesh.triangles = new[] { 0, 1, 2, 1, 3, 2, 2, 3, 4, 3, 5, 4 };
                skin.sharedMesh = mesh;
                var plug = Local(.0005f, -.001f);
                loop.Session.Step(2, 1, 1, false);
                Assert.That(tissue.TryTrackPlug(2, plug), Is.True);
                router.Handle(-1, Phase.Began, Screen(Local(-.0005f, 0)), 0);
                Assert.That(tissue.Pose.HasValue, Is.True);
                Assert.That(loop.Session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
                router.Handle(-1, Phase.Moved, Screen(plug), .01);
                Assert.That(loop.Session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            }
            finally
            {
                skin.sharedMesh = original;
                Object.Destroy(mesh);
            }
        }

        [Test]
        public void StationaryPickupKeepsSeparateOffsetsInTissueAxes()
        {
            var session = loop.Session;
            var events = new List<IReadOnlyList<TissuePickup>>();
            tissue.Collected += events.Add;
            foreach (int id in new[] { 2, 3 })
            {
                session.Step(id, 1, 1, false);
                var screen = Screen(Tip + (id == 2 ? Vector3.right : -Vector3.up) * .001f);
                Assert.That(skin.Raycast(loop.Camera.ScreenPointToRay(screen), out var hit, 1), Is.True);
                Assert.That(tissue.TryTrackPlug(id, loop.transform.InverseTransformPoint(hit.point)), Is.True);
            }
            router.Handle(-1, Phase.Began, Screen(Tip), 0);
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].Count, Is.EqualTo(2));
            foreach (var pickup in events[0])
            {
                var offset = pickup.PoreId == 2 ? Vector2.right : Vector2.down;
                Assert.That(Vector2.Distance(pickup.TissueMeters, offset * .001f), Is.LessThan(.0001f));
            }
            router.Handle(-1, Phase.Ended, Screen(Tip), .01);
            Assert.That(tissue.Pose.HasValue, Is.False);
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].Count, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator FastReleaseCollectsOnlyTipBetweenFramesWithoutRepeatingFeedback(
            [ValueSource(nameof(FrameRates))] int fps)
        {
            Time.captureDeltaTime = 1f / fps;
            var session = loop.Session;
            var events = new List<IReadOnlyList<TissuePickup>>();
            tissue.Collected += events.Add;
            int sounds = 0;
            session.SoundRequested += () => sounds++;
            foreach (int id in new[] { 2, 3 })
            {
                Assert.That(session.Step(id, 1, 1, false).DetachedThisStep, Is.True);
                var p = loop.Pore(id).Target.Position;
                Assert.That(tissue.TryTrackPlug(id, p), Is.True);
            }

            var left = Screen(Tip - Vector3.right * .009f);
            var right = Screen(Tip + Vector3.right * .009f);
            router.Handle(-1, Phase.Began, left, 0);
            yield return null;
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.Loose));
            router.Handle(-1, Phase.Ended, right, 1.0 / fps);
            Assert.That(session.GetPlugState(2), Is.EqualTo(PlugState.OnTissue));
            Assert.That(session.GetPlugState(3), Is.EqualTo(PlugState.Loose));
            router.Handle(-1, Phase.Began, right, 1);
            yield return null;
            router.Handle(-1, Phase.Moved, left, 1 + 1.0 / fps);
            Assert.That(tissue.TryTrackPlug(2, Tip), Is.False);
            Assert.That(events.Count, Is.EqualTo(1), "No reverse pickup");
            Assert.That(events[0].Count, Is.EqualTo(1));
            Assert.That(events[0][0].PoreId, Is.EqualTo(2));
            var offset = events[0][0].TissueMeters;
            Assert.That(offset.x, Is.EqualTo(.002f).Within(.0001f), "Leading edge at first contact");
            Assert.That(offset.y, Is.EqualTo(0f).Within(.0001f));
            TestContext.WriteLine($"{fps} Hz: [2], reverse [], contact {offset * 1000:F3} mm, score {session.Score}.");
            Assert.That((session.Score, sounds), Is.EqualTo((2, 2)));
        }
    }
}
#endif
