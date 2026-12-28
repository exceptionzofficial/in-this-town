using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace InThisTown.Runtime
{
    /// <summary>
    /// Shared Canvas UI factory with procedural SDF rounded-rect and circle sprites,
    /// mobile safe-area fitting, and snappy button press feedback.
    /// </summary>
    public static class UiStyleFactory
    {
        public static readonly Color NavyBg = new Color(0.05f, 0.10f, 0.20f, 0.94f);
        public static readonly Color PanelBg = new Color(0.08f, 0.15f, 0.28f, 0.90f);
        public static readonly Color CardBg = new Color(0.11f, 0.20f, 0.36f, 0.94f);
        public static readonly Color CobaltBlue = new Color(0.14f, 0.44f, 0.95f, 1f);
        public static readonly Color CyanAccent = new Color(0.15f, 0.86f, 0.98f, 1f);
        public static readonly Color GoldAccent = new Color(0.98f, 0.78f, 0.24f, 1f);
        public static readonly Color AlertRed = new Color(0.94f, 0.22f, 0.26f, 1f);
        public static readonly Color SoftWhite = new Color(0.96f, 0.98f, 1f, 1f);
        public static readonly Color MutedSlate = new Color(0.65f, 0.74f, 0.86f, 1f);

        private static Font _cachedFont;
        private static Sprite _roundedRectSprite;
        private static Sprite _circleSprite;
        private static Sprite _ringSprite;
        private static Sprite _arrowSprite;
        private static Sprite _vignetteSprite;

        public static Font DefaultFont
        {
            get
            {
                if (_cachedFont == null)
                {
                    _cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                    if (_cachedFont == null)
                    {
                        _cachedFont = Font.CreateDynamicFontFromOSFont("Arial", 20);
                    }
                }
                return _cachedFont;
            }
        }

        public static Sprite RoundedRectSprite
        {
            get
            {
                if (_roundedRectSprite == null) _roundedRectSprite = GenerateSdfRoundedRectSprite(64, 16f);
                return _roundedRectSprite;
            }
        }

        public static Sprite CircleSprite
        {
            get
            {
                if (_circleSprite == null) _circleSprite = GenerateSdfCircleSprite(96, false);
                return _circleSprite;
            }
        }

        public static Sprite RingSprite
        {
            get
            {
                if (_ringSprite == null) _ringSprite = GenerateSdfCircleSprite(96, true);
                return _ringSprite;
            }
        }

        public static Sprite ArrowSprite
        {
            get
            {
                if (_arrowSprite == null) _arrowSprite = GenerateArrowSprite(48);
                return _arrowSprite;
            }
        }

        public static Sprite VignetteSprite
        {
            get
            {
                if (_vignetteSprite == null) _vignetteSprite = GenerateVignetteSprite(128);
                return _vignetteSprite;
            }
        }

        public static Canvas CreateMainCanvas(string name)
        {
            var go = new GameObject(name);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        public static void EnsureEventSystem()
        {
            var existing = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
            GameObject es = existing != null ? existing.gameObject : new GameObject("EventSystem");
            if (existing == null) es.AddComponent<EventSystem>();

#if INPUT_SYSTEM_PRESENT
            var legacy = es.GetComponent<StandaloneInputModule>();
            if (legacy != null) UnityEngine.Object.Destroy(legacy);
            if (es.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>() == null)
            {
                var uiModule = es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
                uiModule.AssignDefaultActions();
            }
#else
            if (es.GetComponent<StandaloneInputModule>() == null)
            {
                es.AddComponent<StandaloneInputModule>();
            }
#endif
        }

        public static void ApplySafeArea(RectTransform rt, float extraHorizontalPadNorm = 0.015f)
        {
            if (rt == null || Screen.width <= 0 || Screen.height <= 0) return;
            Rect safe = Screen.safeArea;
            Vector2 min = safe.position;
            Vector2 max = safe.position + safe.size;
            min.x = Mathf.Clamp01(min.x / Screen.width + extraHorizontalPadNorm);
            min.y = Mathf.Clamp01(min.y / Screen.height);
            max.x = Mathf.Clamp01(max.x / Screen.width - extraHorizontalPadNorm);
            max.y = Mathf.Clamp01(max.y / Screen.height);
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        public static RectTransform CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 sizeDelta)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = sizeDelta;
            return rt;
        }

        public static Image CreatePanel(string name, Transform parent, Color color, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 sizeDelta, bool rounded = true)
        {
            var rt = CreateRect(name, parent, anchorMin, anchorMax, anchoredPos, sizeDelta);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            if (rounded)
            {
                img.sprite = RoundedRectSprite;
                img.type = Image.Type.Sliced;
            }
            return img;
        }

        public static Image CreateFullStretchPanel(string name, Transform parent, Color color, bool raycastTarget = true)
        {
            var rt = CreateRect(name, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = raycastTarget;
            return img;
        }

        public static Text CreateText(
            string name,
            Transform parent,
            string content,
            int fontSize,
            Color color,
            TextAnchor align = TextAnchor.MiddleCenter,
            FontStyle style = FontStyle.Bold,
            Vector2? anchorMin = null,
            Vector2? anchorMax = null,
            Vector2? pos = null,
            Vector2? size = null)
        {
            var rt = CreateRect(
                name,
                parent,
                anchorMin ?? Vector2.zero,
                anchorMax ?? Vector2.one,
                pos ?? Vector2.zero,
                size ?? Vector2.zero
            );
            var txt = rt.gameObject.AddComponent<Text>();
            txt.font = DefaultFont;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = align;
            txt.fontStyle = style;
            txt.raycastTarget = false;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;

            var shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.55f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            return txt;
        }

        public static Button CreateButton(
            string name,
            Transform parent,
            string label,
            Color bgColor,
            Color textColor,
            int fontSize,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pos,
            Vector2 size,
            Action onClick,
            bool circular = false)
        {
            var rt = CreateRect(name, parent, anchorMin, anchorMax, pos, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = bgColor;
            img.sprite = circular ? CircleSprite : RoundedRectSprite;
            img.type = circular ? Image.Type.Simple : Image.Type.Sliced;

            if (circular)
            {
                var ringRt = CreateRect("Ring", rt, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-10f, -10f));
                var ringImg = ringRt.gameObject.AddComponent<Image>();
                ringImg.sprite = RingSprite;
                ringImg.color = new Color(1f, 1f, 1f, 0.35f);
                ringImg.raycastTarget = false;
            }

            var btn = img.gameObject.AddComponent<Button>();
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
            colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            colors.fadeDuration = 0.06f;
            btn.colors = colors;
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            AttachPressBounce(rt.gameObject);
            CreateText("Label", img.transform, label, fontSize, textColor, TextAnchor.MiddleCenter, FontStyle.Bold);
            return btn;
        }

        public static InputField CreateInputField(
            string name,
            Transform parent,
            string placeholderText,
            string initialValue,
            Color bgColor,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pos,
            Vector2 size)
        {
            var img = CreatePanel(name, parent, bgColor, anchorMin, anchorMax, pos, size, true);
            var input = img.gameObject.AddComponent<InputField>();

            var textComp = CreateText("Text", img.transform, initialValue ?? string.Empty, 24, SoftWhite, TextAnchor.MiddleLeft, FontStyle.Bold,
                Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-24f, -10f));
            var phComp = CreateText("Placeholder", img.transform, placeholderText, 22, MutedSlate, TextAnchor.MiddleLeft, FontStyle.Italic,
                Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-24f, -10f));

            input.textComponent = textComp;
            input.placeholder = phComp;
            input.text = initialValue ?? string.Empty;
            return input;
        }

        public static void AttachHoldHandlers(GameObject target, Action onDown, Action onUp)
        {
            var trigger = target.GetComponent<EventTrigger>();
            if (trigger == null) trigger = target.AddComponent<EventTrigger>();

            var downEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            downEntry.callback.AddListener(_ => onDown?.Invoke());
            trigger.triggers.Add(downEntry);

            var upEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            upEntry.callback.AddListener(_ => onUp?.Invoke());
            trigger.triggers.Add(upEntry);

            var exitEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exitEntry.callback.AddListener(_ => onUp?.Invoke());
            trigger.triggers.Add(exitEntry);
        }

        private static void AttachPressBounce(GameObject target)
        {
            AttachHoldHandlers(
                target,
                () => target.transform.localScale = Vector3.one * 0.94f,
                () => target.transform.localScale = Vector3.one
            );
        }

        private static Sprite GenerateSdfRoundedRectSprite(int size, float radius)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float half = size * 0.5f;
            float innerHalf = half - radius;
            Color32[] pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float py = Mathf.Abs((y + 0.5f) - half);
                for (int x = 0; x < size; x++)
                {
                    float px = Mathf.Abs((x + 0.5f) - half);
                    float dx = Mathf.Max(0f, px - innerHalf);
                    float dy = Mathf.Max(0f, py - innerHalf);
                    float dist = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                    float alpha = Mathf.Clamp01(0.5f - dist);
                    byte rim = (dist > -2.2f && dist <= 0f) ? (byte)255 : (byte)242;
                    pixels[y * size + x] = new Color32(rim, rim, 255, (byte)(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            float border = radius + 4f;
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(border, border, border, border));
        }

        private static Sprite GenerateSdfCircleSprite(int size, bool ringOnly)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float center = size * 0.5f;
            float outerR = center - 1.5f;
            float innerR = outerR - 4.5f;
            Color32[] pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f) - center;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - center;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = ringOnly
                        ? Mathf.Clamp01(outerR - r) * Mathf.Clamp01(r - innerR)
                        : Mathf.Clamp01(outerR - r);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static Sprite GenerateArrowSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            Color32[] pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size * 2f - 1f;
                    // Right-pointing chevron triangle: tip at (0.85, 0), base at x = -0.65
                    float t = Mathf.InverseLerp(0.85f, -0.65f, nx);
                    float halfH = t * 0.78f;
                    float dist = Mathf.Abs(ny) - halfH;
                    float edge = nx >= -0.65f && nx <= 0.85f ? Mathf.Clamp01(-dist * 10f) : 0f;
                    // Cut slight notch at the back so it reads like a tactical chevron
                    if (nx < -0.25f && Mathf.Abs(ny) < (-0.25f - nx) * 1.15f)
                    {
                        edge = 0f;
                    }
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(edge * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        private static Sprite GenerateVignetteSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            Color32[] pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) / size * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx * 0.72f + ny * ny * 1.15f);
                    float alpha = Mathf.Clamp01((dist - 0.58f) / 0.56f);
                    alpha = alpha * alpha;
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }
    }
}
