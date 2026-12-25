#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Blackheads.Face;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public sealed class VacuumTests
    {
        private const string Assets = "Assets/Blackheads/Face/Variant02/";
        private LoopView loop;
        private GestureInput input;
        private GestureRouter router;
        private MeshCollider rest;
        private Camera view;
        private TextAsset eligibility;
        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorFaceForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            input = Object.FindFirstObjectByType<GestureInput>();
            router = input.Router;
            eligibility = AssetDatabase.LoadAssetAtPath<TextAsset>(Assets + "Eligibility.bytes");
            var profile = new SerializedObject(AssetDatabase.LoadAssetAtPath<CharacterProfile>(Assets + "Character.asset"));
            var mesh = (Mesh)profile.FindProperty("mesh").objectReferenceValue;
            rest = loop.GetComponentsInChildren<MeshCollider>().Single(c => c.sharedMesh == mesh && c.enabled);
            view = loop.Camera;
            view.orthographic = true;
            view.orthographicSize = .06f;
            view.aspect = .5625f;
            view.nearClipPlane = .001f;
            view.transform.SetPositionAndRotation(rest.transform.TransformPoint(new Vector3(0, 0, -.065f)),
                rest.transform.rotation);
            Physics.SyncTransforms();
            loop.Session.SoundEnabled = loop.Session.HapticsEnabled = false;
        }

        [TearDown]
        public void ResetLayout() => LoopView.EditorFaceForNextLoad = false;

        private VacuumInput vacuum;
        private AudioSource motor;

        private void Attach()
        {
            loop.Session.SoundEnabled = true;
            vacuum = VacuumInput.Attach(input, loop.Character, rest, view, eligibility);
            motor = vacuum.GetComponent<AudioSource>();
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Vacuum);
        }

        private void Send(Phase phase, float x, float y)
        {
            var local = new Vector3(x, y, -22.835f) * .001f;
            router.Handle(17, phase, view.WorldToScreenPoint(rest.transform.TransformPoint(local)),
                Time.unscaledTimeAsDouble);
        }

        [UnityTest]
        public IEnumerator CompletionMaySwitchToolsWithoutRestartingMotor()
        {
            Attach();
            for (int i = 0; i < loop.Character.Layout.Count; i++)
            {
                int id = loop.Character.Layout[i].Id;
                if (id != 4) Assert.That(loop.Session.TryScrape(id), Is.True);
            }
            loop.Session.Completed += _ => router.SelectTool(ToolKind.Loop);
            Send(Phase.Began, 0, 1);
            double deadline = Time.realtimeSinceStartupAsDouble + 4;
            while (!loop.Session.IsComplete && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.That(loop.Session.IsComplete, Is.True);
            Assert.That(router.SelectedTool, Is.EqualTo(ToolKind.Loop));
            Assert.That(vacuum.Current.Suction, Is.Zero);
            Assert.That(motor.volume, Is.Zero);
            Assert.That(motor.isPlaying, Is.False);
        }

        [UnityTest]
        public IEnumerator StationarySealCollectsOnceWithoutMoveEvents()
        {
            Attach();
            int id = 0, count = 0;
            vacuum.Sampled += s =>
            {
                if (s.CollectedId == 0) return;
                id = s.CollectedId;
                count++;
            };
            Send(Phase.Began, 0, 1);
            Assert.That(vacuum.Current.TargetId, Is.EqualTo(4));
            Assert.That(loop.Session.Score, Is.Zero);
            double deadline = Time.realtimeSinceStartupAsDouble + 4;
            while (count == 0 && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            yield return null;
            Assert.That((id, count), Is.EqualTo((4, 1)));
            Assert.That(loop.Session.GetPlugState(4), Is.EqualTo(PlugState.InReservoir));
            Assert.That(loop.Character.GetZoneProgress("nose").CollectedCount, Is.EqualTo(1));
            Assert.That(loop.Session.Score, Is.EqualTo(1));
            Send(Phase.Ended, 0, 1);
            Assert.That(motor.volume, Is.Zero);
        }

        [TestCase(1, 9, 10)]
        [TestCase(-1, 19, 20)]
        public void NoseEdgeReducesSuctionAndCannotReachOutside(int side, int nose, int cheek)
        {
            Attach();
            Send(Phase.Began, side * 14, 8);
            var seated = vacuum.Current;
            Assert.That(seated.TargetId, Is.EqualTo(nose));
            Assert.That(seated.Suction, Is.Positive);
            Assert.That(motor.volume, Is.Positive);
            Send(Phase.Moved, side * 14, 4.5f);
            Assert.That(vacuum.Current.Seal, Is.LessThan(seated.Seal));
            Assert.That(motor.volume, Is.Zero);
            Send(Phase.Moved, side * 14.7f, 2.2f);
            Assert.That(vacuum.Current.Suction, Is.LessThan(seated.Suction));
            Assert.That(vacuum.Current.TargetId, Is.Zero);
            Assert.That(motor.volume, Is.Zero);
            Send(Phase.Moved, side * 22, 8);
            Assert.That(vacuum.Current.TargetId, Is.EqualTo(cheek));
            Send(Phase.Moved, side * 30, 52);
            Assert.That(vacuum.Current.Suction, Is.Zero);
            Assert.That(motor.volume, Is.Zero);
            Assert.That(loop.Session.Score, Is.Zero);
        }

        [UnityTest]
        public IEnumerator LongHoldOutsideOpeningCannotFinishPartialExtraction()
        {
            Attach();
            Send(Phase.Began, 0, 1);
            double deadline = Time.realtimeSinceStartupAsDouble + 3;
            while (vacuum.Current.Progress == 0 && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            Assert.That(loop.Session.GetPlugState(4), Is.EqualTo(PlugState.PartiallyExtracted));
            Send(Phase.Moved, 4, 1);
            Assert.That(vacuum.Current.Seal, Is.Positive);
            Assert.That((vacuum.Current.Center - new Vector3(0, .001f, -.022835f)).magnitude, Is.GreaterThan(VacuumInput.Radius));
            Assert.That(vacuum.Current.TargetId, Is.Zero);
            yield return new WaitForSecondsRealtime(1);
            Assert.That(loop.Session.GetPlugState(4), Is.EqualTo(PlugState.PartiallyExtracted));
            Assert.That(loop.Session.CollectedCount, Is.Zero);
            Send(Phase.Canceled, 0, 1);
        }

        [Test]
        public void ExitFromOpeningAndCancelSilenceMotor()
        {
            Attach();
            Send(Phase.Began, 0, 1);
            Assert.That(motor.volume, Is.Positive);
            Send(Phase.Moved, 4, 1);
            Assert.That(vacuum.Current.Seal, Is.Positive);
            Assert.That((vacuum.Current.Center - new Vector3(0, .001f, -.022835f)).magnitude, Is.GreaterThan(VacuumInput.Radius));
            Assert.That(vacuum.Current.TargetId, Is.Zero);
            Send(Phase.Canceled, 0, 1);
            Assert.That(motor.volume, Is.Zero);
            Assert.That(loop.Session.Score, Is.Zero);
        }

        [Test]
        public void SwitchingToolsReleasesTheNozzleAndHonorsMute()
        {
            Attach();
            loop.Session.SoundEnabled = false;
            Send(Phase.Began, 0, 1);
            Assert.That(vacuum.Current.Suction, Is.Positive);
            Assert.That(motor.volume, Is.Zero);
            router.SelectTool(ToolKind.Loop);
            Assert.That(vacuum.Current.Suction, Is.Zero);
            Assert.That(loop.Session.Score, Is.Zero);
        }
    }
}
#endif
