using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SpatialTheater
{
    public class MediaInfo
    {
        public bool ok;
        public string error;
        public string path;
        public int channels;
        public int sampleRate = 48000;
        public float duration;
        public string codec;
        public string rawLayout;
        public string layout;      // normalized layout key
        public bool supported;
        public string title, artist, album;
        public string Meta { get { return string.Join(" · ", new System.Collections.Generic.List<string>(new[] { artist, title, album }).FindAll(x => !string.IsNullOrEmpty(x)).ToArray()); } }
    }

    /// <summary>Wraps ffprobe.exe. Runs synchronously; call from a worker thread.</summary>
    public static class MediaProbe
    {
        [Serializable]
        class ProbeStream
        {
            public string codec_name;
            public string sample_rate;
            public string channel_layout;
            public int channels;
            public string duration;
        }

        [Serializable] class ProbeTags { public string title, artist, album; }
        [Serializable] class ProbeFormat
        {
            public string duration;
            public ProbeTags tags;
        }

        [Serializable]
        class ProbeResult
        {
            public ProbeStream[] streams;
            public ProbeFormat format;
        }

        public static string FfmpegDir
        {
            get { return System.IO.Path.Combine(Application.streamingAssetsPath, "ffmpeg"); }
        }

        public static string FfmpegExe { get { return System.IO.Path.Combine(FfmpegDir, "ffmpeg.exe"); } }
        public static string FfprobeExe { get { return System.IO.Path.Combine(FfmpegDir, "ffprobe.exe"); } }

        public static MediaInfo Probe(string filePath)
        {
            var info = new MediaInfo { path = filePath };
            if (string.IsNullOrEmpty(filePath) || !System.IO.File.Exists(filePath))
            {
                info.error = "文件不存在: " + filePath;
                return info;
            }
            if (!System.IO.File.Exists(FfprobeExe))
            {
                info.error = "缺少 " + FfprobeExe;
                return info;
            }

            string args = "-v error -select_streams a:0 " +
                          "-show_entries stream=channels,channel_layout,sample_rate,duration,codec_name " +
                          "-show_entries format=duration:format_tags=title,artist,album -of json " + Quote(filePath);
            string stdout, stderr;
            int code = Run(FfprobeExe, args, 30000, null, out stdout, out stderr);
            if (code != 0)
            {
                info.error = "ffprobe 失败(" + code + "): " + (stderr ?? "").Trim();
                return info;
            }

            ProbeResult res = null;
            try { res = JsonUtility.FromJson<ProbeResult>(stdout); }
            catch (Exception e) { info.error = "解析 ffprobe 输出失败: " + e.Message; return info; }

            if (res == null || res.streams == null || res.streams.Length == 0)
            {
                info.error = "文件中没有音频流";
                return info;
            }

            ProbeStream s = res.streams[0];
            info.codec = s.codec_name;
            info.rawLayout = s.channel_layout;
            info.channels = s.channels;
            int sr;
            if (int.TryParse(s.sample_rate, out sr) && sr > 0) info.sampleRate = sr;

            float dur;
            if (float.TryParse(s.duration, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out dur) && dur > 0f)
                info.duration = dur;
            else if (res.format != null && float.TryParse(res.format.duration,
                         System.Globalization.NumberStyles.Float,
                         System.Globalization.CultureInfo.InvariantCulture, out dur) && dur > 0f)
                info.duration = dur;

            if (info.channels <= 0)
            {
                info.error = "无法确定声道数";
                return info;
            }

            info.layout = ChannelLayout.Normalize(info.rawLayout, info.channels);
            if (res.format != null && res.format.tags != null)
            {
                info.title = res.format.tags.title;
                info.artist = res.format.tags.artist;
                info.album = res.format.tags.album;
            }
            info.supported = ChannelLayout.IsKnown(info.layout);
            if (!info.supported)
            {
                info.layout = string.IsNullOrEmpty(info.layout) ? ("custom-" + info.channels) : info.layout;
                // fall back to generic per-channel mapping instead of failing outright
                info.supported = true;
                info.error = "非常见布局，按通用顺序处理";
            }
            info.ok = true;
            return info;
        }

        public static string Quote(string s)
        {
            if (s == null) return "\"\"";
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        /// <summary>Runs a console process, capturing output. Safe to call from any thread.</summary>
        public static int Run(string exe, string args, int timeoutMs, Action<string> onStdoutLine,
            out string stdout, out string stderr)
        {
            bool canceled;
            return Run(exe, args, timeoutMs, onStdoutLine, out stdout, out stderr, null, out canceled);
        }

        /// <summary>Runs a console process; polls cancel() every 100 ms and kills it when requested.</summary>
        public static int Run(string exe, string args, int timeoutMs, Action<string> onStdoutLine,
            out string stdout, out string stderr, Func<bool> cancel, out bool canceled)
        {
            canceled = false;
            var outBuf = new StringBuilder();
            var errBuf = new StringBuilder();
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = System.IO.Path.GetDirectoryName(exe) ?? "."
                };
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (sender, e) =>
                    {
                        if (e.Data == null) return;
                        lock (outBuf) outBuf.AppendLine(e.Data);
                        if (onStdoutLine != null)
                        {
                            try { onStdoutLine(e.Data); } catch { }
                        }
                    };
                    p.ErrorDataReceived += (sender, e) =>
                    {
                        if (e.Data == null) return;
                        lock (errBuf) errBuf.AppendLine(e.Data);
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    var sw = Stopwatch.StartNew();
                    bool timedOut = false;
                    while (true)
                    {
                        if (p.WaitForExit(100)) break;
                        if (cancel != null && cancel())
                        {
                            canceled = true;
                            try { p.Kill(); } catch { }
                            break;
                        }
                        if (timeoutMs > 0 && sw.ElapsedMilliseconds > timeoutMs)
                        {
                            timedOut = true;
                            try { p.Kill(); } catch { }
                            break;
                        }
                    }
                    try { p.WaitForExit(); } catch { }
                    stdout = outBuf.ToString();
                    stderr = errBuf.ToString();
                    if (timedOut) return -9;
                    if (canceled) return -2;
                    return p.ExitCode;
                }
            }
            catch (Exception e)
            {
                stdout = outBuf.ToString();
                stderr = errBuf.ToString() + "\n" + e.Message;
                return -1;
            }
        }
    }
}
