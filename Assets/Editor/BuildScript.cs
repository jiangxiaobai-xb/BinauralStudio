using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace SpatialTheater.EditorTools
{
    /// <summary>
    /// -executeMethod SpatialTheater.EditorTools.BuildScript.BuildWindows
    /// Outputs Build/SpatialTheater.exe (Windows x64).
    /// </summary>
    public static class BuildScript
    {
        public const string OutputDir = "Build";
        public const string ExeName = "SpatialTheater.exe";

        public static void BuildWindows()
        {
            try
            {
                // always regenerate scene + settings so a build is self-contained
                SceneBuilder.BuildScene();

                PlayerSettings.companyName = "SpatialTheater";
                PlayerSettings.productName = "SpatialTheater";
                PlayerSettings.defaultScreenWidth = 1920;
                PlayerSettings.defaultScreenHeight = 1080;
                PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
                PlayerSettings.resizableWindow = true;
                PlayerSettings.runInBackground = true;
                PlayerSettings.usePlayerLog = true;
                PlayerSettings.forceSingleInstance = false;
                PlayerSettings.visibleInBackground = true;
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Standalone, "com.spatialtheater.app");

                QualitySettings.antiAliasing = 4;
                QualitySettings.vSyncCount = 1;

                // v41.4: optional alternate output dir so a build can run while an older exe is still open
                string outDir = Environment.GetEnvironmentVariable("ST_OUTPUT_DIR");
                if (string.IsNullOrEmpty(outDir)) outDir = OutputDir;
                Directory.CreateDirectory(outDir);
                string exePath = Path.Combine(outDir, ExeName).Replace('\\', '/');

                var opts = new BuildPlayerOptions
                {
                    scenes = new[] { SceneBuilder.ScenePath },
                    locationPathName = exePath,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.None
                };

                Debug.Log("[ST][Editor] Building Windows player -> " + exePath);
                BuildReport report = BuildPipeline.BuildPlayer(opts);
                var s = report.summary;
                Debug.Log(string.Format("[ST][Editor] Build result={0} errors={1} warnings={2} size={3:F1}MB time={4:F1}s",
                    s.result, s.totalErrors, s.totalWarnings, s.totalSize / (1024f * 1024f), s.totalTime.TotalSeconds));

                if (s.result != BuildResult.Succeeded)
                {
                    Debug.LogError("[ST][Editor] BUILD FAILED: " + s.result);
                    EditorApplication.Exit(1);
                    return;
                }
                Debug.Log("[ST][Editor] BUILD OK -> " + exePath);
            }
            catch (Exception e)
            {
                Debug.LogError("[ST][Editor] Build exception: " + e);
                EditorApplication.Exit(1);
            }
        }
    }
}
