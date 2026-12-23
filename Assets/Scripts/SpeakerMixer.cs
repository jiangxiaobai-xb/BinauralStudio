using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// "Real speaker" output path: instead of binauralizing every virtual speaker with HRTF,
    /// mix the decoded channels onto the physical multi-channel output layout (5.1 / 7.1),
    /// so virtual FL -> real FL, FC -> real centre, LFE -> real subwoofer, etc.
    /// Implements the same DSP chain as ChannelProcessor (12-band EQ, bass management with
    /// one-block LFE latency, +16 dB LFE playback trim, tanh limiter) and the per-channel /
    /// master gains of AudioEngine, then writes a single multi-channel procedural AudioClip.
    /// </summary>
    public class SpeakerMixer : MonoBehaviour
    {
        public AudioEngine engine;
        public bool Active { get; private set; }
        public int OutChannels { get; private set; }

        AudioSource src;
        AudioClip clip;
        int totalSamples;
        bool playing;
        long framePos;                 // absolute clip frame index of the next frame to render
        readonly object gate = new object();

        class MixVoice
        {
            public FileStream fs;
            public byte[] bytes = new byte[8192];
            public BiquadPeaking[] eq = new BiquadPeaking[AudioEngine.EqBandCount];
            public BiquadLowpass lp = new BiquadLowpass();
            public BiquadHighpass hp = new BiquadHighpass();
            public BiquadLowpass lfeLp = new BiquadLowpass();
            public float[] raw;
            public float[] buf;
            public float[] inDelay;   // one-block input delay for LFE alignment
            public int delayN;
        }

        MixVoice[] mv;
        // routing: per output channel: which input voices contribute and at what gain
        int[][] routeVoice;
        float[][] routeGain;
        float[] tapPrev;
        float[] tapCur;
        float[] eqCached = new float[AudioEngine.EqBandCount];
        bool eqInit;
        float lpCached = -1f, hpCached = -1f, lfeLpCached = -1f;
        readonly float[] rms = new float[0];
        float[] rmsLevels = new float[0];

        public static string[] OutputNames(string mode)
        {
            if (mode == "5.1") return new[] { "FL", "FR", "FC", "LFE", "SL", "SR" };
            if (mode == "7.1") return new[] { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR" };
            return null;
        }

        /// <summary>Which speaker layout the current Windows/Unity output device can do natively.
        /// Returns "binaural" when the device is stereo (HRTF path stays active).</summary>
        public static string DetectDeviceMode()
        {
            AudioSpeakerMode sm = AudioSettings.speakerMode;
            if (sm == AudioSpeakerMode.Mode7point1) return "7.1";
            if (sm == AudioSpeakerMode.Mode5point1) return "5.1";
            return "binaural";
        }

        public static string SpeakerModeName()
        {
            return AudioSettings.speakerMode.ToString();
        }

        string[] outNames;

        public float ChannelRms(int i)
        {
            return (rmsLevels != null && i >= 0 && i < rmsLevels.Length) ? rmsLevels[i] : 0f;
        }

        public void Build(AudioEngine eng, string mode)
        {
            engine = eng;
            outNames = OutputNames(mode);
            OutChannels = outNames != null ? outNames.Length : 0;
            if (OutChannels == 0) { Active = false; return; }
            totalSamples = eng.totalSamples;

            int V = eng.voices.Count;
            mv = new MixVoice[V];
            rmsLevels = new float[V];
            for (int i = 0; i < V; i++)
            {
                var m = new MixVoice();
                for (int b = 0; b < AudioEngine.EqBandCount; b++) m.eq[b] = new BiquadPeaking();
                m.lfeLp.Set(StreamingPcm.SampleRate, 120f);
                try
                {
                    string path = eng.voices[i].pcm != null ? eng.voices[i].pcm.path : null;
                    if (!string.IsNullOrEmpty(path))
                        m.fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 64, FileOptions.None);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ST][Out] open failed for " + eng.voices[i].info.name + ": " + e.Message);
                }
                mv[i] = m;
            }
            BuildRoutes();

            src = gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.loop = false;
            src.spatialBlend = 0f;
            src.volume = 1f;
            src.priority = 0;
            src.dopplerLevel = 0f;
            clip = AudioClip.Create("st_speaker_out", totalSamples, OutChannels, StreamingPcm.SampleRate, true, OnRead);
            src.clip = clip;
            Active = true;
            Debug.Log(string.Format("[ST][Out] speaker mixer built: mode={0} outCh={1} [{2}] device={3} voices={4}",
                mode, OutChannels, string.Join(" ", outNames), SpeakerModeName(), V));
        }

        /// <summary>Map every input (virtual) channel to physical output channels.
        /// Exact name first; otherwise standard downmix rules (BL<->SL, height -> surround, etc.).</summary>
        void BuildRoutes()
        {
            int V = engine.voices.Count;
            var lists = new List<KeyValuePair<int, float>>[OutChannels];
            for (int oc = 0; oc < OutChannels; oc++) lists[oc] = new List<KeyValuePair<int, float>>();
            var names = new List<string>();
            for (int i = 0; i < V; i++) names.Add(engine.voices[i].info.name);
            for (int i = 0; i < V; i++)
            {
                string n = names[i];
                var t = TargetsFor(n, outNames);
                for (int k = 0; k < t.Count; k++)
                {
                    int oc = IndexOf(outNames, t[k].Key);
                    if (oc >= 0) lists[oc].Add(new KeyValuePair<int, float>(i, t[k].Value));
                }
            }
            routeVoice = new int[OutChannels][];
            routeGain = new float[OutChannels][];
            for (int oc = 0; oc < OutChannels; oc++)
            {
                routeVoice[oc] = new int[lists[oc].Count];
                routeGain[oc] = new float[lists[oc].Count];
                for (int k = 0; k < lists[oc].Count; k++)
                {
                    routeVoice[oc][k] = lists[oc][k].Key;
                    routeGain[oc][k] = lists[oc][k].Value;
                }
            }
            var sb = new System.Text.StringBuilder();
            for (int oc = 0; oc < OutChannels; oc++)
            {
                sb.Append(outNames[oc]).Append("<-");
                for (int k = 0; k < routeVoice[oc].Length; k++)
                {
                    if (k > 0) sb.Append('+');
                    sb.Append(names[routeVoice[oc][k]]).Append('*').Append(routeGain[oc][k].ToString("0.00"));
                }
                sb.Append(' ');
            }
            Debug.Log("[ST][Out] route: " + sb.ToString().Trim());
        }

        static int IndexOf(string[] arr, string s)
        {
            for (int i = 0; i < arr.Length; i++) if (arr[i] == s) return i;
            return -1;
        }

        static List<KeyValuePair<string, float>> TargetsFor(string name, string[] outNames)
        {
            var res = new List<KeyValuePair<string, float>>();
            if (IndexOf(outNames, name) >= 0)
            {
                res.Add(new KeyValuePair<string, float>(name, 1f));
                return res;
            }
            bool Has(string n) { return IndexOf(outNames, n) >= 0; }
            switch (name)
            {
                case "LFE":
                    break; // physically no subwoofer: drop (bass management still feeds LFE sum when enabled)
                case "FC":
                    if (Has("FL") && Has("FR")) { res.Add(new KeyValuePair<string, float>("FL", 0.7071f)); res.Add(new KeyValuePair<string, float>("FR", 0.7071f)); }
                    break;
                case "SL": if (Has("BL")) res.Add(new KeyValuePair<string, float>("BL", 1f)); break;
                case "SR": if (Has("BR")) res.Add(new KeyValuePair<string, float>("BR", 1f)); break;
                case "BL": if (Has("SL")) res.Add(new KeyValuePair<string, float>("SL", 1f)); else if (Has("FL")) res.Add(new KeyValuePair<string, float>("FL", 0.7071f)); break;
                case "BR": if (Has("SR")) res.Add(new KeyValuePair<string, float>("SR", 1f)); else if (Has("FR")) res.Add(new KeyValuePair<string, float>("FR", 0.7071f)); break;
                case "BC":
                    if (Has("BL") && Has("BR")) { res.Add(new KeyValuePair<string, float>("BL", 0.7071f)); res.Add(new KeyValuePair<string, float>("BR", 0.7071f)); }
                    else if (Has("SL") && Has("SR")) { res.Add(new KeyValuePair<string, float>("SL", 0.7071f)); res.Add(new KeyValuePair<string, float>("SR", 0.7071f)); }
                    break;
                case "FLC": if (Has("FL")) res.Add(new KeyValuePair<string, float>("FL", 1f)); break;
                case "FRC": if (Has("FR")) res.Add(new KeyValuePair<string, float>("FR", 1f)); break;
                case "TFL": case "TBL": case "TSL":
                    if (Has("SL")) res.Add(new KeyValuePair<string, float>("SL", 0.7071f));
                    else if (Has("FL")) res.Add(new KeyValuePair<string, float>("FL", 0.7071f));
                    break;
                case "TFR": case "TBR": case "TSR":
                    if (Has("SR")) res.Add(new KeyValuePair<string, float>("SR", 0.7071f));
                    else if (Has("FR")) res.Add(new KeyValuePair<string, float>("FR", 0.7071f));
                    break;
                case "TFC": case "TBC":
                    if (Has("FC")) res.Add(new KeyValuePair<string, float>("FC", 0.7071f));
                    else if (Has("FL") && Has("FR")) { res.Add(new KeyValuePair<string, float>("FL", 0.5f)); res.Add(new KeyValuePair<string, float>("FR", 0.5f)); }
                    break;
                default:
                    if (Has("FL") && Has("FR")) { res.Add(new KeyValuePair<string, float>("FL", 0.5f)); res.Add(new KeyValuePair<string, float>("FR", 0.5f)); }
                    break;
            }
            return res;
        }

        // ------------------------------------------------------------- transport

        public void PlayAt(float timeSec, double dspTime)
        {
            if (!Active) return;
            lock (gate)
            {
                framePos = (long)Math.Round(Math.Max(0f, timeSec) * StreamingPcm.SampleRate);
                playing = true;
            }
            if (src != null)
            {
                src.Stop();
                src.PlayScheduled(dspTime);
            }
        }

        public void Stop()
        {
            lock (gate) { playing = false; }
            if (src != null) src.Stop();
        }

        public void Close()
        {
            lock (gate) { playing = false; }
            if (src != null) src.Stop();
            if (clip != null) { Destroy(clip); clip = null; }
            if (mv != null)
            {
                for (int i = 0; i < mv.Length; i++)
                {
                    if (mv[i] != null && mv[i].fs != null)
                    {
                        try { mv[i].fs.Dispose(); } catch { }
                        mv[i].fs = null;
                    }
                }
            }
            mv = null;
            Active = false;
        }

        void EnsureSize(ref float[] a, int n)
        {
            if (a == null || a.Length < n) a = new float[n];
        }

        void ReadVoice(MixVoice m, long startContent, int n, float[] dst)
        {
            long s = startContent;
            int outIdx = 0;
            if (s < 0)
            {
                int z = (int)Math.Min((long)n, -s);
                Array.Clear(dst, 0, z);
                outIdx = z;
                s = 0;
            }
            int need = n - outIdx;
            if (need <= 0) return;
            if (s >= totalSamples || m.fs == null)
            {
                Array.Clear(dst, outIdx, need);
                return;
            }
            int avail = (int)Math.Min((long)need, (long)totalSamples - s);
            int gotFrames = 0;
            if (avail > 0)
            {
                try
                {
                    m.fs.Seek(s * 4L, SeekOrigin.Begin);
                    if (m.bytes.Length < avail * 4) m.bytes = new byte[avail * 4];
                    int want = avail * 4, got = 0;
                    while (got < want)
                    {
                        int r = m.fs.Read(m.bytes, got, want - got);
                        if (r <= 0) break;
                        got += r;
                    }
                    gotFrames = got / 4;
                    for (int i = 0; i < gotFrames; i++) dst[outIdx + i] = BitConverter.ToSingle(m.bytes, i * 4);
                }
                catch (Exception)
                {
                    gotFrames = 0;
                }
            }
            if (gotFrames < need) Array.Clear(dst, outIdx + gotFrames, need - gotFrames);
        }

        // ------------------------------------------------------ audio-thread mixer

        void OnRead(float[] data)
        {
            int nch = OutChannels;
            if (nch <= 0) return;
            int n = data.Length / nch;
            Array.Clear(data, 0, data.Length);
            if (engine == null || mv == null) return;

            lock (gate)
            {
                if (!playing) return;
                long pos = framePos;
                if (pos >= totalSamples) { framePos = totalSamples; return; }

                var voices = engine.voices;
                int V = voices.Count;
                if (mv.Length < V) return;

                // ---- parameter snapshot
                float[] eqG = engine.eqGainsDb;
                bool eqChanged = !eqInit;
                if (eqG != null && eqG.Length >= AudioEngine.EqBandCount)
                {
                    for (int b = 0; b < AudioEngine.EqBandCount; b++)
                        if (eqCached[b] != eqG[b]) { eqChanged = true; break; }
                }
                if (eqG == null || eqG.Length < AudioEngine.EqBandCount) eqG = null;
                if (eqChanged && eqG != null)
                {
                    eqInit = true;
                    for (int b = 0; b < AudioEngine.EqBandCount; b++) eqCached[b] = eqG[b];
                    for (int i = 0; i < V; i++)
                        for (int b = 0; b < AudioEngine.EqBandCount; b++)
                            mv[i].eq[b].Set(StreamingPcm.SampleRate, AudioEngine.EqBands[b], 1.4f, eqG[b]);
                }

                bool bassOn = engine.BassActive;
                bool route = bassOn || engine.allChBassRouting;
                float fc = engine.bassCrossover;
                if (route && Mathf.Abs(fc - lpCached) > 0.01f)
                {
                    lpCached = fc;
                    hpCached = fc;
                    for (int i = 0; i < V; i++)
                    {
                        mv[i].lp.Set(StreamingPcm.SampleRate, fc);
                        mv[i].hp.Set(StreamingPcm.SampleRate, fc);
                    }
                }
                int tapped = 0;
                for (int i = 0; i < V; i++) if (!voices[i].info.isLfe) tapped++;
                float sumGain = tapped > 0 ? Mathf.Min(1f, 1.5f / tapped) : 0f;
                float trim = engine.bassLfeTrim;

                EnsureSize(ref tapPrev, n);
                EnsureSize(ref tapCur, n);
                Array.Clear(tapCur, 0, n);
                // if block size changed from last block, stale tapPrev would be misaligned -> drop it
                if (lastBlockN != n) { Array.Clear(tapPrev, 0, n); lastBlockN = n; }

                bool eqOn = false;
                if (eqG != null)
                    for (int b = 0; b < AudioEngine.EqBandCount; b++) if (Mathf.Abs(eqG[b]) > 0.01f) { eqOn = true; break; }

                // ---- per-voice DSP
                for (int i = 0; i < V; i++)
                {
                    var v = voices[i];
                    var m = mv[i];
                    EnsureSize(ref m.raw, n);
                    EnsureSize(ref m.buf, n);
                    ReadVoice(m, pos - v.appliedDelaySamples, n, m.raw);
                    // uniform one-block input delay: LFE's own track then lines up with the
                    // previous-block bass sum (same scheme as ChannelProcessor in binaural mode)
                    if (m.delayN != n || m.inDelay == null || m.inDelay.Length < n)
                    {
                        m.inDelay = new float[n];
                        m.delayN = n;
                    }
                    for (int f = 0; f < n; f++)
                    {
                        float xd = m.inDelay[f];
                        m.inDelay[f] = m.raw[f];
                        m.raw[f] = xd;
                    }

                    bool isLfe = v.info.isLfe;
                    float g = v.muted ? 0f : AudioEngine.DbToGain(v.db);
                    float[] raw = m.raw, buf = m.buf;

                    for (int f = 0; f < n; f++)
                    {
                        float x = raw[f];
                        if (isLfe) x = m.lfeLp.Process(x);
                        if (eqOn)
                            for (int b = 0; b < AudioEngine.EqBandCount; b++)
                                if (eqG[b] != 0f) x = m.eq[b].Process(x);
                        float y;
                        if (route)
                        {
                            if (isLfe)
                            {
                                float a = tapPrev[f] * sumGain;
                                y = (float)Math.Tanh((x + a) * trim);
                            }
                            else
                            {
                                float low = m.lp.Process(x);
                                tapCur[f] += low;
                                y = m.hp.Process(x);
                            }
                        }
                        else
                        {
                            y = x;
                        }
                        buf[f] = y * g;
                    }
                }

                // ---- route to physical output channels + master gain
                float master = engine.MasterGain;
                if (route)
                {
                    // LFE voices were already written with tapPrev (previous block); current block's
                    // tapCur becomes tapPrev for the next block -> one audio block of LFE latency.
                }
                for (int f = 0; f < n; f++)
                {
                    int o = f * nch;
                    for (int oc = 0; oc < OutChannels; oc++)
                    {
                        int[] rv = routeVoice[oc];
                        float[] rg = routeGain[oc];
                        float s = 0f;
                        for (int k = 0; k < rv.Length; k++)
                        {
                            float[] b = mv[rv[k]].buf;
                            if (b != null && f < b.Length) s += b[f] * rg[k];
                        }
                        s *= master;
                        if (s > 1f) s = 1f; else if (s < -1f) s = -1f;
                        data[o + oc] = s;
                    }
                }

                // ---- level meters (smoothed ~400 ms)
                double alpha = 1.0 - Math.Exp(-n / (StreamingPcm.SampleRate * 0.40));
                for (int i = 0; i < V; i++)
                {
                    float[] b = mv[i].buf;
                    double sum = 0;
                    for (int f = 0; f < n && f < b.Length; f++) sum += b[f] * b[f];
                    double ms = sum / Math.Max(1, n);
                    double prev = rmsLevels[i];
                    double cur = prev * prev; // stored as RMS -> convert back
                    double sm = cur <= 0.0 ? ms : cur + alpha * (ms - cur);
                    rmsLevels[i] = (float)Math.Sqrt(Math.Max(0.0, sm));
                }

                if (route)
                {
                    var t = tapPrev; tapPrev = tapCur; tapCur = t; // tapCur (current) becomes prev for next block
                }
                framePos = pos + n;
            }
        }

        int lastBlockN = -1;
    }
}
