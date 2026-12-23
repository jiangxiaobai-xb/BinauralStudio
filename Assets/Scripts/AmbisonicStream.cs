using System;
using System.IO;
using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// Disk-backed interleaved multi-channel 48k f32le PCM stream (4/9/16 channels for
    /// AmbiX ambisonics order 1/2/3), consumed by AudioClip.Create(..., stream=true).
    /// Keeps memory flat and supports frame-accurate seeking.
    /// </summary>
    public class AmbisonicStream
    {
        public const int SampleRate = 48000;
        public readonly string path;
        public readonly int totalFrames;
        public readonly int channels;

        readonly object gate = new object();
        FileStream fs;
        byte[] bytes = new byte[4096 * 4 * 4];
        long framePos = 0;
        float lastRms = 0f;
        long readCalls = 0;
        long underruns = 0;

        public AmbisonicStream(string path, int totalFrames, int channels)
        {
            this.path = path;
            this.totalFrames = Mathf.Max(0, totalFrames);
            this.channels = Mathf.Max(1, channels);
        }

        public float LastBlockRms { get { return lastRms; } }
        public long ReadCalls { get { return readCalls; } }
        public long Underruns { get { return underruns; } }
        public long Position { get { lock (gate) { return framePos; } } }

        public AudioClip CreateClip()
        {
            return AudioClip.Create("st_ambi_" + channels + "ch", totalFrames, channels, SampleRate, true, OnRead);
        }

        public void Seek(long frame)
        {
            lock (gate)
            {
                framePos = Math.Max(0, Math.Min(frame, totalFrames));
            }
        }

        void Open()
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 64, FileOptions.None);
        }

        void OnRead(float[] data)
        {
            lock (gate)
            {
                readCalls++;
                int n = data.Length;
                int ch = channels;
                for (int i = 0; i < n; i++) data[i] = 0f;
                if (fs == null)
                {
                    try { Open(); }
                    catch { lastRms = 0f; return; }
                }
                long byteOff = framePos * ch * 4L;
                if (byteOff >= fs.Length) { lastRms = 0f; return; }
                int framesWanted = n / ch;
                long framesAvail = (fs.Length - byteOff) / (ch * 4L);
                int frames = (int)Math.Min((long)framesWanted, framesAvail);
                int wantBytes = frames * ch * 4;
                if (wantBytes > bytes.Length) bytes = new byte[wantBytes];
                try
                {
                    fs.Seek(byteOff, SeekOrigin.Begin);
                    int got = 0;
                    while (got < wantBytes)
                    {
                        int r = fs.Read(bytes, got, wantBytes - got);
                        if (r <= 0) break;
                        got += r;
                    }
                    if (got < wantBytes)
                    {
                        frames = got / (ch * 4);
                        wantBytes = frames * ch * 4;
                        underruns++;
                    }
                    Buffer.BlockCopy(bytes, 0, data, 0, wantBytes);
                }
                catch
                {
                    lastRms = 0f;
                    return;
                }
                framePos += frames;
                // block RMS over all channels for diagnostics
                float sum = 0f;
                int count = wantBytes / 4;
                for (int i = 0; i < count; i++) sum += data[i] * data[i];
                lastRms = count > 0 ? Mathf.Sqrt(sum / count) : 0f;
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
