#if UNITY_EDITOR
using System.Collections;
using System.Linq;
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
    public sealed class VacuumViewTests
    {
        LoopView loop;
        GestureRouter router;
        ToolDriver driver;

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            driver = Object.FindFirstObjectByType<ToolDriver>();
            router = driver.GetComponent<GestureInput>().Router;
            Physics.SyncTransforms();
            loop.SetCorrection(Vector2.zero,1);
        }

        [TearDown]
        public void Close() => LoopView.EditorLaunchForNextLoad = false;

        [Test]
        public void RingDomeAndElbow()
        {
            // Even the empty launch profile has a live T5 contact on the nose.
            Assert.Zero(loop.Session.InitialCount);
            router.SelectTool(ToolKind.Vacuum);
            router.SetMode(GestureMode.Tool);
            var pixel = loop.Camera.WorldToScreenPoint(loop.transform.TransformPoint(loop.Control(2).Position));
            router.Handle(1,Phase.Began,pixel,2);
            driver.AdvanceTo(2.2);
            loop.Tick(.2f);
            var pose = driver.LastPose.Value;
            Assert.IsTrue(pose.Valid && pose.Tool == ToolCode.Vacuum);
            Assert.AreEqual(24,pose.Points.Length);
            Assert.Greater(pose.Factors[1],0);
            Assert.IsTrue(loop.GetComponentsInChildren<MeshRenderer>().Any(r => r.enabled &&
                r.sharedMaterial && r.sharedMaterial.shader.name == "Blackheads/Nozzle" &&
                r.GetComponent<MeshFilter>().sharedMesh.vertexCount > 0),
                "A supported T5 contact must draw a persistent nozzle even without a target.");
        }
    }
}
#endif
