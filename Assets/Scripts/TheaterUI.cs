using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using System.Runtime.InteropServices;

namespace SpatialTheater
{
    /// <summary>
    /// World-space mixing console (per-channel volume/mute + master) and the in-app file browser.
    /// Built entirely from code so the scene stays tiny. Visuals follow the Apple dark-mode
    /// design tokens in UiKit (rounded cards, capsule switches, thin sliders, pill buttons).
    /// </summary>
    public class TheaterUI : MonoBehaviour
    {
        public class Row
        {
            public GameObject root;
            public Image bg;
            public UiSlider bar;       // dB slider: -12..+6 dB
            public Text val;           // "+3.0 dB"
            public Image muteImg;
            public Text muteTxt;
            public Text delayTxt;
            public RectTransform meterFill;
            public Image meterImg;
            public Text meterTxt;
            public float shownDb = 999f;
            public float shownDelay = 999f;
            public int shownMeterDb = -999;
            public bool shownMuted = false;
            public bool shownSelected = false;
        }

        class RowClick : MonoBehaviour, IPointerClickHandler
        {
            public int index;
            public Action<int> onClick;
            public void OnPointerClick(PointerEventData e) { if (onClick != null) onClick(index); }
        }

        public AudioEngine engine;
        public TheaterBootstrap controller;
        public PlacementController placer;
        public TimeOfDayController tod;   // v42: assigned by TheaterBootstrap right after creation

        // ---- v40.3 experimental panel (behind camera): source directivity
        Canvas expCanvas;
        Canvas godRayCanvas;
        Canvas fieldCanvas;
        bool lastGodLayout = false;
        UiToggle dirToggle, admOffsetToggle, godRayToggle, godRayAlwaysToggle;
        Text godRayModeText;
        UiToggle fieldToggle, fieldScreenToggle, fieldBlockerToggle;
        UiSlider fieldHeightBar, fieldRangeBar;
        Text fieldHeightVal, fieldModeText, fieldResText, fieldStatsText, fieldRangeVal;
        UiSlider dirWeightBar, dirPowerBar, avLeadBar;
        Text dirWeightVal, dirPowerVal, avLeadVal;
        Text wallMatText, floorMatText, ceilingMatText, roomReflectText;
        RectTransform matPopup;
        int matPopupWhich = -1;
        InputField lyricsUrlInput;
        UiToggle headMotionToggle;
        UiSlider headMotionBar;
        UiSlider lineGainBar;
        Text lineGainVal;
        Text headMotionVal;
        Text headMotionLevelText;
        Text lineInputBtnText, lineInputDevText;
    Text lineInputChBtnText;
        RectTransform lineGuidePopup;
        float lineUiNext;
        UiToggle abToggle;

        // ---- v40.2 key binding UI
        RectTransform keyOverlay;
        Text keyStatusText;
        string captureAction = null;
        readonly List<Text> keyBtnTexts = new List<Text>();
        readonly List<string> keyBtnIds = new List<string>();

        Canvas mixerCanvas;
        Canvas browserCanvas;
        Image mixBg;
        RectTransform mixRoot;
        RectTransform spatialCard, bassCard;
        Text fileText, timeText, stateText, hintText, hintText2, masterValText, statusBig, modeText;
        UiSlider keySensBar;
        Text keySensVal;
        UiToggle keyGodHotkeysToggle;
        string lastDvKey; float dvNoticeUntil;
        Text chTitle, chCount;
        RectTransform progressFill;
        UiSlider masterBar;
        Image masterMuteImg;
        Text masterMuteText;
        Text masterLabel;
        UiToggle bassToggle;
        Text crossoverText;
        Text bassLevelText;
        Text bassInfo;
        UiSlider rangeBar;
        Text rangeValText;
        UiSlider reverbBar;
        Text reverbValText;
        UiToggle allChToggle;
        Text allChLabel;
        UiToggle spkToggle;
        Text spkLabel;
        UiToggle followToggle;
        Text followLabel;
        UiToggle lyricsToggle;
        Canvas crossCanvas;
        UiSlider crossBar;
        Text crossHzText, crossGearText;
        Image[] crossTicks;
        Canvas presetCanvas;
        // ---- v42 time-of-day panel
        Canvas todCanvas;
        UiToggle todToggle, todFlowToggle;
        UiSlider todHourBar, todDayBar;
        Text todHourVal, todDayVal, todStateText, todInfoText;
        float shownTodHour = -999f, shownTodDay = -999f;
        Canvas queueCanvas;
        readonly Text[] queueTexts = new Text[10];
        readonly Image[] queueRowBgs = new Image[10];
        Text queuePageText;
        int queuePage = 0;
        bool queueDirty = true;
        Canvas transportCanvas;
        readonly RectTransform[] specBars = new RectTransform[16];
        readonly float[] specBuf = new float[128];
        bool panelsHidden = false;
        bool mkPlay, mkNext, mkPrev, mkStop;
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        Text trTrackText, trTimeText, playBtnText, loopBtnText, abBtnText, sleepBtnText, trackBtnText;
        float transRefreshTimer = 0f;
        Canvas eqCanvas;
        UiSlider[] eqBars = new UiSlider[AudioEngine.EqBandCount];
        Text[] eqVals = new Text[AudioEngine.EqBandCount];
        Image[] eqRowBg = new Image[AudioEngine.EqBandCount];
        int eqSel = 2;
        Text screenBtnText;
        Text sceneBtnText;
        Text placeBtnText;
        Text followHintText;
        Text outputBtnText;
        Text outputInfoText;
        UiSlider waveBar;
        Text waveValText;
        float shownWave = -1f;
        float shownRange = -1f;
        float shownReverb = -1f;
        bool seeking = false;
        float seekPreviewT = 0f;
        const string DrivesView = "::drives::";
        const string NetView = "::net::";
        // async network listing (never block the UI thread on SMB timeouts)
        volatile bool netBusy = false;
        volatile bool netReady = false;
        volatile int netGen = 0;
        string netPendingDir = null;
        List<string> netResult = null;
        readonly object netLock = new object();
        // Windows common file dialog (network shares / any folder) run on a background thread
        volatile bool sysDialogBusy = false;
        volatile bool sysDialogReady = false;
        string sysDialogPath = null;
        readonly object sysDialogLock = new object();
        float meterTimer = 0f;
        float lastLevelLog = -99f;
        // panel placement (world-space drag + Tab summon)
        bool summoned = false;
        bool panelDragging = false;
        Canvas dragCanvas;
        Vector3 lastPanelPos = new Vector3(1.46f, 1.00f, 1.85f);
        Vector3 lastPanelRot = new Vector3(18f, 0f, 0f);
        Vector3 savedPos, savedRot;
        Plane dragPlane;
        Vector3 dragOffset;

        readonly List<Row> rows = new List<Row>();
        readonly List<GameObject> rowHeaders = new List<GameObject>();
        bool objectsCollapsed = true;   // v41.5: ADM object channels grouped & collapsed by default
        int selected = 0;
        // v41.7: ADM/Atmos "force all channels" is temporarily disabled; double-click forces it
        bool allChArmed = false;
        float allChArmTime = -10f;
        string toastText = "";
        float toastUntil = 0f;
        Canvas toastOverlay;
        Text toastOverlayText;
        RectTransform toastOverlayBarFill;
        // v41.13: first-run guide + channel diagnostic overlays
        Canvas guideOverlay, diagOverlay;
        Text diagTitleText, diagHintText, diagSubText;
        RectTransform diagBarFill;
        // v41.14: unified console with tab bar
        const int TabMix = 0, TabExp = 1, TabEqCross = 2, TabTransQueue = 3, TabPreset = 4, TabTod = 5, TabKeys = 6, TabCount = 7;
        static readonly string[] TabNames = { "混音", "实验", "均衡 / 分频", "播放 / 队列", "预设", "时间", "按键" };
        static readonly float[] TabWidths = { 112f, 112f, 150f, 150f, 112f, 92f, 112f };
        Canvas navCanvas;
        readonly Image[] tabBtnImgs = new Image[TabCount];
        int activeTab = 0;
        Vector3 consoleAnchor = new Vector3(1.46f, 1.00f, 1.85f);
        Quaternion consoleRot = Quaternion.Euler(18f, 0f, 0f);
        Vector3 savedAnchor;
        Quaternion savedRotQ = Quaternion.Euler(18f, 0f, 0f);

        // ---- browser state
        bool browserOpen = false;
        string curDir = "";
        readonly List<string> entries = new List<string>();
        int page = 0;
        const int PageSize = 12;
        Text browserPathText, browserPageText;
        readonly Button[] entryBtns = new Button[PageSize];
        readonly Text[] entryTexts = new Text[PageSize];

        // ---- layout constants (1000x940 top-left canvas coordinates)
        const float CanvasW = 1000f;
        const float CanvasH = 940f;
        const float Pad = 20f;
        const float RowTop = 150f;
        const float RowH = 38f;
        const float RowStep = 42f;
        const float SpatialH = 238f;
        const float BassH = 64f;

        const string HintKeys = "空格 播放/暂停 · R 重播 · ←/→ ±5s · [ ] 选通道 · -/= ±1dB · M 主静音";
        const string HintKeys2 = "H 隐藏面板 · P 摆位 · Z/X 距离感 · Q/E EQ ±1dB · 1-8 静音 · O 打开文件 · V 桌面/VR · ESC 鼠标 · 延迟自动对齐 ±0.5ms 微调";

        static readonly string[] Exts =
        {
            ".wav", ".flac", ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".ac3", ".dts", ".mka",
            ".mp4", ".mkv", ".mov", ".webm", ".ts", ".m2ts", ".m4v"
        };

        // ------------------------------------------------------------- construction

        public void Build(AudioEngine eng, TheaterBootstrap ctl)
        {
            engine = eng;
            controller = ctl;
            BuildMixer();
            BuildToastOverlay();
            BuildGuideOverlay();
            BuildDiagnosticOverlay();
            BuildKeyOverlay();
            BuildBrowser();
            BuildCrossoverPanel();
            BuildEqPanel();
            BuildTransportPanel();
            BuildQueuePanel();
            BuildPresetPanel();
            BuildTodPanel();
            BuildExpPanel();
            BuildGodRayPanel();
            BuildFieldPanel();
            BuildConsoleNav();
            ApplySavedPanelPose();
            browserCanvas.gameObject.SetActive(false);
            ShowTab(TabMix);
            RefreshAll();
        }

        static RectTransform StretchChild(Transform parent, string name, Color c, Sprite sprite = null)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var img = go.AddComponent<Image>();
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
            }
            img.color = c;
            img.raycastTarget = false;
            return rt;
        }

        static void SetBarT(RectTransform fill, float t)
        {
            if (fill == null) return;
            fill.anchorMin = new Vector2(0f, 0f);
            fill.anchorMax = new Vector2(Mathf.Clamp01(t), 1f);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
        }

        void BuildToastOverlay()
        {
            // v41.8c: prominent screen-space toast (panel footer/status can be off-screen or easy to miss)
            var go = new GameObject("ToastOverlay", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var cv = go.GetComponent<Canvas>();
            cv.renderMode = RenderMode.ScreenSpaceOverlay;
            cv.sortingOrder = 2000;
            var sc = go.GetComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1920f, 1080f);
            sc.matchWidthOrHeight = 0.5f;
            var bgGo = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(go.transform, false);
            var brt = (RectTransform)bgGo.transform;
            brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.20f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.sizeDelta = new Vector2(1000f, 76f);
            var img = bgGo.GetComponent<Image>();
            img.sprite = UiKit.Capsule(76);
            img.type = Image.Type.Sliced;
            img.color = new Color(0.04f, 0.05f, 0.08f, 0.88f);
            img.raycastTarget = false;
            var tgo = new GameObject("Text", typeof(RectTransform));
            tgo.transform.SetParent(bgGo.transform, false);
            var trt = (RectTransform)tgo.transform;
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(20f, 12f);
            trt.offsetMax = new Vector2(-20f, -4f);
            var t = tgo.AddComponent<Text>();
            t.font = UiKit.Font;
            t.fontSize = 27;
            t.fontStyle = FontStyle.Bold;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = new Color(1f, 0.86f, 0.45f, 1f);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            // v41.12: indeterminate progress bar (Atmos export)
            var barBgGo = new GameObject("BarBg", typeof(RectTransform));
            barBgGo.transform.SetParent(bgGo.transform, false);
            var brt2 = (RectTransform)barBgGo.transform;
            brt2.anchorMin = new Vector2(0f, 0f);
            brt2.anchorMax = new Vector2(1f, 0f);
            brt2.pivot = new Vector2(0.5f, 0f);
            brt2.offsetMin = new Vector2(40f, 12f);
            brt2.offsetMax = new Vector2(-40f, 17f);
            var barBg = barBgGo.AddComponent<Image>();
            barBg.color = new Color(1f, 1f, 1f, 0.16f);
            barBg.raycastTarget = false;
            var barFillGo = new GameObject("BarFill", typeof(RectTransform));
            barFillGo.transform.SetParent(barBgGo.transform, false);
            var bfrt = (RectTransform)barFillGo.transform;
            bfrt.anchorMin = new Vector2(0f, 0f);
            bfrt.anchorMax = new Vector2(0.25f, 1f);
            bfrt.offsetMin = Vector2.zero;
            bfrt.offsetMax = Vector2.zero;
            var barFill = barFillGo.AddComponent<Image>();
            barFill.color = new Color(1f, 0.86f, 0.45f, 1f);
            barFill.raycastTarget = false;
            toastOverlayBarFill = bfrt;
            barBgGo.SetActive(false);
            toastOverlay = cv;
            toastOverlayText = t;
            go.SetActive(false);
        }

        void BuildGuideOverlay()
        {
            var go = new GameObject("GuideOverlay", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var cv = go.GetComponent<Canvas>();
            cv.renderMode = RenderMode.ScreenSpaceOverlay;
            cv.sortingOrder = 3000;
            var sc = go.GetComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1920f, 1080f);
            sc.matchWidthOrHeight = 0.5f;
            var dimGo = new GameObject("Dim", typeof(RectTransform), typeof(Image));
            dimGo.transform.SetParent(go.transform, false);
            var drt = (RectTransform)dimGo.transform;
            drt.anchorMin = Vector2.zero; drt.anchorMax = Vector2.one;
            drt.offsetMin = Vector2.zero; drt.offsetMax = Vector2.zero;
            var dim = dimGo.GetComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.55f);
            dim.raycastTarget = true;

            var cardGo = new GameObject("Card", typeof(RectTransform), typeof(Image));
            cardGo.transform.SetParent(go.transform, false);
            var crt = (RectTransform)cardGo.transform;
            crt.anchorMin = crt.anchorMax = new Vector2(0.5f, 0.5f);
            crt.pivot = new Vector2(0.5f, 0.5f);
            crt.sizeDelta = new Vector2(860f, 360f);
            crt.anchoredPosition = Vector2.zero;
            var cimg = cardGo.GetComponent<Image>();
            cimg.sprite = UiKit.Capsule(20);
            cimg.type = Image.Type.Sliced;
            cimg.color = new Color(0.055f, 0.065f, 0.09f, 0.98f);
            cimg.raycastTarget = true;

            UiKit.Label(crt, "Title", "欢迎使用 SpatialTheater", 28, 40, 24, 780, 44, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
            UiKit.Label(crt, "L1", "1. 建议戴耳机体验（桌面默认双耳 HRTF 空间音频）。", 18, 40, 88, 780, 30, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Label(crt, "L2", "2. 接下来依次播放 6 个声道定位音，请按屏幕提示听方向。", 18, 40, 126, 780, 30, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Label(crt, "L3", "3. 如果方向不对，可先在「实验玩法」检查房间材质、混响和声源方向。", 18, 40, 164, 780, 30, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Label(crt, "Note", "以后可在「实验玩法」面板点「声道诊断」重新播放。", 14, 40, 204, 780, 26, UiKit.TextDim, TextAnchor.MiddleLeft);

            UiKit.Button(crt, "Start", "开始声道诊断", 16, 40, 272, 240, 48, delegate { if (controller != null) controller.OnGuideStart(); });
            UiKit.Button(crt, "Skip", "跳过", 15, 296, 272, 120, 48, delegate { if (controller != null) controller.OnGuideSkip(); });
            guideOverlay = cv;
            go.SetActive(false);
        }

        void BuildDiagnosticOverlay()
        {
            var go = new GameObject("DiagnosticOverlay", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var cv = go.GetComponent<Canvas>();
            cv.renderMode = RenderMode.ScreenSpaceOverlay;
            cv.sortingOrder = 2600;
            var sc = go.GetComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1920f, 1080f);
            sc.matchWidthOrHeight = 0.5f;

            var bgGo = new GameObject("Bg", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(go.transform, false);
            var brt = (RectTransform)bgGo.transform;
            brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0.16f);
            brt.pivot = new Vector2(0.5f, 0.5f);
            brt.sizeDelta = new Vector2(1100f, 150f);
            var img = bgGo.GetComponent<Image>();
            img.sprite = UiKit.Capsule(24);
            img.type = Image.Type.Sliced;
            img.color = new Color(0.04f, 0.05f, 0.08f, 0.92f);
            img.raycastTarget = false;

            diagTitleText = UiKit.Label(bgGo.transform, "Title", "", 30, 28, 14, 1044, 40, UiKit.TextMain, TextAnchor.MiddleCenter, false, true);
            diagHintText = UiKit.Label(bgGo.transform, "Hint", "", 21, 28, 58, 1044, 32, new Color(1f, 0.86f, 0.45f, 1f), TextAnchor.MiddleCenter);
            diagSubText = UiKit.Label(bgGo.transform, "Sub", "", 14, 28, 90, 1044, 22, UiKit.TextDim, TextAnchor.MiddleCenter);

            var barBgGo = new GameObject("BarBg", typeof(RectTransform));
            barBgGo.transform.SetParent(bgGo.transform, false);
            var bbrt = (RectTransform)barBgGo.transform;
            bbrt.anchorMin = new Vector2(0f, 0f);
            bbrt.anchorMax = new Vector2(1f, 0f);
            bbrt.pivot = new Vector2(0.5f, 0f);
            bbrt.offsetMin = new Vector2(48f, 18f);
            bbrt.offsetMax = new Vector2(-48f, 23f);
            var bb = barBgGo.AddComponent<Image>();
            bb.color = new Color(1f, 1f, 1f, 0.14f);
            bb.raycastTarget = false;
            var fillGo = new GameObject("Fill", typeof(RectTransform));
            fillGo.transform.SetParent(barBgGo.transform, false);
            diagBarFill = (RectTransform)fillGo.transform;
            diagBarFill.anchorMin = new Vector2(0f, 0f);
            diagBarFill.anchorMax = new Vector2(0f, 1f);
            diagBarFill.offsetMin = Vector2.zero; diagBarFill.offsetMax = Vector2.zero;
            var fill = fillGo.AddComponent<Image>();
            fill.color = new Color(1f, 0.86f, 0.45f, 1f);
            fill.raycastTarget = false;

            diagOverlay = cv;
            go.SetActive(false);
        }

        public void ShowGuideOverlay()
        {
            if (guideOverlay == null) return;
            guideOverlay.gameObject.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void HideGuideOverlay()
        {
            if (guideOverlay != null) guideOverlay.gameObject.SetActive(false);
        }

        public void ShowDiagnosticOverlay()
        {
            if (guideOverlay != null) guideOverlay.gameObject.SetActive(false);
            if (diagOverlay != null) diagOverlay.gameObject.SetActive(true);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void HideDiagnosticOverlay()
        {
            if (diagOverlay != null) diagOverlay.gameObject.SetActive(false);
        }

        public void UpdateDiagnosticOverlay(int idx, float within, bool waiting)
        {
            if (diagOverlay == null || !diagOverlay.gameObject.activeSelf) return;
            if (waiting)
            {
                if (diagTitleText != null) diagTitleText.text = "声道诊断 · 准备中…";
                if (diagHintText != null) diagHintText.text = "即将依次播放 6 个声道定位音，请戴好耳机并注意听方向";
                if (diagSubText != null) diagSubText.text = "ESC 退出";
                if (diagBarFill != null) { diagBarFill.anchorMin = new Vector2(0f, 0f); diagBarFill.anchorMax = new Vector2(0f, 1f); }
                return;
            }
            idx = Mathf.Clamp(idx, 0, DiagnosticTest.ChannelCount - 1);
            if (diagTitleText != null)
                diagTitleText.text = (idx + 1) + " / " + DiagnosticTest.ChannelCount + " · " + DiagnosticTest.Names[idx];
            if (diagHintText != null) diagHintText.text = DiagnosticTest.Hints[idx];
            if (diagSubText != null) diagSubText.text = "每声道 2 秒 · 听声音方向是否与提示一致 · ESC 退出";
            if (diagBarFill != null)
            {
                float frac = (idx + Mathf.Clamp01(within / DiagnosticTest.SlotDuration)) / DiagnosticTest.ChannelCount;
                diagBarFill.anchorMin = new Vector2(0f, 0f);
                diagBarFill.anchorMax = new Vector2(Mathf.Clamp01(frac), 1f);
                diagBarFill.offsetMin = Vector2.zero; diagBarFill.offsetMax = Vector2.zero;
            }
        }

        void BuildConsoleNav()
        {
            const float W = 1000f, H = 56f;
            navCanvas = UiKit.WorldCanvas("ConsoleNav", consoleAnchor, consoleRot, 0.0016f, W, H, transform);
            navCanvas.sortingOrder = 30;
            var root = (RectTransform)navCanvas.transform;
            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 16, new Color(0.055f, 0.062f, 0.078f, 0.94f));
            bg.raycastTarget = true;

            // drag strip along the very top of the tab bar
            var strip = new GameObject("NavDrag", typeof(RectTransform));
            var srt = (RectTransform)strip.transform;
            srt.SetParent(root, false);
            srt.anchorMin = srt.anchorMax = new Vector2(0f, 1f);
            srt.pivot = new Vector2(0f, 1f);
            srt.anchoredPosition = Vector2.zero;
            srt.sizeDelta = new Vector2(W, 10f);
            var simg = strip.AddComponent<Image>();
            simg.color = new Color(1f, 1f, 1f, 0.01f);
            simg.raycastTarget = true;
            var pd = strip.AddComponent<PanelDrag>();
            pd.ui = this;
            var grip = UiKit.Pill(root, "Grip", W * 0.5f - 26f, 2f, 52f, 4f, new Color(1f, 1f, 1f, 0.25f));
            grip.raycastTarget = false;

            const float tabH = 34f, gap = 8f, startX = 12f, tabY = 14f;
            float tx = startX;
            for (int i = 0; i < TabCount; i++)
            {
                int idx = i;
                float tabW = TabWidths[i];
                var b = UiKit.Button(root, "Tab" + i, TabNames[i], 14, tx, tabY, tabW, tabH, delegate { ShowTab(idx); }, true);
                tabBtnImgs[i] = b.GetComponent<Image>();
                tx += tabW + gap;
            }
            navCanvas.gameObject.SetActive(false);
        }

        public void ShowTab(int t)
        {
            t = Mathf.Clamp(t, 0, TabCount - 1);
            if (activeTab == TabKeys && t != TabKeys) { captureAction = null; }
            activeTab = t;
            panelsHidden = false;
            if (navCanvas != null) navCanvas.gameObject.SetActive(true);
            if (browserCanvas != null && browserOpen)
            {
                browserCanvas.gameObject.SetActive(true);
            }
            else
            {
                SetCanvasActive(mixerCanvas, t == TabMix || t == TabKeys);
                SetCanvasActive(expCanvas, t == TabExp);
                SetCanvasActive(godRayCanvas, t == TabExp);
                SetCanvasActive(fieldCanvas, t == TabExp);
                SetCanvasActive(eqCanvas, t == TabEqCross);
                SetCanvasActive(crossCanvas, t == TabEqCross);
                SetCanvasActive(transportCanvas, t == TabTransQueue);
                SetCanvasActive(queueCanvas, t == TabTransQueue);
                SetCanvasActive(presetCanvas, t == TabPreset);
                SetCanvasActive(todCanvas, t == TabTod);
                if (keyOverlay != null)
                {
                    bool kon = t == TabKeys;
                    keyOverlay.gameObject.SetActive(kon);
                    if (kon) RefreshKeybindUI();
                }
            }
            if (t == TabTransQueue) queueDirty = true;
            if (t == TabTod) RefreshTodUI(true);
            for (int i = 0; i < TabCount; i++)
            {
                if (tabBtnImgs[i] == null) continue;
                tabBtnImgs[i].color = i == activeTab ? new Color(0.04f, 0.52f, 1f, 0.95f) : UiKit.BtnBg;
            }
            ApplyConsoleLayout();
            Debug.Log("[ST][UI] tab=" + TabNames[t]);
        }

        static void SetCanvasActive(Canvas c, bool on)
        {
            if (c != null && c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
        }

        static void PanelExtent(Canvas c, out float w, out float h, out float scale)
        {
            RectTransform rt = (RectTransform)c.transform;
            w = rt.sizeDelta.x; h = rt.sizeDelta.y; scale = rt.localScale.x;
        }

        Vector3 PlaceTopLeft(Canvas c, Vector3 anchor, Quaternion rot, float offX = 0f, float offY = 0f)
        {
            float w, h, sc;
            PanelExtent(c, out w, out h, out sc);
            return anchor + rot * new Vector3((offX + w * 0.5f) * sc, -(offY + h * 0.5f) * sc, 0f);
        }

        void ApplyConsoleLayout()
        {
            if (mixerCanvas == null) return;
            // main mixer visual body is 1000x660 (canvas root is 940 tall to host key overlay)
            mixerCanvas.transform.SetPositionAndRotation(
                consoleAnchor + consoleRot * new Vector3(500f * 0.0016f, -470f * 0.0016f, 0f), consoleRot);
            // v42.31: in god view, the experiment tab panels follow the god camera so they stay readable/clickable
            bool godOn = controller != null && controller.godView != null && controller.godView.active;
            Vector3 expAnchor = consoleAnchor; Quaternion expRot = consoleRot;
            if (godOn)
            {
                Transform gc = controller.godView.Cam;
                if (gc != null)
                {
                    // camera-space placement: centre the experiment block on the god camera view
                    const float blkHalfW = (580f + 560f) * 0.5f * 0.0013f;   // ~0.741 m
                    const float blkHalfH = (184f + 238f) * 0.5f * 0.0013f;   // ~0.274 m
                    Vector3 center = gc.position + gc.forward * 2.3f;
                    expRot = gc.rotation;
                    expAnchor = center - gc.right * blkHalfW + gc.up * blkHalfH;
                }
            }
            Canvas[] subs = { expCanvas, godRayCanvas, fieldCanvas, eqCanvas, crossCanvas, transportCanvas, queueCanvas, presetCanvas, todCanvas };
            for (int i = 0; i < subs.Length; i++)
            {
                if (subs[i] == null) continue;
                float ox = 0f, oy = 0f;
                if (subs[i] == crossCanvas) ox = 490f;                 // 均衡 470 + 20 gap, side by side
                else if (subs[i] == godRayCanvas) ox = 580f;            // 实验玩法 560 + 20 gap, side by side
                else if (subs[i] == fieldCanvas) { ox = 580f; oy = 184f; } // below GOD-VIEW RAYS (H 172 + 12)
                else if (subs[i] == queueCanvas) oy = 194f;             // transport 182 + 12 gap, stacked
                bool expSub = subs[i] == expCanvas || subs[i] == godRayCanvas || subs[i] == fieldCanvas;
                Vector3 a = expSub ? expAnchor : consoleAnchor;
                Quaternion r = expSub ? expRot : consoleRot;
                subs[i].transform.SetPositionAndRotation(PlaceTopLeft(subs[i], a, r, ox, oy), r);
            }
            if (navCanvas != null)
            {
                if (godOn && controller.godView.Cam != null)
                {
                    // v42.33: keep the tab bar attached to the experiment block in god view
                    Transform gcN = controller.godView.Cam;
                    const float blkHalfH = (184f + 238f) * 0.5f * 0.0013f;
                    Vector3 tabsCenter = gcN.position + gcN.forward * 2.3f + gcN.up * (blkHalfH + 0.06f);
                    navCanvas.transform.SetPositionAndRotation(tabsCenter, expRot);
                }
                else
                {
                    navCanvas.transform.SetPositionAndRotation(
                        consoleAnchor + consoleRot * new Vector3(500f * 0.0016f, 36f * 0.0016f, 0f), consoleRot);
                }
            }
            if (browserCanvas != null)
                browserCanvas.transform.SetPositionAndRotation(
                    consoleAnchor + consoleRot * new Vector3(500f * 0.0016f, -380f * 0.0016f, 0f), consoleRot);
            if (mixerCanvas != null) lastPanelPos = consoleAnchor;
        }

        void BuildMixer()
        {
            // control desk: lower-right of the view, tilted back so it faces the eyes
            // (keeps the centre of the video screen clear)
            mixerCanvas = UiKit.WorldCanvas("MixerCanvas", new Vector3(1.46f, 1.00f, 1.85f),
                Quaternion.Euler(18f, 0f, 0f), 0.0016f, CanvasW, CanvasH, transform);
            mixRoot = (RectTransform)mixerCanvas.transform;

            mixBg = UiKit.Rounded(mixRoot, "Bg", 0, 0, CanvasW, 660, 18, UiKit.PanelBg);
            mixBg.raycastTarget = true;

            // ---- header: file name, time, state, hairline progress
            fileText = UiKit.Label(mixRoot, "File", "未加载文件", 22, Pad, 10, 560, 32, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
            timeText = UiKit.Label(mixRoot, "Time", "00:00 / 00:00", 16, 584, 13, 210, 26, UiKit.TextMain, TextAnchor.MiddleRight);
            stateText = UiKit.Label(mixRoot, "State", "", 13, 804, 15, 176, 24, UiKit.TextDim, TextAnchor.MiddleRight);

            var pbg = UiKit.Pill(mixRoot, "ProgressBg", Pad, 48, 960, 4, UiKit.TrackBg);
            pbg.raycastTarget = false;
            progressFill = StretchChild(pbg.transform, "Fill", UiKit.Accent, UiKit.Capsule(4));
            SetProgress(0f);

            var divider = UiKit.Place(mixRoot, "Divider", Pad, 60, 960, 1);
            var divImg = divider.gameObject.AddComponent<Image>();
            divImg.color = UiKit.Divider;
            divImg.raycastTarget = false;

            // ---- drag handle: invisible hit strip over the header + small grabber pill
            var handleGo = new GameObject("DragHandle", typeof(RectTransform));
            var hrt = (RectTransform)handleGo.transform;
            hrt.SetParent(mixRoot, false);
            hrt.anchorMin = hrt.anchorMax = new Vector2(0f, 1f);
            hrt.pivot = new Vector2(0f, 1f);
            hrt.anchoredPosition = new Vector2(0f, 0f);
            hrt.sizeDelta = new Vector2(CanvasW, 36f);
            var himg = handleGo.AddComponent<Image>();
            himg.color = new Color(0f, 0f, 0f, 0f);
            himg.raycastTarget = true;
            var pd = handleGo.AddComponent<PanelDrag>();
            pd.ui = this;
            var grip = UiKit.Pill(mixRoot, "Grip", 472, 4, 56, 5, new Color(1f, 1f, 1f, 0.30f));
            grip.raycastTarget = false;

            // ---- seek hit area over the hairline progress bar (click / drag to jump)
            var phit = UiKit.Place(mixRoot, "ProgressHit", Pad, 36, 960, 26);
            var phImg = phit.gameObject.AddComponent<Image>();
            phImg.color = new Color(0f, 0f, 0f, 0f);
            phImg.raycastTarget = true;
            var seekArea = phit.gameObject.AddComponent<UiSeekArea>();
            seekArea.onPreview = OnSeekPreview;
            seekArea.onCommit = OnSeekCommit;

            // ---- master row card
            var masterCard = UiKit.Rounded(mixRoot, "MasterCard", Pad, 68, 960, 52, 14, UiKit.CardBg);
            masterLabel = UiKit.Label(masterCard.transform, "Label", "主音量  MASTER", 15, 16, 0, 140, 52, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
            masterBar = UiKit.Slider(masterCard.transform, "MasterBar", 150, 8, 388, 36, 0f, 40f, OnMasterChanged);
            masterBar.fillImage.color = Color.white;
            masterBar.value = engine != null ? Mathf.Clamp(engine.masterDb + 40f, 0f, 40f) : 34f;
            masterBar.SetValue(masterBar.value);
            masterValText = UiKit.Label(masterCard.transform, "MasterVal", "-6.0 dB", 16, 540, 0, 88, 52, UiKit.TextMain, TextAnchor.MiddleRight);

            var mm = UiKit.Button(masterCard.transform, "MasterMute", "MUTE", 12, 640, 12, 66, 28, OnMasterMuteClicked);
            masterMuteImg = mm.GetComponent<Image>();
            masterMuteText = mm.transform.Find("Label").GetComponent<Text>();

            UiKit.Button(masterCard.transform, "OpenFile", "打开文件  O", 14, 718, 10, 226, 32, OnOpenFileClicked);

            // ---- section title: channels
            chTitle = UiKit.Label(mixRoot, "ChTitle", "声道  CHANNELS", 13, 24, 128, 300, 20, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);
            chCount = UiKit.Label(mixRoot, "ChCount", "", 12, 760, 128, 220, 20, UiKit.TextFaint, TextAnchor.MiddleRight);

            // ---- channel rows root
            var rowsRoot = new GameObject("Rows", typeof(RectTransform));
            var rr = (RectTransform)rowsRoot.transform;
            rr.SetParent(mixRoot, false);
            rr.anchorMin = rr.anchorMax = new Vector2(0f, 1f);
            rr.pivot = new Vector2(0f, 1f);
            rr.anchoredPosition = Vector2.zero;
            rr.sizeDelta = new Vector2(CanvasW, CanvasH);

            // ---- SPATIAL card (range / reverb / all-channels)
            spatialCard = UiKit.Rounded(mixRoot, "SpatialCard", Pad, 0, 960, SpatialH, 18, UiKit.CardBg).rectTransform;
            var sc = spatialCard;
            UiKit.Label(sc, "Title", "空间  SPATIAL", 13, 16, 8, 200, 20, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);
            var sbtn = UiKit.Button(sc, "ScreenMode", "窗口化", 12, 206, 0, 96, 30, OnScreenModeClicked);
            screenBtnText = sbtn.transform.Find("Label").GetComponent<Text>();
            var scbtn = UiKit.Button(sc, "SceneMode", "场景: 影院", 12, 306, 0, 112, 30, OnSceneModeClicked);
            sceneBtnText = scbtn.transform.Find("Label").GetComponent<Text>();
            spkLabel = UiKit.Label(sc, "SpkLabel", "音箱显示 SPK VIS", 13, 420, 3, 150, 32, UiKit.TextDim, TextAnchor.MiddleRight);
            spkToggle = UiKit.Toggle(sc, "SpkToggle", 576, 4, SettingsStore.Current.speakerVisible, OnSpeakerToggleValue);
            allChLabel = UiKit.Label(sc, "AllChLabel", "全声道 ALL CH", 13, 700, 3, 188, 32, UiKit.TextDim, TextAnchor.MiddleRight);
            allChToggle = UiKit.Toggle(sc, "AllChToggle", 894, 4, false, OnAllChannelToggleValue);

            UiKit.Label(sc, "RangeLabel", "距离感  RANGE", 15, 16, 32, 140, 36, UiKit.TextMain);
            rangeBar = UiKit.Slider(sc, "RangeBar", 158, 32, 650, 36, AudioEngine.RangeMin, AudioEngine.RangeMax, OnRangeChanged);
            rangeValText = UiKit.Label(sc, "RangeVal", "1.00x", 16, 820, 32, 100, 36, UiKit.TextMain, TextAnchor.MiddleRight);
            float rv = engine != null ? Mathf.Clamp(engine.rangeScale, AudioEngine.RangeMin, AudioEngine.RangeMax) : 1f;
            rangeBar.SetValue(rv);
            rangeValText.text = rv.ToString("0.00") + "x";
            shownRange = rv;

            UiKit.Label(sc, "ReverbLabel", "混响  REVERB", 15, 16, 72, 140, 36, UiKit.TextMain);
            reverbBar = UiKit.Slider(sc, "ReverbBar", 158, 72, 650, 36, AudioEngine.ReverbMin, AudioEngine.ReverbMax, OnReverbChanged);
            reverbValText = UiKit.Label(sc, "ReverbVal", "45%", 16, 820, 72, 100, 36, UiKit.TextMain, TextAnchor.MiddleRight);
            float rvb = engine != null ? Mathf.Clamp01(engine.reverbMix) : 0.45f;
            reverbBar.SetValue(rvb);
            reverbValText.text = Mathf.RoundToInt(rvb * 100f) + "%";
            shownReverb = rvb;

            UiKit.Label(sc, "FollowLabel", "跟随相机  FOLLOW", 15, 16, 112, 150, 36, UiKit.TextMain);
            followToggle = UiKit.Toggle(sc, "FollowToggle", 158, 116, SettingsStore.Current.speakerFollowCamera, OnFollowToggleValue);
            UiKit.Label(sc, "FollowHint", "开: 音箱随视角整体移动   关: 世界固定", 12, 232, 112, 400, 36, UiKit.TextDim);
            var pbtn = UiKit.Button(sc, "PlaceMode", "摆位模式  P", 13, 650, 114, 152, 32, OnPlaceClicked);
            placeBtnText = pbtn.transform.Find("Label").GetComponent<Text>();
            UiKit.Button(sc, "ResetPlace", "恢复默认位置", 12, 808, 114, 136, 32, OnResetPlaceClicked);

            UiKit.Label(sc, "WaveLabel", "浪高  WAVE", 15, 16, 152, 140, 36, UiKit.TextMain);
            waveBar = UiKit.Slider(sc, "WaveBar", 158, 152, 650, 36, 0.15f, 1.5f, OnWaveChanged);
            waveValText = UiKit.Label(sc, "WaveVal", "0.31", 16, 820, 152, 100, 36, UiKit.TextMain, TextAnchor.MiddleRight);
            float wv0 = Mathf.Clamp(SettingsStore.Current.waveHeight, 0.15f, 1.5f);
            waveBar.SetValue(wv0);
            waveValText.text = wv0.ToString("0.00");
            shownWave = wv0;

            UiKit.Label(sc, "OutLabel", "输出  OUTPUT", 15, 16, 192, 140, 36, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
            var ob = UiKit.Button(sc, "OutputMode", "双耳 BINAURAL", 13, 158, 192, 168, 32, OnOutputModeClicked);
            outputBtnText = ob.transform.Find("Label").GetComponent<Text>();
            outputInfoText = UiKit.Label(sc, "OutInfo", "", 12, 338, 192, 380, 36, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Button(sc, "KeysBtn", "按键设置…", 13, 748, 192, 196, 32, OnKeysClicked);

            // ---- BASS card
            bassCard = UiKit.Rounded(mixRoot, "BassCard", Pad, 0, 960, BassH, 18, UiKit.CardBg).rectTransform;
            UiKit.Label(bassCard, "BassLabel", "低音管理  BASS", 15, 16, 0, 140, BassH, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
            bassToggle = UiKit.Toggle(bassCard, "BassToggle", 158, 16, false, OnBassToggleValue);
            var cb = UiKit.Button(bassCard, "Crossover", "分频 80 Hz", 13, 222, 16, 130, 32, OnCrossoverCycle);
            crossoverText = cb.transform.Find("Label").GetComponent<Text>();
            var blb = UiKit.Button(bassCard, "BassLevel", "低音 标准", 13, 366, 16, 140, 32, OnBassLevelCycle);
            bassLevelText = blb.transform.Find("Label").GetComponent<Text>();
            bassInfo = UiKit.Label(bassCard, "BassInfo", "", 11, 514, 0, 160, BassH, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Label(bassCard, "LyricsLabel", "歌词  LYRICS", 13, 676, 0, 168, BassH, UiKit.TextDim, TextAnchor.MiddleRight);
            lyricsToggle = UiKit.Toggle(bassCard, "LyricsToggle", 856, 16, SettingsStore.Current.showLyrics, OnLyricsToggleValue);

            // ---- footer
            hintText = UiKit.Label(mixRoot, "Hint", HintKeys, 12, Pad, 0, 740, 18, UiKit.TextDim);
            modeText = UiKit.Label(mixRoot, "Mode", "模式: 桌面", 12, 780, 0, 200, 18, UiKit.TextFaint, TextAnchor.MiddleRight);
            hintText2 = UiKit.Label(mixRoot, "Hint2", HintKeys2, 12, Pad, 0, 960, 18, UiKit.TextFaint);
            RefreshHintTexts();

            statusBig = UiKit.Label(mixRoot, "StatusBig", "", 28, 0, 420, 1000, 70, UiKit.TextMain, TextAnchor.MiddleCenter, false, true);
            statusBig.gameObject.SetActive(false);

            LayoutSections(0);
        }

        /// <summary>Standalone 12-detent crossover control panel (drag it anywhere).</summary>
        void BuildCrossoverPanel()
        {
            const float W = 430f, H = 256f;
            crossCanvas = UiKit.WorldCanvas("CrossCanvas",
                new Vector3(SettingsStore.Current.crossPosX, SettingsStore.Current.crossPosY, SettingsStore.Current.crossPosZ),
                Quaternion.Euler(18f, 0f, 0f), 0.0013f, W, H, transform);
            var root = (RectTransform)crossCanvas.transform;

            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 18, UiKit.PanelBg);
            bg.raycastTarget = true;

            // drag handle (top strip) + grip pill
            var handleGo = new GameObject("DragHandle", typeof(RectTransform));
            var hrt = (RectTransform)handleGo.transform;
            hrt.SetParent(root, false);
            hrt.anchorMin = hrt.anchorMax = new Vector2(0f, 1f);
            hrt.pivot = new Vector2(0f, 1f);
            hrt.anchoredPosition = Vector2.zero;
            hrt.sizeDelta = new Vector2(W, 40f);
            var himg = handleGo.AddComponent<Image>();
            himg.color = new Color(0f, 0f, 0f, 0f);
            himg.raycastTarget = true;
            var pd = handleGo.AddComponent<PanelDrag>();
            pd.ui = this;
            pd.target = crossCanvas;
            var grip = UiKit.Pill(root, "Grip", 190, 4, 50, 5, new Color(1f, 1f, 1f, 0.30f));
            grip.raycastTarget = false;

            UiKit.Label(root, "Title", "低音分频  CROSSOVER", 13, 18, 8, 260, 24, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);
            crossHzText = UiKit.Label(root, "Hz", "80 Hz", 40, 18, 32, 240, 54, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
            crossGearText = UiKit.Label(root, "Gear", "3 / 12", 15, 270, 52, 144, 30, UiKit.TextDim, TextAnchor.MiddleRight);

            crossBar = UiKit.Slider(root, "CrossBar", 22, 96, 386, 40, 0f, Crossovers.Length - 1, OnCrossSliderChanged);
            crossTicks = new Image[Crossovers.Length];
            float usable = 386f - 20f;   // width minus slider padX*2
            for (int i = 0; i < Crossovers.Length; i++)
            {
                float x = 22f + 10f + usable * i / (Crossovers.Length - 1);
                var tick = UiKit.Place(root, "Tick" + i, x - 1f, 140f, 2f, 8f);
                var ti = tick.gameObject.AddComponent<Image>();
                ti.color = new Color(1f, 1f, 1f, 0.22f);
                ti.raycastTarget = false;
                crossTicks[i] = ti;
            }
            UiKit.Label(root, "Min", "40 Hz", 11, 18, 152, 80, 20, UiKit.TextFaint);
            UiKit.Label(root, "Max", "200 Hz", 11, 332, 152, 80, 20, UiKit.TextFaint, TextAnchor.MiddleRight);

            UiKit.Button(root, "Prev", "−", 20, 18, 194, 96, 42, delegate { StepCrossover(-1); }, false);
            UiKit.Label(root, "Hint", "Q / E 切换挡位", 12, 114, 194, 202, 42, UiKit.TextDim, TextAnchor.MiddleCenter);
            UiKit.Button(root, "Next", "+", 20, 316, 194, 96, 42, delegate { StepCrossover(1); }, false);

            RefreshBassUI();
        }

        /// <summary>Standalone 12-band full-range equalizer panel (20 Hz .. 16 kHz, two columns of six).</summary>
        void AddDragHandle(RectTransform root, Canvas canvas, float w, float h, float x = 0f)
        {
            var go = new GameObject("DragHandle", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(root, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, 0f);
            rt.sizeDelta = new Vector2(w, h);
            var img = go.AddComponent<Image>();
            img.color = new Color(1f, 1f, 1f, 0.02f);
            img.raycastTarget = true;
            var pd = go.AddComponent<PanelDrag>();
            pd.ui = this; pd.target = canvas;
        }

        /// <summary>v37: standalone transport panel (prev / play-pause / stop / next / loop / A-B / sleep).</summary>
        void BuildTransportPanel()
        {
            const float W = 1080f, H = 182f;
            SettingsData pst = SettingsStore.Current;
            transportCanvas = UiKit.WorldCanvas("TransportCanvas",
                new Vector3(pst.transPosX, pst.transPosY, pst.transPosZ), Quaternion.Euler(18f, 0f, 0f), 0.0013f, W, H, transform);
            var root = (RectTransform)transportCanvas.transform;
            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 18, UiKit.PanelBg);
            bg.raycastTarget = true;
            AddDragHandle(root, transportCanvas, W, 28f);

            UiKit.Label(root, "Title", "播放控制  TRANSPORT", 12, 18, 6, 240, 22, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);
            trTimeText = UiKit.Label(root, "Time", "0:00 / 0:00", 12, 710, 6, 184, 22, UiKit.TextFaint, TextAnchor.MiddleRight);
            trTrackText = UiKit.Label(root, "Track", "未播放", 15, 18, 28, 680, 26, UiKit.TextMain, TextAnchor.MiddleLeft);

            float bx = 16f;
            var bPrev = UiKit.Button(root, "Prev", "上一曲", 13, bx, 70, 96, 40, OnPrevClicked); bx += 106f;
            var bPlay = UiKit.Button(root, "Play", "播放", 13, bx, 70, 96, 40, OnPlayClicked);
            playBtnText = bPlay.transform.Find("Label").GetComponent<Text>(); bx += 106f;
            var bStop = UiKit.Button(root, "Stop", "停止", 13, bx, 70, 88, 40, OnStopClicked); bx += 98f;
            var bNext = UiKit.Button(root, "Next", "下一曲", 13, bx, 70, 96, 40, OnNextClicked); bx += 112f;
            var bLoop = UiKit.Button(root, "Loop", "顺序", 13, bx, 70, 104, 40, OnLoopClicked);
            loopBtnText = bLoop.transform.Find("Label").GetComponent<Text>(); bx += 114f;
            var bAB = UiKit.Button(root, "AB", "A-B", 13, bx, 70, 76, 40, OnABClicked);
            abBtnText = bAB.transform.Find("Label").GetComponent<Text>(); bx += 86f;
            var bSleep = UiKit.Button(root, "Sleep", "定时", 13, bx, 70, 84, 40, OnSleepClicked);
            sleepBtnText = bSleep.transform.Find("Label").GetComponent<Text>(); bx += 94f;
            UiKit.Button(root, "Queue", "队列", 13, bx, 70, 72, 40, OnQueueClicked); bx += 82f;
            UiKit.Button(root, "Presets", "预设", 13, bx, 70, 64, 40, OnPresetClicked); bx += 74f;
            var bTrack = UiKit.Button(root, "AudioTrack", "音轨 -", 12, bx, 70, 190, 40, OnAudioTrackClicked);
            trackBtnText = bTrack.transform.Find("Label").GetComponent<Text>();

            // 16-bar spectrum (bottom strip)
            float sw = 724f / 16f - 3f;
            for (int i = 0; i < 16; i++)
            {
                var go = new GameObject("Spec" + i, typeof(RectTransform));
                var rt = (RectTransform)go.transform;
                rt.SetParent(root, false);
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.sizeDelta = new Vector2(sw, 2f);
                rt.anchoredPosition = new Vector2(18f + i * (sw + 3f), -168f);
                var im = go.AddComponent<Image>();
                im.color = new Color(1f, 1f, 1f, 0.55f);
                im.raycastTarget = false;
                specBars[i] = rt;
            }
        }

        void BuildPresetPanel()
        {
            const float W = 560f, H = 176f;
            SettingsData pst = SettingsStore.Current;
            presetCanvas = UiKit.WorldCanvas("PresetCanvas", new Vector3(pst.presetPosX, pst.presetPosY, pst.presetPosZ),
                Quaternion.Euler(18f, 0f, 0f), 0.0013f, W, H, transform);
            var root = (RectTransform)presetCanvas.transform;
            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 18, UiKit.PanelBg);
            bg.raycastTarget = true;
            AddDragHandle(root, presetCanvas, W - 90f, 30f);
            UiKit.Label(root, "Title", "预设  PRESETS", 12, 16, 6, 220, 22, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);
            UiKit.Button(root, "PClose", "返回", 12, W - 84, 2, 68, 28, OnPresetCloseClicked);
            UiKit.Label(root, "TL", "调音", 13, 16, 40, 60, 30, UiKit.TextDim);
            UiKit.Label(root, "CL", "观影位", 13, 16, 96, 60, 30, UiKit.TextDim);
            UiKit.Label(root, "SL", "测试", 13, 16, 140, 60, 30, UiKit.TextDim);
            UiKit.Button(root, "TestCh", "粉噪 7.1 声道 1", 12, 88, 140, 160, 30, OnTestClicked);
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                float x = 88f + i * 150f;
                UiKit.Button(root, "TLoad" + i, "调音 " + (i + 1), 12, x, 40, 84, 34, delegate { if (controller != null) { controller.LoadTunePreset(k); RefreshAll(); } });
                UiKit.Button(root, "TSave" + i, "存 " + (i + 1), 12, x + 88f, 40, 48, 34, delegate { if (controller != null) controller.SaveTunePreset(k); });
                UiKit.Button(root, "CLoad" + i, "观影位 " + (i + 1), 12, x, 96, 84, 34, delegate { if (controller != null) controller.LoadCamPreset(k); });
                UiKit.Button(root, "CSave" + i, "存 " + (i + 1), 12, x + 88f, 96, 48, 34, delegate { if (controller != null) controller.SaveCamPreset(k); });
            }
        }

        // ------------------------------------------------------------- v42: time-of-day tab

        void BuildTodPanel()
        {
            const float W = 660f, H = 400f;
            todCanvas = UiKit.WorldCanvas("TodCanvas", consoleAnchor, consoleRot, 0.0013f, W, H, transform);
            var root = (RectTransform)todCanvas.transform;
            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 18, UiKit.PanelBg);
            bg.raycastTarget = true;
            AddDragHandle(root, todCanvas, W - 90f, 30f);
            UiKit.Label(root, "Title", "时间天空  TIME OF DAY", 12, 16, 6, 300, 22, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);
            UiKit.Button(root, "TodClose", "返回", 12, W - 84, 2, 68, 28, OnTodCloseClicked);

            var td = tod != null ? tod : (controller != null ? controller.tod : null);
            bool en = td != null ? td.todEnabled : SettingsStore.Current.todEnabled;
            float hr = td != null ? td.hour : SettingsStore.Current.todHour;
            bool fl = td != null ? td.flow : SettingsStore.Current.todFlow;
            float dm = td != null ? td.dayMinutes : SettingsStore.Current.todDayMinutes;

            // ---- master switch
            UiKit.Label(root, "OnLabel", "TOD 天空与光照", 14, 16, 44, 230, 34, UiKit.TextMain, TextAnchor.MiddleLeft);
            todToggle = UiKit.Toggle(root, "TodToggle", 256, 46, en, OnTodToggle);
            UiKit.Label(root, "OnHint", "影院场景保持原灯光", 12, 370, 44, 260, 34, UiKit.TextFaint, TextAnchor.MiddleRight);

            // ---- hour slider
            UiKit.Label(root, "HourLabel", "时刻  TIME", 13, 16, 92, 110, 34, UiKit.TextDim, TextAnchor.MiddleLeft);
            todHourBar = UiKit.Slider(root, "HourBar", 134, 92, 400, 34, 0f, 24f, OnTodHour);
            todHourBar.SetValue(Mathf.Clamp(hr, 0f, 24f));
            todHourVal = UiKit.Label(root, "HourVal", TimeOfDay.Clock(hr), 16, 544, 92, 100, 34, UiKit.TextMain, TextAnchor.MiddleRight);

            // ---- quick presets (dawn / noon / dusk / night)
            UiKit.Label(root, "PresetLabel", "快捷  PRESET", 13, 16, 138, 110, 34, UiKit.TextDim, TextAnchor.MiddleLeft);
            UiKit.Button(root, "TodDawn", "黎明", 13, 134, 138, 84, 30, delegate { OnTodPreset(5.5f); });
            UiKit.Button(root, "TodNoon", "正午", 13, 226, 138, 84, 30, delegate { OnTodPreset(12.5f); });
            UiKit.Button(root, "TodDusk", "黄昏", 13, 318, 138, 84, 30, delegate { OnTodPreset(18.5f); });
            UiKit.Button(root, "TodNight", "夜晚", 13, 410, 138, 84, 30, delegate { OnTodPreset(0f); });

            // ---- time flow + day length
            UiKit.Label(root, "FlowLabel", "时间流动  FLOW", 13, 16, 188, 160, 34, UiKit.TextDim, TextAnchor.MiddleLeft);
            todFlowToggle = UiKit.Toggle(root, "FlowToggle", 176, 190, fl, OnTodFlow);
            UiKit.Label(root, "DayLabel", "一天时长", 13, 252, 188, 70, 34, UiKit.TextDim, TextAnchor.MiddleLeft);
            todDayBar = UiKit.Slider(root, "DayBar", 326, 188, 240, 34, 1f, 30f, OnTodDayMinutes);
            todDayBar.SetValue(Mathf.Clamp(dm, 1f, 30f));
            todDayVal = UiKit.Label(root, "DayVal", Mathf.RoundToInt(dm) + " 分钟", 14, 574, 188, 74, 34, UiKit.TextMain, TextAnchor.MiddleRight);

            // ---- state card
            var card = UiKit.Rounded(root, "StateCard", 16, 232, W - 32, 82, 14, UiKit.CardBg);
            todStateText = UiKit.Label(card.transform, "State", "", 14, 16, 10, W - 64, 30, UiKit.TextMain, TextAnchor.MiddleLeft);
            todInfoText = UiKit.Label(card.transform, "Info", "", 12, 16, 42, W - 64, 30, UiKit.TextDim, TextAnchor.MiddleLeft);

            // ---- footer hint
            UiKit.Label(root, "TodHint1", "自研天空：渐变天空 + 太阳盘/光晕 + 夜空星星 + 程序化云；联动方向光、环境光、雾与海面颜色（海洋 / 海景窗）。", 11, 16, 324, W - 32, 22, UiKit.TextFaint, TextAnchor.MiddleLeft);
            UiKit.Label(root, "TodHint2", "命令行：-todoff 关闭 · -tod=18.5 指定时刻 · -todflow 启动时间流动；设置自动保存。", 11, 16, 348, W - 32, 22, UiKit.TextFaint, TextAnchor.MiddleLeft);

            shownTodHour = -999f; shownTodDay = -999f;
            RefreshTodUI(true);
        }

        void OnTodCloseClicked() { ShowTab(TabMix); }

        TimeOfDayController Tod { get { return tod != null ? tod : (controller != null ? controller.tod : null); } }

        void OnTodToggle(bool v)
        {
            var t = Tod;
            if (t != null) t.SetEnabled(v);
            else { SettingsStore.Current.todEnabled = v; SettingsStore.MarkDirty(); }
            RefreshTodUI(true);
            Debug.Log("[ST][UI] tod enabled=" + v);
        }

        void OnTodHour(float v)
        {
            var t = Tod;
            if (t != null) t.SetHour(v);
            else { SettingsStore.Current.todHour = TimeOfDay.WrapHour(v); SettingsStore.MarkDirty(); }
            RefreshTodLabels();
        }

        void OnTodFlow(bool v)
        {
            var t = Tod;
            if (t != null) t.SetFlow(v);
            else { SettingsStore.Current.todFlow = v; SettingsStore.MarkDirty(); }
            RefreshTodLabels();
            Debug.Log("[ST][UI] tod flow=" + v);
        }

        void OnTodDayMinutes(float v)
        {
            var t = Tod;
            if (t != null) t.SetDayMinutes(v);
            else { SettingsStore.Current.todDayMinutes = v; SettingsStore.MarkDirty(); }
            RefreshTodLabels();
        }

        void OnTodPreset(float h) { OnTodHour(h); }

        void RefreshTodLabels()
        {
            var t = Tod;
            bool en = t != null ? t.todEnabled : SettingsStore.Current.todEnabled;
            float hr = t != null ? t.hour : SettingsStore.Current.todHour;
            bool fl = t != null ? t.flow : SettingsStore.Current.todFlow;
            float dm = t != null ? t.dayMinutes : SettingsStore.Current.todDayMinutes;
            if (todHourVal != null) todHourVal.text = TimeOfDay.Clock(hr);
            if (todDayVal != null) todDayVal.text = Mathf.RoundToInt(dm) + " 分钟";
            if (todStateText != null)
            {
                if (t != null) todStateText.text = t.StatusLine();
                else todStateText.text = (en ? TimeOfDay.NameOf(hr) + " " + TimeOfDay.Clock(hr) : "已关闭 · 使用默认日间外观");
            }
            if (todInfoText != null)
            {
                float speed = 24f / Mathf.Max(0.1f, dm * 60f);   // simulated hours per real second
                string s = fl ? string.Format("时间流动中 · {0} 分钟 = 1 天（约 {1:0.0} 小时/秒）", Mathf.RoundToInt(dm), speed)
                              : string.Format("时间静止 · 开启流动后 {0} 分钟走完 1 天", Mathf.RoundToInt(dm));
                if (!en) s = "TOD 已关闭：恢复 v41 默认日间外观，时刻设置保留";
                todInfoText.text = s;
            }
        }

        void RefreshTodUI(bool force = false)
        {
            if (todCanvas == null || !todCanvas.gameObject.activeSelf) return;
            var t = Tod;
            bool en = t != null ? t.todEnabled : SettingsStore.Current.todEnabled;
            float hr = t != null ? t.hour : SettingsStore.Current.todHour;
            bool fl = t != null ? t.flow : SettingsStore.Current.todFlow;
            float dm = t != null ? t.dayMinutes : SettingsStore.Current.todDayMinutes;
            if (todToggle != null && (force || todToggle.on != en)) todToggle.SetOn(en, false);
            if (todFlowToggle != null && (force || todFlowToggle.on != fl)) todFlowToggle.SetOn(fl, false);
            if (todHourBar != null && (force || Mathf.Abs(hr - shownTodHour) > 0.005f))
            {
                shownTodHour = hr;
                if (!todHourBar.dragging) todHourBar.SetValue(Mathf.Clamp(hr, 0f, 24f));
            }
            if (todDayBar != null && (force || Mathf.Abs(dm - shownTodDay) > 0.05f))
            {
                shownTodDay = dm;
                if (!todDayBar.dragging) todDayBar.SetValue(Mathf.Clamp(dm, 1f, 30f));
            }
            if (todToggle != null) todToggle.dimmed = false;
            RefreshTodLabels();
        }

        void BuildExpPanel()
        {
            const float W = 560f, H = 800f;
            Camera cam = MainCam;
            Vector3 pos; Quaternion rot;
            if (cam != null)
            {
                Vector3 fwd = cam.transform.forward; fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.0001f) fwd = cam.transform.forward;
                else fwd.Normalize();
                Vector3 back = -fwd;
                pos = cam.transform.position + back * 1.55f + Vector3.down * 0.05f;
                float yawB = Mathf.Atan2(back.x, back.z) * Mathf.Rad2Deg;
                rot = Quaternion.Euler(0f, yawB, 0f) * Quaternion.Euler(12f, 0f, 0f);
            }
            else { pos = new Vector3(0f, 1.3f, -1.55f); rot = Quaternion.Euler(12f, 180f, 0f); }
            expCanvas = UiKit.WorldCanvas("ExpCanvas", pos, rot, 0.0013f, W, H, transform);
            var root = (RectTransform)expCanvas.transform;
            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 18, UiKit.PanelBg);
            bg.raycastTarget = true;
            AddDragHandle(root, expCanvas, W - 30f, 30f);
            UiKit.Label(root, "Title", "实验玩法  EXPERIMENTS", 12, 16, 6, 300, 22, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);

            UiKit.Label(root, "DirLabel", "声源方向  DIRECTIVITY", 14, 16, 42, 230, 34, UiKit.TextMain, TextAnchor.MiddleLeft);
            dirToggle = UiKit.Toggle(root, "DirToggle", 244, 46, SettingsStore.Current.sourceDirectivity, OnDirToggle);
            UiKit.Label(root, "AbLabel", "A/B 原声↔空间化", 12, 310, 42, 170, 34, UiKit.TextDim, TextAnchor.MiddleLeft);
            abToggle = UiKit.Toggle(root, "AbToggle", 488, 45, SettingsStore.Current.abCompare, OnAbToggle);

            UiKit.Label(root, "DirWeightLabel", "指向性强度  WEIGHT", 13, 16, 86, 210, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            dirWeightBar = UiKit.Slider(root, "DirWeightBar", 226, 86, 244, 30, 0f, 1f, OnDirWeight);
            dirWeightVal = UiKit.Label(root, "DirWeightVal", "0.50", 13, 474, 86, 70, 30, UiKit.TextMain, TextAnchor.MiddleRight);

            UiKit.Label(root, "DirPowerLabel", "指向性锐度  POWER", 13, 16, 124, 210, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            dirPowerBar = UiKit.Slider(root, "DirPowerBar", 226, 124, 244, 30, 0f, 4f, OnDirPower);
            dirPowerVal = UiKit.Label(root, "DirPowerVal", "1.0", 13, 474, 124, 70, 30, UiKit.TextMain, TextAnchor.MiddleRight);

            UiKit.Label(root, "AvLeadLabel", "音画同步  A/V SYNC (ms)", 13, 16, 162, 210, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            avLeadBar = UiKit.Slider(root, "AvLeadBar", 226, 162, 244, 30, -300f, 1000f, OnAvLead);
            avLeadVal = UiKit.Label(root, "AvLeadVal", "0", 13, 474, 162, 70, 30, UiKit.TextMain, TextAnchor.MiddleRight);

            UiKit.Label(root, "DirInfo", "声源方向：摆位模式 R 旋转手柄转动音箱按朝向衰减；音画同步：画面偏慢时调大（正值=画面提前）", 11, 16, 204, W - 32, 44, UiKit.TextFaint, TextAnchor.MiddleLeft);

            // ---- v41.12: experimental ADM object drag offsets
            UiKit.Label(root, "AdmOffLabel", "ADM 对象拖动偏移（实验）", 14, 16, 258, 260, 32, UiKit.TextMain, TextAnchor.MiddleLeft);
            admOffsetToggle = UiKit.Toggle(root, "AdmOffToggle", 290, 260, SettingsStore.Current.admObjectOffsetDrag, OnAdmOffsetToggle);

            // ---- v41.12: room acoustic materials
            UiKit.Label(root, "RoomWallLabel", "墙面材质  WALL", 13, 16, 300, 140, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            var wallBtn = UiKit.Button(root, "WallMatBtn", RoomBuilder.LabelOf(SettingsStore.Current.roomWallMat), 13, 160, 300, 220, 30, delegate { OpenMatPopup(0); });
            wallMatText = wallBtn.transform.Find("Label").GetComponent<Text>();
            UiKit.Label(root, "RoomFloorLabel", "地面材质  FLOOR", 13, 16, 334, 140, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            var floorBtn = UiKit.Button(root, "FloorMatBtn", RoomBuilder.LabelOf(SettingsStore.Current.roomFloorMat), 13, 160, 334, 220, 30, delegate { OpenMatPopup(1); });
            floorMatText = floorBtn.transform.Find("Label").GetComponent<Text>();
            UiKit.Label(root, "RoomCeilLabel", "天花材质  CEILING", 13, 16, 368, 140, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            var ceilBtn = UiKit.Button(root, "CeilMatBtn", RoomBuilder.LabelOf(SettingsStore.Current.roomCeilingMat), 13, 160, 368, 220, 30, delegate { OpenMatPopup(2); });
            ceilingMatText = ceilBtn.transform.Find("Label").GetComponent<Text>();
            roomReflectText = UiKit.Label(root, "RoomReflect", "", 13, 392, 300, 152, 70, UiKit.TextMain, TextAnchor.MiddleLeft);

            // ---- v41.12: lyrics custom source URL
            UiKit.Label(root, "LyricsLabel", "歌词源 URL 模板（留空=仅本地 .lrc / 内嵌标签）", 13, 16, 410, W - 32, 24, UiKit.TextDim, TextAnchor.MiddleLeft);
            var urlGo = UiKit.Place(root, "LyricsUrlBg", 16, 438, W - 32, 32);
            var urlImg = urlGo.gameObject.AddComponent<Image>();
            urlImg.sprite = UiKit.Capsule(10);
            urlImg.type = Image.Type.Sliced;
            urlImg.color = UiKit.TrackBg;
            var utxtGo = new GameObject("Text", typeof(RectTransform));
            utxtGo.transform.SetParent(urlGo, false);
            var urt = (RectTransform)utxtGo.transform;
            urt.anchorMin = Vector2.zero; urt.anchorMax = Vector2.one;
            urt.offsetMin = new Vector2(10f, 3f); urt.offsetMax = new Vector2(-10f, -3f);
            var utxt = utxtGo.AddComponent<Text>();
            utxt.font = UiKit.Font; utxt.fontSize = 13; utxt.color = UiKit.TextMain;
            utxt.alignment = TextAnchor.MiddleLeft; utxt.supportRichText = false;
            var uinp = urlGo.gameObject.AddComponent<InputField>();
            uinp.textComponent = utxt; uinp.targetGraphic = urlImg;
            uinp.lineType = InputField.LineType.SingleLine;
            uinp.text = SettingsStore.Current.lyricsSourceUrl ?? "";
            uinp.onEndEdit.AddListener(OnLyricsUrlChanged);
            lyricsUrlInput = uinp;

            UiKit.Label(root, "ExpInfo2", "可用占位符：{song} 歌名 · {artist} 歌手 · {query} 歌手+歌名。本地同名 .lrc 与内嵌歌词优先；房间材质选择后重建 Steam Audio 声学网格、立即生效。", 11, 16, 478, W - 32, 52, UiKit.TextFaint, TextAnchor.MiddleLeft);
            UiKit.Button(root, "RoomDefaultBtn", "恢复默认材质", 12, 392, 372, 152, 28, OnRoomDefaultClicked);

            // ---- v41.15: experimental binaural head micro-motion
            UiKit.Label(root, "HeadMotionLabel", "头部微动 HEAD MOTION（实验）", 13, 16, 558, 260, 30, UiKit.TextMain, TextAnchor.MiddleLeft);
            headMotionToggle = UiKit.Toggle(root, "HeadMotionToggle", 280, 558, SettingsStore.Current.headMotion, OnHeadMotionToggle);
            UiKit.Button(root, "DiagBtn", "声道诊断", 13, 392, 558, 152, 30, delegate { if (controller != null) { HideGuideOverlay(); controller.StartDiagnostic(); } });
            UiKit.Label(root, "HeadMotionStrengthLabel", "微动强度", 12, 16, 598, 90, 28, UiKit.TextDim, TextAnchor.MiddleLeft);
            headMotionBar = UiKit.Slider(root, "HeadMotionBar", 116, 598, 272, 28, 0f, 1f, OnHeadMotionStrength);
            headMotionVal = UiKit.Label(root, "HeadMotionVal", "0.50", 11, 392, 598, 44, 28, UiKit.TextMain, TextAnchor.MiddleRight);
            var hmlb = UiKit.Button(root, "HeadMotionLevel", "微动 标准", 12, 444, 598, 100, 28, OnHeadMotionLevelCycle);
            headMotionLevelText = hmlb.transform.Find("Label").GetComponent<Text>();
            headMotionBar.SetValue(SettingsStore.Current.headMotionStrength);
            headMotionVal.text = SettingsStore.Current.headMotionStrength.ToString("0.00");
            UiKit.Label(root, "WebLabel", "网页浏览器 BROWSER（实验）", 13, 16, 630, 260, 30, UiKit.TextMain, TextAnchor.MiddleLeft);
            UiKit.Button(root, "WebBtn", "打开浏览器", 12, 300, 630, 244, 30, delegate { if (controller != null) controller.ToggleWebBrowser(); });
            // ---- v41.23: virtual sound card / line input
            UiKit.Label(root, "LineLabel", "虚拟声卡 LINE IN（实验）", 13, 16, 670, 184, 30, UiKit.TextMain, TextAnchor.MiddleLeft);
            var lineBtn = UiKit.Button(root, "LineBtn", "开启", 12, 204, 670, 86, 30, delegate {
                if (controller == null) return;
                if (!LineInput.IsActive && !LineInput.HasDevices) OpenLineGuide();
                else controller.ToggleLineInput();
            });
            lineInputBtnText = lineBtn.transform.Find("Label").GetComponent<Text>();
            UiKit.Button(root, "LineDevBtn", "换设备", 12, 292, 670, 86, 30, delegate { if (controller != null) controller.CycleLineInputDevice(); });
            UiKit.Button(root, "LineGuideBtn", "安装引导", 12, 380, 670, 88, 30, delegate { OpenLineGuide(); });
            UiKit.Button(root, "LineBgBtn", "背景图", 12, 470, 670, 74, 30, delegate { if (controller != null) controller.PickLineBackground(); });
            var lineChBtn = UiKit.Button(root, "LineChBtn", "声道 立体声", 12, 552, 670, 190, 30, delegate {
                LineInput.SetMultiMode(!SettingsStore.Current.lineInputMulti);
                if (lineInputChBtnText != null)
                    lineInputChBtnText.text = SettingsStore.Current.lineInputMulti ? "声道 多声道" : "声道 立体声";
            });
            lineInputChBtnText = lineChBtn.transform.Find("Label").GetComponent<Text>();
            if (lineInputChBtnText != null)
                lineInputChBtnText.text = SettingsStore.Current.lineInputMulti ? "声道 多声道" : "声道 立体声";
            lineInputDevText = UiKit.Label(root, "LineStatus", "", 11, 16, 704, W - 32, 24, UiKit.TextFaint, TextAnchor.MiddleLeft);
            UiKit.Label(root, "LineGainLabel", "采集音量", 12, 16, 738, 80, 28, UiKit.TextDim, TextAnchor.MiddleLeft);
            lineGainBar = UiKit.Slider(root, "LineGainBar", 100, 738, 330, 28, -24f, 12f, OnLineGainChanged);
            lineGainVal = UiKit.Label(root, "LineGainVal", "0.0 dB", 11, 440, 738, 104, 28, UiKit.TextMain, TextAnchor.MiddleRight);
            lineGainBar.SetValue(SettingsStore.Current.lineInputDb);
            lineGainVal.text = SettingsStore.Current.lineInputDb.ToString("0.0") + " dB";
            UiKit.Label(root, "ExpHint", "提示：实验功能为尝试性特性，部分选项在特定音源、声道布局或设备上可能不生效或听感不明显", 11, 16, 770, W - 32, 20, UiKit.TextFaint, TextAnchor.MiddleLeft);

            // ---- v41.12c: material option popup (select instead of cycling)
            var pdImg = UiKit.Rounded(root, "MatPopup", 160, 300, 240, 212, 12, new Color(0.06f, 0.07f, 0.10f, 0.98f));
            matPopup = (RectTransform)pdImg.transform;
            matPopup.gameObject.SetActive(false);
            for (int mi = 0; mi < RoomBuilder.MaterialNames.Length; mi++)
            {
                int idx = mi;
                string nm = RoomBuilder.MaterialNames[mi];
                var ob = UiKit.Button(matPopup, "MatOpt" + mi, RoomBuilder.LabelOf(nm), 12, 8, 6 + mi * 28, 224, 26, delegate { SelectRoomMat(idx); });
                var ot = ob.transform.Find("Label");
                if (ot != null) ot.localPosition = new Vector3(ot.localPosition.x, ot.localPosition.y, 0f);
            }
            // ---- v41.26: virtual sound card installation guide
            var lgImg = UiKit.Rounded(root, "LineGuidePopup", 70, 120, 420, 400, 14, new Color(0.06f, 0.07f, 0.10f, 0.99f));
            lineGuidePopup = (RectTransform)lgImg.transform;
            lineGuidePopup.gameObject.SetActive(false);
            UiKit.Label(lineGuidePopup, "LGTitle", "虚拟声卡安装引导", 15, 18, 12, 300, 26, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
            UiKit.Label(lineGuidePopup, "LGBody",
                "虚拟声卡把音乐播放器的声音送进本程序，再由空间音频管线播放。\n\n" +
                "1) 安装 VB-Audio Virtual Cable（免费开源声卡驱动）\n" +
                "    官网：vb-audio.com/Cable/\n" +
                "2) 安装后系统会出现两个新设备：\n" +
                "    播放设备「CABLE Input」、录音设备「CABLE Output」\n" +
                "    （没出现就重启一次电脑或重新插拔音频设备）\n" +
                "3) 打开音乐播放器（如 QQ 音乐）→ 设置 → 音频设备，\n" +
                "    把输出设备改为「CABLE Input」\n" +
                "4) 回到本页面点「换设备」选到「CABLE Output」，\n" +
                "    再点「开启」即可",
                12, 18, 46, 384, 250, UiKit.TextDim, TextAnchor.UpperLeft);
            UiKit.Label(lineGuidePopup, "LGNote", "注意：本程序只负责接收，不附带虚拟声卡驱动；需要自行下载安装。", 11, 18, 306, 384, 34, UiKit.TextFaint, TextAnchor.UpperLeft);
            UiKit.Button(lineGuidePopup, "LGOpen", "打开下载页", 12, 18, 352, 130, 32, delegate {
                Application.OpenURL("https://vb-audio.com/Cable/");
                Debug.Log("[ST][Line] guide: opened VB-Audio Cable download page");
            });
            UiKit.Button(lineGuidePopup, "LGClose", "关闭", 12, 162, 352, 90, 32, delegate { CloseLineGuide(); });
            RefreshDirUI();
        }

        void OpenLineGuide()
        {
            if (lineGuidePopup != null) lineGuidePopup.gameObject.SetActive(true);
        }

        void CloseLineGuide()
        {
            if (lineGuidePopup != null) lineGuidePopup.gameObject.SetActive(false);
        }

        void OnDirToggle(bool v)
        {
            SettingsStore.Current.sourceDirectivity = v;
            SettingsStore.MarkDirty();
            if (engine != null) engine.ApplySourceDirectivity();
            Debug.Log("[ST][Dir] directivity=" + (v ? "ON" : "OFF"));
        }

        void OnDirWeight(float v)
        {
            SettingsStore.Current.directivityWeight = Mathf.Clamp01(v);
            SettingsStore.MarkDirty();
            if (engine != null) engine.ApplySourceDirectivity();
            RefreshDirUI();
            Debug.Log("[ST][Dir] weight=" + SettingsStore.Current.directivityWeight.ToString("0.00"));
        }

        void OnDirPower(float v)
        {
            SettingsStore.Current.directivityPower = Mathf.Clamp(v, 0f, 4f);
            SettingsStore.MarkDirty();
            if (engine != null) engine.ApplySourceDirectivity();
            RefreshDirUI();
            Debug.Log("[ST][Dir] power=" + SettingsStore.Current.directivityPower.ToString("0.0"));
        }

        void OnAvLead(float v)
        {
            SettingsStore.Current.avVideoLeadMs = Mathf.Round(Mathf.Clamp(v, -300f, 1000f));
            SettingsStore.MarkDirty();
            if (avLeadVal != null) avLeadVal.text = SettingsStore.Current.avVideoLeadMs.ToString("0");
            Debug.Log("[ST][SyncCfg] avVideoLeadMs=" + SettingsStore.Current.avVideoLeadMs.ToString("0"));
        }

        void RefreshDirUI()
        {
            SettingsData d = SettingsStore.Current;
            if (dirToggle != null) dirToggle.SetOn(d.sourceDirectivity, false);
            if (dirWeightBar != null) dirWeightBar.SetValue(d.directivityWeight);
            if (dirPowerBar != null) dirPowerBar.SetValue(d.directivityPower);
            if (dirWeightVal != null) dirWeightVal.text = d.directivityWeight.ToString("0.00");
            if (dirPowerVal != null) dirPowerVal.text = d.directivityPower.ToString("0.0");
            if (avLeadBar != null) avLeadBar.SetValue(d.avVideoLeadMs);
            if (avLeadVal != null) avLeadVal.text = d.avVideoLeadMs.ToString("0");
            if (abToggle != null) abToggle.SetOn(d.abCompare, false);
            if (headMotionToggle != null) headMotionToggle.SetOn(d.headMotion, false);
            if (headMotionBar != null && !headMotionBar.dragging) headMotionBar.SetValue(d.headMotionStrength);
            if (headMotionVal != null) headMotionVal.text = d.headMotionStrength.ToString("0.00");
            RefreshHeadMotionLevel();
            RefreshRoomReflectUI();
            RefreshGodRayUI();
            RefreshGodFieldUI();
        }

        // ---- v42.29: standalone GOD-VIEW RAYS panel (TabExp, right of EXPERIMENTS)
        void BuildGodRayPanel()
        {
            const float W = 560f, H = 172f;
            SettingsData pst = SettingsStore.Current;
            godRayCanvas = UiKit.WorldCanvas("GodRayCanvas", new Vector3(0f, 1.3f, -1.55f),
                Quaternion.Euler(12f, 180f, 0f), 0.0013f, W, H, transform);
            var root = (RectTransform)godRayCanvas.transform;
            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 18, UiKit.PanelBg);
            bg.raycastTarget = true;
            AddDragHandle(root, godRayCanvas, W - 30f, 30f);
            UiKit.Label(root, "Title", "上帝视角声线  GOD-VIEW RAYS", 12, 16, 6, 320, 22, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);

            UiKit.Label(root, "RayOnLabel", "声线追踪", 14, 16, 44, 100, 34, UiKit.TextMain, TextAnchor.MiddleLeft);
            godRayToggle = UiKit.Toggle(root, "GodRayToggle", 118, 46, SettingsStore.Current.godRayTrace, OnGodRayToggle);
            UiKit.Label(root, "GodRayAlwaysLabel", "常显", 13, 196, 44, 60, 34, UiKit.TextDim, TextAnchor.MiddleLeft);
            godRayAlwaysToggle = UiKit.Toggle(root, "GodRayAlwaysToggle", 256, 46, SettingsStore.Current.godRayAlways, OnGodRayAlwaysToggle);
            var grb = UiKit.Button(root, "GodRayModeBtn", "", 12, 356, 46, 188, 32, OnGodRayModeCycle);
            godRayModeText = grb.transform.Find("Label").GetComponent<Text>();

            UiKit.Label(root, "RayInfo1", "几何声学示意（镜像源法）：音箱 → 墙面/地面/天花镜面反射（1–2 阶）→ 听者（地面相机）", 11, 16, 96, W - 32, 22, UiKit.TextFaint, TextAnchor.MiddleLeft);
            UiKit.Label(root, "RayInfo2", "橙色 = 选中/悬停声道（1–2 阶）· 青色 = 当前实际发声的其他声道（1 阶）· 常显 = 忽略播放状态显示全部音箱", 11, 16, 120, W - 32, 34, UiKit.TextFaint, TextAnchor.MiddleLeft);
            RefreshGodRayUI();
        }

        // ---- v42.31: standalone SOUND FIELD MAP panel (TabExp, below GOD-VIEW RAYS)
        void BuildFieldPanel()
        {
            const float W = 560f, H = 238f;
            fieldCanvas = UiKit.WorldCanvas("FieldCanvas", new Vector3(0f, 1.3f, -1.55f),
                Quaternion.Euler(12f, 180f, 0f), 0.0013f, W, H, transform);
            var root = (RectTransform)fieldCanvas.transform;
            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 18, UiKit.PanelBg);
            bg.raycastTarget = true;
            AddDragHandle(root, fieldCanvas, W - 30f, 30f);
            UiKit.Label(root, "Title", "声场图  SOUND FIELD MAP", 12, 16, 6, 320, 22, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);

            UiKit.Label(root, "FieldOnLabel", "声场图", 14, 16, 44, 96, 34, UiKit.TextMain, TextAnchor.MiddleLeft);
            fieldToggle = UiKit.Toggle(root, "FieldToggle", 112, 46, SettingsStore.Current.godField, OnFieldToggle);
            UiKit.Label(root, "FieldModeLabel", "模式", 13, 196, 44, 50, 34, UiKit.TextDim, TextAnchor.MiddleLeft);
            var mb = UiKit.Button(root, "FieldModeBtn", "", 12, 250, 46, 224, 32, OnFieldModeCycle);
            fieldModeText = mb.transform.Find("Label").GetComponent<Text>();

            UiKit.Label(root, "FieldHLabel", "切面高度", 13, 16, 86, 84, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            fieldHeightBar = UiKit.Slider(root, "FieldHBar", 104, 86, 356, 30, 0f, 3.4f, OnFieldHeight);
            fieldHeightVal = UiKit.Label(root, "FieldHVal", "1.20 m", 13, 468, 86, 76, 30, UiKit.TextMain, TextAnchor.MiddleRight);

            UiKit.Label(root, "FieldScrLabel", "大屏遮挡", 13, 16, 126, 88, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            fieldScreenToggle = UiKit.Toggle(root, "FieldScrToggle", 108, 126, SettingsStore.Current.godFieldScreen, OnFieldScreenToggle);
            UiKit.Label(root, "FieldBlkLabel", "虚拟挡板", 13, 192, 126, 86, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            fieldBlockerToggle = UiKit.Toggle(root, "FieldBlkToggle", 282, 126, SettingsStore.Current.godFieldBlocker, OnFieldBlockerToggle);
            UiKit.Label(root, "FieldBlkHint", "挡板可在上帝视角下左键拖动", 11, 352, 128, 192, 26, UiKit.TextFaint, TextAnchor.MiddleRight);

            UiKit.Label(root, "FieldResLabel", "分辨率", 13, 16, 166, 72, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            var rb = UiKit.Button(root, "FieldResBtn", "", 12, 96, 166, 96, 30, OnFieldResCycle);
            fieldResText = rb.transform.Find("Label").GetComponent<Text>();
            UiKit.Label(root, "FieldRangeLabel", "强度范围", 13, 204, 166, 76, 30, UiKit.TextDim, TextAnchor.MiddleLeft);
            fieldRangeBar = UiKit.Slider(root, "FieldRangeBar", 282, 166, 154, 30, 6f, 90f, OnFieldRange);
            fieldRangeVal = UiKit.Label(root, "FieldRangeVal", "", 10, 440, 166, 104, 30, UiKit.TextMain, TextAnchor.MiddleRight);

            fieldStatsText = UiKit.Label(root, "FieldStats", "", 11, 16, 204, W - 32, 24, UiKit.TextFaint, TextAnchor.MiddleLeft);
            fieldHeightBar.SetValue(SettingsStore.Current.godFieldHeight);
            fieldRangeBar.SetValue(SettingsStore.Current.godFieldRange);
            fieldRangeVal.text = SettingsStore.Current.godFieldRange.ToString("0") + " dB";
            fieldHeightVal.text = SettingsStore.Current.godFieldHeight.ToString("0.00") + " m";
            RefreshGodFieldUI();
        }

        static readonly string[] FieldModeNames = { "总能量", "直达", "反射", "反射占比" };

        void OnFieldToggle(bool v)
        {
            SettingsStore.Current.godField = v;
            SettingsStore.MarkDirty();
            RefreshGodFieldUI();
            Debug.Log("[ST][Field] field map=" + (v ? "ON" : "OFF"));
        }

        void OnFieldModeCycle()
        {
            SettingsStore.Current.godFieldMode = (SettingsStore.Current.godFieldMode + 1) % 4;
            SettingsStore.MarkDirty();
            RefreshGodFieldUI();
            Debug.Log("[ST][Field] mode=" + SettingsStore.Current.godFieldMode + " (" + FieldModeNames[SettingsStore.Current.godFieldMode] + ")");
        }

        void OnFieldHeight(float v)
        {
            SettingsStore.Current.godFieldHeight = Mathf.Clamp(v, 0f, 3.4f);
            SettingsStore.MarkDirty();
            if (fieldHeightVal != null) fieldHeightVal.text = SettingsStore.Current.godFieldHeight.ToString("0.00") + " m";
        }

        void OnFieldRange(float v)
        {
            SettingsStore.Current.godFieldRange = Mathf.Clamp(v, 6f, 90f);
            SettingsStore.MarkDirty();
            if (fieldRangeVal != null) fieldRangeVal.text = SettingsStore.Current.godFieldRange.ToString("0") + " dB";
        }

        void OnFieldScreenToggle(bool v)
        {
            SettingsStore.Current.godFieldScreen = v;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][Field] screen occlusion=" + (v ? "ON" : "OFF"));
        }

        void OnFieldBlockerToggle(bool v)
        {
            SettingsStore.Current.godFieldBlocker = v;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][Field] virtual blocker=" + (v ? "ON" : "OFF"));
        }

        void OnFieldResCycle()
        {
            int r = SettingsStore.Current.godFieldRes;
            r = r == 32 ? 48 : (r == 48 ? 64 : 32);
            SettingsStore.Current.godFieldRes = r;
            SettingsStore.MarkDirty();
            RefreshGodFieldUI();
            Debug.Log("[ST][Field] res=" + r);
        }

        void RefreshGodFieldUI()
        {
            SettingsData d = SettingsStore.Current;
            if (fieldToggle != null) fieldToggle.SetOn(d.godField, false);
            if (fieldScreenToggle != null) fieldScreenToggle.SetOn(d.godFieldScreen, false);
            if (fieldBlockerToggle != null) fieldBlockerToggle.SetOn(d.godFieldBlocker, false);
            if (fieldModeText != null) fieldModeText.text = FieldModeNames[Mathf.Clamp(d.godFieldMode, 0, 3)];
            if (fieldResText != null) fieldResText.text = d.godFieldRes + "×" + d.godFieldRes;
            if (fieldHeightBar != null && !fieldHeightBar.dragging) fieldHeightBar.SetValue(d.godFieldHeight);
            if (fieldHeightVal != null) fieldHeightVal.text = d.godFieldHeight.ToString("0.00") + " m";
        }

        void OnGodRayToggle(bool v)
        {
            SettingsStore.Current.godRayTrace = v;
            SettingsStore.MarkDirty();
            RefreshGodRayUI();
            Debug.Log("[ST][Ray] god ray trace=" + (v ? "ON" : "OFF") + " mode=" + (SettingsStore.Current.godRayMode == 0 ? "ripple" : "arrow"));
        }

        void OnGodRayModeCycle()
        {
            SettingsStore.Current.godRayMode = (SettingsStore.Current.godRayMode + 1) % 2;
            SettingsStore.MarkDirty();
            RefreshGodRayUI();
            Debug.Log("[ST][Ray] god ray mode=" + (SettingsStore.Current.godRayMode == 0 ? "ripple" : "arrow"));
        }

        void OnGodRayAlwaysToggle(bool v)
        {
            SettingsStore.Current.godRayAlways = v;
            SettingsStore.MarkDirty();
            RefreshGodRayUI();
            Debug.Log("[ST][Ray] god ray always-show=" + (v ? "ON" : "OFF"));
        }

        void RefreshGodRayUI()
        {
            if (godRayToggle != null) godRayToggle.SetOn(SettingsStore.Current.godRayTrace, false);
            if (godRayAlwaysToggle != null) godRayAlwaysToggle.SetOn(SettingsStore.Current.godRayAlways, false);
            if (godRayModeText != null) godRayModeText.text = SettingsStore.Current.godRayMode == 0 ? "波纹扩散" : "箭头线性";
        }

        void OnAdmOffsetToggle(bool v)
        {
            SettingsStore.Current.admObjectOffsetDrag = v;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][Place] ADM object drag offsets=" + (v ? "ON" : "OFF"));
        }

        void OnHeadMotionToggle(bool v)
        {
            SettingsStore.Current.headMotion = v;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][HeadMotion] enabled=" + (v ? "ON" : "OFF"));
        }

        void OnHeadMotionStrength(float v)
        {
            SettingsStore.Current.headMotionStrength = Mathf.Clamp01(v);
            SettingsStore.MarkDirty();
            if (headMotionVal != null) headMotionVal.text = SettingsStore.Current.headMotionStrength.ToString("0.00");
            RefreshHeadMotionLevel();
            Debug.Log("[ST][HeadMotion] strength=" + SettingsStore.Current.headMotionStrength.ToString("0.00"));
        }

        static readonly float[] HeadMotionLevelMults = { 0.5f, 1f, 2f };
        static readonly string[] HeadMotionLevelNames = { "轻", "标准", "明显" };
        void RefreshHeadMotionLevel()
        {
            if (headMotionLevelText != null)
            {
                int li = Mathf.Clamp(SettingsStore.Current.headMotionLevel, 0, 2);
                headMotionLevelText.text = "微动 " + HeadMotionLevelNames[li] + " ×" + HeadMotionLevelMults[li].ToString("0.#");
            }
        }
        void OnHeadMotionLevelCycle()
        {
            int idx = (Mathf.Clamp(SettingsStore.Current.headMotionLevel, 0, 2) + 1) % HeadMotionLevelNames.Length;
            SettingsStore.Current.headMotionLevel = idx;
            SettingsStore.MarkDirty();
            RefreshHeadMotionLevel();
            Debug.Log("[ST][HeadMotion] level=" + HeadMotionLevelNames[idx] + " x" + HeadMotionLevelMults[idx].ToString("0.#"));
        }
        void OnAbToggle(bool v)
        {
            if (engine != null) engine.SetAbBypass(v);
            if (abToggle != null) abToggle.SetOn(v, false);
        }

        void OpenMatPopup(int which)
        {
            if (matPopup == null) return;
            if (matPopup.gameObject.activeSelf && matPopupWhich == which)
            {
                matPopup.gameObject.SetActive(false);
                matPopupWhich = -1;
                return;
            }
            matPopupWhich = which;
            float y = which == 0 ? 300f : (which == 1 ? 334f : 368f);
            matPopup.anchoredPosition = new Vector2(160f, -y);
            matPopup.gameObject.SetActive(true);
        }

        void SelectRoomMat(int optionIndex)
        {
            string name = RoomBuilder.MaterialNames[Mathf.Clamp(optionIndex, 0, RoomBuilder.MaterialNames.Length - 1)];
            SettingsData d = SettingsStore.Current;
            if (matPopupWhich == 0) d.roomWallMat = name;
            else if (matPopupWhich == 1) d.roomFloorMat = name;
            else if (matPopupWhich == 2) d.roomCeilingMat = name;
            if (matPopup != null) matPopup.gameObject.SetActive(false);
            matPopupWhich = -1;
            RefreshRoomMatLabels();
            SettingsStore.MarkDirty();
            RoomBuilder.ApplyRuntimeMaterials();
            RefreshRoomReflectUI();
        }

        void OnRoomDefaultClicked()
        {
            SettingsData d = SettingsStore.Current;
            d.roomWallMat = "Plaster";
            d.roomFloorMat = "Carpet";
            d.roomCeilingMat = "Plaster";
            if (matPopup != null) matPopup.gameObject.SetActive(false);
            matPopupWhich = -1;
            RefreshRoomMatLabels();
            SettingsStore.MarkDirty();
            RoomBuilder.ApplyRuntimeMaterials();
            RefreshRoomReflectUI();
        }

        void RefreshRoomMatLabels()
        {
            SettingsData d = SettingsStore.Current;
            if (wallMatText != null) wallMatText.text = RoomBuilder.LabelOf(d.roomWallMat);
            if (floorMatText != null) floorMatText.text = RoomBuilder.LabelOf(d.roomFloorMat);
            if (ceilingMatText != null) ceilingMatText.text = RoomBuilder.LabelOf(d.roomCeilingMat);
        }

        void RefreshRoomReflectUI()
        {
            if (roomReflectText == null) return;
            SettingsData d = SettingsStore.Current;
            roomReflectText.text = "整体反射 " + Mathf.RoundToInt(RoomBuilder.OverallReflectivity() * 100f) + "%\n混响滑块 " + Mathf.RoundToInt(d.reverbMix * 100f) + "%";
        }

        void OnLyricsUrlChanged(string s)
        {
            string v = (s ?? "").Trim();
            SettingsStore.Current.lyricsSourceUrl = v;
            SettingsStore.Save(true);
            if (lyricsUrlInput != null && lyricsUrlInput.text != v) lyricsUrlInput.text = v;
            Debug.Log("[ST][Lyrics] sourceUrl=" + (string.IsNullOrEmpty(v) ? "(local only)" : v));
        }

        void OnPresetClicked() { ShowTab(TabPreset); }
        void OnPresetCloseClicked() { ShowTab(TabMix); }

        // ---- v37b: queue editor panel
        void BuildQueuePanel()
        {
            const float W = 560f, H = 430f;
            SettingsData pst = SettingsStore.Current;
            queueCanvas = UiKit.WorldCanvas("QueueCanvas", new Vector3(pst.queuePosX, pst.queuePosY, pst.queuePosZ),
                Quaternion.Euler(18f, 0f, 0f), 0.0013f, W, H, transform);
            var root = (RectTransform)queueCanvas.transform;
            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 18, UiKit.PanelBg);
            bg.raycastTarget = true;
            AddDragHandle(root, queueCanvas, W - 90f, 30f);
            UiKit.Label(root, "Title", "播放队列  QUEUE", 12, 16, 6, 220, 22, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);
            UiKit.Button(root, "QClose", "返回", 12, W - 84, 2, 68, 28, OnQueueCloseClicked);

            const float rowH = 34f, top = 36f;
            for (int i = 0; i < 10; i++)
            {
                int idx = i;
                float y = top + i * (rowH + 3f);
                var rowImg = UiKit.Rounded(root, "QRow" + i, 12, y, W - 24, rowH, 8, new Color(1f, 1f, 1f, 0.05f));
                queueRowBgs[i] = rowImg.GetComponent<Image>();
                var rb = rowImg.gameObject.AddComponent<Button>();
                rb.transition = Selectable.Transition.None;
                rb.onClick.AddListener(delegate { OnQueueRowClicked(idx); });
                queueTexts[i] = UiKit.Label(rowImg.transform, "T", "", 13, 10, 0, 360, rowH, UiKit.TextMain, TextAnchor.MiddleLeft);
                UiKit.Button(rowImg.transform, "Up", "▲", 11, 392, 3, 36, rowH - 6, delegate { MoveQueue(idx, -1); });
                UiKit.Button(rowImg.transform, "Dn", "▼", 11, 432, 3, 36, rowH - 6, delegate { MoveQueue(idx, 1); });
                UiKit.Button(rowImg.transform, "Rm", "✕", 11, 472, 3, 36, rowH - 6, delegate { RemoveQueue(idx); });
            }
            queuePageText = UiKit.Label(root, "QPage", "1 / 1", 12, 16, H - 42, 200, 26, UiKit.TextDim);
            UiKit.Button(root, "QPrev", "上一页", 12, 360, H - 46, 84, 30, delegate { if (queuePage > 0) { queuePage--; queueDirty = true; } });
            UiKit.Button(root, "QNext", "下一页", 12, 454, H - 46, 84, 30, delegate { queuePage++; queueDirty = true; });
        }

        void OnQueueRowClicked(int i)
        {
            if (controller == null) { return; }
            int idx = queuePage * 10 + i;
            if (idx < controller.playlist.Count) controller.PlayAt(idx);
        }
        void MoveQueue(int i, int d)
        {
            if (controller == null) return;
            int idx = queuePage * 10 + i;
            if (idx < controller.playlist.Count) { controller.MoveQueueItem(idx, d); queueDirty = true; }
        }
        void RemoveQueue(int i)
        {
            if (controller == null) return;
            int idx = queuePage * 10 + i;
            if (idx < controller.playlist.Count) { controller.RemoveQueueAt(idx); queueDirty = true; }
        }
        void OnQueueClicked() { ShowTab(TabTransQueue); }
        void OnQueueCloseClicked() { ShowTab(TabMix); }
        void RefreshQueue()
        {
            if (controller == null || queueCanvas == null) return;
            int total = controller.playlist != null ? controller.playlist.Count : 0;
            int pages = Mathf.Max(1, Mathf.CeilToInt(total / 10f));
            queuePage = Mathf.Clamp(queuePage, 0, pages - 1);
            queuePageText.text = (queuePage + 1) + " / " + pages + "  (" + total + ")";
            for (int i = 0; i < 10; i++)
            {
                int idx = queuePage * 10 + i;
                bool on = idx < total;
                queueRowBgs[i].gameObject.SetActive(on);
                if (!on) continue;
                string name = Path.GetFileName(controller.playlist[idx]);
                queueTexts[i].text = (idx == controller.playlistIndex ? "▶ " : "") + (idx + 1) + ". " + name;
                queueTexts[i].color = idx == controller.playlistIndex ? Color.white : UiKit.TextMain;
            }
            queueDirty = false;
        }

        void OnQueueRowClick(int idx)
        {
            if (controller != null) controller.PlayAt(idx);
        }

        static string FmtTime(float sec)
        {
            if (sec < 0f) sec = 0f;
            int t = Mathf.FloorToInt(sec);
            return (t / 60) + ":" + (t % 60).ToString("00");
        }

        void RefreshTransport()
        {
            if (engine == null || trTrackText == null) return;
            string name = string.IsNullOrEmpty(engine.fileName) ? "未播放" : engine.fileName;
            if (!string.IsNullOrEmpty(engine.trackMeta)) name += "   · " + engine.trackMeta;
            if (controller != null && controller.playlist != null && controller.playlist.Count > 0)
                name = (controller.playlistIndex + 1) + "/" + controller.playlist.Count + "  " + name;
            trTrackText.text = name;
            trTimeText.text = FmtTime(engine.CurrentTime) + " / " + FmtTime(engine.duration);
            playBtnText.text = engine.state == AudioEngine.State.Playing ? "暂停" : "播放";
            if (controller != null)
            {
                loopBtnText.text = TheaterBootstrap.PlayModeName(controller.playMode);
                abBtnText.text = controller.abState == 0 ? "A-B" : (controller.abState == 1 ? "设B点" : "A-B✓");
                sleepBtnText.text = controller.SleepLabel;
                if (trackBtnText != null)
                {
                    MediaInfo ti = controller.currentInfo;
                    int tn = (ti != null && ti.audioStreams != null) ? ti.audioStreams.Count : 0;
                    if (tn > 0)
                    {
                        int tidx = Mathf.Clamp(controller.audioTrack, 0, tn - 1);
                        trackBtnText.text = "音轨 " + (tidx + 1) + "/" + tn + " " + ti.audioStreams[tidx].ShortTag;
                    }
                    else trackBtnText.text = "音轨 -";
                }
            }
        }

        void BuildKeyOverlay()
        {
            keyOverlay = UiKit.Rounded(mixRoot, "KeyOverlay", 0, 0, CanvasW, 660, 18, new Color(0.07f, 0.08f, 0.10f, 0.97f)).rectTransform;
            keyOverlay.GetComponent<Image>().raycastTarget = true;
            UiKit.Label(keyOverlay, "KTitle", "按键设置  KEY BINDINGS", 14, 18, 8, 360, 26, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
            UiKit.Button(keyOverlay, "KClose", "返回", 12, CanvasW - 96, 6, 78, 28, OnKeysCloseClicked);
            UiKit.Button(keyOverlay, "KReset", "恢复默认", 12, CanvasW - 190, 6, 88, 28, OnKeysResetClicked);

            keyBtnTexts.Clear(); keyBtnIds.Clear();
            const int rowsPerCol = 17;
            for (int i = 0; i < KeyBindings.Actions.Length; i++)
            {
                KeyBindings.ActionDef a = KeyBindings.Actions[i];
                int col = i / rowsPerCol;
                int row = i % rowsPerCol;
                float x = 18f + col * 486f;
                float y = 46f + row * 30f;
                UiKit.Label(keyOverlay, "KL" + i, a.label, 12, x, y, 196, 26, UiKit.TextDim, TextAnchor.MiddleLeft);
                int idx = i;
                var b = UiKit.Button(keyOverlay, "KB" + i, KeyBindings.NameOf(a.id), 12, x + 198f, y, 260, 26, delegate { BeginCapture(idx); });
                keyBtnTexts.Add(b.transform.Find("Label").GetComponent<Text>());
                keyBtnIds.Add(a.id);
            }
            UiKit.Label(keyOverlay, "KSensLabel", "上帝视角灵敏度  GOD-VIEW SENS", 12, 18, 562, 212, 28, UiKit.TextMain, TextAnchor.MiddleLeft);
            keySensBar = UiKit.Slider(keyOverlay, "KSensBar", 234, 562, 296, 30, 0.03f, 1.2f, OnGodViewSensChanged);
            keySensVal = UiKit.Label(keyOverlay, "KSensVal", "0.16", 12, 536, 562, 76, 28, UiKit.TextMain, TextAnchor.MiddleRight);
            float gs = SettingsStore.Current.godViewSens;
            keySensBar.SetValue(gs);
            keySensVal.text = gs.ToString("0.00");
            UiKit.Label(keyOverlay, "KGodKeysLabel", "上帝视角下快捷按键生效", 12, 632, 562, 222, 28, UiKit.TextMain, TextAnchor.MiddleLeft);
            keyGodHotkeysToggle = UiKit.Toggle(keyOverlay, "KGodKeysToggle", 862, 560, SettingsStore.Current.hotkeysInGodView, OnGodViewHotkeysToggle);
            keyStatusText = UiKit.Label(keyOverlay, "KStatus", "点击动作旁边的按键按钮，然后按下新按键；ESC 取消。", 12, 18, 600, 940, 26, UiKit.TextFaint, TextAnchor.MiddleLeft);
            keyOverlay.gameObject.SetActive(false);
        }

        void OnGodViewSensChanged(float val)
        {
            SettingsStore.Current.godViewSens = Mathf.Clamp(val, 0.03f, 1.2f);
            SettingsStore.MarkDirty();
            if (keySensVal != null) keySensVal.text = val.ToString("0.00");
            Debug.Log(string.Format("[ST][UI] god-view sens -> {0:0.00}", val));
        }

        void OnGodViewHotkeysToggle(bool v)
        {
            SettingsStore.Current.hotkeysInGodView = v;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][UI] hotkeys in god view -> " + v);
        }

        void OnKeysClicked() { ShowTab(TabKeys); }
        void OnKeysCloseClicked() { captureAction = null; ShowTab(TabMix); }

        void OnKeysResetClicked()
        {
            KeyBindings.ResetDefaults();
            captureAction = null;
            RefreshKeybindUI();
            if (keyStatusText != null) keyStatusText.text = "已恢复默认按键。";
        }

        void BeginCapture(int i)
        {
            if (i < 0 || i >= keyBtnIds.Count) return;
            captureAction = keyBtnIds[i];
            RefreshKeybindUI();
            string label = "";
            for (int k = 0; k < KeyBindings.Actions.Length; k++)
                if (KeyBindings.Actions[k].id == captureAction) { label = KeyBindings.Actions[k].label; break; }
            if (keyStatusText != null) keyStatusText.text = "等待按键：" + label + " （ESC 取消）";
        }

        void CancelCapture()
        {
            captureAction = null;
            RefreshKeybindUI();
            if (keyStatusText != null) keyStatusText.text = "已取消。";
        }

        static bool capturePressed(out KeyCode kc)
        {
            foreach (KeyCode v in Enum.GetValues(typeof(KeyCode)))
            {
                if (v >= KeyCode.Mouse0 && v <= KeyCode.Mouse6) continue;
                if (v == KeyCode.Escape) continue;
                if (Input.GetKeyDown(v)) { kc = v; return true; }
            }
            kc = KeyCode.None;
            return false;
        }

        void RefreshHintTexts()
        {
            if (hintText != null)
                hintText.text = string.Format("{0} 播放/暂停 · {1} 重播 · {2}/{3} ±5s · {4}{5} 选通道 · {6}/{7} ±1dB · {8} 主静音",
                    KeyBindings.NameOf("play"), KeyBindings.NameOf("restart"),
                    KeyBindings.NameOf("seekBack"), KeyBindings.NameOf("seekFwd"),
                    KeyBindings.NameOf("prevCh"), KeyBindings.NameOf("nextCh"),
                    KeyBindings.NameOf("chDown"), KeyBindings.NameOf("chUp"), KeyBindings.NameOf("masterMute"));
            if (hintText2 != null)
                hintText2.text = string.Format("{0} 隐藏面板 · {1} 摆位({2}=三轴) · {3}/{4} 距离感 · {5}/{6} EQ ±1dB · 1-8 静音 · {7} 打开文件 · {8} 桌面/VR · 顶部标签页切换混音/实验/均衡/分频/播放/队列/预设/时间/按键",
                    KeyBindings.NameOf("hide"), KeyBindings.NameOf("place"), KeyBindings.NameOf("gizmo"),
                    KeyBindings.NameOf("rangeDown"), KeyBindings.NameOf("rangeUp"),
                    KeyBindings.NameOf("eqDown"), KeyBindings.NameOf("eqUp"),
                    KeyBindings.NameOf("browser"), KeyBindings.NameOf("vrMode"));
        }

        public void RefreshKeybindUI()
        {
            RefreshHintTexts();
            if (keySensBar != null)
            {
                float gs = Mathf.Clamp(SettingsStore.Current.godViewSens, 0.03f, 1.2f);
                if (!keySensBar.dragging) keySensBar.SetValue(gs);
                if (keySensVal != null) keySensVal.text = gs.ToString("0.00");
                if (keyGodHotkeysToggle != null) keyGodHotkeysToggle.SetOn(SettingsStore.Current.hotkeysInGodView, false);
            }
            for (int i = 0; i < keyBtnTexts.Count && i < keyBtnIds.Count; i++)
            {
                if (keyBtnTexts[i] == null) continue;
                if (captureAction == keyBtnIds[i]) keyBtnTexts[i].text = "按新键…";
                else keyBtnTexts[i].text = KeyBindings.NameOf(keyBtnIds[i]);
            }
        }

        void TogglePanels()
        {
            panelsHidden = !panelsHidden;
            if (panelsHidden)
            {
                SetCanvasActive(mixerCanvas, false);
                SetCanvasActive(expCanvas, false);
                SetCanvasActive(godRayCanvas, false);
                SetCanvasActive(fieldCanvas, false);
                SetCanvasActive(eqCanvas, false);
                SetCanvasActive(crossCanvas, false);
                SetCanvasActive(transportCanvas, false);
                SetCanvasActive(queueCanvas, false);
                SetCanvasActive(presetCanvas, false);
                SetCanvasActive(todCanvas, false);
                if (keyOverlay != null) keyOverlay.gameObject.SetActive(false);
                if (navCanvas != null) navCanvas.gameObject.SetActive(false);
                captureAction = null;
            }
            else
            {
                ShowTab(activeTab);
            }
            Debug.Log("[ST][UI] panels hidden=" + panelsHidden);
        }

        void PollMediaKeys()
        {
            bool pp = GetAsyncKeyState(0xB3) < 0;
            bool nx = GetAsyncKeyState(0xB0) < 0;
            bool pv = GetAsyncKeyState(0xB1) < 0;
            bool st = GetAsyncKeyState(0xB2) < 0;
            if (pp && !mkPlay && engine != null) engine.TogglePlay();
            if (nx && !mkNext && controller != null) controller.NextTrack(false);
            if (pv && !mkPrev && controller != null) controller.PrevTrack();
            if (st && !mkStop && controller != null) controller.StopPlayback();
            mkPlay = pp; mkNext = nx; mkPrev = pv; mkStop = st;
        }

        void RefreshSpectrum()
        {
            if (specBars[0] == null) return;
            AudioListener.GetSpectrumData(specBuf, 0, FFTWindow.Blackman);
            for (int i = 0; i < 16; i++)
            {
                float sum = 0f;
                int a = Mathf.Min(127, 1 + i * 6), b = Mathf.Min(128, a + 6);
                for (int k = a; k < b; k++) sum += specBuf[k];
                float amp = sum / Mathf.Max(1, b - a);
                float h = Mathf.Clamp(2f + Mathf.Sqrt(amp) * 140f, 2f, 30f);
                Vector2 sz = specBars[i].sizeDelta;
                sz.y = h;
                specBars[i].sizeDelta = sz;
            }
        }

        void OnTestClicked()
        {
            if (controller == null) return;
            controller.PlayTestChannel(controller.testChannel);
            controller.testChannel = controller.testChannel % 8 + 1;
        }

        void OnPrevClicked() { if (controller != null) controller.PrevTrack(); }
        void OnNextClicked() { if (controller != null) controller.NextTrack(false); }
        void OnStopClicked() { if (controller != null) controller.StopPlayback(); }
        void OnPlayClicked() { if (engine != null) engine.TogglePlay(); }
        void OnLoopClicked() { if (controller != null) controller.CyclePlayMode(); }
        void OnABClicked() { if (controller != null) controller.ToggleAB(); }
        void OnSleepClicked() { if (controller != null) controller.CycleSleep(); }
        void OnAudioTrackClicked() { if (controller != null) controller.CycleAudioTrack(); }

        void BuildEqPanel()
        {
            const int NB = AudioEngine.EqBandCount;
            const float W = 470f, H = 306f;
            SettingsData st = SettingsStore.Current;
            eqCanvas = UiKit.WorldCanvas("EqCanvas", new Vector3(st.eqPosX, st.eqPosY, st.eqPosZ),
                Quaternion.Euler(18f, 0f, 0f), 0.0013f, W, H, transform);
            var root = (RectTransform)eqCanvas.transform;

            var bg = UiKit.Rounded(root, "Bg", 0, 0, W, H, 18, UiKit.PanelBg);
            bg.raycastTarget = true;

            var handleGo = new GameObject("DragHandle", typeof(RectTransform));
            var hrt = (RectTransform)handleGo.transform;
            hrt.SetParent(root, false);
            hrt.anchorMin = hrt.anchorMax = new Vector2(0f, 1f);
            hrt.pivot = new Vector2(0f, 1f);
            hrt.anchoredPosition = Vector2.zero;
            hrt.sizeDelta = new Vector2(W, 36f);
            var himg = handleGo.AddComponent<Image>();
            himg.color = new Color(0f, 0f, 0f, 0f);
            himg.raycastTarget = true;
            var pd = handleGo.AddComponent<PanelDrag>();
            pd.ui = this;
            pd.target = eqCanvas;
            var grip = UiKit.Pill(root, "Grip", 210, 4, 50, 5, new Color(1f, 1f, 1f, 0.30f));
            grip.raycastTarget = false;

            UiKit.Label(root, "Title", "均衡器  EQUALIZER  12 段", 13, 18, 8, 300, 24, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);
            UiKit.Button(root, "Reset", "重置", 11, 378, 5, 74, 26, delegate { ResetEq(); });

            eqSel = Mathf.Clamp(st.eqBand, 0, NB - 1);
            for (int i = 0; i < NB; i++)
            {
                int bi = i;
                int col = i / 6;
                int rowIdx = i % 6;
                float x = 12f + col * 228f;
                float y = 38f + rowIdx * 40f;
                var row = UiKit.Rounded(root, "Row" + i, x, y, 218f, 36f, 9, UiKit.CardBg);
                eqRowBg[i] = row;
                row.raycastTarget = true;
                var bc = row.gameObject.AddComponent<BandClick>();
                bc.index = i;
                bc.onClick = SelectEqBand;

                UiKit.Label(row.transform, "Freq", EqFreqLabel(i), 11, 6f, 0f, 52f, 36f, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
                eqBars[i] = UiKit.Slider(row.transform, "Bar", 60f, 0f, 106f, 36f, -12f, 12f,
                    delegate (float v) { OnEqSlider(bi, v); });
                eqVals[i] = UiKit.Label(row.transform, "Val", "+0.0", 11, 168f, 0f, 46f, 36f, UiKit.TextMain, TextAnchor.MiddleRight);
            }

            UiKit.Label(root, "Hint", "Q / E 调选中频段 ±1 dB · 点击频段切换", 11, 16f, 278f, W - 32f, 22f, UiKit.TextFaint, TextAnchor.MiddleCenter);
            RefreshEqUI();
        }

        static string EqFreqLabel(int i)
        {
            float f = AudioEngine.EqBands[i];
            if (f >= 1000f) return (f / 1000f).ToString("0.#") + "K";
            return Mathf.RoundToInt(f) + "";
        }

        void SelectEqBand(int i)
        {
            eqSel = Mathf.Clamp(i, 0, AudioEngine.EqBandCount - 1);
            SettingsStore.Current.eqBand = eqSel;
            SettingsStore.MarkDirty();
            RefreshEqUI();
            Debug.Log("[ST][EQ] selected band " + (eqSel + 1) + "/" + AudioEngine.EqBandCount + " (" + AudioEngine.EqBands[eqSel] + "Hz)");
        }

        void OnEqSlider(int band, float v)
        {
            if (engine == null) return;
            float db = Mathf.Round(v * 2f) / 2f;
            eqSel = band;
            SettingsStore.Current.eqBand = eqSel;
            engine.SetEqGain(band, db);
            RefreshEqUI();
        }

        public void AdjustEq(float deltaDb)
        {
            if (engine == null) return;
            eqSel = Mathf.Clamp(SettingsStore.Current.eqBand, 0, AudioEngine.EqBandCount - 1);
            float nv = Mathf.Clamp(engine.EqGain(eqSel) + deltaDb, -12f, 12f);
            engine.SetEqGain(eqSel, nv);
            RefreshEqUI();
        }

        void ResetEq()
        {
            if (engine == null) return;
            for (int i = 0; i < AudioEngine.EqBandCount; i++) engine.SetEqGain(i, 0f);
            RefreshEqUI();
        }

        void RefreshEqUI()
        {
            if (engine == null) return;
            for (int i = 0; i < AudioEngine.EqBandCount; i++)
            {
                float g = engine.EqGain(i);
                if (eqVals[i] != null)
                    eqVals[i].text = (g >= 0f ? "+" : "") + g.ToString("0.0");
                if (eqBars[i] != null && !eqBars[i].dragging) eqBars[i].SetValue(g);
                if (eqRowBg[i] != null) eqRowBg[i].color = i == eqSel ? UiKit.CardBgSelected : UiKit.CardBg;
            }
        }

        void BuildBrowser()
        {
            browserCanvas = UiKit.WorldCanvas("BrowserCanvas", new Vector3(1.46f, 1.00f, 1.85f),
                Quaternion.Euler(16f, 0f, 0f), 0.0016f, CanvasW, 760f, transform);
            var root = (RectTransform)browserCanvas.transform;
            var bg = UiKit.Rounded(root, "Bg", 0, 0, CanvasW, 760f, 18, UiKit.PanelBg);
            bg.raycastTarget = true;

            UiKit.Label(root, "Title", "打开音频 / 视频文件", 22, Pad, 12, 560, 34, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);
            UiKit.Button(root, "Close", "关闭  O", 14, 860, 14, 120, 32, OnCloseBrowserClicked);

            browserPathText = UiKit.Label(root, "Path", "", 13, Pad, 52, 960, 24, UiKit.TextDim);

            string appDir = Path.GetDirectoryName(Application.dataPath);
            UiKit.Button(root, "RootExe", "程序 Audio", 13, 20, 84, 128, 32, delegate { SetDir(Path.Combine(appDir, "Audio")); });
            UiKit.Button(root, "RootStream", "内置 Audio", 13, 156, 84, 128, 32, delegate { SetDir(Path.Combine(Application.streamingAssetsPath, "Audio")); });
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            UiKit.Button(root, "RootMusic", "音乐", 13, 292, 84, 90, 32, delegate { SetDir(Path.Combine(profile, "Music")); });
            UiKit.Button(root, "RootVideos", "视频", 13, 390, 84, 90, 32, delegate { SetDir(Path.Combine(profile, "Videos")); });
            UiKit.Button(root, "Up", "上一级", 13, 488, 84, 100, 32, OnBrowserUp);
            UiKit.Button(root, "Refresh", "刷新", 13, 596, 84, 80, 32, Refresh);
            UiKit.Button(root, "RootUser", "用户", 13, 684, 84, 84, 32, delegate { SetDir(profile); });
            UiKit.Button(root, "Drives", "磁盘", 13, 776, 84, 84, 32, delegate { SetDir(DrivesView); });
            UiKit.Button(root, "Net", "网络/浏览…", 13, 858, 84, 100, 32, OnSystemBrowseClicked);

            var div = UiKit.Place(root, "Divider", Pad, 124, 960, 1);
            var divImg = div.gameObject.AddComponent<Image>();
            divImg.color = UiKit.Divider;
            divImg.raycastTarget = false;

            for (int i = 0; i < PageSize; i++)
            {
                int idx = i;
                float y = 134f + i * 42f;
                var card = UiKit.Rounded(root, "Entry" + i, Pad, y, 960, 38, 12, UiKit.CardBg);
                var btn = card.gameObject.AddComponent<Button>();
                btn.targetGraphic = card;
                btn.transition = Selectable.Transition.ColorTint;
                var cb = btn.colors;
                cb.normalColor = Color.white;
                cb.highlightedColor = new Color(1.45f, 1.45f, 1.45f, 1f);
                cb.pressedColor = new Color(0.7f, 0.7f, 0.7f, 1f);
                cb.selectedColor = Color.white;
                cb.fadeDuration = 0.06f;
                btn.colors = cb;
                btn.onClick.AddListener(delegate { OnEntrySlotClicked(idx); });
                var label = UiKit.Label(card.transform, "Label", "", 15, 16, 0, 928, 38, UiKit.TextMain, TextAnchor.MiddleLeft);
                entryBtns[i] = btn;
                entryTexts[i] = label;
            }

            var pdiv = UiKit.Place(root, "Divider2", Pad, 654, 960, 1);
            var pdivImg = pdiv.gameObject.AddComponent<Image>();
            pdivImg.color = UiKit.Divider;
            pdivImg.raycastTarget = false;

            UiKit.Button(root, "Prev", "上一页", 13, Pad, 668, 110, 32, delegate { if (page > 0) { page--; RefreshPage(); } });
            browserPageText = UiKit.Label(root, "Page", "", 13, 140, 668, 300, 32, UiKit.TextDim);
            UiKit.Button(root, "Next", "下一页", 13, 340, 668, 110, 32, delegate { page++; RefreshPage(); });
            UiKit.Label(root, "Exts", "支持 wav/flac/mp3/m4a/aac/ogg/opus/ac3/dts/mka/mp4/mkv/mov/webm/ts/m2ts", 11,
                456, 668, 524, 32, UiKit.TextFaint, TextAnchor.MiddleRight);
        }

        // ------------------------------------------------------------- dynamic layout

        void LayoutSections(int n)
        {
            float rowsEnd = RowTop + n * RowStep;
            float sy = rowsEnd + 8f;
            if (spatialCard != null) spatialCard.anchoredPosition = new Vector2(Pad, -sy);
            float by = sy + SpatialH + 8f;
            if (bassCard != null) bassCard.anchoredPosition = new Vector2(Pad, -by);
            float hy = by + BassH + 10f;
            if (hintText != null) hintText.rectTransform.anchoredPosition = new Vector2(Pad, -hy);
            if (modeText != null) modeText.rectTransform.anchoredPosition = new Vector2(780, -hy);
            if (hintText2 != null) hintText2.rectTransform.anchoredPosition = new Vector2(Pad, -(hy + 19f));
            float panelH = hy + 19f + 18f + 10f;
            if (mixBg != null) mixBg.rectTransform.sizeDelta = new Vector2(CanvasW, panelH);
            if (statusBig != null) statusBig.rectTransform.anchoredPosition = new Vector2(0, -(panelH * 0.5f + 20f));
        }

        // ------------------------------------------------------------- row building

        public void RebuildRows() { RebuildRowsCore(false); }

        void RebuildRowsCore(bool preserveSelection)
        {
            foreach (var r in rows) if (r.root != null) Destroy(r.root);
            foreach (var h in rowHeaders) if (h != null) Destroy(h);
            rowHeaders.Clear();
            rows.Clear();
            int keepSel = selected;
            selected = 0;
            if (engine == null) return;

            Transform rowsRoot = mixerCanvas.transform.Find("Rows");
            if (rowsRoot == null) return;

            int n = engine.voices.Count;
            int bedCount = 0, objCount = 0;
            for (int i = 0; i < n; i++) { if (engine.voices[i].isObject) objCount++; else bedCount++; }
            bool grouped = objCount > 0 && bedCount > 0;
            int usedSlots = n;
            int[] slots = new int[n];
            if (grouped)
            {
                // v41.5: ADM/Atmos — BED group on top, OBJECTS group collapsible (collapsed by default)
                var hb = UiKit.Label(rowsRoot, "HdrBed", "床声道  BED · " + bedCount, 13,
                    Pad + 10f, RowTop, 600, RowH, UiKit.TextDim, TextAnchor.MiddleLeft, false, true);
                rowHeaders.Add(hb.gameObject);
                int bs = 1, os = 0;
                int objHeaderSlot = 1 + bedCount;
                var obBtn = UiKit.Button(rowsRoot, "HdrObj",
                    (objectsCollapsed ? "▸ 对象声道  OBJECTS · " + objCount + "  （点击展开）"
                                      : "▾ 对象声道  OBJECTS · " + objCount + "  （点击收起）"),
                    13, Pad, RowTop + objHeaderSlot * RowStep, 620, RowH,
                    delegate { objectsCollapsed = !objectsCollapsed; RebuildRowsCore(true); }, false);
                rowHeaders.Add(obBtn.gameObject);
                for (int i = 0; i < n; i++)
                {
                    if (engine.voices[i].isObject)
                        slots[i] = objectsCollapsed ? -1 : (objHeaderSlot + 1 + os++);
                    else
                        slots[i] = bs++;
                }
                usedSlots = 2 + bedCount + (objectsCollapsed ? 0 : objCount);
            }
            else
            {
                for (int i = 0; i < n; i++) slots[i] = i;
            }
            for (int i = 0; i < n; i++)
            {
                int idx = i;
                var v = engine.voices[i];
                float y = RowTop + slots[i] * RowStep;
                var row = new Row();
                var bgImg = UiKit.Rounded(rowsRoot, "Row" + i, Pad, y, 960, RowH, 12, UiKit.CardBg);
                row.bg = bgImg;
                var click = bgImg.gameObject.AddComponent<RowClick>();
                click.index = idx;
                click.onClick = delegate (int k) { Select(k); };

                UiKit.Label(bgImg.transform, "Name", v.info.name, 17, 14, 0, 48, RowH, UiKit.TextMain, TextAnchor.MiddleLeft, false, true);

                var mb = UiKit.Button(bgImg.transform, "Mute", "MUTE", 11, 66, 6, 58, 26, delegate { ToggleMute(idx); });
                row.muteImg = mb.GetComponent<Image>();
                row.muteTxt = mb.transform.Find("Label").GetComponent<Text>();

                float rowMinDb = AudioEngine.MinDbFor(v.info.isLfe);
                float rowMaxDb = AudioEngine.MaxDbFor(v.info.isLfe);
                var bar = UiKit.Slider(bgImg.transform, "Bar", 132, 1, 280, 36, rowMinDb, rowMaxDb,
                    delegate (float db) { OnChannelDb(idx, db); });
                bar.value = Mathf.Clamp(v.db, rowMinDb, rowMaxDb);
                bar.SetValue(bar.value);
                row.bar = bar;

                row.val = UiKit.Label(bgImg.transform, "Val", "0.0 dB", 16, 416, 0, 84, RowH, UiKit.TextMain, TextAnchor.MiddleRight);

                var mBg = UiKit.Pill(bgImg.transform, "MeterBg", 520, 16, 165, 6, UiKit.TrackBg);
                mBg.raycastTarget = false;
                row.meterFill = StretchChild(mBg.transform, "Fill", UiKit.Green, UiKit.Capsule(6));
                row.meterImg = row.meterFill.GetComponent<Image>();
                row.meterFill.anchorMax = new Vector2(0f, 1f);
                row.meterTxt = UiKit.Label(bgImg.transform, "MeterVal", "-60", 12, 689, 0, 60, RowH, UiKit.TextDim, TextAnchor.MiddleLeft);

                UiKit.Button(bgImg.transform, "DelayMinus", "−", 15, 754, 7, 26, 24, delegate { AdjustDelay(idx, -0.5f); });
                row.delayTxt = UiKit.Label(bgImg.transform, "DelayVal", "0.0ms", 12, 782, 0, 60, RowH, UiKit.TextDim, TextAnchor.MiddleCenter);
                UiKit.Button(bgImg.transform, "DelayPlus", "+", 15, 844, 7, 26, 24, delegate { AdjustDelay(idx, 0.5f); });
                UiKit.Button(bgImg.transform, "DbReset", "重置", 11, 884, 6, 62, 26, delegate { ResetChannelDb(idx); });

                row.root = bgImg.gameObject;
                if (slots[i] < 0) row.root.SetActive(false);
                rows.Add(row);
                RefreshRow(i);
            }
            if (grouped && preserveSelection && keepSel >= 0 && keepSel < n) selected = keepSel;
            LayoutSections(usedSlots);
            if (chCount != null) chCount.text = grouped ? (bedCount + " CH + " + objCount + " OBJ") : (n + " CH");
            UpdateSelection();
            RefreshBassUI();
            ApplySpeakerVisibility();
        }

        void RefreshRow(int i)
        {
            if (i < 0 || i >= rows.Count || engine == null || i >= engine.voices.Count) return;
            var r = rows[i];
            var v = engine.voices[i];
            bool lfe = v.info.isLfe;
            float barVal = Mathf.Clamp(v.db, AudioEngine.MinDbFor(lfe), AudioEngine.MaxDbFor(lfe));
            if (r.bar != null && !r.bar.dragging && Mathf.Abs(r.bar.value - barVal) > 0.001f) r.bar.SetValue(barVal);
            if (Mathf.Abs(r.shownDb - v.db) > 0.005f)
            {
                r.shownDb = v.db;
                r.val.text = (v.db >= 0f ? "+" : "") + v.db.ToString("0.0") + " dB";
            }
            if (Mathf.Abs(r.shownDelay - v.appliedDelayMs) > 0.01f)
            {
                r.shownDelay = v.appliedDelayMs;
                r.delayTxt.text = v.appliedDelayMs.ToString("0.0") + "ms";
            }
            if (r.shownMuted != v.muted)
            {
                r.shownMuted = v.muted;
                r.muteImg.color = v.muted ? UiKit.Red : UiKit.BtnBg;
                r.muteTxt.text = v.muted ? "MUTED" : "MUTE";
            }
            bool sel = i == selected;
            if (r.shownSelected != sel)
            {
                r.shownSelected = sel;
                if (r.bg != null) r.bg.color = sel ? UiKit.CardBgSelected : UiKit.CardBg;
            }
        }

        void UpdateMeters()
        {
            if (engine == null) return;
            bool playing = engine.state == AudioEngine.State.Playing;
            for (int i = 0; i < rows.Count && i < engine.voices.Count; i++)
            {
                var r = rows[i];
                float db = playing ? engine.ChannelLevelDb(i) : -60f;
                // v42.39: compressed meter scale (sqrt of -60..0 dB -> 0..1), so quiet-but-audible channels stay visible
                // v42.40: any channel with signal (db > -59.5) shows at least a 1.5% sliver so "audible" never looks like "silent"
                float t = Mathf.Sqrt(Mathf.Clamp01((db + 60f) / 60f));
                if (playing && db > -59.5f && t < 0.015f) t = 0.015f;
                if (r.meterFill != null)
                {
                    SetBarT(r.meterFill, t);
                    if (r.meterImg != null)
                        r.meterImg.color = db > -3f ? UiKit.Red
                                          : db > -12f ? UiKit.Orange
                                          : UiKit.Green;
                }
                int shown = Mathf.RoundToInt(db);
                if (r.meterTxt != null && shown != r.shownMeterDb)
                {
                    r.shownMeterDb = shown;
                    r.meterTxt.text = shown + " dB";
                }
            }
        }

        void UpdateSelection()
        {
            for (int i = 0; i < rows.Count; i++)
            {
                rows[i].shownSelected = (i == selected);
                if (rows[i].bg != null)
                    rows[i].bg.color = i == selected ? UiKit.CardBgSelected : UiKit.CardBg;
            }
        }

        public void Select(int i)
        {
            if (rows.Count == 0) return;
            selected = ((i % rows.Count) + rows.Count) % rows.Count;
            if (SettingsStore.Current.selectedChannel != selected)
            {
                SettingsStore.Current.selectedChannel = selected;
                SettingsStore.MarkDirty();
            }
            UpdateSelection();
        }

        // ------------------------------------------------------------- callbacks

        void OnChannelDb(int i, float db)
        {
            if (engine == null) return;
            engine.SetChannelDb(i, db);
            RefreshRow(i);
        }

        void ResetChannelDb(int i)
        {
            if (engine == null || i < 0 || i >= engine.voices.Count) return;
            engine.SetChannelDb(i, 0f);
            RefreshRow(i);
            Debug.Log(string.Format("[ST][UI] reset {0} dB -> 0.0", engine.voices[i].info.name));
        }

        void AdjustDelay(int i, float deltaMs)
        {
            if (engine == null || i < 0 || i >= engine.voices.Count) return;
            var v = engine.voices[i];
            engine.SetChannelDelayMs(i, v.userDelayMs + deltaMs);
            RefreshRow(i);
        }

        void OnMasterChanged(float val)
        {
            if (engine == null) return;
            float db = val - 40f; // bar 0..40 -> -40..0 dB
            engine.SetMasterDb(db);
            masterValText.text = db.ToString("0.0") + " dB";
            Debug.Log(string.Format("[ST][UI] master db -> {0:0.0} dB gain={1:0.000}", db, AudioEngine.DbToGain(db)));
        }

        void OnMasterMuteClicked()
        {
            if (engine == null) return;
            engine.SetMasterMuted(!engine.masterMuted);
            Debug.Log("[ST][UI] master muted=" + engine.masterMuted);
        }

        void OnRangeChanged(float val)
        {
            if (engine == null) return;
            float s = Mathf.Clamp(val, AudioEngine.RangeMin, AudioEngine.RangeMax);
            engine.SetRangeScale(s);
            if (rangeValText != null) rangeValText.text = s.ToString("0.00") + "x";
            shownRange = s;
            Debug.Log(string.Format("[ST][UI] range -> {0:0.00}x", s));
        }

        public void AdjustRange(float delta)
        {
            if (engine == null) return;
            float s = Mathf.Clamp(engine.rangeScale + delta, AudioEngine.RangeMin, AudioEngine.RangeMax);
            if (rangeBar != null) rangeBar.SetValue(s);
            engine.SetRangeScale(s);
            if (rangeValText != null) rangeValText.text = s.ToString("0.00") + "x";
            shownRange = s;
            Debug.Log(string.Format("[ST][UI] range -> {0:0.00}x", s));
        }

        void OnReverbChanged(float val)
        {
            if (engine == null) return;
            float s = Mathf.Clamp01(val);
            engine.SetReverbMix(s);
            if (reverbValText != null) reverbValText.text = Mathf.RoundToInt(s * 100f) + "%";
            shownReverb = s;
            Debug.Log(string.Format("[ST][UI] reverb -> {0}%", Mathf.RoundToInt(s * 100f)));
        }

        public void AdjustReverb(float delta)
        {
            if (engine == null) return;
            float s = Mathf.Clamp01(engine.reverbMix + delta);
            if (reverbBar != null) reverbBar.SetValue(s);
            engine.SetReverbMix(s);
            if (reverbValText != null) reverbValText.text = Mathf.RoundToInt(s * 100f) + "%";
            shownReverb = s;
            Debug.Log(string.Format("[ST][UI] reverb -> {0}%", Mathf.RoundToInt(s * 100f)));
        }

        void OnBassToggle()
        {
            if (engine == null) return;
            engine.SetBass(!engine.bassEnabled);
            RefreshBassUI();
            Debug.Log(string.Format("[ST][UI] bass management -> {0} crossover={1:0}Hz", engine.bassEnabled ? "ON" : "OFF", engine.bassCrossover));
        }

        void OnBassToggleValue(bool v)
        {
            if (engine == null) return;
            if (engine.bassEnabled != v)
            {
                engine.SetBass(v);
                Debug.Log(string.Format("[ST][UI] bass management -> {0} crossover={1:0}Hz", engine.bassEnabled ? "ON" : "OFF", engine.bassCrossover));
            }
            RefreshBassUI();
        }

        void OnAllChannelToggleValue(bool v)
        {
            if (controller == null) { RefreshAllChUI(); return; }
            if (controller.IsAdmMode)
            {
                if (controller.AdmForceAll)
                {
                    if (!v) { allChArmed = false; controller.SetAdmForceAll(false); }
                }
                else
                {
                    if (allChArmed && Time.unscaledTime - allChArmTime <= 4f)
                    {
                        allChArmed = false;
                        controller.SetAdmForceAll(true);
                        ShowToast("已强制开启全声道（全景声下不一定生效）", 5f);
                    }
                    else
                    {
                        allChArmed = true;
                        allChArmTime = Time.unscaledTime;
                        ShowToast("当前为全景声/Atmos：全声道按钮临时失效\n再点一次强制开启（不一定生效）", 5f);
                    }
                }
                RefreshAllChUI();
                return;
            }
            if (SettingsStore.Current.forceAllChannels != v) controller.ToggleForceAll();
            RefreshAllChUI();
        }

        public void ShowToast(string msg, float seconds = 5f)
        {
            toastText = msg ?? "";
            toastUntil = Time.unscaledTime + Mathf.Max(0.2f, seconds);
            if (toastOverlayText != null) toastOverlayText.text = toastText;
            if (toastOverlay != null && !toastOverlay.gameObject.activeSelf) toastOverlay.gameObject.SetActive(true);
        }

        void OnSeekPreview(float t)
        {
            if (engine == null || !engine.HasMedia || engine.duration <= 0.01f) return;
            seeking = true;
            seekPreviewT = t;
            SetProgress(t);
            if (timeText != null) timeText.text = Fmt(t * engine.duration) + " / " + Fmt(engine.duration);
        }

        void OnSeekCommit(float t)
        {
            seeking = false;
            if (engine == null || !engine.HasMedia || engine.duration <= 0.01f) return;
            float target = t * engine.duration;
            engine.SeekTo(target);
            Debug.Log(string.Format("[ST][UI] seek bar -> {0:F2}s ({1:F0}%)", target, t * 100f));
        }

        void RefreshAllChUI()
        {
            bool adm = controller != null && controller.IsAdmMode;
            bool forced = adm && controller.AdmForceAll;
            bool on = adm ? forced : SettingsStore.Current.forceAllChannels;
            if (adm && allChArmed && Time.unscaledTime - allChArmTime > 4f) allChArmed = false;
            if (allChToggle != null)
            {
                allChToggle.SetOn(on, false);
                allChToggle.SetDimmed(adm && !forced);
            }
            if (allChLabel != null)
            {
                allChLabel.fontSize = adm ? 12 : 13;
                allChLabel.text = adm ? (forced ? "全声道 ALL CH · 已强制" : "全声道 ALL CH · ADM暂禁") : "全声道 ALL CH";
                allChLabel.color = adm ? (forced ? UiKit.Orange : UiKit.TextDim) : (on ? UiKit.TextMain : UiKit.TextDim);
            }
        }

        // 12 detents: 40..120 in 10 Hz steps, then 140/160/200
        static readonly float[] Crossovers = { 40f, 50f, 60f, 70f, 80f, 90f, 100f, 110f, 120f, 140f, 160f, 200f };

        static int CrossoverIndex(float hz)
        {
            int best = 0;
            float bd = float.MaxValue;
            for (int i = 0; i < Crossovers.Length; i++)
            {
                float d = Mathf.Abs(Crossovers[i] - hz);
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        void SetCrossoverIndex(int idx, string how)
        {
            if (engine == null) return;
            idx = Mathf.Clamp(idx, 0, Crossovers.Length - 1);
            float hz = Crossovers[idx];
            if (Mathf.Abs(engine.bassCrossover - hz) > 0.2f) engine.SetCrossover(hz);
            RefreshBassUI();
            Debug.Log(string.Format("[ST][UI] crossover -> {0:0}Hz (gear {1}/{2}, {3})", hz, idx + 1, Crossovers.Length, how));
        }

        public void StepCrossover(int dir)
        {
            if (engine == null) return;
            int cur = CrossoverIndex(engine.bassCrossover);
            SetCrossoverIndex((cur + dir + Crossovers.Length) % Crossovers.Length, dir >= 0 ? "next" : "prev");
        }

        void OnCrossSliderChanged(float v)
        {
            if (engine == null) return;
            int idx = Mathf.RoundToInt(v);
            if (idx == CrossoverIndex(engine.bassCrossover) && Mathf.Abs(engine.bassCrossover - Crossovers[idx]) < 0.2f) return;
            SetCrossoverIndex(idx, "dial");
            if (crossBar != null) crossBar.SetValue(idx);
        }

        /// <summary>Q/E: step the crossover one detent (12-detent dial).</summary>
        public void AdjustCrossover(float dir)
        {
            StepCrossover(dir >= 0f ? 1 : -1);
        }

        void OnCrossoverCycle()
        {
            StepCrossover(1);
        }

        void OnLyricsToggleValue(bool v)
        {
            SettingsStore.Current.showLyrics = v;
            SettingsStore.MarkDirty();
            if (controller != null && controller.lyrics != null) controller.lyrics.SetEnabled(v);
            Debug.Log("[ST][Lyrics] show=" + (v ? "ON" : "OFF"));
        }

        public void ToggleLyrics()
        {
            bool v = !SettingsStore.Current.showLyrics;
            if (lyricsToggle != null) lyricsToggle.SetOn(v, false);
            OnLyricsToggleValue(v);
        }

        void OnBassLevelCycle()
        {
            if (engine == null) return;
            float[] lv = AudioEngine.BassTrimLevelsDb;
            float cur = SettingsStore.Current.bassTrimDb;
            int idx = 0; float best = float.MaxValue;
            for (int i = 0; i < lv.Length; i++) { float d = Mathf.Abs(lv[i] - cur); if (d < best) { best = d; idx = i; } }
            idx = (idx + 1) % lv.Length;
            engine.SetBassTrimDb(lv[idx]);
            RefreshBassUI();
            Debug.Log(string.Format("[ST][UI] bass level -> {0} {1:0}dB", AudioEngine.BassTrimNames[idx], lv[idx]));
        }

        void RefreshBassUI()
        {
            if (engine == null) return;
            if (bassToggle != null) bassToggle.SetOn(engine.bassEnabled, false);
            if (lyricsToggle != null) lyricsToggle.SetOn(SettingsStore.Current.showLyrics, false);
            if (crossoverText != null) crossoverText.text = "分频 " + Mathf.RoundToInt(engine.bassCrossover) + " Hz";
            int gi = CrossoverIndex(engine.bassCrossover);
            if (crossHzText != null) crossHzText.text = Mathf.RoundToInt(Crossovers[gi]) + " Hz";
            if (crossGearText != null) crossGearText.text = (gi + 1) + " / " + Crossovers.Length;
            if (crossBar != null && !crossBar.dragging) { crossBar.SetValue(gi); }
            if (crossTicks != null)
                for (int i = 0; i < crossTicks.Length; i++)
                    crossTicks[i].color = i == gi ? UiKit.Accent : new Color(1f, 1f, 1f, 0.22f);
            if (bassLevelText != null)
            {
                float cur = SettingsStore.Current.bassTrimDb;
                int li = 0; float best = float.MaxValue;
                for (int i = 0; i < AudioEngine.BassTrimLevelsDb.Length; i++) { float d = Mathf.Abs(AudioEngine.BassTrimLevelsDb[i] - cur); if (d < best) { best = d; li = i; } }
                bassLevelText.text = "低音 " + AudioEngine.BassTrimNames[li] + " " + Mathf.RoundToInt(AudioEngine.BassTrimLevelsDb[li]) + "dB";
            }
            if (bassInfo != null)
                bassInfo.text = engine.bassEnabled
                    ? (engine.HasLfe ? "低频汇总到 LFE" : "无 LFE 声道")
                    : "各声道原样输出";
        }

        // ------------------------------------------------------------- panel placement

        Camera MainCam
        {
            get
            {
                Camera c = Camera.main;
                if (c == null && controller != null && controller.desktopRig != null) c = controller.desktopRig.cam;
                return c;
            }
        }

        void SetPanelPose(Vector3 pos, Quaternion rot)
        {
            // pos is the mixer visual centre (kept compatible with saved panelPos)
            consoleAnchor = pos + rot * new Vector3(-500f * 0.0016f, 470f * 0.0016f, 0f);
            consoleRot = rot;
            ApplyConsoleLayout();
        }

        void ApplySavedPanelPose()
        {
            SettingsData st = SettingsStore.Current;
            Vector3 center = new Vector3(st.panelPosX, st.panelPosY, st.panelPosZ);
            SetPanelPose(center, Quaternion.Euler(18f, 0f, 0f));
        }

        /// <summary>Tab: fly the console to float in front of the camera; press again to return.</summary>
        public void SummonPanel()
        {
            Camera cam = MainCam;
            if (cam == null || mixerCanvas == null) return;
            if (!summoned)
            {
                savedAnchor = consoleAnchor;
                savedRotQ = consoleRot;
                summoned = true;
                Vector3 fwd = cam.transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.0001f) fwd = cam.transform.forward;
                else fwd.Normalize();
                float yaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
                Vector3 pos = cam.transform.position + fwd * 1.75f + Vector3.down * 0.50f;
                Quaternion rot = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(12f, 0f, 0f);
                consoleAnchor = pos + rot * new Vector3(-500f * 0.0016f, 470f * 0.0016f, 0f);
                consoleRot = rot;
                ApplyConsoleLayout();
                Debug.Log(string.Format("[ST][UI] panel summon pos=({0:F2},{1:F2},{2:F2}) yaw={3:F1} dist=1.75 lvl=-0.50",
                    pos.x, pos.y, pos.z, yaw));
            }
            else
            {
                summoned = false;
                consoleAnchor = savedAnchor;
                consoleRot = savedRotQ;
                ApplyConsoleLayout();
                Vector3 pp = mixerCanvas.transform.position;
                Debug.Log(string.Format("[ST][UI] panel restore pos=({0:F2},{1:F2},{2:F2})",
                    pp.x, pp.y, pp.z));
            }
        }

        public void BeginPanelDrag(PointerEventData e) { BeginDrag(e, mixerCanvas); }

        public void BeginDrag(PointerEventData e, Canvas targetCanvas)
        {
            Camera cam = MainCam;
            if (cam == null || targetCanvas == null) return;
            dragCanvas = targetCanvas;
            Vector3 ctr = mixerCanvas != null ? mixerCanvas.transform.position : targetCanvas.transform.position;
            dragPlane = new Plane(cam.transform.forward, ctr);
            Ray ray = cam.ScreenPointToRay(e.position);
            float d;
            if (dragPlane.Raycast(ray, out d))
            {
                dragOffset = consoleAnchor - ray.GetPoint(d);
                panelDragging = true;
            }
        }

        public void DragPanel(PointerEventData e)
        {
            if (!panelDragging || dragCanvas == null) return;
            Camera cam = MainCam;
            if (cam == null) return;
            Ray ray = cam.ScreenPointToRay(e.position);
            float d;
            if (!dragPlane.Raycast(ray, out d)) return;
            Vector3 p = ray.GetPoint(d) + dragOffset;
            p.x = Mathf.Clamp(p.x, -4.2f, 4.2f);
            p.y = Mathf.Clamp(p.y, 0.25f, 3.2f);
            p.z = Mathf.Clamp(p.z, -4.3f, 2.7f);
            consoleAnchor = p;
            ApplyConsoleLayout();
        }

        public void EndPanelDrag()
        {
            if (!panelDragging) return;
            panelDragging = false;
            summoned = false;
            PersistPanelPos("panel moved");
            dragCanvas = null;
        }

        void PersistPanelPos(string tag)
        {
            Vector3 p = consoleAnchor + consoleRot * new Vector3(500f * 0.0016f, -470f * 0.0016f, 0f);
            SettingsData st = SettingsStore.Current;
            st.panelPosX = p.x; st.panelPosY = p.y; st.panelPosZ = p.z;
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][UI] {0} pos=({1:F2},{2:F2},{3:F2})", tag, p.x, p.y, p.z));
        }

        /// <summary>Test hook: nudge the console in world space (same persistence as a finished drag).</summary>
        public void NudgePanel(Vector3 delta)
        {
            if (mixerCanvas == null) return;
            consoleAnchor += delta;
            consoleAnchor.x = Mathf.Clamp(consoleAnchor.x, -4.2f, 4.2f);
            consoleAnchor.y = Mathf.Clamp(consoleAnchor.y, 0.25f, 3.2f);
            consoleAnchor.z = Mathf.Clamp(consoleAnchor.z, -4.3f, 2.7f);
            summoned = false;
            ApplyConsoleLayout();
            PersistPanelPos("panel moved");
        }

        // ------------------------------------------------------------- speaker visuals

        void OnSpeakerToggleValue(bool v)
        {
            SetSpeakerVisible(v);
        }

        void OnFollowToggleValue(bool v)
        {
            if (v && placer != null && placer.Active) placer.Exit();
            if (engine != null) engine.SetFollowCamera(v);
            RefreshFollowUI();
        }

        void OnPlaceClicked()
        {
            if (placer != null) placer.Toggle();
        }

        void OnResetPlaceClicked()
        {
            SpeakerPlacement.ResetAll("ui");
            if (placer != null) placer.Exit();
            RefreshPlacementUI();
            ShowPlacementHint("音箱位置已恢复默认");
            Debug.Log("[ST][Place] reset button pressed");
        }

        public void SetPlacementUI(bool on)
        {
            if (placeBtnText != null) placeBtnText.text = on ? "摆位中… P 退出" : "摆位模式  P";
        }

        public void RefreshPlacementUI()
        {
            SetPlacementUI(placer != null && placer.Active);
        }

        public bool BrowserOpen { get { return browserOpen; } }

        public void ShowPlacementHint(string s)
        {
            if (hintText2 != null) hintText2.text = string.IsNullOrEmpty(s) ? HintKeys2 : s;
        }

        static bool IsWindowedNow
        {
            get
            {
                return Screen.fullScreenMode == FullScreenMode.Windowed ||
                       Screen.fullScreenMode == FullScreenMode.MaximizedWindow;
            }
        }

        void OnScreenModeClicked()
        {
            SettingsData st = SettingsStore.Current;
            if (IsWindowedNow)
            {
                int w = Display.main.systemWidth;
                int h = Display.main.systemHeight;
                if (w <= 0) w = 1920;
                if (h <= 0) h = 1080;
                Screen.SetResolution(w, h, FullScreenMode.FullScreenWindow);
                st.screenMode = "full";
                Debug.Log(string.Format("[ST][UI] screen mode -> full {0}x{1}", w, h));
            }
            else
            {
                int w = st.windowWidth >= 320 ? st.windowWidth : 1920;
                int h = st.windowHeight >= 240 ? st.windowHeight : 1080;
                Screen.SetResolution(w, h, FullScreenMode.Windowed);
                st.screenMode = "window";
                st.windowWidth = w;
                st.windowHeight = h;
                Debug.Log(string.Format("[ST][UI] screen mode -> window {0}x{1}", w, h));
            }
            SettingsStore.MarkDirty();
            RefreshScreenModeUI();
        }

        void RefreshScreenModeUI()
        {
            if (screenBtnText != null) screenBtnText.text = IsWindowedNow ? "切到全屏" : "窗口化";
        }

        static string NextSceneMode(string cur)
        {
            if (cur == "theater") return "window";
            if (cur == "window") return "ocean";
            return "theater";
        }

        static string SceneModeLabel(string mode)
        {
            if (mode == "window") return "场景: 海景";
            if (mode == "ocean") return "场景: 海洋";
            return "场景: 影院";
        }

        void OnWaveChanged(float val)
        {
            if (controller == null || controller.oceanScene == null) return;
            controller.oceanScene.SetWaveAmp(val);
            waveValText.text = val.ToString("0.00");
            shownWave = val;
        }

        static string OutputLabel(string mode)
        {
            if (mode == "5.1") return "5.1 真实音箱";
            if (mode == "7.1") return "7.1 真实音箱";
            return "双耳 BINAURAL";
        }

        static string NextOutputMode(string cur)
        {
            if (cur == "5.1") return "7.1";
            if (cur == "7.1") return "binaural";
            return "5.1";
        }

        void RefreshOutputUI()
        {
            string req = SettingsStore.Current.outputMode;
            if (string.IsNullOrEmpty(req)) req = "binaural";
            string eff = engine != null ? engine.activeOutputMode : "binaural";
            if (outputBtnText != null) outputBtnText.text = OutputLabel(req);
            if (outputInfoText != null)
            {
                string dev = SpeakerMixer.SpeakerModeName();
                if (req == "binaural")
                    outputInfoText.text = "设备: " + dev + " · 当前 HRTF 双耳渲染（任意耳机/音箱）";
                else if (eff == req)
                    outputInfoText.text = "设备: " + dev + " · 1:1 映射到真实音箱（FL→左前 / FC→中置 / LFE→低音炮…）";
                else
                    outputInfoText.text = "设备: " + dev + " 不支持 " + req + " → 回退双耳（先在 Windows 声音设置里把设备设为 " + req + "）";
                outputInfoText.color = (req != "binaural" && eff != req) ? UiKit.Red : UiKit.TextDim;
            }
        }

        void OnOutputModeClicked()
        {
            if (controller == null) return;
            string next = NextOutputMode(SettingsStore.Current.outputMode);
            controller.SetOutputMode(next);
            RefreshOutputUI();
            Debug.Log("[ST][UI] output mode -> " + next);
        }

        void OnSceneModeClicked()
        {
            if (controller == null || controller.oceanScene == null) return;
            if (placer != null && placer.Active) placer.Exit();
            string next = NextSceneMode(controller.oceanScene.sceneMode);
            controller.oceanScene.SetScene(next);
            RefreshSceneModeUI();
            Debug.Log("[ST][UI] scene -> " + next);
        }

        void RefreshSceneModeUI()
        {
            if (sceneBtnText == null) return;
            string mode = (controller != null && controller.oceanScene != null) ? controller.oceanScene.sceneMode : "theater";
            sceneBtnText.text = SceneModeLabel(mode);
        }

        public void RefreshFollowUI()
        {
            bool on = SettingsStore.Current.speakerFollowCamera;
            if (followToggle != null) followToggle.SetOn(on, false);
            if (followLabel != null) followLabel.color = on ? UiKit.TextMain : UiKit.TextDim;
        }

        public void ToggleSpeakerVisual()
        {
            SetSpeakerVisible(!SettingsStore.Current.speakerVisible);
        }

        public void SetSpeakerVisible(bool v)
        {
            SettingsStore.Current.speakerVisible = v;
            SettingsStore.MarkDirty();
            ApplySpeakerVisibility();
        }

        public void ApplySpeakerVisibility()
        {
            bool v = SettingsStore.Current.speakerVisible;
            var list = FindObjectsOfType<SpeakerVisual>(true);
            for (int i = 0; i < list.Length; i++) list[i].SetVisible(v);
            if (spkToggle != null) spkToggle.SetOn(v, false);
            if (spkLabel != null) spkLabel.color = v ? UiKit.TextMain : UiKit.TextDim;
            Debug.Log(string.Format("[ST][UI] speaker visuals -> {0} ({1} objects)", v ? "ON" : "OFF", list.Length));
        }

        void OnOpenFileClicked() { ShowBrowser(true); }
        void OnCloseBrowserClicked() { ShowBrowser(false); }

        public void ToggleBrowser() { ShowBrowser(!browserOpen); }

        public void ShowBrowser(bool show)
        {
            browserOpen = show;
            browserCanvas.gameObject.SetActive(show);
            if (show)
            {
                SetCanvasActive(mixerCanvas, false);
                SetCanvasActive(expCanvas, false);
                SetCanvasActive(godRayCanvas, false);
                SetCanvasActive(fieldCanvas, false);
                SetCanvasActive(eqCanvas, false);
                SetCanvasActive(crossCanvas, false);
                SetCanvasActive(transportCanvas, false);
                SetCanvasActive(queueCanvas, false);
                SetCanvasActive(presetCanvas, false);
                SetCanvasActive(todCanvas, false);
                if (navCanvas != null) navCanvas.gameObject.SetActive(false);
            }
            else
            {
                ShowTab(activeTab);
            }
            if (show)
            {
                Refresh();
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (!ModeSwitcher.IsVR)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        public Vector3 PanelPosition { get { return mixerCanvas != null ? mixerCanvas.transform.position : Vector3.zero; } }
        public bool PanelSummoned { get { return summoned; } }

        // ------------------------------------------------------------- browser logic

        public void ToggleMute(int i)
        {
            if (engine == null || i < 0 || i >= engine.voices.Count) return;
            bool m = !engine.voices[i].muted;
            engine.SetChannelMuted(i, m);
            Select(i);
            RefreshRow(i);
            AudioSource src = engine.voices[i].src;
            Debug.Log(string.Format("[ST][UI] channel {0}({1}) muted={2} AudioSource.volume={3:F3}",
                i, engine.voices[i].info.name, m, src != null ? src.volume : -1f));
        }

        public void ToggleMasterMute()
        {
            if (engine == null) return;
            engine.SetMasterMuted(!engine.masterMuted);
            Debug.Log("[ST][UI] master muted=" + engine.masterMuted);
        }

        /// <summary>Adjust the selected channel by dB (hotkeys - / = step 1 dB).</summary>
        public void AdjustSelected(int deltaDb)
        {
            if (engine == null || engine.voices.Count == 0) return;
            var v = engine.voices[selected];
            float nv = Mathf.Clamp(v.db + deltaDb, AudioEngine.MinDbFor(v.info.isLfe), AudioEngine.MaxDbFor(v.info.isLfe));
            engine.SetChannelDb(selected, nv);
            RefreshRow(selected);
            Debug.Log(string.Format("[ST][UI] selected channel {0}({1}) db -> {2:0.0} dB gain={3:0.000} AudioSource.volume={4:0.000}",
                selected, v.info.name, nv, AudioEngine.DbToGain(nv), v.src != null ? v.src.volume : -1f));
        }

        /// <summary>Adjust master by dB (step 1 dB).</summary>
        public void AdjustMaster(float deltaDb)
        {
            if (engine == null) return;
            float nv = Mathf.Clamp(engine.masterDb + deltaDb, AudioEngine.DbMinMaster, AudioEngine.DbMaxMaster);
            engine.SetMasterDb(nv);
            masterBar.SetValue(nv + 40f);
            masterValText.text = nv.ToString("0.0") + " dB";
            Debug.Log(string.Format("[ST][UI] master db -> {0:0.0} dB", nv));
        }

        void SetDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            bool virtualView = dir == DrivesView || dir == NetView || dir.StartsWith(NetView);
            if (!virtualView && !Directory.Exists(dir))
            {
                Debug.LogWarning("[ST][Browser] cannot open " + dir);
                return;
            }
            curDir = dir;
            page = 0;
            Refresh();
        }

        void OnBrowserUp()
        {
            if (string.IsNullOrEmpty(curDir)) return;
            if (curDir == DrivesView) return;
            if (curDir == NetView) return;
            if (curDir.StartsWith(NetView)) { SetDir(NetView); return; }
            var parent = Directory.GetParent(curDir);
            if (parent != null) SetDir(parent.FullName);
            else SetDir(DrivesView);
        }

        static bool IsMedia(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            for (int i = 0; i < Exts.Length; i++) if (Exts[i] == e) return true;
            return false;
        }

        static string AppDir
        {
            get { return Path.GetDirectoryName(Application.dataPath); }
        }

        List<string> Roots()
        {
            var list = new List<string>();
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] candidates =
            {
                Path.Combine(Application.streamingAssetsPath, "Audio"),
                Path.Combine(AppDir, "Audio"),
                Path.Combine(profile, "Music"),
                Path.Combine(profile, "Videos"),
            };
            foreach (var c in candidates) if (Directory.Exists(c)) list.Add(c);
            return list;
        }

        void Refresh()
        {
            entries.Clear();
            if (curDir == NetView)
            {
                StartNetLoad(curDir);
                return;
            }
            if (curDir != null && curDir.StartsWith(NetView))
            {
                StartNetLoad(curDir);
                return;
            }
            netGen++; // cancel any in-flight network listing
            netBusy = false;
            netReady = false;
            if (curDir == DrivesView)
            {
                try
                {
                    foreach (var d in System.IO.DriveInfo.GetDrives())
                    {
                        if (!d.IsReady) continue;
                        entries.Add(d.RootDirectory.FullName);
                    }
                }
                catch (Exception e) { Debug.LogWarning("[ST][Browser] drives failed: " + e.Message); }
                RefreshPage();
                return;
            }
            var roots = Roots();
            if (string.IsNullOrEmpty(curDir) || !Directory.Exists(curDir))
                curDir = roots.Count > 0 ? roots[0] : AppDir;
            try
            {
                var dirs = new List<string>(Directory.GetDirectories(curDir));
                var files = new List<string>();
                foreach (var f in Directory.GetFiles(curDir))
                    if (IsMedia(f)) files.Add(f);
                dirs.Sort(StringComparer.OrdinalIgnoreCase);
                files.Sort(StringComparer.OrdinalIgnoreCase);
                entries.AddRange(dirs);
                entries.AddRange(files);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Browser] list failed: " + e.Message);
            }
            RefreshPage();
        }

        void StartNetLoad(string dir)
        {
            netGen++;
            int gen = netGen;
            netBusy = true;
            netReady = false;
            netPendingDir = dir;
            string server = dir == NetView ? null : dir.Substring(NetView.Length);
            Debug.Log("[ST][Browser] network list (async) -> " + (server == null ? "network neighborhood" : server));
            var th = new Thread(delegate ()
            {
                List<string> res = new List<string>();
                try
                {
                    if (server == null)
                    {
                        foreach (var s in NetShares.Servers()) res.Add(NetView + s);
                    }
                    else
                    {
                        res = NetShares.Shares(server);
                    }
                }
                catch (Exception e) { Debug.LogWarning("[ST][Net] thread failed: " + e.Message); }
                Debug.Log("[ST][Browser] network entries: " + string.Join(", ", res));
                lock (netLock)
                {
                    if (gen == netGen)
                    {
                        netResult = res;
                        netPendingDir = dir;
                        netReady = true;
                    }
                }
            });
            th.IsBackground = true;
            th.Start();
            RefreshPage();
        }

        void PollNetResult()
        {
            if (!netReady) return;
            List<string> res = null;
            lock (netLock)
            {
                if (netReady)
                {
                    res = netResult;
                    netReady = false;
                    netBusy = false;
                }
            }
            if (res == null) return;
            if (curDir != netPendingDir) return;
            entries.Clear();
            entries.AddRange(res);
            Debug.Log(string.Format("[ST][Browser] network list ready: {0} entries ({1})", entries.Count, curDir));
            RefreshPage();
        }

        // ---------------------------------------------------------- OS file dialog (network)

        void OnSystemBrowseClicked()
        {
            if (sysDialogBusy) return;
            sysDialogBusy = true;
            Debug.Log("[ST][Browser] opening Windows file dialog (network / any folder)");
            var th = new Thread(delegate ()
            {
                string path = RunSystemOpenDialog();
                lock (sysDialogLock)
                {
                    sysDialogPath = path;
                    sysDialogReady = true;
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        static string RunSystemOpenDialog()
        {
            try
            {
                const string script =
                    "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8;" +
                    "Add-Type -AssemblyName System.Windows.Forms;" +
                    "$f = New-Object System.Windows.Forms.OpenFileDialog;" +
                    "$f.Title = '选择音频 / 视频文件（网络路径可直接输入）';" +
                    "$f.Filter = '媒体文件|*.wav;*.flac;*.mp3;*.m4a;*.aac;*.ogg;*.opus;*.ac3;*.dts;*.mka;*.mp4;*.mkv;*.mov;*.webm;*.ts;*.m2ts|所有文件|*.*';" +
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
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    string outp = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(120000);
                    return outp != null ? outp.Trim() : null;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Browser] system dialog failed: " + e.Message);
                return null;
            }
        }

        void PollSystemDialog()
        {
            if (!sysDialogReady) return;
            string path = null;
            lock (sysDialogLock)
            {
                sysDialogReady = false;
                sysDialogBusy = false;
                path = sysDialogPath;
                sysDialogPath = null;
            }
            if (string.IsNullOrEmpty(path))
            {
                Debug.Log("[ST][Browser] system dialog cancelled");
                return;
            }
            Debug.Log("[ST][Browser] system dialog picked: " + path);
            ShowBrowser(false);
            if (controller != null) controller.LoadFile(path);
        }

        void RefreshPage()
        {
            int pages = Mathf.Max(1, Mathf.CeilToInt(entries.Count / (float)PageSize));
            page = Mathf.Clamp(page, 0, pages - 1);
            if (browserPathText != null)
            {
                if (curDir == DrivesView) browserPathText.text = "此电脑 · 选择磁盘";
                else if (curDir == NetView) browserPathText.text = "网络 · 选择计算机（双击进入共享）";
                else if (curDir != null && curDir.StartsWith(NetView)) browserPathText.text = "网络 · " + curDir.Substring(NetView.Length);
                else browserPathText.text = curDir;
            }
            if (browserPageText != null)
                browserPageText.text = netBusy ? "正在读取网络…（可先点其他按钮）" : "第 " + (page + 1) + " / " + pages + " 页（共 " + entries.Count + " 项）";

            for (int i = 0; i < PageSize; i++)
            {
                int ei = page * PageSize + i;
                bool has = ei < entries.Count;
                entryBtns[i].gameObject.SetActive(has);
                if (!has) continue;
                string p = entries[ei];
                bool inNet = curDir == NetView || (curDir != null && curDir.StartsWith(NetView));
                bool isDir = Directory.Exists(p);
                string label;
                if (curDir == NetView)
                {
                    string host = p.StartsWith(NetView) ? p.Substring(NetView.Length) : p;
                    label = "[计算机]  " + host;
                }
                else if (inNet)
                {
                    label = "[共享]  " + p;
                }
                else if (curDir == DrivesView)
                {
                    label = "[磁盘]  " + p;
                    try
                    {
                        var di = new DriveInfo(p);
                        label += "    可用 " + (di.AvailableFreeSpace / 1024 / 1024 / 1024) + " GB / " + (di.TotalSize / 1024 / 1024 / 1024) + " GB";
                    }
                    catch { }
                }
                else if (isDir) label = "[目录]  " + Path.GetFileName(p);
                else label = Path.GetFileName(p) + "    " + (new FileInfo(p).Length / 1024 / 1024) + " MB";
                entryTexts[i].text = label;
            }
        }

        void OnEntrySlotClicked(int slot)
        {
            int ei = page * PageSize + slot;
            if (ei < 0 || ei >= entries.Count) return;
            string p = entries[ei];
            if (p.StartsWith(NetView))
            {
                SetDir(p);
                return;
            }
            if (Directory.Exists(p))
            {
                SetDir(p);
            }
            else
            {
                ShowBrowser(false);
                if (controller != null) controller.LoadFile(p);
            }
        }

        // ------------------------------------------------------------- per-frame sync

        void SetProgress(float t)
        {
            t = Mathf.Clamp01(t);
            if (progressFill == null) return;
            progressFill.anchorMin = new Vector2(0f, 0f);
            progressFill.anchorMax = new Vector2(t, 1f);
            progressFill.offsetMin = Vector2.zero;
            progressFill.offsetMax = Vector2.zero;
        }

        void OnLineGainChanged(float v)
        {
            LineInput.SetGainDb(v);
            if (lineGainVal != null) lineGainVal.text = SettingsStore.Current.lineInputDb.ToString("0.0") + " dB";
        }

        void RefreshLineInputUi()
        {
            if (lineInputBtnText == null || lineInputDevText == null) return;
            bool on = LineInput.IsActive;
            lineInputBtnText.text = on ? "关闭" : "开启";
            if (on)
            {
                int pct = Mathf.RoundToInt(Mathf.Clamp01(LineInput.lastRms * 4f) * 100f);
                int pk = Mathf.RoundToInt(Mathf.Clamp01(LineInput.Peak) * 100f);
                lineInputDevText.text = "正在监听：" + LineInput.CurrentDeviceName + "  ·  " + (LineInput.MultiMode ? ("多声道 " + LineInput.CapturedChannels + "ch") : "立体声") + "  ·  电平 " + pct + "%  峰值 " + pk + "%" + (pk >= 99 ? "（过大，请调低采集音量）" : "");
            }
            else if (!LineInput.HasDevices)
            {
                lineInputDevText.text = "未检测到虚拟声卡/录音设备 —— 点「安装引导」查看如何添加（VB-Audio Virtual Cable）";
            }
            else
            {
                lineInputDevText.text = "当前设备：" + LineInput.CurrentDeviceName + "（把音乐播放器的输出选到 CABLE Input，再点开启）";
            }
        }

        public void RefreshAll()
        {
            if (engine == null) return;
            masterBar.SetValue(engine.masterDb + 40f);
            string mv = engine.masterDb.ToString("0.0") + " dB";
            if (masterValText != null && masterValText.text != mv) masterValText.text = mv;
            Color mc = engine.masterMuted ? UiKit.Red : UiKit.BtnBg;
            if (masterMuteImg != null && masterMuteImg.color != mc) masterMuteImg.color = mc;
            string mm = engine.masterMuted ? "MUTED" : "MUTE";
            if (masterMuteText != null && masterMuteText.text != mm) masterMuteText.text = mm;
            RefreshBassUI();
            RefreshAllChUI();
            RefreshOutputUI();
            RefreshPlacementUI();
            bool spkv = SettingsStore.Current.speakerVisible;
            if (spkToggle != null && spkToggle.on != spkv) spkToggle.SetOn(spkv, false);
            if (spkLabel != null) spkLabel.color = spkv ? UiKit.TextMain : UiKit.TextDim;
            float s = engine.rangeScale;
            if (rangeValText != null && rangeBar != null && Mathf.Abs(s - shownRange) > 0.001f)
            {
                shownRange = s;
                if (!rangeBar.dragging) rangeBar.SetValue(s);
                rangeValText.text = s.ToString("0.00") + "x";
            }
            float rv = Mathf.Clamp01(engine.reverbMix);
            if (reverbValText != null && reverbBar != null && Mathf.Abs(rv - shownReverb) > 0.001f)
            {
                shownReverb = rv;
                if (!reverbBar.dragging) reverbBar.SetValue(rv);
                reverbValText.text = Mathf.RoundToInt(rv * 100f) + "%";
            }
        }

        void Update()
        {
            if (Time.unscaledTime >= lineUiNext)
            {
                lineUiNext = Time.unscaledTime + 0.25f;
                RefreshLineInputUi();
            }
            if (todCanvas != null && todCanvas.gameObject.activeSelf) RefreshTodUI();
            if (toastOverlay != null)
            {
                bool exporting = controller != null && controller.admExporting;
                if (exporting)
                {
                    int sec = Mathf.Max(0, Mathf.FloorToInt(Time.unscaledTime - controller.admExportStart));
                    string stage = string.IsNullOrEmpty(controller.statusLine) ? "Atmos 导出中…" : controller.statusLine;
                    toastOverlayText.text = stage + "  已用 " + (sec / 60).ToString("0") + ":" + (sec % 60).ToString("00");
                    if (!toastOverlay.gameObject.activeSelf) toastOverlay.gameObject.SetActive(true);
                    if (toastOverlayBarFill != null)
                    {
                        if (!toastOverlayBarFill.parent.gameObject.activeSelf) toastOverlayBarFill.parent.gameObject.SetActive(true);
                        float w = 0.15f + 0.7f * Mathf.PingPong(Time.unscaledTime * 0.6f, 1f);
                        toastOverlayBarFill.anchorMin = new Vector2(0f, 0f);
                        toastOverlayBarFill.anchorMax = new Vector2(w, 1f);
                        toastOverlayBarFill.offsetMin = Vector2.zero;
                        toastOverlayBarFill.offsetMax = Vector2.zero;
                    }
                }
                else
                {
                    if (toastOverlayBarFill != null && toastOverlayBarFill.parent.gameObject.activeSelf)
                        toastOverlayBarFill.parent.gameObject.SetActive(false);
                    toastOverlayText.text = toastText;
                    bool tshow = !string.IsNullOrEmpty(toastText) && Time.unscaledTime < toastUntil;
                    if (toastOverlay.gameObject.activeSelf != tshow) toastOverlay.gameObject.SetActive(tshow);
                }
            }
            if (guideOverlay != null && guideOverlay.gameObject.activeSelf)
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
                { if (controller != null) controller.OnGuideStart(); return; }
                if (Input.GetKeyDown(KeyCode.Escape))
                { if (controller != null) controller.OnGuideSkip(); return; }
                return;
            }
            if (controller != null && controller.DiagnosticActive) return;
            if (engine == null) return;

            if (netReady) PollNetResult();
            if (sysDialogReady) PollSystemDialog();

            // 20 Hz level meters
            if (Time.unscaledTime - meterTimer >= 0.05f)
            {
                meterTimer = Time.unscaledTime;
                UpdateMeters();
            }

            if (browserOpen && Input.GetKeyDown(KeyCode.Escape)) { ShowBrowser(false); }

            // key binding capture mode (rebinding dialog): consume the next key press
            if (captureAction != null)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) { CancelCapture(); }
                else if (capturePressed(out KeyCode captured))
                {
                    KeyBindings.Set(captureAction, captured);
                    captureAction = null;
                    RefreshKeybindUI();
                    Debug.Log("[ST][Keys] captured " + captured);
                }
                return; // don't let the captured key also trigger the normal action
            }

            // v42.24: god view swallows the global hotkeys unless the keybindings switch is ON
            bool godActive = controller != null && controller.godView != null && controller.godView.active;
            if (godActive != lastGodLayout) { lastGodLayout = godActive; ApplyConsoleLayout(); }
            if (godActive && Time.frameCount % 4 == 0) ApplyConsoleLayout();
            bool keysAllowedInGod = !godActive || SettingsStore.Current.hotkeysInGodView;
            // keyboard (all remappable via KeyBindings)
            if (keysAllowedInGod && KeyBindings.Down("browser")) { ToggleBrowser(); }
            if (!browserOpen && keysAllowedInGod)
            {
                if (KeyBindings.Down("play")) engine.TogglePlay();
                if (KeyBindings.Down("next")) { if (controller != null) controller.NextTrack(false); }
                if (KeyBindings.Down("prev")) { if (controller != null) controller.PrevTrack(); }
                if (KeyBindings.Down("stop")) { if (controller != null) controller.StopPlayback(); }
                // restart is ignored in placement mode (the same key is the placement gizmo toggle there)
                if (KeyBindings.Down("restart") && (placer == null || !placer.Active)) engine.Restart();
                if (KeyBindings.Down("seekBack")) engine.SeekRelative(-5f);
                if (KeyBindings.Down("seekFwd")) engine.SeekRelative(5f);
                if (KeyBindings.Down("prevCh")) Select(selected - 1);
                if (KeyBindings.Down("nextCh")) Select(selected + 1);
                if (KeyBindings.Down("chDown")) AdjustSelected(-1);
                if (KeyBindings.Down("chUp")) AdjustSelected(1);
                if (KeyBindings.Down("bass")) { OnBassToggle(); }
                if (KeyBindings.Down("eqDown")) AdjustEq(-1f);
                if (KeyBindings.Down("eqUp")) AdjustEq(1f);
                if (KeyBindings.Down("rangeDown")) AdjustRange(-0.05f);
                if (KeyBindings.Down("rangeUp")) AdjustRange(0.05f);
                if (KeyBindings.Down("panel")) SummonPanel();
                if (KeyBindings.Down("spkVis")) ToggleSpeakerVisual();
                if (KeyBindings.Down("place")) { if (placer != null) placer.Toggle(); RefreshPlacementUI(); }
                if (KeyBindings.Down("lyrics")) ToggleLyrics();
                if (Input.GetKeyDown(KeyCode.Escape) && controller != null && controller.busy) controller.CancelLoad();
                if (KeyBindings.Down("masterMute")) ToggleMasterMute();
                if (KeyBindings.Down("hide")) TogglePanels();
                PollMediaKeys();
                for (int k = 1; k <= 8; k++)
                {
                    if (KeyBindings.Down("mute" + k)) ToggleMute(k - 1);
                }
            }

            transRefreshTimer += Time.unscaledDeltaTime;
            if (transRefreshTimer >= 0.1f) { transRefreshTimer = 0f; RefreshTransport(); RefreshSpectrum(); if (queueCanvas != null && queueCanvas.gameObject.activeSelf) { queueDirty = true; } }
            if (queueDirty && queueCanvas != null && queueCanvas.gameObject.activeSelf) RefreshQueue();
            if (fieldCanvas != null && fieldCanvas.gameObject.activeSelf && GodFieldMap.Instance != null)
            {
                if (fieldStatsText != null) fieldStatsText.text = GodFieldMap.Instance.StatsLine;
                if (fieldRangeVal != null && fieldRangeBar != null && !fieldRangeBar.dragging && GodFieldMap.Instance.RangeLine.Length > 0)
                    fieldRangeVal.text = GodFieldMap.Instance.RangeLine;
            }

            // header
            for (int i = 0; i < rows.Count; i++) RefreshRow(i);
            RefreshAll();

            // v41.6: periodic level snapshot only with -stverbose (it was ~65 MB/day of log)
            if (TheaterBootstrap.verboseLog && engine.state == AudioEngine.State.Playing && Time.unscaledTime - lastLevelLog >= 2f)
            {
                lastLevelLog = Time.unscaledTime;
                engine.LogLevels("t=" + engine.CurrentTime.ToString("0.0") + "s");
            }

            string name = string.IsNullOrEmpty(engine.fileName) ? "未加载文件" : engine.fileName;
            fileText.text = name;

            if (controller != null && controller.busy)
            {
                stateText.text = controller.statusLine;
                timeText.text = "--:-- / --:--";
                SetProgress(controller.progress);
            }
            else if (!engine.HasMedia)
            {
                stateText.text = "空闲";
                timeText.text = "00:00 / 00:00";
                SetProgress(0f);
            }
            else
            {
                string st;
                switch (engine.state)
                {
                    case AudioEngine.State.Playing: st = "播放中"; break;
                    case AudioEngine.State.Paused: st = "已暂停"; break;
                    case AudioEngine.State.Ready: st = engine.finished ? "播放结束" : "就绪"; break;
                    default: st = "空闲"; break;
                }
                stateText.text = st;
                float ct = engine.CurrentTime;
                if (seeking)
                {
                    timeText.text = Fmt(seekPreviewT * engine.duration) + " / " + Fmt(engine.duration);
                    SetProgress(seekPreviewT);
                }
                else
                {
                    timeText.text = Fmt(ct) + " / " + Fmt(engine.duration);
                    SetProgress(engine.duration > 0.01f ? ct / engine.duration : 0f);
                }
            }

            string dvKey = (controller != null && controller.currentInfo != null && controller.currentInfo.dolbyVision && controller.currentInfo.dvProfile == 5)
                ? (controller.currentInfo.path ?? "dv5") : null;
            if (dvKey != lastDvKey) { lastDvKey = dvKey; dvNoticeUntil = dvKey != null ? Time.unscaledTime + 8f : 0f; }
            bool dvShow = dvKey != null && Time.unscaledTime < dvNoticeUntil && controller != null && !controller.busy && string.IsNullOrEmpty(controller.errorText);
            bool bigOn = (controller != null && (controller.busy || !string.IsNullOrEmpty(controller.errorText))) || dvShow;
            statusBig.gameObject.SetActive(bigOn);
            if (bigOn)
            {
                if (controller != null && !string.IsNullOrEmpty(controller.errorText)) statusBig.text = controller.errorText;
                else if (controller != null && controller.busy) statusBig.text = controller.statusLine;
                else statusBig.text = "杜比视界 Profile 5 片源：本播放器不解析 DV 色彩，画面可能偏色，建议换 HDR10/SDR 版本";
                statusBig.fontSize = controller != null && controller.busy ? 28 : (dvShow ? 22 : 28);
            }

            modeText.text = (ModeSwitcher.IsVR ? "模式: VR" : "模式: 桌面");
            RefreshScreenModeUI();
            RefreshSceneModeUI();
            float wv = Mathf.Clamp(SettingsStore.Current.waveHeight, 0.15f, 1.5f);
            if (waveBar != null && Mathf.Abs(wv - shownWave) > 0.001f)
            {
                shownWave = wv;
                if (!waveBar.dragging) waveBar.SetValue(wv);
                if (waveValText != null) waveValText.text = wv.ToString("0.00");
            }
        }

        static string Fmt(float seconds)
        {
            if (seconds < 0f) seconds = 0f;
            int s = Mathf.FloorToInt(seconds);
            return (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        }
    }

    /// <summary>Drag target for the mixer panel header (world-space canvas, requires unlocked cursor).</summary>
    public class BandClick : MonoBehaviour, IPointerClickHandler
    {
        public int index;
        public Action<int> onClick;
        public void OnPointerClick(PointerEventData e) { if (onClick != null) onClick(index); }
    }

    public class PanelDrag : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public TheaterUI ui;
        public Canvas target;   // null = main mixer panel
        public void OnPointerDown(PointerEventData e)
        {
            if (ui == null) return;
            if (target == null) ui.BeginPanelDrag(e);
            else ui.BeginDrag(e, target);
        }
        public void OnDrag(PointerEventData e) { if (ui != null) ui.DragPanel(e); }
        public void OnPointerUp(PointerEventData e) { if (ui != null) ui.EndPanelDrag(); }
    }
}
