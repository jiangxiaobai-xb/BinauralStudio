using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// "Seaside open-air platform" environment. FFT ocean ported from IanCadle/Ultra-Water (MIT).
    /// Audio engine / speaker coordinates are untouched; this only swaps the visuals.
    /// </summary>
    public class OceanScene : MonoBehaviour
    {
        public const int N = 256;
        const int Cascades = 4;
        static readonly float[] Lengths = { 600f, 85f, 12f, 2.1f };
        const float Loop = 300f;

        // Ultra-Water defaultOceanParams()
        float windSpeed = 6f, windDir = 20f, fetchKm = 120f, spreadBlend = 0.85f, windSwell = 0.12f, gamma = 3.3f;
        float shortFade = 0.04f, capFade = 0.08f, waveScale = 1f, swellScale = 0.35f, swellWind = 7f, swellDir = -15f;
        float swellFetch = 900f, swellSwell = 0.6f, choppiness = 0.85f, foamRecovery = 0.7f;
        public float waveAmp = 0.31f; // 0.15..1.5 user wave-height multiplier
        public float foamOffset = 0.00f; // v42.11: vertical offset (m) of the foam/wet waterline

        // "theater" | "window" (indoor + glass facade + ocean outside) | "ocean" (open platform)
        public string sceneMode = "theater";
        public bool isOcean { get { return sceneMode == "ocean"; } }
        public bool isWindow { get { return sceneMode == "window"; } }
        public static OceanScene Instance;
        void Awake() { Instance = this; }

        /// <summary>Walkable ground height: deck top (0) on the platform, sand elsewhere (ocean mode).</summary>
        public float GroundHeight(float x, float z)
        {
            if (!isOcean) return 0f;
            if (x >= -6.25f && x <= 6.25f && z >= -5.7f && z <= 4.9f) return 0f;
            return BeachHeight(x, z);
        }

        ComputeShader cs;
        int kInit, kEvolve, kFFT, kAssemble;

        RenderTexture h0;
        RenderTexture ping0, ping1, pong0, pong1;
        RenderTexture[,] disp = new RenderTexture[Cascades, 2];
        RenderTexture[,] slope = new RenderTexture[Cascades, 2];
        int parity = 0;
        float simTime = 0f;

        Material oceanMat, skyMat;
        // v42.7: persistent swash/foam history map over the beach (R foam timer, G wet timer)
        Material swashMat;
        RenderTexture swashA, swashB;
        int swashParity;
        const float SwashX0 = -32f, SwashZ0 = -8f, SwashW = 64f, SwashH = 16f;
        Mesh mesh;
        Transform oceanRoot, platformRoot, roomRoot, sunT, sceneRoot, windowRoot;
        Light sun;
        Light keyLight;
        Renderer[] wallRenderers;
        Light[] fillLights;
        float[] fillLightIntensity;
        Material glassMat, mullionMat;
        Camera[] cams;
        float smoothDt = 0.016f;

        // remembered indoor render state
        Color indoorAmbient;
        UnityEngine.Rendering.AmbientMode indoorAmbientMode;
        bool indoorFog;

        public static OceanScene Create(Transform parent)
        {
            var go = new GameObject("OceanScene");
            go.transform.SetParent(parent, false);
            var sc = go.AddComponent<OceanScene>();
            sc.Build();
            return sc;
        }

        void Build()
        {
            sceneRoot = transform;
            roomRoot = transform.parent != null ? transform.parent.Find("Room") : null;
            cs = Resources.Load<ComputeShader>("OceanFFT");
            Shader oceanShader = Resources.Load<Shader>("Ocean");
            // v42: prefer the procedural TOD sky when present, fall back to the legacy OceanSky
            Shader skyShader = Resources.Load<Shader>("TodSky");
            if (skyShader == null) skyShader = Resources.Load<Shader>("OceanSky");
            if (cs == null || oceanShader == null || skyShader == null)
            {
                Debug.LogError("[ST][Ocean] missing compute/shader resource (cs=" + (cs != null) + ")");
                enabled = false;
                return;
            }
            kInit = cs.FindKernel("InitH0");
            kEvolve = cs.FindKernel("Evolve");
            kFFT = cs.FindKernel("FFT");
            kAssemble = cs.FindKernel("Assemble");

            BuildTextures();
            InitSpectrum();
            BuildMaterial(oceanShader, skyShader);
            BuildSwash();
            BuildOceanMesh();
            BuildPlatform();
            BuildSun();
            BuildWindowFacade();

            // cache indoor wall renderers (kept ACTIVE for Steam Audio acoustics; only the renderer is hidden)
            var walls = new System.Collections.Generic.List<Renderer>();
            if (roomRoot != null)
            {
                string[] names = { "WallLeft", "WallRight", "WallBack" };
                for (int i = 0; i < names.Length; i++)
                {
                    var w = roomRoot.Find(names[i]);
                    if (w != null) { var r = w.GetComponent<Renderer>(); if (r != null) walls.Add(r); }
                }
                var kl = roomRoot.Find("KeyLight");
                if (kl != null) keyLight = kl.GetComponent<Light>();
                var fills = new System.Collections.Generic.List<Light>();
                var intens = new System.Collections.Generic.List<float>();
                string[] fnames = { "ScreenGlow", "RoomLightA", "RoomLightB" };
                for (int i = 0; i < fnames.Length; i++)
                {
                    var f = roomRoot.Find(fnames[i]);
                    if (f != null) { var l = f.GetComponent<Light>(); if (l != null) { fills.Add(l); intens.Add(l.intensity); } }
                }
                fillLights = fills.ToArray();
                fillLightIntensity = intens.ToArray();
            }
            wallRenderers = walls.ToArray();

            indoorAmbient = RenderSettings.ambientLight;
            indoorAmbientMode = RenderSettings.ambientMode;
            indoorFog = RenderSettings.fog;
            cams = FindObjectsOfType<Camera>();

            // start hidden
            if (oceanRoot != null) oceanRoot.gameObject.SetActive(false);
            if (platformRoot != null) platformRoot.gameObject.SetActive(false);
            if (windowRoot != null) windowRoot.gameObject.SetActive(false);
            if (sun != null) sun.enabled = false;
        }

        void BuildTextures()
        {
            h0 = NewRT(N, N * Cascades, RenderTextureFormat.ARGBFloat, true, false);
            ping0 = NewRT(N, N * Cascades, RenderTextureFormat.ARGBHalf, true, false);
            ping1 = NewRT(N, N * Cascades, RenderTextureFormat.ARGBHalf, true, false);
            pong0 = NewRT(N, N * Cascades, RenderTextureFormat.ARGBHalf, true, false);
            pong1 = NewRT(N, N * Cascades, RenderTextureFormat.ARGBHalf, true, false);
            for (int c = 0; c < Cascades; c++)
            {
                for (int p = 0; p < 2; p++)
                {
                    disp[c, p] = NewRT(N, N, RenderTextureFormat.ARGBHalf, true, true);
                    slope[c, p] = NewRT(N, N, RenderTextureFormat.ARGBHalf, true, true);
                    ClearRT(disp[c, p], new Color(0f, 0f, 0f, 1f)); // turbulence = 1 -> no foam
                    ClearRT(slope[c, p], new Color(0f, 0f, 0f, 0f));
                }
            }
        }

        static RenderTexture NewRT(int w, int h, RenderTextureFormat fmt, bool randomWrite, bool repeat)
        {
            var rt = new RenderTexture(w, h, 0, fmt, RenderTextureReadWrite.Linear);
            rt.enableRandomWrite = randomWrite;
            rt.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            rt.filterMode = repeat ? FilterMode.Bilinear : FilterMode.Point;
            rt.useMipMap = false;
            rt.Create();
            return rt;
        }

        static void ClearRT(RenderTexture rt, Color c)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(false, true, c);
            RenderTexture.active = prev;
        }

        static void Jonswap(float wind, float fetchKm, out float alpha, out float peakOmega)
        {
            float fetch = fetchKm * 1000f;
            alpha = 0.076f * Mathf.Pow((9.81f * fetch) / (wind * wind), -0.22f);
            peakOmega = 22f * Mathf.Pow((wind * fetch) / (9.81f * 9.81f), -0.33f);
        }

        void InitSpectrum()
        {
            float wa, wp, sa, sp;
            Jonswap(windSpeed, fetchKm, out wa, out wp);
            Jonswap(swellWind, swellFetch, out sa, out sp);
            cs.SetVectorArray("_SpecA", new Vector4[]
            {
                new Vector4(waveScale, windDir * Mathf.Deg2Rad, spreadBlend, windSwell),
                new Vector4(swellScale * waveScale, swellDir * Mathf.Deg2Rad, 1f, swellSwell),
            });
            cs.SetVectorArray("_SpecB", new Vector4[]
            {
                new Vector4(wa, wp, gamma, shortFade),
                new Vector4(sa, sp, gamma, shortFade),
            });
            cs.SetVector("_Length", new Vector4(Lengths[0], Lengths[1], Lengths[2], Lengths[3]));
            cs.SetVector("_Cut", new Vector4(
                (2f * Mathf.PI / Lengths[1]) * 6f,
                (2f * Mathf.PI / Lengths[2]) * 6f,
                (2f * Mathf.PI / Lengths[3]) * 6f, 0f));
            cs.SetFloat("_CapFade", capFade);
            cs.SetInt("_Seed", 1337);
            cs.SetTexture(kInit, "_H0W", h0);
            cs.Dispatch(kInit, N / 8, (N * Cascades) / 8, 1);
        }

        void BuildSwash()
        {
            Shader sh = Resources.Load<Shader>("Swash");
            if (sh == null) sh = Shader.Find("SpatialTheater/Swash");
            if (sh == null) { Debug.LogWarning("[ST][Ocean] Swash shader missing -> shoreline foam stays stateless"); return; }
            swashMat = new Material(sh);
            swashMat.SetVector("_Box", new Vector4(SwashX0, SwashZ0, SwashW, SwashH));
            swashMat.SetFloat("_WaterLevel", -0.5f);
            swashA = MakeSwashRT();
            swashB = MakeSwashRT();
            ClearRT(swashA, new Color(0f, 0f, 0f, 1f));
            ClearRT(swashB, new Color(0f, 0f, 0f, 1f));
            swashParity = 0;
            Shader.SetGlobalTexture("_ST_Swash", swashA);
            Shader.SetGlobalVector("_ST_SwashBox", new Vector4(SwashX0, SwashZ0, 1f / SwashW, 1f / SwashH));
            Shader.SetGlobalFloat("_ST_SwashOn", 1f);
        }

        RenderTexture MakeSwashRT()
        {
            var rt = new RenderTexture(512, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            rt.wrapMode = TextureWrapMode.Clamp;
            rt.filterMode = FilterMode.Bilinear;
            rt.useMipMap = false;
            rt.autoGenerateMips = false;
            rt.Create();
            return rt;
        }

        void SwashStep()
        {
            if (swashMat == null) return;
            RenderTexture src = swashParity == 0 ? swashA : swashB;
            RenderTexture dst = swashParity == 0 ? swashB : swashA;
            swashMat.SetTexture("_Prev", src);
            swashMat.SetFloat("_Dt", Mathf.Clamp(Time.deltaTime, 0f, 0.1f));
            Graphics.Blit(src, dst, swashMat);
            swashParity ^= 1;
            Shader.SetGlobalTexture("_ST_Swash", dst);
        }

        void BuildMaterial(Shader oceanShader, Shader skyShader)
        {
            oceanMat = new Material(oceanShader);
            for (int c = 0; c < Cascades; c++)
            {
                // start with cascade textures; swapped every frame in Update
                oceanMat.SetTexture("_Disp" + c, disp[c, 0]);
                oceanMat.SetTexture("_Slope" + c, slope[c, 0]);
            }
            oceanMat.SetVector("_Lengths", new Vector4(Lengths[0], Lengths[1], Lengths[2], Lengths[3]));
            Shader.SetGlobalTexture("_ST_Disp0", disp[0, 0]);
            Shader.SetGlobalTexture("_ST_Disp1", disp[1, 0]);
            Shader.SetGlobalVector("_ST_Lengths", new Vector4(Lengths[0], Lengths[1], Lengths[2], Lengths[3]));
            Shader.SetGlobalFloat("_ST_WaveAmp", waveAmp);
            Vector3 sunDir = new Vector3(-0.35f, 0.38f, 0.86f).normalized;
            oceanMat.SetVector("_SunDir", sunDir);
            oceanMat.SetFloat("_WaveAmp", waveAmp);
            skyMat = new Material(skyShader);
            skyMat.SetVector("_SunDir", sunDir);
        }

        void BuildOceanMesh()
        {
            int cells = 220;
            float size = 700f;
            var verts = new Vector3[(cells + 1) * (cells + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[cells * cells * 6];
            float half = size * 0.5f;
            for (int z = 0, k = 0; z <= cells; z++)
            {
                for (int x = 0; x <= cells; x++, k++)
                {
                    float fx = (float)x / cells, fz = (float)z / cells;
                    verts[k] = new Vector3(-half + fx * size, 0f, -half + fz * size);
                    uvs[k] = new Vector2(fx, fz);
                }
            }
            int ti = 0;
            for (int z = 0; z < cells; z++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int a = z * (cells + 1) + x;
                    int b = a + 1;
                    int c = a + (cells + 1);
                    int d = c + 1;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
                    tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
                }
            }
            mesh = new Mesh();
            mesh.name = "OceanGrid";
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(size, 60f, size));

            var go = new GameObject("Ocean");
            go.transform.SetParent(sceneRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = oceanMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            oceanRoot = go.transform;
        }

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 scale, Color color, float smooth = 0.15f)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
            var mat = TheaterAssets.MakeMat(color, 0f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smooth);
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        void BuildPlatform()
        {
            var root = new GameObject("OceanPlatform").transform;
            root.SetParent(sceneRoot, false);
            platformRoot = root;
            // wooden deck, top surface at y = 0 (same as the indoor floor)
            Box("Deck", root, new Vector3(0f, -0.16f, -0.4f), new Vector3(12.5f, 0.32f, 10.6f), new Color(0.28f, 0.19f, 0.12f), 0.25f);
            // deck slats for a bit of texture
            for (int i = 0; i < 12; i++)
            {
                float z = -5.3f + i * 0.82f;
                Box("Slat" + i, root, new Vector3(0f, 0.012f, z + 0.4f), new Vector3(12.4f, 0.024f, 0.72f), new Color(0.33f, 0.23f, 0.15f), 0.3f);
            }
            // edge trim
            Box("TrimFront", root, new Vector3(0f, -0.05f, 4.9f), new Vector3(12.7f, 0.42f, 0.18f), new Color(0.20f, 0.14f, 0.09f));
            Box("TrimLeft", root, new Vector3(-6.3f, -0.05f, -0.4f), new Vector3(0.18f, 0.42f, 10.8f), new Color(0.20f, 0.14f, 0.09f));
            Box("TrimRight", root, new Vector3(6.3f, -0.05f, -0.4f), new Vector3(0.18f, 0.42f, 10.8f), new Color(0.20f, 0.14f, 0.09f));
            // low railing posts along the back + sides (keeps the sea view open to the front)
            for (int i = 0; i < 3; i++)
            {
                Box("PostL" + i, root, new Vector3(-6.15f, 0.45f, -4.5f + i * 2.3f), new Vector3(0.08f, 0.9f, 0.08f), new Color(0.16f, 0.11f, 0.07f));
                Box("PostR" + i, root, new Vector3(6.15f, 0.45f, -4.5f + i * 2.3f), new Vector3(0.08f, 0.9f, 0.08f), new Color(0.16f, 0.11f, 0.07f));
            }
            // screen backing (the real screen surface is a sibling created by ScreenSurface)
            Box("ScreenBack", root, new Vector3(0f, RoomBuilder.ScreenCenterY, RoomBuilder.ScreenZ + 0.12f),
                new Vector3(RoomBuilder.ScreenWidth + 0.28f, RoomBuilder.ScreenHeight + 0.28f, 0.12f), new Color(0.03f, 0.03f, 0.04f), 0.2f);
            // two support pillars behind the screen
            Box("ScreenLegL", root, new Vector3(-2.4f, 1.4f, RoomBuilder.ScreenZ + 0.24f), new Vector3(0.12f, 2.8f, 0.12f), new Color(0.10f, 0.10f, 0.11f));
            Box("ScreenLegR", root, new Vector3(2.4f, 1.4f, RoomBuilder.ScreenZ + 0.24f), new Vector3(0.12f, 2.8f, 0.12f), new Color(0.10f, 0.10f, 0.11f));
            BuildBeach(root);
            BuildTrees(root);
            BuildGrass(root);
            BuildDecor(root);
        }

        // ---------------- natural beach terrain -----------------
        public static float BeachShoreZ(float x)
        {
            return -2.0f + 2.5f * (0.5f - 0.5f * Mathf.Cos(x * 0.06f)) + 0.6f * Mathf.Sin(x * 0.19f + 0.5f);
        }

        /// <summary>Sand height at world (x,z); water plane sits at y=-0.5. Land is behind the shore (z < shore), sea in front.</summary>
        public static float BeachHeight(float x, float z)
        {
            float d = BeachShoreZ(x) - z;       // >0 = inland (toward -Z, behind the deck)
            float h;
            if (d < 0f)
            {
                h = -0.55f + d * 0.9f;           // steep drop right off the shore so wave troughs never expose the seabed
                if (h < -9f) h = -9f;
            }
            else if (d < 3f)
            {
                float t = d / 3f;
                h = Mathf.Lerp(-0.55f, 0f, t * t * (3f - 2f * t));
            }
            else
            {
                h = Mathf.Min(1.2f, (d - 3f) * 0.05f);    // low dunes inland
                float bump = Mathf.Clamp01((d - 3f) / 10f);
                h += bump * (Mathf.Sin(x * 0.11f) * 0.16f + Mathf.Sin(z * 0.07f + 1.3f) * 0.12f);
                h += bump * Mathf.Sin(x * 0.47f + z * 0.33f) * 0.04f;
            }
            // keep sand just below the wooden deck so it doesn't poke through
            if (x >= -6.3f && x <= 6.3f && z >= -5.75f && z <= 4.95f && h > -0.07f) h = -0.07f;
            // curve the sand off at the far sides of the bay
            float side = Mathf.Max(0f, Mathf.Abs(x) - 52f);
            h -= side * 0.22f;
            return h;
        }

        void BuildBeach(Transform parent)
        {
            int nx = 200, nz = 180;
            float x0 = -76f, x1 = 76f, z0 = -58f, z1 = 26f;
            var verts = new Vector3[(nx + 1) * (nz + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[nx * nz * 6];
            for (int zi = 0, k = 0; zi <= nz; zi++)
            {
                float z = Mathf.Lerp(z0, z1, (float)zi / nz);
                for (int xi = 0; xi <= nx; xi++, k++)
                {
                    float x = Mathf.Lerp(x0, x1, (float)xi / nx);
                    verts[k] = new Vector3(x, BeachHeight(x, z), z);
                    uvs[k] = new Vector2(x, z);
                }
            }
            int ti = 0;
            for (int zi = 0; zi < nz; zi++)
            {
                for (int xi = 0; xi < nx; xi++)
                {
                    int a = zi * (nx + 1) + xi;
                    int b = a + 1;
                    int c = a + (nx + 1);
                    int d = c + 1;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
                    tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
                }
            }
            var mesh = new Mesh();
            mesh.name = "Beach";
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var go = new GameObject("Beach");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            Shader sh = Resources.Load<Shader>("Sand");
            if (sh == null) sh = Shader.Find("SpatialTheater/Sand");
            Material mat;
            if (sh != null)
            {
                mat = new Material(sh);
                mat.SetFloat("_WaterLevel", -0.5f);
            }
            else
            {
                mat = TheaterAssets.MakeMat(new Color(0.84f, 0.74f, 0.55f), 0f);
            }
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            Debug.Log("[ST][Ocean] beach terrain verts=" + verts.Length + " shader=" + (sh != null ? sh.name : "MISSING"));
        }

        // stylized Sky-like trees & grass tufts on the inland meadow
        void BuildTrees(Transform parent)
        {
            var rng = new System.Random(20261222);
            Color[] canopyCols = {
                new Color(0.33f, 0.60f, 0.27f), new Color(0.42f, 0.70f, 0.30f),
                new Color(0.52f, 0.78f, 0.35f), new Color(0.60f, 0.82f, 0.38f)
            };
            Color trunkCol = new Color(0.38f, 0.27f, 0.18f);
            var cache = new System.Collections.Generic.Dictionary<int, Material>();
            System.Func<Color, Material> matFor = c =>
            {
                int key = Mathf.RoundToInt(c.r * 100) * 10000 + Mathf.RoundToInt(c.g * 100) * 100 + Mathf.RoundToInt(c.b * 100);
                Material m;
                if (!cache.TryGetValue(key, out m))
                {
                    m = TheaterAssets.MakeMat(c, 0f);
                    if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.08f);
                    cache[key] = m;
                }
                return m;
            };
            System.Func<bool, PrimitiveType, string, Vector3, Vector3, Quaternion, Color, GameObject> part = (noCol, type, name, pos, scale, rot, col) =>
            {
                var go = GameObject.CreatePrimitive(type);
                go.name = name;
                go.transform.SetParent(parent, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = rot;
                go.transform.localScale = scale;
                if (noCol) { var colr = go.GetComponent<Collider>(); if (colr != null) Destroy(colr); }
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = matFor(col);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                return go;
            };
            // trees scattered across the meadow (inland only)
            int trees = 26;
            for (int i = 0; i < trees; i++)
            {
                float x = Mathf.Lerp(-44f, 44f, (float)rng.NextDouble());
                float d = Mathf.Lerp(15f, 46f, (float)rng.NextDouble());
                float z = BeachShoreZ(x) - d;
                float gy = BeachHeight(x, z);
                if (gy < -0.1f) { i--; continue; }
                float th = Mathf.Lerp(2.0f, 4.2f, (float)rng.NextDouble());       // trunk height
                float cr = Mathf.Lerp(1.5f, 2.9f, (float)rng.NextDouble());       // canopy radius
                var root = new GameObject("Tree" + i).transform;
                root.SetParent(parent, false);
                root.localPosition = new Vector3(x, gy - 0.1f, z);
                Color cc = canopyCols[rng.Next(canopyCols.Length)];
                // trunk
                part(false, PrimitiveType.Cylinder, "Trunk", new Vector3(0f, th * 0.5f, 0f),
                    new Vector3(0.26f, th * 0.5f, 0.26f), Quaternion.identity, trunkCol).transform.SetParent(root, false);
                // canopy: 3 overlapping soft blobs (stylized, Sky-like)
                for (int k = 0; k < 3; k++)
                {
                    float a = k * 2.1f + (float)rng.NextDouble() * 0.8f;
                    float rr = k == 0 ? cr : cr * 0.68f;
                    Vector3 off = k == 0 ? new Vector3(0f, th + cr * 0.35f, 0f)
                        : new Vector3(Mathf.Cos(a) * cr * 0.45f, th + cr * 0.15f + (k == 1 ? 0.25f : -0.15f), Mathf.Sin(a) * cr * 0.45f);
                    part(false, PrimitiveType.Sphere, "Canopy" + k, off,
                        new Vector3(rr * 2f, rr * 1.75f, rr * 2f), Quaternion.identity, Color.Lerp(cc, canopyCols[(k + i) % canopyCols.Length], 0.35f))
                        .transform.SetParent(root, false);
                }
            }
            // low grass tufts / bushes
            for (int i = 0; i < 50; i++)
            {
                float x = Mathf.Lerp(-46f, 46f, (float)rng.NextDouble());
                float d = Mathf.Lerp(13f, 48f, (float)rng.NextDouble());
                float z = BeachShoreZ(x) - d;
                float gy = BeachHeight(x, z);
                if (gy < -0.05f) continue;
                float s = Mathf.Lerp(0.35f, 0.95f, (float)rng.NextDouble());
                part(true, PrimitiveType.Sphere, "Tuft" + i, new Vector3(x, gy + s * 0.18f, z),
                    new Vector3(s * 2.1f, s * 0.75f, s * 2.1f), Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f),
                    canopyCols[rng.Next(canopyCols.Length)]);
            }
            Debug.Log("[ST][Ocean] trees=" + trees + " tufts=50");
        }

        // swaying grass blades covering the meadow (Sky-style soft green)
        void BuildGrass(Transform parent)
        {
            var rng = new System.Random(778899);
            const int blades = 45000;
            var verts = new Vector3[blades * 5];
            var uvs = new Vector2[blades * 5];
            var cols = new Color[blades * 5];
            var tris = new int[blades * 3 * 3];
            int vi = 0, ti = 0;
            for (int b = 0; b < blades; b++)
            {
                // bias toward the middle of the meadow, denser near the beach edge
                float rx = (float)rng.NextDouble() * 2f - 1f;
                float x = Mathf.Sign(rx) * Mathf.Pow(Mathf.Abs(rx), 1.25f) * 38f;
                float rd = (float)rng.NextDouble();
                float d = 8.2f + Mathf.Pow(rd, 1.35f) * 38f;
                float ramp = Mathf.Clamp01((d - 8.2f) / 4.5f);        // feather the meadow edge
                if ((float)rng.NextDouble() > ramp) continue;
                float z = BeachShoreZ(x) - d;
                float gy = BeachHeight(x, z);
                if (gy < -0.05f) continue;
                float h = Mathf.Lerp(0.24f, 0.56f, (float)rng.NextDouble()) * Mathf.Lerp(0.55f, 1f, Mathf.Clamp01((d - 8.2f) / 5f));
                float w = Mathf.Lerp(0.05f, 0.085f, (float)rng.NextDouble());
                float yaw = (float)rng.NextDouble() * Mathf.PI * 2f;
                float lx = Mathf.Cos(yaw), lz = Mathf.Sin(yaw);      // blade facing / lean dir
                float rx2 = -lz, rz2 = lx;                           // blade width dir
                float lean = Mathf.Lerp(0.10f, 0.38f, (float)rng.NextDouble()) * h;
                Vector3 baseP = new Vector3(x, gy - 0.02f, z);
                Vector3 rightV = new Vector3(rx2, 0f, rz2) * (w * 0.5f);
                Vector3 leanV = new Vector3(lx, 0f, lz) * lean;
                Vector3 bL = baseP - rightV;
                Vector3 bR = baseP + rightV;
                Vector3 mid = baseP + Vector3.up * (h * 0.55f) + leanV * 0.35f;
                Vector3 mL = mid - rightV * 0.68f;
                Vector3 mR = mid + rightV * 0.68f;
                Vector3 tip = baseP + Vector3.up * h + leanV;
                // per-blade tint (brighter / yellower variation)
                float t0 = (float)rng.NextDouble();
                Color c = Color.Lerp(new Color(0.84f, 1.02f, 0.80f), new Color(1.14f, 1.10f, 0.82f), t0);
                int b0 = vi;
                verts[vi] = bL; uvs[vi] = new Vector2(0f, 0f); cols[vi++] = c * 0.82f;
                verts[vi] = bR; uvs[vi] = new Vector2(1f, 0f); cols[vi++] = c * 0.82f;
                verts[vi] = mL; uvs[vi] = new Vector2(0f, 0.55f); cols[vi++] = c;
                verts[vi] = mR; uvs[vi] = new Vector2(1f, 0.55f); cols[vi++] = c;
                verts[vi] = tip; uvs[vi] = new Vector2(0.5f, 1f); cols[vi++] = c * 1.08f;
                tris[ti++] = b0; tris[ti++] = b0 + 1; tris[ti++] = b0 + 2;
                tris[ti++] = b0 + 1; tris[ti++] = b0 + 3; tris[ti++] = b0 + 2;
                tris[ti++] = b0 + 2; tris[ti++] = b0 + 3; tris[ti++] = b0 + 4;
            }
            if (vi == 0) return;
            var mesh = new Mesh();
            mesh.name = "Grass";
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            var v2 = new Vector3[vi];
            var uv2 = new Vector2[vi];
            var c2 = new Color[vi];
            System.Array.Copy(verts, v2, vi);
            System.Array.Copy(uvs, uv2, vi);
            System.Array.Copy(cols, c2, vi);
            var t2 = new int[ti];
            System.Array.Copy(tris, t2, ti);
            mesh.vertices = v2;
            mesh.uv = uv2;
            mesh.colors = c2;
            mesh.triangles = t2;
            mesh.RecalculateBounds();
            var go = new GameObject("Grass");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            Shader sh = Resources.Load<Shader>("Grass");
            if (sh == null) sh = Shader.Find("SpatialTheater/Grass");
            Material mat = sh != null ? new Material(sh) : TheaterAssets.MakeMat(new Color(0.5f, 0.8f, 0.3f), 0f);
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Debug.Log("[ST][Ocean] grass blades=" + (vi / 5) + " shader=" + (sh != null ? sh.name : "MISSING"));
        }

        // Sky-style meadow variety: floating firefly light motes (drift with the wind) + stones
        void BuildDecor(Transform parent)
        {
            var rng = new System.Random(424242);
            // ---- firefly light dots (camera-facing additive quads, one combined mesh)
            const int count = 420;
            var verts = new System.Collections.Generic.List<Vector3>();
            var uvs = new System.Collections.Generic.List<Vector2>();
            var cols = new System.Collections.Generic.List<Color>();
            var tris = new System.Collections.Generic.List<int>();
            Color[] palette = {
                new Color(1.0f, 0.95f, 0.66f),   // warm firefly yellow
                new Color(1.0f, 0.99f, 0.88f),   // soft white
                new Color(1.0f, 0.78f, 0.86f),   // pink glow
                new Color(0.84f, 0.80f, 1.0f),   // lavender
                new Color(0.72f, 0.92f, 1.0f)    // pale cyan
            };
            Vector2[] corners = {
                new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(-0.5f, 0.5f)
            };
            for (int f = 0; f < count; f++)
            {
                float rx = (float)rng.NextDouble() * 2f - 1f;
                float x = Mathf.Sign(rx) * Mathf.Pow(Mathf.Abs(rx), 1.15f) * 36f;
                float d = 9.0f + Mathf.Pow((float)rng.NextDouble(), 1.25f) * 36f;
                float ramp = Mathf.Clamp01((d - 9.0f) / 3f);
                if ((float)rng.NextDouble() > ramp) continue;
                float z = BeachShoreZ(x) - d;
                float gy = BeachHeight(x, z);
                if (gy < -0.05f) continue;
                float h = Mathf.Lerp(0.30f, 1.9f, Mathf.Pow((float)rng.NextDouble(), 1.4f));
                Vector3 center = new Vector3(x, gy + h, z);
                Color c = palette[rng.Next(palette.Length)];
                c.a = (float)rng.NextDouble();      // shader reads phase from alpha
                int b0 = verts.Count;
                for (int k = 0; k < 4; k++)
                {
                    verts.Add(center);
                    uvs.Add(corners[k]);
                    cols.Add(c);
                }
                tris.Add(b0); tris.Add(b0 + 1); tris.Add(b0 + 2);
                tris.Add(b0); tris.Add(b0 + 2); tris.Add(b0 + 3);
            }
            if (verts.Count > 0)
            {
                var mesh = new Mesh();
                mesh.name = "Fireflies";
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetColors(cols);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                var go = new GameObject("Fireflies");
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                Shader sh = Resources.Load<Shader>("Firefly");
                if (sh == null) sh = Shader.Find("SpatialTheater/Firefly");
                Material mat = sh != null ? new Material(sh) : TheaterAssets.MakeMat(new Color(1f, 0.95f, 0.7f), 0f);
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            // ---- stones (soft grey blobs)
            Color stoneA = new Color(0.56f, 0.55f, 0.53f), stoneB = new Color(0.68f, 0.66f, 0.62f);
            for (int i = 0; i < 26; i++)
            {
                float x = Mathf.Lerp(-34f, 34f, (float)rng.NextDouble());
                float d = Mathf.Lerp(10.5f, 40f, (float)rng.NextDouble());
                float z = BeachShoreZ(x) - d;
                float gy = BeachHeight(x, z);
                if (gy < 0f) continue;
                float s = Mathf.Lerp(0.22f, 0.7f, (float)rng.NextDouble());
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "Stone" + i;
                go.transform.SetParent(parent, false);
                go.transform.localPosition = new Vector3(x, gy + s * 0.12f, z);
                go.transform.localRotation = Quaternion.Euler((float)rng.NextDouble() * 20f - 10f, (float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 16f - 8f);
                go.transform.localScale = new Vector3(s * 2.2f, s * 0.85f, s * 1.6f);
                var col = go.GetComponent<Collider>(); if (col != null) Destroy(col);
                var mr = go.GetComponent<Renderer>();
                mr.sharedMaterial = TheaterAssets.MakeMat(Color.Lerp(stoneA, stoneB, (float)rng.NextDouble()), 0f);
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            Debug.Log("[ST][Ocean] decor fireflies=" + (verts.Count / 4) + " stones=26");
        }

        static Material MakeGlass(Color c)
        {
            Shader sh = Resources.Load<Shader>("WindowGlass");
            if (sh == null) sh = Shader.Find("SpatialTheater/WindowGlass");
            Material m;
            if (sh != null)
            {
                m = new Material(sh);
                m.SetColor("_Color", c);
            }
            else
            {
                // fallback: Standard transparent
                sh = Shader.Find("Standard");
                m = new Material(sh);
                m.color = c;
                if (m.HasProperty("_Mode"))
                {
                    m.SetFloat("_Mode", 3f);
                    m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    m.SetInt("_ZWrite", 0);
                    m.DisableKeyword("_ALPHATEST_ON");
                    m.EnableKeyword("_ALPHABLEND_ON");
                    m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    m.renderQueue = 3000;
                }
            }
            if (m.HasProperty("_SunDir"))
                m.SetVector("_SunDir", new Vector3(-0.35f, 0.38f, 0.86f).normalized);
            return m;
        }

        void BuildWindowFacade()
        {
            var root = new GameObject("WindowFacade").transform;
            root.SetParent(sceneRoot, false);
            windowRoot = root;

            glassMat = MakeGlass(new Color(0.62f, 0.80f, 0.94f, 0.14f));
            mullionMat = TheaterAssets.MakeMat(new Color(0.09f, 0.10f, 0.12f), 0f);
            if (mullionMat.HasProperty("_Glossiness")) mullionMat.SetFloat("_Glossiness", 0.75f);
            if (mullionMat.HasProperty("_Metallic")) mullionMat.SetFloat("_Metallic", 0.6f);

            float hw = RoomBuilder.Width * 0.5f;
            float zc = (RoomBuilder.FrontZ + RoomBuilder.BackZ) * 0.5f;
            float depth = RoomBuilder.Depth;
            float h = RoomBuilder.Height;

            // glass panes (left, right, back)
            var gl = Box("GlassLeft", root, new Vector3(-hw - 0.03f, h * 0.5f, zc), new Vector3(0.02f, h, depth), Color.white);
            var gr = Box("GlassRight", root, new Vector3(hw + 0.03f, h * 0.5f, zc), new Vector3(0.02f, h, depth), Color.white);
            var gb = Box("GlassBack", root, new Vector3(0f, h * 0.5f, RoomBuilder.BackZ - 0.03f), new Vector3(RoomBuilder.Width, h, 0.02f), Color.white);
            var glasses = new[] { gl, gr, gb };
            for (int i = 0; i < glasses.Length; i++)
            {
                var r = glasses[i].GetComponent<Renderer>();
                r.sharedMaterial = glassMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }

            // horizontal rails (sill / mid / high / top) on both sides and back
            float[] ys = { 0.06f, 1.22f, 2.42f, h - 0.04f };
            for (int i = 0; i < ys.Length; i++)
            {
                float th = (i == 0) ? 0.12f : 0.06f;
                Box("RailL" + i, root, new Vector3(-hw - 0.03f, ys[i], zc), new Vector3(0.09f, th, depth), Color.white).GetComponent<Renderer>().sharedMaterial = mullionMat;
                Box("RailR" + i, root, new Vector3(hw + 0.03f, ys[i], zc), new Vector3(0.09f, th, depth), Color.white).GetComponent<Renderer>().sharedMaterial = mullionMat;
                Box("RailB" + i, root, new Vector3(0f, ys[i], RoomBuilder.BackZ - 0.03f), new Vector3(RoomBuilder.Width, th, 0.09f), Color.white).GetComponent<Renderer>().sharedMaterial = mullionMat;
            }
            // vertical mullions
            float[] zs = { RoomBuilder.BackZ + 0.04f, -2.15f, 0.35f, RoomBuilder.FrontZ - 0.04f };
            for (int i = 0; i < zs.Length; i++)
            {
                Box("MulL" + i, root, new Vector3(-hw - 0.03f, h * 0.5f, zs[i]), new Vector3(0.11f, h, 0.08f), Color.white).GetComponent<Renderer>().sharedMaterial = mullionMat;
                Box("MulR" + i, root, new Vector3(hw + 0.03f, h * 0.5f, zs[i]), new Vector3(0.11f, h, 0.08f), Color.white).GetComponent<Renderer>().sharedMaterial = mullionMat;
            }
            float[] xs = { -hw + 0.04f, -hw * 0.45f, 0f, hw * 0.45f, hw - 0.04f };
            for (int i = 0; i < xs.Length; i++)
                Box("MulB" + i, root, new Vector3(xs[i], h * 0.5f, RoomBuilder.BackZ - 0.03f), new Vector3(0.08f, h, 0.11f), Color.white).GetComponent<Renderer>().sharedMaterial = mullionMat;
        }

        void BuildSun()
        {
            var go = new GameObject("OceanSun");
            go.transform.SetParent(sceneRoot, false);
            go.transform.rotation = Quaternion.LookRotation(-new Vector3(-0.35f, 0.38f, 0.86f).normalized, Vector3.up);
            sun = go.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.93f, 0.82f);
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;
            sun.enabled = false;
            sunT = go.transform;
        }

        public void SetFoamOffset(float v)
        {
            foamOffset = Mathf.Clamp(v, -0.8f, 1.2f);
            Shader.SetGlobalFloat("_ST_SwashY", foamOffset);
            SettingsStore.Current.foamOffset = foamOffset;
            SettingsStore.MarkDirty();
        }

        public void SetWaveAmp(float v)
        {
            waveAmp = Mathf.Clamp(v, 0.15f, 1.5f);
            if (oceanMat != null) oceanMat.SetFloat("_WaveAmp", waveAmp);
            SettingsStore.Current.waveHeight = waveAmp;
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][Ocean] wave amp -> {0:0.00}", waveAmp));
        }

        // ---- v42: read access for TimeOfDayController -------------------------------
        public bool IsOutdoor { get { return isOcean || isWindow; } }
        public Material SkyMaterial { get { return skyMat; } }
        public Material OceanMaterial { get { return oceanMat; } }
        public Light SunLight { get { return sun; } }
        public static readonly Vector3 DefaultSunDir = new Vector3(-0.35f, 0.38f, 0.86f).normalized;
        public static readonly Color DefaultSunColor = new Color(1f, 0.93f, 0.82f);
        public const float DefaultSunIntensity = 1.25f;
        public static readonly Color DefaultHorizon = new Color(0.62f, 0.74f, 0.86f);
        public static readonly Color DefaultZenith = new Color(0.16f, 0.36f, 0.68f);
        public static readonly Color DefaultDeep = new Color(0.010f, 0.050f, 0.075f);
        public static readonly Color DefaultShallow = new Color(0.03f, 0.16f, 0.20f);
        public const float DefaultFoamBias = 0.35f;

        // ------------------------------------------------------------------ toggle

        public static bool IsValidScene(string mode)
        {
            return mode == "theater" || mode == "window" || mode == "ocean";
        }

        public void SetScene(string mode, bool resetPlacement = true)
        {
            if (!IsValidScene(mode)) mode = "theater";
            string prevMode = sceneMode;
            sceneMode = mode;
            if (resetPlacement && prevMode != mode) SpeakerPlacement.ResetAll("scene:" + prevMode + "->" + mode);
            bool ocean = mode == "ocean";
            bool win = mode == "window";
            bool indoor = mode == "theater";

            SettingsStore.Current.sceneMode = mode;
            SettingsStore.MarkDirty();

            // Room (same objects, same audio geometry). In "window" the room stays fully active;
            // only the side/back wall RENDERERS are hidden behind the glass facade.
            if (roomRoot != null) roomRoot.gameObject.SetActive(!ocean);
            if (wallRenderers != null)
                for (int i = 0; i < wallRenderers.Length; i++)
                    if (wallRenderers[i] != null) wallRenderers[i].enabled = indoor;
            if (windowRoot != null) windowRoot.gameObject.SetActive(win);

            if (oceanRoot != null)
            {
                oceanRoot.gameObject.SetActive(ocean || win);
                oceanRoot.localPosition = new Vector3(0f, -0.5f, 0f);
            }
            if (platformRoot != null) platformRoot.gameObject.SetActive(ocean);
            if (sun != null) sun.enabled = ocean || win;
            if (keyLight != null) keyLight.enabled = indoor;
            if (fillLights != null)
                for (int i = 0; i < fillLights.Length; i++)
                    if (fillLights[i] != null) fillLights[i].intensity = win ? fillLightIntensity[i] * 0.35f : fillLightIntensity[i];

            if (cams == null) cams = FindObjectsOfType<Camera>();
            for (int i = 0; i < cams.Length; i++)
            {
                if (cams[i] == null) continue;
                if (ocean || win)
                {
                    cams[i].clearFlags = CameraClearFlags.Skybox;
                    cams[i].farClipPlane = 3000f;
                }
                else
                {
                    cams[i].clearFlags = CameraClearFlags.SolidColor;
                    cams[i].backgroundColor = new Color(0.02f, 0.02f, 0.03f, 1f);
                    cams[i].farClipPlane = 100f;
                }
            }

            if (ocean || win)
            {
                RenderSettings.skybox = skyMat;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
                RenderSettings.ambientIntensity = 1.0f;
                RenderSettings.fog = false;
            }
            else
            {
                RenderSettings.skybox = null;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = indoorAmbient;
                RenderSettings.fog = indoorFog;
            }
            var omr = oceanRoot != null ? oceanRoot.GetComponentInChildren<Renderer>(true) : null;
            Debug.Log("[ST][Scene] oceanRenderer=" + (omr != null ? (omr.enabled + "/" + omr.gameObject.activeInHierarchy + "/" + (omr.sharedMaterial != null ? omr.sharedMaterial.shader.name : "nomat")) : "null") +
                      " glassMat=" + (glassMat != null ? glassMat.shader.name : "null"));
            Debug.Log("[ST][Scene] " + (ocean ? "ocean" : win ? "window" : "theater") +
                      " mode=" + mode + " room=" + (roomRoot != null && !ocean) +
                      " walls=" + (indoor ? "visible" : "hidden") +
                      " glass=" + win + " oceanMesh=" + (ocean || win));
        }

        // Back-compat wrapper (v5 API)
        public void SetOcean(bool on)
        {
            SetScene(on ? "ocean" : "theater");
        }

        // v42.9 diag: log actual disp samples near the shoreline (-stdiagwave)
        bool diagWave;
        float diagTimer;
        Texture2D diagTex;
        void SampleDisp(string tag, int cascade, float wx, float wz)
        {
            if (diagTex == null) diagTex = new Texture2D(1, 1, TextureFormat.RGBAHalf, false, true);
            var rt = disp[cascade, parity];
            float L = Lengths[cascade];
            float u = Mathf.Repeat(wx / L + 0.5f, 1f), v = Mathf.Repeat(wz / L + 0.5f, 1f);
            int px = Mathf.Clamp((int)(u * N), 0, N - 1), py = Mathf.Clamp((int)(v * N), 0, N - 1);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            diagTex.ReadPixels(new Rect(px, py, 1, 1), 0, 0);
            diagTex.Apply();
            RenderTexture.active = prev;
            Color c = diagTex.GetPixel(0, 0);
            float shoreW = BeachShoreZ(wx);
            float atten = Mathf.Lerp(0.18f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 32f, wz - shoreW)));
            Debug.Log(string.Format("[ST][WaveDiag] {0} c{1} xz=({2:0.0},{3:0.0}) disp=({4:0.000},{5:0.000}) atten={6:0.00} sand={7:0.000} L={8:0}",
                tag, cascade, wx, wz, c.r, c.g, atten, BeachHeight(wx, wz), L));
        }

        void Update()
        {
            if (!(isOcean || isWindow) || cs == null) return;
            if (!diagWave)
            {
                diagWave = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-stdiagwave") >= 0;
            }
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            smoothDt = Mathf.Lerp(smoothDt, dt, 0.1f);
            simTime = (simTime + dt) % Loop;

            // 1) evolve
            cs.SetVector("_Length", new Vector4(Lengths[0], Lengths[1], Lengths[2], Lengths[3]));
            cs.SetFloat("_Time", simTime);
            cs.SetTexture(kEvolve, "_H0", h0);
            cs.SetTexture(kEvolve, "_Out0", ping0);
            cs.SetTexture(kEvolve, "_Out1", ping1);
            cs.Dispatch(kEvolve, N / 8, (N * Cascades) / 8, 1);

            // 2) IFFT: 8 stages horizontal + 8 vertical (ping <-> pong)
            RenderTexture a0 = ping0, a1 = ping1, b0 = pong0, b1 = pong1;
            for (int dir = 0; dir < 2; dir++)
            {
                cs.SetInt("_Vertical", dir);
                for (int s = 1; s <= 8; s++)
                {
                    cs.SetInt("_Sub", 1 << s);
                    cs.SetTexture(kFFT, "_In0", a0);
                    cs.SetTexture(kFFT, "_In1", a1);
                    cs.SetTexture(kFFT, "_Out0", b0);
                    cs.SetTexture(kFFT, "_Out1", b1);
                    cs.Dispatch(kFFT, N / 8, (N * Cascades) / 8, 1);
                    RenderTexture t0 = a0, t1 = a1;
                    a0 = b0; a1 = b1; b0 = t0; b1 = t1;
                }
            }

            // 3) assemble each cascade (foam turbulence carried over from the previous frame)
            int next = parity ^ 1;
            cs.SetFloat("_Lambda", choppiness * Mathf.Lerp(0.45f, 1.15f, Mathf.InverseLerp(0.15f, 1.5f, waveAmp)));
            cs.SetFloat("_Dt", smoothDt);
            cs.SetFloat("_FoamRecovery", foamRecovery);
            for (int c = 0; c < Cascades; c++)
            {
                cs.SetInt("_Cascade", c);
                cs.SetTexture(kAssemble, "_In0", a0);
                cs.SetTexture(kAssemble, "_In1", a1);
                cs.SetTexture(kAssemble, "_Prev", disp[c, parity]);
                cs.SetTexture(kAssemble, "_Disp", disp[c, next]);
                cs.SetTexture(kAssemble, "_Slope", slope[c, next]);
                cs.Dispatch(kAssemble, N / 8, N / 8, 1);
            }
            parity = next;
            for (int c = 0; c < Cascades; c++)
            {
                oceanMat.SetTexture("_Disp" + c, disp[c, parity]);
                oceanMat.SetTexture("_Slope" + c, slope[c, parity]);
            }
            // v42.5: expose the two long-wave cascades so Sand.shader can put shoreline foam on the real wave field
            Shader.SetGlobalTexture("_ST_Disp0", disp[0, parity]);
            Shader.SetGlobalTexture("_ST_Disp1", disp[1, parity]);
            Shader.SetGlobalVector("_ST_Lengths", new Vector4(Lengths[0], Lengths[1], Lengths[2], Lengths[3]));
            Shader.SetGlobalFloat("_ST_WaveAmp", waveAmp);
            Shader.SetGlobalFloat("_ST_SwashY", foamOffset);
            SwashStep();
            if (diagWave && (diagTimer += Time.unscaledDeltaTime) >= 1.0f)
            {
                diagTimer = 0f;
                Debug.Log(string.Format("[ST][WaveDiag] waveAmp={0:0.00} shoreZ(0)={1:0.000}", waveAmp, BeachShoreZ(0f)));
                SampleDisp("shore", 0, 0f, -1.7f);
                SampleDisp("shore", 1, 0f, -1.7f);
                SampleDisp("inland1m", 0, 0f, -2.7f);
                SampleDisp("inland1m", 1, 0f, -2.7f);
                SampleDisp("sea5m", 0, 0f, 3.3f);
                SampleDisp("sea5m", 1, 0f, 3.3f);
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (disp != null) for (int c = 0; c < Cascades; c++) for (int p = 0; p < 2; p++) { if (disp[c, p] != null) disp[c, p].Release(); if (slope[c, p] != null) slope[c, p].Release(); }
            if (swashA != null) swashA.Release();
            if (swashB != null) swashB.Release();
            if (h0 != null) h0.Release();
            if (ping0 != null) ping0.Release();
            if (ping1 != null) ping1.Release();
            if (pong0 != null) pong0.Release();
            if (pong1 != null) pong1.Release();
        }
    }
}
