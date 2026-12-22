using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// Multi-channel synchronous playback: one AudioSource (HRTF spatialized) per speaker,
    /// all started with a single PlayScheduled(dspTime + lead).
    /// v2: disk-streamed AudioClips (memory flat for long movies), per-channel dB gain + mute,
    /// per-channel distance/time-alignment delay, bass management (80 Hz crossover into LFE).
    /// </summary>
    public class AudioEngine : MonoBehaviour
    {
        public enum State { Idle, Loading, Ready, Playing, Paused }

        public const float DbMinChannel = -12f;
        public const float DbMaxChannel = 6f;
        // LFE feeds a subwoofer; allow a much hotter ceiling so small speakers can still be
        // pushed when the user cranks the LFE channel.
        public const float DbMaxLfe = 30f;
        public const float DbMinLfe = -25f;
        public static float MaxDbFor(bool isLfe) { return isLfe ? DbMaxLfe : DbMaxChannel; }
        public static float MinDbFor(bool isLfe) { return isLfe ? DbMinLfe : DbMinChannel; }
        public const float DbMinMaster = -40f;
        public const float DbMaxMaster = 0f;

        public class Voice
        {
            public int index;
            public ChannelInfo info;
            public GameObject go;
            public AudioSource src;
            public StreamingPcm pcm;
            public ChannelProcessor proc;
            public SteamAudio.SteamAudioSource sa; // Steam Audio source (null for LFE)
            public float db = 0f;             // -12..+6 dB, 0 = unity
            public bool muted = false;
            public float autoDelayMs = 0f;    // geometric alignment to the reference listener
            public float userDelayMs = 0f;    // +-100 ms trim
            public float appliedDelayMs = 0f; // auto + trim + common shift (always >= 0)
            public int appliedDelaySamples = 0;
            public Vector3 scaledPos;         // world position from layout * rangeScale
        }

        public readonly List<Voice> voices = new List<Voice>();
        public float masterDb = -6f;          // -40..0 dB
        public bool masterMuted = false;
        public bool bassEnabled = false;
        public bool allChBassRouting = false; // force-all upmix: HPF satellites + send lows to LFE
        public bool followCamera = false;     // speakers move rigidly with the camera (relative field)
        bool followApplied = false;
        public float bassCrossover = 80f;
        // LFE playback trim (cinema standard is +10 dB; we use +16 dB because low frequencies
        // need extra SPL to be perceived equal-loudness on small speakers / headphones).
        // Applied to the whole LFE output (own LFE track + bass-management sum).
        public float bassLfeTrim = 6.30957344f; // +16 dB

        // 12-band full-range EQ (20 Hz .. 16 kHz), -12..+12 dB each
        public const int EqBandCount = 12;
        public static readonly float[] EqBands = { 20f, 31.5f, 63f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 12000f, 16000f };
        public float[] eqGainsDb = new float[EqBandCount];

        public float EqGain(int band) { return (eqGainsDb != null && band >= 0 && band < eqGainsDb.Length) ? eqGainsDb[band] : 0f; }

        public void SetEqGain(int band, float db)
        {
            if (eqGainsDb == null || eqGainsDb.Length < EqBandCount) eqGainsDb = new float[EqBandCount];
            if (band < 0 || band >= EqBandCount) return;
            db = Mathf.Clamp(db, -12f, 12f);
            if (Mathf.Abs(eqGainsDb[band] - db) < 0.001f) return;
            eqGainsDb[band] = db;
            SettingsData st = SettingsStore.Current;
            if (st.eqGainsDb == null || st.eqGainsDb.Length != EqBandCount) st.eqGainsDb = new float[EqBandCount];
            st.eqGainsDb[band] = db;
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][EQ] band {0} ({1}Hz) -> {2:+0.0;-0.0;0} dB | all=[{3}]",
                band + 1, EqBands[band], db, EqSummary()));
        }

        string EqSummary()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < EqBandCount; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(eqGainsDb[i].ToString("+0.0;-0.0;0"));
            }
            return sb.ToString();
        }

        // current lyric line (pushed by LyricsView; handy for logs / external displays)
        public string lyricLine = "";
        public void SetLyricLine(string s)
        {
            if (s == null) s = "";
            if (lyricLine == s) return;
            lyricLine = s;
            Debug.Log("[ST][Lyrics] line: " + s);
        }
        // Steam Audio reflections ("reverb") mix applied to every non-LFE spatialized channel.
        public float reverbMix = 0.45f;
        public const float ReverbMin = 0f;
        public const float ReverbMax = 1f;
        // "距离感 / 空间范围" slider: scales every speaker's acoustic position relative to the
        // reference listener (0.4x = tight/near stage, 1.0x = room layout, 1.6x = wide/far stage).
        public float rangeScale = 1f;
        public const float RangeMin = 0.4f;
        public const float RangeMax = 1.6f;
        // real-speaker output path ("5.1" / "7.1"): channels are mapped 1:1 onto the physical
        // output device instead of being binauralized with HRTF.
        public static AudioEngine Instance;
        public SpeakerMixer mixer;
        public string outputModeNote = "";
        public string activeOutputMode = "binaural";
        public bool SpeakerModeActive { get { return mixer != null && mixer.Active; } }
        public BassAccumulator bassAcc = new BassAccumulator();
        public int bassEpoch = 0;
        public float duration = 0f;
        public int totalSamples = 0;
        public string fileName = "";
        public State state = State.Idle;
        public float playhead = 0f;      // valid when Idle/Ready/Paused
        public bool finished = false;

        public static readonly Vector3 ListenerReference = new Vector3(0f, 1.6f, 0f);

        double scheduledDsp = 0;
        float playStartTime = 0f;
        float driftCheckTimer = 0f;
        int driftEvents = 0;

        public int ChannelCount { get { return voices.Count; } }
        public bool HasMedia { get { return voices.Count > 0; } }
        public bool HasLfe
        {
            get { for (int i = 0; i < voices.Count; i++) if (voices[i].info.isLfe) return true; return false; }
        }
        public bool BassActive { get { return bassEnabled && HasLfe; } }

        public float CurrentTime
        {
            get
            {
                if (voices.Count == 0) return 0f;
                if (state == State.Playing)
                {
                    double now = AudioSettings.dspTime;
                    if (now < scheduledDsp) return Mathf.Clamp(playStartTime, 0f, duration);
                    return Mathf.Clamp(playStartTime + (float)(now - scheduledDsp), 0f, duration);
                }
                return playhead;
            }
        }

        public static float DbToGain(float db)
        {
            return Mathf.Pow(10f, db / 20f);
        }

        public float normGain = 1f;
        public string trackMeta = "";
        public float MasterGain { get { return masterMuted ? 0f : DbToGain(masterDb) * normGain; } }

        public float ChannelGain(int i)
        {
            if (i < 0 || i >= voices.Count) return 0f;
            return voices[i].muted ? 0f : DbToGain(voices[i].db);
        }

        public float EffectiveGain(int i)
        {
            return MasterGain * ChannelGain(i);
        }

        // ---------------------------------------------------------------- build

        public void ClearVoices()
        {
            if (Instance == this) Instance = null;
            if (mixer != null)
            {
                mixer.Close();
                if (mixer.gameObject != null) Destroy(mixer.gameObject);
                mixer = null;
            }
            foreach (var v in voices)
            {
                if (v.pcm != null) v.pcm.Close();
                if (v.go != null) Destroy(v.go);
            }
            voices.Clear();
        }

        /// <summary>Create streamed clips + AudioSources + processors. Settings are applied per channel.</summary>
        public void BuildVoices(ChannelInfo[] channels, string[] pcmPaths, int samples)
        {
            Instance = this;
            ClearVoices();
            totalSamples = samples;
            duration = samples / (float)Decoder.SampleRate;

            int n = channels.Length;
            SettingsStore.EnsureChannels(n);
            SettingsData st = SettingsStore.Current;
            rangeScale = Mathf.Clamp(st.rangeScale, RangeMin, RangeMax);
            allChBassRouting = st.forceAllChannels;
            followCamera = st.speakerFollowCamera;
            reverbMix = Mathf.Clamp01(st.reverbMix);

            // ---- output routing: binaural (HRTF) or real multi-channel speaker layout
            string req = string.IsNullOrEmpty(st.outputMode) ? "binaural" : st.outputMode;
            string deviceMode = SpeakerMixer.DetectDeviceMode();
            string eff = "binaural";
            outputModeNote = "";
            if (req == "5.1" || req == "7.1")
            {
                if (TheaterBootstrap.forceOutput)
                {
                    eff = req;
                    Debug.LogWarning("[ST][Out] FORCED " + req + " despite device " + SpeakerMixer.SpeakerModeName() + " (debug)");
                }
                else if (req == "5.1" && deviceMode == "5.1") eff = "5.1";
                else if (req == "7.1" && deviceMode == "7.1") eff = "7.1";
                else
                {
                    outputModeNote = "device=" + SpeakerMixer.SpeakerModeName() + " cannot do " + req;
                    Debug.LogWarning("[ST][Out] requested " + req + " but output device is " + SpeakerMixer.SpeakerModeName() + " -> fallback to binaural");
                }
            }
            activeOutputMode = eff;
            string outputRoute = eff;

            var dist = new float[n];
            float maxDist = 0.001f;
            for (int i = 0; i < n; i++)
            {
                dist[i] = Vector3.Distance(channels[i].position, ListenerReference);
                if (dist[i] > maxDist) maxDist = dist[i];
            }

            for (int i = 0; i < n; i++)
            {
                ChannelInfo ci = channels[i];
                var v = new Voice
                {
                    index = i,
                    info = ci,
                    autoDelayMs = (maxDist - dist[i]) / 343f * 1000f,
                    db = Mathf.Clamp(st.channelDb[i], MinDbFor(ci.isLfe), MaxDbFor(ci.isLfe)),
                    muted = st.channelMute[i],
                    userDelayMs = Mathf.Clamp(st.channelDelayMs[i], -100f, 100f),
                    pcm = new StreamingPcm(pcmPaths[i], samples, 0),
                };
                voices.Add(v);
                Debug.Log(string.Format(
                    "[ST][Delay] ch{0} {1} pos=({2:F2},{3:F2},{4:F2}) dist={5:F2}m autoDelay={6:F2}ms trim={7:F1}ms",
                    i, ci.name, ci.position.x, ci.position.y, ci.position.z, dist[i], v.autoDelayMs, v.userDelayMs));
            }
            RecomputeDelays(true);

            for (int i = 0; i < n; i++)
            {
                Voice v = voices[i];
                ChannelInfo ci = v.info;

                var go = new GameObject("Speaker_" + ci.name + "_" + i);
                go.transform.SetParent(transform, false);
                go.transform.position = ci.position;
                v.go = go;

                if (eff != "binaural")
                {
                    // real speaker mode: all rendering happens in SpeakerMixer; the voice only
                    // keeps its metadata + visual box.
                    continue;
                }

                AudioClip clip = v.pcm.CreateClip();
                var src = go.AddComponent<AudioSource>();
                src.clip = clip;
                src.playOnAwake = false;
                src.loop = false;
                src.dopplerLevel = 0f;
                src.rolloffMode = AudioRolloffMode.Linear;
                src.minDistance = 0.5f;
                src.maxDistance = 40f;
                src.spread = 0f;
                src.priority = 0;
                src.reverbZoneMix = 0f;
                if (ci.isLfe)
                {
                    // LFE: non-positional, low-passed 2D channel
                    src.spatialBlend = 0f;
                    src.spatialize = false;
                    var lp = go.AddComponent<AudioLowPassFilter>();
                    lp.cutoffFrequency = 120f;
                    lp.lowpassResonanceQ = 1f;
                }
                else
                {
                    src.spatialBlend = 1f;
                    src.spatialize = true;
                    // Steam Audio binaural spatializer (HRTF) + realtime room reflections.
                    // (Unity's built-in "MS HRTF Spatializer" plugin DLL is not shipped with this editor install.)
                    try
                    {
                        var sa = go.AddComponent<SteamAudio.SteamAudioSource>();
                        sa.directBinaural = true;
                        sa.interpolation = SteamAudio.HRTFInterpolation.Bilinear;
                        sa.distanceAttenuation = true;
                        sa.distanceAttenuationInput = SteamAudio.DistanceAttenuationInput.CurveDriven;
                        sa.directMixLevel = 1f;
                        sa.reflections = true;
                        sa.reflectionsType = SteamAudio.ReflectionsType.Realtime;
                        sa.useDistanceCurveForReflections = true;
                        sa.applyHRTFToReflections = true;
                        sa.reflectionsMixLevel = reverbMix;
                        v.sa = sa;
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[ST][Audio] SteamAudioSource unavailable for " + ci.name + ": " + e.Message);
                    }
                }
                src.volume = 1f;

                v.go = go;
                v.src = src;

                var proc = go.AddComponent<ChannelProcessor>();
                proc.engine = this;
                proc.index = i;
                proc.isLfe = ci.isLfe;
                v.proc = proc;
                ApplyVolume(v);
            }

            bassAcc.SampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : StreamingPcm.SampleRate;
            // apply persisted "distance feel" (range) scaling
            ApplyRangeScale(false);
            ApplyReverb(true);
            if (eff != "binaural")
            {
                try
                {
                    var mgo = new GameObject("SpeakerMixer");
                    mgo.transform.SetParent(transform, false);
                    mixer = mgo.AddComponent<SpeakerMixer>();
                    mixer.Build(this, eff);
                    if (!mixer.Active)
                    {
                        Debug.LogWarning("[ST][Out] SpeakerMixer failed to activate -> binaural");
                        mixer = null;
                        activeOutputMode = "binaural";
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ST][Out] SpeakerMixer build failed -> binaural: " + e.Message);
                    mixer = null;
                    activeOutputMode = "binaural";
                }
            }
            state = State.Ready;
            playhead = 0f;
            finished = false;

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < n; i++)
            {
                var v = voices[i];
                sb.Append(v.info.name).Append(':')
                  .Append(v.db.ToString("0.0")).Append("dB")
                  .Append(v.muted ? ",MUTE" : "")
                  .Append(",gain=").Append(DbToGain(v.db).ToString("0.000"))
                  .Append(",delay=").Append(v.appliedDelayMs.ToString("0.0")).Append("ms  ");
            }
            Debug.Log(string.Format("[ST][Mix] masterDb={0:0.0} gain={1:0.000} bass={2} crossover={3:0}Hz lfe={4} out={5} | {6}",
                masterDb, MasterGain, bassEnabled ? "ON" : "OFF", bassCrossover, HasLfe, activeOutputMode, sb.ToString()));
        }

        /// <summary>Set the Steam Audio reflections mix (0..1) on every non-LFE vocal channel.</summary>
        public void SetReverbMix(float v, bool log = true)
        {
            v = Mathf.Clamp01(v);
            reverbMix = v;
            SettingsStore.Current.reverbMix = v;
            SettingsStore.MarkDirty();
            ApplyReverb(log);
        }

        /// <summary>Push the current reverbMix to all SteamAudioSource components (keeps reflections=true).</summary>
        public void ApplyReverb(bool log)
        {
            int applied = 0;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < voices.Count; i++)
            {
                Voice vv = voices[i];
                if (vv.info.isLfe) continue;
                if (vv.sa != null)
                {
                    vv.sa.reflections = true;
                    vv.sa.reflectionsMixLevel = reverbMix;
                    applied++;
                    if (log)
                    {
                        if (sb.Length > 0) sb.Append(' ');
                        sb.Append(vv.info.name).Append('=').Append(vv.sa.reflectionsMixLevel.ToString("0.00"));
                    }
                }
                else if (log)
                {
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(vv.info.name).Append("=n/a");
                }
            }
            if (log)
                Debug.Log(string.Format("[ST][Reverb] mix={0:0.00} ({1}%) reflections=true channels={2} [{3}]",
                    reverbMix, Mathf.RoundToInt(reverbMix * 100f), applied, sb.ToString()));
        }

        /// <summary>(Re)compute per-channel delay samples from auto distance + user trim.</summary>
        public void RecomputeDelays(bool log)
        {
            int n = voices.Count;
            if (n == 0) return;
            float minRaw = 0f;
            for (int i = 0; i < n; i++)
            {
                float raw = voices[i].autoDelayMs + voices[i].userDelayMs;
                if (raw < minRaw) minRaw = raw;
            }
            float shift = -minRaw; // common shift so no channel needs negative delay
            for (int i = 0; i < n; i++)
            {
                Voice v = voices[i];
                float total = v.autoDelayMs + v.userDelayMs + shift;
                if (total < 0f) total = 0f;
                int s = Mathf.RoundToInt(total * StreamingPcm.SampleRate / 1000f);
                v.appliedDelayMs = total;
                v.appliedDelaySamples = s;
                if (v.pcm != null) v.pcm.delaySamples = s;
                if (log)
                    Debug.Log(string.Format("[ST][Delay] applied ch{0} {1} auto={2:F2}ms trim={3:F1}ms shift={4:F2}ms -> {5:F2}ms ({6} samples)",
                        i, v.info.name, v.autoDelayMs, v.userDelayMs, shift, total, s));
            }
        }

        public void ApplyVolume(Voice v)
        {
            if (v == null || v.src == null) return;
            v.src.volume = EffectiveGain(v.index);
        }

        public void ApplyAllVolumes()
        {
            foreach (var v in voices) ApplyVolume(v);
        }

        // ---------------------------------------------------------- gain control (dB)

        public void SetChannelDb(int i, float db)
        {
            if (i < 0 || i >= voices.Count) return;
            db = Mathf.Clamp(db, MinDbFor(voices[i].info.isLfe), MaxDbFor(voices[i].info.isLfe));
            voices[i].db = db;
            SettingsData st = SettingsStore.Current;
            if (i < st.channelDb.Length) st.channelDb[i] = db;
            ApplyVolume(voices[i]);
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][Mix] channel {0}({1}) db={2:0.0} gain={3:0.000} AudioSource.volume={4:0.000}",
                i, voices[i].info.name, db, DbToGain(db), voices[i].src != null ? voices[i].src.volume : -1f));
        }

        public void SetChannelMuted(int i, bool muted)
        {
            if (i < 0 || i >= voices.Count) return;
            voices[i].muted = muted;
            SettingsData st = SettingsStore.Current;
            if (i < st.channelMute.Length) st.channelMute[i] = muted;
            ApplyVolume(voices[i]);
            SettingsStore.MarkDirty();
        }

        public void SetChannelDelayMs(int i, float trimMs)
        {
            if (i < 0 || i >= voices.Count) return;
            trimMs = Mathf.Clamp(trimMs, -100f, 100f);
            voices[i].userDelayMs = trimMs;
            SettingsData st = SettingsStore.Current;
            if (i < st.channelDelayMs.Length) st.channelDelayMs[i] = trimMs;
            RecomputeDelays(false);
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][Delay] trim ch{0} {1} trim={2:0.0}ms auto={3:F2}ms -> applied={4:F2}ms ({5} samples)",
                i, voices[i].info.name, trimMs, voices[i].autoDelayMs, voices[i].appliedDelayMs, voices[i].appliedDelaySamples));
        }

        public void SetMasterDb(float db)
        {
            db = Mathf.Clamp(db, DbMinMaster, DbMaxMaster);
            masterDb = db;
            SettingsStore.Current.masterDb = db;
            ApplyAllVolumes();
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][Mix] master db={0:0.0} gain={1:0.000}", db, DbToGain(db)));
        }

        public void SetMasterMuted(bool muted)
        {
            masterMuted = muted;
            SettingsStore.Current.masterMuted = muted;
            ApplyAllVolumes();
            SettingsStore.MarkDirty();
        }

        public void SetBass(bool on)
        {
            bassEnabled = on;
            SettingsStore.Current.bassManagement = on;
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][Bass] management={0} crossover={1:0}Hz hasLfe={2} active={3}",
                on ? "ON" : "OFF", bassCrossover, HasLfe, BassActive));
        }

        /// <summary>Scale the whole speaker array's distance from the listener (space range).</summary>
        public void SetRangeScale(float s, bool log = true)
        {
            s = Mathf.Clamp(s, RangeMin, RangeMax);
            rangeScale = s;
            SettingsStore.Current.rangeScale = s;
            SettingsStore.MarkDirty();
            ApplyRangeScale(log);
            if (log)
                Debug.Log(string.Format("[ST][Range] scale={0:0.00}x ({1:0}% space range)", s, Mathf.RoundToInt(s * 100f)));
        }

        /// <summary>Move speaker objects (and therefore HRTF position, distance attenuation, reflections
        /// and per-channel distance delay) to ListenerReference + (basePos - ListenerReference) * rangeScale.</summary>
        public void ApplyRangeScale(bool log)
        {
            int n = voices.Count;
            if (n == 0) return;
            Vector3 refPos = ListenerReference;
            float maxDist = 0.001f;
            var dist = new float[n];
            var pos = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Voice v = voices[i];
                Vector3 basePos = v.info.position;
                Vector3 p;
                if (v.info.isLfe)
                {
                    p = basePos; // LFE is non-positional (2D)
                }
                else
                {
                    p = refPos + (basePos - refPos) * rangeScale;
                    // keep virtual speakers inside the room so visuals/reflections stay sane
                    p.x = Mathf.Clamp(p.x, -RoomBuilder.Width * 0.5f + 0.3f, RoomBuilder.Width * 0.5f - 0.3f);
                    p.z = Mathf.Clamp(p.z, RoomBuilder.BackZ + 0.5f, RoomBuilder.FrontZ - 0.2f);
                    p.y = Mathf.Clamp(p.y, 0.25f, RoomBuilder.Height - 0.2f);
                }
                pos[i] = p;
                v.scaledPos = p;
                if (v.go != null) v.go.transform.position = p;
                dist[i] = Vector3.Distance(p, refPos);
                if (dist[i] > maxDist) maxDist = dist[i];
            }
            for (int i = 0; i < n; i++)
            {
                Voice v = voices[i];
                v.autoDelayMs = v.info.isLfe ? 0f : (maxDist - dist[i]) / 343f * 1000f;
                if (log)
                    Debug.Log(string.Format("[ST][Range] ch{0} {1} pos=({2:F2},{3:F2},{4:F2}) dist={5:F2}m autoDelay={6:F2}ms",
                        i, v.info.name, pos[i].x, pos[i].y, pos[i].z, dist[i], v.autoDelayMs));
            }
            RecomputeDelays(log);
        }

        /// <summary>Toggle "speakers follow the camera": ON = whole array moves rigidly with the
        /// camera/head (sound stays at the same relative direction); OFF = snap back to world.</summary>
        public void SetFollowCamera(bool on)
        {
            followCamera = on;
            SettingsStore.Current.speakerFollowCamera = on;
            SettingsStore.MarkDirty();
            if (!on)
            {
                for (int i = 0; i < voices.Count; i++)
                    if (voices[i].go != null) voices[i].go.transform.position = voices[i].scaledPos;
                followApplied = false;
            }
            Debug.Log(string.Format("[ST][Speaker] follow camera -> {0} ({1} speakers, world-fixed={2})",
                on ? "ON" : "OFF", voices.Count, on ? "no" : "yes"));
        }

        public void SetCrossover(float hz)
        {
            bassCrossover = Mathf.Clamp(hz, 40f, 200f);
            SettingsStore.Current.bassCrossover = bassCrossover;
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][Bass] crossover={0:0}Hz active={1}", bassCrossover, BassActive));
        }

        // ---------------------------------------------------------- level meters

        public float ChannelRms(int i)
        {
            if (i < 0 || i >= voices.Count) return 0f;
            if (SpeakerModeActive) return mixer.ChannelRms(i);
            var p = voices[i].proc;
            return p != null ? p.lastRms : 0f;
        }

        /// <summary>Post-fader linear level (RMS * effective gain), 0 when muted.</summary>
        public float ChannelLevel(int i)
        {
            return ChannelRms(i) * EffectiveGain(i);
        }

        public float ChannelLevelDb(int i)
        {
            float l = ChannelLevel(i);
            if (l <= 1e-5f) return -60f;
            return Mathf.Clamp(20f * Mathf.Log10(l), -60f, 0f);
        }

        /// <summary>Write a one-line RMS level snapshot to the player log (for tests / acceptance).</summary>
        public void LogLevels(string tag)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < voices.Count; i++)
            {
                sb.Append(voices[i].info.name).Append('=')
                  .Append(ChannelLevelDb(i).ToString("0.0")).Append("dB(rms=")
                  .Append(ChannelRms(i).ToString("0.0000")).Append(")  ");
            }
            Debug.Log("[ST][Level] " + tag + " " + sb.ToString().Trim());
        }

        public void LogBassStats(string tag)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < voices.Count; i++)
            {
                var p = voices[i].proc;
                if (p == null) continue;
                sb.Append(voices[i].info.name).Append(":frames=").Append(p.frames)
                  .Append(",blocks=").Append(p.blocks).Append(",last=").Append(p.lastBlock)
                  .Append(",hit=").Append(p.takeHit).Append(",miss=").Append(p.takeMiss).Append("  ");
            }
            Debug.Log("[ST][BassStats] " + tag + " " + sb.ToString().Trim());
        }

        // -------------------------------------------------------------- playback

        void SetPlayheadInternal(float t)
        {
            bassEpoch++;
            float d = Mathf.Max(0f, duration);
            t = Mathf.Clamp(t, 0f, Mathf.Max(0f, d - 0.05f));
            long sample = (long)Math.Round(t * StreamingPcm.SampleRate);
            foreach (var v in voices)
            {
                if (v.pcm != null) v.pcm.Seek(sample);
            }
            playhead = t;
        }

        void StartScheduled(float leadSeconds, string reason)
        {
            double t0 = AudioSettings.dspTime + leadSeconds;
            if (SpeakerModeActive)
            {
                mixer.PlayAt(playhead, t0);
            }
            else
            {
                foreach (var v in voices)
                {
                    if (v.src == null) continue;
                    v.src.PlayScheduled(t0);
                }
            }
            scheduledDsp = t0;
            playStartTime = playhead;
            state = State.Playing;
            finished = false;
            driftEvents = 0;
            driftCheckTimer = 0f;
            Debug.Log(string.Format(
                "[ST][Audio] PlayScheduled reason={0} dsp={1:F4} lead={2:F2}s channels={3} offset={4:F3}s streamed=1",
                reason, t0, leadSeconds, voices.Count, playhead));
        }

        public void Play()
        {
            if (voices.Count == 0) return;
            if (state == State.Playing) return;
            if (state == State.Paused)
            {
                SetPlayheadInternal(playhead);
                StartScheduled(0.15f, "resume");
            }
            else
            {
                SetPlayheadInternal(playhead);
                StartScheduled(0.2f, "play");
            }
        }

        public void Pause()
        {
            if (state != State.Playing) return;
            playhead = CurrentTime;
            if (SpeakerModeActive) mixer.Stop();
            else foreach (var v in voices) if (v.src != null) v.src.Stop();
            state = State.Paused;
            Debug.Log(string.Format("[ST][Audio] Paused at {0:F3}s", playhead));
        }

        public void Stop()
        {
            if (SpeakerModeActive) mixer.Stop();
            else foreach (var v in voices) if (v.src != null) v.src.Stop();
            playhead = 0f;
            finished = false;
            if (voices.Count > 0) state = State.Ready;
            Debug.Log("[ST][Audio] Stopped");
        }

        public void TogglePlay()
        {
            if (voices.Count == 0) return;
            if (state == State.Playing) Pause();
            else if (state == State.Paused || state == State.Ready) Play();
            else if (state == State.Idle) Play();
        }

        public void Restart()
        {
            if (voices.Count == 0) return;
            if (state == State.Playing)
            {
                if (SpeakerModeActive) mixer.Stop();
                else foreach (var v in voices) if (v.src != null) v.src.Stop();
            }
            SetPlayheadInternal(0f);
            StartScheduled(0.15f, "restart");
        }

        public void SeekRelative(float delta)
        {
            SeekTo(CurrentTime + delta);
        }

        public void SeekTo(float t)
        {
            if (voices.Count == 0) return;
            float before = CurrentTime;
            t = Mathf.Clamp(t, 0f, Mathf.Max(0f, duration - 0.05f));
            bool wasPlaying = state == State.Playing;
            if (wasPlaying)
            {
                if (SpeakerModeActive) mixer.Stop();
                else foreach (var v in voices) if (v.src != null) v.src.Stop();
            }
            SetPlayheadInternal(t);
            if (wasPlaying)
            {
                StartScheduled(0.12f, "seek");
            }
            else if (state == State.Ready || state == State.Idle)
            {
                playhead = t;
            }
            Debug.Log(string.Format("[ST][Audio] Seek {0:F3}s -> {1:F3}s (wasPlaying={2}, state={3})",
                before, t, wasPlaying, state));
        }

        // ----------------------------------------------------------------- update

        void LateUpdate()
        {
            if (voices.Count == 0) return;
            Transform cam = Camera.main != null ? Camera.main.transform : null;
            if (followCamera && cam != null)
            {
                Vector3 cp = cam.position;
                Quaternion cr = cam.rotation;
                for (int i = 0; i < voices.Count; i++)
                {
                    var v = voices[i];
                    if (v.go != null)
                        v.go.transform.position = cp + cr * (v.scaledPos - ListenerReference);
                }
                followApplied = true;
            }
            else if (followApplied)
            {
                for (int i = 0; i < voices.Count; i++)
                    if (voices[i].go != null) voices[i].go.transform.position = voices[i].scaledPos;
                followApplied = false;
            }
        }

        void Update()
        {
            if (state != State.Playing || voices.Count == 0) return;

            float t = CurrentTime;
            if (AudioSettings.dspTime >= scheduledDsp && t >= duration - 0.0005f)
            {
                if (SpeakerModeActive) mixer.Stop();
                else foreach (var v in voices) if (v.src != null) v.src.Stop();
                state = State.Ready;
                playhead = 0f;
                finished = true;
                Debug.Log(string.Format("[ST][Audio] Playback finished (duration={0:F2}s)", duration));
                return;
            }

            if (SpeakerModeActive) return;
            driftCheckTimer += Time.unscaledDeltaTime;
            if (driftCheckTimer >= 1f)
            {
                driftCheckTimer = 0f;
                Voice r = voices[0];
                if (r.pcm != null)
                {
                    long rp = r.pcm.Position;
                    for (int i = 1; i < voices.Count; i++)
                    {
                        Voice s = voices[i];
                        if (s.pcm == null) continue;
                        long d = s.pcm.Position - rp;
                        if (Math.Abs(d) > 4800) // > 100 ms at 48k
                        {
                            driftEvents++;
                            if (driftEvents < 8)
                                Debug.LogWarning(string.Format("[ST][Audio] stream drift ch{0}({1}) = {2} samples",
                                    i, s.info.name, d));
                        }
                    }
                }
            }
        }
    }
}
