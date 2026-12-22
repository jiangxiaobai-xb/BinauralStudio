using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SpatialTheater.EditorTools
{
    /// <summary>
    /// Batch-mode entry points:
    ///   -executeMethod SpatialTheater.EditorTools.SceneBuilder.BuildScene
    /// Creates materials + the Theater scene (with the bootstrap component) and registers it in Build Settings.
    /// </summary>
    public static class SceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/Theater.unity";
        public const string MaterialDir = "Assets/Resources/Materials";
        public const string MaterialsAssetPath = "Assets/Resources/TheaterMaterials.asset";

        public static void BuildScene()
        {
            try
            {
                SetupSpatializer();
                EnsureSteamAudioSettings();
                CreateMaterials();
                BuildSceneAsset();
                ConfigureXR();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[ST][Editor] SceneBuilder done -> " + ScenePath);
            }
            catch (Exception e)
            {
                Debug.LogError("[ST][Editor] SceneBuilder failed: " + e);
                EditorApplication.Exit(1);
            }
        }

        static void SetupSpatializer()
        {
            var objs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/AudioManager.asset");
            if (objs == null || objs.Length == 0)
            {
                Debug.LogWarning("[ST][Editor] AudioManager.asset not found");
                return;
            }
            var so = new SerializedObject(objs[0]);
            var p = so.FindProperty("m_SpatializerPlugin");
            if (p != null)
            {
                p.stringValue = "Steam Audio Spatializer";
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(objs[0]);
                Debug.Log("[ST][Editor] Spatializer plugin set to: " + p.stringValue);
            }
            else
            {
                Debug.LogWarning("[ST][Editor] m_SpatializerPlugin property not found");
            }
        }

        static Material MakeOrUpdate(string name, Color color, float glossiness, Color? emission)
        {
            Directory.CreateDirectory(MaterialDir);
            string path = MaterialDir + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader sh = Shader.Find("Standard");
                if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = color;
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", glossiness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (emission.HasValue && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission.Value);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>
        /// Steam Audio's SteamAudioManager auto-initializes before scene load and dereferences
        /// SteamAudioSettings.Singleton.SOFAFiles. In a player build the settings asset must exist
        /// (otherwise CreateInstance leaves SOFAFiles null -> NullReferenceException).
        /// </summary>
        static void EnsureSteamAudioSettings()
        {
            try
            {
                const string path = "Assets/Plugins/SteamAudio/Resources/SteamAudioSettings.asset";
                if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path) == null)
                {
                    var s = SteamAudio.SteamAudioSettings.Singleton; // editor getter creates + saves the asset
                    AssetDatabase.SaveAssets();
                    Debug.Log("[ST][Editor] SteamAudioSettings asset created: " + (s != null) + " -> " + path);
                }
                else
                {
                    Debug.Log("[ST][Editor] SteamAudioSettings asset present");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Editor] EnsureSteamAudioSettings failed: " + e.Message);
            }
        }

        static Material MakeUnlitOrUpdate(string name)
        {
            Directory.CreateDirectory(MaterialDir);
            string path = MaterialDir + "/" + name + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                Shader sh = Shader.Find("Unlit/Texture");
                if (sh == null) sh = Shader.Find("Standard");
                mat = new Material(sh);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.color = Color.white;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static void CreateMaterials()
        {
            Directory.CreateDirectory("Assets/Resources");
            var set = AssetDatabase.LoadAssetAtPath<TheaterMaterials>(MaterialsAssetPath);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<TheaterMaterials>();
                AssetDatabase.CreateAsset(set, MaterialsAssetPath);
            }

            set.floor = MakeOrUpdate("floor", new Color(0.34f, 0.21f, 0.12f), 0.35f, null);
            set.wall = MakeOrUpdate("wall", new Color(0.16f, 0.16f, 0.18f), 0.1f, null);
            set.ceiling = MakeOrUpdate("ceiling", new Color(0.09f, 0.09f, 0.11f), 0.05f, null);
            set.screen = MakeOrUpdate("screen", new Color(0.06f, 0.09f, 0.14f), 0.8f, new Color(0.30f, 0.42f, 0.62f) * 1.0f);
            set.screenFrame = MakeOrUpdate("screenFrame", new Color(0.03f, 0.03f, 0.04f), 0.2f, null);
            set.speaker = MakeOrUpdate("speaker", new Color(0.06f, 0.06f, 0.07f), 0.25f, null);
            set.videoScreen = MakeUnlitOrUpdate("videoScreen");
            EditorUtility.SetDirty(set);
            Debug.Log("[ST][Editor] Materials ready in " + MaterialDir);
        }

        static void BuildSceneAsset()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var root = new GameObject("SpatialTheater");
            root.AddComponent<TheaterBootstrap>();

            Directory.CreateDirectory("Assets/Scenes");
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new Exception("failed to save scene " + ScenePath);

            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            Debug.Log("[ST][Editor] Scene saved and added to build settings");
        }

        static void ConfigureXR()
        {
            try
            {
#if UNITY_EDITOR
                const string dir = "Assets/XR";
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget bt = null;
                EditorBuildSettings.TryGetConfigObject(UnityEngine.XR.Management.XRGeneralSettings.k_SettingsKey, out bt);
                if (bt == null)
                {
                    bt = ScriptableObject.CreateInstance<UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget>();
                    AssetDatabase.CreateAsset(bt, dir + "/XRGeneralSettingsPerBuildTarget.asset");
                    EditorBuildSettings.AddConfigObject(UnityEngine.XR.Management.XRGeneralSettings.k_SettingsKey, bt, true);
                }

                var group = BuildTargetGroup.Standalone;
                if (!bt.HasSettingsForBuildTarget(group))
                    bt.CreateDefaultSettingsForBuildTarget(group);
                if (!bt.HasManagerSettingsForBuildTarget(group))
                    bt.CreateDefaultManagerSettingsForBuildTarget(group);

                var general = bt.SettingsForBuildTarget(group);
                if (general != null)
                {
                    general.InitManagerOnStart = true;
                    EditorUtility.SetDirty(general);
                }
                var manager = bt.ManagerSettingsForBuildTarget(group);
                if (manager != null)
                {
                    bool assigned = false;
                    foreach (var l in manager.activeLoaders)
                        if (l != null && l.GetType().Name == "OpenXRLoader") assigned = true;
                    if (!assigned)
                    {
                        assigned = UnityEditor.XR.Management.Metadata.XRPackageMetadataStore.AssignLoader(
                            manager, "UnityEngine.XR.OpenXR.OpenXRLoader", group);
                    }
                    Debug.Log("[ST][Editor] XR manager settings: loaderAssigned=" + assigned +
                              " activeLoaders=" + manager.activeLoaders.Count);
                    EditorUtility.SetDirty(manager);
                }

                // ---- OpenXR features: at least one controller interaction profile must be enabled
                UnityEditor.XR.OpenXR.Features.FeatureHelpers.RefreshFeatures(group);
                var oxr = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(group);
                if (oxr != null)
                {
                    var wanted = new System.Collections.Generic.HashSet<string>
                    {
                        "OculusTouchControllerProfile", "ValveIndexControllerProfile",
                        "HTCViveControllerProfile", "MicrosoftMotionControllerProfile",
                        "KHRSimpleControllerProfile", "MetaQuestTouchProControllerProfile"
                    };
                    int enabledCount = 0, totalCount = 0;
                    foreach (var f in oxr.GetFeatures<UnityEngine.XR.OpenXR.Features.OpenXRFeature>())
                    {
                        if (f == null) continue;
                        totalCount++;
                        string typeName = f.GetType().Name;
                        if (!wanted.Contains(typeName)) continue;
                        if (!f.enabled)
                        {
                            f.enabled = true;
                            EditorUtility.SetDirty(f);
                        }
                        enabledCount++;
                    }
                    EditorUtility.SetDirty(oxr);
                    Debug.Log("[ST][Editor] OpenXR features enabled: " + enabledCount +
                              " (total features: " + totalCount + ")");
                }
                else
                {
                    Debug.LogWarning("[ST][Editor] OpenXRSettings object not found");
                }
#endif
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Editor] ConfigureXR failed (VR config left as is): " + e.Message);
            }
        }
    }
}
