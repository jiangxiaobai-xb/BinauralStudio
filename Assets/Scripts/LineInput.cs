using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v41.24 (experimental): virtual sound card / line input (native WASAPI stereo).
    /// Captures a Windows recording endpoint (e.g. "CABLE Output (VB-Audio Virtual Cable)")
    /// with the staudioin plugin as float32 48 kHz stereo and feeds it into the normal
    /// AudioEngine as two live voices (FL/FR), so HRTF / room / EQ / master / A-B all apply.
    /// Typical routing: music app plays to "CABLE Input", we listen to "CABLE Output".
    /// </summary>
    public class LineInput : MonoBehaviour
    {
        public const int SampleRate = 48000;
        const int LiveSamples = SampleRate * 300; // v41.31: shorter virtual loop length (5 min, looped) — 7200 s clips suffer float time precision quirks
        static int liveSession;
        // jitter buffer: read from ~120 ms behind the capture head so WASAPI bursts,
        // the 2 ms poll sleep and Unity/device clock drift never cause underruns (crackle).
        // v42.35 (min latency): total read lag behind the capture head = StartupFrames + play lead.
        // was 1200 ms startup + 200 ms scheduled lead -> now 150 ms + 50 ms. Jitter only shifts the
        // origin and cancels out in RenderBlock; kept as a safety margin below StartupFrames.
        const int JitterFrames = SampleRate * 50 / 1000;
        const int StartupFrames = SampleRate * 700 / 1000;
        // shared playback clock: every live voice (L/R/C, or the 12 upmixed copies) reads the
        // same native frame position for a given played-sample count -> no comb phasing between copies.
        static long liveOrigin;
        static long liveShift;
        static volatile float livePeak;
        static int liveCapCh = 2;
        static bool liveMulti = false;
        public static int CapturedChannels { get { return liveCapCh; } }
        public static bool MultiMode { get { return liveMulti; } }
        public static float Peak { get { return livePeak; } }
        // ---- v42.45: DSP-clock live source (OnAudioFilterRead) ----------------------------------
        // Replaces the Unity streamed-clip path (PCMReaderCallback) which preloads bursts up to
        // ~1 s per voice, forcing a 700 ms+ safety margin. A per-voice OnAudioFilterRead filter
        // pulls the ring buffer at the *current* audio block time instead; all voices of one block
        // share one rendered block (keyed by dspTime) so channels stay sample-aligned.
        public static bool DspLive
        {
            get { return Array.IndexOf(Environment.GetCommandLineArgs(), "-stlinelegacy") < 0; }
        }
        static long dspMarginFrames = SampleRate * 60 / 1000; // read lag behind capture head
        static long dspBlockKey = long.MinValue;
        static int dspBlockN = -1;
        static int dspBlockStride = -1;
        static float[] dspPcm = new float[0];
        static long dspCb, dspHit, dspShort, dspTicks, dspLagFrames;
        static long dspLagMin = long.MaxValue, dspLagMax = long.MinValue;
        // v42.46: continuous read pointer with a gentle PLL. Re-deriving target = pos - margin every
        // block snapped to the capture chunk boundaries (pos advances in bursts) -> repeated/skipped
        // samples each block -> crackle/buzz. Now the pointer advances exactly n samples per block and
        // only slowly tracks (pos - margin) with sub-sample linear interpolation.
        static double dspReadPos;
        static bool dspReadInit;
        static int dspBlockSize;
        public static long DspMarginMs { get { return Interlocked.Read(ref dspMarginFrames) * 1000 / SampleRate; } }
        public static void ResetDspSession()
        {
            Interlocked.Exchange(ref dspMarginFrames, SampleRate * 60 / 1000);
            dspBlockKey = long.MinValue; dspBlockN = -1; dspBlockStride = -1;
            dspReadInit = false; dspReadPos = 0;
            Interlocked.Exchange(ref dspCb, 0); Interlocked.Exchange(ref dspHit, 0);
            Interlocked.Exchange(ref dspShort, 0); Interlocked.Exchange(ref dspTicks, 0);
            Interlocked.Exchange(ref dspLagFrames, 0);
            dspLagMin = long.MaxValue; dspLagMax = long.MinValue;
        }
        static void RenderDspBlock(int n)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int stride = liveMulti ? Mathf.Clamp(liveCapCh, 1, 16) : 2;
            if (dspPcm.Length < n * stride) dspPcm = new float[n * stride];
            if (rawScratch.Length < (n + 1) * stride) rawScratch = new float[(n + 1) * stride];
            long pos = 0; int got = 0; long margin = Interlocked.Read(ref dspMarginFrames);
            double fpos = 0; long start = 0;
            double corr = 0;
            try
            {
                pos = STAI_AudioPos();
                if (!dspReadInit)
                {
                    dspReadPos = Math.Max(0.0, (double)(pos - margin - n));
                    dspReadInit = true;
                }
                // avail = captured frames ahead of the read pointer; target lag = margin + n
                double avail = (double)pos - dspReadPos;
                double err = avail - (margin + n);
                if (avail < n + 240)
                {
                    // genuine underrun risk (pointer almost caught up with the capture head):
                    // grow the margin *then* jump back, so the next blocks have room again.
                    Interlocked.Add(ref dspShort, n);
                    Interlocked.Add(ref dspMarginFrames, n + SampleRate * 20 / 1000);
                    margin = Interlocked.Read(ref dspMarginFrames);
                    dspReadPos = Math.Max(0.0, (double)(pos - margin - n));
                    err = 0;
                }
                else if (err > n * 4)
                {
                    dspReadPos = Math.Max(0.0, (double)(pos - margin - n)); // big mismatch: resync
                    err = 0;
                }
                else
                {
                    // gentle PLL. pos is chunk-quantised (WASAPI packets) so err oscillates; a slow
                    // correction (<= 0.5 sample per block) just keeps the two clocks locked.
                    corr = err * 0.004;
                    if (corr > 0.5) corr = 0.5; else if (corr < -0.5) corr = -0.5;
                }
                fpos = dspReadPos;
                start = (long)System.Math.Floor(fpos);
                if (start < 0) { start = 0; fpos = 0; }
                got = STAI_ReadAudioCh(start, rawScratch, n + 1, stride);
            }
            catch { got = 0; }
            if (got < n)
            {
                Interlocked.Add(ref dspShort, n - got);
                long cur = Interlocked.Read(ref dspMarginFrames);
                if (cur < SampleRate * 2)
                    Interlocked.Add(ref dspMarginFrames, (n - got) + SampleRate * 20 / 1000);
            }
            // advance pointer: n samples + tiny PLL correction (keeps clocks locked, no per-block jumps)
            dspReadPos = fpos + n + corr;
            if (dspReadPos < 0) dspReadPos = 0;
            float g = Mathf.Pow(10f, SettingsStore.Current.lineInputDb / 20f);
            float frac = (float)(fpos - start);
            bool interp = frac > 0.0001f && got >= n + 1;
            for (int i = 0; i < n; i++)
            {
                for (int c = 0; c < stride; c++)
                {
                    float v;
                    if (i < got)
                    {
                        float a = rawScratch[i * stride + c];
                        if (interp)
                        {
                            float b = rawScratch[(i + 1) * stride + c];
                            a = a + (b - a) * frac;
                        }
                        v = SoftLimit(a * g);
                    }
                    else v = 0f;
                    dspPcm[i * stride + c] = v;
                }
            }
            long lag = (long)(pos - dspReadPos + n);
            long lmin = dspLagMin, lmax = dspLagMax;
            if (lag < lmin) lmin = lag;
            if (lag > lmax) lmax = lag;
            dspLagMin = lmin; dspLagMax = lmax;
            Interlocked.Add(ref dspLagFrames, lag);
            Interlocked.Increment(ref dspCb);
            Interlocked.Add(ref dspTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            dspBlockN = n; dspBlockStride = stride; dspBlockSize = n;
        }
        /// <summary>Called from LiveDspSource.OnAudioFilterRead (audio thread, once per voice per block).</summary>
        internal static void FillDspBlock(float[] data, int chOut, int spec)
        {
            int n = data.Length / Mathf.Max(1, chOut);
            long key = 0;
            try { key = (long)Math.Round(AudioSettings.dspTime * (double)SampleRate); } catch { key = 0; }
            if (key == dspBlockKey && dspBlockN == n) Interlocked.Increment(ref dspHit);
            else
            {
                dspBlockKey = key;
                RenderDspBlock(n);
            }
            int stride = dspBlockStride;
            float[] pcm = dspPcm;
            for (int i = 0; i < n; i++)
            {
                float v = 0f;
                if (pcm != null && stride > 0 && i * stride + (stride - 1) < pcm.Length)
                {
                    if (spec < 0)
                        v = 0.5f * (pcm[i * stride] + (stride > 1 ? pcm[i * stride + 1] : pcm[i * stride]));
                    else if (spec < stride) v = pcm[i * stride + spec];
                }
                int o = i * chOut;
                for (int c = 0; c < chOut; c++) data[o + c] = v;
            }
        }
        public static int SpecForPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return 0;
            if (path.StartsWith("live:M")) { int mi; return int.TryParse(path.Substring(6), out mi) ? mi : 0; }
            if (path.EndsWith(":R")) return 1;
            if (path.EndsWith(":C")) return -1;
            return 0;
        }
        public static float GainDb { get { return SettingsStore.Current.lineInputDb; } }
        public static void SetGainDb(float db)
        {
            db = Mathf.Clamp(Mathf.Round(db * 2f) / 2f, -24f, 12f);
            SettingsStore.Current.lineInputDb = db;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][Line] input gain=" + db.ToString("0.0") + " dB");
        }

        const string Dll = "staudioin";
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_Init();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_RefreshDevices();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        static extern int STAI_DeviceName(int index, StringBuilder buf, int bufChars);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_Start(int index);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern void STAI_Stop();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern long STAI_AudioPos();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_ReadAudioAt(long startFrame, float[] dstStereo, int frames);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_ReadAudioCh(long startFrame, float[] dst, int frames, int channels);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_CaptureChannels();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern uint STAI_ChannelMask();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern float STAI_GetRms();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_LastHr();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_IsRunning();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_DeviceRate();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_DeviceChannels();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_NativeMode();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int STAI_BufferMs();

        static LineInput inst;
        static int deviceIndex = -1;
        static int deviceCount = 0;
        static bool nativeOk = true;

        public AudioEngine engine;
        string device = null;
        bool capturing;
        float nextRetry;
        int retryCount;
        Coroutine rebuildCo;

        public static bool IsActive { get { return inst != null; } }
        public static bool HasDevices { get { return EnsureDevices() && deviceCount > 0; } }
        public static Action<AudioEngine> OnBuilt;
        public static Action OnStopped;

        public static string CurrentDeviceName
        {
            get
            {
                if (!EnsureDevices()) return "(未找到输入设备)";
                if (deviceIndex < 0 || deviceIndex >= deviceCount) return "(未找到输入设备)";
                return NameOf(deviceIndex);
            }
        }

        public static float lastRms
        {
            get { try { return nativeOk ? STAI_GetRms() : 0f; } catch { return 0f; } }
        }

        static bool EnsureDevices()
        {
            if (!nativeOk) return false;
            if (deviceCount <= 0)
            {
                try
                {
                    STAI_Init();
                    deviceCount = STAI_RefreshDevices();
                }
                catch (Exception e)
                {
                    nativeOk = false;
                    deviceCount = 0;
                    Debug.LogWarning("[ST][Line] staudioin.dll unavailable: " + e.Message);
                }
            }
            return deviceCount > 0;
        }

        static string NameOf(int idx)
        {
            try
            {
                var sb = new StringBuilder(512);
                STAI_DeviceName(idx, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return "(unknown)"; }
        }

        static readonly string[] WinMaskNames =
        {
            "FL", "FR", "FC", "LFE", "BL", "BR", "FLC", "FRC", "BC", "SL", "SR",
            "TC", "TFL", "TFC", "TFR", "TBL", "TBC", "TBR"
        };
        static readonly string[] FallbackNames =
        {
            "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR",
            "TFL", "TFR", "TBL", "TBR", "FLC", "FRC", "BC"
        };

        static string[] NamesFromMask(uint mask, int count)
        {
            var list = new List<string>();
            if (mask != 0)
            {
                for (int bit = 0; bit < WinMaskNames.Length; bit++)
                    if ((mask & (1u << bit)) != 0) list.Add(WinMaskNames[bit]);
            }
            int i = 0;
            while (list.Count < count)
            {
                string nm = i < FallbackNames.Length ? FallbackNames[i] : ("CH" + (i + 1));
                bool dup = false;
                for (int k = 0; k < list.Count; k++) if (list[k] == nm) { dup = true; break; }
                if (!dup) list.Add(nm);
                i++;
                if (i > 32) break;
            }
            return list.GetRange(0, Mathf.Min(count, list.Count)).ToArray();
        }

        public static void SetMultiMode(bool on)
        {
            SettingsStore.Current.lineInputMulti = on;
            SettingsStore.MarkDirty();
            Debug.Log("[ST][Line] capture mode=" + (on ? "multi" : "stereo"));
            if (inst != null) inst.RebuildAfterGap(deviceIndex);
        }

        static int PickDefaultDevice()
        {
            if (!EnsureDevices()) { deviceIndex = -1; return -1; }
            for (int i = 0; i < deviceCount; i++)
            {
                string n = NameOf(i);
                if (n.IndexOf("CABLE Output", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    deviceIndex = i;
                    return i;
                }
            }
            if (deviceIndex < 0 || deviceIndex >= deviceCount) deviceIndex = 0;
            return deviceIndex;
        }

        public static void Toggle(AudioEngine eng, Transform parent)
        {
            if (inst != null) { inst.StopCapture(true); return; }
            if (eng == null) return;
            if (WebBrowserView.IsOpen) WebBrowserView.CloseIfOpen();
            var go = new GameObject("LineInput");
            if (parent != null) go.transform.SetParent(parent, false);
            var v = go.AddComponent<LineInput>();
            v.engine = eng;
            inst = v;
            int idx = PickDefaultDevice();
            v.StartCapture(idx);
        }

        public static void CycleDevice()
        {
            if (!EnsureDevices()) return;
            deviceIndex = (deviceIndex + 1) % deviceCount;
            if (inst != null) inst.RebuildAfterGap(deviceIndex);
        }

        public static void StopIfActive()
        {
            if (inst != null) inst.StopCapture(true);
        }

        /// <summary>Rebuild live voices with the current settings (e.g. after toggling force-all-channels).</summary>
        public static void Rebuild()
        {
            if (inst == null) return;
            inst.RebuildAfterGap(deviceIndex);
        }

        // v41.29: output/routing switch -> stop, keep ~180 ms of silence so the Windows endpoint
        // can drain and Unity/Steam Audio can reset, then restart (prevents switch click/crackle).
        void RebuildAfterGap(int idx)
        {
            if (rebuildCo != null) StopCoroutine(rebuildCo);
            rebuildCo = StartCoroutine(RebuildRoutine(idx));
        }

        System.Collections.IEnumerator RebuildRoutine(int idx)
        {
            StopNativeAndEngine();
            yield return new WaitForSecondsRealtime(0.18f);
            if (inst != this) yield break;
            StartCapture(idx);
            rebuildCo = null;
        }

        void StartCapture(int idx)
        {
            if (!nativeOk || idx < 0 || idx >= deviceCount)
            {
                Debug.LogWarning("[ST][Line] no recording device");
                StopCapture(true);
                return;
            }
            device = NameOf(idx);
            int hr;
            try { hr = STAI_Start(idx); }
            catch (Exception e)
            {
                Debug.LogError("[ST][Line] STAI_Start exception: " + e.Message);
                StopCapture(true);
                return;
            }
            if (hr != 0)
            {
                Debug.LogError(string.Format("[ST][Line] STAI_Start failed hr=0x{0:X8} dev={1}", hr, device));
                StopCapture(true);
                return;
            }
            capturing = true;
            retryCount = 0;
            StartCoroutine(StartCaptureRoutine(idx));
        }

        // v41.40: wait for the capture buffer BEFORE creating the Unity clips: Unity preloads
        // streamed clips in a tight 4096-frame burst (~0.8 s) at Play(), which used to exhaust
        // the ring and made playback run ahead (permanent underruns / stutter).
        System.Collections.IEnumerator StartCaptureRoutine(int idx)
        {
            bool dspMode = DspLive;
            long waitFrames = dspMode ? SampleRate * 120 / 1000 : StartupFrames;
            float t0 = Time.unscaledTime;
            while (capturing && inst == this && STAI_AudioPos() < waitFrames && Time.unscaledTime - t0 < 4f)
                yield return null;
            if (!capturing || inst != this) yield break;
            long pos = STAI_AudioPos();
            if (dspMode) ResetDspSession();
            liveOrigin = pos - StartupFrames + JitterFrames; // target at played=0: pos - StartupFrames
            liveShift = 0;
            liveSession++;
            int mySession = liveSession;
            try
            {
                StreamingPcm.liveClipFactory = MakeClip;
                int capChNow = 2; uint capMask = 0;
                try { capChNow = STAI_CaptureChannels(); capMask = STAI_ChannelMask(); } catch { }
                liveMulti = SettingsStore.Current.lineInputMulti && capChNow > 2;
                liveCapCh = liveMulti ? Mathf.Clamp(capChNow, 1, 16) : 2;
                List<ChannelInfo> chs;
                string[] paths;
                if (liveMulti)
                {
                    string[] names = NamesFromMask(capMask, liveCapCh);
                    chs = ChannelLayout.BuildChannelsFromNames(names);
                    paths = new string[chs.Count];
                    for (int i = 0; i < chs.Count; i++) paths[i] = "live:M" + i;
                }
                else
                {
                    chs = ChannelLayout.BuildChannels("stereo", 2);
                    paths = new string[] { "live:L", "live:R" };
                    if (SettingsStore.Current.forceAllChannels)
                    {
                        chs = ChannelLayout.BuildChannels("7.1.4", 12);
                        paths = new string[chs.Count];
                        for (int i = 0; i < chs.Count; i++)
                        {
                            string n = chs[i].name;
                            if (n == "FR" || n == "BR" || n == "SR" || n == "TFR" || n == "TBR") paths[i] = "live:R";
                            else if (n == "FC" || n == "LFE") paths[i] = "live:C";
                            else paths[i] = "live:L";
                        }
                    }
                }
                engine.BuildVoices(chs.ToArray(), paths, LiveSamples, null);
                if (OnBuilt != null) { try { OnBuilt(engine); } catch (Exception ex) { Debug.LogWarning("[ST][Line] OnBuilt: " + ex.Message); } }
                engine.normGain = 1f;
                engine.ApplyAllVolumes();
                if (!capturing || inst != this || mySession != liveSession) yield break;
                engine.PlayLive(0.05f);
                int dr = 0, dc = 0, nm = 0, bms = -1;
                try { dr = STAI_DeviceRate(); dc = STAI_DeviceChannels(); nm = STAI_NativeMode(); bms = STAI_BufferMs(); } catch { }
                long latMs = dspMode ? (DspMarginMs + (bms > 0 ? bms : 0))
                                     : (StartupFrames * 1000 / SampleRate + 50 + (bms > 0 ? bms : 0));
                Debug.Log("[ST][Line] started dev=" + device + " voices=" + engine.voices.Count +
                          " fmt=" + dr + "Hz/" + dc + "ch native=" + (nm != 0 ? "yes" : "no(win convert)") +
                          " mode=" + (liveMulti ? ("multi/" + liveCapCh + "ch mask=0x" + capMask.ToString("X")) : "stereo") +
                          (dspMode ? " dspclock=yes" : "") +
                          " latency~" + latMs + "ms+audioBuf");
            }
            catch (Exception e)
            {
                Debug.LogError("[ST][Line] start failed: " + e);
                StopCapture(true);
            }
        }

        void StopNativeAndEngine()
        {
            capturing = false;
            dspBlockKey = long.MinValue; // v42.45: invalidate DSP live block cache
            liveSession++; // invalidate any in-flight PCM callbacks from the old clips
            liveStates.Clear();
            if (nativeOk)
            {
                try { STAI_Stop(); } catch { }
            }
            try { StreamingPcm.liveClipFactory = null; } catch { }
            if (engine != null)
            {
                try { engine.Stop(); } catch { }
                try { engine.ClearVoices(); } catch { }
            }
            if (OnStopped != null) { try { OnStopped(); } catch { } }
        }

        void StopCapture(bool destroy)
        {
            StopNativeAndEngine();
            Debug.Log("[ST][Line] stopped");
            if (destroy)
            {
                if (inst == this) inst = null;
                if (gameObject != null) Destroy(gameObject);
            }
        }

        void OnDestroy()
        {
            if (inst == this) inst = null;
            StopNativeAndEngine();
        }

        // ------------------------------------------------------------ live clip
        class LineChannelState
        {
            public int channel;
            public int session;
            public long played;
            public float[] scratch = new float[0];
            // v42.37 per-clip diagnostics (written from audio callback, read from Update)
            public long lastPlayed;
            public int lastN;
            public long calls;
        }
        static readonly List<LineChannelState> liveStates = new List<LineChannelState>();

        // v41.41: all 12 upmixed voices of the same live source used to read the ring, apply gain
        // and limit independently in every PCM callback (12x work + P/Invoke per audio block).
        // Render each (session, played, n) block ONCE into L/R/C buffers and let every voice copy.
        class BlockCache
        {
            public int session = -1;
            public long played = -1;
            public int n = -1;
            public float[] l = new float[0], r = new float[0], c = new float[0];
            public float[] pcm = new float[0];
        }
        static readonly object blockLock = new object();
        static readonly BlockCache blockCache = new BlockCache();
        static float[] rawScratch = new float[0];
        // v42.36 diagnostics (read from Update, written in audio callback; no logging in callback)
        static long dgCb, dgHit, dgShort, dgTicks;
        static long dgLagFrames, dgLagMin = long.MaxValue, dgLagMax = long.MinValue;
        // v42.41: adaptive read-margin. Unity preloads streamed clips in bursts; in stereo / A-B mode
        // the burst can exceed the fixed Startup margin -> ring underrun -> stutter. On every short read
        // we push the read pointer back (increase liveShift) by the deficit + 50 ms pad, so the
        // margin self-tunes to the actual burst size instead of stuttering forever.
        static long dgBoostFrames;
        const long ShiftPadFrames = SampleRate * 50 / 1000;
        const long ShiftMaxFrames = SampleRate * 3;
        static void RenderBlock(int session, long played, int n)
        {
            if (blockCache.session == session && blockCache.played == played && blockCache.n == n)
            {
                dgCb++; dgHit++;
                return;
            }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int capCh = Mathf.Clamp(liveCapCh, 1, 16);
            int stride = liveMulti ? capCh : 2;
            if (!liveMulti)
            {
                if (blockCache.l.Length < n)
                {
                    blockCache.l = new float[n];
                    blockCache.r = new float[n];
                    blockCache.c = new float[n];
                }
            }
            if (rawScratch.Length < n * stride) rawScratch = new float[n * stride];
            long total = 0; int got = 0; long target = 0;
            try
            {
                total = STAI_AudioPos();
                long origin = Interlocked.Read(ref liveOrigin);
                long shift = Interlocked.Read(ref liveShift);
                target = origin + played - JitterFrames - shift;
                if (target < 0) target = 0;
                got = STAI_ReadAudioCh(target, rawScratch, n, stride);
            }
            catch { got = 0; }
            if (got < n)
            {
                long cur = Interlocked.Read(ref liveShift);
                if (cur < ShiftMaxFrames)
                {
                    long add = (n - got) + ShiftPadFrames;
                    Interlocked.Add(ref liveShift, add);
                    Interlocked.Add(ref dgBoostFrames, add);
                }
            }
            float g = Mathf.Pow(10f, SettingsStore.Current.lineInputDb / 20f);
            float peak = 0f;
            if (liveMulti)
            {
                if (blockCache.pcm.Length < n * capCh) blockCache.pcm = new float[n * capCh];
                float[] P = blockCache.pcm;
                for (int i = 0; i < n; i++)
                {
                    for (int c = 0; c < capCh; c++)
                    {
                        float v = i < got ? SoftLimit(rawScratch[i * capCh + c] * g) : 0f;
                        P[i * capCh + c] = v;
                        float a = Mathf.Abs(v); if (a > peak) peak = a;
                    }
                }
            }
            else
            {
                float[] L = blockCache.l, R = blockCache.r, C = blockCache.c;
                for (int i = 0; i < n; i++)
                {
                    float l = i < got ? rawScratch[i * 2] * g : 0f;
                    float r = i < got ? (capCh > 1 ? rawScratch[i * 2 + 1] * g : l) : 0f;
                    l = SoftLimit(l); r = SoftLimit(r);
                    L[i] = l; R[i] = r;
                    C[i] = SoftLimit(0.5f * (l + r));
                    float a = Mathf.Abs(l); if (a > peak) peak = a;
                    a = Mathf.Abs(r); if (a > peak) peak = a;
                }
            }
            livePeak = Mathf.Max(livePeak * 0.85f, peak);
            dgCb++;
            if (got < n) dgShort += (n - got);
            long lag = total - target; // capture head minus read position (frames)
            dgLagFrames += lag;
            if (lag < dgLagMin) dgLagMin = lag;
            if (lag > dgLagMax) dgLagMax = lag;
            dgTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            blockCache.session = session;
            blockCache.played = played;
            blockCache.n = n;
        }

        static float SoftLimit(float v)
        {
            float a = Mathf.Abs(v);
            if (a > 0.85f)
                v = Mathf.Sign(v) * (0.85f + 0.15f * (1f - Mathf.Exp(-(a - 0.85f) * 6f)));
            return v > 1f ? 1f : (v < -1f ? -1f : v);
        }

        static AudioClip MakeClip(int channel)
        {
            var st = new LineChannelState { channel = channel, scratch = new float[1], session = liveSession };
            liveStates.Add(st);
            var clip = AudioClip.Create("st_line_live_" + channel, LiveSamples, 1, SampleRate, true,
                delegate(float[] data)
                {
                    int n = data.Length;
                    if (st.session != liveSession)
                    {
                        for (int z = 0; z < n; z++) data[z] = 0f;
                        return;
                    }
                    try
                    {
                        lock (blockLock) RenderBlock(st.session, st.played, n);
                    }
                    catch { }
                    if (liveMulti)
                    {
                        int cap = Mathf.Clamp(liveCapCh, 1, 16);
                        float[] P = blockCache.pcm;
                        int ch = st.channel;
                        for (int z = 0; z < n; z++)
                        {
                            int idx = z * cap + ch;
                            data[z] = idx < P.Length && ch < cap ? P[idx] : 0f;
                        }
                    }
                    else
                    {
                        float[] src = st.channel == 0 ? blockCache.l : (st.channel == 1 ? blockCache.r : blockCache.c);
                        if (src.Length >= n) System.Array.Copy(src, 0, data, 0, n);
                        else for (int z = 0; z < n; z++) data[z] = z < src.Length ? src[z] : 0f;
                    }
                    st.played += n;
                    st.lastPlayed = st.played; st.lastN = n; st.calls++;
                });
            return clip;
        }

        float diagT;
        void Update()
        {
            var ls = liveStates;
            if (ls.Count > 0 && diagT + Time.unscaledDeltaTime >= 2f)
            {
                long pmin = long.MaxValue, pmax = long.MinValue, cmin = long.MaxValue, cmax = long.MinValue;
                int n0 = 0; int nDiff = 0; bool firstN = true; int sess = ls[0].session;
                for (int i = 0; i < ls.Count; i++)
                {
                    var s0 = ls[i];
                    if (s0.session != sess) continue;
                    if (s0.lastPlayed < pmin) pmin = s0.lastPlayed;
                    if (s0.lastPlayed > pmax) pmax = s0.lastPlayed;
                    if (s0.calls < cmin) cmin = s0.calls;
                    if (s0.calls > cmax) cmax = s0.calls;
                    if (firstN) { n0 = s0.lastN; firstN = false; }
                    else if (s0.lastN != n0) nDiff++;
                }
                if (pmax >= pmin)
                    Debug.Log(string.Format("[ST][Line] voices n={0} voices={1} calls={2}..{3} spread={4:F0}ms nDiff={5}",
                        n0, ls.Count, cmin, cmax, (pmax - pmin) / 48.0, nDiff));
            }
            if (!capturing) return;
            diagT += Time.unscaledDeltaTime;
            if (diagT >= 2f)
            {
                diagT = 0f;
                long cb = System.Threading.Interlocked.Exchange(ref dgCb, 0);
                long hit = System.Threading.Interlocked.Exchange(ref dgHit, 0);
                long sh = System.Threading.Interlocked.Exchange(ref dgShort, 0);
                long bs = System.Threading.Interlocked.Exchange(ref dgBoostFrames, 0);
                long tk = System.Threading.Interlocked.Exchange(ref dgTicks, 0);
                long lags = System.Threading.Interlocked.Exchange(ref dgLagFrames, 0);
                long lmin = dgLagMin, lmax = dgLagMax; dgLagMin = long.MaxValue; dgLagMax = long.MinValue;
                double freq = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (cb > 0)
                {
                    Debug.Log(string.Format(
                        "[ST][Line] stat cb={0} hit={1} miss={2} short={3}f avgMs={4:F2} lag avg/min/max={5:F0}/{6:F0}/{7:F0}ms shift={8:F0}ms boost={9:F0}ms pos={10}",
                        cb, hit, cb - hit, sh,
                        (tk * freq) / Math.Max(1, (cb - hit)),
                        lags / 48.0 / Math.Max(1, cb - hit), lmin / 48.0, lmax / 48.0,
                        Interlocked.Read(ref liveShift) * 1000.0 / SampleRate, bs * 1000.0 / SampleRate,
                        STAI_AudioPos()));
                }
                if (DspLive)
                {
                    long dcb = Interlocked.Exchange(ref dspCb, 0);
                    long dht = Interlocked.Exchange(ref dspHit, 0);
                    long dsh = Interlocked.Exchange(ref dspShort, 0);
                    long dtk = Interlocked.Exchange(ref dspTicks, 0);
                    long dlg = Interlocked.Exchange(ref dspLagFrames, 0);
                    long dlmin = dspLagMin, dlmax = dspLagMax; dspLagMin = long.MaxValue; dspLagMax = long.MinValue;
                    if (dcb > 0)
                        Debug.Log(string.Format(
                            "[ST][Line] stat dsp blocks={0} n={9} hit={1} short={2}f avgMs={3:F2} margin={4}ms lag avg/min/max={5:F0}/{6:F0}/{7:F0}ms pos={8}",
                            dcb, dht, dsh, (dtk * freq) / Math.Max(1, dcb), DspMarginMs,
                            dlg / 48.0 / Math.Max(1, dcb), dlmin / 48.0, dlmax / 48.0, STAI_AudioPos(), dspBlockSize));
                }
            }
            bool running = true;
            try { running = STAI_IsRunning() != 0; } catch { running = true; }
            if (!running)
            {
                if (Time.unscaledTime >= nextRetry)
                {
                    retryCount++;
                    int hr0 = STAI_LastHrSafe();
                    if (retryCount <= 5)
                    {
                        Debug.LogWarning(string.Format("[ST][Line] capture stopped (hr=0x{0:X8}) -> restart attempt {1}/5", hr0, retryCount));
                        StopNativeAndEngine();
                        nextRetry = Time.unscaledTime + 2f;
                        StartCapture(deviceIndex);
                        return;
                    }
                    Debug.LogError(string.Format("[ST][Line] capture stopped (hr=0x{0:X8}), giving up after {1} retries", hr0, retryCount - 1));
                    StopCapture(true);
                    return;
                }
            }
            else if (retryCount != 0)
            {
                Debug.Log("[ST][Line] capture running again after " + retryCount + " retries");
                retryCount = 0;
            }
        }

        static int STAI_LastHrSafe()
        {
            try { return STAI_LastHr(); } catch { return 0; }
        }
    }

    /// <summary>
    /// v42.45: per-voice DSP live source. Sits at the front of the voice's filter chain (before
    /// ChannelProcessor) and fills the audio buffer from the staudioin ring at the current audio
    /// block time. No streamed clip, no preload bursts, no 700 ms safety margin.
    /// </summary>
    public class LiveDspSource : MonoBehaviour
    {
        public int channel; // 0..15 = capture channel, -1 = center (L+R)/2
        void OnAudioFilterRead(float[] data, int channels)
        {
            LineInput.FillDspBlock(data, channels, channel);
        }
    }
}
