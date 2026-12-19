using NUnit.Framework;
using UnityEditor;
using Blackheads.Face;

namespace Blackheads.Tests
{
    public class NoseSceneTests
    {
        const string ScenePath = "Assets/Blackheads/Scenes/Nose.unity";

        [Test]
        public void SharedSceneReferencesToolsAndImportedFace()
        {
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath), Is.Not.Null, ScenePath);
            var dependencies = AssetDatabase.GetDependencies(ScenePath);
            foreach (var path in new[] { "Input/Tools.prefab", "Face/Nose.fbx", "Face/Bindings.json",
                         "Face/Anchors.json", "Face/Skin.shader", "Face/Studio.bytes" })
                CollectionAssert.Contains(dependencies, "Assets/Blackheads/" + path);
        }

        [Test]
        public void StudioVisibilityMatchesTheImportedMeshAndRejectsOtherVersions()
        {
            const string root = "Assets/Blackheads/Face/";
            var head = AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(root + "Nose.fbx").transform;
            var face = FaceBinding.Load(head, System.IO.File.ReadAllText(root + "Anchors.json"),
                System.IO.File.ReadAllText(root + "Bindings.json"));
            var mesh = head.Find("Nose_Game").GetComponent<UnityEngine.MeshFilter>().sharedMesh;
            byte[] data = System.IO.File.ReadAllBytes(root + "Studio.bytes");
            Assert.AreEqual(mesh.vertexCount * 4 + face.MeshHash.Length, data.Length);
            Assert.AreEqual(face.MeshHash, System.Text.Encoding.ASCII.GetString(data, 0, face.MeshHash.Length));
            data[0] ^= 1;
            Assert.Throws<System.IO.InvalidDataException>(() => ContactSurface.Create(mesh, null, data, face.MeshHash));
        }

        [Test]
        public void SkinIncludesContactInAllPasses()
        {
            const string path = "Assets/Blackheads/Face/Skin.shader";
            var shader = AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(path);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
            Assert.That(System.IO.File.ReadAllText(path), Does.Contain("#include \"Contact.hlsl\""));
            var material = new UnityEngine.Material(shader);
            try
            {
                foreach (var pass in new[] { "Forward", "DepthOnly", "DepthNormals", "ShadowCaster" })
                    Assert.That(material.FindPass(pass), Is.GreaterThanOrEqualTo(0), pass);
            }
            finally { UnityEngine.Object.DestroyImmediate(material); }
        }
    }
}
