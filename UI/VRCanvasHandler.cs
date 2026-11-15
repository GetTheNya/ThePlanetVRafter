using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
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

        private static readonly Dictionary<Material, Material> _materialCache = new Dictionary<Material, Material>();

        public Canvas? Canvas => _canvas;

        public void Initialize(Canvas canvas)
        {
            _canvas = canvas;
            _rectTransform = canvas.GetComponent<RectTransform>();

            // Convert to WorldSpace
            if (_canvas.renderMode != RenderMode.WorldSpace)
            {
                _canvas.renderMode = RenderMode.WorldSpace;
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

            // Create in-VR mouse cursor
            VRVirtualCursor.Create(_canvas);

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

            bool isWindowOpen = IsWindowOrMenuOpen();

            if (isWindowOpen)
            {
                // In menu/inventory: anchor in 3D world space at the moment it opened
                if (!_isAnchored)
                {
                    AnchorToCamera(activeCam, VRConfig.MenuDistance.Value, VRConfig.MenuScale.Value);
                    _isAnchored = true;
                }

                transform.position = _anchorPosition;
                transform.rotation = _anchorRotation;
                transform.localScale = Vector3.one * VRConfig.MenuScale.Value;
            }
            else
            {
                // Normal gameplay (HUD): follow player camera smoothly
                _isAnchored = false;

                Vector3 forward = activeCam.transform.forward;
                Vector3 targetPos = activeCam.transform.position + forward * VRConfig.HudDistance.Value;
                Quaternion targetRot = Quaternion.LookRotation(forward, activeCam.transform.up);

                // Smooth follow for comfortable HUD
                float followSpeed = VRConfig.HudFollowSpeed.Value;
                transform.position = Vector3.Lerp(transform.position, targetPos, Time.unscaledDeltaTime * followSpeed);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.unscaledDeltaTime * followSpeed);
                transform.localScale = Vector3.one * VRConfig.HudScale.Value;
            }
        }

        public void Recenter()
        {
            Camera? activeCam = VRUIManager.GetActiveCamera();
            if (activeCam == null)
                return;

            bool isWindowOpen = IsWindowOrMenuOpen();
            float dist = isWindowOpen ? VRConfig.MenuDistance.Value : VRConfig.HudDistance.Value;
            float scale = isWindowOpen ? VRConfig.MenuScale.Value : VRConfig.HudScale.Value;

            AnchorToCamera(activeCam, dist, scale);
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

        private bool IsWindowOrMenuOpen()
        {
            // In main menu (Intro), always treated as menu
            if (VRUIManager.IsIntroScene)
                return true;

            // Cursor unlocked means a window (Inventory, Crafting, Pause, etc.) is open
            if (Cursor.lockState != CursorLockMode.Locked || Cursor.visible)
                return true;

            return false;
        }

        private static void ApplyOverlayShader(Canvas canvas)
        {
            if (!VRConfig.PreventTerrainClipping.Value)
                return;

            var graphics = canvas.GetComponentsInChildren<Graphic>(true);
            foreach (var graphic in graphics)
            {
                if (graphic == null || graphic.materialForRendering == null)
                    continue;

                // Never overwrite the virtual cursor's dedicated sprite material
                if (graphic.GetComponent<VRVirtualCursor>() != null)
                    continue;

                Material mat = graphic.materialForRendering;
                if (!_materialCache.TryGetValue(mat, out var overlayMat))
                {
                    overlayMat = new Material(mat);
                    overlayMat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
                    _materialCache[mat] = overlayMat;
                }
                graphic.material = overlayMat;
            }
        }
    }
}
