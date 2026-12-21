using Blackheads.Face;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Blackheads.Tests
{
    public class TissueAssetTests
    {
        const string Root = "Assets/Blackheads/Face/";
        const string Folder = Root+"Tissue/";

        [Test]
        public void SceneIncludesOneOpaqueFabricMaterialWithLinearRepeatingFibres()
        {
            var dependencies = AssetDatabase.GetDependencies("Assets/Blackheads/Scenes/Nose.unity");
            foreach (var name in new[] {"Cotton.mat","Cotton.shader","Sheet.bytes","Nonwoven.png"})
                CollectionAssert.Contains(dependencies,Folder+name);
            var cotton = AssetDatabase.LoadAssetAtPath<Material>(Folder+"Cotton.mat");
            Assert.IsFalse(ShaderUtil.ShaderHasError(cotton.shader));
            foreach (var pass in new[] {"Forward","DepthOnly","DepthNormals","ShadowCaster"})
                Assert.That(cotton.FindPass(pass),Is.GreaterThanOrEqualTo(0));
            var map = cotton.GetTexture("_Nonwoven");
            Assert.That(map.width,Is.EqualTo(1024));
            Assert.That(map.wrapMode,Is.EqualTo(TextureWrapMode.Repeat));
            Assert.IsFalse(((TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(map))).sRGBTexture);
        }

        [Test]
        public void RegistrationIsOnWorkingPanelOfOneClosedSheet()
        {
            var head = AssetDatabase.LoadAssetAtPath<GameObject>(Root+"Nose.fbx");
            var skin = head.transform.Find("Nose_Game").GetComponent<MeshFilter>().sharedMesh;
            using var sheet = new TissueSheet(AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"Sheet.bytes"),skin);
            var mesh = sheet.Mesh;
            Assert.AreEqual(1,mesh.subMeshCount);
            Assert.That(mesh.GetIndexCount(0)/3,Is.LessThan(32000));
            var rest = new System.Collections.Generic.List<Vector4>();
            mesh.GetUVs(0,rest);
            var indices = mesh.triangles;
            var edges = new System.Collections.Generic.HashSet<(int,int)>();
            for (int i = 0; i < indices.Length; ++i)
            {
                int next = i%3 == 2 ? i-2 : i+1;
                Assert.IsTrue(edges.Add((indices[i],indices[next])));
            }
            foreach (var pair in edges) Assert.IsTrue(edges.Contains((pair.Item2,pair.Item1)));
            int start = sheet.Ink.Triangle*3;
            Vector4 point = default;
            for (int i = 0; i < 3; i++)
                point += rest[indices[start+i]]*sheet.Ink.Weights[i];
            Assert.That(point.x,Is.EqualTo(4.329065f).Within(.00001f));
            Assert.That(point.z,Is.EqualTo(1.746846f).Within(.00001f));
            Assert.That(point.y,Is.EqualTo(1.3719f).Within(.05f));
        }
    }
}
