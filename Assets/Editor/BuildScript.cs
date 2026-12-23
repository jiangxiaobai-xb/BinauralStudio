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

        static void CopyComplianceFiles(string outDir)
        {
            // v41.9: ship license texts, third-party notices and the GPL source offer with the player
            string proj = Path.GetDirectoryName(Application.dataPath);
            string[] files = { "LICENSE", "THIRD_PARTY_NOTICES.md", "GPL_SOURCE_OFFER.md" };
            foreach (string f in files)
            {
                string src = Path.Combine(proj, f);
                if (File.Exists(src)) File.Copy(src, Path.Combine(outDir, f), true);
                else Debug.LogWarning("[ST][Editor] compliance file missing: " + src);
            }
            string manual = Path.Combine(proj, "manual_zh.md"); // synced copy of 使用说明.md (ASCII name avoids encoding issues)
            if (File.Exists(manual))
            {
                File.Copy(manual, Path.Combine(outDir, "MANUAL_zh.md"), true);
                File.Copy(manual, Path.Combine(outDir, "MANUAL_zh.txt"), true);
            }
            else Debug.LogWarning("[ST][Editor] manual missing: " + manual);
            string licDir = Path.Combine(proj, "LICENSES");
            string outLic = Path.Combine(outDir, "LICENSES");
            if (Directory.Exists(licDir))
            {
                Directory.CreateDirectory(outLic);
                foreach (string f in Directory.GetFiles(licDir))
                    File.Copy(f, Path.Combine(outLic, Path.GetFileName(f)), true);
            }
            else Debug.LogWarning("[ST][Editor] LICENSES directory missing: " + licDir);
            Debug.Log("[ST][Editor] compliance files copied to " + outDir);
        }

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
                CopyComplianceFiles(outDir);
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
