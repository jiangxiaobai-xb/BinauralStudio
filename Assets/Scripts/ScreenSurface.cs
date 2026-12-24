using UnityEngine;

namespace SpatialTheater
{
    /// <summary>
    /// The front-wall screen: a big unlit quad fed by VideoSurface's RenderTexture,
    /// plus a static placeholder (TextMesh) shown when there is no video.
    /// </summary>
    public class ScreenSurface : MonoBehaviour
    {
        public VideoSurface video;
        public Renderer screenRenderer;
        TextMesh title, note, subtitle;
        bool subtitleActive;
        public bool hidePlaceholder;
        Material screenMat;
        bool bgActive;
        Texture2D bgTex;
        static Texture2D defaultBackdrop;

        public void Build(Transform parent, int rtWidth, int rtHeight)
        {
            var mats = TheaterAssets.Mats;

            // screen quad (faces -Z, i.e. towards the listener)
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Screen";
            quad.transform.SetParent(parent, false);
            quad.transform.position = new Vector3(0f, RoomBuilder.ScreenCenterY, RoomBuilder.ScreenZ);
            quad.transform.localScale = new Vector3(RoomBuilder.ScreenWidth, RoomBuilder.ScreenHeight, 1f);
            var col = quad.GetComponent<Collider>();
            if (col != null) Destroy(col);
            // v40.7: dedicated screen shader with aspect-fit (_Aspect) letterbox/pillarbox support
            Shader vs = Resources.Load<Shader>("VideoScreen");
            if (vs == null) vs = Shader.Find("SpatialTheater/VideoScreen");
            Material baseMat = vs != null ? new Material(vs) : (mats.videoScreen != null ? mats.videoScreen : TheaterAssets.MakeUnlit());
            screenMat = new Material(baseMat);
            screenMat.name = "ScreenRuntimeMat";
            screenRenderer = quad.GetComponent<Renderer>();
            screenRenderer.sharedMaterial = screenMat;

            // VideoSurface lives on its own child object
            var vgo = new GameObject("VideoSurface");
            vgo.transform.SetParent(transform, false);
            video = vgo.AddComponent<VideoSurface>();
            video.Init(rtWidth, rtHeight, screenMat);

            // placeholder text
            title = MakeText("SPATIAL THEATER", 100, 0.034f, new Vector3(0f, 2.05f, RoomBuilder.ScreenZ - 0.03f));
            note = MakeText("未播放视频 · 按 O 选择音频 / 视频文件", 48, 0.036f, new Vector3(0f, 1.55f, RoomBuilder.ScreenZ - 0.03f));
            subtitle = MakeText("", 60, 0.026f, new Vector3(0f, 0.72f, RoomBuilder.ScreenZ - 0.05f));
            subtitle.color = new Color(1f, 1f, 1f, 1f);
            subtitle.gameObject.SetActive(false);
            Debug.Log("[ST][Screen] Built screen " + RoomBuilder.ScreenWidth + "x" + RoomBuilder.ScreenHeight +
                      "m at z=" + RoomBuilder.ScreenZ);
        }

        TextMesh MakeText(string text, int fontSize, float charSize, Vector3 pos)
        {
            var go = new GameObject("Placeholder_" + fontSize);
            go.transform.SetParent(transform, false);
            go.transform.position = pos;
            var tm = go.AddComponent<TextMesh>();
            tm.font = UiKit.Font;
            tm.fontSize = fontSize;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.85f, 0.9f, 1f, 1f);
            tm.text = text;
            go.AddComponent<Billboard>();
            return tm;
        }

        public void SetSubtitle(string text)
        {
            if (subtitle == null) return;
            bool on = !string.IsNullOrEmpty(text);
            subtitleActive = on;
            if (subtitle.gameObject.activeSelf != on) subtitle.gameObject.SetActive(on);
            if (on) subtitle.text = text;
        }

        public void SetPlaceholder(string headline, string subline)
        {
            if (title != null) title.text = headline;
            if (note != null) note.text = subline;
        }

        // ---- v41.27: static background image on the screen (live line-in / browser modes)
        public bool BackgroundActive { get { return bgActive; } }

        public void ShowBackground(Texture2D tex)
        {
            if (screenMat == null || tex == null) return;
            bgTex = tex;
            bgActive = true;
            ApplyBackground(tex);
        }

        void ApplyBackground(Texture2D tex)
        {
            if (screenMat == null || tex == null) return;
            screenMat.mainTexture = tex;
            float ar = (float)tex.width / Mathf.Max(1, tex.height);
            float sx = 1f, sy = 1f;
            if (ar > ScreenAR) sy = ScreenAR / ar;
            else if (ar < ScreenAR) sx = ar / ScreenAR;
            float invx = 1f / sx, invy = 1f / sy;
            screenMat.SetVector("_Aspect", new Vector4(invx, invy, 0.5f - 0.5f * invx, 0.5f - 0.5f * invy));
        }

        const float ScreenAR = RoomBuilder.ScreenWidth / RoomBuilder.ScreenHeight;

        public void ClearBackground()
        {
            if (!bgActive) return;
            bgActive = false;
            bgTex = null;
            if (screenMat != null)
            {
                if (video != null && video.TargetTexture != null) screenMat.mainTexture = video.TargetTexture;
                screenMat.SetVector("_Aspect", new Vector4(1f, 1f, 0f, 0f));
            }
        }

        public static Texture2D DefaultBackdrop()
        {
            if (defaultBackdrop != null) return defaultBackdrop;
            int w = 640, h = 360;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.name = "ST_DefaultBackdrop";
            t.wrapMode = TextureWrapMode.Clamp;
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float fy = (float)y / (h - 1);
                for (int x = 0; x < w; x++)
                {
                    float fx = (float)x / (w - 1);
                    // deep night-blue -> violet vertical gradient
                    Color top = new Color(0.035f, 0.045f, 0.115f);
                    Color bot = new Color(0.085f, 0.030f, 0.120f);
                    Color c = Color.Lerp(bot, top, fy);
                    // soft teal/violet glow near the horizon
                    float dx = (fx - 0.5f) * 1.6f;
                    float dy = fy - 0.32f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float glow = Mathf.Clamp01(1f - d / 0.55f);
                    glow = glow * glow * 0.55f;
                    c.r += glow * 0.16f;
                    c.g += glow * 0.32f;
                    c.b += glow * 0.42f;
                    // faint stars (deterministic)
                    float hsh = Mathf.Sin(x * 12.9898f + y * 78.233f) * 43758.5453f;
                    hsh = hsh - Mathf.Floor(hsh);
                    if (hsh > 0.9975f && fy > 0.35f) c += new Color(0.35f, 0.4f, 0.5f) * (0.4f + 0.6f * fy);
                    // vignette
                    float vx = (fx - 0.5f) * 2f, vy = (fy - 0.5f) * 2f;
                    float vig = 1f - 0.35f * Mathf.Clamp01(vx * vx * 0.55f + vy * vy * 0.55f);
                    c.r *= vig; c.g *= vig; c.b *= vig;
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            }
            t.SetPixels(px);
            t.Apply(false, false);
            defaultBackdrop = t;
            return t;
        }

        void Update()
        {
            bool hasVideo = video != null && video.Opened && video.IsPrepared;
            bool showPlaceholder = !hasVideo && !hidePlaceholder && !subtitleActive && !bgActive;
            if (title != null && title.gameObject.activeSelf != showPlaceholder) title.gameObject.SetActive(showPlaceholder);
            if (note != null && note.gameObject.activeSelf != showPlaceholder) note.gameObject.SetActive(showPlaceholder);
        }
    }
}
