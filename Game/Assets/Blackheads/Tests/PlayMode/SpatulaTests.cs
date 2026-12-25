#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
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
    public sealed class SpatulaTests
    {
        private const string Assets = "Assets/Blackheads/Face/Variant02/";
        private LoopView loop;
        private GestureInput input;
        private GestureRouter router;
        private MeshCollider rest;
        private Camera view;
        private TextAsset eligibility;
        private SpatulaInput blade;
        private readonly List<int> picked = new();
        private readonly List<SpatulaSample> path = new();
        private double time;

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
            picked.Clear();
            path.Clear();
            time = 0;
        }

        [TearDown]
        public void ResetLayout() => LoopView.EditorFaceForNextLoad = false;

        private void Attach()
        {
            blade = SpatulaInput.Attach(input, loop.Character, rest, view, eligibility);
            blade.Sampled += sample =>
            {
                path.Add(sample);
                picked.AddRange(sample.Ids);
            };
            router.SetMode(GestureMode.Tool);
            router.SelectTool(ToolKind.Spatula);
        }

        private void Send(Phase phase, float xMm, float yMm, double seconds)
        {
            var local = new Vector3(xMm, yMm, 0) * .001f;
            var point = view.WorldToScreenPoint(rest.transform.TransformPoint(local));
            router.Handle(17, phase, point, time += seconds);
        }

        [TestCase(1, 9, 10)]
        [TestCase(-1, 19, 20)]
        public void FastPassAcrossBothZonesHasNoSkippedOrRepeatedOwners(int side, int nose, int cheek)
        {
            Attach();
            Send(Phase.Began, side * 13, 8, .01);
            Send(Phase.Moved, side * 25, 8, .08);
            Assert.That(picked, Is.EqualTo(new[] { nose, cheek }));
            Assert.That(path.All(sample => sample.Touching), Is.True, "Unexpected break over the seam.");
            Assert.That(path.Max(sample => sample.Force), Is.GreaterThan(0));
            Assert.That(path.Max(sample => sample.Speed), Is.GreaterThan(.1f));
            Assert.That(loop.Character.GetZoneProgress("nose").Score, Is.EqualTo(1));
            Assert.That(loop.Character.GetZoneProgress(side > 0 ? "left-cheek" : "right-cheek").Score, Is.EqualTo(1));
            Send(Phase.Ended, side * 13, 8, .08);
            Assert.That(picked, Has.Count.EqualTo(2));
            Assert.That(loop.Session.Score, Is.EqualTo(2));
            Assert.That(loop.Session.CollectedCount, Is.EqualTo(2));
            Assert.That(loop.Session.LooseCount, Is.Zero);
            Assert.That(loop.Session.GetPlugState(nose), Is.EqualTo(PlugState.OnSpatula));
            Assert.That(loop.Session.GetPlugState(cheek), Is.EqualTo(PlugState.OnSpatula));
            Assert.That(loop.Session.GetPlugState(side > 0 ? 8 : 18), Is.EqualTo(PlugState.InPore));
            Assert.That(path.Last().Touching, Is.False);
        }

        [TestCase(1, 10, 9)]
        [TestCase(-1, 20, 19)]
        public void SlowReturnProducesTheReverseOrder(int side, int cheek, int nose)
        {
            Attach();
            Send(Phase.Began, side * 25, 8, .01);
            for (int i = 1; i <= 36; i++) Send(Phase.Moved, side * (25 - i / 3f), 8, 1d / 60);
            Send(Phase.Ended, side * 13, 8, .01);
            Assert.That(picked, Is.EqualTo(new[] { cheek, nose }));
            Assert.That(path.Max(sample => sample.Force), Is.InRange(.01f, .85f));
        }

        [Test]
        public void HoldingAndCancellingCannotExtractOrBridgeTwoContacts()
        {
            Attach();
            Send(Phase.Began, 14, 8, .02);
            Send(Phase.Moved, 14, 8, 1);
            Send(Phase.Canceled, 25, 8, .06);
            Send(Phase.Began, 25, 8, .02);
            router.SelectTool(ToolKind.Tissue);
            Send(Phase.Moved, 13, 8, .02);
            Send(Phase.Ended, 13, 8, .02);
            Assert.That(picked, Is.Empty);
            Assert.That(loop.Session.Score, Is.Zero);
            Assert.That(path.Last().Touching, Is.False);
        }

        [TestCase(1, 9.35f, 2)]
        [TestCase(-1, 9.35f, 2)]
        [TestCase(1, 9.55f, 0)]
        [TestCase(-1, 9.55f, 0)]
        public void EdgeIncludesInsideAndRejectsOutsideOnBothCheeks(int side, float height, int count)
        {
            Attach();
            Send(Phase.Began, side * 13, height, .01);
            Send(Phase.Ended, side * 25, height, .08);
            Assert.That(path.Count(p => p.Touching), Is.GreaterThan(90));
            Assert.That(picked.Count, Is.EqualTo(count));
            Assert.That(loop.Session.Score, Is.EqualTo(count));
        }

        [UnityTest]
        public IEnumerator NoMotionEventsStopFrictionAndKeepTheEdgeSeated()
        {
            loop.Session.SoundEnabled = true;
            Attach();
            Send(Phase.Began, 15, 8, .01);
            Send(Phase.Moved, 18, 8, .03);
            var moving = blade.Current;
            Assert.That(moving.Speed, Is.Positive);
            yield return null;
            yield return null;
            Assert.That(path.Last().Touching, Is.True);
            Assert.That(path.Last().Speed, Is.Zero);
            Assert.That(path.Last().Force, Is.Zero);
            Assert.That(path.Last().Left, Is.EqualTo(moving.Left));
            Assert.That(path.Last().Right, Is.EqualTo(moving.Right));
            Assert.That(path.Last().Ids, Is.Empty);
            Assert.That(blade.GetComponent<AudioSource>().volume, Is.Zero);
        }

        [Test]
        public void SpeedDrivesFrictionAndContactLossStopsItImmediately()
        {
            loop.Session.SoundEnabled = true;
            Attach();
            var slide = blade.GetComponent<AudioSource>();
            Send(Phase.Began, 15, 8, .01);
            Assert.That(slide.volume, Is.Zero);
            Send(Phase.Moved, 16, 8, .05);
            float slow = slide.volume;
            Assert.That(slow, Is.GreaterThan(0));
            Send(Phase.Moved, 18, 8, .01);
            Assert.That(slide.volume, Is.GreaterThan(slow));
            Assert.That(slide.isPlaying, Is.True);
            Send(Phase.Moved, 18, 55, .2);
            Assert.That(blade.Current.Touching, Is.False);
            Assert.That(slide.volume, Is.Zero);
            Assert.That(slide.isPlaying, Is.False);
            Assert.That(picked, Is.Empty);
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void DeepFoldInterruptsThePathAndDoesNotPickHiddenSide(int side)
        {
            Attach();
            Send(Phase.Began, side * 25, 8, .01);
            Send(Phase.Moved, side * 25, 2.2f, .04);
            Assert.That(path.Any(sample => sample.Touching), Is.True);
            Send(Phase.Moved, side * 8, 2.2f, .06);
            Assert.That(picked, Is.Empty);
            Assert.That(path.Any(sample => !sample.Touching), Is.True);
            Assert.That(loop.Session.GetPlugState(side > 0 ? 7 : 17), Is.EqualTo(PlugState.InPore));
        }

        [Test]
        public void ProfileAndTriangleOwnersMatchTheAcceptedExport()
        {
            var profile = loop.Character;
            Assert.That(profile.MeshVersion, Is.EqualTo("8de2da184772b3a921a091d6d95c81d33c7100aefde929a40ed146b45880b6e3"));
            Assert.That(profile.MasksVersion, Is.EqualTo("81173448e0eeadcfb22553f930bf8e3379d60ecf46621c78e39d2f25c6ed44d2"));
            Assert.That(profile.ControlPointsVersion, Is.EqualTo("d2ea9152bfb868bbdadf6a36fb9874f79b71c302a13c4da57da166a3467318be"));
            Assert.That(new NoseLayout.Surface(rest.sharedMesh).Fingerprint(),
                Is.EqualTo("33ad4f602243235a1af35be6fa5ff854b6935e0ec9e688549e1f808a4c612e59"));
            var gates = eligibility.bytes;
            Assert.That(gates.Length, Is.EqualTo(208652 * 2));
            Assert.That(profile.Layout.Count, Is.EqualTo(22));
            for (int i = 0; i < profile.Layout.Count; i++)
            {
                var t = profile.Layout[i];
                Assert.That(profile.TryGetPoreZone(t.Id, out var owner), Is.True);
                Assert.That(gates[t.Triangle + gates.Length / 2], Is.Zero);
                Assert.That(owner, Is.EqualTo(profile.Zones[gates[t.Triangle] - 1].Id));
            }
        }

        [Test]
        public void InvalidTriangleTableStopsBeforeRegistration()
        {
            var stale = new TextAsset("bad");
            try
            {
                Assert.Throws<System.IO.InvalidDataException>(() =>
                    SpatulaInput.Attach(input, loop.Character, rest, view, stale));
                Assert.That(input.GetComponentInChildren<SpatulaInput>(true), Is.Null);
            }
            finally { Object.DestroyImmediate(stale); }
        }
    }
}
#endif
