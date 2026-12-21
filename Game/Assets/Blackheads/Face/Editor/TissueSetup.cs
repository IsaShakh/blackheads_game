using System;
using System.IO;
using Blackheads.Gestures;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Blackheads.Face.Editor
{
    public static class TissueSetup
    {
        internal const string Folder = "Assets/Blackheads/Face/Tissue/";

        public static void Install()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Run the installer in batch mode.");
            var importer = (TextureImporter)AssetImporter.GetAtPath(Folder+"Nonwoven.png");
            importer.sRGBTexture = false;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(Folder+"Cotton.shader");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new InvalidDataException("Cotton shader failed");
            var material = AssetDatabase.LoadAssetAtPath<Material>(Folder+"Cotton.mat");
            if (!material)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material,Folder+"Cotton.mat");
            }
            material.SetTexture("_Nonwoven",AssetDatabase.LoadAssetAtPath<Texture2D>(Folder+"Nonwoven.png"));
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);

            var scene = EditorSceneManager.OpenScene(NoseSceneBuilder.ScenePath);
            var loop = Object.FindFirstObjectByType<LoopView>();
            if (!loop.TryGetComponent<TissueView>(out var view)) view = loop.gameObject.AddComponent<TissueView>();
            var data = new SerializedObject(view);
            Set("loop",loop);
            Set("surface",loop.GetComponentInChildren<MeshCollider>());
            Set("input",Object.FindFirstObjectByType<GestureInput>());
            Set("sheet",AssetDatabase.LoadAssetAtPath<TextAsset>(Folder+"Sheet.bytes"));
            Set("cotton",material);
            data.ApplyModifiedPropertiesWithoutUndo();
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException(scene.path);
            Debug.Log($"A2.1 installed on {loop.name}, {SystemInfo.graphicsDeviceName}, {QualitySettings.renderPipeline}");

            void Set(string key, Object value)
            {
                if (!value) throw new InvalidDataException(key);
                data.FindProperty(key).objectReferenceValue = value;
            }
        }
    }
}
