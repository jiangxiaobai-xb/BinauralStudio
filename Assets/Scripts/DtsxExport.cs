using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v41.16: DTS / DTS:X support through the open-source harletty CLI.
    /// ffmpeg extracts the DTS(-HD MA / DTS:X) stream, harletty decodes it to DAMF
    /// (.atmos / .atmos.audio / .atmos.metadata), then DamfAdm converts that to a
    /// standard ADM BWF WAV which the existing ADM playback pipeline can load.
    /// Cached under %TEMP%/SpatialTheater/dtsx/<hash>/adm.wav.
    /// </summary>
    public static class DtsxExport
    {
        public static string HarlettyExe
        {
            get { return Path.Combine(MediaProbe.FfmpegDir, "harletty.exe"); }
        }

        public static bool Available
        {
            get { return File.Exists(HarlettyExe) && File.Exists(MediaProbe.FfmpegExe); }
        }

        public static string Prepare(MediaInfo info, int audioOrdinal, Action<string> status, Func<bool> shouldCancel, out string error)
        {
            error = null;
            if (info == null || string.IsNullOrEmpty(info.path) || !File.Exists(info.path))
            {
                error = "源文件不存在";
                return null;
            }
            if (!File.Exists(HarlettyExe))
            {
                error = "缺少 harletty.exe";
                return null;
            }
            if (!File.Exists(MediaProbe.FfmpegExe))
            {
                error = "缺少 ffmpeg.exe";
                return null;
            }

            string dir = Path.Combine(Path.Combine(Decoder.CacheRoot, "dtsx"), HashFor(info.path, audioOrdinal));
            string wav = Path.Combine(dir, "adm.wav");
            try
            {
                if (File.Exists(wav) && new FileInfo(wav).Length > 4096 && AdmBwf.TryLoad(wav) != null)
                {
                    if (status != null) status("DTS:X 缓存命中");
                    return wav;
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

            string stream = Path.Combine(dir, "stream.dts");
            string outBase = Path.Combine(dir, "out");
            string outAtmos = outBase + ".atmos";
            string outCaf = outBase + ".atmos.audio";

            bool canceled;
            string stdout, stderr;
            try
            {
                if (status != null) status("剥离 DTS / DTS:X 音轨…");
                string ffArgs = "-hide_banner -v error -nostats -y -i " + MediaProbe.Quote(info.path) +
                                " -map 0:a:" + audioOrdinal + " -vn -sn -dn -c:a copy -f dts " + MediaProbe.Quote(stream);
                int fc = MediaProbe.Run(MediaProbe.FfmpegExe, ffArgs, 0, null, out stdout, out stderr, shouldCancel, out canceled);
                if (canceled) { error = "已取消"; return null; }
                if (fc != 0 || !File.Exists(stream) || new FileInfo(stream).Length < 1024)
                {
                    error = "ffmpeg 提取 DTS 音轨失败: " + TrimErr(stderr);
                    return null;
                }

                if (status != null) status("解码 DTS:X（首次较慢，之后秒开）…");
                string hArgs = "decode --codec dts --format caf --output-path " + MediaProbe.Quote(outBase) + " " + MediaProbe.Quote(stream);
                int hc = MediaProbe.Run(HarlettyExe, hArgs, 0, null, out stdout, out stderr, shouldCancel, out canceled);
                if (canceled) { error = "已取消"; return null; }
                if (hc != 0 || !File.Exists(outAtmos) || !File.Exists(outCaf))
                {
                    error = "harletty 解码失败: " + TrimErr(stderr);
                    return null;
                }

                if (status != null) status("转换为 ADM BWF…");
                string convErr;
                if (!DamfAdm.Convert(outAtmos, wav, out convErr))
                {
                    error = "DAMF 转 ADM 失败: " + (convErr ?? "unknown");
                    return null;
                }
                if (!File.Exists(wav) || new FileInfo(wav).Length < 4096 || AdmBwf.TryLoad(wav) == null)
                {
                    error = "DAMF 转 ADM 后校验失败";
                    return null;
                }
            }
            catch (Exception e)
            {
                error = "DTS:X 导出异常: " + e.Message;
                return null;
            }

            // The ADM WAV is the cache; drop the large intermediate audio stream / CAF.
            try { if (File.Exists(stream)) File.Delete(stream); } catch { }
            try { if (File.Exists(outCaf)) File.Delete(outCaf); } catch { }
            return wav;
        }

        static string TrimErr(string s)
        {
            if (string.IsNullOrEmpty(s)) return "unknown";
            s = s.Trim();
            if (s.Length > 300) s = s.Substring(s.Length - 300);
            return s.Replace("\r", " ").Replace("\n", " ");
        }

        static string HashFor(string path, int audioOrdinal)
        {
            using (var sha = SHA1.Create())
            {
                byte[] b = Encoding.UTF8.GetBytes((path ?? "") + "|" + audioOrdinal);
                byte[] h = sha.ComputeHash(b);
                var sb = new StringBuilder();
                for (int i = 0; i < 10; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
