using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Blackheads.Face.Editor
{
    public static class DenseSetup
    {
        public static void Build()
        {
            if (!Application.isBatchMode || EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new InvalidOperationException("Run the Windows probe in batch mode.");
            var report = BuildPipeline.BuildPlayer(new[] { NoseSceneBuilder.ScenePath },
                "Builds/A23/Nose.exe",BuildTarget.StandaloneWindows64,BuildOptions.Development);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new InvalidOperationException("Build failed");
            Debug.Log($"A23 development player {report.summary.totalSize} bytes");
        }

        public static void Install()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException();
            var scene = EditorSceneManager.OpenScene(NoseSceneBuilder.ScenePath);
            var view = UnityEngine.Object.FindFirstObjectByType<LoopView>();
            var edit = new SerializedObject(view);
            var table = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Blackheads/Input/NoseLayout.json");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Blackheads/Face/Skin.shader");
            const string path = "Assets/Blackheads/Face/Dense.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat = new Material(shader) { enableInstancing = true };
                mat.SetFloat("_Part",3);
                AssetDatabase.CreateAsset(mat,path);
            }
            if (!table || !mat.enableInstancing || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("Check layout or instancing shader.");
            edit.FindProperty("denseBindings").objectReferenceValue = table;
            edit.FindProperty("denseMaterial").objectReferenceValue = mat;
            edit.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Cannot save Nose.");
        }
    }
}
