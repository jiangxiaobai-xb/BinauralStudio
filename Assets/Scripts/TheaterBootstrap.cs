using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;

namespace SpatialTheater
{
    /// <summary>
    /// Scene entry point. Builds room + rigs + audio engine + UI at runtime, then loads
    /// the file given on the command line (or via the in-app browser).
    /// </summary>
    public class TheaterBootstrap : MonoBehaviour
    {
        public AudioEngine engine;
        bool webTest;
        public TheaterUI ui;
        public DesktopRig desktopRig;
        public GodView godView;
        int cliTab = -1;   // v42.29: -tab=exp|mix|eq|trans|preset|tod|keys (for automated screenshots)
        public XRRig xrRig;
        public ModeSwitcher switcher;
        public ScreenSurface screen;
        public LyricsView lyrics;
        public OceanScene oceanScene;
        public TimeOfDayController tod;
        bool placeTest, placeVerify, ambiTest, trackTest, progSeekTest, vidSnapTest;
        public PlacementController placer;

        public bool busy;
        volatile bool bgDlgReady;
        bool bgDlgBusy;
        string bgDlgPath;
        readonly object bgDlgLock = new object();
        Texture2D lineBgTex;
        string lineBgTexPath;
        public bool admExporting;
        public float admExportStart;
        public string statusLine = "";
        public float progress;
        public string errorText = "";
        public bool autoPlay = true;
        public bool selfTest = false;
        public string lastPath = "";
        // ---- v40: probe result + selected audio stream
        public MediaInfo currentInfo;
        public string dvNotice = "";
        public int audioTrack = 0;
        // ---- v37: playlist / transport / A-B / sleep
        public List<string> playlist = new List<string>();
        public int playlistIndex = -1;
        public int playMode = 0;                 // 0 seq, 1 repeat all, 2 repeat one, 3 shuffle
        public int abState = 0;                  // 0 off, 1 A set, 2 A-B active
        public float abA = -1f, abB = -1f;
        public float sleepRemain = 0f;           // seconds, 0 = off
        bool sleepActive = false;
        float sleepPrevDb = -6f;
        float posSaveTimer = 0f;
        List<SubtitleCue> subs = new List<SubtitleCue>();
        int subIdx = -1;
        public int testChannel = 1;
        public int rtWidth = 3840;
        public int rtHeight = 2160;
        float syncCooldown = 0f;
        float syncLogTimer = 0f;
        float cacheCleanupTimer = 0f;
        float memLogTimer = 0f;
        string lastDecodeDir;
        // v41.7: ADM/Atmos temporarily ignores the global "force all channels" preference;
        // a deliberate double-click can force it on for the current file only.
        bool admForceAll = false;
        string admForcePath = null;
        bool admModeActive = false;
        public bool AdmForceAll { get { return admForceAll && !string.IsNullOrEmpty(lastPath) && string.Equals(lastPath, admForcePath, StringComparison.OrdinalIgnoreCase); } }
        public bool IsAdmMode { get { return admModeActive || (currentInfo != null && currentInfo.adm != null); } }
        public static bool verboseLog = false; // -stverbose: periodic [ST][Sync]/[ST][Level]/memory logs
        bool demoWalk = false;
        bool hasCamPose = false;
        float camX, camZ, camYaw, camPitch;
        volatile bool cancelDecode = false;
        string pendingPath = null;
        bool settingsTest = false;
        bool bassTest = false;
        float cliRange = -1f;
        float cliReverb = -1f;
        bool summonOnStart = false;
        bool cliGodView = false;
        float resumeTime = -1f;
        bool resumePlay = false;
        bool enterPlaceOnLoad = false;
        // v41.13: first-run guide + built-in channel location diagnostic
        bool diagnosticActive = false;
        bool diagnosticLoading = false;
        bool diagnosticSawPlayback = false;
        bool diagnosticMode = false;
        public bool DiagnosticActive { get { return diagnosticActive; } }

        void Awake()
        {
            Application.targetFrameRate = 90;
            Debug.Log("[ST] Awake: SpatialTheater starting");
            foreach (string a in Environment.GetCommandLineArgs())
                if (a == "-stverbose") verboseLog = true;

            // ---- v2 batch A: persistent settings
            SettingsData st = SettingsStore.Load();
            playlist = new List<string>(st.playlist ?? new string[0]);
            playlistIndex = Mathf.Clamp(st.playlistIndex, -1, Mathf.Max(-1, playlist.Count - 1));
            playMode = st.playMode;
            foreach (string a in Environment.GetCommandLineArgs())
                if (a == "-allch") { st.forceAllChannels = true; Debug.Log("[ST][AllCh] -allch CLI flag -> ON"); }
            // v42.26: god-view reflection ray CLI overrides (for automated checks)
            foreach (string a in Environment.GetCommandLineArgs())
            {
                if (a == "-godray") st.godRayTrace = true;
                else if (a == "-godrayoff") st.godRayTrace = false;
                else if (a == "-godraymode=0") st.godRayMode = 0;
                else if (a == "-godraymode=1") st.godRayMode = 1;
                else if (a == "-godrayalways") st.godRayAlways = true;
                else if (a == "-godfield") st.godField = true;
                else if (a == "-godfieldmode=0") st.godFieldMode = 0;
                else if (a == "-godfieldmode=1") st.godFieldMode = 1;
                else if (a == "-godfieldmode=2") st.godFieldMode = 2;
                else if (a == "-godfieldmode=3") st.godFieldMode = 3;
                else if (a == "-godfieldblocker") st.godFieldBlocker = true;
                else if (a == "-godview") cliGodView = true;
                else if (a == "-tab=exp") cliTab = 1;
                else if (a == "-tab=mix") cliTab = 0;
                else if (a == "-tab=eq") cliTab = 2;
                else if (a == "-tab=trans") cliTab = 3;
                else if (a == "-tab=preset") cliTab = 4;
                else if (a == "-tab=tod") cliTab = 5;
                else if (a == "-tab=keys") cliTab = 6;
            }
            if (st.godRayTrace) Debug.Log("[ST][Ray] -godray CLI -> ON mode=" + st.godRayMode);

            // enforce the decoded-PCM cache budget in the background
            System.Threading.ThreadPool.QueueUserWorkItem(_ => Decoder.CleanupCache(null));

            // -out=binaural|5.1|7.1 : output routing override (real speaker layout mapping)
            foreach (string a in Environment.GetCommandLineArgs())
            {
                if (a != null && a.StartsWith("-outforce="))
                {
                    forceOutput = true;
                }
                if (a != null && a.StartsWith("-out="))
                {
                    string om = a.Substring(5).Trim();
                    if (om == "5.1" || om == "7.1" || om == "binaural") { st.outputMode = om; Debug.Log("[ST][Out] -out CLI -> " + om); }
                }
            }
            Debug.Log(string.Format("[ST][Out] audio device: speakerMode={0} driverCaps={1} outRate={2}",
                AudioSettings.speakerMode, AudioSettings.driverCapabilities, AudioSettings.outputSampleRate));

            // -cam=x,z,yaw,pitch : start pose (used for automated screenshots)
            foreach (string a in Environment.GetCommandLineArgs())
            {
                if (a == null) continue;
                if (a == "-stdemo") demoWalk = true;
                if (a == "-summon") summonOnStart = true;
                if (a.StartsWith("-range="))
                {
                    float rv;
                    if (float.TryParse(a.Substring(7), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out rv))
                        cliRange = rv;
                }
                if (a.StartsWith("-reverb="))
                {
                    float rv;
                    if (float.TryParse(a.Substring(8), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out rv))
                        cliReverb = rv;
                }
                if (a.StartsWith("-cam="))
                {
                    string[] p = a.Substring(5).Split(',');
                    float fx, fz, fy, fp;
                    if (p.Length >= 3 &&
                        float.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fx) &&
                        float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fz) &&
                        float.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fy))
                    {
                        fp = 0f;
                        if (p.Length >= 4)
                            float.TryParse(p[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out fp);
                        camX = fx; camZ = fz; camYaw = fy; camPitch = fp; hasCamPose = true;
                    }
                }
            }

            // -rt=4096x2048 / -rt=7680x4320 : override the screen RenderTexture size
            bool rtFromCli = false;
            foreach (string a in Environment.GetCommandLineArgs())
            {
                if (a != null && a.StartsWith("-rt="))
                {
                    string[] parts = a.Substring(4).Split('x', 'X');
                    int w, h;
                    if (parts.Length == 2 && int.TryParse(parts[0], out w) && int.TryParse(parts[1], out h) && w >= 320 && h >= 240)
                    {
                        rtWidth = w;
                        rtHeight = h;
                        rtFromCli = true;
                    }
                }
            }
            if (!rtFromCli)
            {
                rtWidth = st.rtWidth;
                rtHeight = st.rtHeight;
            }
            SettingsStore.Current.rtWidth = rtWidth;
            SettingsStore.Current.rtHeight = rtHeight;


            var roomRoot = RoomBuilder.Build(transform);

            screen = new GameObject("ScreenSurface").AddComponent<ScreenSurface>();
            screen.transform.SetParent(transform, false);
            screen.Build(transform, rtWidth, rtHeight);

            // ---- desktop rig
            var drGo = new GameObject("DesktopRig");
            var dcamGo = new GameObject("DesktopCamera");
            dcamGo.tag = "MainCamera";
            var dcam = dcamGo.AddComponent<Camera>();
            dcam.clearFlags = CameraClearFlags.SolidColor;
            dcam.backgroundColor = new Color(0.02f, 0.02f, 0.03f, 1f);
            dcam.fieldOfView = 78f;
            dcam.nearClipPlane = 0.05f;
            dcam.farClipPlane = 100f;
            var dheadGo = new GameObject("HeadAudio");
            dheadGo.transform.SetParent(dcamGo.transform, false);
            dheadGo.AddComponent<AudioListener>();
            try { dheadGo.AddComponent<SteamAudio.SteamAudioListener>(); } catch { }
            desktopRig = drGo.AddComponent<DesktopRig>();
            desktopRig.Build(dcam);
            var gvGo = new GameObject("GodView");
            godView = gvGo.AddComponent<GodView>();
            godView.Build(desktopRig, roomRoot);

            // ---- XR rig
            var xrGo = new GameObject("XRRig");
            var xcamGo = new GameObject("XRCamera");
            xcamGo.tag = "Untagged";
            var xcam = xcamGo.AddComponent<Camera>();
            xcam.clearFlags = CameraClearFlags.SolidColor;
            xcam.backgroundColor = new Color(0.02f, 0.02f, 0.03f, 1f);
            xcam.nearClipPlane = 0.05f;
            xcam.farClipPlane = 100f;
            var xlistener = xcamGo.AddComponent<AudioListener>();
            try { xcamGo.AddComponent<SteamAudio.SteamAudioListener>(); } catch { }
            xrRig = xrGo.AddComponent<XRRig>();
            xrRig.Build(xcam, xlistener);

            // ---- audio engine (v2: dB gain, bass management, delays from settings)
            var engGo = new GameObject("AudioEngine");
            engine = engGo.AddComponent<AudioEngine>();
            engine.masterDb = st.masterDb;
            engine.masterMuted = st.masterMuted;
            engine.bassEnabled = st.bassManagement;
            engine.bassCrossover = st.bassCrossover;
            engine.bassLfeTrim = Mathf.Pow(10f, Mathf.Clamp(st.bassTrimDb, 0f, 18f) / 20f);
            engine.reverbMix = Mathf.Clamp01(st.reverbMix);
            if (st.eqGainsDb != null && st.eqGainsDb.Length == AudioEngine.EqBandCount)
                Array.Copy(st.eqGainsDb, engine.eqGainsDb, AudioEngine.EqBandCount);

            // ---- UI
            if (FindObjectOfType<EventSystem>() == null)
            {
                var es = new GameObject("EventSystem");
                es.AddComponent<EventSystem>();
                es.AddComponent<StandaloneInputModule>();
            }
            var uiGo = new GameObject("TheaterUI");
            ui = uiGo.AddComponent<TheaterUI>();
            ui.Build(engine, this);
            if (cliTab >= 0) ui.ShowTab(cliTab);

            // ---- v39: speaker placement mode controller (P key / SPATIAL card button)
            var pgo = new GameObject("PlacementController");
            placer = pgo.AddComponent<PlacementController>();
            placer.engine = engine;
            placer.rig = desktopRig;
            placer.ui = ui;
            placer.cam = dcam;
            ui.placer = placer;

            // ---- v42.26: god-view reflection ray visualisation (experimental, phase A)
            var rtGo = new GameObject("GodRayTrace");
            var rayTrace = rtGo.AddComponent<GodRayTrace>();
            rayTrace.engine = engine;
            rayTrace.placement = placer;
            rayTrace.rig = desktopRig;
            if (godView != null) godView.rayTrace = rayTrace;
            // ---- v42.31: god-view sound field heat map (experimental, phase B)
            var fmGo = new GameObject("GodFieldMap");
            var fieldMap = fmGo.AddComponent<GodFieldMap>();
            fieldMap.engine = engine;
            fieldMap.rig = desktopRig;
            if (godView != null) godView.fieldMap = fieldMap;
            if (cliGodView) Invoke("CliEnterGodView", 3.0f);

            // ---- lyric page on the big screen
            var lvGo = new GameObject("LyricsView");
            lvGo.transform.SetParent(transform, false);
            lyrics = lvGo.AddComponent<LyricsView>();
            lyrics.Build(engine);

            // ---- mode switching
            switcher = gameObject.AddComponent<ModeSwitcher>();
            switcher.Build(desktopRig, xrRig);

            // ---- optional seaside platform environment (FFT ocean)
            oceanScene = OceanScene.Create(transform);
            // ---- v42: time-of-day sky / lighting (driven from the settings + the TOD tab)
            tod = TimeOfDayController.Create(transform, oceanScene);
            ui.tod = tod;

            string spatializer = "?";
            try { spatializer = AudioSettings.GetSpatializerPluginName(); } catch { }
            if (hasCamPose && desktopRig != null)
            {
                desktopRig.ApplyPose(camX, camZ, camYaw, camPitch);
                Debug.Log(string.Format("[ST][Demo] initial pose x={0:F2} z={1:F2} yaw={2:F1} pitch={3:F1}", camX, camZ, camYaw, camPitch));
            }
            Debug.Log("[ST] Awake done: spatializer=" + spatializer +
                      " outputRate=" + AudioSettings.outputSampleRate +
                      " hmd=" + UnityEngine.XR.XRSettings.isDeviceActive);
        }

        void Start()
        {
            try { var dd = gameObject.AddComponent<DragDropBridge>(); dd.controller = this; } catch { }
            string[] args = Environment.GetCommandLineArgs();
            string file = null;
            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "-sttest") { selfTest = true; continue; }
                if (a == "-stsettest") { settingsTest = true; continue; }
                if (a == "-stbasstest") { bassTest = true; continue; }
                if (a == "-stplacetest") { placeTest = true; continue; }
                if (a == "-place") { enterPlaceOnLoad = true; continue; }
                if (a == "-noautoplay") { autoPlay = false; continue; }
                if (a == "-stplaceverify") { placeVerify = true; continue; }
                if (a == "-stambitest") { ambiTest = true; continue; }
                if (a == "-sttracktest") { trackTest = true; continue; }
                if (a == "-stprogseek") { progSeekTest = true; continue; }
                if (a == "-stvidsnap") { vidSnapTest = true; continue; }
                if (a == "-stwebtest") { webTest = true; continue; }
                if (a == "-scene=ocean") { SettingsStore.Current.sceneMode = "ocean"; continue; }
                if (a == "-scene=window") { SettingsStore.Current.sceneMode = "window"; continue; }
                if (a == "-scene=theater") { SettingsStore.Current.sceneMode = "theater"; continue; }
                if (a == "-todoff") { if (tod != null) tod.SetEnabled(false); continue; }
                if (a.StartsWith("-tod="))
                {
                    float th;
                    if (tod != null && float.TryParse(a.Substring(5), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out th)) tod.SetHour(th);
                    continue;
                }
                if (a == "-todflow") { if (tod != null) tod.SetFlow(true); continue; }
                if (a.StartsWith("-")) continue;
                if (file == null) file = a;
            }
            if (webTest) Invoke("RunWebTest", 2.5f);

            if (!string.IsNullOrEmpty(file))
            {
                Debug.Log("[ST] Command-line file: " + file);
                if (!File.Exists(file))
                {
                    Fail("找不到文件: " + file);
                    return;
                }
                StartCoroutine(LoadRoutine(file, selfTest));
            }
            else
            {
                string lf = SettingsStore.Current.lastFile;
                if (SettingsStore.Current.lineInputEnabled && LineInput.HasDevices)
                {
                    Debug.Log("[ST][Line] auto-resume virtual sound card (lineInputEnabled=true)");
                    StartCoroutine(AutoStartLineInput());
                }
                else if (!string.IsNullOrEmpty(lf) && File.Exists(lf))
                {
                    Debug.Log("[ST][Settings] auto-resume lastFile: " + lf);
                    if (SettingsStore.Current.lastPosition > 1f)
                    {
                        resumeTime = SettingsStore.Current.lastPosition;
                        resumePlay = false;
                        Debug.Log(string.Format("[ST][Settings] resume position {0:F1}s (paused)", resumeTime));
                    }
                    if (playlistIndex < 0 && playlist != null) playlistIndex = playlist.IndexOf(lf);
                    StartCoroutine(LoadRoutine(lf, selfTest));
                }
                else if (SettingsStore.Current.lineInputEnabled && LineInput.HasDevices)
                {
                    Debug.Log("[ST][Line] auto-resume virtual sound card (lineInputEnabled=true)");
                    StartCoroutine(AutoStartLineInput());
                }
                else
                {
                    Debug.Log("[ST] No input file on command line; press O to browse.");
                }
            }

            // v41.13: first-run guide (skip for automated/CLI test modes)
            bool suppressGuide = selfTest || settingsTest || bassTest || placeTest || placeVerify || ambiTest || trackTest || progSeekTest || vidSnapTest || demoWalk;
            if (!SettingsStore.Current.firstRunDone && !suppressGuide && ui != null)
            {
                Debug.Log("[ST][Guide] first run -> show welcome guide");
                ui.ShowGuideOverlay();
            }

            if (SettingsStore.Current.screenMode == "window")
                StartCoroutine(ApplyWindowMode());

            // restore saved VR/desktop mode
            if (SettingsStore.Current.mode == "vr" && switcher != null && !ModeSwitcher.IsVR)
            {
                switcher.SetMode(true);
                Debug.Log("[ST][Settings] restored mode=vr");
            }

            if (demoWalk) StartCoroutine(DemoWalkRoutine());

            if (oceanScene != null)
            {
                string sm = SettingsStore.Current.sceneMode;
                if (!OceanScene.IsValidScene(sm)) sm = "theater";
                oceanScene.SetScene(sm, false);
                oceanScene.SetWaveAmp(SettingsStore.Current.waveHeight);
                oceanScene.SetFoamOffset(SettingsStore.Current.foamOffset);
                Debug.Log("[ST][Scene] start scene=" + sm);
            }
        }

        IEnumerator ApplyWindowMode()
        {
            yield return new WaitForSeconds(0.5f);
            try
            {
                Screen.SetResolution(SettingsStore.Current.windowWidth, SettingsStore.Current.windowHeight, FullScreenMode.Windowed);
                Debug.Log("[ST][Settings] restored window mode " + SettingsStore.Current.windowWidth + "x" + SettingsStore.Current.windowHeight);
            }
            catch (Exception e) { Debug.LogWarning("[ST][Settings] window mode failed: " + e.Message); }
        }

        /// <summary>-stdemo: drives the desktop rig through the same MoveStep/TurnStep path WASD + mouse use.</summary>
        IEnumerator DemoWalkRoutine()
        {
            yield return new WaitForSeconds(3f);
            if (desktopRig == null) yield break;
            Vector3 p0 = desktopRig.transform.position;
            Debug.Log(string.Format("[ST][Demo] walk start pos=({0:F2},{1:F2}) yaw={2:F1}", p0.x, p0.z, desktopRig.yaw));
            float t = 0f;
            while (t < 1.2f)
            {
                desktopRig.MoveStep(1f, 0f, desktopRig.runSpeed * 0.6f, Time.deltaTime); // strafe right (D)
                desktopRig.TurnStep(25f * Time.deltaTime, 0f);                          // mouse look right
                t += Time.deltaTime;
                yield return null;
            }
            Vector3 p1 = desktopRig.transform.position;
            Debug.Log(string.Format("[ST][Demo] walk done pos=({0:F2},{1:F2}) yaw={2:F1} moved={3:F2}m",
                p1.x, p1.z, desktopRig.yaw, Vector3.Distance(p0, p1)));
        }

        void QueueLoad(string path)
        {
            if (busy)
            {
                Debug.Log("[ST][Decode] cancel current load, switch to: " + path);
                pendingPath = path;
                cancelDecode = true;
                return;
            }
            errorText = "";
            StartCoroutine(LoadRoutine(path, false));
        }

        static readonly string[] QueueExts = {
            ".wav", ".flac", ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".ac3", ".dts", ".mka",
            ".mp4", ".mkv", ".mov", ".webm", ".ts", ".m2ts", ".m4v"
        };
        static bool IsQueueMedia(string p)
        {
            string e = (Path.GetExtension(p) ?? "").ToLowerInvariant();
            return Array.IndexOf(QueueExts, e) >= 0;
        }
        static bool IsM3u(string p)
        {
            string e = (Path.GetExtension(p) ?? "").ToLowerInvariant();
            return e == ".m3u" || e == ".m3u8";
        }

        /// <summary>Public entry: opening a file also (re)builds the queue from its folder or m3u.</summary>
        public void LoadFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (IsM3u(path)) { ImportM3u(path); return; }
            if (playlist == null) playlist = new List<string>();
            int idx = playlist.IndexOf(path);
            if (idx < 0)
            {
                playlist.Clear();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    var files = new List<string>();
                    try
                    {
                        foreach (string f in Directory.GetFiles(dir))
                            if (IsQueueMedia(f)) files.Add(f);
                    }
                    catch (Exception e) { Debug.LogWarning("[ST][Queue] scan failed: " + e.Message); }
                    files.Sort(StringComparer.OrdinalIgnoreCase);
                    playlist.AddRange(files);
                }
                idx = playlist.IndexOf(path);
                if (idx < 0) { playlist.Insert(0, path); idx = 0; }
                playlistIndex = idx;
                PersistQueue();
                Debug.Log("[ST][Queue] rebuilt from folder count=" + playlist.Count + " idx=" + playlistIndex);
            }
            else playlistIndex = idx;
            QueueLoad(path);
        }

        public void ImportM3u(string m3uPath)
        {
            try
            {
                string baseDir = Path.GetDirectoryName(m3uPath) ?? "";
                var list = new List<string>();
                foreach (string raw in File.ReadAllLines(m3uPath))
                {
                    string line = (raw ?? "").Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    string p = Path.IsPathRooted(line) ? line : Path.Combine(baseDir, line);
                    try { p = Path.GetFullPath(p); } catch { }
                    if (File.Exists(p) && IsQueueMedia(p)) list.Add(p);
                }
                if (list.Count == 0) { Debug.LogWarning("[ST][Queue] m3u empty: " + m3uPath); return; }
                playlist = list;
                playlistIndex = 0;
                PersistQueue();
                Debug.Log("[ST][Queue] m3u imported count=" + playlist.Count + " <- " + m3uPath);
                QueueLoad(playlist[0]);
            }
            catch (Exception e) { Debug.LogError("[ST][Queue] m3u import failed: " + e.Message); }
        }

        public void PersistQueue()
        {
            SettingsData st = SettingsStore.Current;
            st.playlist = playlist != null ? playlist.ToArray() : new string[0];
            st.playlistIndex = playlistIndex;
            st.playMode = playMode;
            SettingsStore.MarkDirty();
        }

        void PlayQueueAt(int idx)
        {
            if (playlist == null || playlist.Count == 0) return;
            idx = ((idx % playlist.Count) + playlist.Count) % playlist.Count;
            playlistIndex = idx;
            PersistQueue();
            Debug.Log("[ST][Queue] play " + (idx + 1) + "/" + playlist.Count + ": " + Path.GetFileName(playlist[idx]));
            QueueLoad(playlist[idx]);
        }

        public void NextTrack(bool auto)
        {
            if (playlist == null || playlist.Count == 0) return;
            if (playMode == 2) { PlayQueueAt(playlistIndex); return; }
            if (playMode == 3)
            {
                int r = playlistIndex;
                if (playlist.Count > 1) while (r == playlistIndex) r = UnityEngine.Random.Range(0, playlist.Count);
                PlayQueueAt(r); return;
            }
            int n = playlistIndex + 1;
            if (n >= playlist.Count)
            {
                if (playMode == 1) n = 0;
                else if (auto) { Debug.Log("[ST][Queue] end of playlist"); StopPlayback(); return; }
                else n = 0;
            }
            PlayQueueAt(n);
        }

        public void PlayAt(int idx) { PlayQueueAt(idx); }

        public void RemoveQueueAt(int idx)
        {
            if (playlist == null || idx < 0 || idx >= playlist.Count) return;
            playlist.RemoveAt(idx);
            if (idx < playlistIndex) playlistIndex--;
            if (playlistIndex >= playlist.Count) playlistIndex = Mathf.Max(-1, playlist.Count - 1);
            PersistQueue();
            Debug.Log("[ST][Queue] removed " + (idx + 1) + " left=" + playlist.Count);
        }

        public void MoveQueueItem(int idx, int dir)
        {
            if (playlist == null) return;
            int j = idx + dir;
            if (idx < 0 || idx >= playlist.Count || j < 0 || j >= playlist.Count) return;
            string a = playlist[idx];
            playlist[idx] = playlist[j]; playlist[j] = a;
            if (playlistIndex == idx) playlistIndex = j;
            else if (playlistIndex == j) playlistIndex = idx;
            PersistQueue();
        }

        public void SaveTunePreset(int i)
        {
            if (i < 0 || i > 2) return;
            SettingsData st = SettingsStore.Current;
            var p = st.tunePresets[i] ?? new TunePreset();
            p.used = true; p.masterDb = engine != null ? engine.masterDb : st.masterDb;
            p.bassManagement = st.bassManagement; p.bassCrossover = st.bassCrossover;
            p.eqGainsDb = (float[])st.eqGainsDb.Clone();
            p.channelDb = (float[])st.channelDb.Clone();
            p.channelMute = (bool[])st.channelMute.Clone();
            p.channelDelayMs = (float[])st.channelDelayMs.Clone();
            st.tunePresets[i] = p;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][Preset] tune saved #" + (i + 1));
        }

        public void LoadTunePreset(int i)
        {
            if (i < 0 || i > 2) return;
            SettingsData st = SettingsStore.Current;
            var p = st.tunePresets[i];
            if (p == null || !p.used) { Debug.Log("[ST][Preset] tune #" + (i + 1) + " empty"); return; }
            st.bassManagement = p.bassManagement; st.bassCrossover = p.bassCrossover;
            for (int k = 0; k < 12; k++) st.eqGainsDb[k] = (p.eqGainsDb != null && k < p.eqGainsDb.Length) ? p.eqGainsDb[k] : 0f;
            int n = Mathf.Max(st.channelDb.Length, p.channelDb != null ? p.channelDb.Length : 0);
            if (n > 0)
            {
                var nd = new float[n]; var nm = new bool[n]; var ndl = new float[n];
                for (int k = 0; k < n; k++)
                {
                    nd[k] = (p.channelDb != null && k < p.channelDb.Length) ? p.channelDb[k] : 0f;
                    nm[k] = (p.channelMute != null && k < p.channelMute.Length) && p.channelMute[k];
                    ndl[k] = (p.channelDelayMs != null && k < p.channelDelayMs.Length) ? p.channelDelayMs[k] : 0f;
                }
                st.channelDb = nd; st.channelMute = nm; st.channelDelayMs = ndl;
            }
            if (engine != null)
            {
                engine.bassCrossover = p.bassCrossover;
                engine.SetBass(p.bassManagement);
                for (int k = 0; k < 12; k++) engine.SetEqGain(k, st.eqGainsDb[k]);
                for (int k = 0; k < engine.voices.Count && k < st.channelDb.Length; k++)
                {
                    engine.SetChannelDb(k, st.channelDb[k]);
                    engine.SetChannelMuted(k, k < st.channelMute.Length && st.channelMute[k]);
                    engine.SetChannelDelayMs(k, k < st.channelDelayMs.Length ? st.channelDelayMs[k] : 0f);
                }
                engine.SetMasterDb(p.masterDb);
                engine.ApplyAllVolumes();
            }
            SettingsStore.MarkDirty();
            Debug.Log("[ST][Preset] tune loaded #" + (i + 1));
        }

        public void SaveCamPreset(int i)
        {
            if (i < 0 || i > 2 || desktopRig == null) return;
            SettingsData st = SettingsStore.Current;
            var p = st.camPresets[i] ?? new CameraPreset();
            p.used = true;
            Vector3 v = desktopRig.transform.position;
            p.x = v.x; p.y = v.y; p.z = v.z; p.yaw = desktopRig.yaw; p.pitch = desktopRig.pitch;
            st.camPresets[i] = p; SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][Preset] cam saved #{0} ({1:F2},{2:F2}) yaw={3:F0}", i + 1, v.x, v.z, p.yaw));
        }

        public void LoadCamPreset(int i)
        {
            if (i < 0 || i > 2 || desktopRig == null) return;
            var p = SettingsStore.Current.camPresets[i];
            if (p == null || !p.used) { Debug.Log("[ST][Preset] cam #" + (i + 1) + " empty"); return; }
            desktopRig.ApplyPose(p.x, p.z, p.yaw, p.pitch);
            Vector3 v = desktopRig.transform.position;
            v.y = p.y; desktopRig.transform.position = v;
            Debug.Log("[ST][Preset] cam loaded #" + (i + 1));
        }

        public void PrevTrack()
        {
            if (playlist == null || playlist.Count == 0) return;
            if (playMode == 3)
            {
                int r = playlistIndex;
                if (playlist.Count > 1) while (r == playlistIndex) r = UnityEngine.Random.Range(0, playlist.Count);
                PlayQueueAt(r); return;
            }
            PlayQueueAt(playlistIndex - 1);
        }

        public void StopPlayback()
        {
            if (LineInput.IsActive) LineInput.StopIfActive();
            if (engine != null) engine.Stop();
            if (screen != null && screen.video != null && screen.video.IsPlaying) screen.video.Pause();
            Debug.Log("[ST][Transport] stop");
        }

        public void CyclePlayMode()
        {
            playMode = (playMode + 1) % 4;
            PersistQueue();
            Debug.Log("[ST][Queue] playMode=" + PlayModeName(playMode));
        }
        public static string PlayModeName(int m)
        {
            switch (m) { case 1: return "列表循环"; case 2: return "单曲循环"; case 3: return "随机"; default: return "顺序"; }
        }

        public void ToggleAB()
        {
            float t = engine != null ? engine.CurrentTime : 0f;
            if (abState == 0) { abA = t; abB = -1f; abState = 1; Debug.Log(string.Format("[ST][AB] A={0:F2}s", t)); }
            else if (abState == 1)
            {
                if (t > abA + 0.05f) { abB = t; abState = 2; Debug.Log(string.Format("[ST][AB] loop {0:F2}..{1:F2}s", abA, abB)); }
                else { Debug.Log("[ST][AB] B must be after A"); }
            }
            else { abState = 0; abA = abB = -1f; Debug.Log("[ST][AB] cleared"); }
        }

        public void CycleSleep()
        {
            if (!sleepActive) StartSleep(30);
            else
            {
                float[] presets = { 30f, 60f, 90f };
                int idx = 0;
                for (int i = 0; i < presets.Length; i++) if (Mathf.Abs(sleepRemain - presets[i]*60f) < 60f) { idx = i; break; }
                if (idx == presets.Length - 1) CancelSleep();
                else StartSleep(presets[idx + 1]);
            }
        }
        void StartSleep(float minutes)
        {
            sleepActive = true;
            sleepRemain = minutes * 60f;
            sleepPrevDb = engine != null ? engine.masterDb : -6f;
            SettingsStore.Current.sleepMinutes = minutes;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][Sleep] timer=" + minutes + "min");
        }
        public void CancelSleep()
        {
            if (sleepActive && engine != null) engine.SetMasterDb(sleepPrevDb);
            sleepActive = false; sleepRemain = 0f;
            SettingsStore.Current.sleepMinutes = 0f; SettingsStore.MarkDirty();
            Debug.Log("[ST][Sleep] canceled");
        }
        public bool SleepActive { get { return sleepActive; } }
        public string SleepLabel
        {
            get
            {
                if (!sleepActive) return "定时";
                int m = Mathf.CeilToInt(sleepRemain / 60f);
                return "定时 " + m + "m";
            }
        }

        void UpdateTransport()
        {
            if (engine == null) return;
            if (engine.finished && !busy)
            {
                engine.finished = false;
                if (playlist != null && playlist.Count > 0 && !(playMode == 0 && playlistIndex >= playlist.Count - 1 && false))
                {
                    NextTrack(true);
                    return;
                }
            }
            if (abState == 2 && engine.state == AudioEngine.State.Playing && engine.CurrentTime >= abB)
            {
                engine.SeekTo(abA);
            }
            if (sleepActive)
            {
                sleepRemain -= Time.unscaledDeltaTime;
                if (sleepRemain <= 10f && engine != null)
                    engine.SetMasterDb(Mathf.Clamp(sleepPrevDb - (1f - Mathf.Clamp01(sleepRemain / 10f)) * 40f, -40f, 0f));
                if (sleepRemain <= 0f)
                {
                    if (engine != null) engine.SetMasterDb(sleepPrevDb);
                    sleepActive = false; sleepRemain = 0f;
                    SettingsStore.Current.sleepMinutes = 0f; SettingsStore.MarkDirty();
                    StopPlayback();
                    Debug.Log("[ST][Sleep] timer end -> stop");
                }
            }
            if (engine.state == AudioEngine.State.Playing || engine.state == AudioEngine.State.Paused)
            {
                posSaveTimer += Time.unscaledDeltaTime;
                if (posSaveTimer >= 5f)
                {
                    posSaveTimer = 0f;
                    SettingsStore.Current.lastPosition = engine.CurrentTime;
                }
            }
        }

        /// <summary>Switch output routing (binaural / real 5.1 / real 7.1) and reload the current file.</summary>
        public static bool forceOutput = false;

        public void SetOutputMode(string mode)
        {
            if (string.IsNullOrEmpty(mode)) mode = "binaural";
            SettingsStore.Current.outputMode = mode;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][Out] output mode -> " + mode);
            if (LineInput.IsActive)
            {
                Debug.Log("[ST][Out] line input active -> rebuild live voices");
                LineInput.Rebuild();
                return;
            }
            if (string.IsNullOrEmpty(lastPath)) return;
            resumeTime = engine.CurrentTime;
            resumePlay = (engine.state == AudioEngine.State.Playing);
            StartCoroutine(LoadRoutine(lastPath, false));
        }

        /// <summary>Toggle "force all channels" (upmix to full bed) and reload the current file from cache, keeping playback position.</summary>
        public void ToggleForceAll()
        {
            bool v = !SettingsStore.Current.forceAllChannels;
            SettingsStore.Current.forceAllChannels = v;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][AllCh] force all channels -> " + (v ? "ON" : "OFF"));
            if (LineInput.IsActive)
            {
                Debug.Log("[ST][AllCh] line input active -> rebuild live voices");
                LineInput.Rebuild();
                return;
            }
            if (string.IsNullOrEmpty(lastPath)) return;
            resumeTime = engine.CurrentTime;
            resumePlay = (engine.state == AudioEngine.State.Playing);
            StartCoroutine(LoadRoutine(lastPath, false));
        }

        /// <summary>v41.7: force "all channels" for the current ADM/Atmos file only (double-click override).</summary>
        public void SetAdmForceAll(bool v)
        {
            admForceAll = v;
            admForcePath = v ? lastPath : null;
            Debug.Log("[ST][AllCh] ADM force override -> " + (v ? "ON (may not take effect)" : "OFF"));
            if (LineInput.IsActive) { Debug.Log("[ST][AllCh] line input active -> ADM override ignored for live input"); return; }
            if (string.IsNullOrEmpty(lastPath)) return;
            resumeTime = engine.CurrentTime;
            resumePlay = (engine.state == AudioEngine.State.Playing);
            StartCoroutine(LoadRoutine(lastPath, false));
        }

        /// <summary>v40: cycle to the next audio stream of the current file and reload (keeps position).</summary>
        public void CycleAudioTrack()
        {
            if (LineInput.IsActive) { Debug.Log("[ST][AudioTrack] cycle ignored (line input active)"); return; }
            MediaInfo info = currentInfo;
            if (string.IsNullOrEmpty(lastPath) || info == null || info.audioStreams == null || info.audioStreams.Count == 0)
            {
                Debug.Log("[ST][AudioTrack] cycle ignored (no audio streams)");
                return;
            }
            int n = info.audioStreams.Count;
            int next = (audioTrack + 1) % n;
            audioTrack = next;
            SettingsStore.Current.lastTrackIndex = next;
            SettingsStore.Current.lastTrackFile = lastPath;
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][AudioTrack] user switch -> {0}/{1} tag='{2}' codec={3} (reload {4})",
                next, n, info.audioStreams[next].ShortTag, info.audioStreams[next].codec, Path.GetFileName(lastPath)));
            resumeTime = engine.CurrentTime;
            resumePlay = (engine.state == AudioEngine.State.Playing);
            StartCoroutine(LoadRoutine(lastPath, false));
        }

        /// <summary>ESC during decode: abort ffmpeg and drop the pending load.</summary>
        public void CancelLoad()
        {
            if (!busy) return;
            pendingPath = null;
            cancelDecode = true;
            Debug.Log("[ST][Decode] cancel requested by user");
        }

        void Fail(string msg)
        {
            busy = false;
            errorText = msg;
            statusLine = msg;
            Debug.LogError("[ST][Error] " + msg);
        }

        IEnumerator LoadRoutine(string path, bool runSelfTest)
        {
            if (LineInput.IsActive) LineInput.StopIfActive();
            if (WebBrowserView.IsOpen) WebBrowserView.CloseIfOpen();
            if (screen != null) screen.ClearBackground();
            if (placer != null && placer.Active) placer.Exit();
            if (!string.IsNullOrEmpty(admForcePath) && !string.Equals(path, admForcePath, StringComparison.OrdinalIgnoreCase))
            {
                admForceAll = false;
                admForcePath = null;
            }
            busy = true;
            cancelDecode = false;
            errorText = "";
            progress = 0f;
            statusLine = "探测中…";
            lastPath = path;
            Debug.Log("[ST] ==== LoadFile: " + path);

            MediaInfo info = null;
            Task probe = Task.Run(delegate { info = MediaProbe.Probe(path); });
            while (!probe.IsCompleted) yield return null;

            if (probe.IsFaulted || info == null)
            {
                Fail("探测异常: " + (probe.Exception != null ? probe.Exception.GetBaseException().Message : "unknown"));
                yield break;
            }
            if (!info.ok)
            {
                Fail(info.error);
                yield break;
            }

            Debug.Log(string.Format(
                "[ST][Probe] file={0} codec={1} channels={2} layoutRaw='{3}' layout='{4}' rate={5} duration={6:F2}s supported={7}{8}",
                Path.GetFileName(path), info.codec, info.channels, info.rawLayout, info.layout,
                info.sampleRate, info.duration, info.supported,
                string.IsNullOrEmpty(info.error) ? "" : (" note=" + info.error)));
            if (info.ambisonic)
                Debug.Log(string.Format("[ST][Ambi] input detected: order={0} channels={1} reason={2} layoutRaw='{3}' -> AmbiX (ACN/SN3D)",
                    info.ambiOrder, info.channels, info.ambiReason, info.rawLayout));

            // ---- v40: pick the audio stream (per-file remembered choice, else probe's best default)
            currentInfo = info;
            dvNotice = (info.dolbyVision && info.dvProfile == 5)
                ? "杜比视界 Profile 5 片源：本播放器不解析 DV 色彩，画面可能偏色，建议换 HDR10/SDR 版本"
                : "";
            if (info.dolbyVision)
                Debug.Log(string.Format("[ST][Hint] Dolby Vision profile={0} (no DV colour processing -> colours may be off)", info.dvProfile));
            {
                int sel = info.audioStreamIndex;
                SettingsData st = SettingsStore.Current;
                bool userPick = false;
                if (st.lastTrackFile == path && info.audioStreams.Count > 0 &&
                    st.lastTrackIndex >= 0 && st.lastTrackIndex < info.audioStreams.Count)
                {
                    sel = st.lastTrackIndex;
                    userPick = true;
                }
                if (sel < 0 || sel >= info.audioStreams.Count) sel = 0;
                audioTrack = sel;
                info.audioStreamIndex = sel;
                info.atmos = info.audioStreams[sel].atmos;
                info.dtsx = info.audioStreams[sel].dtsx;
                var sbT = new System.Text.StringBuilder();
                for (int i = 0; i < info.audioStreams.Count; i++)
                {
                    if (i > 0) sbT.Append(" | ");
                    AudioStreamInfo a = info.audioStreams[i];
                    sbT.Append(i).Append(':').Append(a.ShortTag).Append(' ').Append(a.codec);
                }
                Debug.Log(string.Format("[ST][AudioTrack] file={0} streams={1} selected={2}/{1} ({3}) tag='{4}' list=[{5}]",
                    Path.GetFileName(path), info.audioStreams.Count, sel,
                    userPick ? "user" : "auto", info.audioStreams[sel].ShortTag, sbT.ToString()));
            }

            // ---- v40.9: Atmos stream -> auto export ADM BWF via oadec, then play as ADM objects
            // ---- v41.16: DTS:X stream -> harletty DAMF -> ADM BWF, same object pipeline
            MediaInfo decodeInfo = info;
            if ((info.atmos || info.dtsx) && !info.ambisonic)
            {
                bool useDtsx = info.dtsx;
                if (!(useDtsx ? DtsxExport.Available : AdmExport.Available))
                {
                    Debug.LogWarning(string.Format("[ST][ADM] {0} detected but {1}/ffmpeg.exe missing -> fall back to normal decode",
                        useDtsx ? "DTS:X" : "Atmos", useDtsx ? "harletty.exe" : "oadec.exe"));
                }
                else
                {
                    Debug.Log(string.Format("[ST][ADM] {0} stream detected ({1}); exporting ADM via {2}…",
                        useDtsx ? "DTS:X" : "Atmos", info.codec, useDtsx ? "harletty" : "oadec"));
                    string admErr = null;
                    string admWav = null;
                    admExporting = true;
                    admExportStart = Time.unscaledTime;
                    Task admTask = Task.Run(delegate
                    {
                        admWav = useDtsx
                            ? DtsxExport.Prepare(info, info.audioStreamIndex, delegate (string s) { statusLine = s; }, delegate { return cancelDecode; }, out admErr)
                            : AdmExport.Prepare(info, info.audioStreamIndex, delegate (string s) { statusLine = s; }, delegate { return cancelDecode; }, out admErr);
                    });
                    while (!admTask.IsCompleted) yield return null;
                    admExporting = false;
                    if (admTask.IsFaulted || string.IsNullOrEmpty(admWav))
                    {
                        if (cancelDecode)
                        {
                            Debug.Log("[ST][ADM] export canceled by user");
                            cancelDecode = false; progress = 0f; statusLine = ""; busy = false;
                            string nx0 = pendingPath; pendingPath = null;
                            if (!string.IsNullOrEmpty(nx0)) StartCoroutine(LoadRoutine(nx0, false));
                            yield break;
                        }
                        string em = admTask.IsFaulted && admTask.Exception != null
                            ? admTask.Exception.GetBaseException().Message
                            : (admErr ?? "unknown");
                        Debug.LogWarning("[ST][ADM] auto export failed: " + em);
                        Fail("ADM 导出失败: " + em);
                        yield break;
                    }
                    MediaInfo ai = null;
                    Task ap = Task.Run(delegate { ai = MediaProbe.Probe(admWav); });
                    while (!ap.IsCompleted) yield return null;
                    if (ai == null || !ai.ok || ai.adm == null)
                    {
                        Fail("ADM 解析失败: " + (ai != null ? (ai.error ?? "no ADM metadata") : "probe failed"));
                        yield break;
                    }
                    ai.hasVideo = info.hasVideo;
                    ai.videoWidth = info.videoWidth;
                    ai.videoHeight = info.videoHeight;
                    ai.title = info.title; ai.artist = info.artist; ai.album = info.album;
                    decodeInfo = ai;
                    Debug.Log(string.Format("[ST][ADM] auto export ok: src={0} admWav={1} channels={2} objects={3} bed={4} keyframes={5}",
                        Path.GetFileName(path), Path.GetFileName(admWav), ai.channels, ai.adm.objectCount, ai.adm.bedCount, ai.adm.keyframeCount));
                }
            }

            // ---- decode (ffmpeg channelsplit -> raw PCM per channel) on a worker thread
            DecodeResult dr = null;
            float dp = 0f;
            float measuredGainDb = 0f;
            PcmStore pcmStore = null;

            // v41: progressive segmented decode — start playing after the first 15 s segment
            // is ready (seconds instead of decoding the whole movie / reading the whole container)
            bool admInput = decodeInfo.adm != null;
            admModeActive = admInput;
            bool effForceAll = SettingsStore.Current.forceAllChannels && (!admInput || AdmForceAll);
            bool wantProgressive = !info.ambisonic &&
                                   !(effForceAll && !admInput) &&
                                   decodeInfo.duration > 0.1f && decodeInfo.channels > 0;
            if (wantProgressive)
            {
                string cDir; string[] cPaths; int cSamples;
                if (Decoder.TryGetCache(decodeInfo, out cDir, out cPaths, out cSamples)) wantProgressive = false;
            }
            if (wantProgressive)
            {
                statusLine = "解码中 (渐进)…";
                PcmStore ps = null;
                Task pinit = Task.Run(delegate { ps = new PcmStore(decodeInfo); });
                while (!pinit.IsCompleted) yield return null;
                if (ps != null)
                {
                    // v41.2: pre-buffer the first two 15 s segments so playback does not stutter
                    // while the background worker catches up with the following segments.
                    long pre2 = ps.totalSamples > PcmStore.SegSamples ? (long)PcmStore.SegSamples : 0;
                    ps.Ensure(0);
                    if (pre2 > 0) ps.Ensure(pre2);
                    while ((!ps.ReadyAt(0) || (pre2 > 0 && !ps.ReadyAt(pre2))) && string.IsNullOrEmpty(ps.error) && !cancelDecode)
                    {
                        statusLine = "缓冲开头…";
                        yield return null;
                    }
                }
                if (cancelDecode)
                {
                    if (ps != null) ps.Dispose();
                    Debug.Log("[ST][Decode] canceled (progressive init); pending=" + (pendingPath ?? "(none)"));
                    cancelDecode = false; progress = 0f; statusLine = ""; busy = false;
                    string nx = pendingPath; pendingPath = null;
                    if (!string.IsNullOrEmpty(nx)) StartCoroutine(LoadRoutine(nx, false));
                    yield break;
                }
                if (ps != null && string.IsNullOrEmpty(ps.error) && ps.ReadyAt(0))
                {
                    pcmStore = ps;
                    dr = new DecodeResult
                    {
                        ok = true,
                        pcmPaths = ps.SegmentPaths(0),
                        totalSamples = (int)Math.Min((long)int.MaxValue, ps.totalSamples),
                        dir = ps.dir,
                        fromCache = false,
                    };
                    measuredGainDb = Loudness.MeasureGainDb(dr.pcmPaths);
                    Debug.Log(string.Format(
                        "[ST][Decode] progressive start: channels={0} totalSamples={1} ({2:F1}s) seg={3}s segments={4} dir={5} loudnessSeg0={6:+0.0;-0.0}dB",
                        decodeInfo.channels, dr.totalSamples, dr.totalSamples / 48000f, PcmStore.SegSeconds,
                        ps.segCount, ps.dir, measuredGainDb));
                }
                else
                {
                    Debug.LogWarning("[ST][Decode] progressive init failed (" +
                        (ps != null ? (ps.error ?? "unknown") : "ctor null") + ") -> fall back to full decode");
                    if (ps != null) ps.Dispose();
                }
            }

            if (dr == null)
            {
                statusLine = "解码中…  (ESC 取消)";
                Task dec = Task.Run(delegate
                {
                    dr = Decoder.Decode(decodeInfo, delegate (float p) { dp = p; }, delegate { return cancelDecode; });
                    if (dr != null && dr.ok && !info.ambisonic) measuredGainDb = Loudness.MeasureGainDb(dr.pcmPaths);
                });
                while (!dec.IsCompleted)
                {
                    progress = Mathf.Clamp01(dp);
                    statusLine = "解码中 " + Mathf.RoundToInt(progress * 100f) + "%  (ESC 取消 / 换文件)";
                    yield return null;
                }
                if (dec.IsFaulted || dr == null)
                {
                    if (cancelDecode)
                    {
                        Debug.Log("[ST][Decode] canceled (exception path)");
                        cancelDecode = false; progress = 0f; statusLine = ""; busy = false;
                        string nx0 = pendingPath; pendingPath = null;
                        if (!string.IsNullOrEmpty(nx0)) StartCoroutine(LoadRoutine(nx0, false));
                        yield break;
                    }
                    Fail("解码异常: " + (dec.Exception != null ? dec.Exception.GetBaseException().Message : "unknown"));
                    yield break;
                }
                if (dr.canceled || cancelDecode)
                {
                    Debug.Log("[ST][Decode] canceled by user; pending=" + (pendingPath ?? "(none)"));
                    cancelDecode = false; progress = 0f; statusLine = ""; busy = false;
                    string nx = pendingPath; pendingPath = null;
                    if (!string.IsNullOrEmpty(nx)) StartCoroutine(LoadRoutine(nx, false));
                    yield break;
                }
                if (!dr.ok)
                {
                    Fail(dr.error);
                    yield break;
                }
                progress = 1f;
                lastDecodeDir = dr.dir;
                Debug.Log(string.Format("[ST][Decode] ok cacheHit={0} channels={1} totalSamples={2} ({3:F1}s) mode=pcm-stream dir={4}",
                    dr.fromCache, dr.pcmPaths.Length, dr.totalSamples, dr.totalSamples / 48000f, dr.dir));
            }

            // ---- wire up streamed voices (no full-file AudioClip in memory)
            statusLine = "准备流式播放…";
            lastDecodeDir = dr.dir;
            lastPath = path;
            if (info.ambisonic)
            {
                // v39: AmbiX ambisonic -> one interleaved stream decoded by Steam Audio
                engine.BuildAmbisonic(dr.pcmPaths[0], dr.totalSamples, 4, info.ambiOrder, Path.GetFileName(path));
                engine.normGain = 1f;
                engine.trackMeta = info.Meta ?? "";
                engine.fileName = Path.GetFileName(path);
                engine.ApplyAllVolumes();
                ui.RebuildRows();
                if (cliReverb >= 0f) engine.SetReverbMix(cliReverb);
                ui.Select(0);
                if (summonOnStart && !cliGodView) ui.SummonPanel();
                busy = false;
                statusLine = "";
                if (!diagnosticMode) { SettingsStore.Current.lastFile = path; SettingsStore.Current.lastPosition = 0f; SettingsStore.MarkDirty(); }
                Debug.Log(string.Format(
                    "[ST][Ambi] decode order={0} srcChannels={1} streamChannels=4 (FOA) frames={2} length={3:F2}s layout=ambix mode=SteamAudioAmbisonicSource spatialize=1 rotateWithCamera=1",
                    info.ambiOrder, info.channels, dr.totalSamples, dr.totalSamples / 48000f));
                Debug.Log(string.Format("[ST][Ready] layout=ambix channels={0} [AmbiX order {1}] clipLength={2:F2}s samples={3} streaming=1 spatializer={4}",
                    info.channels, info.ambiOrder, engine.duration, dr.totalSamples, AudioSettings.GetSpatializerPluginName()));
            }
            else
            {
                List<ChannelInfo> channels = null;
                if (decodeInfo.adm != null)
                {
                    channels = new List<ChannelInfo>();
                    for (int c = 0; c < decodeInfo.channels; c++)
                    {
                        AdmTrack tr = (decodeInfo.adm.byChannel != null && c < decodeInfo.adm.byChannel.Length) ? decodeInfo.adm.byChannel[c] : null;
                        channels.Add(new ChannelInfo
                        {
                            index = c,
                            name = tr != null ? tr.name : ("CH" + (c + 1)),
                            position = tr != null ? tr.StaticPosition : new Vector3(0f, RoomBuilder.ListenerHeight, 0f),
                            isLfe = tr != null && tr.isLfe,
                        });
                    }
                }
                if (channels == null) channels = ChannelLayout.BuildChannels(decodeInfo.layout, decodeInfo.channels);
                string[] pcmPaths = dr.pcmPaths;
                if (effForceAll && !admInput)
                {
                    ChannelInfo[] ec; string[] ep;
                    AllChannelUpmix.Expand(channels, pcmPaths, dr.dir, out ec, out ep);
                    Debug.Log(string.Format("[ST][AllCh] forced full bed: {0}ch [{1}] -> {2}ch [{3}]",
                        channels.Count, string.Join(" ", channels.ConvertAll(c => c.name).ToArray()),
                        ec.Length, string.Join(" ", new List<ChannelInfo>(ec).ConvertAll(c => c.name).ToArray())));
                    channels = new List<ChannelInfo>(ec);
                    pcmPaths = ep;
                }
                else if (effForceAll && admInput)
                {
                    Debug.Log("[ST][AllCh] ADM/Atmos: force-all requested but ignored for object audio (channels=" +
                        channels.Count + ") — may not take effect");
                }
                engine.BuildVoices(channels.ToArray(), pcmPaths, dr.totalSamples, pcmStore);
                pcmStore = null; // ownership transferred to engine (disposed on next ClearVoices)
                if (decodeInfo.adm != null) engine.AttachAdm(decodeInfo.adm);
                bool ln = SettingsStore.Current.loudnessNormalize;
                engine.normGain = ln ? Mathf.Pow(10f, measuredGainDb / 20f) : 1f;
                engine.trackMeta = info.Meta ?? "";
                Debug.Log(string.Format("[ST][Loud] rmsGain={0:+0.0;-0.0}dB norm={1} appliedGain={2:0.000} meta='{3}'",
                    measuredGainDb, ln, engine.normGain, engine.trackMeta));
                for (int i = 0; i < engine.voices.Count; i++)
                {
                    RoomBuilder.AddSpeakerVisual(engine.voices[i].go, engine.voices[i].info);
                }
                SpeakerPlacement.ApplyRotations(engine);
                engine.ApplySourceDirectivity();
                engine.fileName = Path.GetFileName(path);
                engine.ApplyAllVolumes();
                ui.RebuildRows();
                if (cliRange > 0f)
                {
                    engine.SetRangeScale(cliRange);
                }
                if (cliReverb >= 0f)
                {
                    engine.SetReverbMix(cliReverb);
                }
                ui.Select(Mathf.Clamp(SettingsStore.Current.selectedChannel, 0, Mathf.Max(0, engine.voices.Count - 1)));
                if (summonOnStart && !cliGodView) ui.SummonPanel();
                busy = false;
                statusLine = "";
                if (!diagnosticMode) { SettingsStore.Current.lastFile = path; SettingsStore.Current.lastPosition = 0f; SettingsStore.MarkDirty(); }

                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < channels.Count; i++)
                    sb.Append(i).Append("=").Append(channels[i].name).Append(' ');
                Debug.Log(string.Format("[ST][Ready] layout={0} channels={1} [{2}] clipLength={3:F2}s samples={4} streaming=1 spatializer={5}",
                    decodeInfo.layout, channels.Count, sb.ToString().Trim(), engine.duration, dr.totalSamples,
                    AudioSettings.GetSpatializerPluginName()));
            }

            // ---- video screen / lyric page
            lyrics.SetTrack(path);
            subs = SubtitleTrack.Load(path);
            subIdx = -1;
            if (screen != null) screen.SetSubtitle(null);
            if (subs.Count > 0) Debug.Log("[ST][Sub] loaded cues=" + subs.Count);
            if (info.hasVideo)
            {
                statusLine = "打开视频…";
                Debug.Log(string.Format("[ST][Video] video stream detected: {0} {1}x{2} -> open",
                    Path.GetFileName(path), info.videoWidth, info.videoHeight));
                if (!screen.video.Open(path))
                    Debug.LogWarning("[ST][Video] Open() returned false -> placeholder stays");
            }
            else
            {
                screen.video.Clear();
                screen.SetPlaceholder("SPATIAL THEATER", Path.GetFileName(path) + " · 纯音频，无视频画面");
            }

            if (resumeTime >= 0f)
            {
                float rt = Mathf.Min(resumeTime, Mathf.Max(0f, engine.duration - 0.2f));
                engine.SeekTo(rt);
                if (resumePlay) StartPlayWhenVideoPrepared();
                Debug.Log(string.Format("[ST][AllCh] reload resumed at {0:F2}s play={1}", rt, resumePlay));
                resumeTime = -1f;
                resumePlay = false;
            }
            else if (autoPlay) StartPlayWhenVideoPrepared();
            if (runSelfTest) StartCoroutine(SelfTestRoutine());
            if (placeTest) StartCoroutine(PlacementTestRoutine());
            if (placeVerify) StartCoroutine(PlacementVerifyRoutine());
            if (ambiTest) StartCoroutine(AmbiTestRoutine());
            if (trackTest) { trackTest = false; StartCoroutine(AudioTrackTestRoutine()); }
            if (settingsTest) StartCoroutine(SettingsTestRoutine());
            if (bassTest) StartCoroutine(BassTestRoutine());
            if (progSeekTest) StartCoroutine(ProgSeekTestRoutine());
            if (vidSnapTest) StartCoroutine(VidSnapRoutine());
            if (enterPlaceOnLoad) StartCoroutine(EnterPlacementSoon());
            if (!string.IsNullOrEmpty(pendingPath))
            {
                string nx = pendingPath; pendingPath = null;
                Debug.Log("[ST][Decode] executing queued load: " + nx);
                StartCoroutine(LoadRoutine(nx, false));
            }
        }

        void StartPlayWhenVideoPrepared()
        {
            if (screen != null && screen.video != null && currentInfo != null && currentInfo.hasVideo && !screen.video.IsPrepared)
                StartCoroutine(PlayWhenVideoPrepared());
            else
                engine.Play();
        }

        IEnumerator PlayWhenVideoPrepared()
        {
            float t0 = Time.unscaledTime;
            while (screen != null && screen.video != null && !screen.video.IsPrepared && !screen.video.Ended &&
                   Time.unscaledTime - t0 < 6f)
                yield return null;
            engine.Play();
            Debug.Log(string.Format("[ST][Audio] play after video prepared (+{0:F2}s)", Time.unscaledTime - t0));
        }

        void CliEnterGodView()
        {
            if (godView != null && !godView.active)
            {
                godView.SetActive(true);
                Debug.Log("[ST][Ray] CLI enter god view");
            }
        }

        void CliSummonAfterGod()
        {
            if (ui != null && !ui.PanelSummoned) ui.SummonPanel();
        }

        IEnumerator PlacementTestRoutine()
        {
            yield return new WaitForSeconds(2.5f);
            Debug.Log(string.Format("[ST][Place][Test] begin speakers={0} state={1}", engine.voices.Count, engine.state));
            if (placer == null || engine.voices.Count == 0)
            {
                Debug.LogWarning("[ST][Place][Test] skipped: no placement controller or speakers");
                yield break;
            }
            bool entered = placer.Enter();
            Debug.Log(string.Format("[ST][Place][Test] enter={0} active={1} cursor={2}", entered, placer.Active, Cursor.lockState));
            yield return new WaitForSeconds(0.3f);
            var v = engine.voices[0];
            Vector3 basePos = v.info.position + new Vector3(0.55f, 0f, 0.35f);
            engine.MoveSpeaker(0, basePos, false);
            SpeakerPlacement.Save(v.info.name, v.info.position);
            engine.MoveSpeaker(0, basePos, true);
            SettingsStore.Save(true);
            Debug.Log(string.Format("[ST][Place][Test] simulated drag ch0 {0} base=({1:F2},{2:F2},{3:F2}) world=({4:F2},{5:F2},{6:F2}) autoDelay={7:F2}ms saved={8}",
                v.info.name, basePos.x, basePos.y, basePos.z, v.scaledPos.x, v.scaledPos.y, v.scaledPos.z,
                v.autoDelayMs, SettingsStore.Current.channelPosNames.Length));
            // v40.2 gizmo + rotation smoke test (no real mouse needed)
            placer.selectedIndex = 0;
            placer.ToggleGizmo();
            Debug.Log("[ST][Place][Test] gizmoOn=" + placer.gizmoOn);
            var vis = v.go != null ? v.go.GetComponentInChildren<SpeakerVisual>(true) : null;
            if (vis != null) vis.yawOffset = 30f;
            SpeakerPlacement.SaveRot(v.info.name, 30f);
            SettingsStore.Save(true);
            float savedYaw;
            bool rotOk = SpeakerPlacement.TryGetRot(v.info.name, out savedYaw);
            Debug.Log(string.Format("[ST][Place][Test] yaw saved={0} ok={1} restored={2:F1}",
                savedYaw, rotOk, SettingsStore.Current.channelRotY.Length > 0 ? SettingsStore.Current.channelRotY[0] : -999f));
            // v40.3 directivity smoke test
            SettingsStore.Current.sourceDirectivity = true;
            SettingsStore.Current.directivityWeight = 0.6f;
            SettingsStore.Current.directivityPower = 1.5f;
            engine.ApplySourceDirectivity();
            var sa0 = engine.voices[0].sa;
            Debug.Log(string.Format("[ST][Dir][Test] on={0} saDirectivity={1} weight={2:F2} power={3:F1} fwd={4}",
                SettingsStore.Current.sourceDirectivity, sa0 != null ? sa0.directivity.ToString() : "null",
                sa0 != null ? sa0.dipoleWeight : -1f, sa0 != null ? sa0.dipolePower : -1f,
                engine.voices[0].go != null ? engine.voices[0].go.transform.forward.ToString("F2") : "n/a"));
            SettingsStore.Current.sourceDirectivity = false;
            engine.ApplySourceDirectivity();

            placer.ToggleGizmo();
            Debug.Log("[ST][Place][Test] gizmoOff=" + (!placer.gizmoOn));
            yield return new WaitForSeconds(0.3f);
            placer.Exit();
            Debug.Log(string.Format("[ST][Place][Test] end active={0} cursor={1} savedOverrides={2}",
                placer.Active, Cursor.lockState, SettingsStore.Current.channelPosNames.Length));
        }

        IEnumerator PlacementVerifyRoutine()
        {
            yield return new WaitForSeconds(2.5f);
            if (engine.voices.Count == 0)
            {
                Debug.LogWarning("[ST][Place][Verify] skipped: no speakers");
                yield break;
            }
            var v = engine.voices[0];
            Vector3 saved;
            bool has = SpeakerPlacement.TryGet(v.info.name, out saved);
            bool match = has && Vector3.Distance(saved, v.info.position) < 0.01f;
            Debug.Log(string.Format("[ST][Place][Verify] ch0 {0} loaded=({1:F2},{2:F2},{3:F2}) saved=({4:F2},{5:F2},{6:F2}) hasSaved={7} restoreOk={8} overrides={9}",
                v.info.name, v.info.position.x, v.info.position.y, v.info.position.z,
                saved.x, saved.y, saved.z, has ? "1" : "0", match ? "1" : "0",
                SettingsStore.Current.channelPosNames.Length));
        }

        IEnumerator AmbiTestRoutine()
        {
            yield return new WaitForSeconds(2.5f);
            float rms1 = engine.ambiPcm != null ? engine.ambiPcm.LastBlockRms : -1f;
            float yaw0 = desktopRig != null ? desktopRig.yaw : 0f;
            Debug.Log(string.Format("[ST][Ambi][Test] begin ambisonic={0} order={1} ch={2} state={3} time={4:F2} rms={5:F3} yaw={6:F1}",
                engine.ambisonicMode, engine.ambiOrder, engine.ambiChannels, engine.state, engine.CurrentTime, rms1, yaw0));
            if (desktopRig != null) desktopRig.TurnStep(35f, 0f);
            yield return new WaitForSeconds(1.0f);
            float rms2 = engine.ambiPcm != null ? engine.ambiPcm.LastBlockRms : -1f;
            Debug.Log(string.Format("[ST][Ambi][Test] after camera yaw={0:F1} sourcePos={1} rms={2:F3} time={3:F2} state={4} ambiSrcPos={5}",
                desktopRig != null ? desktopRig.yaw : 0f,
                desktopRig != null ? desktopRig.cam.transform.position.ToString("F2") : "n/a",
                rms2, engine.CurrentTime, engine.state,
                engine.ambiGo != null ? engine.ambiGo.transform.position.ToString("F2") : "null"));
            yield return new WaitForSeconds(0.5f);
            Debug.Log(string.Format("[ST][Ambi][Test] end state={0} time={1:F2} volume={2:F3}",
                engine.state, engine.CurrentTime, engine.ambiSrc != null ? engine.ambiSrc.volume : -1f));
        }

        IEnumerator AudioTrackTestRoutine()
        {
            yield return new WaitForSeconds(4f);
            Debug.Log(string.Format("[ST][TrackTest] begin selected={0} file={1} state={2} time={3:F2}",
                audioTrack, Path.GetFileName(lastPath ?? "?"), engine.state, engine.CurrentTime));
            CycleAudioTrack();
            yield return new WaitForSeconds(4f);
            Debug.Log(string.Format("[ST][TrackTest] after cycle 1 selected={0} state={1} time={2:F2}",
                audioTrack, engine.state, engine.CurrentTime));
            CycleAudioTrack();
            yield return new WaitForSeconds(3f);
            Debug.Log(string.Format("[ST][TrackTest] after cycle 2 selected={0} state={1} time={2:F2}",
                audioTrack, engine.state, engine.CurrentTime));
        }

        IEnumerator SelfTestRoutine()
        {
            yield return new WaitForSeconds(3f);
            Debug.Log("[ST][SelfTest] begin: state=" + engine.state + " time=" + engine.CurrentTime.ToString("F2"));

            ui.Select(0);
            ui.ToggleMute(1);                 // mute FR (also selects FR)
            yield return new WaitForSeconds(0.4f);
            ui.Select(0);                     // back to FL
            ui.AdjustSelected(-3);            // FL 0 dB -> -3 dB
            yield return new WaitForSeconds(0.4f);

            // reverb slider round-trip (UI -> engine -> SteamAudioSource -> settings)
            float rev0 = engine.reverbMix;
            ui.AdjustReverb(-0.15f);
            yield return new WaitForSeconds(0.3f);
            Debug.Log(string.Format("[ST][SelfTest] reverb={0:0.00} (was {1:0.00})", engine.reverbMix, rev0));
            ui.AdjustReverb(0.15f);
            yield return new WaitForSeconds(0.2f);

            // speaker visuals toggle (visual only)
            ui.ToggleSpeakerVisual();
            yield return new WaitForSeconds(0.3f);
            Debug.Log(string.Format("[ST][SelfTest] speakerVisible={0}", SettingsStore.Current.speakerVisible ? "ON" : "OFF"));
            ui.ToggleSpeakerVisual();
            yield return new WaitForSeconds(0.2f);

            // tab summon / restore
            ui.SummonPanel();
            yield return new WaitForSeconds(0.3f);
            Vector3 sp = ui.PanelPosition;
            Debug.Log(string.Format("[ST][SelfTest] panel summoned={0} pos=({1:F2},{2:F2},{3:F2}) summon={4}",
                ui.PanelSummoned, sp.x, sp.y, sp.z, ui.PanelSummoned));
            ui.SummonPanel();
            yield return new WaitForSeconds(0.2f);
            Vector3 rp = ui.PanelPosition;
            Debug.Log(string.Format("[ST][SelfTest] panel restored pos=({0:F2},{1:F2},{2:F2})", rp.x, rp.y, rp.z));

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < engine.voices.Count; i++)
            {
                var v = engine.voices[i];
                sb.Append(v.info.name).Append(":db=").Append(v.db.ToString("F1"))
                  .Append(",gain=").Append(AudioEngine.DbToGain(v.db).ToString("F3"))
                  .Append(",muted=").Append(v.muted ? "1" : "0")
                  .Append(",src=").Append(v.src.volume.ToString("F3")).Append("  ");
            }
            Debug.Log("[ST][SelfTest] after changes: " + sb.ToString());
            engine.LogLevels("selftest-during-play");

            engine.SeekRelative(5f);
            yield return new WaitForSeconds(1.2f);
            Debug.Log("[ST][SelfTest] after seek: time=" + engine.CurrentTime.ToString("F2") + " state=" + engine.state);
            engine.Pause();
            yield return new WaitForSeconds(0.5f);
            Debug.Log("[ST][SelfTest] paused: time=" + engine.CurrentTime.ToString("F2"));
            engine.Play();
            yield return new WaitForSeconds(1.0f);
            engine.Restart();
            yield return new WaitForSeconds(1.0f);

            ui.ToggleMute(1);                 // unmute FR
            ui.AdjustSelected(3);             // FL back to 0 dB
            ui.ToggleMasterMute();
            yield return new WaitForSeconds(0.3f);
            ui.ToggleMasterMute();
            yield return new WaitForSeconds(0.3f);

            // mode switch smoke test (desktop -> VR -> desktop)
            if (switcher != null)
            {
                switcher.Toggle();
                yield return new WaitForSeconds(0.4f);
                switcher.Toggle();
                yield return new WaitForSeconds(0.4f);
            }

            // file browser smoke test
            if (ui != null)
            {
                ui.ShowBrowser(true);
                yield return new WaitForSeconds(0.3f);
                Debug.Log("[ST][SelfTest] browser open=" + ui.BrowserOpen);
                ui.ShowBrowser(false);
                yield return new WaitForSeconds(0.3f);
                Debug.Log("[ST][SelfTest] browser open=" + ui.BrowserOpen);
            }

            Debug.Log("[ST][SelfTest] end: state=" + engine.state + " time=" + engine.CurrentTime.ToString("F2"));
        }

        /// <summary>-stsettest: change a bunch of settings and persist them, to verify restore on next launch.</summary>
        IEnumerator SettingsTestRoutine()
        {
            yield return new WaitForSeconds(2.5f);
            Debug.Log("[ST][SettingsTest] begin :: " + SettingsStore.Describe(SettingsStore.Current));
            engine.SetChannelDb(0, 3f);
            engine.SetChannelDb(2, -4.5f);
            engine.SetChannelMuted(1, true);
            engine.SetChannelDelayMs(2, 2.5f);
            engine.SetMasterDb(-10f);
            engine.SetBass(true);
            engine.SetCrossover(100f);
            engine.SetReverbMix(0.8f);
            ui.NudgePanel(new Vector3(-0.15f, 0.08f, 0f));
            ui.SetSpeakerVisible(false);
            SettingsStore.Save(true);
            Debug.Log("[ST][SettingsTest] saved :: " + SettingsStore.Describe(SettingsStore.Current));
            yield return new WaitForSeconds(0.5f);
            engine.LogLevels("settings-test");
            Debug.Log("[ST][SettingsTest] end");
        }

        /// <summary>-stvidsnap: save a PNG of the video screen texture after a few seconds.</summary>
        IEnumerator VidSnapRoutine()
        {
            yield return new WaitForSeconds(6f);
            try
            {
                byte[] png = screen.video.SnapshotPng();
                string path = Path.Combine(Application.persistentDataPath, "snap.png");
                if (png != null) File.WriteAllBytes(path, png);
                Debug.Log(string.Format("[ST][VidSnap] wrote {0} bytes={1} videoTime={2:F2}s", path, png != null ? png.Length : 0, screen.video.Time));
                if (png != null)
                {
                    var t = new Texture2D(2, 2);
                    t.LoadImage(png);
                    Color c = t.GetPixel(t.width / 2, t.height / 2);
                    Debug.Log(string.Format("[ST][VidSnap] center=({0:F3},{1:F3},{2:F3}) size={3}x{4}", c.r, c.g, c.b, t.width, t.height));
                }
            }
            catch (Exception e) { Debug.LogWarning("[ST][VidSnap] failed: " + e.Message); }
        }

        /// <summary>-stprogseek: test progressive seek to a not-yet-decoded segment.</summary>
        IEnumerator ProgSeekTestRoutine()
        {
            yield return new WaitForSeconds(3f);
            Debug.Log(string.Format("[ST][Pcm][Test] before seek t={0:F2}s store={1}", engine.CurrentTime, engine.store != null));
            engine.SeekTo(45f);
            yield return new WaitForSeconds(2f);
            Debug.Log(string.Format("[ST][Pcm][Test] +2s t={0:F2}s state={1}", engine.CurrentTime, engine.state));
            yield return new WaitForSeconds(5f);
            engine.LogLevels("progseek-test");
            Debug.Log(string.Format("[ST][Pcm][Test] +7s t={0:F2}s state={1}", engine.CurrentTime, engine.state));
        }

        /// <summary>-stbasstest: compare LFE RMS with bass management OFF / ON (needs a low-frequency test file).</summary>
        IEnumerator BassTestRoutine()
        {
            yield return new WaitForSeconds(3f);
            int lfe = -1;
            for (int i = 0; i < engine.voices.Count; i++) if (engine.voices[i].info.isLfe) lfe = i;
            engine.SetBass(false);
            yield return new WaitForSeconds(1.8f);
            Debug.Log(string.Format("[ST][BassTest] bass=OFF  LFE={0:0.0}dB rms={1:0.0000}",
                lfe >= 0 ? engine.ChannelLevelDb(lfe) : -99f, lfe >= 0 ? engine.ChannelRms(lfe) : 0f));
            engine.SetBass(true);
            yield return new WaitForSeconds(2.4f);
            Debug.Log(string.Format("[ST][BassTest] bass=ON 80Hz LFE={0:0.0}dB rms={1:0.0000}",
                lfe >= 0 ? engine.ChannelLevelDb(lfe) : -99f, lfe >= 0 ? engine.ChannelRms(lfe) : 0f));
            engine.LogLevels("bass=ON 80Hz");
            engine.LogBassStats("bass=ON 80Hz");
            engine.SetCrossover(120f);
            yield return new WaitForSeconds(2.2f);
            Debug.Log(string.Format("[ST][BassTest] bass=ON 120Hz LFE={0:0.0}dB rms={1:0.0000}",
                lfe >= 0 ? engine.ChannelLevelDb(lfe) : -99f, lfe >= 0 ? engine.ChannelRms(lfe) : 0f));
            engine.LogBassStats("bass=ON 120Hz");
            engine.SetCrossover(60f);
            yield return new WaitForSeconds(2.2f);
            Debug.Log(string.Format("[ST][BassTest] bass=ON 60Hz LFE={0:0.0}dB rms={1:0.0000}",
                lfe >= 0 ? engine.ChannelLevelDb(lfe) : -99f, lfe >= 0 ? engine.ChannelRms(lfe) : 0f));
            engine.LogBassStats("bass=ON 60Hz");
            engine.SetBass(false);
            yield return new WaitForSeconds(2.2f);
            Debug.Log(string.Format("[ST][BassTest] bass=OFF again LFE={0:0.0}dB rms={1:0.0000}",
                lfe >= 0 ? engine.ChannelLevelDb(lfe) : -99f, lfe >= 0 ? engine.ChannelRms(lfe) : 0f));
            yield return new WaitForSeconds(0.5f);
            Debug.Log("[ST][BassTest] end");
        }

        // ---------------- v41.13: first-run guide + channel diagnostic ----------------
        public void OnGuideStart()
        {
            SettingsStore.Current.firstRunDone = true;
            SettingsStore.MarkDirty();
            if (ui != null) ui.HideGuideOverlay();
            StartDiagnostic();
        }

        public void OnGuideSkip()
        {
            SettingsStore.Current.firstRunDone = true;
            SettingsStore.MarkDirty();
            if (ui != null) ui.HideGuideOverlay();
            RestoreCursorAfterOverlay();
            Debug.Log("[ST][Guide] skipped by user");
        }

        void RunWebTest()
        {
            Debug.Log("[ST][Web] -stwebtest auto open");
            ToggleWebBrowser();
            Invoke("RunWebTest2", 5f);
        }

        void RunWebTest2()
        {
            Debug.Log("[ST][Web] -stwebtest load tone page");
            WebBrowserView.TestLoad("file:///C:/ProgramData/oc/webtest/test.html");
            Invoke("RunWebTest3", 3f);
        }

        void RunWebTest3()
        {
            Debug.Log("[ST][Web] -stwebtest js play()");
            WebBrowserView.TestExecJS("(function(){var a=document.getElementById('a'); if(a){ var p=a.play(); if(p&&p.catch) p.catch(function(e){document.title='ERR '+e;}); return 'called'; } return 'noaudio';})()");
        }

        // ---- v41.27: live input (line-in / browser) screen visuals
        void EnterLiveVisuals()
        {
            if (lyrics != null) lyrics.SetTrack("");
            if (subs != null) { subs.Clear(); subIdx = -1; }
            if (screen != null)
            {
                if (screen.video != null) screen.video.Clear();
                screen.SetSubtitle(null);
                Texture2D tex = ResolveLineBackground();
                if (tex != null) screen.ShowBackground(tex);
            }
        }

        Texture2D ResolveLineBackground()
        {
            string bp = SettingsStore.Current.lineBackgroundPath;
            if (!string.IsNullOrEmpty(bp) && File.Exists(bp))
            {
                if (lineBgTex != null && lineBgTexPath == bp) return lineBgTex;
                try
                {
                    byte[] bytes = File.ReadAllBytes(bp);
                    var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (t.LoadImage(bytes, false))
                    {
                        t.name = "ST_LineBackground";
                        t.wrapMode = TextureWrapMode.Clamp;
                        lineBgTex = t;
                        lineBgTexPath = bp;
                        Debug.Log("[ST][Line] background image loaded: " + bp + " (" + t.width + "x" + t.height + ")");
                        return t;
                    }
                    Debug.LogWarning("[ST][Line] background image decode failed: " + bp);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ST][Line] background image load failed: " + e.Message);
                }
            }
            return ScreenSurface.DefaultBackdrop();
        }

        public void PickLineBackground()
        {
            if (bgDlgBusy) return;
            bgDlgBusy = true;
            bgDlgReady = false;
            Debug.Log("[ST][Line] picking background image...");
            var th = new System.Threading.Thread(delegate ()
            {
                string path = null;
                try
                {
                    const string script =
                        "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8;" +
                        "Add-Type -AssemblyName System.Windows.Forms;" +
                        "$f = New-Object System.Windows.Forms.OpenFileDialog;" +
                        "$f.Title = '选择虚拟声卡背景图（16:9 效果最佳）';" +
                        "$f.Filter = '图片|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.webp|所有文件|*.*';" +
                        "$f.CheckFileExists = $true;" +
                        "$top = New-Object System.Windows.Forms.Form;" +
                        "$top.TopMost = $true; $top.ShowInTaskbar = $false; $top.Opacity = 0; $top.StartPosition = 'CenterScreen'; $top.Size = New-Object System.Drawing.Size(1,1);" +
                        "$top.Show();" +
                        "if ($f.ShowDialog($top) -eq [System.Windows.Forms.DialogResult]::OK) { [Console]::Out.Write($f.FileName) };" +
                        "$top.Close();";
                    var psi = new System.Diagnostics.ProcessStartInfo();
                    psi.FileName = "powershell.exe";
                    psi.Arguments = "-NoProfile -STA -WindowStyle Hidden -Command \"" + script.Replace("\"", "\\\"") + "\"";
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    psi.StandardOutputEncoding = System.Text.Encoding.UTF8;
                    psi.StandardErrorEncoding = System.Text.Encoding.UTF8;
                    using (var pr = System.Diagnostics.Process.Start(psi))
                    {
                        string outp = pr.StandardOutput.ReadToEnd();
                        pr.WaitForExit(120000);
                        path = outp != null ? outp.Trim() : null;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ST][Line] background dialog failed: " + e.Message);
                }
                lock (bgDlgLock) { bgDlgPath = path; bgDlgReady = true; }
            });
            th.IsBackground = true;
            th.Start();
        }

        void PollLineBgDialog()
        {
            if (!bgDlgReady) return;
            string path;
            lock (bgDlgLock) { path = bgDlgPath; bgDlgReady = false; }
            bgDlgBusy = false;
            if (string.IsNullOrEmpty(path)) return;
            string prev = SettingsStore.Current.lineBackgroundPath;
            if (prev != path)
            {
                SettingsStore.Current.lineBackgroundPath = path;
                SettingsStore.MarkDirty();
            }
            lineBgTex = null; lineBgTexPath = null;
            Debug.Log("[ST][Line] background path set: " + path);
            if (LineInput.IsActive || WebBrowserView.IsOpen)
            {
                if (screen != null) screen.ShowBackground(ResolveLineBackground());
            }
        }

        void OnLiveVoicesBuilt(AudioEngine eng)
        {
            try
            {
                EnterLiveVisuals();
                for (int i = 0; i < eng.voices.Count; i++)
                {
                    RoomBuilder.AddSpeakerVisual(eng.voices[i].go, eng.voices[i].info);
                    if (eng.voices[i].src != null) eng.voices[i].src.loop = true; // live voices: never hit clip end (2 h virtual length)
                }
                SpeakerPlacement.ApplyRotations(eng);
                eng.ApplySourceDirectivity();
                if (ui != null)
                {
                    ui.RebuildRows();
                    ui.Select(0);
                }
            }
            catch (Exception e) { Debug.LogWarning("[ST][Live] visuals: " + e.Message); }
        }

        void OnLiveVoicesStopped()
        {
            try { if (ui != null) ui.RebuildRows(); } catch { }
        }

        public void ToggleWebBrowser()
        {
            WebBrowserView.OnBuilt = OnLiveVoicesBuilt;
            WebBrowserView.OnStopped = OnLiveVoicesStopped;
            WebBrowserView.Toggle(engine, transform);
        }

        System.Collections.IEnumerator AutoStartLineInput()
        {
            yield return null; // engine/ui finished initialising
            if (LineInput.IsActive || !LineInput.HasDevices) yield break;
            ToggleLineInput();
        }

        public void ToggleLineInput()
        {
            LineInput.OnBuilt = OnLiveVoicesBuilt;
            LineInput.OnStopped = OnLiveVoicesStopped;
            LineInput.Toggle(engine, transform);
            bool on = LineInput.IsActive;
            if (SettingsStore.Current.lineInputEnabled != on)
            {
                SettingsStore.Current.lineInputEnabled = on;
                SettingsStore.MarkDirty();
                Debug.Log("[ST][Line] enabled flag -> " + (on ? "ON" : "OFF"));
            }
        }

        public void CycleLineInputDevice()
        {
            LineInput.CycleDevice();
        }

        public void StartDiagnostic()
        {
            if (diagnosticActive) return;
            string wav = DiagnosticTest.EnsureWav();
            if (string.IsNullOrEmpty(wav) || !File.Exists(wav))
            {
                if (ui != null) ui.HideDiagnosticOverlay();
                return;
            }
            diagnosticActive = true;
            diagnosticLoading = true;
            diagnosticSawPlayback = false;
            diagnosticMode = true;
            if (ui != null)
            {
                ui.HideGuideOverlay();
                ui.ShowDiagnosticOverlay();
                ui.UpdateDiagnosticOverlay(0, 0f, true);
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Debug.Log("[ST][Diag] start: " + wav);
            if (busy) { cancelDecode = true; pendingPath = wav; }
            else StartCoroutine(LoadRoutine(wav, false));
        }

        public void CancelDiagnostic()
        {
            if (!diagnosticActive) return;
            FinishDiagnostic();
        }

        void UpdateDiagnostic()
        {
            if (!diagnosticActive) return;
            if (Input.GetKeyDown(KeyCode.Escape)) { FinishDiagnostic(); return; }
            if (diagnosticLoading)
            {
                if (busy) return;
                diagnosticLoading = false;
            }
            if (engine == null || ui == null) return;
            if (engine.state == AudioEngine.State.Playing) diagnosticSawPlayback = true;
            float t = engine.CurrentTime;
            float total = DiagnosticTest.SlotDuration * DiagnosticTest.ChannelCount;
            if (diagnosticSawPlayback && (t >= total - 0.06f || (engine.state == AudioEngine.State.Idle && t > 0.2f)))
            {
                FinishDiagnostic();
                return;
            }
            if (!diagnosticSawPlayback)
            {
                ui.UpdateDiagnosticOverlay(0, 0f, true);
                return;
            }
            int idx = Mathf.Clamp(Mathf.FloorToInt(t / DiagnosticTest.SlotDuration), 0, DiagnosticTest.ChannelCount - 1);
            float within = t - idx * DiagnosticTest.SlotDuration;
            ui.UpdateDiagnosticOverlay(idx, within, false);
        }

        void FinishDiagnostic()
        {
            diagnosticActive = false;
            diagnosticLoading = false;
            diagnosticSawPlayback = false;
            diagnosticMode = false;
            if (engine != null && (engine.state == AudioEngine.State.Playing || engine.state == AudioEngine.State.Paused)) engine.Stop();
            if (ui != null) ui.HideDiagnosticOverlay();
            RestoreCursorAfterOverlay();
            Debug.Log("[ST][Diag] finished/canceled");
        }

        void RestoreCursorAfterOverlay()
        {
            if (Screen.fullScreen) { }
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        void Update()
        {
            SettingsStore.Tick();
            PollLineBgDialog();
            UpdateDiagnostic();
            UpdateTransport();
            UpdateSubtitle();
            if (screen != null) screen.hidePlaceholder = (lyrics != null && lyrics.Visible);

            // v41.6: enforce the decoded-PCM cache quota while running (a long session that
            // switches films/songs otherwise grows the temp cache without bound until restart).
            cacheCleanupTimer += Time.unscaledDeltaTime;
            if (cacheCleanupTimer >= 300f)
            {
                cacheCleanupTimer = 0f;
                string keep = (engine != null && engine.store != null) ? engine.store.dir : lastDecodeDir;
                string keepCopy = keep;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate { Decoder.CleanupCache(keepCopy); });
            }
            if (verboseLog)
            {
                memLogTimer += Time.unscaledDeltaTime;
                if (memLogTimer >= 1800f)
                {
                    memLogTimer = 0f;
                    try
                    {
                        var pr = System.Diagnostics.Process.GetCurrentProcess();
                        pr.Refresh();
                        Debug.Log(string.Format(
                            "[ST][Mem] ws={0:F0}MB private={1:F0}MB gc={2:F0}MB threads={3} handles={4}",
                            pr.WorkingSet64 / 1048576.0, pr.PrivateMemorySize64 / 1048576.0,
                            GC.GetTotalMemory(false) / 1048576.0, pr.Threads.Count, pr.HandleCount));
                    }
                    catch { }
                }
            }
            if (screen == null || screen.video == null || engine == null) return;
            VideoSurface v = screen.video;
            syncCooldown -= Time.unscaledDeltaTime;

            if (engine.state == AudioEngine.State.Playing && v.Opened && v.IsPrepared)
            {
                double at = engine.CurrentTime + SettingsStore.Current.avVideoLeadMs / 1000.0;
                if (!v.IsPlaying && !v.Ended)
                {
                    // (re)start or resume: jump to the audio position first
                    v.Seek(at);
                    v.Play();
                    syncCooldown = 1.5f;
                    Debug.Log(string.Format("[ST][Sync] video start aligned to audio={0:F2}s", at));
                }
                else if (v.IsPlaying && syncCooldown <= 0f)
                {
                    double d = v.Time - at;
                    if (Mathf.Abs((float)d) > 0.15f)
                    {
                        Debug.Log(string.Format("[ST][Sync] drift audio={0:F2}s video={1:F2}s diff={2:F2}s -> seek video",
                            at, v.Time, d));
                        v.Seek(at);
                        syncCooldown = 1.0f;
                    }
                }

                if (verboseLog)
                {
                    syncLogTimer += Time.unscaledDeltaTime;
                    if (syncLogTimer >= 2f)
                    {
                        syncLogTimer = 0f;
                        Debug.Log(string.Format("[ST][Sync] audio={0:F2}s video={1:F2}s diff={2:F2}s",
                            at, v.Time, v.Time - at));
                    }
                }
            }
            else if (engine.state == AudioEngine.State.Paused && v.Opened && v.IsPrepared)
            {
                if (v.IsPlaying) v.Pause();
            }
            else if ((engine.state == AudioEngine.State.Ready || engine.state == AudioEngine.State.Loading || engine.state == AudioEngine.State.Idle)
                     && v.Opened && v.IsPrepared)
            {
                // audio is waiting for a segment (progressive) or finished: hold the picture
                if (v.IsPlaying) v.Pause();
            }
        }

        void UpdateSubtitle()
        {
            if (screen == null) return;
            if (subs == null || subs.Count == 0) return;
            if (subIdx >= 0 && engine.CurrentTime >= subs[subIdx].start && engine.CurrentTime <= subs[subIdx].end) return;
            int found = -1;
            float t = engine.CurrentTime;
            for (int i = 0; i < subs.Count; i++)
                if (t >= subs[i].start && t <= subs[i].end) { found = i; break; }
            if (found != subIdx)
            {
                subIdx = found;
                screen.SetSubtitle(found >= 0 ? subs[found].text : null);
            }
        }

        public void PlayTestChannel(int ch)
        {
            if (busy || engine == null) return;
            try
            {
                ch = Mathf.Clamp(ch, 1, 8);
                string path = Path.Combine(Application.persistentDataPath, "test_signal_7.1.wav");
                int sr = 48000, secs = 3, nch = 8, n = sr * secs;
                using (var bw = new BinaryWriter(File.Create(path)))
                {
                    int dataBytes = n * nch * 2;
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write(36 + dataBytes);
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
                    bw.Write(16); bw.Write((short)1); bw.Write((short)nch);
                    bw.Write(sr); bw.Write(sr * nch * 2); bw.Write((short)(nch * 2)); bw.Write((short)16);
                    bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                    bw.Write(dataBytes);
                    var rnd = new System.Random(ch * 1337 + 7);
                    float lp = 0f; float[] state = new float[nch];
                    var buf = new byte[n * nch * 2];
                    int off = 0;
                    for (int i = 0; i < n; i++)
                    {
                        for (int c = 0; c < nch; c++)
                        {
                            short smp = 0;
                            if (c == ch - 1)
                            {
                                float white = (float)(rnd.NextDouble() * 2.0 - 1.0);
                                state[c] = 0.985f * state[c] + 0.015f * white; // rudimentary pink-ish
                                float v = Mathf.Clamp(state[c] * 6f, -1f, 1f) * 0.25f;
                                smp = (short)(v * 32767f);
                            }
                            buf[off++] = (byte)(smp & 0xFF);
                            buf[off++] = (byte)((smp >> 8) & 0xFF);
                        }
                    }
                    bw.Write(buf);
                }
                Debug.Log("[ST][Test] pink noise 7.1 ch" + ch + " -> " + path);
                StartCoroutine(LoadRoutine(path, false));
            }
            catch (Exception e) { Debug.LogError("[ST][Test] failed: " + e.Message); }
        }

        IEnumerator EnterPlacementSoon()
        {
            yield return new WaitForSeconds(1.0f);
            if (placer != null) placer.Enter();
        }

        void OnApplicationQuit()
        {
            SettingsData st = SettingsStore.Current;
            st.mode = ModeSwitcher.IsVR ? "vr" : "desktop";
            if (Screen.fullScreenMode == FullScreenMode.Windowed || Screen.fullScreenMode == FullScreenMode.MaximizedWindow)
            {
                st.screenMode = "window";
                st.windowWidth = Screen.width;
                st.windowHeight = Screen.height;
            }
            else
            {
                st.screenMode = "full";
            }
            if (engine != null && (engine.state == AudioEngine.State.Playing || engine.state == AudioEngine.State.Paused))
                st.lastPosition = engine.CurrentTime;
            PersistQueue();
            SettingsStore.Save(true);
            Debug.Log("[ST] OnApplicationQuit");
        }
    }
}
