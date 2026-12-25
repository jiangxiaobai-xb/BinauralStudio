using System;
using System.IO;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// Disk-backed mono 48k f32le (32-bit float) PCM stream consumed by AudioClip.Create(..., stream=true).
    /// Keeps memory flat regardless of file length. Supports per-channel calibration delay
    /// (output frame k plays content frame k - delaySamples; leading frames are silence) and
    /// computes a per-block RMS for the UI level meter.
    /// </summary>
    public class StreamingPcm
    {
        public const int SampleRate = 48000;
        public readonly int totalSamples;
        public readonly string path;
        readonly PcmStore store;          // v41: progressive segmented source (null = single file)
        readonly int storeChannel;
        public int delaySamples;          // mutable at runtime (calibration trim)

        // v41.22: live (network) PCM source (e.g. embedded web browser audio). When set, the clip's
        // PCMReaderCallback is provided by liveClipFactory and no file/store is read.
        public bool live;
        public int liveChannel;
        public static Func<int, AudioClip> liveClipFactory;

        readonly object gate = new object();
        FileStream fs;
        byte[] bytes = new byte[4096 * 2];
        long contentPos = 0;              // next content sample to emit (may be negative at start)
        float lastRms = 0f;
        long readCalls = 0;
        long underruns = 0;

        public StreamingPcm(string path, int totalSamples, int delaySamples)
        {
            this.path = path;
            this.totalSamples = totalSamples;
            this.delaySamples = delaySamples;
            if (!string.IsNullOrEmpty(path) && path.StartsWith("live:"))
            {
                live = true;
                if (path.StartsWith("live:M"))
                {
                    int mi;
                    liveChannel = int.TryParse(path.Substring(6), out mi) ? mi : 0;
                }
                else
                {
                    liveChannel = path.EndsWith(":R") ? 1 : (path.EndsWith(":C") ? 2 : 0);
                }
            }
        }

        public StreamingPcm(PcmStore store, int channel, int totalSamples, int delaySamples)
        {
            this.store = store;
            this.storeChannel = channel;
            this.path = "seg:" + channel;
            this.totalSamples = totalSamples;
            this.delaySamples = delaySamples;
        }

        public float LastBlockRms { get { return lastRms; } }
        public long ReadCalls { get { return readCalls; } }
        public long Underruns { get { return underruns; } }

        public long Position
        {
            get { lock (gate) { return contentPos; } }
        }

        public AudioClip CreateClip()
        {
            if (live)
            {
                if (liveClipFactory != null) return liveClipFactory(liveChannel);
                return AudioClip.Create("st_live_silence_" + liveChannel, totalSamples, 1, SampleRate, true);
            }
            return AudioClip.Create("st_stream_" + Path.GetFileNameWithoutExtension(path),
                totalSamples, 1, SampleRate, true, OnRead);
        }

        /// <summary>Seek the content timeline to content sample (delay is applied on top automatically).</summary>
        public void Seek(long contentSample)
        {
            if (live) return;
            lock (gate)
            {
                contentPos = Math.Max(0, contentSample) - delaySamples;
            }
        }

        void Open()
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 64, FileOptions.None);
        }

        void OnRead(float[] data)
        {
            if (store != null)
            {
                lock (gate)
                {
                    readCalls++;
                    int n = data.Length;
                    int written = 0;
                    if (contentPos < 0)
                    {
                        int zeros = (int)Math.Min((long)n, -contentPos);
                        for (int i = 0; i < zeros; i++) data[i] = 0f;
                        contentPos += zeros;
                        written = zeros;
                    }
                    int need = n - written;
                    if (need > 0)
                    {
                        long remain = totalSamples - contentPos;
                        int ask = (int)Math.Max(0L, Math.Min((long)need, remain));
                        if (ask > 0)
                        {
                            int got = store.Read(storeChannel, contentPos, data, written, ask);
                            contentPos += got;
                        }
                        for (int i = written + ask; i < n; i++) data[i] = 0f;
                        if (ask < need) contentPos = totalSamples; // past end
                    }
                    double sum = 0;
                    for (int i = 0; i < n; i++) sum += data[i] * data[i];
                    lastRms = (float)Math.Sqrt(sum / Math.Max(1, n));
                }
                return;
            }
            lock (gate)
            {
                readCalls++;
                int n = data.Length;
                if (fs == null)
                {
                    try { Open(); }
                    catch { for (int i = 0; i < n; i++) data[i] = 0f; lastRms = 0f; return; }
                }
                int written = 0;

                // leading silence while the delay line fills
                if (contentPos < 0)
                {
                    int zeros = (int)Math.Min((long)n, -contentPos);
                    for (int i = 0; i < zeros; i++) data[i] = 0f;
                    contentPos += zeros;
                    written = zeros;
                }

                int need = n - written;
                if (need > 0)
                {
                    long wantBytes = contentPos * 4L;
                    if (wantBytes < 0) wantBytes = 0;
                    try
                    {
                        if (fs.Position != wantBytes) fs.Position = wantBytes;
                        if (bytes.Length < need * 4) bytes = new byte[need * 4];
                        int got = 0;
                        long want = (long)need * 4;
                        while (got < want)
                        {
                            int r = fs.Read(bytes, got, (int)(want - got));
                            if (r <= 0) break;
                            got += r;
                        }
                        int frames = got / 4;
                        for (int i = 0; i < frames; i++)
                        {
                            data[written + i] = BitConverter.ToSingle(bytes, i * 4);
                        }
                        for (int i = written + frames; i < n; i++) data[i] = 0f;
                        if (frames < need) underruns++;
                        contentPos += frames;
                        if (frames < need) contentPos = totalSamples; // stop spinning at EOF
                    }
                    catch
                    {
                        for (int i = written; i < n; i++) data[i] = 0f;
                    }
                }

                double sum = 0;
                for (int i = 0; i < n; i++) sum += data[i] * data[i];
                lastRms = (float)Math.Sqrt(sum / Math.Max(1, n));
            }
        }

        public void Close()
        {
            lock (gate)
            {
                if (fs != null)
                {
                    try { fs.Dispose(); } catch { }
                    fs = null;
                }
            }
        }
    }
}
