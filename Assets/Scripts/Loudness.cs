using System;
using System.IO;

namespace SpatialTheater
{
    /// <summary>Estimates integrated RMS loudness from the decoded per-channel PCM cache (first ~120 s)
    /// and returns a replay-gain style adjustment toward -18 dBFS RMS.</summary>
    public static class Loudness
    {
        public const float TargetDb = -18f;
        public static float MeasureGainDb(string[] pcmPaths)
        {
            if (pcmPaths == null || pcmPaths.Length == 0) return 0f;
            double sum = 0.0; long count = 0;
            const long maxBytesPerCh = 32L * 1024 * 1024; // ~170 s mono f32
            try
            {
                for (int c = 0; c < pcmPaths.Length; c++)
                {
                    if (string.IsNullOrEmpty(pcmPaths[c]) || !File.Exists(pcmPaths[c])) continue;
                    using (var fs = new FileStream(pcmPaths[c], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        byte[] buf = new byte[1 << 16];
                        long total = 0;
                        while (total < maxBytesPerCh)
                        {
                            int n = fs.Read(buf, 0, buf.Length);
                            if (n <= 0) break;
                            total += n;
                            int floats = n / 4;
                            for (int i = 0; i < floats; i++)
                            {
                                float v = BitConverter.ToSingle(buf, i * 4);
                                sum += (double)v * v;
                            }
                            count += floats;
                        }
                    }
                }
            }
            catch { return 0f; }
            if (count == 0) return 0f;
            double rms = Math.Sqrt(sum / count);
            if (rms < 1e-9) return 0f;
            float db = (float)(20.0 * Math.Log10(rms));
            return Math.Max(-12f, Math.Min(12f, TargetDb - db));
        }
    }
}
