using System;
using System.IO;
using UnityEngine;
using UnityEngine.Video;

namespace SpatialTheater
{
    /// <summary>
    /// Thin wrapper around Unity's built-in VideoPlayer. Renders into a RenderTexture that is
    /// applied to the screen material. Audio is muted here (audioOutputMode=None) — sound comes
    /// from the ffmpeg channelsplit -> HRTF pipeline. Drop-in replaceable if a third-party
    /// player (e.g. UMP) is adopted later.
    /// </summary>
    public class VideoSurface : MonoBehaviour
    {
        public RenderTexture TargetTexture { get; private set; }
        public Material ScreenMaterial { get; private set; }
        public string FilePath { get; private set; }
        public bool Opened { get; private set; }
        public bool IsPrepared { get; private set; }
        public bool Ended { get; private set; }
        public string LastError { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public bool AutoPlayOnPrepare = false;

        VideoPlayer player;

        public bool IsPlaying { get { return player != null && player.isPlaying; } }

        public double Time
        {
            get { return (player != null && player.isPrepared) ? player.time : 0.0; }
        }

        public double Length
        {
            get { return (player != null && player.isPrepared) ? player.length : 0.0; }
        }

        public static bool IsVideoExtension(string path)
        {
            string e = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            return e == ".mp4" || e == ".mov" || e == ".webm" || e == ".m4v";
        }

        public void Init(int width, int height, Material screenMaterial)
        {
            Width = width;
            Height = height;
            ScreenMaterial = screenMaterial;

            TargetTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            TargetTexture.name = "VideoRT_" + width + "x" + height;
            TargetTexture.filterMode = FilterMode.Bilinear;
            TargetTexture.wrapMode = TextureWrapMode.Clamp;
            TargetTexture.Create();
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = TargetTexture;
            GL.Clear(true, true, Color.black);
            RenderTexture.active = prev;
            ScreenMaterial.mainTexture = TargetTexture;

            player = GetComponent<VideoPlayer>();
            if (player == null) player = gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.source = VideoSource.Url;
            player.renderMode = VideoRenderMode.RenderTexture;
            player.targetTexture = TargetTexture;
            player.audioOutputMode = VideoAudioOutputMode.None;
            player.isLooping = false;
            player.skipOnDrop = true;
            player.waitForFirstFrame = true;
            player.prepareCompleted += OnPrepared;
            player.errorReceived += OnError;
            player.started += OnStarted;
            player.loopPointReached += OnLoopPoint;
            player.seekCompleted += OnSeekCompleted;

            Debug.Log(string.Format("[ST][Video] Init renderTexture={0}x{1} (com.audioOutputMode=None)",
                width, height));
        }

        public bool Open(string path)
        {
            if (player == null || string.IsNullOrEmpty(path)) return false;
            try
            {
                AutoPlayOnPrepare = false;
                player.Stop();
                FilePath = path;
                Opened = true;
                IsPrepared = false;
                Ended = false;
                LastError = null;
                player.url = path.Replace('\\', '/');
                player.Prepare();
                Debug.Log("[ST][Video] Open -> " + path + " (prepare requested)");
                return true;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogError("[ST][Video] Open failed: " + e.Message);
                return false;
            }
        }

        public void Clear()
        {
            if (player != null)
            {
                try { player.Stop(); } catch { }
            }
            FilePath = null;
            Opened = false;
            IsPrepared = false;
            Ended = false;
            LastError = null;
            Debug.Log("[ST][Video] Cleared (no video)");
        }

        public void Play()
        {
            if (player == null) return;
            if (!Opened) return;
            if (IsPrepared)
            {
                player.Play();
                Debug.Log("[ST][Video] Play() at t=" + player.time.ToString("F2"));
            }
            else
            {
                AutoPlayOnPrepare = true;
                Debug.Log("[ST][Video] Play() deferred until prepared");
            }
        }

        public void Pause()
        {
            if (player != null && IsPrepared && player.isPlaying)
            {
                player.Pause();
                Debug.Log("[ST][Video] Pause() at t=" + player.time.ToString("F2"));
            }
        }

        public void Seek(double t)
        {
            if (player == null || !IsPrepared) return;
            double len = player.length;
            if (len > 0.1 && t > len - 0.1) t = len - 0.1;
            if (t < 0) t = 0;
            player.time = t;
            Debug.Log("[ST][Video] Seek -> " + t.ToString("F2") + "s");
        }

        void OnPrepared(VideoPlayer p)
        {
            IsPrepared = true;
            Ended = false;
            Debug.Log(string.Format("[ST][Video] Prepared {0}x{1} fps={2:F2} length={3:F2}s url={4}",
                p.width, p.height, p.frameRate, p.length, FilePath));
            if (AutoPlayOnPrepare && p.isPlaying == false)
            {
                AutoPlayOnPrepare = false;
                p.Play();
                Debug.Log("[ST][Video] Play() (deferred) at t=" + p.time.ToString("F2"));
            }
        }

        void OnError(VideoPlayer p, string msg)
        {
            LastError = msg;
            IsPrepared = false;
            Debug.LogError("[ST][Video] Error: " + msg + " (" + (FilePath ?? "?") + ")");
        }

        void OnStarted(VideoPlayer p)
        {
            Debug.Log(string.Format("[ST][Video] Started playing t={0:F2} renderTexture={1}x{2}",
                p.time, Width, Height));
        }

        void OnLoopPoint(VideoPlayer p)
        {
            Ended = true;
            Debug.Log("[ST][Video] Reached end at t=" + p.time.ToString("F2"));
        }

        void OnSeekCompleted(VideoPlayer p)
        {
            Debug.Log("[ST][Video] Seek completed t=" + p.time.ToString("F2"));
        }
    }
}
