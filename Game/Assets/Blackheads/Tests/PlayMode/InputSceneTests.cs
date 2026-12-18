using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Blackheads.Tests
{
    public class InputSceneTests
    {
        [UnityTest]
        public IEnumerator InputTestHasSurfaceInFrontOfCamera()
        {
            yield return SceneManager.LoadSceneAsync("Assets/Blackheads/Input/InputTest.unity");

            var camera = Camera.main;
            Assert.That(camera, Is.Not.Null);
            var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
            Assert.That(Physics.Raycast(ray, camera.farClipPlane), Is.True);
        }
    }
}
