using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// "Force all channels" upmix: expands any discrete source layout (mono / stereo / 5.1 / …)
    /// to the full 7.1 bed (or 7.1.4 when the source already carries height channels), so every
    /// speaker in the room is driven. Channels are derived by copying the closest available
    /// source channel; the center channel is created as 0.5*FL + 0.5*FR (raw s16le mix) and LFE
    /// reuses the center/bass path (the LFE voice runs through a 120 Hz low-pass filter).
    /// </summary>
    public static class AllChannelUpmix
    {
        static readonly string[] Bed71 = { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR" };
        static readonly string[] Bed714 = { "FL", "FR", "FC", "LFE", "BL", "BR", "SL", "SR", "TFL", "TFR", "TBL", "TBR" };

        static readonly Dictionary<string, string[]> Fallbacks = new Dictionary<string, string[]>
        {
            { "FL",  new[] { "FL", "FLC", "FC", "FR" } },
            { "FR",  new[] { "FR", "FRC", "FC", "FL" } },
            { "FC",  new[] { "FC", "FLC", "FRC", "FL", "FR" } },
            { "LFE", new[] { "LFE" } },
            { "BL",  new[] { "BL", "SL", "FL", "FC", "FR" } },
            { "BR",  new[] { "BR", "SR", "FR", "FC", "FL" } },
            { "SL",  new[] { "SL", "BL", "FL", "FC", "FR" } },
            { "SR",  new[] { "SR", "BR", "FR", "FC", "FL" } },
            { "TFL", new[] { "TFL", "TFC", "FL", "FC", "FR" } },
            { "TFR", new[] { "TFR", "TFC", "FR", "FC", "FL" } },
            { "TBL", new[] { "TBL", "TRL", "BL", "SL", "FL", "FC", "FR" } },
            { "TBR", new[] { "TBR", "TRR", "BR", "SR", "FR", "FC", "FL" } },
        };

        static int Pick(Dictionary<string, int> map, string[] candidates, int fallback)
        {
            if (candidates != null)
                for (int i = 0; i < candidates.Length; i++)
                {
                    int idx;
                    if (map.TryGetValue(candidates[i], out idx)) return idx;
                }
            return fallback;
        }

        public static void Expand(List<ChannelInfo> src, string[] srcPaths, string cacheDir,
            out ChannelInfo[] channels, out string[] paths)
        {
            var map = new Dictionary<string, int>();
            for (int i = 0; i < src.Count; i++) map[src[i].name] = i;

            // "Force all channels" always drives the full 7.1.4 bed (12 speakers: 7.1 + 4 height),
            // so even mono/stereo/5.1 content lights up the four ceiling speakers.
            string[] target = Bed714;

            // Wider layouts (9.1.6 etc.) or already-complete beds are left untouched.
            if (src.Count > target.Length)
            {
                channels = src.ToArray(); paths = srcPaths; return;
            }
            bool all = true;
            for (int i = 0; i < target.Length; i++)
                if (!map.ContainsKey(target[i])) { all = false; break; }
            if (all)
            {
                channels = src.ToArray(); paths = srcPaths; return;
            }

            int fl = Pick(map, Fallbacks["FL"], 0);
            int fr = Pick(map, Fallbacks["FR"], 0);

            // Derived center: mono uses itself; stereo/other mixes FL+FR at -6 dB each (average).
            string centerPath = null;
            if (map.ContainsKey("FC")) centerPath = srcPaths[map["FC"]];
            else if (src.Count == 1) centerPath = srcPaths[0];
            else centerPath = MixAverage(srcPaths[fl], srcPaths[fr], Path.Combine(cacheDir, "upmix_fc.pcm"));

            var outCh = new List<ChannelInfo>();
            var outP = new List<string>();
            for (int k = 0; k < target.Length; k++)
            {
                string name = target[k];
                int idx = Pick(map, Fallbacks[name], 0);
                string p;
                if (name == "LFE")
                {
                    int li;
                    if (map.TryGetValue("LFE", out li)) p = srcPaths[li];
                    else p = centerPath; // LFE voice low-passes it at 120 Hz
                }
                else if (name == "FC")
                {
                    p = centerPath;
                }
                else
                {
                    p = idx >= 0 && idx < srcPaths.Length ? srcPaths[idx] : centerPath;
                }
                if (string.IsNullOrEmpty(p)) p = srcPaths[0];

                var ci = new ChannelInfo
                {
                    index = outCh.Count,
                    name = name,
                    isLfe = name == "LFE",
                    position = name == "LFE" ? new Vector3(0f, 0.4f, 2.6f) : ChannelLayout.PositionOf(name),
                };
                outCh.Add(ci);
                outP.Add(p);
            }
            channels = outCh.ToArray();
            paths = outP.ToArray();
        }

        /// <summary>Write (a+b)/2 as raw f32le mono; cached on disk. Returns path to the derived file.</summary>
        static string MixAverage(string pathA, string pathB, string outPath)
        {
            try
            {
                long lenA = new FileInfo(pathA).Length;
                long lenB = new FileInfo(pathB).Length;
                long target = Math.Max(lenA, lenB) & ~3L;
                if (File.Exists(outPath) && new FileInfo(outPath).Length == target && target > 0)
                    return outPath;

                string tmp = outPath + ".tmp";
                const int BLOCK = 1 << 16; // bytes
                byte[] bufA = new byte[BLOCK];
                byte[] bufB = new byte[BLOCK];
                byte[] bufO = new byte[BLOCK];
                using (var fa = new FileStream(pathA, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                using (var fb = new FileStream(pathB, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                using (var fo = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    long total = target;
                    while (total > 0)
                    {
                        int want = (int)Math.Min(BLOCK, total);
                        int na = ReadFull(fa, bufA, want);
                        int nb = ReadFull(fb, bufB, want);
                        int n = Math.Max(na, nb);
                        if (n <= 0) break;
                        for (int i = 0; i < n; i += 4)
                        {
                            float a = i < na ? BitConverter.ToSingle(bufA, i) : 0f;
                            float b = i < nb ? BitConverter.ToSingle(bufB, i) : 0f;
                            float s = (a + b) * 0.5f;
                            if (s > 1f) s = 1f;
                            if (s < -1f) s = -1f;
                            byte[] fbytes = BitConverter.GetBytes(s);
                            bufO[i] = fbytes[0]; bufO[i + 1] = fbytes[1]; bufO[i + 2] = fbytes[2]; bufO[i + 3] = fbytes[3];
                        }
                        fo.Write(bufO, 0, n);
                        total -= n;
                    }
                }
                if (File.Exists(outPath)) File.Delete(outPath);
                File.Move(tmp, outPath);
                Debug.Log("[ST][AllCh] derived center channel -> " + outPath + " (" + target + " bytes)");
                return outPath;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ST][AllCh] MixAverage failed: " + e.Message);
                return pathA;
            }
        }

        static int ReadFull(Stream s, byte[] buf, int count)
        {
            int got = 0;
            while (got < count)
            {
                int r = s.Read(buf, got, count - got);
                if (r <= 0) break;
                got += r;
            }
            return got & ~3;
        }
    }
}
