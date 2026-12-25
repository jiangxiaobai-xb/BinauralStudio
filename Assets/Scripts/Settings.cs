using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// Everything persisted to settings.json under Application.persistentDataPath
    /// (= %USERPROFILE%\AppData\LocalLow\SpatialTheater\SpatialTheater\settings.json).
    /// </summary>
    [Serializable]
    public class TunePreset
    {
        public bool used;
        public float masterDb = -6f;
        public bool bassManagement;
        public float bassCrossover = 80f;
        public float[] eqGainsDb = new float[12];
        public float[] channelDb = new float[0];
        public bool[] channelMute = new bool[0];
        public float[] channelDelayMs = new float[0];
    }

    [Serializable]
    public class CameraPreset
    {
        public bool used;
        public float x, y, z, yaw, pitch;
    }

    [Serializable]
    public class SettingsData
    {
        public int version = 25;
        public string outputMode = "binaural"; // "binaural" (HRTF) | "5.1" | "7.1" (real speakers)
        public float masterDb = -6f;          // -40..0 dB
        public bool masterMuted = false;
        public bool bassManagement = false;   // bass management enable
        public float bassCrossover = 80f;     // 60/80/100/120 Hz
        public float bassTrimDb = 10f;        // LFE playback trim (dB): 轻 4 / 标准 10 / 重 16
        public float reverbMix = 0.45f;       // Steam Audio reflections mix 0..1 (45% default)
        public bool speakerVisible = true;    // show speaker boxes + labels (visual only)
        public bool speakerFollowCamera = false; // speakers move rigidly with the camera
        public float panelPosX = 1.15f;       // world-space position of the mixer panel
        public float panelPosY = 1.05f;
        public float panelPosZ = 1.85f;
        public float crossPosX = 2.45f;        // independent crossover panel (12-detent)
        public float crossPosY = 1.15f;
        public float crossPosZ = 1.85f;
        public float eqPosX = 2.45f;           // independent 5-band EQ panel
        public float eqPosY = 1.55f;
        public float eqPosZ = 1.85f;
        public float rangeScale = 1f;         // "distance feel" / space range 0.4..1.6 x
        public bool forceAllChannels = false; // expand any layout to the full 7.1 (or 7.1.4) bed
        public bool abCompare = false;        // v41.19: A/B bypass — raw stereo downmix vs spatialized
        public bool showLyrics = true;         // show the lyric page on the big screen for audio files
        public float[] eqGainsDb = new float[12];  // 12-band EQ gains (-12..+12 dB), 20 Hz..16 kHz
        public int eqBand = 2;                 // currently selected band for Q/E
        public float[] channelDb = new float[0];      // per channel -12..+6 dB
        public bool[] channelMute = new bool[0];
        public float[] channelDelayMs = new float[0]; // per channel user trim -100..+100 ms
        public int rtWidth = 3840;
        public int rtHeight = 2160;
        public float screenWidth = 5.6f;
        public float screenHeight = 3.15f;
        public float screenBrightness = 1f;
        public string lastFile = "";
        // v40: per-file audio track choice (index into MediaInfo.audioStreams; only applied when file matches)
        public int lastTrackIndex = 0;
        public string lastTrackFile = "";
        public string lineBackgroundPath = ""; // v41.27: custom backdrop image for live line-in mode
        public float lineInputDb = 0f;          // v41.34: capture gain (dB) applied to virtual sound card input
        public bool lineInputEnabled = false;   // v41.38: remember "virtual sound card on" across restarts (manual off clears it)
        public bool lineInputMulti = false;     // v42.34: capture all device channels (multi-channel) instead of stereo downmix
        public string mode = "desktop";        // "desktop" | "vr"
        public string screenMode = "full";     // "full" | "window"
        public string sceneMode = "theater";   // "theater" | "window" (glass facade + ocean) | "ocean" (open platform)
        public float waveHeight = 0.31f;        // ocean wave height multiplier 0.15..1.5
        public float foamOffset = 0.04f;
        public float godViewSens = 0.16f;       // v42.20: god-view mouse look sensitivity (keybindings panel)
        public bool hotkeysInGodView = false;   // v42.24: allow global hotkeys while god view is active
        public bool godRayTrace = false;        // v42.26: god-view acoustic reflection ray visualisation (experimental, default off)
        public int godRayMode = 0;              // v42.26: 0 = ripple wavefront, 1 = arrows + flowing dot
        public bool godRayAlways = false;       // v42.28: always show all speakers (ignore which ones are sounding)
        // v42.31 (phase B): sound field heat map
        public bool godField = false;           // show the field map slice in god view
        public int godFieldMode = 0;            // 0 total SPL, 1 direct, 2 reflected, 3 reflection ratio
        public float godFieldHeight = 1.2f;     // slice height (m)
        public int godFieldRes = 48;            // grid resolution 32/48/64
        public float godFieldRange = 30f;       // v42.32: display dynamic range in dB (thermal-style span)
        public bool godFieldScreen = true;      // big screen occludes direct paths
        public bool godFieldBlocker = false;    // virtual blocker box on/off
        public float godFieldBlockerX = 0f, godFieldBlockerY = 1f, godFieldBlockerZ = 0.6f;
        // v42: time-of-day sky / lighting
        public bool todEnabled = true;          // master switch for the TOD sky + lighting
        public float todHour = 12.5f;           // 0..24 h
        public bool todFlow = false;            // animate time automatically
        public float todDayMinutes = 6f;        // real minutes for a full 24 h day when flowing
        public int windowWidth = 1920;
        public int windowHeight = 1080;
        public int selectedChannel = 0;
        public string[] playlist = new string[0];   // v37: queue (absolute paths)
        public int playlistIndex = 0;
        public int playMode = 0;                   // 0 sequential, 1 repeat all, 2 repeat one, 3 shuffle
        public float lastPosition = 0f;            // resume position (s)
        public bool loudnessNormalize = true;   // v37.3: replay-gain style loudness normalization
        public float sleepMinutes = 0f;            // sleep timer selection (0 = off), persisted as preference
        public float transPosX = 3.55f, transPosY = 1.55f, transPosZ = 1.85f;
        public float queuePosX = 3.55f, queuePosY = 1.10f, queuePosZ = 1.85f;
        public float presetPosX = 2.45f, presetPosY = 0.80f, presetPosZ = 1.85f;
        public TunePreset[] tunePresets = new TunePreset[3];
        public CameraPreset[] camPresets = new CameraPreset[3];
        // v39: per-speaker world positions (base = layout position, before rangeScale).
        // Parallel arrays keyed by channel name; missing channel -> ChannelLayout default.
        public string[] channelPosNames = new string[0];
        public float[] channelPosX = new float[0];
        public float[] channelPosY = new float[0];
        public float[] channelPosZ = new float[0];
        // v40.2: per-speaker visual yaw (degrees), parallel to channelPosNames.
        public float[] channelRotY = new float[0];
        public float[] channelRotX = new float[12];   // v42.16: per-speaker pitch (deg)
        // v11 (实验玩法): source directivity -- speaker yaw orientation affects audio
        public bool sourceDirectivity = false;
        public float directivityWeight = 0.5f;
        public float directivityPower = 1.0f;
        // v12: A/V sync compensation: positive value advances the video relative to the audio clock (ms).
        public float avVideoLeadMs = 0f;
        // v13: experimental ADM object drag offsets (relative to keyframe trajectory), keyed by channel name
        public bool admObjectOffsetDrag = false;
        public string[] admOffsetNames = new string[0];
        public float[] admOffsetX = new float[0];
        public float[] admOffsetY = new float[0];
        public float[] admOffsetZ = new float[0];
        // v13: room acoustic material presets (wall / floor / ceiling)
        public string roomWallMat = "Plaster";
        public string roomFloorMat = "Carpet";
        public string roomCeilingMat = "Plaster";
        // v13: user-supplied lyrics source URL template (empty = local .lrc / embedded tags only)
        public string lyricsSourceUrl = "";
        // v41.15: experimental head micro-motion for binaural listening
        public bool headMotion = false;
        public float headMotionStrength = 0.5f;
        public int headMotionLevel = 1;      // v41.20: multiplier preset 0=轻 x0.5, 1=标准 x1, 2=明显 x2
        // v14: first-run guide (auto channel diagnostic prompt) has been shown
        public bool firstRunDone = false;
    }

    public static class SettingsStore
    {
        static SettingsData current;
        static bool dirty = false;
        static float lastChangeTime = -99f;
        static float lastSaveTime = -99f;

        public static string FilePath
        {
            get { return Path.Combine(Application.persistentDataPath, "settings.json"); }
        }

        public static SettingsData Current
        {
            get
            {
                if (current == null) Load();
                return current;
            }
        }

        public static SettingsData Load()
        {
            var d = new SettingsData();
            bool existed = false;
            try
            {
                if (File.Exists(FilePath))
                {
                    string json = File.ReadAllText(FilePath);
                    var loaded = JsonUtility.FromJson<SettingsData>(json);
                    if (loaded != null) { d = loaded; existed = true; }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Settings] load failed, using defaults: " + e.Message);
                d = new SettingsData();
                existed = false;
            }
            Sanitize(d);
            current = d;
            if (existed)
                Debug.Log("[ST][Settings] loaded " + FilePath + " :: " + Describe(d));
            else
                Debug.Log("[ST][Settings] no settings.json yet (" + FilePath + "), defaults :: " + Describe(d));
            return d;
        }

        static void Sanitize(SettingsData d)
        {
            // v1 files predate the reverb control -> seed the 45% default once.
            if (d.version < 2) d.reverbMix = 0.45f;
            // v2 files predate the panel drag / speaker visibility controls
            if (d.version < 3)
            {
                d.speakerVisible = true;
                d.panelPosX = 1.46f; d.panelPosY = 1.00f; d.panelPosZ = 1.85f;
            }
            // v4: all control panels docked on the right side (mixer + EQ + crossover column)
            if (d.version < 4)
            {
                d.panelPosX = 1.30f; d.panelPosY = 1.00f; d.panelPosZ = 1.85f;
                d.eqPosX = 2.38f; d.eqPosY = 1.32f; d.eqPosZ = 1.85f;
                d.crossPosX = 2.38f; d.crossPosY = 0.78f; d.crossPosZ = 1.85f;
            }
            if (d.version < 5)
            {
                if (string.IsNullOrEmpty(d.outputMode)) d.outputMode = "binaural";
            }
            if (d.outputMode != "5.1" && d.outputMode != "7.1") d.outputMode = "binaural";
            if (d.version < 6) { d.lastPosition = 0f; }
            if (d.version < 8)
            {
                d.panelPosX = 1.15f; d.panelPosY = 1.05f; d.panelPosZ = 1.85f;
                d.eqPosX = 2.45f; d.eqPosY = 1.55f; d.eqPosZ = 1.85f;
                d.crossPosX = 2.45f; d.crossPosY = 1.15f; d.crossPosZ = 1.85f;
                d.transPosX = 3.55f; d.transPosY = 1.55f; d.transPosZ = 1.85f;
                d.presetPosX = 2.45f; d.presetPosY = 0.80f; d.presetPosZ = 1.85f;
                d.queuePosX = 3.55f; d.queuePosY = 1.10f; d.queuePosZ = 1.85f;
            }
            if (d.playlist == null) d.playlist = new string[0];
            d.playMode = Mathf.Clamp(d.playMode, 0, 3);
            if (d.tunePresets == null || d.tunePresets.Length != 3)
            {
                var tp = new TunePreset[3];
                if (d.tunePresets != null) for (int i = 0; i < 3 && i < d.tunePresets.Length; i++) tp[i] = d.tunePresets[i] ?? new TunePreset();
                for (int i = 0; i < 3; i++) if (tp[i] == null) tp[i] = new TunePreset();
                d.tunePresets = tp;
            }
            if (d.camPresets == null || d.camPresets.Length != 3)
            {
                var cp = new CameraPreset[3];
                if (d.camPresets != null) for (int i = 0; i < 3 && i < d.camPresets.Length; i++) cp[i] = d.camPresets[i] ?? new CameraPreset();
                for (int i = 0; i < 3; i++) if (cp[i] == null) cp[i] = new CameraPreset();
                d.camPresets = cp;
            }
            // v9: speaker placement arrays (missing in older files -> no overrides)
            if (d.channelPosNames == null) d.channelPosNames = new string[0];
            if (d.channelPosX == null) d.channelPosX = new float[0];
            if (d.channelPosY == null) d.channelPosY = new float[0];
            if (d.channelPosZ == null) d.channelPosZ = new float[0];
            {
                int np = Mathf.Min(Mathf.Min(d.channelPosNames.Length, d.channelPosX.Length),
                                   Mathf.Min(d.channelPosY.Length, d.channelPosZ.Length));
                if (np != d.channelPosNames.Length)
                {
                    var nn = new string[np];
                    var nx = new float[np]; var ny = new float[np]; var nz = new float[np];
                    for (int i = 0; i < np; i++)
                    {
                        nn[i] = d.channelPosNames[i];
                        nx[i] = d.channelPosX[i]; ny[i] = d.channelPosY[i]; nz[i] = d.channelPosZ[i];
                    }
                    d.channelPosNames = nn; d.channelPosX = nx; d.channelPosY = ny; d.channelPosZ = nz;
                }
                for (int i = 0; i < np; i++)
                {
                    if (string.IsNullOrEmpty(d.channelPosNames[i])) d.channelPosNames[i] = "?";
                    if (float.IsNaN(d.channelPosX[i]) || float.IsInfinity(d.channelPosX[i])) d.channelPosX[i] = 0f;
                    if (float.IsNaN(d.channelPosY[i]) || float.IsInfinity(d.channelPosY[i])) d.channelPosY[i] = 1.2f;
                    if (float.IsNaN(d.channelPosZ[i]) || float.IsInfinity(d.channelPosZ[i])) d.channelPosZ[i] = 0f;
                    d.channelPosX[i] = Mathf.Clamp(d.channelPosX[i], -1e4f, 1e4f);
                    d.channelPosY[i] = Mathf.Clamp(d.channelPosY[i], -1e3f, 1e3f);
                    d.channelPosZ[i] = Mathf.Clamp(d.channelPosZ[i], -1e4f, 1e4f);
                }
            }
            // v10: per-speaker yaw
            if (d.channelRotY == null) d.channelRotY = new float[0];
            if (d.channelRotY.Length != d.channelPosNames.Length)
            {
                var nr = new float[d.channelPosNames.Length];
                for (int i = 0; i < nr.Length && i < d.channelRotY.Length; i++)
                {
                    float v = d.channelRotY[i];
                    if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
                    nr[i] = Mathf.Clamp(v, -180f, 180f);
                }
                d.channelRotY = nr;
            }
            if (d.channelRotX == null) d.channelRotX = new float[0];
            if (d.channelRotX.Length != d.channelPosNames.Length)
            {
                var nrx = new float[d.channelPosNames.Length];
                for (int i = 0; i < nrx.Length && i < d.channelRotX.Length; i++)
                {
                    float v = d.channelRotX[i];
                    if (float.IsNaN(v) || float.IsInfinity(v)) v = 0f;
                    nrx[i] = Mathf.Clamp(v, -89f, 89f);
                }
                d.channelRotX = nrx;
            }
            if (float.IsNaN(d.directivityWeight) || float.IsInfinity(d.directivityWeight)) d.directivityWeight = 0.5f;
            if (float.IsNaN(d.directivityPower) || float.IsInfinity(d.directivityPower)) d.directivityPower = 1f;
            d.directivityWeight = Mathf.Clamp01(d.directivityWeight);
            d.directivityPower = Mathf.Clamp(d.directivityPower, 0f, 4f);
            // v13 arrays
            if (d.admOffsetNames == null) d.admOffsetNames = new string[0];
            if (d.admOffsetX == null) d.admOffsetX = new float[0];
            if (d.admOffsetY == null) d.admOffsetY = new float[0];
            if (d.admOffsetZ == null) d.admOffsetZ = new float[0];
            {
                int na = Mathf.Min(Mathf.Min(d.admOffsetNames.Length, d.admOffsetX.Length), Mathf.Min(d.admOffsetY.Length, d.admOffsetZ.Length));
                if (na != d.admOffsetNames.Length)
                {
                    var nn = new string[na]; var nx = new float[na]; var ny = new float[na]; var nz = new float[na];
                    for (int i = 0; i < na; i++)
                    {
                        nn[i] = d.admOffsetNames[i]; nx[i] = d.admOffsetX[i]; ny[i] = d.admOffsetY[i]; nz[i] = d.admOffsetZ[i];
                    }
                    d.admOffsetNames = nn; d.admOffsetX = nx; d.admOffsetY = ny; d.admOffsetZ = nz;
                }
                for (int i = 0; i < na; i++)
                {
                    if (float.IsNaN(d.admOffsetX[i]) || float.IsInfinity(d.admOffsetX[i])) d.admOffsetX[i] = 0f;
                    if (float.IsNaN(d.admOffsetY[i]) || float.IsInfinity(d.admOffsetY[i])) d.admOffsetY[i] = 0f;
                    if (float.IsNaN(d.admOffsetZ[i]) || float.IsInfinity(d.admOffsetZ[i])) d.admOffsetZ[i] = 0f;
                    d.admOffsetX[i] = Mathf.Clamp(d.admOffsetX[i], -4f, 4f);
                    d.admOffsetY[i] = Mathf.Clamp(d.admOffsetY[i], -4f, 4f);
                    d.admOffsetZ[i] = Mathf.Clamp(d.admOffsetZ[i], -4f, 4f);
                }
            }
            if (string.IsNullOrEmpty(d.roomWallMat)) d.roomWallMat = "Plaster";
            if (string.IsNullOrEmpty(d.roomFloorMat)) d.roomFloorMat = "Carpet";
            if (string.IsNullOrEmpty(d.roomCeilingMat)) d.roomCeilingMat = "Plaster";
            if (d.lyricsSourceUrl == null) d.lyricsSourceUrl = "";
            d.headMotionStrength = Mathf.Clamp(d.headMotionStrength, 0f, 1f);
            if (d.version < 18) d.headMotionLevel = 1;
            d.headMotionLevel = Mathf.Clamp(d.headMotionLevel, 0, 2);
            if (d.version < 19) { d.todEnabled = true; d.todHour = 12.5f; d.todFlow = false; d.todDayMinutes = 6f; }
            if (d.version < 21) d.foamOffset = 0.00f;
            if (d.version < 22) { d.godRayTrace = false; d.godRayMode = 0; }
            if (d.version < 23) d.godRayAlways = false;
            if (d.version < 24)
            {
                d.godField = false; d.godFieldMode = 0; d.godFieldHeight = 1.2f; d.godFieldRes = 48;
                d.godFieldScreen = true; d.godFieldBlocker = false; d.godFieldRange = 30f;
                d.godFieldBlockerX = 0f; d.godFieldBlockerY = 1f; d.godFieldBlockerZ = 0.6f;
            }
            d.godFieldMode = Mathf.Clamp(d.godFieldMode, 0, 3);
            if (d.godFieldRes != 32 && d.godFieldRes != 48 && d.godFieldRes != 64) d.godFieldRes = 48;
            if (float.IsNaN(d.godFieldHeight) || float.IsInfinity(d.godFieldHeight)) d.godFieldHeight = 1.2f;
            d.godFieldHeight = Mathf.Clamp(d.godFieldHeight, 0f, RoomBuilder.Height - 0.05f);
            if (float.IsNaN(d.godFieldBlockerX) || float.IsInfinity(d.godFieldBlockerX)) d.godFieldBlockerX = 0f;
            if (float.IsNaN(d.godFieldBlockerY) || float.IsInfinity(d.godFieldBlockerY)) d.godFieldBlockerY = 1f;
            if (float.IsNaN(d.godFieldBlockerZ) || float.IsInfinity(d.godFieldBlockerZ)) d.godFieldBlockerZ = 0.6f;
            if (float.IsNaN(d.godFieldRange) || float.IsInfinity(d.godFieldRange)) d.godFieldRange = 30f;
            d.godFieldRange = Mathf.Clamp(d.godFieldRange, 6f, 90f);
            d.godFieldBlockerY = 1f;
            d.godFieldBlockerX = Mathf.Clamp(d.godFieldBlockerX, -4f, 4f);
            d.godFieldBlockerZ = Mathf.Clamp(d.godFieldBlockerZ, -4.2f, 2.5f);
            d.godRayMode = Mathf.Clamp(d.godRayMode, 0, 1);
            if (float.IsNaN(d.foamOffset) || float.IsInfinity(d.foamOffset)) d.foamOffset = 0.04f;
            d.foamOffset = Mathf.Clamp(d.foamOffset, -0.8f, 1.2f);
            if (float.IsNaN(d.godViewSens) || float.IsInfinity(d.godViewSens) || d.godViewSens <= 0f) d.godViewSens = 0.16f;
            d.godViewSens = Mathf.Clamp(d.godViewSens, 0.03f, 1.2f);
            if (float.IsNaN(d.todHour) || float.IsInfinity(d.todHour)) d.todHour = 12.5f;
            d.todHour = TimeOfDay.WrapHour(d.todHour);
            if (float.IsNaN(d.todDayMinutes) || float.IsInfinity(d.todDayMinutes)) d.todDayMinutes = 6f;
            d.todDayMinutes = Mathf.Clamp(d.todDayMinutes, 1f, 60f);
            d.version = 25;
            d.reverbMix = Mathf.Clamp(d.reverbMix, 0f, 1f);
            if (float.IsNaN(d.panelPosX) || float.IsInfinity(d.panelPosX)) d.panelPosX = 1.46f;
            if (float.IsNaN(d.panelPosY) || float.IsInfinity(d.panelPosY)) d.panelPosY = 1.00f;
            if (float.IsNaN(d.panelPosZ) || float.IsInfinity(d.panelPosZ)) d.panelPosZ = 1.85f;
            d.panelPosX = Mathf.Clamp(d.panelPosX, -4.2f, 4.2f);
            d.panelPosY = Mathf.Clamp(d.panelPosY, 0.25f, 3.2f);
            d.panelPosZ = Mathf.Clamp(d.panelPosZ, -4.3f, 2.7f);
            if (float.IsNaN(d.crossPosX) || float.IsInfinity(d.crossPosX)) d.crossPosX = 2.38f;
            if (float.IsNaN(d.crossPosY) || float.IsInfinity(d.crossPosY)) d.crossPosY = 0.78f;
            if (float.IsNaN(d.crossPosZ) || float.IsInfinity(d.crossPosZ)) d.crossPosZ = 1.85f;
            d.crossPosX = Mathf.Clamp(d.crossPosX, -4.2f, 4.2f);
            d.crossPosY = Mathf.Clamp(d.crossPosY, 0.25f, 3.2f);
            d.crossPosZ = Mathf.Clamp(d.crossPosZ, -4.3f, 2.7f);
            if (float.IsNaN(d.eqPosX) || float.IsInfinity(d.eqPosX)) d.eqPosX = 2.38f;
            if (float.IsNaN(d.eqPosY) || float.IsInfinity(d.eqPosY)) d.eqPosY = 1.32f;
            if (float.IsNaN(d.eqPosZ) || float.IsInfinity(d.eqPosZ)) d.eqPosZ = 1.85f;
            d.eqPosX = Mathf.Clamp(d.eqPosX, -4.2f, 4.2f);
            d.eqPosY = Mathf.Clamp(d.eqPosY, 0.25f, 3.2f);
            d.eqPosZ = Mathf.Clamp(d.eqPosZ, -4.3f, 2.7f);
            d.masterDb = Mathf.Clamp(d.masterDb, -40f, 0f);
            d.bassCrossover = Mathf.Clamp(d.bassCrossover, 40f, 200f);
            if (d.version < 17) d.abCompare = false;
            if (d.version < 16 || float.IsNaN(d.bassTrimDb) || float.IsInfinity(d.bassTrimDb) || d.bassTrimDb <= 0f) d.bassTrimDb = 10f;
            d.bassTrimDb = Mathf.Clamp(d.bassTrimDb, 0f, 18f);
            if (d.rangeScale < 0.05f) d.rangeScale = 1f;   // absent in older settings.json
            d.rangeScale = Mathf.Clamp(d.rangeScale, 0.4f, 1.6f);
            // forceAllChannels defaults to false when absent
            if (d.channelDb == null) d.channelDb = new float[0];
            if (d.channelMute == null) d.channelMute = new bool[0];
            if (d.channelDelayMs == null) d.channelDelayMs = new float[0];
            if (d.eqGainsDb == null || d.eqGainsDb.Length != 12)
            {
                var eg = new float[12];
                if (d.eqGainsDb != null) for (int i = 0; i < 12 && i < d.eqGainsDb.Length; i++) eg[i] = d.eqGainsDb[i];
                d.eqGainsDb = eg;
            }
            for (int i = 0; i < d.eqGainsDb.Length; i++)
            {
                if (float.IsNaN(d.eqGainsDb[i]) || float.IsInfinity(d.eqGainsDb[i])) d.eqGainsDb[i] = 0f;
                d.eqGainsDb[i] = Mathf.Clamp(d.eqGainsDb[i], -12f, 12f);
            }
            d.eqBand = Mathf.Clamp(d.eqBand, 0, 11);
            if (d.rtWidth < 320) d.rtWidth = 3840;
            if (d.rtHeight < 240) d.rtHeight = 2160;
            if (string.IsNullOrEmpty(d.screenMode)) d.screenMode = "full";
            if (d.sceneMode != "ocean" && d.sceneMode != "window") d.sceneMode = "theater";
            if (string.IsNullOrEmpty(d.mode)) d.mode = "desktop";
            if (d.windowWidth < 320) d.windowWidth = 1920;
            if (d.windowHeight < 240) d.windowHeight = 1080;
            for (int i = 0; i < d.channelDb.Length; i++) d.channelDb[i] = Mathf.Clamp(d.channelDb[i], -25f, 30f);
            for (int i = 0; i < d.channelDelayMs.Length; i++) d.channelDelayMs[i] = Mathf.Clamp(d.channelDelayMs[i], -100f, 100f);
        }

        public static void EnsureChannels(int n)
        {
            var d = Current;
            if (d.channelDb.Length != n)
            {
                var a = new float[n];
                for (int i = 0; i < n && i < d.channelDb.Length; i++) a[i] = d.channelDb[i];
                d.channelDb = a;
            }
            if (d.channelMute.Length != n)
            {
                var a = new bool[n];
                for (int i = 0; i < n && i < d.channelMute.Length; i++) a[i] = d.channelMute[i];
                d.channelMute = a;
            }
            if (d.channelDelayMs.Length != n)
            {
                var a = new float[n];
                for (int i = 0; i < n && i < d.channelDelayMs.Length; i++) a[i] = d.channelDelayMs[i];
                d.channelDelayMs = a;
            }
        }

        public static string Describe(SettingsData d)
        {
            var sb = new StringBuilder();
            sb.Append("masterDb=").Append(d.masterDb.ToString("0.0"));
            sb.Append(" masterMuted=").Append(d.masterMuted ? "1" : "0");
            sb.Append(" avLeadMs=").Append(d.avVideoLeadMs.ToString("0"));
            sb.Append(" bass=").Append(d.bassManagement ? "ON" : "OFF");
            sb.Append(" crossover=").Append(d.bassCrossover.ToString("0")).Append("Hz");
            sb.Append(" bassTrim=").Append(d.bassTrimDb.ToString("0")).Append("dB");
            sb.Append(" range=").Append(d.rangeScale.ToString("0.00")).Append("x");
            sb.Append(" reverb=").Append(d.reverbMix.ToString("0.00"));
            sb.Append(" out=").Append(string.IsNullOrEmpty(d.outputMode) ? "binaural" : d.outputMode);
            sb.Append(" allCh=").Append(d.forceAllChannels ? "ON" : "OFF");
            sb.Append(" ab=").Append(d.abCompare ? "ON" : "OFF");
            sb.Append(" spk=").Append(d.speakerVisible ? "ON" : "OFF");
            sb.Append(" follow=").Append(d.speakerFollowCamera ? "ON" : "OFF");
            sb.Append(" panel=(").Append(d.panelPosX.ToString("0.00")).Append(',').Append(d.panelPosY.ToString("0.00")).Append(',').Append(d.panelPosZ.ToString("0.00")).Append(')');
            sb.Append(" chDb=[");
            for (int i = 0; i < d.channelDb.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(d.channelDb[i].ToString("0.0"));
            }
            sb.Append("] chMute=[");
            for (int i = 0; i < d.channelMute.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(d.channelMute[i] ? "1" : "0");
            }
            sb.Append("] chDelayTrim=[");
            for (int i = 0; i < d.channelDelayMs.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(d.channelDelayMs[i].ToString("0.0"));
            }
            sb.Append("] rt=").Append(d.rtWidth).Append('x').Append(d.rtHeight);
            sb.Append(" screen=").Append(d.screenWidth.ToString("0.00")).Append('x').Append(d.screenHeight.ToString("0.00"));
            sb.Append(" bright=").Append(d.screenBrightness.ToString("0.00"));
            sb.Append(" mode=").Append(d.mode);
            sb.Append(" screenMode=").Append(d.screenMode).Append(' ').Append(d.windowWidth).Append('x').Append(d.windowHeight);
            sb.Append(" scene=").Append(string.IsNullOrEmpty(d.sceneMode) ? "theater" : d.sceneMode);
            sb.Append(" wave=").Append(d.waveHeight.ToString("0.00")).Append(" foamOff=").Append(d.foamOffset.ToString("0.00"));
            sb.Append(" tod=").Append(d.todEnabled ? TimeOfDay.Clock(d.todHour) : "off")
              .Append(d.todFlow ? "+flow(" + d.todDayMinutes.ToString("0.0") + "min/d)" : "+static");
            sb.Append(" lastFile=").Append(string.IsNullOrEmpty(d.lastFile) ? "(none)" : d.lastFile);
            sb.Append(" speakerPos=").Append(d.channelPosNames != null ? d.channelPosNames.Length : 0);
            return sb.ToString();
        }

        public static void MarkDirty()
        {
            dirty = true;
            lastChangeTime = Time.unscaledTime;
        }

        /// <summary>Call every frame; debounces saves to at most one every 0.4s after the last change.</summary>
        public static void Tick()
        {
            if (!dirty) return;
            if (Time.unscaledTime - lastChangeTime < 0.4f && Time.unscaledTime - lastSaveTime < 0.4f) return;
            if (Time.unscaledTime - lastChangeTime < 0.4f) return;
            Save(false);
        }

        public static void Save(bool force = false)
        {
            if (current == null) return;
            if (!force && Time.unscaledTime - lastSaveTime < 0.25f) return;
            dirty = false;
            lastSaveTime = Time.unscaledTime;
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(FilePath, JsonUtility.ToJson(current, true));
                Debug.Log("[ST][Settings] saved -> " + FilePath + " :: " + Describe(current));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Settings] save failed: " + e.Message);
            }
        }
    }
}
