using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Renders a single in-headset glowing cursor reticle in 3D WorldSpace
    /// at the VR controller laser hit point across any active UI canvas.
    /// </summary>
    public class VRVirtualCursor : MonoBehaviour
    {
        private static VRVirtualCursor? _instance;
        private static Sprite? _cursorSprite;
        private static Material? _cursorMaterial;
        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");

        private RectTransform? _rectTransform;
        private Image? _cursorImage;
        private Canvas? _cursorCanvas;

        private const int CursorSortingOrder = 31000;

        public static void Initialize(Transform? parent = null)
        {
            if (_instance != null)
                return;

            var cursorGo = new GameObject("VRVirtualCursor", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Canvas), typeof(VRVirtualCursor));
            if (parent != null)
            {
                cursorGo.transform.SetParent(parent, false);
            }
            else
            {
                DontDestroyOnLoad(cursorGo);
            }

            _instance = cursorGo.GetComponent<VRVirtualCursor>();
            _instance.Setup();
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                Destroy(_instance.gameObject);
                _instance = null;
            }

            if (_cursorMaterial != null)
            {
                Destroy(_cursorMaterial);
                _cursorMaterial = null;
            }

            if (_cursorSprite != null)
            {
                var tex = _cursorSprite.texture;
                Destroy(_cursorSprite);
                _cursorSprite = null;
                if (tex != null)
                {
                    Destroy(tex);
                }
            }
        }

        public static void SetTarget(Canvas hitCanvas, Vector3 worldPosition)
        {
            if (_instance == null || hitCanvas == null)
                return;

            _instance.UpdateAtTarget(hitCanvas, worldPosition);
        }

        public static void ClearTarget()
        {
            if (_instance != null)
            {
                _instance.Hide();
            }
        }

        private void Setup()
        {
            _rectTransform = GetComponent<RectTransform>();
            _cursorImage = GetComponent<Image>();
            _cursorCanvas = GetComponent<Canvas>();

            _cursorCanvas.renderMode = RenderMode.WorldSpace;
            _cursorCanvas.overrideSorting = true;
            _cursorCanvas.sortingLayerID = 0;
            _cursorCanvas.sortingOrder = CursorSortingOrder;
            _cursorCanvas.enabled = false;

            if (_cursorSprite == null)
            {
                _cursorSprite = GenerateCursorSprite();
            }

            if (_cursorMaterial == null)
            {
                Shader? uiShader = VRShaderFixup.FindShader("UI/Default", "Sprites/Default");
                if (uiShader != null)
                {
                    _cursorMaterial = new Material(uiShader)
                    {
                        hideFlags = HideFlags.DontSave
                    };
                    _cursorMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                    _cursorMaterial.renderQueue = 4225; // Always render on top of Overlay UI (queue 4000)
                }
            }

            _cursorImage.sprite = _cursorSprite;
            _cursorImage.material = _cursorMaterial;
            _cursorImage.color = VRConfig.CursorColor.Value;
            _cursorImage.raycastTarget = false; // Never block UI clicks
            _cursorImage.enabled = false;

            float size = VRConfig.CursorSize.Value;
            _rectTransform.sizeDelta = new Vector2(size, size);
            _rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            _rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _rectTransform.pivot = new Vector2(0.5f, 0.5f);
        }

        private void UpdateAtTarget(Canvas hitCanvas, Vector3 worldPosition)
        {
            if (_cursorCanvas == null || _rectTransform == null || _cursorImage == null)
                return;

            if (!VRConfig.EnableVirtualCursor.Value || !hitCanvas.gameObject.activeInHierarchy || !hitCanvas.enabled)
            {
                Hide();
                return;
            }

            int targetLayer = hitCanvas.gameObject.layer;
            if (gameObject.layer != targetLayer)
            {
                gameObject.layer = targetLayer;
            }

            Camera? eventCam = hitCanvas.worldCamera != null ? hitCanvas.worldCamera : VRGameContext.GetActiveCamera();
            if (_cursorCanvas.worldCamera != eventCam)
            {
                _cursorCanvas.worldCamera = eventCam;
            }

            // Render above TMP_Dropdown lists (30000) and blockers (29999)
            if (_cursorCanvas.sortingOrder != CursorSortingOrder)
            {
                _cursorCanvas.sortingOrder = CursorSortingOrder;
            }

            if (!_cursorCanvas.enabled)
                _cursorCanvas.enabled = true;
            if (!_cursorImage.enabled)
                _cursorImage.enabled = true;

            // Update live color and size from config
            _cursorImage.color = VRConfig.CursorColor.Value;
            float size = VRConfig.CursorSize.Value;
            if (!Mathf.Approximately(_rectTransform.sizeDelta.x, size) || 
                !Mathf.Approximately(_rectTransform.sizeDelta.y, size))
            {
                _rectTransform.sizeDelta = new Vector2(size, size);
            }

            transform.SetPositionAndRotation(worldPosition, hitCanvas.transform.rotation);

            float menuScale = VRConfig.MenuScale != null ? VRConfig.MenuScale.Value : 0.001f;
            float refDist = VRConfig.MenuDistance != null ? Mathf.Max(0.5f, VRConfig.MenuDistance.Value) : 1.8f;
            float cursorScale = menuScale;
            if (eventCam != null)
            {
                float dist = Mathf.Clamp(Vector3.Distance(eventCam.transform.position, worldPosition), 0.25f, 5.0f);
                cursorScale = dist * (menuScale / refDist);
            }
            transform.localScale = Vector3.one * cursorScale;
        }

        private void Hide()
        {
            if (_cursorImage != null && _cursorImage.enabled)
                _cursorImage.enabled = false;
            if (_cursorCanvas != null && _cursorCanvas.enabled)
                _cursorCanvas.enabled = false;
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private static Sprite GenerateCursorSprite()
        {
            // 64x64 antialiased reticle with central dot and sleek outer ring
            int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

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
