using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using ThePlanetVRafter.Config;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Renders an in-headset glowing cursor reticle on WorldSpace UI canvases
    /// so the player can see where their mouse or VR laser is aiming inside VR.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class VRVirtualCursor : MonoBehaviour
    {
        private static Sprite? _cursorSprite;
        private static Material? _cursorMaterial;

        /// <summary>
        /// Canvas currently hit by the VR controller laser pointer.
        /// </summary>
        public static Canvas? LaserTargetCanvas { get; set; }

        /// <summary>
        /// Local RectTransform coordinate on the target canvas hit by the laser.
        /// </summary>
        public static Vector2? LaserLocalPositionOverride { get; set; }

        private RectTransform? _rectTransform;
        private Image? _cursorImage;
        private Canvas? _parentCanvas;

        public static VRVirtualCursor Create(Canvas canvas)
        {
            var cursorGo = new GameObject("VRVirtualCursor", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(VRVirtualCursor));
            cursorGo.transform.SetParent(canvas.transform, false);

            var cursor = cursorGo.GetComponent<VRVirtualCursor>();
            cursor.Initialize(canvas);
            return cursor;
        }

        private void Initialize(Canvas canvas)
        {
            _parentCanvas = canvas;
            _rectTransform = GetComponent<RectTransform>();
            _cursorImage = GetComponent<Image>();

            if (_cursorSprite == null)
            {
                _cursorSprite = GenerateCursorSprite();
            }

            if (_cursorMaterial == null)
            {
                Shader uiShader = Shader.Find("UI/Default") ?? Shader.Find("Hidden/Internal-GUITexture");
                if (uiShader != null)
                {
                    _cursorMaterial = new Material(uiShader);
                    _cursorMaterial.hideFlags = HideFlags.DontSave;
                    _cursorMaterial.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
                    _cursorMaterial.renderQueue = 4100; // Always render on top of Overlay UI (queue 4000)
                }
            }

            _cursorImage.sprite = _cursorSprite;
            _cursorImage.material = _cursorMaterial;
            _cursorImage.color = VRConfig.CursorColor.Value;
            _cursorImage.raycastTarget = false; // Never block UI clicks

            float size = VRConfig.CursorSize.Value;
            _rectTransform.sizeDelta = new Vector2(size, size);
            _rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            _rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _rectTransform.pivot = new Vector2(0.5f, 0.5f);

            // Put cursor in front of other UI elements without redundant re-sorting
            if (transform.parent != null && transform.GetSiblingIndex() < transform.parent.childCount - 1)
            {
                transform.SetAsLastSibling();
            }
        }

        private void LateUpdate()
        {
            if (_parentCanvas == null || _rectTransform == null || _cursorImage == null)
                return;

            if (!VRConfig.EnableVirtualCursor.Value)
            {
                _cursorImage.enabled = false;
                return;
            }

            bool isLaserAiming = LaserTargetCanvas == _parentCanvas && LaserLocalPositionOverride.HasValue;
            bool shouldShow = isLaserAiming &&
                              _parentCanvas.gameObject.activeInHierarchy &&
                              _parentCanvas.enabled;

            if (!shouldShow)
            {
                _cursorImage.enabled = false;
                return;
            }

            _cursorImage.enabled = true;

            // Update live color and size from config
            _cursorImage.color = VRConfig.CursorColor.Value;
            float size = VRConfig.CursorSize.Value;
            if (_rectTransform.sizeDelta.x != size || _rectTransform.sizeDelta.y != size)
            {
                _rectTransform.sizeDelta = new Vector2(size, size);
            }

            // Ensure cursor stays on top without redundant hierarchy re-sorting
            if (transform.parent != null && transform.GetSiblingIndex() < transform.parent.childCount - 1)
            {
                transform.SetAsLastSibling();
            }

            _rectTransform.localPosition = LaserLocalPositionOverride!.Value;
        }

        private static Sprite GenerateCursorSprite()
        {
            // 64x64 antialiased reticle with central dot and sleek outer ring
            int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.hideFlags = HideFlags.DontSave;
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            float center = (size - 1) * 0.5f;
            float outerRadius = size * 0.44f;
            float innerRadius = size * 0.34f;
            float dotRadius = size * 0.14f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - center, dy = y - center;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    // Center dot alpha
                    float dotAlpha = Mathf.Clamp01(1.0f - (dist - dotRadius));

                    // Outer ring alpha
                    float ringCenter = (innerRadius + outerRadius) * 0.5f;
                    float ringHalfWidth = (outerRadius - innerRadius) * 0.5f;
                    float ringDist = Mathf.Abs(dist - ringCenter);
                    float ringAlpha = Mathf.Clamp01(1.0f - (ringDist - ringHalfWidth));

                    float alpha = Mathf.Max(dotAlpha, ringAlpha);

                    // White with alpha mask - color is applied cleanly by Image.color
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }

            tex.Apply(false, false);

            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }
    }
}
