using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SpatialTheater
{
    public class SubtitleCue { public float start, end; public string text; }

    public static class SubtitleTrack
    {
        public static List<SubtitleCue> Load(string mediaPath)
        {
            var list = new List<SubtitleCue>();
            try
            {
                if (string.IsNullOrEmpty(mediaPath)) return list;
                string srt = Path.ChangeExtension(mediaPath, ".srt");
                if (!File.Exists(srt)) return list;
                string[] lines = File.ReadAllLines(srt, Encoding.UTF8);
                int i = 0;
                while (i < lines.Length)
                {
                    string line = lines[i].Trim();
                    if (line.Contains("-->"))
                    {
                        string[] p = line.Split(new[] { "-->" }, StringSplitOptions.None);
                        float st, en;
                        if (p.Length == 2 && TryTime(p[0].Trim(), out st) && TryTime(p[1].Trim(), out en))
                        {
                            var sb = new StringBuilder();
                            i++;
                            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && !lines[i].Contains("-->"))
                            {
                                if (sb.Length > 0) sb.Append("\n");
                                sb.Append(lines[i].Trim());
                                i++;
                            }
                            list.Add(new SubtitleCue { start = st, end = en, text = sb.ToString() });
                            continue;
                        }
                    }
                    i++;
                }
            }
            catch (Exception e) { UnityEngine.Debug.LogWarning("[ST][Sub] load failed: " + e.Message); }
            return list;
        }

        static bool TryTime(string s, out float t)
        {
            t = 0f;
            string[] hm = s.Replace('.', ',').Split(':');
            if (hm.Length != 3) return false;
            float h, m, sec;
            if (!float.TryParse(hm[0], NumberStyles.Float, CultureInfo.InvariantCulture, out h)) return false;
            if (!float.TryParse(hm[1], NumberStyles.Float, CultureInfo.InvariantCulture, out m)) return false;
            sec = 0f;
            string[] parts = hm[2].Split(',');
            if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out sec)) return false;
            float ms = 0f;
            if (parts.Length > 1) float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out ms);
            t = h * 3600f + m * 60f + sec + ms / 1000f;
            return true;
        }
    }
}
