using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SpatialTheater
{
    /// <summary>
    /// v41.22 (experimental): embedded CEF browser rendered offscreen onto the theater screen.
    /// Web page audio PCM (CefAudioHandler) is routed into the normal AudioEngine as two live
    /// voices (FL/FR), so HRTF/room/EQ/master/A-B all apply.
    /// </summary>
    public class WebBrowserView : MonoBehaviour
    {
        // ------------------------------------------------------------ native
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetDllDirectory(string path);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibrary(string path);

        const string Dll = "stwebbrowser";
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STWB_Init([MarshalAs(UnmanagedType.LPWStr)] string baseDir, [MarshalAs(UnmanagedType.LPWStr)] string cacheDir);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STWB_Create([MarshalAs(UnmanagedType.LPWStr)] string url, int w, int h);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_Pump();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STWB_GetFrame(IntPtr dst, int dstBytes, out int w, out int h);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_GetAudioInfo(out int sampleRate, out int channels);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern long STWB_AudioPos();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STWB_ReadAudioAt(long startFrame, float[] dstStereo, int frames);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_LoadURL([MarshalAs(UnmanagedType.LPWStr)] string url);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_Back();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_Forward();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_Reload();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_Destroy();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_Shutdown();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_MouseMove(int x, int y, int modifiers);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_MouseClick(int x, int y, int button, int up, int clickCount, int modifiers);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_MouseWheel(int x, int y, int deltaY, int modifiers);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_Focus(int focus);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_KeyChar(uint ch);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_KeyVk(int vk, int modifiers);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STWB_ExecJS([MarshalAs(UnmanagedType.LPWStr)] string js);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        static extern int STWB_GetTitle([Out] char[] buf, int bufChars);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        static extern int STWB_GetURL([Out] char[] buf, int bufChars);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STWB_IsLoading();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STWB_IsAudioActive();

        // ------------------------------------------------------------ state
        public const int ViewW = 1280;
        public const int ViewH = 720;
        const int LiveSamples = 48000 * 7200;   // 2 h virtual duration for the live voices
        const string HomeUrl = "https://www.bilibili.com";

        static WebBrowserView inst;
        static bool nativeReady;

        public AudioEngine engine;
        Canvas canvas;
        RawImage raw;
        Texture2D tex;
        InputField urlInput;
        Text statusText;
        IntPtr frameBuf;
        int frameBytes;
        float nextFrameTime;
        float nextPollTime;
        bool webFocused;
        bool closing;
        int lastAudioActive = -1;
        string lastLogUrl = null, lastLogTitle = null;
        readonly char[] urlBuf = new char[1024];
        readonly char[] titleBuf = new char[512];

        public static bool IsOpen { get { return inst != null; } }
        public static Action<AudioEngine> OnBuilt;
        public static Action OnStopped;
        public static void CloseIfOpen() { if (inst != null) inst.CloseAndDestroy(); }

        public static void TestLoad(string url)
        {
            try { STWB_LoadURL(url); } catch { }
        }

        public static void TestExecJS(string js)
        {
            try { STWB_ExecJS(js); } catch { }
        }

        public static void Toggle(AudioEngine eng, Transform parent)
        {
            if (inst != null)
            {
                inst.CloseAndDestroy();
                return;
            }
            if (LineInput.IsActive) LineInput.StopIfActive();
            var go = new GameObject("WebBrowserView");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<WebBrowserView>();
            v.engine = eng;
            inst = v;
            v.Open();
        }

        static string BaseDir { get { return Path.Combine(Application.streamingAssetsPath, "webbrowser"); } }
        static string CacheDir { get { return Path.Combine(Application.persistentDataPath, "webcache"); } }

        void Open()
        {
            try
            {
                string baseDir = BaseDir;
                if (!Directory.Exists(baseDir))
                {
                    Debug.LogError("[ST][Web] missing runtime dir: " + baseDir);
                    CloseAndDestroy();
                    return;
                }
                if (!nativeReady)
                {
                    SetDllDirectory(baseDir);
                    IntPtr h = LoadLibrary(Path.Combine(baseDir, "stwebbrowser.dll"));
                    Debug.Log("[ST][Web] LoadLibrary=" + h.ToString("X"));
                    Directory.CreateDirectory(CacheDir);
                    int ok = STWB_Init(baseDir, CacheDir);
                    Debug.Log("[ST][Web] STWB_Init=" + ok);
                    if (ok != 1) { CloseAndDestroy(); return; }
                    nativeReady = true;
                }

                BuildUi();

                frameBytes = ViewW * ViewH * 4;
                frameBuf = Marshal.AllocHGlobal(frameBytes);
                tex = new Texture2D(ViewW, ViewH, TextureFormat.BGRA32, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                raw.texture = tex;
                raw.uvRect = new Rect(0f, 1f, 1f, -1f);

                int created = STWB_Create(HomeUrl, ViewW, ViewH);
                Debug.Log("[ST][Web] STWB_Create=" + created);
                SetupLiveAudio();
            }
            catch (Exception e)
            {
                Debug.LogError("[ST][Web] Open failed: " + e);
                CloseAndDestroy();
            }
        }

        void BuildUi()
        {
            float pxW = RoomBuilder.ScreenWidth * 1000f;
            float pxH = RoomBuilder.ScreenHeight * 1000f;
            canvas = UiKit.WorldCanvas("WebBrowserCanvas",
                new Vector3(0f, RoomBuilder.ScreenCenterY, RoomBuilder.ScreenZ - 0.06f),
                Quaternion.identity, 0.001f, pxW, pxH, transform);
            canvas.sortingOrder = 50;
            var root = (RectTransform)canvas.transform;

            var rawGo = new GameObject("Screen", typeof(RectTransform));
            rawGo.transform.SetParent(root, false);
            var rrt = (RectTransform)rawGo.transform;
            rrt.anchorMin = Vector2.zero; rrt.anchorMax = Vector2.one;
            rrt.offsetMin = Vector2.zero; rrt.offsetMax = Vector2.zero;
            raw = rawGo.AddComponent<RawImage>();
            raw.color = Color.white;
            raw.raycastTarget = true;
            var input = rawGo.AddComponent<WebViewInput>();
            input.view = this;

            // ---- toolbar (top-left)
            var bar = UiKit.Rounded(root, "Bar", 40, 30, pxW - 80, 120, 24, new Color(0.06f, 0.07f, 0.10f, 0.92f));
            bar.raycastTarget = true;
            var broot = (RectTransform)bar.transform;

            UiKit.Button(broot, "Back", "◀", 44, 20, 22, 120, 76, delegate { STWB_Back(); });
            UiKit.Button(broot, "Fwd", "▶", 44, 150, 22, 120, 76, delegate { STWB_Forward(); });
            UiKit.Button(broot, "Reload", "⟳", 44, 280, 22, 120, 76, delegate { STWB_Reload(); });
            UiKit.Button(broot, "Play", "▶︎播放", 36, 410, 22, 180, 76, delegate { ExecPlayPause(); });
            UiKit.Button(broot, "Close", "关闭", 38, pxW - 80 - 170, 22, 150, 76, delegate { CloseAndDestroy(); });

            // URL field
            var urlGo = UiKit.Place(broot, "UrlBg", 610, 24, pxW - 80 - 610 - 190, 72);
            var urlImg = urlGo.gameObject.AddComponent<Image>();
            urlImg.sprite = UiKit.Capsule(12);
            urlImg.type = Image.Type.Sliced;
            urlImg.color = UiKit.TrackBg;
            var utxtGo = new GameObject("Text", typeof(RectTransform));
            utxtGo.transform.SetParent(urlGo, false);
            var urt = (RectTransform)utxtGo.transform;
            urt.anchorMin = Vector2.zero; urt.anchorMax = Vector2.one;
            urt.offsetMin = new Vector2(18f, 6f); urt.offsetMax = new Vector2(-18f, -6f);
            var utxt = utxtGo.AddComponent<Text>();
            utxt.font = UiKit.Font; utxt.fontSize = 40; utxt.color = UiKit.TextMain;
            utxt.alignment = TextAnchor.MiddleLeft; utxt.supportRichText = false;
            urlInput = urlGo.gameObject.AddComponent<InputField>();
            urlInput.textComponent = utxt; urlInput.targetGraphic = urlImg;
            urlInput.lineType = InputField.LineType.SingleLine;
            urlInput.text = HomeUrl;
            urlInput.onEndEdit.AddListener(OnUrlSubmitted);

            statusText = UiKit.Label(broot, "Status", "", 34, 610, 100, pxW - 900, 40, UiKit.TextDim, TextAnchor.MiddleLeft);
            statusText.rectTransform.anchoredPosition = new Vector2(610, 10);
            statusText.rectTransform.sizeDelta = new Vector2(pxW - 1000, 28);
            // status below toolbar (small translucent strip)
            var stBg = UiKit.Rounded(root, "StatusBg", 60, 158, pxW - 120, 46, 12, new Color(0.03f, 0.04f, 0.06f, 0.72f));
            stBg.raycastTarget = false;
            statusText.transform.SetParent(root, false);
            statusText.rectTransform.anchorMin = statusText.rectTransform.anchorMax = new Vector2(0f, 1f);
            statusText.rectTransform.pivot = new Vector2(0f, 1f);
            statusText.rectTransform.anchoredPosition = new Vector2(78, -168);
            statusText.rectTransform.sizeDelta = new Vector2(pxW - 120, 40);
        }

        void OnUrlSubmitted(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            s = s.Trim();
            if (!s.StartsWith("http://") && !s.StartsWith("https://"))
                s = "https://" + s;
            STWB_LoadURL(s);
            webFocused = false;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        void ExecPlayPause()
        {
            STWB_ExecJS("(function(){var v=document.querySelector('video');if(v){if(v.paused){v.play();}else{v.pause();}}})()");
        }

        // ------------------------------------------------------------ live audio
        void SetupLiveAudio()
        {
            if (engine == null) return;
            try
            {
                StreamingPcm.liveClipFactory = MakeLiveClip;
                var chs = ChannelLayout.BuildChannels("stereo", 2);
                engine.BuildVoices(chs.ToArray(), new[] { "live:L", "live:R" }, LiveSamples, null);
                if (OnBuilt != null) { try { OnBuilt(engine); } catch (Exception ex) { Debug.LogWarning("[ST][Web] OnBuilt: " + ex.Message); } }
                engine.normGain = 1f;
                engine.ApplyAllVolumes();
                engine.Play();
                Debug.Log("[ST][Web] live voices built, engine duration=" + engine.duration.ToString("F1") + "s");
            }
            catch (Exception e)
            {
                Debug.LogError("[ST][Web] SetupLiveAudio failed: " + e);
            }
        }

        class LiveChannelState
        {
            public int channel;
            public long cursor = -1;
            public float[] scratch = new float[0];
        }

        static AudioClip MakeLiveClip(int channel)
        {
            var st = new LiveChannelState { channel = channel };
            return AudioClip.Create("st_web_live_" + channel, LiveSamples, 1, 48000, true,
                delegate(float[] data)
                {
                    int n = data.Length;
                    if (st.scratch.Length < n * 2) st.scratch = new float[n * 2];
                    long total = STWB_AudioPos();
                    if (st.cursor < 0 || st.cursor > total)
                        st.cursor = total;
                    int got = 0;
                    try { got = STWB_ReadAudioAt(st.cursor, st.scratch, n); }
                    catch { got = 0; }
                    int ch = st.channel;
                    for (int i = 0; i < n; i++)
                    {
                        if (i < got) data[i] = st.scratch[i * 2 + ch];
                        else data[i] = 0f;
                    }
                    st.cursor += n;
                });
        }

        // ------------------------------------------------------------ frame loop
        void Update()
        {
            if (closing) return;
            try { STWB_Pump(); } catch { }

            if (raw != null && tex != null && frameBuf != IntPtr.Zero && Time.unscaledTime >= nextFrameTime)
            {
                nextFrameTime = Time.unscaledTime + (1f / 30f);
                int w = 0, h = 0;
                int ok = 0;
                try { ok = STWB_GetFrame(frameBuf, frameBytes, out w, out h); } catch { ok = 0; }
                if (ok == 1 && w == ViewW && h == ViewH)
                {
                    tex.LoadRawTextureData(frameBuf, frameBytes);
                    tex.Apply(false);
                }
            }

            if (Time.unscaledTime >= nextPollTime)
            {
                nextPollTime = Time.unscaledTime + 0.35f;
                try
                {
                    STWB_GetURL(urlBuf, urlBuf.Length);
                    STWB_GetTitle(titleBuf, titleBuf.Length);
                    string url = new string(urlBuf, 0, Math.Max(0, Array.IndexOf(urlBuf, '\0') < 0 ? urlBuf.Length : Array.IndexOf(urlBuf, '\0')));
                    string title = new string(titleBuf, 0, Math.Max(0, Array.IndexOf(titleBuf, '\0') < 0 ? titleBuf.Length : Array.IndexOf(titleBuf, '\0')));
                    if (url != lastLogUrl || title != lastLogTitle)
                    {
                        lastLogUrl = url; lastLogTitle = title;
                        Debug.Log("[ST][Web] nav url=" + url + " title=" + title + " loading=" + STWB_IsLoading());
                    }
                    if (urlInput != null && EventSystem.current != null &&
                        EventSystem.current.currentSelectedGameObject != urlInput.gameObject && !urlInput.isFocused)
                    {
                        if (urlInput.text != url) urlInput.text = url;
                    }
                    if (statusText != null)
                    {
                        string st = (STWB_IsLoading() == 1 ? "加载中… " : "") + (title ?? "");
                        int aa = STWB_IsAudioActive();
                        if (aa == 1) st += "    ♪ 音频输出中";
                        statusText.text = st;
                        if (aa != lastAudioActive)
                        {
                            lastAudioActive = aa;
                            int sr, chn; STWB_GetAudioInfo(out sr, out chn);
                            Debug.Log("[ST][Web] audioActive=" + aa + " sr=" + sr + " ch=" + chn + " pos=" + STWB_AudioPos());
                        }
                    }
                }
                catch { }
            }


            // keyboard forwarding to page when the web view has focus
            if (webFocused)
            {
                bool urlFocused = EventSystem.current != null && EventSystem.current.currentSelectedGameObject == (urlInput != null ? urlInput.gameObject : null);
                if (!urlFocused)
                {
                    string s = Input.inputString;
                    if (!string.IsNullOrEmpty(s))
                    {
                        for (int i = 0; i < s.Length; i++)
                        {
                            char c = s[i];
                            if (c == '\b' || c == '\n' || c == '\r') continue;
                            try { STWB_KeyChar(c); } catch { }
                        }
                    }
                    if (Input.GetKeyDown(KeyCode.Backspace)) { try { STWB_KeyVk(8, 0); } catch { } }
                    if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) { try { STWB_KeyVk(13, 0); } catch { } }
                    if (Input.GetKeyDown(KeyCode.Delete)) { try { STWB_KeyVk(46, 0); } catch { } }
                    if (Input.GetKeyDown(KeyCode.LeftArrow)) { try { STWB_KeyVk(37, 0); } catch { } }
                    if (Input.GetKeyDown(KeyCode.RightArrow)) { try { STWB_KeyVk(39, 0); } catch { } }
                    if (Input.GetKeyDown(KeyCode.UpArrow)) { try { STWB_KeyVk(38, 0); } catch { } }
                    if (Input.GetKeyDown(KeyCode.DownArrow)) { try { STWB_KeyVk(40, 0); } catch { } }
                }
            }
        }

        // called by WebViewInput
        public void OnWebPointer(int eventType, Vector2 localPoint, Rect rect, int button, float scrollY)
        {
            // eventType: 0=move, 1=down, 2=up, 3=wheel
            float nx = Mathf.Clamp01((localPoint.x - rect.xMin) / rect.width);
            float ny = 1f - Mathf.Clamp01((localPoint.y - rect.yMin) / rect.height);
            int px = Mathf.Clamp(Mathf.RoundToInt(nx * (ViewW - 1)), 0, ViewW - 1);
            int py = Mathf.Clamp(Mathf.RoundToInt(ny * (ViewH - 1)), 0, ViewH - 1);
            Debug.Log("[ST][Web] ptr type=" + eventType + " local=" + localPoint.x.ToString("F0") + "," + localPoint.y.ToString("F0") + " rect=" + rect.width.ToString("F0") + "x" + rect.height.ToString("F0") + " -> px=" + px + "," + py);
            try
            {
                if (eventType == 0) STWB_MouseMove(px, py, 0);
                else if (eventType == 1)
                {
                    webFocused = true;
                    STWB_Focus(1);
                    STWB_MouseMove(px, py, 0);
                    STWB_MouseClick(px, py, button, 0, 1, 0);
                }
                else if (eventType == 2) STWB_MouseClick(px, py, button, 1, 1, 0);
                else if (eventType == 3) STWB_MouseWheel(px, py, Mathf.RoundToInt(scrollY * 120f), 0);
            }
            catch { }
        }

        // ------------------------------------------------------------ close
        void OnDestroy()
        {
            if (inst == this) inst = null;
            Cleanup();
        }

        void Cleanup()
        {
            if (closing) return;
            closing = true;
            try
            {
                StreamingPcm.liveClipFactory = null;
                if (engine != null)
                {
                    try { engine.Stop(); } catch { }
                    try { engine.ClearVoices(); } catch { }
                }
                if (OnStopped != null) { try { OnStopped(); } catch { } }
                if (nativeReady)
                {
                    try { STWB_Destroy(); } catch { }
                    try { STWB_Shutdown(); } catch { }
                    nativeReady = false;
                }
            }
            catch (Exception e) { Debug.LogWarning("[ST][Web] cleanup: " + e.Message); }
            if (frameBuf != IntPtr.Zero) { try { Marshal.FreeHGlobal(frameBuf); } catch { } frameBuf = IntPtr.Zero; }
            if (tex != null) { try { Destroy(tex); } catch { } tex = null; }
        }

        public void CloseAndDestroy()
        {
            Cleanup();
            if (this != null && gameObject != null) Destroy(gameObject);
        }
    }

    /// <summary>Forwards UI pointer events on the browser RawImage to the native CEF view.</summary>
    public class WebViewInput : MonoBehaviour,
        IPointerDownHandler, IPointerUpHandler, IPointerMoveHandler,
        IDragHandler, IScrollHandler
    {
        public WebBrowserView view;
        bool down;
        int downButton;

        void Send(int type, PointerEventData e)
        {
            if (view == null) return;
            var rt = (RectTransform)transform;
            Camera cam = e.pressEventCamera != null ? e.pressEventCamera : e.enterEventCamera;
            Vector2 lp;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.position, cam, out lp)) return;
            view.OnWebPointer(type, lp, rt.rect, e.button == PointerEventData.InputButton.Right ? 2 : (e.button == PointerEventData.InputButton.Middle ? 1 : 0), e.scrollDelta.y);
        }

        public void OnPointerDown(PointerEventData e)
        {
            down = true;
            downButton = e.button == PointerEventData.InputButton.Right ? 2 : (e.button == PointerEventData.InputButton.Middle ? 1 : 0);
            Send(1, e);
        }

        public void OnPointerUp(PointerEventData e) { down = false; Send(2, e); }
        public void OnPointerMove(PointerEventData e) { Send(0, e); }
        public void OnDrag(PointerEventData e) { if (down) Send(0, e); }
        public void OnScroll(PointerEventData e) { Send(3, e); }
    }
}
