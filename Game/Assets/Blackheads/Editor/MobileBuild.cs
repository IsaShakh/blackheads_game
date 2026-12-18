using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Blackheads.Builds
{
    public static class MobileBuild
    {
        public static void BuildInputTest()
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
                    scenes = new[] { "Assets/Blackheads/Input/InputTest.unity" },
                    target = target,
                    locationPathName = output,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException($"InputTest build failed with {report.summary.totalErrors} errors.");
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
