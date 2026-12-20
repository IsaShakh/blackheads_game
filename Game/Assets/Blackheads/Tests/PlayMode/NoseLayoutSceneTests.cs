#if UNITY_EDITOR
using System.Collections;
using System.IO;
using Blackheads.Face;
using Blackheads.Gestures;
using Blackheads.Session;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Blackheads.Tests
{
    public class NoseLayoutSceneTests
    {
        private static readonly float[] PortraitAspects = { 9f / 16, 3f / 4 };
        private const float Radius = .00125f;

        [UnityTest]
        public IEnumerator EverySavedCenterIsVisibleAndAcceptsTheLoopInPortrait(
            [ValueSource(nameof(PortraitAspects))] float aspect)
        {
            const string root = "Assets/Blackheads/";
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode(root + "Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            var loop = Object.FindFirstObjectByType<LoopView>();
            var view = loop.Camera;
            view.aspect = aspect;
            yield return null;
            var skin = loop.GetComponentInChildren<MeshCollider>();
            Physics.SyncTransforms();
            var hash = JsonUtility.FromJson<NoseLayout.Table>(File.ReadAllText(root + "Face/Bindings.json")).unityMeshSha256;
            var layout = NoseLayout.Load(skin.sharedMesh, hash, File.ReadAllText(root + "Input/NoseLayout.json"));
            Assert.That(layout.Count, Is.EqualTo(430));
            Assert.That(layout.TryCreateSession(out var session), Is.True);
            var router = Object.FindFirstObjectByType<GestureInput>().Router;
            router.SetMode(GestureMode.Tool);
            var rays = new Ray[layout.Count];
            float offset = Mathf.Min(view.pixelHeight * .11f,
                Screen.dpi > 0 ? Screen.dpi * .34f : view.pixelWidth * .16f);
            for (int i = 0; i < layout.Count; i++)
            {
                var p = layout[i];
                var world = skin.transform.TransformPoint(p.Position);
                var screen = view.WorldToScreenPoint(world);
                Assert.That(view.pixelRect.Contains(screen), Is.True, $"Off screen: {p.Id}");
                rays[i] = view.ScreenPointToRay(screen);
                Assert.That(skin.Raycast(rays[i], out var hit, view.farClipPlane), Is.True);
                Assert.That(hit.triangleIndex, Is.EqualTo(p.Triangle), $"Occluded: {p.Id}");
                Assert.That(layout.TryPick(skin, rays[i], Radius, out var picked), Is.True, $"Miss: {p.Id}");
                Assert.That(picked, Is.EqualTo(p));
                Assert.That(Vector3.Distance(hit.point, world), Is.LessThan(.0005f));
                Assert.That(Vector3.Dot(hit.normal, skin.transform.TransformDirection(p.Normal)),
                    Is.GreaterThanOrEqualTo(.7f));
                Assert.That(session.GetPlugState(p.Id), Is.EqualTo(Blackheads.Session.PlugState.InPore));
                Vector2 finger = (Vector2)screen - Vector2.up * offset;
                Assert.That(view.pixelRect.Contains(finger), Is.True);
                router.Handle(0, Phase.Began, finger, i);
                Assert.That(loop.LoopVisible, Is.True, $"Rim failed: {p.Id}");
                router.Handle(0, Phase.Ended, finger, i + .1);
            }
            Assert.That(session.RemainingCount, Is.EqualTo(layout.Count));
            Assert.That(loop.Session.Score, Is.Zero);
            view.ResetAspect();
            MeasurePicks(layout, skin, rays);
            CheckNeighborSwitch(layout, skin, rays, session);
        }

        private static void MeasurePicks(NoseLayout layout, MeshCollider skin, Ray[] rays)
        {
            // All rays are warmed up above. Exclude projection, session and NUnit from timing.
            const int passes = 10;
            int hits = 0;
            var timer = Stopwatch.StartNew();
            for (int pass = 0; pass < passes; pass++)
                foreach (var ray in rays)
                    if (layout.TryPick(skin, ray, Radius, out _)) hits++;
            timer.Stop();
            Assert.That(hits, Is.EqualTo(passes * rays.Length));
            TestContext.WriteLine($"Dense pick: {hits} hits, {timer.Elapsed.TotalMilliseconds * 1000 / hits:F2} us/pick.");
        }

        private static (int, int) FindNeighbors(NoseLayout layout)
        {
            for (int i = 1; i < layout.Count; i++)
                for (int j = 0; j < i; j++)
                    if (Vector3.Distance(layout[i].Position, layout[j].Position) < Radius)
                        return (j, i);
            throw new AssertionException("Expected two centers within the same pick radius.");
        }

        private static void CheckNeighborSwitch(NoseLayout layout, MeshCollider skin, Ray[] rays, LoopSession session)
        {
            var (a, b) = FindNeighbors(layout);
            LoopResult shown = default;
            session.Stepped += step => shown = step;
            LoopResult Press(int index, float seconds, bool cancel = false)
            {
                Assert.That(layout.TryPick(skin, rays[index], Radius, out var target), Is.True);
                var result = session.Step(target.Id, 1, seconds, cancel);
                Assert.That(shown.PoreId, Is.EqualTo(layout[index].Id));
                Assert.That(shown.Progress, Is.EqualTo(result.Progress));
                return result;
            }

            var first = Press(a, .4f);
            var second = Press(b, .5f);
            Assert.That(first.Progress, Is.InRange(.01f, .99f));
            Assert.That(second.Progress, Is.GreaterThan(first.Progress).And.LessThan(1));
            Assert.That(Press(a, 0).Progress, Is.EqualTo(first.Progress));
            Assert.That(Press(b, 0).Progress, Is.EqualTo(second.Progress));
            Assert.That(Press(b, 1, true).Progress, Is.EqualTo(second.Progress));
            Assert.That(session.Score, Is.Zero);
            Assert.That(Press(b, 1).DetachedThisStep, Is.True);
            Assert.That(Press(b, 1).DetachedThisStep, Is.False);
            Assert.That(Press(a, 0).Progress, Is.EqualTo(first.Progress));
            Assert.That(session.Score, Is.EqualTo(1));
            Assert.That(session.RemainingCount, Is.EqualTo(429));
        }
    }
}
#endif
