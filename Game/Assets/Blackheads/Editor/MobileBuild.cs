using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Blackheads.Builds
{
    public static class MobileBuild
    {
        public static void BuildInputTest() => Build("Assets/Blackheads/Input/InputTest.unity");

        public static void BuildSelectedScene() => Build(Environment.GetEnvironmentVariable("BLACKHEADS_SCENE"));

        private static void Build(string scene)
        {
            var target = EditorUserBuildSettings.activeBuildTarget;
            if (target != BuildTarget.Android && target != BuildTarget.iOS)
                throw new BuildFailedException("Select Android or iOS as the build target.");

            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-buildOutput");
            if (index < 0 || index + 1 >= args.Length || args[index + 1].StartsWith("-"))
                throw new BuildFailedException("Specify --output for the APK or Xcode project.");

            var output = Path.GetFullPath(args[index + 1]);
            if (target == BuildTarget.Android &&
                !output.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException("Android output must end in .apk.");

            if (string.IsNullOrEmpty(scene) || !scene.StartsWith("Assets/", StringComparison.Ordinal) ||
                !scene.EndsWith(".unity", StringComparison.Ordinal) || !AssetDatabase.LoadAssetAtPath<SceneAsset>(scene))
                throw new BuildFailedException($"Missing or invalid scene: {scene}");

            var selected = EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
            foreach (var root in selected.GetRootGameObjects())
            foreach (var node in root.GetComponentsInChildren<Transform>(true))
            {
                var item = node.gameObject;
                if (PrefabUtility.IsPrefabAssetMissing(item) || GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item) > 0)
                    throw new BuildFailedException($"{scene}: missing prefab or script on {item.name}.");
            }

            Debug.Log($"[MobileBuild] {target} | {scene} | {output}");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            var bundle = EditorUserBuildSettings.buildAppBundle;
            var export = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            try
            {
                if (target == BuildTarget.Android)
                {
                    EditorUserBuildSettings.buildAppBundle = false;
                    EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
                }

                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scene },
                    target = target,
                    locationPathName = output,
                    options = BuildOptions.StrictMode
                });
                if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors > 0)
                    throw new BuildFailedException($"{scene}: {target} build failed with {report.summary.totalErrors} errors.");
            }
            finally
            {
                if (target == BuildTarget.Android)
                {
                    EditorUserBuildSettings.buildAppBundle = bundle;
                    EditorUserBuildSettings.exportAsGoogleAndroidProject = export;
                }
            }
        }
    }
}
