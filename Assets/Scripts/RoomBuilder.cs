using UnityEngine;

namespace SpatialTheater
{
    /// <summary>Material set created by the editor (Assets/Resources/TheaterMaterials.asset).</summary>
    public class TheaterMaterials : ScriptableObject
    {
        public Material floor;
        public Material wall;
        public Material ceiling;
        public Material screen;
        public Material screenFrame;
        public Material speaker;
        public Material videoScreen;   // Unlit/Texture, receives the VideoPlayer RenderTexture
    }

    public static class TheaterAssets
    {
        static TheaterMaterials _mats;

        public static TheaterMaterials Mats
        {
            get
            {
                if (_mats == null)
                {
                    _mats = Resources.Load<TheaterMaterials>("TheaterMaterials");
                    if (_mats == null) _mats = CreateFallback();
                }
                return _mats;
            }
        }

        static TheaterMaterials CreateFallback()
        {
            var m = ScriptableObject.CreateInstance<TheaterMaterials>();
            m.floor = MakeMat(new Color(0.30f, 0.19f, 0.11f), 0f);
            m.wall = MakeMat(new Color(0.16f, 0.16f, 0.18f), 0f);
            m.ceiling = MakeMat(new Color(0.10f, 0.10f, 0.12f), 0f);
            m.screen = MakeMat(new Color(0.20f, 0.28f, 0.42f), 0.6f);
            m.screenFrame = MakeMat(new Color(0.04f, 0.04f, 0.05f), 0f);
            m.speaker = MakeMat(new Color(0.07f, 0.07f, 0.08f), 0f);
            m.videoScreen = MakeUnlit();
            return m;
        }

        public static Material MakeUnlit()
        {
            Shader sh = Shader.Find("Unlit/Texture");
            if (sh == null) sh = Shader.Find("Standard");
            var mat = new Material(sh);
            mat.color = Color.white;
            return mat;
        }

        public static Material MakeMat(Color c, float emission)
        {
            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            var mat = new Material(sh);
            mat.color = c;
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.2f);
            if (emission > 0f && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", c * emission);
            }
            return mat;
        }
    }

    public static class RoomBuilder
    {
        public const float Width = 9f;       // X: -4.5..4.5
        public const float FrontZ = 2.95f;   // front wall (screen is at z=2.84)
        public const float BackZ = -4.65f;
        public const float Depth = FrontZ - BackZ; // 7.6
        public const float Height = 3.6f;
        public const float ListenerHeight = 1.6f;
        public const float ScreenZ = 2.84f;
        public const float ScreenWidth = 5.6f;
        public const float ScreenHeight = 3.15f;
        public const float ScreenCenterY = 1.7f;

        static GameObject Cube(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<Renderer>();
            if (mat != null) r.sharedMaterial = mat;
            if (!keepCollider)
            {
                var c = go.GetComponent<Collider>();
                if (c != null) Object.Destroy(c);
            }
            return go;
        }

        public static Transform Build(Transform parent)
        {
            var mats = TheaterAssets.Mats;
            var root = new GameObject("Room").transform;
            root.SetParent(parent, false);

            float hw = Width * 0.5f;
            float zc = (FrontZ + BackZ) * 0.5f;

            Cube("Floor", root, new Vector3(0f, -0.05f, zc), new Vector3(Width, 0.1f, Depth), mats.floor);
            Cube("Ceiling", root, new Vector3(0f, Height + 0.05f, zc), new Vector3(Width, 0.1f, Depth), mats.ceiling);
            Cube("WallLeft", root, new Vector3(-hw - 0.05f, Height * 0.5f, zc), new Vector3(0.1f, Height, Depth), mats.wall);
            Cube("WallRight", root, new Vector3(hw + 0.05f, Height * 0.5f, zc), new Vector3(0.1f, Height, Depth), mats.wall);
            Cube("WallFront", root, new Vector3(0f, Height * 0.5f, FrontZ + 0.05f), new Vector3(Width, Height, 0.1f), mats.wall);
            Cube("WallBack", root, new Vector3(0f, Height * 0.5f, BackZ - 0.05f), new Vector3(Width, Height, 0.1f), mats.wall);

            // Acoustic geometry for Steam Audio realtime reflections
            SettingsData sd = SettingsStore.Current;
            AddAcoustic(root.Find("Floor"), sd.roomFloorMat);
            AddAcoustic(root.Find("Ceiling"), sd.roomCeilingMat);
            AddAcoustic(root.Find("WallLeft"), sd.roomWallMat);
            AddAcoustic(root.Find("WallRight"), sd.roomWallMat);
            AddAcoustic(root.Find("WallFront"), sd.roomWallMat);
            AddAcoustic(root.Find("WallBack"), sd.roomWallMat);

            // Screen frame (the screen surface itself is built by ScreenSurface)
            Cube("ScreenFrame", root, new Vector3(0f, ScreenCenterY, ScreenZ + 0.06f),
                new Vector3(ScreenWidth + 0.25f, ScreenHeight + 0.25f, 0.1f), mats.screenFrame);

            // Lighting
            var amb = RenderSettings.ambientMode; // (kept for clarity)
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.24f, 0.25f, 0.29f, 1f);
            RenderSettings.skybox = null;
            RenderSettings.fog = false;

            var dirGo = new GameObject("KeyLight");
            dirGo.transform.SetParent(root, false);
            dirGo.transform.rotation = Quaternion.Euler(48f, -28f, 0f);
            var dl = dirGo.AddComponent<Light>();
            dl.type = LightType.Directional;
            dl.intensity = 0.75f;
            dl.color = new Color(1f, 0.96f, 0.9f);
            dl.shadows = LightShadows.Soft;

            PointLight(root, "ScreenGlow", new Vector3(0f, 2.0f, ScreenZ - 0.7f), new Color(0.55f, 0.68f, 1f), 1.0f, 10f);
            PointLight(root, "RoomLightA", new Vector3(0f, 3.3f, 0.0f), new Color(1f, 0.92f, 0.8f), 0.85f, 10f);
            PointLight(root, "RoomLightB", new Vector3(0f, 3.3f, -3.0f), new Color(1f, 0.88f, 0.75f), 0.6f, 9f);

            return root;
        }

        // ---- v41.12: room acoustic material presets (Steam Audio absorption / scattering) ----
        public static readonly string[] MaterialNames = { "Plaster", "Carpet", "Wood", "Tile", "Glass", "Curtain", "Acoustic" };
        static readonly string[] MaterialLabels = { "石膏墙", "地毯", "木地板", "瓷砖", "玻璃", "窗帘", "吸音板" };

        public static string LabelOf(string name)
        {
            for (int i = 0; i < MaterialNames.Length; i++) if (MaterialNames[i] == name) return MaterialLabels[i];
            return MaterialLabels[0];
        }

        public static string Cycle(string name)
        {
            for (int i = 0; i < MaterialNames.Length; i++)
                if (MaterialNames[i] == name) return MaterialNames[(i + 1) % MaterialNames.Length];
            return MaterialNames[0];
        }

        static SteamAudio.SteamAudioMaterial MakePreset(string name)
        {
            var m = ScriptableObject.CreateInstance<SteamAudio.SteamAudioMaterial>();
            float lo = 0.05f, mid = 0.05f, hi = 0.05f, sc = 0.5f;
            switch ((name ?? "").ToLowerInvariant())
            {
                case "carpet":   lo = 0.15f; mid = 0.35f; hi = 0.55f; sc = 0.25f; break;
                case "wood":     lo = 0.15f; mid = 0.11f; hi = 0.10f; sc = 0.40f; break;
                case "tile":     lo = 0.02f; mid = 0.02f; hi = 0.03f; sc = 0.15f; break;
                case "glass":    lo = 0.04f; mid = 0.03f; hi = 0.02f; sc = 0.10f; break;
                case "curtain":  lo = 0.30f; mid = 0.55f; hi = 0.65f; sc = 0.20f; break;
                case "acoustic": lo = 0.60f; mid = 0.70f; hi = 0.75f; sc = 0.40f; break;
                default:         lo = 0.05f; mid = 0.05f; hi = 0.05f; sc = 0.50f; break; // Plaster
            }
            m.lowFreqAbsorption = lo; m.midFreqAbsorption = mid; m.highFreqAbsorption = hi;
            m.scattering = sc;
            m.lowFreqTransmission = 0f; m.midFreqTransmission = 0f; m.highFreqTransmission = 0f;
            return m;
        }

        static void AddAcoustic(Transform t, string matName)
        {
            if (t == null) return;
            try
            {
                var g = t.gameObject.AddComponent<SteamAudio.SteamAudioGeometry>();
                var m = MakePreset(matName);
                if (m != null) g.material = m;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[ST][Room] acoustic geometry failed on " + t.name + ": " + e.Message);
            }
        }

        /// <summary>Update acoustic materials on the live room geometry. Steam Audio rebuilds the
        /// simulation scene on next load; the selected materials are also persisted for startup.</summary>
        public static void ApplyRuntimeMaterials()
        {
            SettingsData sd = SettingsStore.Current;
            Transform root = null;
            var room = GameObject.Find("Room");
            if (room != null) root = room.transform;
            if (root == null) return;
            ApplyOne(root.Find("Floor"), sd.roomFloorMat);
            ApplyOne(root.Find("Ceiling"), sd.roomCeilingMat);
            ApplyOne(root.Find("WallLeft"), sd.roomWallMat);
            ApplyOne(root.Find("WallRight"), sd.roomWallMat);
            ApplyOne(root.Find("WallFront"), sd.roomWallMat);
            ApplyOne(root.Find("WallBack"), sd.roomWallMat);
            try { SteamAudio.SteamAudioManager.ScheduleCommitScene(); } catch { }
            Debug.Log(string.Format("[ST][Room] materials -> wall={0} floor={1} ceiling={2}",
                sd.roomWallMat, sd.roomFloorMat, sd.roomCeilingMat));
        }

        static void ApplyOne(Transform t, string matName)
        {
            if (t == null) return;
            var g = t.GetComponent<SteamAudio.SteamAudioGeometry>();
            if (g != null) g.material = MakePreset(matName);
        }

        static void PointLight(Transform parent, string name, Vector3 pos, Color color, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
        }

        /// <summary>Adds a visible speaker box + floating channel-name label to a speaker GameObject.</summary>
        public static void AddSpeakerVisual(GameObject speakerGo, ChannelInfo ci)
        {
            var mats = TheaterAssets.Mats;
            // all visual bits live under a single "Visual" child so they can be hidden/shown together
            var visGo = new GameObject("Visual");
            visGo.transform.SetParent(speakerGo.transform, false);
            var visComp = visGo.AddComponent<SpeakerVisual>();

            // some speakers (e.g. FC at z=2.9) sit behind the screen plane: keep the audio position,
            // but draw the visual box in front of the screen so it stays visible.
            Vector3 visualOffset = Vector3.zero;
            if (speakerGo.transform.position.z > ScreenZ - 0.15f)
                // local +Z faces the listener (usually -Z world), so offset must be negated in local space
                visualOffset = new Vector3(0f, 0f, speakerGo.transform.position.z - (ScreenZ - 0.35f));

            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "Box";
            box.transform.SetParent(visGo.transform, false);
            box.transform.localPosition = visualOffset;
            box.transform.localScale = ci.isLfe ? new Vector3(0.45f, 0.45f, 0.45f) : new Vector3(0.3f, 0.42f, 0.26f);
            // visGo faces the listener (yaw only); SpeakerVisual keeps it billboarded toward the
            // camera so the box/driver keeps facing the viewer when "follow camera" is on.
            Vector3 toListener = new Vector3(0f, ListenerHeight, 0f) - speakerGo.transform.position;
            toListener.y = 0f;
            if (toListener.sqrMagnitude > 0.001f)
                visGo.transform.rotation = Quaternion.LookRotation(toListener.normalized, Vector3.up);
            box.GetComponent<Renderer>().sharedMaterial = mats.speaker;
            // keep a (slightly enlarged) collider on the box so placement mode can raycast/drag it
            var col = box.GetComponent<BoxCollider>();
            if (col == null) col = box.AddComponent<BoxCollider>();
            if (col != null) col.size = new Vector3(1.5f, 1.3f, 2.4f);

            // small "driver" dot on the front face for readability
            var dot = GameObject.CreatePrimitive(PrimitiveType.Cube);
            dot.name = "Driver";
            dot.transform.SetParent(box.transform, false);
            dot.transform.localPosition = new Vector3(0f, 0f, 0.51f);
            dot.transform.localScale = new Vector3(0.5f, 0.5f, 0.06f);
            dot.GetComponent<Renderer>().sharedMaterial = mats.wall;
            var dc = dot.GetComponent<Collider>();
            if (dc != null) Object.Destroy(dc);

            var labelGo = new GameObject("Label");
            labelGo.transform.SetParent(visGo.transform, false);
            labelGo.transform.localPosition = visualOffset + new Vector3(0f, 0.38f, 0f);
            var tm = labelGo.AddComponent<TextMesh>();
            tm.font = UiKit.Font;
            tm.fontSize = 64;
            tm.characterSize = 0.02f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(1f, 0.95f, 0.55f, 1f);
            tm.text = ci.name;
            labelGo.AddComponent<Billboard>();
            visComp.SetVisible(SettingsStore.Current.speakerVisible);
        }
    }

    /// <summary>Visibility switch for a speaker's box + label (never touches audio).</summary>
    public class SpeakerVisual : MonoBehaviour
    {
        public bool Visible = true;
        public float yawOffset = 0f;   // v40.2: placement gizmo yaw adjustment (degrees)

        public void SetVisible(bool v)
        {
            Visible = v;
            if (gameObject.activeSelf != v) gameObject.SetActive(v);
        }

        // v41.4: always derive world facing directly (yaw only, upright) instead of caching a
        // home rotation: with "follow camera" ON face the live camera, otherwise face the
        // listener / initial camera center. Setting world rotation also avoids inheriting the
        // speaker root's directivity rotation (which previously doubled the visual yaw).
        void LateUpdate()
        {
            AudioEngine eng = AudioEngine.Instance;
            Camera cam = Camera.main;
            Vector3 target;
            if (eng != null && eng.followCamera && cam != null)
                target = cam.transform.position;
            else
                target = new Vector3(0f, RoomBuilder.ListenerHeight, 0f);
            Vector3 to = target - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.LookRotation(to.normalized, Vector3.up) * Quaternion.Euler(0f, yawOffset, 0f);
        }
    }

    public class Billboard : MonoBehaviour
    {
        void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            transform.rotation = cam.transform.rotation;
        }
    }
}
