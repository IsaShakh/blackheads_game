#if UNITY_EDITOR
using System.Collections;
using System.IO;
using Blackheads.Face;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Phase = UnityEngine.InputSystem.TouchPhase;

namespace Blackheads.Tests
{
    public class NoseLayoutSceneTests
    {
        private static readonly float[] PortraitAspects = { 9f / 16, 3f / 4 };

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
            float offset = Mathf.Min(view.pixelHeight * .11f,
                Screen.dpi > 0 ? Screen.dpi * .34f : view.pixelWidth * .16f);
            for (int i = 0; i < layout.Count; i++)
            {
                var p = layout[i];
                var world = skin.transform.TransformPoint(p.Position);
                var screen = view.WorldToScreenPoint(world);
                Assert.That(view.pixelRect.Contains(screen), Is.True, $"Off screen: {p.Id}");
                Assert.That(skin.Raycast(view.ScreenPointToRay(screen), out var hit, view.farClipPlane), Is.True);
                Assert.That(hit.triangleIndex, Is.EqualTo(p.Triangle), $"Occluded: {p.Id}");
                // A hit closer than half the minimum separation uniquely selects this center.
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
        }
    }
}
#endif
