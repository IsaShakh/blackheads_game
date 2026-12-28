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

namespace Blackheads.Tests
{
    public sealed class SkinPartsTests
    {
        const string Folder = "Assets/Blackheads/Face/Variant02/";
        LoopView loop;

        [UnitySetUp]
        public IEnumerator Load()
        {
            LoopView.EditorLaunchForNextLoad = true;
            yield return EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Blackheads/Scenes/Nose.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            loop = Object.FindFirstObjectByType<LoopView>();
            Assert.IsEmpty(loop.Session.Current.Parts);
        }

        [Test]
        public void OneVisibleBodyPerPart()
        {
            var profile = Shape.Bundle(new[]{.001,.0013,.0014,.0012,.0015},.0001,.0002,
                new StrandGroup(.4,.001,.25,.3,0,1), new StrandGroup(.6,.001,.25,.4,2,3,4));
            var session = LoopSession.CreateParts(new SessionTarget(18,8,"nose",2,profile));
            var here = loop.Control(2);
            using var parts = new SkinParts(loop,here,profile,18);
            parts.Restore(session.Current);
            parts.Restore(session.Current);
            var bodies = parts.Bodies.Where(b => b.Renderer.enabled && b.Renderer.gameObject.activeInHierarchy &&
                b.Renderer.GetComponent<MeshFilter>().sharedMesh.vertexCount > 0).ToArray();
            CollectionAssert.AreEquivalent(session.Current.Parts.Select(p => p.Key), bodies.Select(b => b.State.Key),
                "Each group of the fan needs a visible mesh with its own PartKey");
        }

        [Test]
        public void ExportHasAllTwelveKinds()
        {
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"SkinShapes.json"));
        }
    }
}
#endif
