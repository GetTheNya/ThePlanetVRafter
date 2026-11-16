using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using TMPro;
using ThePlanetVRafter.Config;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Attaches to game Canvases to convert them into VR-compatible WorldSpace screens.
    /// Handles 3D positioning, head alignment, distance scaling, and Z-test rendering.
    /// </summary>
    public class VRCanvasHandler : MonoBehaviour
    {
        private Canvas? _canvas;
        private GraphicRaycaster? _raycaster;
        private RectTransform? _rectTransform;

        private bool _isAnchored;
        private Vector3 _anchorPosition;
        private Quaternion _anchorRotation;

        private static readonly HashSet<Material> _patchedMaterials = new HashSet<Material>();

        public Canvas? Canvas => _canvas;
        public bool IsHud { get; private set; }

        public void Initialize(Canvas canvas)
        {
            _canvas = canvas;
            _rectTransform = canvas.GetComponent<RectTransform>();

            // Identify whether this canvas is the in-game HUD
            IsHud = !VRUIManager.IsIntroScene && (
                canvas.GetComponentInChildren<SpaceCraft.BaseHudHandler>(true) != null ||
                canvas.GetComponentInChildren<SpaceCraft.CanvasCompass>(true) != null ||
                canvas.gameObject.name.IndexOf("hud", System.StringComparison.OrdinalIgnoreCase) >= 0
            ) && canvas.GetComponentInChildren<SpaceCraft.UiWindow>(true) == null;

            // Convert to WorldSpace
            if (_canvas.renderMode != RenderMode.WorldSpace)
            {
                _canvas.renderMode = RenderMode.WorldSpace;
            }

            // Force high sorting order so UI always renders in front of 3D meshes & background objects
            _canvas.overrideSorting = true;
            _canvas.sortingOrder = 1000;

            // Disable CanvasScaler to avoid fighting worldspace dimensions & localScale
            if (_canvas.TryGetComponent<CanvasScaler>(out var scaler))
            {
                scaler.enabled = false;
            }

            // Ensure GraphicRaycaster is attached for pointer events
            _raycaster = _canvas.GetComponent<GraphicRaycaster>();
            if (_raycaster == null)
            {
                _raycaster = _canvas.gameObject.AddComponent<GraphicRaycaster>();
            }
            _raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            // Set size if zero
            if (_rectTransform != null)
            {
                if (_rectTransform.sizeDelta.x < 100 || _rectTransform.sizeDelta.y < 100)
                {
                    _rectTransform.sizeDelta = new Vector2(1920f, 1080f);
                }
            }

            // Create in-VR mouse cursor only on interactive menus/windows (not on HUD)
            if (!IsHud)
            {
                VRVirtualCursor.Create(_canvas);
            }

            // Apply ZTest Always to avoid terrain/prop clipping
            ApplyOverlayShader(_canvas);

            // Initial alignment
            Recenter();
        }

        private void LateUpdate()
        {
            if (_canvas == null)
                return;

            Camera? activeCam = VRUIManager.GetActiveCamera();
            if (activeCam == null)
                return;

            if (_canvas.worldCamera != activeCam)
            {
                _canvas.worldCamera = activeCam;
            }

            bool isWindowOpen = IsAnyWindowOrMenuOpen();

            if (IsHud)
            {
                // Hide HUD canvas when a menu/inventory is open to prevent depth clutter
                if (_canvas.enabled == isWindowOpen)
                {
                    _canvas.enabled = !isWindowOpen;
                }

                if (!isWindowOpen)
                {
                    // Smooth follow with frame-rate independent exponential decay
                    Vector3 forward = activeCam.transform.forward;
                    Vector3 targetPos = activeCam.transform.position + forward * VRConfig.HudDistance.Value;
                    Quaternion targetRot = Quaternion.LookRotation(forward, activeCam.transform.up);

                    float t = 1f - Mathf.Exp(-VRConfig.HudFollowSpeed.Value * Time.unscaledDeltaTime);
                    transform.position = Vector3.Lerp(transform.position, targetPos, t);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, t);
                    transform.localScale = Vector3.one * VRConfig.HudScale.Value;
                }
            }
            else
            {
                if (isWindowOpen)
                {
                    // In menu/inventory: anchor in 3D world space at the moment it opened
                    if (!_isAnchored)
                    {
                        AnchorToCamera(activeCam, VRConfig.MenuDistance.Value, VRConfig.MenuScale.Value);
                        _isAnchored = true;

                        // Ensure dynamic elements (e.g. inventory icons, tooltips) get overlay shaders
                        ApplyOverlayShader(_canvas);
                    }

                    transform.position = _anchorPosition;
                    transform.rotation = _anchorRotation;
                    transform.localScale = Vector3.one * VRConfig.MenuScale.Value;
                }
                else
                {
                    _isAnchored = false;
                }
            }
        }

        public void Recenter()
        {
            Camera? activeCam = VRUIManager.GetActiveCamera();
            if (activeCam == null)
                return;

            if (IsHud)
            {
                Vector3 forward = activeCam.transform.forward;
                transform.position = activeCam.transform.position + forward * VRConfig.HudDistance.Value;
                transform.rotation = Quaternion.LookRotation(forward, activeCam.transform.up);
                transform.localScale = Vector3.one * VRConfig.HudScale.Value;
            }
            else
            {
                AnchorToCamera(activeCam, VRConfig.MenuDistance.Value, VRConfig.MenuScale.Value);
            }
        }

        private void AnchorToCamera(Camera cam, float distance, float scale)
        {
            Vector3 camForward = cam.transform.forward;
            Vector3 planarForward = new Vector3(camForward.x, 0f, camForward.z);
            if (planarForward.sqrMagnitude < 0.01f)
            {
                planarForward = camForward;
            }
            planarForward.Normalize();

            // Position at eye level in front of player
            _anchorPosition = cam.transform.position + planarForward * distance;
            _anchorRotation = Quaternion.LookRotation(planarForward, Vector3.up);

            transform.position = _anchorPosition;
            transform.rotation = _anchorRotation;
            transform.localScale = Vector3.one * scale;
        }

        public static bool IsAnyWindowOrMenuOpen()
        {
            // In main menu (Intro), always treated as menu
            if (VRUIManager.IsIntroScene)
                return true;

            // Cursor unlocked means a window (Inventory, Crafting, Pause, etc.) is open
            if (Cursor.lockState != CursorLockMode.Locked || Cursor.visible)
                return true;

            return false;
        }

        public static void ApplyOverlayShader(Canvas canvas)
        {
            if (!VRConfig.PreventTerrainClipping.Value)
                return;

            _patchedMaterials.RemoveWhere(m => m == null);

            // 1. Globally disable ZTest on standard UI elements via default canvas material & force overlay queue
            var defaultMat = Canvas.GetDefaultCanvasMaterial();
            if (defaultMat != null && _patchedMaterials.Add(defaultMat))
            {
                defaultMat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
                defaultMat.renderQueue = 4000;
            }

            // 2. Patch TextMeshPro font shared materials
            var tmpTexts = canvas.GetComponentsInChildren<TMP_Text>(true);
            foreach (var tmp in tmpTexts)
            {
                if (tmp == null) continue;
                var fontMat = tmp.fontSharedMaterial;
                if (fontMat != null && _patchedMaterials.Add(fontMat))
                {
                    fontMat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
                    fontMat.renderQueue = 4000;
                }
            }

            // 3. Patch custom Graphic materials
            var graphics = canvas.GetComponentsInChildren<Graphic>(true);
            foreach (var graphic in graphics)
            {
                if (graphic == null) continue;
                if (graphic.GetComponent<VRVirtualCursor>() != null) continue;

                Material mat = graphic.material;
                if (mat != null && mat != defaultMat && _patchedMaterials.Add(mat))
                {
                    mat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
                    mat.renderQueue = 4000;
                }
            }
        }
    }
}