using System;
using System.IO;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v40: makes sure LibVLCSharp's native resolver points at the folder that actually contains
    /// libvlc.dll / libvlccore.dll before any VLCMediaPlayer.Awake runs.
    ///
    /// In the Editor the native libs live in Assets/VLCUnity/Plugins/Windows/x86_64.
    /// In a Windows standalone build Unity copies them to &lt;app&gt;_Data/Plugins/x86_64.
    /// LibVLCSharp's own default lookup can miss the build location, so we initialize explicitly.
    /// </summary>
    public static class VLCBootstrap
    {
        public static bool Initialized { get; private set; }
        public static string LibDirectory { get; private set; }
        public static string Error { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void OnBeforeSceneLoad()
        {
            EnsureInitialized();
        }

        public static bool EnsureInitialized()
        {
            if (Initialized) return true;
            try
            {
                string dir = FindLibDirectory();
                if (dir == null)
                {
                    Error = "libvlc.dll not found (editor: Assets/VLCUnity/Plugins/Windows/x86_64, build: Plugins/x86_64)";
                    Debug.LogWarning("[ST][VLC] Core.Initialize skipped: " + Error);
                    return false;
                }
                LibVLCSharp.Shared.Core.Initialize(dir);
                LibDirectory = dir;
                Initialized = true;
                // tell VLCUnity's own CreateLibVLC() not to call Core.Initialize again
                Environment.SetEnvironmentVariable("ST_VLC_DIR", dir);
                Environment.SetEnvironmentVariable("ST_VLC_INIT", "1");
                Debug.Log("[ST][VLC] Core.Initialize ok dir=" + dir);
                return true;
            }
            catch (Exception e)
            {
                Error = e.GetType().Name + ": " + e.Message;
                Debug.LogWarning("[ST][VLC] Core.Initialize failed: " + Error);
                return false;
            }
        }

        static string FindLibDirectory()
        {
            string env = Environment.GetEnvironmentVariable("ST_VLC_DIR");
            if (TryDir(env)) return env;

            string data = Application.dataPath;
            // Editor
            string d = Path.Combine(data, "VLCUnity", "Plugins", "Windows", "x86_64");
            if (TryDir(d)) return d;
            // Standalone Windows x64 (Unity flattens native plugins here)
            d = Path.Combine(data, "Plugins", "x86_64");
            if (TryDir(d)) return d;
            // Some build layouts keep the platform subfolder
            d = Path.Combine(data, "Plugins", "Windows", "x86_64");
            if (TryDir(d)) return d;
            d = Path.Combine(data, "Plugins");
            if (TryDir(d)) return d;
            return null;
        }

        static bool TryDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                return File.Exists(Path.Combine(dir, "libvlc.dll")) &&
                       File.Exists(Path.Combine(dir, "libvlccore.dll"));
            }
            catch { return false; }
        }
    }
}
