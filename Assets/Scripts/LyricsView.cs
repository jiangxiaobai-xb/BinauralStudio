using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace SpatialTheater
{
    /// <summary>
    /// Lyrics page drawn on the big screen while an audio file is playing.
    /// Look follows NetEase Cloud Music's "half/full screen" lyric view: dark backdrop,
    /// current line big and bright in the middle, neighbouring lines smaller and dim,
    /// smooth vertical scrolling, title top-left, thin progress bar at the bottom.
    ///
    /// Lyric source order: same-name .lrc next to the audio -> embedded tag (ffprobe) ->
    /// online (music.163.com). Everything is cached in memory per track path.
    /// </summary>
    public class LyricsView : MonoBehaviour
    {
        struct Line
        {
            public float t;      // seconds
            public string text;
        }

        public AudioEngine engine;
        public Action<bool> onVisibleChanged;

        Canvas canvas;
        CanvasGroup group;
        Font lyricFont;
        RectTransform root;
        Text titleText, srcText, hintText;
        RectTransform[] slotRt = new RectTransform[5];
        Text[] slotTxt = new Text[5];
        int[] slotIdx = new int[5];
        float[] slotY = new float[5];
        float[] slotScale = new float[5];
        float[] slotAlpha = new float[5];
        RectTransform barFill;
        Text timeLText, timeRText;

        List<Line> lines = new List<Line>();
        int cur = -1;
        string trackPath = "";
        bool trackIsVideo = false;
        string hint = "";
        string title = "";
        int gen = 0;
        float barW = 1f;

        // worker -> main thread handoff
        volatile bool workerDone = false;
        volatile int workerGen = -1;
        volatile List<Line> workerLines = null;
        volatile string workerSrc = "", workerTitle = "", workerHint = "";

        // result cache (path -> parsed lines)
        static readonly Dictionary<string, List<Line>> cacheLines = new Dictionary<string, List<Line>>();
        static readonly Dictionary<string, string> cacheTitle = new Dictionary<string, string>();

        // layout (canvas pixel units, canvas is ScreenWidth*1000 x ScreenHeight*1000, scale 0.001)
        float pxW = 5600f, pxH = 3150f;
        const float SlotGap = 300f;
        const float CurrentFont = 150f;

        public bool Visible { get { return canvas != null && canvas.gameObject.activeSelf; } }

        // ------------------------------------------------------------- construction

        /// <summary>Pick a CJK-capable OS font (LegacyRuntime/Arial has no Chinese glyphs).</summary>
        static Font MakeCjkFont(int size)
        {
            try
            {
                var f = Font.CreateDynamicFontFromOSFont(new string[]
                {
                    "Microsoft YaHei", "微软雅黑", "Microsoft YaHei UI", "SimHei", "黑体",
                    "DengXian", "等线", "Noto Sans CJK SC", "Source Han Sans SC", "PingFang SC", "SimSun"
                }, size);
                if (f != null) return f;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Lyrics] OS CJK font failed: " + e.Message);
            }
            return UiKit.Font;
        }

        public void Build(AudioEngine eng)
        {
            engine = eng;
            pxW = RoomBuilder.ScreenWidth * 1000f;
            pxH = RoomBuilder.ScreenHeight * 1000f;

            lyricFont = MakeCjkFont(72);
            Debug.Log("[ST][Lyrics] cjk font=" + (lyricFont != null ? lyricFont.name : "null") +
                      " dynamic=" + (lyricFont != null && lyricFont.dynamic));
            canvas = UiKit.WorldCanvas("LyricsCanvas",
                new Vector3(0f, RoomBuilder.ScreenCenterY, RoomBuilder.ScreenZ - 0.05f),
                Quaternion.identity, 0.001f, pxW, pxH, transform);
            root = (RectTransform)canvas.transform;
            group = canvas.gameObject.AddComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;

            // opaque dark backdrop (covers the idle placeholder behind it)
            var bgGo = new GameObject("Bg", typeof(RectTransform));
            var bgRt = (RectTransform)bgGo.transform;
            bgRt.SetParent(root, false);
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            var bg = bgGo.AddComponent<Image>();
            bg.color = new Color(0.031f, 0.035f, 0.047f, 1f);   // #08090C
            bg.raycastTarget = false;

            titleText = UiKit.Label(root, "Title", "", 62, 220f, 130f, pxW - 1200f, 100f,
                new Color(1f, 1f, 1f, 0.92f), TextAnchor.MiddleLeft, false, true);
            titleText.font = lyricFont;
            srcText = UiKit.Label(root, "Src", "", 38, pxW - 1220f, 150f, 1000f, 70f,
                new Color(1f, 1f, 1f, 0.32f), TextAnchor.MiddleRight);
            srcText.font = lyricFont;

            // lyric slots: i = 0..4 -> relative offset j = i - 2 (-2 = oldest/upper, +2 = next/lower)
            for (int i = 0; i < 5; i++)
            {
                var go = new GameObject("Line" + i, typeof(RectTransform));
                var rt = (RectTransform)go.transform;
                rt.SetParent(root, false);
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(pxW - 760f, 420f);
                rt.anchoredPosition = Vector2.zero;
                var t = go.AddComponent<Text>();
                t.font = lyricFont;
                t.fontSize = (int)CurrentFont;
                t.fontStyle = FontStyle.Bold;
                t.alignment = TextAnchor.MiddleCenter;
                t.color = new Color(1f, 1f, 1f, 0f);
                t.raycastTarget = false;
                t.supportRichText = false;
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                t.text = "";
                slotRt[i] = rt;
                slotTxt[i] = t;
                slotIdx[i] = -1;
                slotScale[i] = 0.6f;
                slotAlpha[i] = 0f;
            }

            hintText = UiKit.Label(root, "Hint", "", 84, 0f, pxH * 0.5f - 120f, pxW, 240f,
                new Color(1f, 1f, 1f, 0.38f), TextAnchor.MiddleCenter);
            hintText.font = lyricFont;

            // bottom progress bar + times
            barW = pxW - 800f;
            var barBgGo = new GameObject("BarBg", typeof(RectTransform));
            var barBgRt = (RectTransform)barBgGo.transform;
            barBgRt.SetParent(root, false);
            barBgRt.anchorMin = barBgRt.anchorMax = new Vector2(0.5f, 0f);
            barBgRt.pivot = new Vector2(0.5f, 0f);
            barBgRt.sizeDelta = new Vector2(barW, 10f);
            barBgRt.anchoredPosition = new Vector2(0f, 190f);
            var barBg = barBgGo.AddComponent<Image>();
            barBg.sprite = UiKit.Capsule(10);
            barBg.type = Image.Type.Sliced;
            barBg.color = new Color(1f, 1f, 1f, 0.18f);
            barBg.raycastTarget = false;

            var fillGo = new GameObject("Fill", typeof(RectTransform));
            barFill = (RectTransform)fillGo.transform;
            barFill.SetParent(barBgRt, false);
            barFill.anchorMin = Vector2.zero;
            barFill.anchorMax = new Vector2(0f, 1f);
            barFill.pivot = new Vector2(0f, 0.5f);
            barFill.offsetMin = Vector2.zero;
            barFill.offsetMax = Vector2.zero;
            var fill = fillGo.AddComponent<Image>();
            fill.sprite = UiKit.Capsule(10);
            fill.type = Image.Type.Sliced;
            fill.color = new Color(1f, 1f, 1f, 0.78f);
            fill.raycastTarget = false;

            timeLText = UiKit.Label(root, "TimeL", "00:00", 42, 220f, pxH - 330f, 300f, 60f,
                new Color(1f, 1f, 1f, 0.36f), TextAnchor.MiddleLeft);
            timeLText.font = lyricFont;
            timeRText = UiKit.Label(root, "TimeR", "00:00", 42, pxW - 520f, pxH - 330f, 300f, 60f,
                new Color(1f, 1f, 1f, 0.36f), TextAnchor.MiddleRight);
            timeRText.font = lyricFont;

            // v40.4: use a depth-tested UI shader so speakers in front of the screen occlude the lyrics plane
            Shader depthShader = Shader.Find("SpatialTheater/UIDepth");
            if (depthShader != null)
            {
                var uiMat = new Material(depthShader);
                uiMat.name = "LyricsUIDepth";
                foreach (var g in canvas.GetComponentsInChildren<Graphic>(true)) g.material = uiMat;
                Debug.Log("[ST][Lyrics] depth-tested UI material applied (ZTest LEqual)");
            }
            else
            {
                Debug.LogWarning("[ST][Lyrics] SpatialTheater/UIDepth shader not found -> stock UI material (renders over 3D)");
            }

            canvas.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------- public API

        public void SetEnabled(bool on)
        {
            RefreshVisibility();
        }

        public void SetTrack(string path)
        {
            trackPath = path ?? "";
            trackIsVideo = VideoSurface.IsVideoExtension(trackPath);
            lines = new List<Line>();
            cur = -1;
            hint = "";
            title = "";
            for (int i = 0; i < 5; i++) { slotIdx[i] = -1; slotTxt[i].text = ""; slotAlpha[i] = 0f; }
            if (titleText != null) titleText.text = "";
            if (srcText != null) srcText.text = "";
            if (hintText != null) hintText.text = "";
            if (engine != null) engine.SetLyricLine("");

            if (trackIsVideo || string.IsNullOrEmpty(trackPath))
            {
                gen++;
                workerDone = false;
                RefreshVisibility();
                return;
            }

            List<Line> cached;
            lock (cacheLines)
            {
                cacheLines.TryGetValue(trackPath, out cached);
            }
            if (cached != null)
            {
                lines = cached;
                lock (cacheTitle) { string ct; if (cacheTitle.TryGetValue(trackPath, out ct)) title = ct; }
                hint = lines.Count > 0 ? "" : "未找到歌词";
                lastSrc = "";
                workerDone = false;
                gen++;
                RefreshVisibility();
                return;
            }

            hint = "正在搜索歌词…";
            int g = ++gen;
            workerDone = false;
            string p = trackPath;
            Task.Run(delegate { Worker(p, g); });
            RefreshVisibility();
        }

        public void Clear()
        {
            SetTrack("");
        }

        // ------------------------------------------------------------- worker (off main thread)

        void Worker(string path, int g)
        {
            List<Line> ls = null;
            string src = "";
            string titleTry = "";
            string hintTry = "";
            try
            {
                string artist, song;
                GuessMeta(path, out artist, out song);
                titleTry = string.IsNullOrEmpty(artist) ? song : (artist + " - " + song);

                ls = LoadLrcFile(path, out src);
                if (ls == null || ls.Count == 0) { ls = LoadEmbedded(path, out src); if (ls != null && ls.Count == 0) ls = null; }
                if (ls == null)
                {
                    string lyric = NetEaseFetch(song, artist, out src);
                    List<Line> parsed = ParseLrc(lyric);
                    if (parsed != null && parsed.Count > 0) ls = parsed;
                    else if (!string.IsNullOrEmpty(lyric)) hintTry = "在线歌词无时间轴";
                }
                if (ls == null) { hintTry = "未找到歌词（" + song + "）"; src = ""; }
            }
            catch (Exception e)
            {
                ls = null;
                src = "";
                hintTry = "歌词加载失败: " + e.Message;
                Debug.LogWarning("[ST][Lyrics] worker error: " + e);
            }

            if (g != gen) return;
            lock (cacheLines)
            {
                cacheLines[path] = ls ?? new List<Line>();
                cacheTitle[path] = titleTry;
            }
            workerLines = ls;
            workerSrc = src;
            workerTitle = titleTry;
            workerHint = hintTry;
            workerGen = g;
            workerDone = true;
        }

        static void GuessMeta(string path, out string artist, out string song)
        {
            artist = "";
            song = Path.GetFileNameWithoutExtension(path) ?? "";
            song = Regex.Replace(song, @"^\s*\d{1,3}\s*[\.\-_、]\s*", "");
            song = Regex.Replace(song, @"\s+", " ").Trim();

            string dir = Path.GetDirectoryName(path) ?? "";
            string folder = Path.GetFileName(dir) ?? "";
            int dash = folder.IndexOf(" - ", StringComparison.Ordinal);
            if (dash > 0)
            {
                artist = folder.Substring(0, dash).Trim();
            }
            else if (song.Contains(" - "))
            {
                int d2 = song.IndexOf(" - ", StringComparison.Ordinal);
                if (artist.Length == 0)
                {
                    artist = song.Substring(0, d2).Trim();
                    song = song.Substring(d2 + 3).Trim();
                }
            }
        }

        // ------------------------------------------------------------- lyric sources

        static List<Line> LoadLrcFile(string path, out string src)
        {
            src = "";
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
                string baseName = Path.GetFileNameWithoutExtension(path) ?? "";
                string stripped = Regex.Replace(baseName, @"^\s*\d{1,3}\s*[\.\-_、]\s*", "").Trim();

                string[] lrcs = Directory.GetFiles(dir, "*.lrc");
                string best = null;
                foreach (string f in lrcs)
                {
                    string n = Path.GetFileNameWithoutExtension(f) ?? "";
                    if (string.Equals(n, baseName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, stripped, StringComparison.OrdinalIgnoreCase))
                    {
                        best = f;
                        break;
                    }
                }
                if (best == null)
                {
                    // album-level lrc in the same folder with the stripped title inside the name
                    foreach (string f in lrcs)
                    {
                        string n = Path.GetFileNameWithoutExtension(f) ?? "";
                        if (stripped.Length >= 2 && n.IndexOf(stripped, StringComparison.OrdinalIgnoreCase) >= 0) { best = f; break; }
                    }
                }
                if (best == null) return null;
                string text = ReadTextSmart(best);
                List<Line> ls = ParseLrc(text);
                if (ls != null && ls.Count > 0) { src = "LRC 文件"; return ls; }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Lyrics] lrc read failed: " + e.Message);
            }
            return null;
        }

        static List<Line> LoadEmbedded(string path, out string src)
        {
            src = "";
            try
            {
                if (!File.Exists(MediaProbe.FfprobeExe)) return null;
                string stdout, stderr;
                string args = "-v error -show_entries format_tags -of json " + MediaProbe.Quote(path);
                int code = MediaProbe.Run(MediaProbe.FfprobeExe, args, 8000, null, out stdout, out stderr);
                if (code != 0 || string.IsNullOrEmpty(stdout)) return null;
                string lyric = FindTag(stdout, "lyrics");
                if (string.IsNullOrEmpty(lyric)) lyric = FindTag(stdout, "unsyncedlyrics");
                if (string.IsNullOrEmpty(lyric)) lyric = FindTag(stdout, "syncedlyrics");
                if (string.IsNullOrEmpty(lyric)) lyric = FindTag(stdout, "lyric");
                if (string.IsNullOrEmpty(lyric)) return null;
                lyric = UnescapeJson(lyric);
                List<Line> ls = ParseLrc(lyric);
                if (ls != null && ls.Count > 0) { src = "内嵌歌词"; return ls; }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Lyrics] embedded tag read failed: " + e.Message);
            }
            return null;
        }

        static string FindTag(string json, string tagLower)
        {
            // tags object looks like: "tags": { "LYRICS": "...", "title": "..." }
            var m = Regex.Match(json, "\"" + tagLower + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }

        static string UnescapeJson(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char n = s[++i];
                switch (n)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case '"': sb.Append('"'); break;
                    case '/': sb.Append('/'); break;
                    case '\\': sb.Append('\\'); break;
                    case 'u':
                        if (i + 4 < s.Length)
                        {
                            int cp;
                            if (int.TryParse(s.Substring(i + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out cp))
                            {
                                sb.Append((char)cp);
                                i += 4;
                            }
                            else sb.Append('u');
                        }
                        else sb.Append('u');
                        break;
                    default: sb.Append(n); break;
                }
            }
            return sb.ToString();
        }

        static string HttpGet(string url, int timeoutMs, out int status)
        {
            status = 0;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) SpatialTheater/1.0";
                req.Referer = "https://music.163.com/";
                req.Accept = "application/json, text/plain, */*";
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    status = (int)resp.StatusCode;
                    using (var s = resp.GetResponseStream())
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        return r.ReadToEnd();
                }
            }
            catch (WebException we)
            {
                var hw = we.Response as HttpWebResponse;
                if (hw != null)
                {
                    status = (int)hw.StatusCode;
                    try { hw.Close(); } catch { }
                }
                return null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        static string NetEaseFetch(string song, string artist, out string src)
        {
            src = "";
            if (string.IsNullOrEmpty(song)) return null;
            string q = (song + " " + (artist ?? "")).Trim();
            string keyword = Uri.EscapeDataString(q);
            string searchJson = null;
            try
            {
                searchJson = HttpGet("https://music.163.com/api/search/get/web?s=" + keyword + "&type=1&limit=5&offset=0", 6000, out int st1);
                if (string.IsNullOrEmpty(searchJson))
                    searchJson = HttpGet("http://music.163.com/api/search/get/web?s=" + keyword + "&type=1&limit=5&offset=0", 6000, out st1);
                if (string.IsNullOrEmpty(searchJson)) return null;

                var ids = Regex.Matches(searchJson, "\"id\"\\s*:\\s*(\\d+)");
                var names = Regex.Matches(searchJson, "\"name\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                if (ids.Count == 0) return null;

                // pick the first candidate whose name shares characters with the song title (else first)
                int pick = 0;
                for (int i = 0; i < ids.Count && i < names.Count; i++)
                {
                    string nm = UnescapeJson(names[i].Groups[1].Value);
                    if (nm.IndexOf(song, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        song.IndexOf(nm, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        pick = i;
                        break;
                    }
                }
                string id = ids[pick].Groups[1].Value;

                string lyricJson = HttpGet("https://music.163.com/api/song/lyric?id=" + id + "&lv=1&kv=1&tv=-1", 6000, out int st2);
                if (string.IsNullOrEmpty(lyricJson)) return null;
                var m = Regex.Match(lyricJson, "\"lyric\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                if (!m.Success) return null;
                string lrc = UnescapeJson(m.Groups[1].Value);
                if (string.IsNullOrEmpty(lrc)) return null;
                src = "网易云在线";
                return lrc;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Lyrics] online fetch failed: " + e.Message);
                return null;
            }
        }

        static string ReadTextSmart(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
                return Encoding.UTF8.GetString(b, 3, b.Length - 3);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)
                return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            try
            {
                var strict = new UTF8Encoding(false, true);
                return strict.GetString(b);
            }
            catch
            {
                // GBK / GB18030 (very common for Chinese .lrc files).
                // Encoding.GetEncoding(936) throws in Unity's .NET Standard runtime unless the
                // CodePages provider is registered, so go straight to the Windows API.
                string gbk = TryDecodeGbk(b);
                if (gbk != null) return gbk;
                try { return Encoding.GetEncoding(936).GetString(b); }
                catch { return Encoding.GetEncoding("ISO-8859-1").GetString(b); }
            }
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern int MultiByteToWideChar(uint codePage, uint dwFlags, byte[] lpMultiByteStr, int cbMultiByte,
            [Out] char[] lpWideCharStr, int cchWideChar);

        static string TryDecodeGbk(byte[] b)
        {
            try
            {
                int n = MultiByteToWideChar(936, 0, b, b.Length, null, 0);
                if (n <= 0) return null;
                var chars = new char[n];
                int got = MultiByteToWideChar(936, 0, b, b.Length, chars, n);
                if (got <= 0) return null;
                return new string(chars, 0, got);
            }
            catch
            {
                return null;
            }
        }

        static readonly Regex TimeTagRx = new Regex(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]");

        static List<Line> ParseLrc(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            float offset = 0f;
            var offM = Regex.Match(text, @"\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.IgnoreCase);
            if (offM.Success)
            {
                float v;
                if (float.TryParse(offM.Groups[1].Value, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out v))
                    offset = v / 1000f;
            }

            var list = new List<Line>();
            string[] raw = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string rawLine in raw)
            {
                string s = rawLine.Trim();
                if (s.Length == 0) continue;
                if (s.StartsWith("{")) continue;   // NetEase JSON header line ({"t":0,...})

                var ms = TimeTagRx.Matches(s);
                if (ms.Count == 0) continue;
                // lyric text = everything after the last timestamp tag
                int lastEnd = ms[ms.Count - 1].Index + ms[ms.Count - 1].Length;
                string lyric = s.Substring(lastEnd).Trim();
                lyric = lyric.Replace("\\n", " ").Trim();
                if (lyric.Length == 0) continue;   // instrumental gap marker

                foreach (Match m in ms)
                {
                    float mm = float.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    float ss = float.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                    float frac = 0f;
                    if (m.Groups[3].Success)
                    {
                        string f = m.Groups[3].Value;
                        if (f.Length == 1) frac = float.Parse(f, System.Globalization.CultureInfo.InvariantCulture) * 0.1f;
                        else if (f.Length == 2) frac = float.Parse(f, System.Globalization.CultureInfo.InvariantCulture) * 0.01f;
                        else frac = float.Parse(f, System.Globalization.CultureInfo.InvariantCulture) * 0.001f;
                    }
                    float t = mm * 60f + ss + frac - offset;
                    if (t < 0f) t = 0f;
                    list.Add(new Line { t = t, text = lyric });
                }
            }
            if (list.Count == 0) return null;
            list.Sort(delegate (Line a, Line b) { return a.t.CompareTo(b.t); });
            // drop consecutive duplicates (same text repeated at nearly the same time)
            var dedup = new List<Line>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                if (dedup.Count > 0 && dedup[dedup.Count - 1].text == list[i].text &&
                    Mathf.Abs(dedup[dedup.Count - 1].t - list[i].t) < 0.3f) continue;
                dedup.Add(list[i]);
            }
            return dedup;
        }

        // ------------------------------------------------------------- per-frame

        void RefreshVisibility()
        {
            if (canvas == null) return;
            bool on = SettingsStore.Current.showLyrics && !trackIsVideo && !string.IsNullOrEmpty(trackPath) &&
                      (lines.Count > 0 || !string.IsNullOrEmpty(hint));
            if (canvas.gameObject.activeSelf != on)
            {
                canvas.gameObject.SetActive(on);
                if (onVisibleChanged != null) onVisibleChanged(on);
            }
            if (!on) return;

            if (titleText != null) titleText.text = title;
            if (srcText != null) srcText.text = lines.Count > 0 ? lastSrc : "";
            if (hintText != null)
            {
                hintText.text = lines.Count > 0 ? "" : hint;
                hintText.gameObject.SetActive(lines.Count == 0);
            }
        }

        string lastSrc = "";

        void Update()
        {
            if (engine == null || canvas == null) return;

            if (workerDone && workerGen == gen)
            {
                workerDone = false;
                lines = workerLines ?? new List<Line>();
                lastSrc = workerSrc ?? "";
                title = workerTitle ?? "";
                hint = workerHint ?? "";
                cur = -1;
                for (int i = 0; i < 5; i++) { slotIdx[i] = -1; slotTxt[i].text = ""; slotAlpha[i] = 0f; }
                RefreshVisibility();
            }
            else if (workerDone && workerGen != gen)
            {
                workerDone = false;
            }

            // visibility follows settings every frame (cheap)
            bool want = SettingsStore.Current.showLyrics && !trackIsVideo && !string.IsNullOrEmpty(trackPath) &&
                        (lines.Count > 0 || !string.IsNullOrEmpty(hint));
            if (canvas.gameObject.activeSelf != want)
            {
                canvas.gameObject.SetActive(want);
                if (want) RefreshVisibility();
            }
            if (!want) return;

            float dt = Time.unscaledDeltaTime;
            float t = engine.CurrentTime;
            float dur = Mathf.Max(0.01f, engine.duration);

            // find current line (last line with time <= t)
            int idx = -1;
            if (lines.Count > 0)
            {
                int lo = 0, hi = lines.Count - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (lines[mid].t <= t + 0.02f) { idx = mid; lo = mid + 1; }
                    else hi = mid - 1;
                }
            }
            if (idx != cur)
            {
                cur = idx;
                engine.SetLyricLine(cur >= 0 && cur < lines.Count ? lines[cur].text : "");
            }

            // animate slots
            float k = 1f - Mathf.Exp(-12f * Mathf.Clamp(dt, 0f, 0.1f));
            for (int i = 0; i < 5; i++)
            {
                int j = i - 2;
                int want2 = cur + j;
                bool ok = want2 >= 0 && want2 < lines.Count;
                if (ok && slotIdx[i] != want2)
                {
                    slotIdx[i] = want2;
                    slotTxt[i].text = lines[want2].text;
                }
                float targetY = -j * SlotGap;
                float targetScale = j == 0 ? 1.0f : (Mathf.Abs(j) == 1 ? 0.68f : 0.52f);
                float targetAlpha = ok ? (j == 0 ? 0.96f : (Mathf.Abs(j) == 1 ? 0.40f : 0.16f)) : 0f;

                slotY[i] = Mathf.Lerp(slotY[i], targetY, k);
                slotScale[i] = Mathf.Lerp(slotScale[i], targetScale, k);
                slotAlpha[i] = Mathf.Lerp(slotAlpha[i], targetAlpha, k);

                slotRt[i].anchoredPosition = new Vector2(0f, slotY[i]);
                slotRt[i].localScale = Vector3.one * slotScale[i];
                Color c = slotTxt[i].color;
                c.a = slotAlpha[i];
                slotTxt[i].color = c;
                slotTxt[i].fontStyle = (j == 0) ? FontStyle.Bold : FontStyle.Normal;
                slotRt[i].gameObject.SetActive(slotAlpha[i] > 0.005f);
            }

            // progress bar + times
            float p = Mathf.Clamp01(t / dur);
            if (barFill != null)
            {
                barFill.anchorMax = new Vector2(p, 1f);
                barFill.offsetMax = Vector2.zero;
            }
            if (timeLText != null) timeLText.text = FmtTime(t);
            if (timeRText != null) timeRText.text = FmtTime(dur);
        }

        static string FmtTime(float sec)
        {
            if (sec < 0f) sec = 0f;
            int s = (int)sec;
            return (s / 60).ToString("00") + ":" + (s % 60).ToString("00");
        }
    }
}
