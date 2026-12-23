using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v41.13: built-in 5.1 channel-location test. Generates a 6-channel WAV where each
    /// channel plays a short tone in its own 2-second slot (FL FR FC LFE BL BR), used by
    /// the first-run guide and the "声道诊断" button.
    /// </summary>
    public static class DiagnosticTest
    {
        public const int ChannelCount = 6;
        public const float SlotDuration = 2.0f;
        public const float ToneDuration = 1.55f;
        public const int SampleRate = 48000;

        public static readonly string[] Names =
        {
            "左前 FL", "右前 FR", "中置 FC", "低音 LFE", "左后 BL", "右后 BR"
        };

        public static readonly string[] Hints =
        {
            "应来自你的左前方（屏幕左侧）",
            "应来自你的右前方（屏幕右侧）",
            "应来自屏幕正前方、正中间",
            "只有低频、没有左右方向（可略过）",
            "应来自你的左后方（脑后左侧）",
            "应来自你的右后方（脑后右侧）"
        };

        static readonly float[] Freqs = { 440f, 660f, 550f, 70f, 349f, 587f };

        public static string WavPath
        {
            get { return Path.Combine(Application.persistentDataPath, "diagnostic_5_1.wav"); }
        }

        public static string EnsureWav()
        {
            string path = WavPath;
            int totalFrames = Mathf.RoundToInt(SlotDuration * ChannelCount * SampleRate);
            long expected = 44L + totalFrames * ChannelCount * 2L;
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length == expected) return path;
            }
            catch { }

            int framesPerSlot = Mathf.RoundToInt(SlotDuration * SampleRate);
            int toneFrames = Mathf.RoundToInt(ToneDuration * SampleRate);
            int fadeFrames = Mathf.RoundToInt(0.02f * SampleRate);
            byte[] data = new byte[totalFrames * ChannelCount * 2];
            int off = 0;
            for (int slot = 0; slot < ChannelCount; slot++)
            {
                float freq = Freqs[slot];
                float amp = slot == 3 ? 0.32f : 0.22f;
                for (int f = 0; f < framesPerSlot; f++)
                {
                    float env = 0f;
                    if (f < toneFrames)
                    {
                        env = 1f;
                        if (f < fadeFrames) env = f / (float)fadeFrames;
                        else if (f > toneFrames - fadeFrames) env = (toneFrames - f) / (float)fadeFrames;
                    }
                    for (int ch = 0; ch < ChannelCount; ch++)
                    {
                        short s = 0;
                        if (ch == slot && env > 0f)
                        {
                            float t = f / (float)SampleRate;
                            float v = Mathf.Sin(2f * Mathf.PI * freq * t) * amp * env;
                            s = (short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32768, 32767);
                        }
                        data[off++] = (byte)(s & 0xFF);
                        data[off++] = (byte)((s >> 8) & 0xFF);
                    }
                }
            }

            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                using (var bw = new BinaryWriter(fs, Encoding.ASCII))
                {
                    int dataBytes = data.Length;
                    bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write(36 + dataBytes);
                    bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                    bw.Write(Encoding.ASCII.GetBytes("fmt "));
                    bw.Write(16);
                    bw.Write((short)1);                 // PCM
                    bw.Write((short)ChannelCount);
                    bw.Write(SampleRate);
                    bw.Write(SampleRate * ChannelCount * 2);
                    bw.Write((short)(ChannelCount * 2));
                    bw.Write((short)16);
                    bw.Write(Encoding.ASCII.GetBytes("data"));
                    bw.Write(dataBytes);
                    bw.Write(data);
                }
                Debug.Log("[ST][Diag] test wav written: " + path + " (" + new FileInfo(path).Length + " bytes)");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][Diag] failed to write test wav: " + e.Message);
            }
            return path;
        }
    }
}
