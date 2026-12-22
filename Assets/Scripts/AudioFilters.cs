using System;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// Shared cross-channel low-frequency accumulator for bass management.
    /// Taps (non-LFE channels) Add() their low-passed signal keyed by absolute frame index;
    /// the LFE channel Take()s the previous block's frames. Frame-indexed slots make the
    /// cross-source alignment sample-accurate (independent of callback ordering) at the cost
    /// of one audio-buffer (typically 10-20 ms) of LFE delay.
    /// </summary>
    public class BassAccumulator
    {
        const int Size = 32768;           // ~0.68 s at 48 kHz, power of two
        const int Mask = Size - 1;
        readonly float[] vals = new float[Size];
        readonly long[] tags = new long[Size];
        public int SampleRate = 48000;

        public BassAccumulator()
        {
            for (int i = 0; i < Size; i++) tags[i] = long.MinValue;
        }

        public void Add(long frame, float value)
        {
            int i = (int)(frame & Mask);
            if (tags[i] != frame) { tags[i] = frame; vals[i] = 0f; }
            vals[i] += value;
        }

        public float Take(long frame)
        {
            int i = (int)(frame & Mask);
            if (tags[i] == frame)
            {
                float v = vals[i];
                vals[i] = 0f;
                tags[i] = long.MinValue;
                return v;
            }
            return 0f;
        }
    }

    /// <summary>RBJ cookbook 2nd-order low-pass (Butterworth Q), transposed direct form II.</summary>
    public class BiquadLowpass
    {
        double b0, b1, b2, a1, a2;
        double z1, z2;

        public void Set(float sampleRate, float cutoff, float q = 0.70710678f)
        {
            double w0 = 2.0 * Math.PI * Math.Max(10.0, Math.Min(cutoff, sampleRate * 0.45)) / sampleRate;
            double cosw0 = Math.Cos(w0);
            double alpha = Math.Sin(w0) / (2.0 * q);
            double nb0 = (1.0 - cosw0) * 0.5;
            double nb1 = 1.0 - cosw0;
            double nb2 = (1.0 - cosw0) * 0.5;
            double a0 = 1.0 + alpha;
            double na1 = -2.0 * cosw0;
            double na2 = 1.0 - alpha;
            b0 = nb0 / a0; b1 = nb1 / a0; b2 = nb2 / a0;
            a1 = na1 / a0; a2 = na2 / a0;
        }

        public float Process(float x)
        {
            double y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return (float)y;
        }
    }

    /// <summary>RBJ cookbook 2nd-order high-pass (Butterworth Q), transposed direct form II.</summary>
    public class BiquadHighpass
    {
        double b0, b1, b2, a1, a2;
        double z1, z2;

        public void Set(float sampleRate, float cutoff, float q = 0.70710678f)
        {
            double w0 = 2.0 * Math.PI * Math.Max(10.0, Math.Min(cutoff, sampleRate * 0.45)) / sampleRate;
            double cosw0 = Math.Cos(w0);
            double alpha = Math.Sin(w0) / (2.0 * q);
            double nb0 = (1.0 + cosw0) * 0.5;
            double nb1 = -(1.0 + cosw0);
            double nb2 = (1.0 + cosw0) * 0.5;
            double a0 = 1.0 + alpha;
            double na1 = -2.0 * cosw0;
            double na2 = 1.0 - alpha;
            b0 = nb0 / a0; b1 = nb1 / a0; b2 = nb2 / a0;
            a1 = na1 / a0; a2 = na2 / a0;
        }

        public float Process(float x)
        {
            double y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return (float)y;
        }
    }

    /// <summary>RBJ cookbook 2nd-order peaking EQ, transposed direct form II.</summary>
    public class BiquadPeaking
    {
        double b0, b1, b2, a1, a2;
        double z1, z2;

        public void Set(float sampleRate, float freq, float q, float gainDb)
        {
            double A = Math.Pow(10.0, gainDb / 40.0);
            double w0 = 2.0 * Math.PI * Math.Max(10.0, Math.Min(freq, sampleRate * 0.45)) / sampleRate;
            double cosw0 = Math.Cos(w0);
            double alpha = Math.Sin(w0) / (2.0 * Math.Max(0.1, q));
            double nb0 = 1.0 + alpha * A;
            double nb1 = -2.0 * cosw0;
            double nb2 = 1.0 - alpha * A;
            double a0 = 1.0 + alpha / A;
            double na1 = -2.0 * cosw0;
            double na2 = 1.0 - alpha / A;
            b0 = nb0 / a0; b1 = nb1 / a0; b2 = nb2 / a0;
            a1 = na1 / a0; a2 = na2 / a0;
        }

        public float Process(float x)
        {
            double y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return (float)y;
        }
    }

    /// <summary>
    /// Attached to every voice. On the audio thread it:
    ///  - non-LFE: 2nd-order low-pass at the crossover and feeds the result to the LFE accumulator (bass management)
    ///  - LFE:     adds the accumulated low-frequency sum (one block earlier) to its own signal
    ///  - all:     measures block RMS for the UI level meter (post-filter, pre channel gain)
    /// </summary>
    public class ChannelProcessor : MonoBehaviour
    {
        public AudioEngine engine;
        public int index;
        public bool isLfe;
        public volatile float lastRms = 0f;

        readonly BiquadLowpass lp = new BiquadLowpass();
        float lpFreq = -1f;
        readonly BiquadHighpass hp = new BiquadHighpass();
        float hpFreq = -1f;
        // 12-band peaking EQ (per audio channel)
        const int EqMaxCh = 8;
        readonly BiquadPeaking[,] eq = new BiquadPeaking[AudioEngine.EqBandCount, EqMaxCh];
        readonly float[] eqCached = new float[AudioEngine.EqBandCount];
        float eqRate = -1f;
        bool eqInit;
        // diagnostic counters (read from main thread for test logs)
        public long frames;
        public int blocks;
        public int lastBlock;
        public long takeHit;
        public long takeMiss;
        long pos;
        int epoch;
        double smoothMs;
        // One-block input delay: the LFE bass sum is written by the other voices' previous
        // callback block, so every channel delays its own signal by one block. That keeps the
        // LFE's own track aligned with the bass sum AND keeps all channels sample-aligned.
        float[] inDelay;
        float[] scratch;

        void OnAudioFilterRead(float[] data, int channels)
        {
            AudioEngine eng = engine;
            if (eng == null) return;

            int nframes = data.Length / Math.Max(1, channels);
            blocks++;
            lastBlock = nframes;
            frames += nframes;
            if (epoch != eng.bassEpoch) { epoch = eng.bassEpoch; pos = 0; takeHit = takeMiss = 0; smoothMs = 0; }
            // ---- uniform one-block input delay (LFE latency compensation)
            if (inDelay == null || inDelay.Length != data.Length) inDelay = new float[data.Length];
            if (scratch == null || scratch.Length != data.Length) scratch = new float[data.Length];
            Array.Copy(data, scratch, data.Length);
            Array.Copy(inDelay, data, data.Length);
            Array.Copy(scratch, inDelay, data.Length);
            bool bassOn = eng.BassActive;
            double sr = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : StreamingPcm.SampleRate;
            // With "force all channels" on, duplicated/upmixed satellites must not also blast the
            // bass: route all low end to the LFE (high-pass every non-LFE voice + sum into LFE).
            bool route = bassOn || eng.allChBassRouting;

            // ---- full-band 12-band EQ (all channels, before bass management)
            const int NB = AudioEngine.EqBandCount;
            float[] eqG = eng.eqGainsDb;
            if (eqG != null && eqG.Length >= NB)
            {
                bool eqOn = false;
                bool eqChanged = !eqInit || Mathf.Abs((float)sr - eqRate) > 1f;
                for (int b = 0; b < NB; b++)
                {
                    float g = eqG[b];
                    if (Mathf.Abs(g) > 0.01f) eqOn = true;
                    if (!eqInit || eqCached[b] != g) eqChanged = true;
                }
                if (eqChanged)
                {
                    eqInit = true;
                    eqRate = (float)sr;
                    int nch = Math.Max(1, Math.Min(channels, EqMaxCh));
                    for (int b = 0; b < NB; b++)
                    {
                        eqCached[b] = eqG[b];
                        for (int c = 0; c < nch; c++)
                        {
                            if (eq[b, c] == null) eq[b, c] = new BiquadPeaking();
                            eq[b, c].Set((float)sr, AudioEngine.EqBands[b], 1.4f, eqG[b]);
                        }
                    }
                }
                if (eqOn)
                {
                    int nch = Math.Max(1, Math.Min(channels, EqMaxCh));
                    for (int f = 0; f < nframes; f++)
                    {
                        int o = f * channels;
                        for (int c = 0; c < nch; c++)
                        {
                            float v = data[o + c];
                            for (int b = 0; b < NB; b++)
                                if (Mathf.Abs(eqG[b]) > 0.01f) v = eq[b, c].Process(v);
                            data[o + c] = v;
                        }
                    }
                }
            }

            if (route)
            {
                if (isLfe)
                {
                    BassAccumulator acc = eng.bassAcc;
                    if (acc != null)
                    {
                        // Bass-management sum gain: scale by the number of tapped channels so a
                        // correlated 7.1/7.1.4 (or "force all channels") bed does not stack N copies
                        // of the same bass into the LFE and clip.
                        int tapped = 0;
                        for (int k = 0; k < eng.voices.Count; k++) if (!eng.voices[k].info.isLfe) tapped++;
                        float sumGain = tapped > 0 ? Mathf.Min(1f, 1.5f / tapped) : 0f;
                        // LFE playback trim: cinema mixes author the LFE track ~10 dB hot and the
                        // receiver applies +10 dB on playback. Without it the low-passed sum sits
                        // ~10 dB under the satellites and is inaudible on small speakers.
                        float trim = eng.bassLfeTrim;
                        // our own previous block: taps added those frames earlier in the timeline
                        for (int f = 0; f < nframes; f++)
                        {
                            long tag = pos + f - nframes;
                            float b = acc.Take(tag);
                            if (b != 0f) takeHit++; else takeMiss++;
                            float add = b * sumGain;
                            for (int c = 0; c < channels; c++)
                            {
                                // +10 dB LFE playback trim on the whole LFE output (standard cinema
                                // practice: the LFE track is authored 10 dB hot, playback adds it
                                // back). tanh keeps the result from hard-clipping.
                                float v = (data[f * channels + c] + add) * trim;
                                data[f * channels + c] = (float)Math.Tanh(v);
                            }
                        }
                    }
                }
                else
                {
                    BassAccumulator acc = eng.bassAcc;
                    if (acc != null)
                    {
                        float fc = eng.bassCrossover;
                        if (Mathf.Abs(fc - lpFreq) > 0.01f)
                        {
                            lpFreq = fc;
                            lp.Set((float)sr, fc);
                        }
                        if (Mathf.Abs(fc - hpFreq) > 0.01f)
                        {
                            hpFreq = fc;
                            hp.Set((float)sr, fc);
                        }
                        for (int f = 0; f < nframes; f++)
                        {
                            float y = lp.Process(data[f * channels]);
                            acc.Add(pos + f, y);
                            for (int c = 0; c < channels; c++)
                                data[f * channels + c] = hp.Process(data[f * channels + c]);
                        }
                    }
                }
            }
            pos += nframes;

            double sum = 0;
            for (int i = 0; i < data.Length; i++) sum += data[i] * data[i];
            double blockMs = sum / Math.Max(1, data.Length);
            // ~400 ms exponential smoothing so the UI meter and test logs are stable
            double alpha = 1.0 - Math.Exp(-nframes / (sr * 0.40));
            smoothMs = smoothMs <= 0.0 ? blockMs : smoothMs + alpha * (blockMs - smoothMs);
            lastRms = (float)Math.Sqrt(smoothMs);
        }
    }
}
