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
            public AdmTrack adm;              // v40.8: ADM object track (null = fixed speaker / bed)
            public Vector3 admOffset;         // v41.12: experimental manual offset added on top of the ADM keyframe position
            public bool isObject;             // true = position animated from ADM keyframes
        }

        public readonly List<Voice> voices = new List<Voice>();
        public bool hasObjectVoices;
        AdmTrack[] admTracks;
        float admLogTime = -10f;
        int admLogCount;
        public PcmStore store;             // v41: progressive segmented PCM source (null = legacy full files)
        bool seekPending;
        float seekPendingT;
        bool seekPendingPlay;
        float hintTimer;
        public float masterDb = -6f;          // -40..0 dB
        public bool masterMuted = false;
        public bool bassEnabled = false;
        public bool allChBassRouting = false; // force-all upmix: HPF satellites + send lows to LFE
        public bool abBypass = false;         // v41.19: A/B compare — bypass spatialization, play raw stereo downmix
        public bool AbSupported { get { return !SpeakerModeActive && !ambisonicMode; } }
        public bool followCamera = false;     // speakers move rigidly with the camera (relative field)
        bool followApplied = false;
        public float bassCrossover = 80f;
        // LFE playback trim, user-selectable 轻/标准/重 = +4 / +10 / +16 dB
        // (cinema standard is +10 dB; +16 dB compensates low-frequency equal-loudness on small
        // speakers / headphones but can sound boomy, +4 dB tames it).
        // Applied to the whole LFE output (own LFE track + bass-management sum).
        public static readonly float[] BassTrimLevelsDb = { 4f, 10f, 16f };
        public static readonly string[] BassTrimNames = { "轻", "标准", "重" };
        public float bassLfeTrim = 3.16227766f; // +10 dB default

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
        // v42.38: live line-input playback loops forever (never reaches 5-min 'Playback finished')
        public bool liveLoop = false;

        public static readonly Vector3 ListenerReference = new Vector3(0f, 1.6f, 0f);

        // v39: AmbiX ambisonic playback (Steam Audio Ambisonic decoder, order 1..3 -> 4/9/16 ch)
        public bool ambisonicMode = false;
        public int ambiOrder = 0;
        public int ambiChannels = 0;
        public AmbisonicStream ambiPcm;
        public GameObject ambiGo;
        public AudioSource ambiSrc;
        bool HasAny { get { return voices.Count > 0 || ambisonicMode; } }

        double scheduledDsp = 0;
        float playStartTime = 0f;
        float driftCheckTimer = 0f;
        int driftEvents = 0;

        public int ChannelCount { get { return ambisonicMode ? ambiChannels : voices.Count; } }
        public bool HasMedia { get { return voices.Count > 0 || ambisonicMode; } }
        public bool HasLfe
        {
            get { for (int i = 0; i < voices.Count; i++) if (voices[i].info.isLfe) return true; return false; }
        }
        public bool BassActive { get { return bassEnabled && HasLfe; } }

        public float CurrentTime
        {
            get
            {
                if (!HasAny) return 0f;
                if (state == State.Playing)
                {
                    double now = AudioSettings.dspTime;
                    float t = now < scheduledDsp ? playStartTime : playStartTime + (float)(now - scheduledDsp);
                    if (liveLoop) return Mathf.Max(0f, t);
                    return Mathf.Clamp(t, 0f, duration);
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

        /// <summary>v40.8: bind ADM tracks to the already-built voices (1:1 by WAV channel index).</summary>
        public void AttachAdm(AdmProgram adm)
        {
            admTracks = adm != null ? adm.byChannel : null;
            hasObjectVoices = false;
            if (admTracks == null) return;
            for (int i = 0; i < voices.Count && i < admTracks.Length; i++)
            {
                AdmTrack tr = admTracks[i];
                if (tr == null) continue;
                Voice v = voices[i];
                v.adm = tr;
                v.isObject = tr.isObject;
                if (v.isObject)
                {
                    hasObjectVoices = true;
                    v.admOffset = SpeakerPlacement.GetAdmOffset(v.info.name);
                }
            }
            UpdateObjectPositions(CurrentTime);
            Debug.Log(string.Format("[ST][ADM] attached tracks={0} objects={1} keyframes={2} hasObjectVoices={3}",
                adm.tracks.Count, adm.objectCount, adm.keyframeCount, hasObjectVoices));
        }

        /// <summary>v40.8: move every ADM object voice to its keyframe-interpolated position at time t.</summary>
        public void UpdateObjectPositions(float t)
        {
            if (!hasObjectVoices) return;
            Vector3 refPos = ListenerReference;
            bool doLog = Time.unscaledTime - admLogTime >= 2.0f && admLogCount < 20;
            var sb = doLog ? new System.Text.StringBuilder() : null;
            for (int i = 0; i < voices.Count; i++)
            {
                Voice v = voices[i];
                if (!v.isObject || v.adm == null) continue;
                Vector3 basePos = v.adm.Evaluate(t) + v.admOffset;
                if (doLog && (v.index == 10 || v.index == 11 || v.index == 17 || v.index == 18))
                    sb.Append(v.info.name).Append("(").Append(basePos.x.ToString("F2")).Append(",")
                      .Append(basePos.y.ToString("F2")).Append(",").Append(basePos.z.ToString("F2")).Append(") ");
                v.info.position = basePos;
                Vector3 p = refPos + (basePos - refPos) * rangeScale;
                if (!v.info.isLfe) p = PlaceBounds.ClampWorld(p);
                v.scaledPos = p;
                if (v.go != null)
                {
                    v.go.transform.position = p;
                    // keep audio directivity aimed at the listener as ADM objects move
                    if (SettingsStore.Current.sourceDirectivity && !v.info.isLfe)
                    {
                        SpeakerVisual vis = v.go.GetComponentInChildren<SpeakerVisual>(true);
                        float yawOff = vis != null ? vis.yawOffset : 0f;
                        float pitchOff = vis != null ? vis.pitchOffset : 0f;
                        Vector3 toL = refPos - p;
                        toL.y = 0f;
                        if (toL.sqrMagnitude > 0.001f)
                            v.go.transform.rotation = SpeakerVisual.Compose(Quaternion.LookRotation(toL.normalized, Vector3.up), yawOff, pitchOff, toL.normalized);
                    }
                }
            }
            if (doLog)
            {
                admLogTime = Time.unscaledTime;
                admLogCount++;
                Debug.Log(string.Format("[ST][ADM] t={0:F2}s {1}", t, sb.ToString().Trim()));
            }
        }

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
                // v41.6: destroy the streamed AudioClip too (Destroy(go) does NOT destroy clips;
                // each clip holds a PCM callback reference -> accumulates over track loads).
                if (v.src != null && v.src.clip != null) Destroy(v.src.clip);
                else if (v.go != null)
                {
                    AudioSource s = v.go.GetComponent<AudioSource>();
                    if (s != null && s.clip != null) Destroy(s.clip);
                }
                if (v.go != null) Destroy(v.go);
            }
            voices.Clear();
            admTracks = null;
            hasObjectVoices = false;
            if (store != null) { store.Dispose(); store = null; }
            seekPending = false;
            ambisonicMode = false;
            ambiOrder = 0;
            ambiChannels = 0;
            if (ambiPcm != null) { ambiPcm.Close(); ambiPcm = null; }
            if (ambiSrc != null && ambiSrc.clip != null) Destroy(ambiSrc.clip);
            if (ambiGo != null) { Destroy(ambiGo); ambiGo = null; }
            ambiSrc = null;
        }

        /// <summary>Create streamed clips + AudioSources + processors. Settings are applied per channel.</summary>
        public void BuildVoices(ChannelInfo[] channels, string[] pcmPaths, int samples, PcmStore pcmStore = null)
        {
            ClearVoices();
            Instance = this;
            store = pcmStore;
            totalSamples = samples;
            duration = samples / (float)Decoder.SampleRate;
            liveLoop = pcmPaths != null && pcmPaths.Length > 0 && !string.IsNullOrEmpty(pcmPaths[0]) && pcmPaths[0].StartsWith("live:");

            int n = channels.Length;
            // v39: restore per-speaker placement overrides saved by placement mode
            int restored = 0;
            for (int i = 0; i < n; i++)
            {
                Vector3 saved;
                if (SpeakerPlacement.TryGet(channels[i].name, out saved))
                {
                    var ci2 = new ChannelInfo { index = channels[i].index, name = channels[i].name, position = saved, isLfe = channels[i].isLfe };
                    channels[i] = ci2;
                    restored++;
                }
            }
            if (restored > 0)
                Debug.Log(string.Format("[ST][Place] restored {0} saved speaker positions from settings", restored));
            SettingsStore.EnsureChannels(n);
            SettingsData st = SettingsStore.Current;
            rangeScale = Mathf.Clamp(st.rangeScale, RangeMin, RangeMax);
            allChBassRouting = st.forceAllChannels;
            abBypass = st.abCompare && !SpeakerModeActive && !ambisonicMode;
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
                    pcm = pcmStore != null
                        ? new StreamingPcm(pcmStore, i, samples, 0)
                        : new StreamingPcm(pcmPaths[i], samples, 0),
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

                AudioClip clip;
                if (liveLoop && LineInput.DspLive)
                {
                    // v42.45: live line-in via OnAudioFilterRead (LiveDspSource), clip is just a silent loop
                    clip = AudioClip.Create("st_line_dsp_" + i, StreamingPcm.SampleRate / 2, 1, StreamingPcm.SampleRate, false);
                }
                else
                {
                    clip = v.pcm.CreateClip();
                }
                var src = go.AddComponent<AudioSource>();
                src.clip = clip;
                src.playOnAwake = false;
                src.loop = liveLoop;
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

                if (liveLoop && LineInput.DspLive)
                {
                    // must be added BEFORE ChannelProcessor so it runs first in the filter chain
                    var ds = go.AddComponent<LiveDspSource>();
                    ds.channel = LineInput.SpecForPath(pcmPaths != null && i < pcmPaths.Length ? pcmPaths[i] : null);
                }

                var proc = go.AddComponent<ChannelProcessor>();
                proc.engine = this;
                proc.index = i;
                proc.isLfe = ci.isLfe;
                v.proc = proc;
                ApplyVolume(v);
            }

            bassAcc.SampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : StreamingPcm.SampleRate;
            // v41.19: A/B bypass state is applied by ApplyAbBypass (after all sources exist)
            // apply persisted "distance feel" (range) scaling
            ApplyRangeScale(false);
            ApplyReverb(true);
            if (abBypass) ApplyAbBypass();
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

        /// <summary>v39: build an ambisonic (AmbiX, ACN/SN3D) stream decoded by Steam Audio's
        /// SteamAudioAmbisonicSource. channels = 4/9/16 for order 1/2/3.</summary>
        public void BuildAmbisonic(string pcmPath, int frames, int channels, int order, string fileNameLog)
        {
            ClearVoices();
            Instance = this;
            ambisonicMode = true;
            ambiOrder = order;
            ambiChannels = channels;
            totalSamples = frames;
            duration = frames / (float)Decoder.SampleRate;
            fileName = fileNameLog ?? "";
            ambiPcm = new AmbisonicStream(pcmPath, frames, channels);
            ambiGo = new GameObject("AmbisonicSource");
            ambiGo.transform.SetParent(transform, false);
            ambiGo.transform.position = ListenerReference;
            ambiGo.transform.rotation = Quaternion.identity;
            ambiSrc = ambiGo.AddComponent<AudioSource>();
            ambiSrc.clip = ambiPcm.CreateClip();
            ambiSrc.playOnAwake = false;
            ambiSrc.loop = false;
            ambiSrc.dopplerLevel = 0f;
            ambiSrc.spatialBlend = 1f;
            ambiSrc.spatialize = true;
            ambiSrc.rolloffMode = AudioRolloffMode.Linear;
            ambiSrc.minDistance = 50f;
            ambiSrc.maxDistance = 100f;
            ambiSrc.priority = 0;
            ambiSrc.reverbZoneMix = 0f;
            ambiSrc.volume = 1f;
            bool saOk = false;
            try
            {
                var sa = ambiGo.AddComponent<SteamAudio.SteamAudioAmbisonicSource>();
                sa.applyHRTF = true;
                saOk = true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Ambi] SteamAudioAmbisonicSource unavailable: " + e.Message);
            }
            state = State.Ready;
            playhead = 0f;
            finished = false;
            ApplyAllVolumes();
            Debug.Log(string.Format(
                "[ST][Ambi] built order={0} channels={1} frames={2} length={3:F2}s source=SteamAudioAmbisonicSource({4}) applyHRTF=true rotateWithCamera=1",
                order, channels, frames, duration, saOk ? "ok" : "MISSING"));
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
            if (abBypass && AbSupported) { v.src.volume = AbGain(v); return; }
            v.src.volume = EffectiveGain(v.index);
        }

        // ---- v41.19: A/B compare (raw stereo downmix, no HRTF / reflections / EQ / bass management)
        static bool AbIsCenter(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            string n = name.ToUpperInvariant();
            if (n == "C" || n == "FC" || n == "MONO") return true;
            if (n.Contains("L") || n.Contains("R")) return false;
            return true;
        }
        static float AbPan(string name)
        {
            if (AbIsCenter(name)) return 0f;
            string n = name.ToUpperInvariant();
            return n.Contains("L") ? -1f : 1f;
        }
        static float AbCoeff(string name)
        {
            string n = (name ?? "").ToUpperInvariant();
            if (n == "L" || n == "R" || n == "FL" || n == "FR") return 1f;
            return 0.70710678f;
        }
        float AbGain(Voice v)
        {
            if (v.info.isLfe || v.muted) return 0f;
            return MasterGain * AbCoeff(v.info.name);
        }
        public void SetAbBypass(bool on)
        {
            if (on && !AbSupported) { on = false; Debug.LogWarning("[ST][AB] bypass not available in current output mode"); }
            abBypass = on;
            SettingsStore.Current.abCompare = on;
            SettingsStore.MarkDirty();
            bassEpoch++;
            ApplyAbBypass();
            Debug.Log("[ST][AB] compare bypass=" + (on ? "RAW-DOWNMIX" : "SPATIAL"));
        }
        public void ApplyAbBypass()
        {
            bool on = abBypass && AbSupported;
            foreach (var v in voices)
            {
                if (v.proc != null) v.proc.enabled = !on;
                if (v.sa != null) v.sa.enabled = !on;
                if (v.src == null) continue;
                if (on)
                {
                    v.src.spatialBlend = 0f; v.src.spatialize = false;
                    v.src.panStereo = AbPan(v.info.name);
                    v.src.volume = AbGain(v);
                }
                else
                {
                    v.src.spatialBlend = v.info.isLfe ? 0f : 1f;
                    v.src.spatialize = !v.info.isLfe;
                    v.src.panStereo = 0f;
                    v.src.volume = EffectiveGain(v.index);
                }
            }
        }

        public void ApplyAllVolumes()
        {
            foreach (var v in voices) ApplyVolume(v);
            if (ambisonicMode && ambiSrc != null) ambiSrc.volume = MasterGain;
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
                    // keep virtual speakers inside the allowed area so visuals/reflections stay sane
                    p = PlaceBounds.ClampWorld(p);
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

        /// <summary>v40.3 (实验玩法): make each speaker's forward (look-at listener + placement yaw)
        /// drive Steam Audio directivity so rotating a speaker changes its off-axis loudness.</summary>
        public void ApplySourceDirectivity()
        {
            SettingsData sd = SettingsStore.Current;
            bool on = sd.sourceDirectivity;
            float w = Mathf.Clamp01(sd.directivityWeight);
            float p = Mathf.Clamp(sd.directivityPower, 0f, 4f);
            for (int i = 0; i < voices.Count; i++)
            {
                Voice v = voices[i];
                if (v.go == null) continue;
                bool use = on && !v.info.isLfe;
                SpeakerVisual vis = use ? v.go.GetComponentInChildren<SpeakerVisual>(true) : null;
                float yawOff = vis != null ? vis.yawOffset : 0f;
                float pitchOff = vis != null ? vis.pitchOffset : 0f;
                if (use)
                {
                    Vector3 toL = new Vector3(0f, RoomBuilder.ListenerHeight, 0f) - v.go.transform.position;
                    toL.y = 0f;
                    if (toL.sqrMagnitude > 0.001f)
                        v.go.transform.rotation = SpeakerVisual.Compose(Quaternion.LookRotation(toL.normalized, Vector3.up), yawOff, pitchOff, toL.normalized);
                }
                else
                {
                    // root rotation is only for audio directivity; keep it neutral when off
                    v.go.transform.rotation = Quaternion.identity;
                }
                if (v.sa != null)
                {
                    v.sa.directivity = use;
                    v.sa.directivityInput = SteamAudio.DirectivityInput.SimulationDefined;
                    if (use)
                    {
                        v.sa.dipoleWeight = w;
                        v.sa.dipolePower = p;
                    }
                }
            }
        }

        /// <summary>Move one speaker (v39 placement mode): sets base layout position, then refreshes
        /// Steam Audio world position (distance attenuation / HRTF / reflections) + auto delay.</summary>
        public void MoveSpeaker(int index, Vector3 basePos, bool log)
        {
            if (index < 0 || index >= voices.Count) return;
            Voice v = voices[index];
            v.info.position = basePos;
            ApplyRangeScale(false);
            if (log)
                Debug.Log(string.Format(
                    "[ST][Place] engine move ch{0} {1} base=({2:F2},{3:F2},{4:F2}) world=({5:F2},{6:F2},{7:F2}) autoDelay={8:F2}ms trim={9:F1}ms range={10:0.00}x",
                    index, v.info.name, basePos.x, basePos.y, basePos.z,
                    v.scaledPos.x, v.scaledPos.y, v.scaledPos.z, v.autoDelayMs, v.userDelayMs, rangeScale));
            ApplySourceDirectivity();
        }

        /// <summary>Restore every speaker to its ChannelLayout default position (scene switch).</summary>
        public void ResetSpeakerPositions()
        {
            int changed = 0;
            int skippedObjects = 0;
            for (int i = 0; i < voices.Count; i++)
            {
                Voice v = voices[i];
                // v41.7c: ADM object voices are animated from their keyframes, not fixed layout
                // positions — leave them alone (otherwise reset teleports them to a default spot).
                if (v.isObject)
                {
                    if (v.admOffset.sqrMagnitude > 0.0001f) changed++;
                    v.admOffset = Vector3.zero;
                    skippedObjects++;
                    continue;
                }
                // v41.7d: ADM bed channels have metadata names (e.g. "Atmos_Bed_1·RoomCentricLeft"),
                // not layout names — ChannelLayout.PositionOf would put them all at the fallback spot.
                Vector3 def = v.adm != null ? v.adm.StaticPosition : ChannelLayout.PositionOf(v.info.name);
                if (Vector3.Distance(def, v.info.position) > 0.0001f) changed++;
                v.info.position = def;
            }
            if (voices.Count > 0)
            {
                if (hasObjectVoices) UpdateObjectPositions(CurrentTime);
                ApplyRangeScale(false);
                Debug.Log(string.Format("[ST][Place] defaults restored: changed={0} speakers={1} objectsKept={2}", changed, voices.Count, skippedObjects));
            }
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

        public void SetBassTrimDb(float db)
        {
            db = Mathf.Clamp(db, 0f, 18f);
            bassLfeTrim = Mathf.Pow(10f, db / 20f);
            SettingsStore.Current.bassTrimDb = db;
            SettingsStore.MarkDirty();
            Debug.Log(string.Format("[ST][Bass] lfeTrim={0:0.0}dB (x{1:0.00})", db, bassLfeTrim));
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
            if (ambisonicMode && ambiPcm != null) ambiPcm.Seek(sample);
            playhead = t;
        }

        void StartScheduled(float leadSeconds, string reason)
        {
            double t0 = AudioSettings.dspTime + leadSeconds;
            if (SpeakerModeActive)
            {
                mixer.PlayAt(playhead, t0);
            }
            else if (ambisonicMode)
            {
                if (ambiSrc != null) ambiSrc.PlayScheduled(t0);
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

        void StopSources()
        {
            if (SpeakerModeActive) mixer.Stop();
            else if (ambisonicMode)
            {
                if (ambiSrc != null) ambiSrc.Stop();
            }
            else foreach (var v in voices) if (v.src != null) v.src.Stop();
        }

        public void Play()
        {
            PlayWithLead(-1f);
        }

        /// <summary>v42.35: live line input uses a short scheduling lead (default 0.2 s is for files).</summary>
        public void PlayLive(float leadSeconds)
        {
            PlayWithLead(leadSeconds);
        }

        void PlayWithLead(float leadOverride)
        {
            if (!HasAny) return;
            if (state == State.Playing) return;
            if (store != null && !store.ReadyAt((long)(playhead * 48000f) + 2400))
            {
                seekPending = true;
                seekPendingT = playhead;
                seekPendingPlay = true;
                store.Ensure((long)(playhead * 48000f));
                Debug.Log("[ST][Pcm] play waiting segment at " + playhead.ToString("F2") + "s");
                return;
            }
            if (state == State.Paused)
            {
                SetPlayheadInternal(playhead);
                StartScheduled(leadOverride >= 0f ? leadOverride : 0.15f, "resume");
            }
            else
            {
                SetPlayheadInternal(playhead);
                StartScheduled(leadOverride >= 0f ? leadOverride : 0.2f, "play");
            }
        }

        public void Pause()
        {
            if (state != State.Playing) return;
            playhead = CurrentTime;
            StopSources();
            state = State.Paused;
            Debug.Log(string.Format("[ST][Audio] Paused at {0:F3}s", playhead));
        }

        public void Stop()
        {
            StopSources();
            playhead = 0f;
            finished = false;
            liveLoop = false;
            if (HasAny) state = State.Ready;
            Debug.Log("[ST][Audio] Stopped");
        }

        public void TogglePlay()
        {
            if (!HasAny) return;
            if (state == State.Playing) Pause();
            else if (state == State.Paused || state == State.Ready) Play();
            else if (state == State.Idle) Play();
        }

        public void Restart()
        {
            if (!HasAny) return;
            if (state == State.Playing) StopSources();
            SetPlayheadInternal(0f);
            StartScheduled(0.15f, "restart");
        }

        public void SeekRelative(float delta)
        {
            SeekTo(CurrentTime + delta);
        }

        public void SeekTo(float t)
        {
            if (!HasAny) return;
            float before = CurrentTime;
            t = Mathf.Clamp(t, 0f, Mathf.Max(0f, duration - 0.05f));
            bool wasPlaying = state == State.Playing;
            if (store != null && !store.ReadyAt((long)(t * 48000f)))
            {
                if (wasPlaying) StopSources();
                playhead = t;
                if (state == State.Playing) state = State.Ready;
                seekPending = true;
                seekPendingT = t;
                seekPendingPlay = wasPlaying;
                store.Ensure((long)(t * 48000f));
                Debug.Log(string.Format("[ST][Pcm] seek {0:F2}s waiting segment {1} (playing={2})",
                    t, (long)(t * 48000f) / PcmStore.SegSamples, wasPlaying));
                return;
            }
            if (wasPlaying) StopSources();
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
            Transform cam = Camera.main != null ? Camera.main.transform : null;
            if (ambisonicMode)
            {
                // Keep the ambisonic source at the listener with world-fixed orientation so the
                // sound field rotates with the DesktopRig camera (AmbiX field is world-anchored).
                if (ambiGo != null && cam != null) ambiGo.transform.position = cam.position;
                return;
            }
            if (voices.Count == 0) return;
            if (hasObjectVoices)
            {
                UpdateObjectPositions(CurrentTime);
            }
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
            if (seekPending)
            {
                long ps = (long)(seekPendingT * 48000f);
                if (store == null || store.ReadyAt(ps))
                {
                    bool pl = seekPendingPlay;
                    float tt = seekPendingT;
                    seekPending = false;
                    seekPendingPlay = false;
                    SeekTo(tt);
                    if (pl) Play();
                    Debug.Log(string.Format("[ST][Pcm] segment ready -> resume t={0:F2}s play={1}", tt, pl));
                }
                return;
            }
            if (state != State.Playing || !HasAny) return;

            float t = CurrentTime;
            if (store != null)
            {
                long samp = (long)(t * 48000f);
                hintTimer -= Time.unscaledDeltaTime;
                if (hintTimer <= 0f)
                {
                    hintTimer = 0.4f;
                    store.Hint(samp);
                }
                if (!store.ReadyAt(samp + 2400))
                {
                    seekPending = true;
                    seekPendingT = t;
                    seekPendingPlay = true;
                    StopSources();
                    state = State.Ready;
                    playhead = t;
                    store.Ensure(samp);
                    Debug.LogWarning(string.Format("[ST][Pcm] underrun at {0:F2}s -> wait segment {1}", t, samp / PcmStore.SegSamples));
                    return;
                }
            }
            if (!liveLoop && AudioSettings.dspTime >= scheduledDsp && t >= duration - 0.0005f)
            {
                StopSources();
                state = State.Ready;
                playhead = 0f;
                finished = true;
                Debug.Log(string.Format("[ST][Audio] Playback finished (duration={0:F2}s)", duration));
                return;
            }

            if (SpeakerModeActive || ambisonicMode) return;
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
