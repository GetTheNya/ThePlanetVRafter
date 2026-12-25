using System;
using ThePlanetVRafter.VR;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Shared WorldSpace VR overlay UI builders, rounded panel sprites, fonts,
    /// and ZTest-Always materials reused by the terminal wings, anchor prompt,
    /// and VR modal popups.
    /// </summary>
    internal static class VRUiOverlayPrimitives
    {
        public static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");

        public static readonly Color ColBg = new Color(0.055f, 0.085f, 0.135f, 0.94f);
        public static readonly Color ColCard = new Color(0.085f, 0.125f, 0.195f, 0.92f);
        public static readonly Color ColAccent = new Color(0.24f, 0.78f, 0.98f, 1.0f);
        public static readonly Color ColTextMain = new Color(0.94f, 0.97f, 1.00f, 1.0f);
        public static readonly Color ColTextDim = new Color(0.68f, 0.78f, 0.88f, 0.94f);
        public static readonly Color ColWarn = new Color(1.00f, 0.74f, 0.24f, 1.0f);
        public static readonly Color ColError = new Color(1.00f, 0.36f, 0.34f, 1.0f);

        public static readonly Color ColBtnBase = new Color(0.11f, 0.20f, 0.31f, 0.96f);
        public static readonly Color ColBtnHover = new Color(0.18f, 0.36f, 0.54f, 0.98f);
        public static readonly Color ColBtnPress = new Color(0.24f, 0.52f, 0.74f, 1.0f);
        public static readonly Color ColBtnSelected = new Color(0.16f, 0.44f, 0.56f, 1.0f);

        public static readonly Color ColDangerBase = new Color(0.46f, 0.12f, 0.14f, 0.96f);
        public static readonly Color ColDangerHover = new Color(0.66f, 0.18f, 0.20f, 0.98f);
        public static readonly Color ColDangerPress = new Color(0.84f, 0.24f, 0.24f, 1.0f);

        private static Sprite? s_WhiteSprite;
        private static Sprite? s_PanelSprite;

        public static int UiLayer
        {
            get
            {
                int layer = LayerMask.NameToLayer("UI");
                return layer >= 0 ? layer : 5;
            }
        }

        public static Sprite? WhiteSprite
        {
            get
            {
                EnsureSharedSprites();
                return s_WhiteSprite;
            }
        }

        public static Sprite? PanelSprite
        {
            get
            {
                EnsureSharedSprites();
                return s_PanelSprite;
            }
        }

        public static void EnsureSharedSprites()
        {
            if (s_WhiteSprite == null)
            {
                var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
                var px = new Color[16];
                for (int i = 0; i < 16; i++)
                {
                    px[i] = Color.white;
                }
                tex.SetPixels(px);
                tex.Apply(false, false);

                s_WhiteSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
                s_WhiteSprite.hideFlags = HideFlags.HideAndDontSave;
            }

            if (s_PanelSprite == null)
            {
                const int sz = 64;
                var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };

                for (int y = 0; y < sz; y++)
                {
                    for (int x = 0; x < sz; x++)
                    {
                        bool border = x < 2 || x >= sz - 2 || y < 2 || y >= sz - 2;
                        tex.SetPixel(x, y, border ? new Color(0.32f, 0.85f, 1f, 1f) : Color.white);
                    }
                }
                tex.Apply(false, false);

                s_PanelSprite = Sprite.Create(
                    tex,
                    new Rect(0, 0, sz, sz),
                    new Vector2(0.5f, 0.5f),
                    100f,
                    0,
                    SpriteMeshType.FullRect,
                    new Vector4(4, 4, 4, 4));
                s_PanelSprite.hideFlags = HideFlags.HideAndDontSave;
            }
        }

        public static Material? CreatePanelMaterial(int renderQueue)
        {
            Shader? uiShader = VRShaderFixup.FindShader("UI/Default", "Sprites/Default");
            if (uiShader == null)
                return null;

            var mat = new Material(uiShader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = renderQueue
            };
            mat.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
            return mat;
        }

        public static TMP_FontAsset? ResolveGameFont()
        {
            TMP_FontAsset? targetFont = TMP_Settings.defaultFontAsset;
            if (targetFont != null)
                return targetFont;

            var handlers = VRUIManager.Handlers;
            for (int i = 0; i < handlers.Count; i++)
            {
                var h = handlers[i];
                if (h == null || h.Canvas == null) continue;
                var sample = h.Canvas.GetComponentInChildren<TMP_Text>(true);
                if (sample != null && sample.font != null)
                    return sample.font;
            }

            return null;
        }

        public static void ApplyGameFont(
            GameObject canvasRoot,
            ref TMP_FontAsset? appliedFont,
            ref Material? fontMaterial,
            int fontRenderQueue)
        {
            if (canvasRoot == null)
                return;

            TMP_FontAsset? targetFont = ResolveGameFont();
            if (targetFont == null || (appliedFont == targetFont && fontMaterial != null))
                return;

            appliedFont = targetFont;
            if (targetFont.material != null)
            {
                DestroyMaterial(ref fontMaterial);
                fontMaterial = new Material(targetFont.material)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    renderQueue = fontRenderQueue
                };
                fontMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
            }

            var texts = canvasRoot.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t == null) continue;
                t.font = targetFont;
                if (fontMaterial != null)
                {
                    t.fontSharedMaterial = fontMaterial;
                }
            }
        }

        public static Image CreateImage(
            Transform parent,
            string name,
            Sprite? sprite,
            Color color,
            Material? panelMaterial,
            bool raycastTarget)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            go.layer = UiLayer;

            var img = go.GetComponent<Image>();
            img.sprite = sprite ?? WhiteSprite;
            img.type = sprite == PanelSprite ? Image.Type.Sliced : Image.Type.Simple;
            img.color = color;
            img.raycastTarget = raycastTarget;
            if (panelMaterial != null)
            {
                img.material = panelMaterial;
            }
            return img;
        }

        public static TextMeshProUGUI CreateText(
            Transform parent,
            string name,
            string text,
            float fontSize,
            TextAlignmentOptions align,
            Color color,
            Material? fontMaterial = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            go.layer = UiLayer;

            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = align;
            tmp.color = color;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.overflowMode = TextOverflowModes.Overflow;
            if (TMP_Settings.defaultFontAsset != null)
            {
                tmp.font = TMP_Settings.defaultFontAsset;
            }
            if (fontMaterial != null)
            {
                tmp.fontSharedMaterial = fontMaterial;
            }
            return tmp;
        }

        public static VRSetupButton CreateButton(
            Transform parent,
            string name,
            string labelText,
            float fontSize,
            Action onClick,
            Material? panelMaterial,
            Color baseCol,
            Color hoverCol,
            Color pressCol,
            out TextMeshProUGUI label,
            Color? textColor = null)
        {
            var img = CreateImage(parent, name, PanelSprite, baseCol, panelMaterial, raycastTarget: true);
            var btn = img.gameObject.AddComponent<VRSetupButton>();
            btn.Initialize(img, baseCol, hoverCol, pressCol, ColBtnSelected, onClick);

            label = CreateText(
                img.transform,
                "Label",
                labelText,
                fontSize,
                TextAlignmentOptions.Center,
                textColor ?? ColTextMain);
            StretchFill(label.rectTransform, 10f, 4f, 10f, 4f);
            return btn;
        }

        public static void StretchFill(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static void SetTopLeftBox(RectTransform rt, float left, float top, float width, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(left, -top);
            rt.sizeDelta = new Vector2(width, height);
        }

        public static Sprite CreateDiscSprite(
            int size,
            bool filled,
            float thickness,
            float outerNormR = 0.96f,
            float aaPixels = 2.0f)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float invHalf = 1f / half;
            float outerR = outerNormR;
            float innerR = filled ? 0f : outerR - thickness * 2f;
            float aa = aaPixels / size;

            float outerR2 = outerR * outerR;
            float innerR2 = innerR > 0f ? innerR * innerR : -1f;
            float solidOuter = outerR - aa;
            float solidOuter2 = solidOuter > 0f ? solidOuter * solidOuter : -1f;
            float solidInner = innerR + aa;
            float solidInner2 = solidInner * solidInner;

            int halfCount = (size + 1) / 2;
            for (int y = 0; y < halfCount; y++)
            {
                float ny = (y - half) * invHalf;
                float ny2 = ny * ny;
                int row = y * size;
                int mirrorRow = (size - 1 - y) * size;

                for (int x = 0; x < halfCount; x++)
                {
                    float nx = (x - half) * invHalf;
                    float distSq = nx * nx + ny2;
                    if (distSq >= outerR2)
                        continue;
                    if (!filled && distSq <= innerR2)
                        continue;

                    byte alpha;
                    if (distSq <= solidOuter2 && (filled || distSq >= solidInner2))
                    {
                        alpha = 255;
                    }
                    else
                    {
                        float dist = Mathf.Sqrt(distSq);
                        float a = Mathf.Clamp01((outerR - dist) / aa);
                        if (!filled)
                        {
                            a *= Mathf.Clamp01((dist - innerR) / aa);
                        }
                        alpha = (byte)Mathf.RoundToInt(a * 255f);
                        if (alpha == 0)
                            continue;
                    }

                    var c = new Color32(255, 255, 255, alpha);
                    int mx = size - 1 - x;
                    pixels[row + x] = c;
                    pixels[row + mx] = c;
                    pixels[mirrorRow + x] = c;
                    pixels[mirrorRow + mx] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, makeNoLongerReadable: true);
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }

        public static void DestroySprite(ref Sprite? sprite)
        {
            if (sprite == null)
                return;

            var tex = sprite.texture;
            UnityEngine.Object.Destroy(sprite);
            sprite = null;
            if (tex != null)
            {
                UnityEngine.Object.Destroy(tex);
            }
        }

        public static void DestroyMaterial(ref Material? mat)
        {
            if (mat != null)
            {
                UnityEngine.Object.Destroy(mat);
                mat = null;
            }
        }

        public static void Shutdown()
        {
            DestroySprite(ref s_PanelSprite);
            DestroySprite(ref s_WhiteSprite);
        }
    }
}
