using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace SpatialTheater
{
    public class DecodeResult
    {
        public bool ok;
        public bool canceled;
        public string error;
        public string dir;
        public string[] pcmPaths;
        public int totalSamples;
        public bool fromCache;
    }

    /// <summary>
    /// Splits a multichannel source into 48k mono raw PCM (f32le, 32-bit float) files, one per channel,
    /// using a single ffmpeg channelsplit call -> %TEMP%/SpatialTheater/&lt;hash&gt;/chN.pcm.
    /// Files are then streamed from disk (see StreamingPcm) so long movies stay memory-flat.
    /// Call Decode() from a worker thread.
    /// </summary>
    public static class Decoder
    {
        const string CacheVersion = "v4-pcmf32";
        public const int SampleRate = 48000;
        /// <summary>Default disk budget for decoded PCM caches (oldest entries are evicted beyond this).</summary>
        public const long CacheQuotaBytes = 16L * 1024 * 1024 * 1024;

        public static string CacheRoot
        {
            get { return Path.Combine(Path.GetTempPath(), "SpatialTheater"); }
        }

        /// <summary>Evict least-recently-used decoded-PCM directories once the cache exceeds quota.
        /// keepDir (the file currently loaded) is never evicted. Safe to call from any thread.</summary>
        public static void CleanupCache(string keepDir = null, long quotaBytes = 0)
        {
            try
            {
                if (quotaBytes <= 0) quotaBytes = CacheQuotaBytes;
                string root = CacheRoot;
                if (!Directory.Exists(root)) return;
                string keep = null;
                if (!string.IsNullOrEmpty(keepDir))
                    keep = Path.GetFullPath(keepDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var entries = new List<KeyValuePair<DirectoryInfo, long>>();
                long total = 0;
                // v41.6: protect directories written in the last 2 minutes (active decode/export).
                DateTime activeCutoff = DateTime.UtcNow.AddSeconds(-120);
                var topDirs = new List<DirectoryInfo>(new DirectoryInfo(root).GetDirectories());
                foreach (var d in topDirs)
                {
                    // v41.6: the ADM export cache holds one large subdirectory per exported film;
                    // count every adm/<hash> separately so old exports can be evicted independently.
                    IEnumerable<DirectoryInfo> items;
                    if (string.Equals(d.Name, "adm", StringComparison.OrdinalIgnoreCase))
                    {
                        try { items = d.GetDirectories(); }
                        catch { continue; }
                    }
                    else items = new[] { d };
                    foreach (var it in items)
                    {
                        string full = Path.GetFullPath(it.FullName).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        long sz = 0;
                        try
                        {
                            foreach (var f in it.EnumerateFiles("*", SearchOption.AllDirectories)) sz += f.Length;
                        }
                        catch { }
                        total += sz;
                        if (keep != null && string.Equals(full, keep, StringComparison.OrdinalIgnoreCase)) continue;
                        try { if (it.LastWriteTimeUtc > activeCutoff) continue; } catch { }
                        entries.Add(new KeyValuePair<DirectoryInfo, long>(it, sz));
                    }
                }
                if (total <= quotaBytes) return;
                entries.Sort((a, b) => a.Key.LastWriteTimeUtc.CompareTo(b.Key.LastWriteTimeUtc)); // oldest first (evict LRU)
                // v41: never evict the most recently used entry (e.g. the last movie played),
                // otherwise a single >quota movie cache was wiped on every startup.
                string newest = entries.Count > 0 ? entries[entries.Count - 1].Key.FullName : null;
                for (int i = 0; i < entries.Count && total > quotaBytes; i++)
                {
                    var d = entries[i].Key;
                    long sz = entries[i].Value;
                    if (newest != null && string.Equals(d.FullName, newest, StringComparison.OrdinalIgnoreCase)) continue;
                    try { d.Delete(true); total -= sz; }
                    catch { }
                }
            }
            catch { }
        }

        /// <summary>Mark a cache directory as recently used (drives LRU eviction).</summary>
        public static void TouchCache(string dir)
        {
            try { if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) Directory.SetLastWriteTimeUtc(dir, DateTime.UtcNow); }
            catch { }
        }

        public static string HashFor(MediaInfo info)
        {
            var fi = new FileInfo(info.path);
            string key = CacheVersion + "|" + info.path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks +
                         "|" + info.channels + "|" + info.layout + "|a" + info.audioStreamIndex;
            using (var md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(key));
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool TryGetCache(MediaInfo info, out string dir, out string[] pcmPaths, out int totalSamples, string suffix = "")
        {
            dir = Path.Combine(CacheRoot, HashFor(info) + suffix);
            pcmPaths = null;
            totalSamples = 0;
            string stamp = Path.Combine(dir, "cache.txt");
            if (!File.Exists(stamp)) return false;
            string text;
            try { text = File.ReadAllText(stamp).Trim(); } catch { return false; }
            string[] parts = text.Split('|');
            if (parts.Length < 3) return false;
            int ch, samples;
            if (!int.TryParse(parts[0], out ch) || ch != info.channels) return false;
            if (parts[1] != info.layout) return false;
            if (!int.TryParse(parts[2], out samples) || samples <= 0) return false;
            long expected = (long)samples * 4L;
            var paths = new string[info.channels];
            for (int i = 0; i < info.channels; i++)
            {
                string p = Path.Combine(dir, "ch" + i + ".pcm");
                if (!File.Exists(p) || new FileInfo(p).Length != expected) return false;
                paths[i] = p;
            }
            pcmPaths = paths;
            totalSamples = samples;
            TouchCache(dir);
            return true;
        }

        /// <summary>Blocking decode (ffmpeg channelsplit -> raw f32le per channel). onProgress receives 0..1.</summary>
        public static DecodeResult Decode(MediaInfo info, Action<float> onProgress, Func<bool> shouldCancel)
        {
            if (info != null && info.ambisonic)
                return DecodeAmbisonic(info, onProgress, shouldCancel);
            var result = new DecodeResult();
            string dir;
            string[] cached;
            int cachedSamples;
            if (TryGetCache(info, out dir, out cached, out cachedSamples) ||
                TryGetCache(info, out dir, out cached, out cachedSamples, "_full"))
            {
                result.ok = true;
                result.dir = dir;
                result.pcmPaths = cached;
                result.totalSamples = cachedSamples;
                result.fromCache = true;
                if (onProgress != null) onProgress(1f);
                return result;
            }

            if (!File.Exists(MediaProbe.FfmpegExe))
            {
                result.error = "缺少 " + MediaProbe.FfmpegExe;
                return result;
            }

            dir = Path.Combine(CacheRoot, HashFor(info));
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
            }
            catch
            {
                // v41.7: the normal cache dir may still be open by the previous progressive player
                // (e.g. toggling "force all channels" while playing); use a separate full-decode dir.
                dir = Path.Combine(CacheRoot, HashFor(info) + "_full");
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.CreateDirectory(dir);
                }
                catch (Exception e)
                {
                    result.error = "无法创建缓存目录: " + e.Message;
                    return result;
                }
            }

            // channelsplit wants the ffmpeg channel layout name.
            // Parenthesized names such as 5.1(side) must be quoted inside the filtergraph.
            string layoutName = info.layout;
            // v40: decode the selected audio stream ordinal (ffmpeg -map 0:a:N)
            string filter;
            if (ChannelLayout.IsKnown(layoutName))
            {
                filter = "[0:a:" + info.audioStreamIndex + "]channelsplit=channel_layout='" + layoutName + "'";
                for (int i = 0; i < info.channels; i++) filter += "[c" + i + "]";
            }
            else
            {
                // v40.8: unknown/custom layout (e.g. 25ch ADM BWF) -> split + pan each channel by index
                var fb = new StringBuilder();
                fb.Append("[0:a:").Append(info.audioStreamIndex).Append("]asplit=").Append(info.channels);
                for (int i = 0; i < info.channels; i++) fb.Append("[s").Append(i).Append("]");
                for (int i = 0; i < info.channels; i++)
                {
                    fb.Append(";[s").Append(i).Append("]pan=mono|c0=c").Append(i).Append("[c").Append(i).Append("]");
                }
                filter = fb.ToString();
            }

            var sb = new StringBuilder();
            sb.Append("-hide_banner -v error -nostats -y -progress pipe:1 -vn -sn -dn ");
            sb.Append("-i ").Append(MediaProbe.Quote(info.path)).Append(" ");
            sb.Append("-filter_complex ").Append(MediaProbe.Quote(filter)).Append(" ");
            for (int i = 0; i < info.channels; i++)
            {
                string outp = Path.Combine(dir, "ch" + i + ".pcm");
                sb.Append("-map \"[c").Append(i).Append("]\" -ac 1 -ar ").Append(SampleRate)
                  .Append(" -c:a pcm_f32le -f f32le ")
                  .Append(MediaProbe.Quote(outp)).Append(" ");
            }

            double duration = info.duration;
            long lastReport = 0;
            string stdout, stderr;
            bool canceled;
            int code = MediaProbe.Run(MediaProbe.FfmpegExe, sb.ToString(), 7200000, line =>
            {
                float p = -1f;
                int eq = line.IndexOf('=');
                if (eq > 0 && duration > 0.01)
                {
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    long us;
                    if ((k == "out_time_us" || k == "out_time_ms") && long.TryParse(v, out us) && us >= 0)
                    {
                        p = (float)Math.Min(1.0, us / 1e6 / duration);
                    }
                    else if (k == "progress" && v == "end")
                    {
                        p = 1f;
                    }
                }
                if (p >= 0f && onProgress != null)
                {
                    long now = Environment.TickCount;
                    if (now - lastReport > 120 || p >= 1f)
                    {
                        lastReport = now;
                        onProgress(p);
                    }
                }
            }, out stdout, out stderr, shouldCancel, out canceled);

            if (canceled)
            {
                result.canceled = true;
                result.error = "已取消";
                TryDeleteDir(dir);
                return result;
            }

            if (code != 0)
            {
                result.error = "ffmpeg 解码失败(" + code + "): " + Trim(stderr, 600);
                TryDeleteDir(dir);
                return result;
            }

            var paths = new string[info.channels];
            long size0 = -1;
            for (int i = 0; i < info.channels; i++)
            {
                string p = Path.Combine(dir, "ch" + i + ".pcm");
                if (!File.Exists(p))
                {
                    result.error = "拆声道输出缺失: " + p;
                    TryDeleteDir(dir);
                    return result;
                }
                long len = new FileInfo(p).Length;
                if (len < 4 || (len & 3) != 0)
                {
                    result.error = "拆声道输出为空: " + p;
                    TryDeleteDir(dir);
                    return result;
                }
                if (size0 < 0) size0 = len;
                else if (len != size0) size0 = Math.Min(size0, len);
                paths[i] = p;
            }

            int totalSamples = (int)(size0 / 4);
            try { File.WriteAllText(Path.Combine(dir, "cache.txt"), info.channels + "|" + info.layout + "|" + totalSamples); }
            catch { }

            result.ok = true;
            result.dir = dir;
            result.pcmPaths = paths;
            result.totalSamples = totalSamples;
            CleanupCache(dir);
            if (onProgress != null) onProgress(1f);
            return result;
        }

        /// <summary>v39: decode AmbiX (4/9/16 ch, ACN/SN3D) to a single interleaved 48k f32le PCM
        /// file (no channelsplit) for Steam Audio's ambisonic decoder.</summary>
        static DecodeResult DecodeAmbisonic(MediaInfo info, Action<float> onProgress, Func<bool> shouldCancel)
        {
            var result = new DecodeResult();
            int nCh = info.channels;
            // SteamAudioAmbisonicSource + Unity AudioClip only accept 4ch FOA (Unity/FMOD rejects 9/16ch clips),
            // so higher-order AmbiX is truncated to its ACN 0..3 (first-order) coefficients for playback.
            int streamCh = 4;
            string dir = Path.Combine(CacheRoot, HashFor(info));
            string pcmPath = Path.Combine(dir, "ambi.pcm");
            string stamp = Path.Combine(dir, "cache.txt");
            if (File.Exists(stamp) && File.Exists(pcmPath))
            {
                try
                {
                    string[] p = File.ReadAllText(stamp).Trim().Split('|');
                    int ch, n;
                    if (p.Length >= 5 && p[0] == "ambi" && p[1] == info.layout && p[4] == "foa" &&
                        int.TryParse(p[2], out ch) && ch == streamCh &&
                        int.TryParse(p[3], out n) && n > 0 &&
                        new FileInfo(pcmPath).Length == (long)n * streamCh * 4L)
                    {
                        result.ok = true; result.dir = dir;
                        result.pcmPaths = new[] { pcmPath };
                        result.totalSamples = n; result.fromCache = true;
                        TouchCache(dir);
                        if (onProgress != null) onProgress(1f);
                        return result;
                    }
                }
                catch { }
            }
            if (!File.Exists(MediaProbe.FfmpegExe))
            {
                result.error = "缺少 " + MediaProbe.FfmpegExe;
                return result;
            }
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
            }
            catch
            {
                dir = Path.Combine(CacheRoot, HashFor(info) + "_full");
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    Directory.CreateDirectory(dir);
                }
                catch (Exception e)
                {
                    result.error = "无法创建缓存目录: " + e.Message;
                    return result;
                }
            }

            var sb = new StringBuilder();
            sb.Append("-hide_banner -v error -nostats -y -progress pipe:1 -vn -sn -dn ");
            sb.Append("-i ").Append(MediaProbe.Quote(info.path)).Append(" ");
            sb.Append("-map 0:a:").Append(info.audioStreamIndex).Append(" ");
            if (nCh > streamCh)
                sb.Append("-af \"pan=4c|c0=c0|c1=c1|c2=c2|c3=c3\" ");
            sb.Append("-ar ").Append(SampleRate).Append(" -c:a pcm_f32le -f f32le ");
            sb.Append(MediaProbe.Quote(pcmPath));

            double duration = info.duration;
            long lastReport = 0;
            string stdout, stderr;
            bool canceled;
            int code = MediaProbe.Run(MediaProbe.FfmpegExe, sb.ToString(), 7200000, line =>
            {
                float pr = -1f;
                int eq = line.IndexOf('=');
                if (eq > 0 && duration > 0.01)
                {
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    long us;
                    if ((k == "out_time_us" || k == "out_time_ms") && long.TryParse(v, out us) && us >= 0)
                        pr = (float)Math.Min(1.0, us / 1e6 / duration);
                    else if (k == "progress" && v == "end") pr = 1f;
                }
                if (pr >= 0f && onProgress != null)
                {
                    long now = Environment.TickCount;
                    if (now - lastReport > 120 || pr >= 1f) { lastReport = now; onProgress(pr); }
                }
            }, out stdout, out stderr, shouldCancel, out canceled);

            if (canceled)
            {
                result.canceled = true; result.error = "已取消";
                TryDeleteDir(dir);
                return result;
            }
            if (code != 0)
            {
                result.error = "ffmpeg AmbiX 解码失败(" + code + "): " + Trim(stderr, 600);
                TryDeleteDir(dir);
                return result;
            }
            long len = File.Exists(pcmPath) ? new FileInfo(pcmPath).Length : 0;
            if (len < 4L * streamCh || (len % (4L * streamCh)) != 0)
            {
                result.error = "AmbiX 解码输出为空或长度异常: " + len;
                TryDeleteDir(dir);
                return result;
            }
            int frames = (int)(len / (4L * streamCh));
            if (nCh > streamCh)
                Debug.Log(string.Format("[ST][Ambi] HOA order={0} ({1}ch) -> FOA 4ch (ACN 0..3 truncation) for SteamAudioAmbisonicSource, frames={2}",
                    info.ambiOrder, nCh, frames));
            try { File.WriteAllText(stamp, "ambi|" + info.layout + "|" + streamCh + "|" + frames + "|foa"); } catch { }
            result.ok = true; result.dir = dir;
            result.pcmPaths = new[] { pcmPath };
            result.totalSamples = frames;
            CleanupCache(dir);
            if (onProgress != null) onProgress(1f);
            return result;
        }

        static void TryDeleteDir(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }

        static string Trim(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            return s.Length <= max ? s : s.Substring(s.Length - max);
        }
    }
}
