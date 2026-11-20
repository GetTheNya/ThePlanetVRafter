using System.Collections.Generic;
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
        private static readonly List<VRVirtualCursor> _activeCursors = new List<VRVirtualCursor>();

        /// <summary>
        /// Canvas currently hit by the VR controller laser pointer.
        /// </summary>
        public static Canvas? LaserTargetCanvas { get; set; }

        /// <summary>
        /// Local RectTransform coordinate on the target canvas hit by the laser.
        /// </summary>
        public static Vector2? LaserLocalPositionOverride { get; set; }

        private RectTransform? _rectTransform;
        private RectTransform? _parentCanvasRect;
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

        private void OnEnable()
        {
            if (!_activeCursors.Contains(this))
            {
                _activeCursors.Add(this);
            }
        }

        private void OnDisable()
        {
            _activeCursors.Remove(this);
        }

        private void OnDestroy()
        {
            _activeCursors.Remove(this);
        }

        private void Initialize(Canvas canvas)
        {
            _parentCanvas = canvas;
            _parentCanvasRect = canvas.GetComponent<RectTransform>();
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

            if (LaserTargetCanvas != null && LaserTargetCanvas != _parentCanvas)
            {
                _cursorImage.enabled = false;
                return;
            }

            bool isLaserAiming = LaserTargetCanvas == _parentCanvas && LaserLocalPositionOverride.HasValue;

            // Show cursor when laser is pointing directly at this canvas,
            // or when cursor is unlocked (menus, inventory, dialogs) and canvas is visible
            bool shouldShow = (isLaserAiming || Cursor.visible || Cursor.lockState != CursorLockMode.Locked || VRUIManager.IsIntroScene) &&
                              _parentCanvas.gameObject.activeInHierarchy &&
                              _parentCanvas.enabled;

            if (!shouldShow)
            {
                _cursorImage.enabled = false;
                return;
            }

            // Ensure virtual cursor only renders on the active foreground menu canvas when not laser-driven
            if (!isLaserAiming && !IsForegroundCursor())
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

            if (isLaserAiming)
            {
                _rectTransform.localPosition = LaserLocalPositionOverride!.Value;
            }
            else
            {
                if (!TryGetCurrentMousePosition(out Vector2 screenPos))
                {
                    // No mouse device — hide cursor rather than pinning it at screen center
                    _cursorImage.enabled = false;
                    return;
                }
                Camera eventCamera = _parentCanvas.worldCamera != null ? _parentCanvas.worldCamera : Camera.main;

                if (_parentCanvasRect != null && eventCamera != null)
                {
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_parentCanvasRect, screenPos, eventCamera, out Vector2 localPoint))
                    {
                        _rectTransform.localPosition = localPoint;
                    }
                }
            }
        }

        private bool IsForegroundCursor()
        {
            if (_activeCursors.Count <= 1)
                return true;

            Camera? cam = VRUIManager.GetActiveCamera();
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            float myDist = _parentCanvas != null && cam != null
                ? Vector3.SqrMagnitude(_parentCanvas.transform.position - camPos)
                : float.MaxValue;

            // Only show on the canvas with the highest sortingOrder or active foreground (closest to camera)
            for (int i = 0; i < _activeCursors.Count; i++)
            {
                var other = _activeCursors[i];
                if (other == null || other == this || other._parentCanvas == null)
                    continue;

                if (!other._parentCanvas.gameObject.activeInHierarchy || !other._parentCanvas.enabled)
                    continue;

                if (other._parentCanvas.sortingOrder > _parentCanvas!.sortingOrder)
                    return false;

                // When sorting orders are tied, prioritize the canvas closer to the player's eyes
                if (other._parentCanvas.sortingOrder == _parentCanvas!.sortingOrder && cam != null)
                {
                    float otherDist = Vector3.SqrMagnitude(other._parentCanvas.transform.position - camPos);
                    if (otherDist < myDist - 0.001f)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool TryGetCurrentMousePosition(out Vector2 position)
        {
            if (UnityEngine.InputSystem.Mouse.current != null)
            {
                position = UnityEngine.InputSystem.Mouse.current.position.ReadValue();
                return true;
            }

            position = default;
            return false;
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
