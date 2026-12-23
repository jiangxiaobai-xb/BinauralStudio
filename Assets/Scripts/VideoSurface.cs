using System;
using System.IO;
using UnityEngine;
using UnityEngine.Video;
using LibVLCSharp;

namespace SpatialTheater
{
    /// <summary>
    /// Video output for the big screen. v40: primary backend is VLCUnity (LibVLC, supports
    /// mkv / ts / m2ts / HEVC + hardware decode); if the native plugin cannot be loaded we
    /// fall back to Unity's built-in VideoPlayer (mp4/webm only).
    /// Audio is always muted here — sound comes from the ffmpeg channelsplit -> HRTF pipeline.
    ///
    /// The screen material always samples a RenderTexture. Unity VideoPlayer renders straight
    /// into our fixed TargetTexture; the VLC plugin produces its own RenderTexture at the
    /// video's native size, so we point the material's mainTexture at it (no extra 4K blit)
    /// and restore TargetTexture (black) when there is no video.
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

        // ---- v40 debug/config: flip can be forced from the command line (-vlcflipx / -vlcflipy)
        // VLC's texture comes out both vertically and horizontally flipped in our Unity setup,
        // so both flips default to ON. Flags -vlcnoflipx / -vlcnoflipy disable them.
        public static bool FlipX = !ParseFlag("-vlcnoflipx");
        public static bool FlipY = !ParseFlag("-vlcnoflipy");

        // ---- backends
        bool useVlc;
        bool useUnity;
        VLCMediaPlayer vlc;
        MediaPlayer vlcMp;
        GameObject vlcGo;
        VideoPlayer player;

        // native libvlc callbacks only set these flags; they are consumed on the main thread
        volatile bool vlcEndedFlag;
        volatile bool vlcErrorFlag;
        string vlcErrorText;
        float vlcOpenTime;

        public bool IsPlaying
        {
            get
            {
                if (useVlc) return vlcMp != null && vlcMp.IsPlaying;
                return player != null && player.isPlaying;
            }
        }

        public double Time
        {
            get
            {
                if (useVlc) return (vlc != null && IsPrepared) ? vlc.Time / 1000.0 : 0.0;
                return (player != null && player.isPrepared) ? player.time : 0.0;
            }
        }

        public double Length
        {
            get
            {
                if (useVlc)
                {
                    if (vlc == null) return 0.0;
                    long l = vlc.Duration;
                    if (l <= 0 && vlcMp != null) l = vlcMp.Length;
                    return l > 0 ? l / 1000.0 : 0.0;
                }
                return (player != null && player.isPrepared) ? player.length : 0.0;
            }
        }

        static bool ParseFlag(string name)
        {
            try
            {
                foreach (string a in Environment.GetCommandLineArgs())
                    if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        /// <summary>Debug: read the current screen texture back into a PNG (for colour diagnostics).</summary>
        public byte[] SnapshotPng()
        {
            Texture src = ScreenMaterial != null ? ScreenMaterial.mainTexture : null;
            if (src == null) return null;
            RenderTexture rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32);
            RenderTexture prev = RenderTexture.active;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var tex = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            byte[] png = tex.EncodeToPNG();
            Destroy(tex);
            return png;
        }

        public static bool IsVideoExtension(string path)
        {
            string e = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            return e == ".mp4" || e == ".mov" || e == ".webm" || e == ".m4v"
                || e == ".mkv" || e == ".ts" || e == ".m2ts" || e == ".avi"
                || e == ".flv" || e == ".wmv" || e == ".mpg" || e == ".mpeg";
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
            ResetAspect();

            if (!TryInitVlc())
                InitUnityPlayer();

            Debug.Log(string.Format("[ST][Video] Init renderTexture={0}x{1} backend={2} flipX={3} flipY={4}",
                width, height, useVlc ? "vlc" : "unity", FlipX, FlipY));
        }

        // ---------------------------------------------------------------- VLC backend
        bool TryInitVlc()
        {
            try
            {
                if (!VLCBootstrap.EnsureInitialized())
                {
                    Debug.Log("[ST][Video] vlc unavailable -> fallback (" + (VLCBootstrap.Error ?? "not initialized") + ")");
                    return false;
                }

                // AddComponent runs Awake immediately, and Awake creates the LibVLC instance with
                // libVLCArguments — so the object must be created inactive, configured, then activated.
                vlcGo = new GameObject("VLCBackend");
                vlcGo.transform.SetParent(transform, false);
                vlcGo.SetActive(false);
                vlc = vlcGo.AddComponent<VLCMediaPlayer>();
                vlc.playOnAwake = false;
                vlc.useUnityAudio = false;
                vlc.flipTextureX = FlipX;
                vlc.flipTextureY = FlipY;
                vlc.logPlayerActivity = false;
                vlc.libVLCArguments = new[]
                {
                    "--no-audio",
                    "--no-video-title-show",
                    "--no-snapshot-preview",
                    "--quiet",
                    "--avcodec-hw=d3d11va",
                };
                vlcGo.SetActive(true); // -> Awake() -> CreateLibVLC() + CreateMediaPlayer()

                vlcMp = vlc.MediaPlayer;
                if (vlcMp == null) throw new Exception("VLC MediaPlayer is null after Awake");
                vlcMp.EncounteredError += OnVlcEncounteredError;
                vlc.OnTextureResized += OnVlcTextureResized;

                useVlc = true;
                useUnity = false;
                Debug.Log("[ST][Video] backend=vlc libvlcDir=" + VLCBootstrap.LibDirectory);
                return true;
            }
            catch (Exception e)
            {
                Debug.Log("[ST][Video] vlc unavailable -> fallback (" + e.GetType().Name + ": " + e.Message + ")");
                try { if (vlc != null) { vlc.OnTextureResized -= OnVlcTextureResized; vlc.enabled = false; } } catch { }
                try { if (vlcGo != null) Destroy(vlcGo); } catch { }
                vlc = null;
                vlcMp = null;
                useVlc = false;
                return false;
            }
        }

        void OnVlcEncounteredError(object sender, EventArgs e)
        {
            vlcErrorFlag = true;
            vlcErrorText = "libvlc encountered an error";
        }

        void OnVlcTextureResized(RenderTexture rt)
        {
            // main thread (invoked from VLCMediaPlayer.Update)
            if (useVlc && ScreenMaterial != null && rt != null)
            {
                ScreenMaterial.mainTexture = rt;
                ApplyAspect(rt.width, rt.height);
                Debug.Log("[ST][Video] texture resized -> " + rt.width + "x" + rt.height);
            }
        }

        // ---- v40.7 aspect-fit: fit the video into the 16:9 screen quad, letterbox/pillarbox the rest
        static readonly float ScreenAR = RoomBuilder.ScreenWidth / RoomBuilder.ScreenHeight;
        int aspectW = -1, aspectH = -1;

        void ApplyAspect(int tw, int th)
        {
            if (ScreenMaterial == null) return;
            if (tw <= 0 || th <= 0 || (tw == aspectW && th == aspectH)) return;
            aspectW = tw; aspectH = th;
            float ar = (float)tw / th;
            float sx = 1f, sy = 1f;
            if (ar > ScreenAR) sy = ScreenAR / ar;       // wider than screen -> bars top/bottom
            else if (ar < ScreenAR) sx = ar / ScreenAR;  // taller than screen -> bars left/right
            float invx = 1f / sx, invy = 1f / sy;
            ScreenMaterial.SetVector("_Aspect", new Vector4(invx, invy, 0.5f - 0.5f * invx, 0.5f - 0.5f * invy));
            Debug.Log(string.Format("[ST][Video] aspect {0}x{1} (ar={2:F3}) -> content {3:F3}x{4:F3} of screen", tw, th, ar, sx, sy));
        }

        void ResetAspect()
        {
            aspectW = aspectH = -1;
            if (ScreenMaterial != null) ScreenMaterial.SetVector("_Aspect", new Vector4(1f, 1f, 0f, 0f));
        }

        /// <summary>Called from Update: moves VLC native flags into the public state, on the main thread.</summary>
        void Update()
        {
            if (!useVlc) return;

            // LibVLCSharp here has no EndReached event; derive end-of-media from the state.
            if (!vlcEndedFlag && IsPrepared && !Ended && vlcMp != null && vlcMp.State == VLCState.Stopped)
                vlcEndedFlag = true;

            if (vlcEndedFlag)
            {
                vlcEndedFlag = false;
                if (IsPrepared && !Ended)
                {
                    Ended = true;
                    Debug.Log("[ST][Video] Reached end at t=" + Time.ToString("F2"));
                }
            }
            if (vlcErrorFlag)
            {
                vlcErrorFlag = false;
                LastError = vlcErrorText;
                IsPrepared = false;
                Debug.LogError("[ST][Video] Error: " + LastError + " (" + (FilePath ?? "?") + ")");
            }

            if (!IsPrepared)
            {
                bool ready = vlcMp != null && Length > 0.01;
                if (ready)
                {
                    IsPrepared = true;
                    Ended = false;
                    Debug.Log(string.Format("[ST][Video] Prepared (vlc) length={0:F2}s url={1}",
                        Length, FilePath));
                    if (AutoPlayOnPrepare)
                    {
                        AutoPlayOnPrepare = false;
                        Play();
                        Debug.Log("[ST][Video] Play() (deferred) at t=" + Time.ToString("F2"));
                    }
                }
                else if (Opened && vlcOpenTime > 0f && UnityEngine.Time.unscaledTime - vlcOpenTime > 15f)
                {
                    vlcOpenTime = 0f;
                    LastError = "vlc open timeout";
                    Debug.LogError("[ST][Video] Error: vlc open timeout (" + (FilePath ?? "?") + ")");
                }
            }

            // keep the screen material on the plugin's RenderTexture (it is recreated on resize)
            if (ScreenMaterial != null && vlc != null)
            {
                RenderTexture rt = vlc.OutputTexture;
                if (rt != null && ScreenMaterial.mainTexture != rt)
                {
                    ScreenMaterial.mainTexture = rt;
                    ApplyAspect(rt.width, rt.height);
                    Debug.Log("[ST][Video] OutputTexture -> " + rt.width + "x" + rt.height);
                }
                else if (rt != null)
                {
                    ApplyAspect(rt.width, rt.height);
                }
            }
        }

        // ---------------------------------------------------------------- Unity VideoPlayer fallback
        void InitUnityPlayer()
        {
            useUnity = true;
            player = GetComponent<VideoPlayer>();
            if (player == null) player = gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.source = VideoSource.Url;
            player.renderMode = VideoRenderMode.RenderTexture;
            player.targetTexture = TargetTexture;
            player.aspectRatio = VideoAspectRatio.FitInside;   // letterbox inside the RT (our shader adds none for unity backend)
            player.audioOutputMode = VideoAudioOutputMode.None;
            player.isLooping = false;
            player.skipOnDrop = true;
            player.waitForFirstFrame = true;
            player.prepareCompleted += OnPrepared;
            player.errorReceived += OnError;
            player.started += OnStarted;
            player.loopPointReached += OnLoopPoint;
            player.seekCompleted += OnSeekCompleted;
        }

        // ---------------------------------------------------------------- public API
        public bool Open(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (!useVlc && !useUnity) return false;
            try
            {
                AutoPlayOnPrepare = false;
                FilePath = path;
                Opened = true;
                IsPrepared = false;
                Ended = false;
                LastError = null;
                vlcEndedFlag = false;
                vlcErrorFlag = false;
                vlcErrorText = null;
                vlcOpenTime = 0f;

                if (useVlc)
                {
                    // start paused: playback is driven by the audio clock (see TheaterBootstrap.Update)
                    vlc.Open(path, ":start-paused");
                    vlcOpenTime = UnityEngine.Time.unscaledTime;
                    Debug.Log("[ST][Video] Open -> " + path + " (vlc, paused)");
                    return true;
                }
                player.Stop();
                player.url = path.Replace('\\', '/');
                player.Prepare();
                Debug.Log("[ST][Video] Open -> " + path + " (prepare requested)");
                return true;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogError("[ST][Video] Open failed: " + e.Message);
                if (useVlc) return OpenFallback(path);
                return false;
            }
        }

        /// <summary>VLC failed at Open time (e.g. VLCException) -> switch to Unity VideoPlayer and retry.</summary>
        bool OpenFallback(string path)
        {
            Debug.Log("[ST][Video] vlc unavailable -> fallback (" + LastError + ")");
            try
            {
                if (vlc != null) { vlc.OnTextureResized -= OnVlcTextureResized; vlc.enabled = false; }
                if (vlcGo != null) { Destroy(vlcGo); vlcGo = null; }
            }
            catch { }
            useVlc = false;
            vlc = null;
            vlcMp = null;
            if (ScreenMaterial != null) ScreenMaterial.mainTexture = TargetTexture;
            ResetAspect();
            if (!useUnity) InitUnityPlayer();
            return Open(path);
        }

        public void Clear()
        {
            try
            {
                if (useVlc) { if (vlc != null) vlc.Stop(); }
                else if (player != null) player.Stop();
            }
            catch { }
            if (ScreenMaterial != null && TargetTexture != null) ScreenMaterial.mainTexture = TargetTexture;
            ResetAspect();
            FilePath = null;
            Opened = false;
            IsPrepared = false;
            Ended = false;
            LastError = null;
            vlcEndedFlag = false;
            vlcErrorFlag = false;
            Debug.Log("[ST][Video] Cleared (no video)");
        }

        public void Play()
        {
            if (!Opened) return;
            if (useVlc)
            {
                if (vlcMp == null) return;
                try
                {
                    if (IsPrepared || vlcMp.Length > 0 || vlcMp.IsPlaying)
                    {
                        vlc.Play();
                        Debug.Log("[ST][Video] Play() at t=" + Time.ToString("F2"));
                    }
                    else
                    {
                        AutoPlayOnPrepare = true;
                        Debug.Log("[ST][Video] Play() deferred until prepared");
                    }
                }
                catch (Exception e)
                {
                    LastError = e.Message;
                    Debug.LogError("[ST][Video] Play failed: " + e.Message);
                }
                return;
            }
            if (player == null) return;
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
            if (useVlc)
            {
                if (vlc != null && vlcMp != null && vlcMp.IsPlaying)
                {
                    try { vlc.Pause(); } catch { }
                    Debug.Log("[ST][Video] Pause() at t=" + Time.ToString("F2"));
                }
                return;
            }
            if (player != null && IsPrepared && player.isPlaying)
            {
                player.Pause();
                Debug.Log("[ST][Video] Pause() at t=" + player.time.ToString("F2"));
            }
        }

        public void Seek(double t)
        {
            if (!IsPrepared) return;
            if (useVlc)
            {
                if (vlc == null) return;
                try
                {
                    double len = Length;
                    if (len > 0.1 && t > len - 0.1) t = len - 0.1;
                    if (t < 0) t = 0;
                    vlc.SetTime((long)Math.Round(t * 1000.0));
                    Debug.Log("[ST][Video] Seek -> " + t.ToString("F2") + "s (vlc)");
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[ST][Video] Seek failed: " + e.Message);
                }
                return;
            }
            if (player == null) return;
            double plen = player.length;
            if (plen > 0.1 && t > plen - 0.1) t = plen - 0.1;
            if (t < 0) t = 0;
            player.time = t;
            Debug.Log("[ST][Video] Seek -> " + t.ToString("F2") + "s");
        }

        // ---------------------------------------------------------------- Unity VideoPlayer callbacks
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
