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

        void Update()
        {
            bool hasVideo = video != null && video.Opened && video.IsPrepared;
            bool showPlaceholder = !hasVideo && !hidePlaceholder && !subtitleActive;
            if (title != null && title.gameObject.activeSelf != showPlaceholder) title.gameObject.SetActive(showPlaceholder);
            if (note != null && note.gameObject.activeSelf != showPlaceholder) note.gameObject.SetActive(showPlaceholder);
        }
    }
}
