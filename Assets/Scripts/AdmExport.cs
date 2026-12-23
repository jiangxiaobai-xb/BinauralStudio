using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v40.9: automatic Atmos (E-AC-3 JOC / TrueHD) -> ADM BWF export via ffmpeg + oadec.
    /// v41.3: ffmpeg (strip elementary stream) is piped straight into oadec's stdin, so the
    /// two stages overlap instead of running back-to-back (and no 300 MB+ stream file is
    /// written). Falls back to the old two-file path if the pipe fails.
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

            string outBase = Path.Combine(dir, "adm");
            bool truehd = string.Equals(info.codec, "truehd", StringComparison.OrdinalIgnoreCase);
            string ffInputArgs = "-hide_banner -v error -nostats -y -i " + MediaProbe.Quote(info.path) +
                                 " -map 0:a:" + audioOrdinal + " -vn -sn -dn -c:a copy -f " + (truehd ? "truehd" : "eac3");
            string oadecArgs = "decode --format adm -p 3 -o " + MediaProbe.Quote(outBase) + " -";

            if (status != null) status("剥离音轨并导出 ADM（首次 1–2 分钟，之后秒开）…");
            bool canceled;
            bool ok = RunPipe(ffInputArgs, oadecArgs, shouldCancel, out error, out canceled);
            if (canceled) { error = "已取消"; return null; }
            if (!ok)
            {
                UnityEngine.Debug.LogWarning("[ST][ADM] pipe export failed (" + error + ") -> fallback to file mode");
                if (status != null) status("剥离 Atmos 音轨…");
                ok = RunFileMode(ffInputArgs, outBase, streamPathFor(dir, truehd), shouldCancel, out error, out canceled);
                if (canceled) { error = "已取消"; return null; }
            }
            if (!ok)
            {
                if (string.IsNullOrEmpty(error)) error = "ADM 导出失败";
                return null;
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
            return wav;
        }

        static string streamPathFor(string dir, bool truehd)
        {
            return Path.Combine(dir, truehd ? "stream.thd" : "stream.eac3");
        }

        static void KillSafe(Process p)
        {
            try { if (p != null && !p.HasExited) p.Kill(); } catch { }
        }

        /// <summary>ffmpeg writes the elementary stream to stdout, copied straight into oadec's stdin.</summary>
        static bool RunPipe(string ffInputArgs, string oadecArgs, Func<bool> shouldCancel, out string error, out bool canceled)
        {
            error = null; canceled = false;
            Process pf = null, po = null;
            try
            {
                var psiF = new ProcessStartInfo(MediaProbe.FfmpegExe, ffInputArgs + " pipe:1")
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                    CreateNoWindow = true
                };
                var psiO = new ProcessStartInfo(OadecExe, oadecArgs)
                {
                    UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
                    RedirectStandardError = true, CreateNoWindow = true
                };
                pf = Process.Start(psiF);
                po = Process.Start(psiO);
                if (pf == null || po == null) { error = "无法启动 ffmpeg/oadec"; return false; }

                var fErrTask = pf.StandardError.ReadToEndAsync();
                var oErrTask = po.StandardError.ReadToEndAsync();
                var oOutTask = po.StandardOutput.ReadToEndAsync();

                Stream src = pf.StandardOutput.BaseStream;
                Stream dst = po.StandardInput.BaseStream;
                byte[] buf = new byte[131072];
                bool stop = false;
                while (!stop)
                {
                    if (shouldCancel != null && shouldCancel()) { canceled = true; break; }
                    int n = src.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    dst.Write(buf, 0, n);
                }
                try { dst.Flush(); } catch { }
                try { po.StandardInput.Close(); } catch { }
                if (canceled)
                {
                    KillSafe(pf); KillSafe(po);
                    error = "已取消";
                    return false;
                }

                // wait for both processes (oadec writes the big WAV, so this can take a while)
                var sw = Stopwatch.StartNew();
                while (!po.HasExited)
                {
                    if (shouldCancel != null && shouldCancel())
                    {
                        canceled = true; KillSafe(pf); KillSafe(po); error = "已取消"; return false;
                    }
                    if (sw.ElapsedMilliseconds > 3600000L) { KillSafe(pf); KillSafe(po); error = "导出超时"; return false; }
                    po.WaitForExit(200);
                }
                if (!pf.HasExited) pf.WaitForExit(5000);
                string oerr = ""; try { oerr = oErrTask.Result; } catch { }
                string ferr = ""; try { ferr = fErrTask.Result; } catch { }
                if (po.ExitCode != 0)
                {
                    error = "oadec 导出失败(" + po.ExitCode + "): " + Trim(string.IsNullOrEmpty(oerr) ? ferr : oerr, 300);
                    return false;
                }
                // ffmpeg may report a broken pipe if oadec stopped early; oadec's success is what matters
                return true;
            }
            catch (Exception e)
            {
                KillSafe(pf); KillSafe(po);
                error = "管道导出异常: " + e.Message;
                return false;
            }
            finally
            {
                try { if (pf != null) pf.Dispose(); } catch { }
                try { if (po != null) po.Dispose(); } catch { }
            }
        }

        /// <summary>Legacy two-step fallback: strip to a temp file, then run oadec on it.</summary>
        static bool RunFileMode(string ffInputArgs, string outBase, string streamPath, Func<bool> shouldCancel, out string error, out bool canceled)
        {
            error = null; canceled = false;
            if (!File.Exists(streamPath) || new FileInfo(streamPath).Length < 1024)
            {
                string args = ffInputArgs + " " + MediaProbe.Quote(streamPath);
                string stdout, stderr;
                int code = MediaProbe.Run(MediaProbe.FfmpegExe, args, 1800000, null, out stdout, out stderr, shouldCancel, out canceled);
                if (canceled) { error = "已取消"; return false; }
                if (code != 0 || !File.Exists(streamPath) || new FileInfo(streamPath).Length < 1024)
                {
                    error = "剥离音轨失败(" + code + "): " + Trim(stderr, 400);
                    return false;
                }
            }
            string oargs = "decode --format adm -p 3 -o " + MediaProbe.Quote(outBase) + " " + MediaProbe.Quote(streamPath);
            string so, se;
            int rc = MediaProbe.Run(OadecExe, oargs, 3600000, null, out so, out se, shouldCancel, out canceled);
            if (canceled) { error = "已取消"; return false; }
            if (rc != 0) { error = "oadec 导出失败(" + rc + "): " + Trim(se, 400); return false; }
            try { File.Delete(streamPath); } catch { }
            return true;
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
