using System.Collections.Generic;
using System.Text;
using Blackheads.Gestures;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Blackheads.Tests
{
    public sealed class PortraitImportTests
    {
        const string Root = "Assets/Blackheads/Face/Variant02/";
        const string Hash = "33ad4f602243235a1af35be6fa5ff854b6935e0ec9e688549e1f808a4c612e59";

        static T Load<T>(string name) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(Root+name);
            Assert.IsNotNull(asset,name);
            return asset;
        }

        [Test]
        public void ImportedScaleOrderAndLightMatchCollider()
        {
            var root = Load<GameObject>("Face02.fbx").transform;
            var scale = root.Find("ScaleB").position - root.Find("ScaleA").position;
            Assert.Less((scale-Vector3.right*.01f).magnitude,1e-7f);
            var mesh = root.Find("Face02").GetComponent<MeshFilter>().sharedMesh;
            Assert.AreEqual(Hash,new NoseLayout.Surface(mesh).Fingerprint());
            Assert.AreEqual(625956,mesh.GetIndexCount(0));
            var light = Load<TextAsset>("Visibility.bytes").bytes;
            Assert.AreEqual(64+mesh.vertexCount*4,light.Length);
            Assert.AreEqual(Hash,Encoding.ASCII.GetString(light,0,64));
            var serialized = new SerializedObject(Load<CharacterProfile>("Character.asset"));
            Assert.AreSame(mesh,serialized.FindProperty("mesh").objectReferenceValue);
            Assert.AreSame(Load<TextAsset>("Diagnostic.json"),serialized.FindProperty("bindings").objectReferenceValue);
        }

        [Test]
        public void ExclusionsOverrideTextureAtEveryTriangle()
        {
            var mask = Load<TextAsset>("Eligibility.bytes").bytes;
            Assert.AreEqual(208652*2,mask.Length);
            var counts = new int[4];
            for (int i=0; i<mask.Length/2; i++)
            {
                if (mask[i]>3 || (mask[i]!=0 && mask[i+mask.Length/2]!=0))
                    Assert.Fail("Inconsistent gate "+i);
                counts[mask[i]]++;
            }
            CollectionAssert.AreEqual(new[] {177990,10075,10316,10271},counts);
            foreach (string key in new[] {"nose","left-cheek","right-cheek","Exclude"})
            {
                var tex = Load<Texture2D>(key+".png");
                Assert.AreEqual(FilterMode.Point,tex.filterMode);
                Assert.AreEqual(1,tex.mipmapCount);
                Assert.IsFalse(tex.isReadable);
            }
        }

        [Test]
        public void SkinAndHairHaveNoMissingMapsOrShaderErrors()
        {
            foreach (string key in new[] {"Portrait","Vellus"})
            {
                var mat = Load<Material>(key+".mat");
                var shader = Load<Shader>(key+".shader");
                Assert.AreSame(shader,mat.shader);
                Assert.IsFalse(ShaderUtil.ShaderHasError(shader),key);
                Assert.IsTrue(shader.isSupported);
                if (key=="Vellus") continue;
                Assert.AreEqual(4,mat.passCount);
                foreach (string map in new[] {"Albedo","Normal","Film","Surface","Zones","Central","Macro","MicroHeight","Edges"})
                    Assert.AreSame(Load<Texture2D>(map+".png"),mat.GetTexture("_"+map));
            }
            var scene = new HashSet<string>(AssetDatabase.GetDependencies("Assets/Blackheads/Scenes/Nose.unity"));
            foreach (string file in new[] {"Face02.fbx","Eligibility.bytes","Character.asset","Diagnostic.json",
                "Portrait.mat","Vellus.mat","Vellus.asset","Visibility.bytes"})
                Assert.IsTrue(scene.Contains(Root+file),file);
        }
    }
}
