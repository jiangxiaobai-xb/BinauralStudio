using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// v41: progressive, segmented PCM decoder.
    /// Instead of decoding a whole movie before playback (which reads the entire 30 GB mkv
    /// container), the source audio is decoded on demand in short segments (15 s), each via
    /// ffmpeg input seeking (-ss/-t) + channelsplit into seg/&lt;k&gt;/chN.pcm.
    /// A background worker decodes the current segment plus a small prefetch window; seeking
    /// past decoded data only needs one new segment. Segments are cached on disk across runs.
    /// </summary>
    public class PcmStore : IDisposable
    {
        public const int SegSeconds = 15;
        public const int SegSamples = SegSeconds * 48000;
        public const int PrefetchAhead = 2;

        public readonly string dir;
        public readonly string segRoot;
        public readonly int channels;
        public readonly long totalSamples;
        public readonly int segCount;
        readonly MediaInfo info;
        readonly bool[] ready;
        readonly object gate = new object();
        readonly List<int> queue = new List<int>();
        // v41.6: failed-segment bookkeeping — without this a failing segment is re-decoded in a
        // tight loop (spawning ffmpeg for every channel again and again + log spam forever).
        readonly int[] failCount;
        readonly DateTime[] retryAt;
        const int MaxSegmentAttempts = 6;
        long hintSample;
        Thread worker;
        volatile bool stop;
        Process currentProc;
        public volatile string error;
        public int underrunBlocks;
        public int segmentsDecoded;

        // per-(channel,segment) open file handles (audio thread only)
        readonly Dictionary<long, FileStream> streams = new Dictionary<long, FileStream>();
        readonly Dictionary<int, long> streamKeys = new Dictionary<int, long>();
        byte[] scratch = new byte[8192 * 4];

        public PcmStore(MediaInfo info)
        {
            this.info = info;
            channels = info.channels;
            double dur = info.duration;
            if (dur <= 0.05) dur = 0.05;
            totalSamples = (long)Math.Round(dur * 48000.0);
            segCount = (int)((totalSamples + SegSamples - 1) / SegSamples);
            dir = Path.Combine(Decoder.CacheRoot, Decoder.HashFor(info));
            segRoot = Path.Combine(dir, "seg");
            ready = new bool[segCount];
            failCount = new int[segCount];
            retryAt = new DateTime[segCount];
            try
            {
                Directory.CreateDirectory(segRoot);
                // keep legacy root chN files out of the way (this store owns the dir now)
                ScanExisting();
            }
            catch (Exception e)
            {
                error = "无法创建缓存目录: " + e.Message;
            }
            if (error == null)
            {
                worker = new Thread(WorkerLoop);
                worker.IsBackground = true;
                worker.Name = "st-pcmstore";
                worker.Start();
            }
        }

        long SegTarget(int k)
        {
            long start = (long)k * SegSamples;
            long rem = totalSamples - start;
            return rem < SegSamples ? rem : SegSamples;
        }

        public string SegDir(int k) { return Path.Combine(segRoot, k.ToString()); }
        string ChPath(int k, int ch) { return Path.Combine(SegDir(k), "ch" + ch + ".pcm"); }

        void ScanExisting()
        {
            for (int k = 0; k < segCount; k++)
            {
                string d = SegDir(k);
                bool ok = Directory.Exists(d);
                if (ok)
                {
                    long want = SegTarget(k) * 4L;
                    for (int c = 0; c < channels; c++)
                    {
                        string p = ChPath(k, c);
                        if (!File.Exists(p) || new FileInfo(p).Length != want) { ok = false; break; }
                    }
                    if (ok && !File.Exists(Path.Combine(d, "ready"))) ok = false;
                }
                if (ok) ready[k] = true;
                else if (Directory.Exists(d))
                {
                    try { Directory.Delete(d, true); } catch { }
                }
            }
        }

        public bool IsReady(int k)
        {
            if (k < 0) return true;
            if (k >= segCount) return true;
            lock (gate) { return ready[k]; }
        }

        public bool ReadyAt(long sample)
        {
            if (sample < 0) sample = 0;
            int k = (int)(sample / SegSamples);
            return IsReady(k);
        }

        public void Hint(long sample)
        {
            if (sample < 0) sample = 0;
            lock (gate)
            {
                hintSample = sample;
                Monitor.PulseAll(gate);
            }
        }

        public void Ensure(long sample)
        {
            if (sample < 0) sample = 0;
            int k = (int)(sample / SegSamples);
            if (k >= segCount) return;
            lock (gate)
            {
                hintSample = sample;
                // An explicit seek/play request retries a segment that previously failed.
                if (failCount[k] > 0)
                {
                    failCount[k] = 0;
                    retryAt[k] = DateTime.MinValue;
                    error = null;
                }
                if (!ready[k] && !queue.Contains(k)) queue.Add(k);
                Monitor.PulseAll(gate);
            }
        }

        public string[] SegmentPaths(int k)
        {
            var arr = new string[channels];
            for (int c = 0; c < channels; c++) arr[c] = ChPath(k, c);
            return arr;
        }

        void WorkerLoop()
        {
            while (!stop)
            {
                int task = -1;
                lock (gate)
                {
                    DateTime now = DateTime.UtcNow;
                    while (queue.Count > 0)
                    {
                        int k = queue[0];
                        queue.RemoveAt(0);
                        if (k >= 0 && k < segCount && !ready[k] &&
                            failCount[k] < MaxSegmentAttempts &&
                            (failCount[k] == 0 || now >= retryAt[k])) { task = k; break; }
                    }
                    if (task < 0)
                    {
                        int h = (int)(hintSample / SegSamples);
                        for (int d = 0; d <= PrefetchAhead; d++)
                        {
                            int k = h + d;
                            if (k >= 0 && k < segCount && !ready[k] &&
                                failCount[k] < MaxSegmentAttempts &&
                                (failCount[k] == 0 || now >= retryAt[k])) { task = k; break; }
                        }
                    }
                    if (task < 0)
                    {
                        Monitor.Wait(gate, 400);
                        continue;
                    }
                }
                if (stop) break;
                string err;
                bool ok = DecodeSegment(task, out err);
                lock (gate)
                {
                    if (ok)
                    {
                        ready[task] = true;
                        segmentsDecoded++;
                        failCount[task] = 0;
                        retryAt[task] = DateTime.MinValue;
                        error = null;
                    }
                    else if (!stop)
                    {
                        failCount[task]++;
                        int n = failCount[task];
                        if (n >= MaxSegmentAttempts)
                        {
                            retryAt[task] = DateTime.MaxValue;
                            try { string d = SegDir(task); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
                        }
                        else
                        {
                            // exponential backoff: 2, 4, 8, 16, 30 s
                            int delay = n <= 1 ? 2 : n == 2 ? 4 : n == 3 ? 8 : n == 4 ? 16 : 30;
                            retryAt[task] = DateTime.UtcNow.AddSeconds(delay);
                        }
                        error = err;
                        if (n == 1 || n >= MaxSegmentAttempts)
                            UnityEngine.Debug.LogWarning(string.Format(
                                "[ST][PcmStore] segment {0} failed ({1}/{2}, {3}): {4}", task, n, MaxSegmentAttempts,
                                n >= MaxSegmentAttempts ? "giving up until next seek" : "retry in " + (retryAt[task] - DateTime.UtcNow).TotalSeconds.ToString("0") + "s",
                                err));
                    }
                    Monitor.PulseAll(gate);
                }
            }
        }

        static string Quote(string s) { return MediaProbe.Quote(s); }

        bool DecodeSegment(int k, out string err)
        {
            err = null;
            string d = SegDir(k);
            long startSample = (long)k * SegSamples;
            long target = SegTarget(k);
            double startSec = startSample / 48000.0;
            double durSec = target / 48000.0;
            try
            {
                if (Directory.Exists(d)) Directory.Delete(d, true);
                Directory.CreateDirectory(d);
            }
            catch (Exception e) { err = "mkdir: " + e.Message; return false; }

            string layoutName = info.layout;
            string filter;
            if (ChannelLayout.IsKnown(layoutName))
            {
                filter = "[0:a:" + info.audioStreamIndex + "]channelsplit=channel_layout='" + layoutName + "'";
                for (int i = 0; i < channels; i++) filter += "[c" + i + "]";
            }
            else
            {
                var fb = new StringBuilder();
                fb.Append("[0:a:").Append(info.audioStreamIndex).Append("]asplit=").Append(channels);
                for (int i = 0; i < channels; i++) fb.Append("[s").Append(i).Append("]");
                for (int i = 0; i < channels; i++)
                    fb.Append(";[s").Append(i).Append("]pan=mono|c0=c").Append(i).Append("[c").Append(i).Append("]");
                filter = fb.ToString();
            }

            var sb = new StringBuilder();
            sb.Append("-hide_banner -v error -nostats -y ");
            if (startSample > 0)
                sb.Append("-ss ").Append(startSec.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
            sb.Append("-t ").Append(durSec.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
            sb.Append("-i ").Append(Quote(info.path)).Append(' ');
            sb.Append("-filter_complex ").Append(Quote(filter)).Append(' ');
            for (int i = 0; i < channels; i++)
            {
                sb.Append("-map \"[c").Append(i).Append("]\" -ac 1 -ar 48000 -c:a pcm_f32le -f f32le ")
                  .Append(Quote(ChPath(k, i))).Append(' ');
            }

            int code = RunFfmpeg(sb.ToString(), out err);
            if (stop) return false;
            if (code != 0) { if (string.IsNullOrEmpty(err)) err = "ffmpeg exit " + code; return false; }

            long wantBytes = target * 4L;
            try
            {
                for (int c = 0; c < channels; c++)
                {
                    string p = ChPath(k, c);
                    if (!File.Exists(p))
                    {
                        using (var tf = new FileStream(p, FileMode.Create, FileAccess.Write)) { }
                    }
                    var fi = new FileInfo(p);
                    if (fi.Length < wantBytes)
                    {
                        using (var fs2 = new FileStream(p, FileMode.Open, FileAccess.Write))
                        {
                            fs2.SetLength(wantBytes);
                        }
                    }
                    else if (fi.Length > wantBytes)
                    {
                        using (var fs2 = new FileStream(p, FileMode.Open, FileAccess.Write))
                        {
                            fs2.SetLength(wantBytes);
                        }
                    }
                }
                File.WriteAllText(Path.Combine(d, "ready"), "1");
            }
            catch (Exception e) { err = "post: " + e.Message; return false; }
            return true;
        }

        int RunFfmpeg(string args, out string err)
        {
            var sbErr = new StringBuilder();
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = MediaProbe.FfmpegExe,
                    Arguments = args,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                };
                using (var p = new Process { StartInfo = psi })
                {
                    p.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) { lock (sbErr) sbErr.AppendLine(e.Data); }
                    };
                    p.Start();
                    currentProc = p;
                    p.BeginErrorReadLine();
                    while (!p.WaitForExit(100))
                    {
                        if (stop)
                        {
                            try { p.Kill(); } catch { }
                            break;
                        }
                    }
                    try { p.WaitForExit(2000); } catch { }
                    currentProc = null;
                    err = sbErr.ToString().Trim();
                    try { return p.HasExited ? p.ExitCode : -1; } catch { return -1; }
                }
            }
            catch (Exception e)
            {
                err = e.Message;
                return -1;
            }
        }

        /// <summary>Audio-thread read; zero-fills missing segments and returns the frames actually available.</summary>
        public int Read(int ch, long contentPos, float[] data, int dataOffset, int count)
        {
            for (int i = 0; i < count; i++) data[dataOffset + i] = 0f;
            long p = contentPos;
            if (p < 0) p = 0;
            int written = 0;
            int remain = count;
            int off = dataOffset;
            while (remain > 0 && p < totalSamples)
            {
                int k = (int)(p / SegSamples);
                long within = p - (long)k * SegSamples;
                long segT = SegTarget(k);
                if (!IsReady(k))
                {
                    Ensure(p);
                    underrunBlocks++;
                    break;
                }
                long avail = segT - within;
                int take = (int)Math.Min((long)remain, avail);
                int got = ReadSeg(ch, k, within, take, data, off);
                written += got; off += got; p += got; remain -= got;
                if (got < take) break;
            }
            return written;
        }

        int ReadSeg(int ch, int k, long within, int count, float[] data, int dataOffset)
        {
            lock (gate)
            {
                long key = (long)k * 1000L + ch;
                long oldKey;
                if (streamKeys.TryGetValue(ch, out oldKey) && oldKey != key)
                {
                    FileStream oldFs;
                    if (streams.TryGetValue(oldKey, out oldFs))
                    {
                        try { oldFs.Dispose(); } catch { }
                        streams.Remove(oldKey);
                    }
                }
                FileStream fs;
                if (!streams.TryGetValue(key, out fs))
                {
                    try
                    {
                        fs = new FileStream(ChPath(k, ch), FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024);
                        streams[key] = fs;
                        streamKeys[ch] = key;
                    }
                    catch { return 0; }
                }
                long wantBytes = within * 4L;
                int need = count;
                if (scratch.Length < need * 4) scratch = new byte[need * 4];
                try
                {
                    if (fs.Position != wantBytes) fs.Position = wantBytes;
                    int got = 0;
                    long want = (long)need * 4;
                    while (got < want)
                    {
                        int r = fs.Read(scratch, got, (int)(want - got));
                        if (r <= 0) break;
                        got += r;
                    }
                    int frames = got / 4;
                    for (int i = 0; i < frames; i++)
                        data[dataOffset + i] = BitConverter.ToSingle(scratch, i * 4);
                    return frames;
                }
                catch { return 0; }
            }
        }

        public void Dispose()
        {
            stop = true;
            lock (gate) { Monitor.PulseAll(gate); }
            try { if (currentProc != null) { try { currentProc.Kill(); } catch { } } } catch { }
            try { if (worker != null) worker.Join(1500); } catch { }
            lock (gate)
            {
                foreach (var kv in streams) { try { kv.Value.Dispose(); } catch { } }
                streams.Clear();
                streamKeys.Clear();
            }
        }
    }
}
