using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

namespace SpatialTheater
{
    /// <summary>
    /// Runtime UI kit — Apple (macOS / iOS dark mode) inspired tokens & controls.
    /// Everything is generated from code: 9-slice rounded sprites, capsule switches,
    /// thin sliders with round thumbs, pill buttons and hairline meters.
    /// </summary>
    public static class UiKit
    {
        static Font _font;

        public static Font Font
        {
            get
            {
                if (_font == null)
                {
                    _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                    if (_font == null) _font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                }
                return _font;
            }
        }

        // ---- design tokens (sRGB) ------------------------------------------------
        public static readonly Color PanelBg = new Color(28f / 255f, 28f / 255f, 30f / 255f, 0.88f);         // #1C1C1E @ 88%
        public static readonly Color CardBg = new Color(44f / 255f, 44f / 255f, 46f / 255f, 0.96f);          // #2C2C2E
        public static readonly Color CardBgSelected = new Color(18f / 255f, 54f / 255f, 96f / 255f, 0.96f); // subtle blue tint
        public static readonly Color Divider = new Color(1f, 1f, 1f, 0.08f);
        public static readonly Color TextMain = new Color(1f, 1f, 1f, 0.92f);
        public static readonly Color TextDim = new Color(235f / 255f, 235f / 255f, 245f / 255f, 0.60f);
        public static readonly Color TextFaint = new Color(235f / 255f, 235f / 255f, 245f / 255f, 0.35f);
        public static readonly Color Accent = new Color(10f / 255f, 132f / 255f, 255f / 255f, 1f);          // #0A84FF
        public static readonly Color Green = new Color(48f / 255f, 209f / 255f, 88f / 255f, 1f);            // #30D158
        public static readonly Color Red = new Color(255f / 255f, 69f / 255f, 58f / 255f, 1f);              // #FF453A
        public static readonly Color Orange = new Color(255f / 255f, 159f / 255f, 10f / 255f, 1f);          // #FF9F0A
        public static readonly Color TrackBg = new Color(120f / 255f, 120f / 255f, 128f / 255f, 0.32f);
        public static readonly Color BtnBg = new Color(1f, 1f, 1f, 0.10f);

        // legacy aliases (kept for compatibility with older call sites)
        public static readonly Color TextInfo = TextDim;

        // ---- generated sprites ---------------------------------------------------

        static readonly Dictionary<int, Sprite> _roundCache = new Dictionary<int, Sprite>();
        static readonly Dictionary<int, Sprite> _capsuleCache = new Dictionary<int, Sprite>();
        static Sprite _circle;

        static Texture2D MakeTex(int w, int h, float radius)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.name = "ui_round_" + w + "x" + h + "_r" + radius;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color32[w * h];
            float cx = w * 0.5f, cy = h * 0.5f;
            float hw = w * 0.5f - 1f, hh = h * 0.5f - 1f;
            float r = Mathf.Min(radius, Mathf.Min(hw, hh));
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float qx = Mathf.Abs(x + 0.5f - cx) - (hw - r);
                    float qy = Mathf.Abs(y + 0.5f - cy) - (hh - r);
                    float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
                    float d = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
                    float a = Mathf.Clamp01(0.5f - d); // 1px anti-aliased edge
                    px[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        /// <summary>9-slice rounded rectangle sprite (radius in UI pixels).</summary>
        public static Sprite Round(int radius)
        {
            radius = Mathf.Clamp(radius, 2, 30);
            Sprite sp;
            if (_roundCache.TryGetValue(radius, out sp) && sp != null) return sp;
            var tex = MakeTex(64, 64, radius);
            float b = radius + 1f;
            sp = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(b, b, b, b));
            sp.name = "ui_round_" + radius;
            _roundCache[radius] = sp;
            return sp;
        }

        /// <summary>9-slice capsule sprite for a bar of the given UI height (full round ends).</summary>
        public static Sprite Capsule(int height)
        {
            height = Mathf.Clamp(height, 4, 64);
            Sprite sp;
            if (_capsuleCache.TryGetValue(height, out sp) && sp != null) return sp;
            var tex = MakeTex(64, height, height * 0.5f);
            float b = height * 0.5f;
            // border = (left, bottom, right, top): capsule only needs left/right slice borders
            sp = Sprite.Create(tex, new Rect(0, 0, 64, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(b, 0f, b, 0f));
            sp.name = "ui_capsule_" + height;
            _capsuleCache[height] = sp;
            return sp;
        }

        public static Sprite Circle()
        {
            if (_circle != null) return _circle;
            var tex = MakeTex(64, 64, 31f);
            _circle = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            _circle.name = "ui_circle";
            return _circle;
        }

        // ---- primitives ----------------------------------------------------------

        public static RectTransform Place(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        public static Image Panel(Transform parent, string name, float x, float y, float w, float h, Color c)
        {
            var rt = Place(parent, name, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = c;
            img.raycastTarget = true;
            return img;
        }

        static Shader _glassShader;

        /// <summary>Enable frosted-glass + refraction material on a rounded Image (Apple style).</summary>
        public static void ApplyGlass(Image img, float w, float h, int radius)
        {
            if (img == null) return;
            if (_glassShader == null)
            {
                _glassShader = Resources.Load<Shader>("GlassUI");
                if (_glassShader == null) _glassShader = Shader.Find("SpatialTheater/GlassUI");
            }
            if (_glassShader == null) return;
            var mat = new Material(_glassShader);
            mat.SetVector("_Rect", new Vector4(w, h, radius, 0f));
            mat.SetFloat("_Blur", 18.0f);
            mat.SetFloat("_Refraction", 0.050f);
            mat.SetFloat("_Edge", 80.0f);
            mat.SetFloat("_Sat", 1.35f);
            mat.SetFloat("_Bright", 1.04f);
            img.material = mat;
            img.sprite = null;
            img.type = Image.Type.Simple;
        }

        /// <summary>Rounded card / button background (9-slice, radius in px).</summary>
        public static Image Rounded(Transform parent, string name, float x, float y, float w, float h, int radius, Color c)
        {
            var rt = Place(parent, name, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = Round(radius);
            img.type = Image.Type.Sliced;
            img.color = c;
            img.raycastTarget = true;
            // Apple-style frosted glass for main panel & cards
            if (c == PanelBg) ApplyGlass(img, w, h, radius);   // glass only on the root panel backdrop; cards/buttons/rows draw normally on top
            return img;
        }

        /// <summary>Fully rounded pill background (capsule ends, height-driven).</summary>
        public static Image Pill(Transform parent, string name, float x, float y, float w, float h, Color c)
        {
            var rt = Place(parent, name, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = Capsule(Mathf.RoundToInt(h));
            img.type = Image.Type.Sliced;
            img.color = c;
            img.raycastTarget = true;
            return img;
        }

        public static Image CircleImage(Transform parent, string name, float x, float y, float d, Color c)
        {
            var rt = Place(parent, name, x, y, d, d);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = Circle();
            img.type = Image.Type.Simple;
            img.color = c;
            img.raycastTarget = false;
            return img;
        }

        public static Text Label(Transform parent, string name, string text, int size,
            float x, float y, float w, float h, Color c,
            TextAnchor anchor = TextAnchor.MiddleLeft, bool wrap = false, bool bold = false)
        {
            var rt = Place(parent, name, x, y, w, h);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.fontSize = size;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.color = c;
            t.alignment = anchor;
            t.text = text;
            t.raycastTarget = false;
            t.supportRichText = false;
            t.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        /// <summary>Apple-style pill button (light glass, white label). radius>0 gives a rounded rect instead.</summary>
        public static Button Button(Transform parent, string name, string text, int size,
            float x, float y, float w, float h, UnityAction onClick, bool pill = true)
        {
            var rt = Place(parent, name, x, y, w, h);
            var img = rt.gameObject.AddComponent<Image>();
            if (pill)
            {
                img.sprite = Capsule(Mathf.RoundToInt(h));
                img.type = Image.Type.Sliced;
            }
            else
            {
                img.sprite = Round(10);
                img.type = Image.Type.Sliced;
            }
            img.color = BtnBg;
            img.raycastTarget = true;
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.ColorTint;
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.35f, 1.35f, 1.35f, 1f);
            cb.pressedColor = new Color(0.62f, 0.62f, 0.62f, 1f);
            cb.selectedColor = Color.white;
            cb.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.5f);
            cb.fadeDuration = 0.12f;
            btn.colors = cb;
            rt.gameObject.AddComponent<UiPressFx>();   // Apple-style hover/press scale animation
            var t = Label(rt, "Label", text ?? "", size, 0f, 0f, w, h, TextMain, TextAnchor.MiddleCenter, false, false);
            t.rectTransform.anchorMin = Vector2.zero;
            t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = Vector2.zero;
            t.rectTransform.offsetMax = Vector2.zero;
            if (onClick != null) btn.onClick.AddListener(onClick);
            return btn;
        }

        /// <summary>Apple-style capsule switch (51x31, white knob 27px).</summary>
        public static UiToggle Toggle(Transform parent, string name, float x, float y, bool initial, Action<bool> onChanged)
        {
            var rt = Place(parent, name, x, y, 51f, 31f);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = Capsule(31);
            img.type = Image.Type.Sliced;
            img.color = TrackBg;
            img.raycastTarget = true;

            var knobGo = new GameObject("Knob", typeof(RectTransform));
            var knob = (RectTransform)knobGo.transform;
            knob.SetParent(rt, false);
            knob.anchorMin = knob.anchorMax = new Vector2(0f, 0.5f);
            knob.pivot = new Vector2(0f, 0.5f);
            knob.sizeDelta = new Vector2(27f, 27f);
            knob.anchoredPosition = new Vector2(2f, 0f);
            var kimg = knobGo.AddComponent<Image>();
            kimg.sprite = Circle();
            kimg.color = Color.white;
            kimg.raycastTarget = false;

            var t = rt.gameObject.AddComponent<UiToggle>();
            t.bg = img;
            t.knob = knob;
            t.onChanged = onChanged;
            t.SetOn(initial, false);
            return t;
        }

        /// <summary>Thin-track slider with a round white thumb; hit area is the whole rect.</summary>
        public static UiSlider Slider(Transform parent, string name, float x, float y, float w, float h,
            float min, float max, Action<float> onChanged)
        {
            var rt = Place(parent, name, x, y, w, h);
            // invisible hit image so the whole row height is draggable
            var hit = rt.gameObject.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;

            const float PadX = 10f;
            var trackGo = new GameObject("Track", typeof(RectTransform));
            var track = (RectTransform)trackGo.transform;
            track.SetParent(rt, false);
            track.anchorMin = new Vector2(0f, 0.5f);
            track.anchorMax = new Vector2(1f, 0.5f);
            track.offsetMin = new Vector2(PadX, -3f);
            track.offsetMax = new Vector2(-PadX, 3f);
            var timg = trackGo.AddComponent<Image>();
            timg.sprite = Capsule(6);
            timg.type = Image.Type.Sliced;
            timg.color = TrackBg;
            timg.raycastTarget = false;

            var fillGo = new GameObject("Fill", typeof(RectTransform));
            var fill = (RectTransform)fillGo.transform;
            fill.SetParent(track, false);
            fill.anchorMin = new Vector2(0f, 0f);
            fill.anchorMax = new Vector2(0f, 1f);
            fill.offsetMin = Vector2.zero;
            fill.offsetMax = Vector2.zero;
            var fimg = fillGo.AddComponent<Image>();
            fimg.sprite = Capsule(6);
            fimg.type = Image.Type.Sliced;
            fimg.color = Color.white;
            fimg.raycastTarget = false;

            var knobGo = new GameObject("Knob", typeof(RectTransform));
            var knob = (RectTransform)knobGo.transform;
            knob.SetParent(rt, false);
            knob.anchorMin = knob.anchorMax = new Vector2(0f, 0.5f);
            knob.pivot = new Vector2(0.5f, 0.5f);
            knob.sizeDelta = new Vector2(18f, 18f);
            knob.anchoredPosition = new Vector2(PadX, 0f);
            var shadowGo = new GameObject("Shadow", typeof(RectTransform));
            var shadow = (RectTransform)shadowGo.transform;
            shadow.SetParent(knob, false);
            shadow.anchorMin = Vector2.zero; shadow.anchorMax = Vector2.one;
            shadow.offsetMin = new Vector2(-4f, -5f); shadow.offsetMax = new Vector2(4f, 3f);
            var simg = shadowGo.AddComponent<Image>();
            simg.sprite = Circle();
            simg.color = new Color(0f, 0f, 0f, 0.35f);
            simg.raycastTarget = false;
            var dotGo = new GameObject("Dot", typeof(RectTransform));
            var dot = (RectTransform)dotGo.transform;
            dot.SetParent(knob, false);
            dot.anchorMin = Vector2.zero; dot.anchorMax = Vector2.one;
            dot.offsetMin = Vector2.zero; dot.offsetMax = Vector2.zero;
            var dimg = dotGo.AddComponent<Image>();
            dimg.sprite = Circle();
            dimg.color = Color.white;
            dimg.raycastTarget = false;

            var s = rt.gameObject.AddComponent<UiSlider>();
            s.fill = fill;
            s.knob = knob;
            s.fillImage = fimg;
            s.padX = PadX;
            s.min = min;
            s.max = max;
            s.onChanged = onChanged;
            s.SetValue(min);
            return s;
        }

        /// <summary>A world-space canvas filled with a dark panel at top-left coordinates.</summary>
        public static Canvas WorldCanvas(string name, Vector3 pos, Quaternion rot, float scale,
            float width, float height, Transform parent)
        {
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = Vector3.one * scale;

            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 100; // v41.21: control panels always render on top of world canvases (lyrics page uses 0)
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(width, height);
            rt.pivot = new Vector2(0.5f, 0.5f);

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;
            scaler.dynamicPixelsPerUnit = 1f;
            return canvas;
        }
    }

    /// <summary>Apple-style capsule switch. Click anywhere on the pill to toggle.</summary>
    public class UiToggle : MonoBehaviour, IPointerClickHandler
    {
        public Image bg;
        public RectTransform knob;
        public bool on;
        public bool dimmed;
        public Action<bool> onChanged;

        const float KnobInset = 2f;
        const float AnimDur = 0.22f;
        float anim = 1f;        // 0 = off position, 1 = on position (animated)
        bool inited;

        public void SetOn(bool v, bool invoke = false)
        {
            on = v;
            if (!inited)
            {
                inited = true;
                anim = on ? 1f : 0f;
                Apply(anim);
            }
            else if (isActiveAndEnabled && gameObject.activeInHierarchy)
            {
                // animate toward the target in Update
            }
            else
            {
                anim = on ? 1f : 0f;
                Apply(anim);
            }
            if (invoke && onChanged != null) onChanged(on);
        }

        public void SetDimmed(bool d)
        {
            if (dimmed == d) return;
            dimmed = d;
            Apply(anim);
        }

        void Apply(float t)
        {
            // smoothstep ease for position, linear-ish for color
            float e = t * t * (3f - 2f * t);
            Color bgc = Color.Lerp(UiKit.TrackBg, UiKit.Green, t);
            if (dimmed) bgc = new Color(bgc.r, bgc.g, bgc.b, 0.35f);
            if (bg != null) bg.color = bgc;
            if (dimmed && knob != null)
            {
                var kimg = knob.GetComponent<Image>();
                if (kimg != null) kimg.color = new Color(1f, 1f, 1f, 0.4f);
            }
            else if (knob != null)
            {
                var kimg = knob.GetComponent<Image>();
                if (kimg != null) kimg.color = Color.white;
            }

            if (knob != null)
            {
                float w = ((RectTransform)transform).rect.width;
                float kw = knob.sizeDelta.x;
                float x = Mathf.Lerp(KnobInset, w - KnobInset - kw, e);
                knob.anchoredPosition = new Vector2(x, 0f);
            }
        }

        void Update()
        {
            float target = on ? 1f : 0f;
            if (Mathf.Abs(anim - target) > 0.0005f)
            {
                anim = Mathf.MoveTowards(anim, target, Time.unscaledDeltaTime / AnimDur);
                Apply(anim);
            }
        }

        public void OnPointerClick(PointerEventData e)
        {
            SetOn(!on, false);
            if (onChanged != null) onChanged(on);
        }
    }

    /// <summary>Apple-style press animation: gentle hover growth, springy press squish.</summary>
    public class UiPressFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        bool hover, down;
        float cur = 1f;
        const float HoverScale = 1.025f;
        const float PressScale = 0.955f;
        const float Speed = 14f;

        public void OnPointerEnter(PointerEventData e) { hover = true; }
        public void OnPointerExit(PointerEventData e) { hover = false; down = false; }
        public void OnPointerDown(PointerEventData e) { down = true; }
        public void OnPointerUp(PointerEventData e) { down = false; }

        void OnDisable() { hover = false; down = false; cur = 1f; transform.localScale = Vector3.one; }

        void Update()
        {
            float target = down ? PressScale : (hover ? HoverScale : 1f);
            cur = Mathf.Lerp(cur, target, 1f - Mathf.Exp(-Speed * Time.unscaledDeltaTime));
            if (Mathf.Abs(cur - target) < 0.0002f) cur = target;
            transform.localScale = new Vector3(cur, cur, 1f);
        }
    }

    /// <summary>Thin-track slider with round thumb. Hit area = full RectTransform height (>= 32 px).</summary>
    public class UiSlider : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public RectTransform fill;
        public RectTransform knob;
        public Image fillImage;
        public float min = 0f;
        public float max = 1f;
        public float value = 0f;
        public float padX = 10f;
        public Action<float> onChanged;
        public bool dragging;

        RectTransform rt;
        float lastWidth = -1f;
        bool hover;
        float knobScale = 1f;

        void Awake() { rt = (RectTransform)transform; }

        public void OnPointerEnter(PointerEventData e) { hover = true; }
        public void OnPointerExit(PointerEventData e) { hover = false; }

        public void SetValue(float v)
        {
            value = Mathf.Clamp(v, min, max);
            Refresh();
        }

        void Update()
        {
            float w = rt != null ? rt.rect.width : 0f;
            if (w > 0f && Mathf.Abs(w - lastWidth) > 0.5f)
            {
                lastWidth = w;
                Refresh();
            }
            // Apple-style thumb feedback: grow on hover / while dragging
            if (knob != null)
            {
                float target = dragging ? 1.22f : (hover ? 1.10f : 1f);
                knobScale = Mathf.Lerp(knobScale, target, 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime));
                if (Mathf.Abs(knobScale - target) < 0.0002f) knobScale = target;
                knob.localScale = new Vector3(knobScale, knobScale, 1f);
            }
        }

        public void Refresh()
        {
            if (rt == null) rt = (RectTransform)transform;
            float span = max - min;
            float t = span > 0.0001f ? Mathf.Clamp01((value - min) / span) : 0f;
            if (fill != null)
            {
                fill.anchorMin = new Vector2(0f, 0f);
                fill.anchorMax = new Vector2(t, 1f);
                fill.offsetMin = Vector2.zero;
                fill.offsetMax = Vector2.zero;
            }
            if (knob != null)
            {
                float w = Mathf.Max(1f, rt.rect.width);
                knob.anchoredPosition = new Vector2(padX + t * (w - padX * 2f), 0f);
            }
        }

        void Handle(PointerEventData e)
        {
            if (rt == null) rt = (RectTransform)transform;
            Vector2 lp;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.position, e.pressEventCamera, out lp))
                return;
            Rect r = rt.rect;
            float usable = Mathf.Max(1f, r.width - padX * 2f);
            float t = Mathf.Clamp01((lp.x - r.xMin - padX) / usable);
            value = Mathf.Lerp(min, max, t);
            Refresh();
            if (onChanged != null) onChanged(value);
        }

        public void OnPointerDown(PointerEventData e) { dragging = true; Handle(e); }
        public void OnDrag(PointerEventData e) { Handle(e); }
        public void OnPointerUp(PointerEventData e) { dragging = false; }
    }

    /// <summary>Invisible drag/click area that reports a normalized 0..1 position (used for the seek bar).</summary>
    public class UiSeekArea : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public Action<float> onPreview;
        public Action<float> onCommit;
        public bool dragging;
        RectTransform rt;

        float PositionOf(PointerEventData e)
        {
            if (rt == null) rt = (RectTransform)transform;
            Vector2 lp;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.position, e.pressEventCamera, out lp))
                return -1f;
            Rect r = rt.rect;
            return Mathf.Clamp01((lp.x - r.xMin) / Mathf.Max(0.001f, r.width));
        }

        public void OnPointerDown(PointerEventData e)
        {
            dragging = true;
            float t = PositionOf(e);
            if (t >= 0f && onPreview != null) onPreview(t);
        }

        public void OnDrag(PointerEventData e)
        {
            float t = PositionOf(e);
            if (t >= 0f && onPreview != null) onPreview(t);
        }

        public void OnPointerUp(PointerEventData e)
        {
            dragging = false;
            float t = PositionOf(e);
            if (t >= 0f && onCommit != null) onCommit(t);
        }
    }
}
