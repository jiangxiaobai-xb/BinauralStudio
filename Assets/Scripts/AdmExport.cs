using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v40.9: automatic Atmos (E-AC-3 JOC / TrueHD) -> ADM BWF export via ffmpeg + oadec.
    /// ffmpeg strips the selected audio stream to a raw elementary stream, then
    /// oadec.exe decode --format adm writes a 25ch ADM BWF (axml/chna) that AdmBwf parses.
    /// The exported WAV is cached under %TEMP%/SpatialTheater/adm/<hash>/adm.wav.
    /// </summary>
    public static class AdmExport
    {
        public static string OadecExe
        {
            get { return Path.Combine(MediaProbe.FfmpegDir, "oadec.exe"); }
        }

        public static bool Available
        {
            get { return File.Exists(OadecExe) && File.Exists(MediaProbe.FfmpegExe); }
        }

        public static string Prepare(MediaInfo info, int audioOrdinal, Action<string> status, Func<bool> shouldCancel, out string error)
        {
            error = null;
            if (info == null || string.IsNullOrEmpty(info.path) || !File.Exists(info.path))
            {
                error = "源文件不存在";
                return null;
            }
            if (!File.Exists(OadecExe))
            {
                error = "缺少 oadec.exe";
                return null;
            }
            if (!File.Exists(MediaProbe.FfmpegExe))
            {
                error = "缺少 ffmpeg.exe";
                return null;
            }

            string dir = Path.Combine(Path.Combine(Decoder.CacheRoot, "adm"), HashFor(info.path, audioOrdinal));
            string wav = Path.Combine(dir, "adm.wav");
            try
            {
                if (File.Exists(wav) && new FileInfo(wav).Length > 4096 && AdmBwf.TryLoad(wav) != null)
                {
                    if (status != null) status("ADM 缓存命中");
                    return wav;
                }
            }
            catch { }

            // rough disk space guard: ADM WAV (~25ch*3B*48k/s) + decoded PCM cache (~25ch*4B*48k/s)
            try
            {
                double dur = Math.Max(1.0, info.duration);
                double need = dur * 48000.0 * 25.0 * 7.0 * 1.15;
                string root = Path.GetPathRoot(Path.GetFullPath(Decoder.CacheRoot));
                if (!string.IsNullOrEmpty(root))
                {
                    var drive = new DriveInfo(root);
                    if (drive.IsReady && drive.AvailableFreeSpace < need + 2L * 1024 * 1024 * 1024)
                    {
                        error = string.Format("磁盘空间不足（需要约 {0:F1} GB，剩余 {1:F1} GB）",
                            need / 1073741824.0, drive.AvailableFreeSpace / 1073741824.0);
                        return null;
                    }
                }
            }
            catch { }

            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
            }
            catch (Exception e)
            {
                error = "无法创建导出目录: " + e.Message;
                return null;
            }

            // ---- 1) strip the selected audio stream to a raw elementary stream
            bool truehd = string.Equals(info.codec, "truehd", StringComparison.OrdinalIgnoreCase);
            string streamPath = Path.Combine(dir, truehd ? "stream.thd" : "stream.eac3");
            if (!File.Exists(streamPath) || new FileInfo(streamPath).Length < 1024)
            {
                if (status != null) status("剥离 Atmos 音轨…");
                string args = "-hide_banner -v error -nostats -y -i " + MediaProbe.Quote(info.path) +
                              " -map 0:a:" + audioOrdinal + " -vn -sn -dn -c:a copy -f " + (truehd ? "truehd" : "eac3") +
                              " " + MediaProbe.Quote(streamPath);
                string stdout, stderr;
                bool canceled;
                int code = MediaProbe.Run(MediaProbe.FfmpegExe, args, 1800000, null, out stdout, out stderr, shouldCancel, out canceled);
                if (canceled) { error = "已取消"; return null; }
                if (code != 0 || !File.Exists(streamPath) || new FileInfo(streamPath).Length < 1024)
                {
                    error = "剥离音轨失败(" + code + "): " + Trim(stderr, 400);
                    return null;
                }
            }

            // ---- 2) oadec: elementary stream -> ADM BWF (object presentation, 25ch)
            if (status != null) status("导出 ADM 对象数据…");
            string outBase = Path.Combine(dir, "adm");
            string oargs = "decode --format adm -p 3 -o " + MediaProbe.Quote(outBase) + " " + MediaProbe.Quote(streamPath);
            {
                string stdout, stderr;
                bool canceled;
                int code = MediaProbe.Run(OadecExe, oargs, 3600000, null, out stdout, out stderr, shouldCancel, out canceled);
                if (canceled) { error = "已取消"; return null; }
                if (code != 0)
                {
                    error = "oadec 导出失败(" + code + "): " + Trim(stderr, 400);
                    return null;
                }
            }
            if (!File.Exists(wav) || new FileInfo(wav).Length < 4096)
            {
                error = "oadec 未生成 ADM WAV";
                return null;
            }
            if (AdmBwf.TryLoad(wav) == null)
            {
                error = "ADM 元数据解析失败";
                return null;
            }
            try { File.Delete(streamPath); } catch { }
            return wav;
        }

        static string HashFor(string path, int audioOrdinal)
        {
            var fi = new FileInfo(path);
            string key = "adm-v1|" + path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks + "|a" + audioOrdinal;
            using (var md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(key));
                var sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        static string Trim(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim().Replace("\r", " ");
            return s.Length <= n ? s : s.Substring(0, n) + "…";
        }
    }
}
