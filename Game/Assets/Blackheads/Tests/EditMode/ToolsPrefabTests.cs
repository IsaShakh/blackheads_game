using System.Linq;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Blackheads.Tests
{
    public class ToolsPrefabTests
    {
        private const string InputFolder = "Assets/Blackheads/Input/";

        [Test]
        public void ToolsOwnsInputAndUiWithoutTestSceneObjects()
        {
            var tools = AssetDatabase.LoadAssetAtPath<GameObject>(InputFolder + "Tools.prefab");
            Assert.That(tools, Is.Not.Null);
            var input = tools.GetComponentsInChildren<GestureInput>(true).Single();
            Assert.That(input.gameObject, Is.EqualTo(tools));
            Assert.That(input.GetComponent<SessionSettingsView>(), Is.Not.Null);
            Assert.That(input.GetComponent<ISessionScene>(), Is.Not.Null);
            var system = tools.GetComponentsInChildren<EventSystem>(true).Single();
            Assert.That(system.GetComponent<InputSystemUIInputModule>(), Is.Not.Null);
            Assert.That(tools.GetComponentsInChildren<GraphicRaycaster>(true), Has.Length.EqualTo(1));
            Assert.That(tools.GetComponentsInChildren<Button>(true), Has.Length.EqualTo(2));
            Assert.That(tools.GetComponentsInChildren<TestSurfaceView>(true), Is.Empty);
            Assert.That(tools.GetComponentsInChildren<Camera>(true), Is.Empty);
            Assert.That(tools.GetComponentsInChildren<Renderer>(true), Is.Empty);
            Assert.That(tools.GetComponentsInChildren<Collider>(true), Is.Empty);
        }

        [Test]
        public void InputTestExercisesTheSharedToolsPrefab()
        {
            var scene = EditorSceneManager.OpenPreviewScene(InputFolder + "InputTest.unity");
            try
            {
                var input = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<GestureInput>(true)).Single();
                Assert.That(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(input),
                    Is.EqualTo(InputFolder + "Tools.prefab"));
                Assert.That(input.GetComponent<TestSurfaceView>(), Is.Not.Null);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
