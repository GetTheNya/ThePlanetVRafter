using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.Video;
using TMPro;
using ThePlanetVRafter.Config;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Attaches to game Canvases to convert them into VR-compatible WorldSpace screens.
    /// Handles 3D positioning, head alignment, distance scaling, and isolated Z-test rendering.
    /// </summary>
    public class VRCanvasHandler : MonoBehaviour
    {
        private Canvas? _canvas;
        private GraphicRaycaster? _raycaster;
        private RectTransform? _rectTransform;

        private bool _isAnchored;
        private Vector3 _anchorPosition;
        private Quaternion _anchorRotation;
        private bool _hudWasHidden;
        private bool _hiddenByMod;
        private int _lastHierarchyCount = -1;

        private static Material? s_OverlayDefaultMat;
        private static readonly HashSet<Material> s_OwnedOverlayMaterials = new HashSet<Material>();
        private static readonly Dictionary<Material, Material> s_FontMaterialClones = new Dictionary<Material, Material>();
        private static readonly Dictionary<Material, Material> s_GraphicMaterialClones = new Dictionary<Material, Material>();
        private static readonly List<Canvas> s_CanvasList = new List<Canvas>(16);
        private static readonly List<TMP_Text> s_TmpList = new List<TMP_Text>(64);
        private static readonly List<Graphic> s_GraphicList = new List<Graphic>(128);
        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");
        private static readonly List<VideoPlayer> s_VideoPlayers = new List<VideoPlayer>(2);

        public Canvas? Canvas => _canvas;
        public RectTransform? RectTransform => _rectTransform;
        public GraphicRaycaster? Raycaster => _raycaster;
        public bool IsHud { get; private set; }
        public bool IsScreenOverlay { get; private set; }

        public static bool IsVideoPlaying
        {
            get
            {
                for (int i = s_VideoPlayers.Count - 1; i >= 0; i--)
                {
                    var vp = s_VideoPlayers[i];
                    if (vp == null)
                    {
                        s_VideoPlayers.RemoveAt(i);
                        continue;
                    }
                    if (vp.isPlaying && vp.gameObject.activeInHierarchy)
                        return true;
                }
                return false;
            }
        }

        public bool HasActiveContent() => CanvasHasActiveContent(_canvas);

        public static bool CanvasHasActiveContent(Canvas? canvas)
        {
            if (canvas == null || !canvas.gameObject.activeInHierarchy || !canvas.enabled)
                return false;

            s_GraphicList.Clear();
            canvas.GetComponentsInChildren(false, s_GraphicList);
            bool hasContent = false;
            for (int i = 0; i < s_GraphicList.Count; i++)
            {
                var g = s_GraphicList[i];
                if (g != null && g.enabled && g.gameObject.activeInHierarchy)
                {
                    hasContent = true;
                    break;
                }
            }
            s_GraphicList.Clear();
            return hasContent;
        }

        public void Initialize(Canvas canvas)
        {
            _canvas = canvas;
            _rectTransform = canvas.GetComponent<RectTransform>();

            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0)
            {
                SetLayerRecursively(canvas.gameObject, uiLayer);
            }

            // Identify whether this canvas is a screen overlay (loading, fade, video) or the in-game HUD
            IsScreenOverlay = CheckIsScreenOverlay(canvas);
            if (IsScreenOverlay)
            {
                var vp = canvas.GetComponentInChildren<VideoPlayer>(true);
                if (vp != null && !s_VideoPlayers.Contains(vp))
                {
                    s_VideoPlayers.Add(vp);
                }
            }
            IsHud = !IsScreenOverlay && CheckIsHud(canvas);

            // Convert to WorldSpace
            if (_canvas.renderMode != RenderMode.WorldSpace)
            {
                _canvas.renderMode = RenderMode.WorldSpace;
            }

            // Preserve relative sorting order while boosting above standard 3D opaque geometry
            _canvas.overrideSorting = true;
            _canvas.sortingLayerID = 0;
            if (_canvas.sortingOrder < 1000)
            {
                _canvas.sortingOrder += 1000;
            }

            Vector2 targetSize = new Vector2(1920f, 1080f);
            if (_canvas.TryGetComponent<CanvasScaler>(out var scaler))
            {
                if (scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize &&
                    scaler.referenceResolution.x >= 100f && scaler.referenceResolution.y >= 100f)
                {
                    targetSize = scaler.referenceResolution;
                }
                scaler.enabled = false;
            }

            // Ensure GraphicRaycaster is attached for pointer events
            _raycaster = _canvas.GetComponent<GraphicRaycaster>();
            if (_raycaster == null)
            {
                _raycaster = _canvas.gameObject.AddComponent<GraphicRaycaster>();
            }
            _raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            if (_rectTransform != null)
            {
                _rectTransform.pivot = new Vector2(0.5f, 0.5f);
                _rectTransform.sizeDelta = targetSize;
            }

            // Apply ZTest Always to avoid terrain/prop clipping without mutating global materials
            ApplyOverlayShader(_canvas);
            _lastHierarchyCount = _canvas.transform.hierarchyCount;

            // Initial alignment
            Recenter();
        }

        private void OnEnable()
        {
            _isAnchored = false;
        }

        private void OnDisable()
        {
            _isAnchored = false;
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

            if (IsScreenOverlay)
            {
                SyncOverlayShadersIfHierarchyChanged();
                Vector3 forward = activeCam.transform.forward;
                transform.position = activeCam.transform.position + forward * VRConfig.MenuDistance.Value;
                transform.rotation = Quaternion.LookRotation(forward, activeCam.transform.up);
                transform.localScale = Vector3.one * VRConfig.MenuScale.Value;
                return;
            }

            bool isWindowOpen = IsAnyWindowOrMenuOpen();

            if (IsHud)
            {
                // Hide HUD canvas when a menu/inventory is open to prevent depth clutter
                if (isWindowOpen)
                {
                    if (_canvas.enabled)
                    {
                        _canvas.enabled = false;
                        _hiddenByMod = true;
                    }
                }
                else
                {
                    if (_hiddenByMod)
                    {
                        _canvas.enabled = true;
                        _hiddenByMod = false;
                        _hudWasHidden = true; // Snap gaze on return
                    }
                }

                if (_canvas.enabled)
                {
                    SyncOverlayShadersIfHierarchyChanged();
                    Vector3 forward = activeCam.transform.forward;
                    Vector3 targetPos = activeCam.transform.position + forward * VRConfig.HudDistance.Value;
                    Quaternion targetRot = Quaternion.LookRotation(forward, activeCam.transform.up);

                    if (_hudWasHidden)
                    {
                        // Snap immediately to gaze on first frame reopening from menu
                        _hudWasHidden = false;
                        transform.position = targetPos;
                        transform.rotation = targetRot;
                    }
                    else
                    {
                        // Smooth follow with frame-rate independent exponential decay
                        float t = 1f - Mathf.Exp(-VRConfig.HudFollowSpeed.Value * Time.unscaledDeltaTime);
                        transform.position = Vector3.Lerp(transform.position, targetPos, t);
                        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, t);
                    }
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
                        _lastHierarchyCount = _canvas.transform.hierarchyCount;
                    }
                    else
                    {
                        SyncOverlayShadersIfHierarchyChanged();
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

        private void SyncOverlayShadersIfHierarchyChanged()
        {
            if (_canvas == null || !_canvas.gameObject.activeInHierarchy || !_canvas.enabled)
                return;

            int hierarchyCount = _canvas.transform.hierarchyCount;
            if (hierarchyCount != _lastHierarchyCount)
            {
                _lastHierarchyCount = hierarchyCount;
                ApplyOverlayShader(_canvas);
            }
        }

        public void Recenter()
        {
            Camera? activeCam = VRUIManager.GetActiveCamera();
            if (activeCam == null)
                return;

            if (!IsScreenOverlay && _canvas != null && CheckIsScreenOverlay(_canvas))
            {
                IsScreenOverlay = true;
                IsHud = false;
            }
            else if (!IsHud && !IsScreenOverlay && _canvas != null && CheckIsHud(_canvas))
            {
                IsHud = true;
            }

            if (IsScreenOverlay)
            {
                Vector3 forward = activeCam.transform.forward;
                transform.position = activeCam.transform.position + forward * VRConfig.MenuDistance.Value;
                transform.rotation = Quaternion.LookRotation(forward, activeCam.transform.up);
                transform.localScale = Vector3.one * VRConfig.MenuScale.Value;
            }
            else if (IsHud)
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

            // Offset higher sorting order windows slightly closer to camera (0.5mm per step, capped at 12cm) to prevent Z-fighting
            float zOffset = _canvas != null
                ? Mathf.Clamp((_canvas.sortingOrder - 1000) * 0.0005f, 0f, 0.12f)
                : 0f;
            float actualDistance = Mathf.Max(0.2f, distance - zOffset);

            // Position at eye level in front of player
            _anchorPosition = cam.transform.position + planarForward * actualDistance;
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

        public static bool CheckIsHud(Canvas canvas)
        {
            if (canvas == null || VRUIManager.IsIntroScene) return false;
            if (CheckIsScreenOverlay(canvas)) return false;
            if (canvas.GetComponentInChildren<SpaceCraft.UiWindow>(true) != null) return false;

            string name = canvas.gameObject.name;
            if (name.IndexOf("hud", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.Equals("CanvasCompass", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasTutorial", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasWorldStatus", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasPins", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasPlayerView", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasInformationsDisplayer", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasBuilderWorldDisplayer", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasEarlyAccess", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasPlanetInfosDisplayer", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasGroupInfosDisplayer", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("DriveInputHints", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasSaving", System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return canvas.GetComponentInChildren<SpaceCraft.BaseHudHandler>(true) != null ||
                   canvas.GetComponentInChildren<SpaceCraft.CanvasCompass>(true) != null;
        }

        public static bool CheckIsScreenOverlay(Canvas canvas)
        {
            if (canvas == null) return false;

            string name = canvas.gameObject.name;
            if (name.IndexOf("CanvasLoading", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("BlackScreen", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Intro4k", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return canvas.GetComponentInChildren<VideoPlayer>(true) != null;
        }

        public static void ApplyOverlayShader(Canvas canvas)
        {
            if (canvas == null)
                return;

            ApplyOverlayShaderToHierarchy(canvas.gameObject, canvas);
        }

        public static void ApplyOverlayShaderToHierarchy(GameObject root, Canvas? knownRootCanvas = null)
        {
            if (root == null)
                return;

            Canvas? rootCanvas = knownRootCanvas;
            if (rootCanvas == null)
            {
                var parentCanvas = root.GetComponentInParent<Canvas>(true);
                rootCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;
            }
            else
            {
                rootCanvas = rootCanvas.rootCanvas;
            }

            if (rootCanvas == null || !rootCanvas.TryGetComponent<VRCanvasHandler>(out _))
                return;

            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0 && root.layer != uiLayer)
            {
                root.layer = uiLayer;
            }

            // Preserve relative sorting of nested overrideSorting canvases (tooltips, popups, dropdowns) above the boosted root canvas
            s_CanvasList.Clear();
            root.GetComponentsInChildren(true, s_CanvasList);
            for (int i = 0; i < s_CanvasList.Count; i++)
            {
                var nested = s_CanvasList[i];
                if (nested == null) continue;

                if (uiLayer >= 0 && nested.gameObject.layer != uiLayer)
                    nested.gameObject.layer = uiLayer;

                if (nested != rootCanvas && nested.overrideSorting && nested.sortingOrder < 1000)
                {
                    nested.sortingOrder += 1000;
                }
            }
            s_CanvasList.Clear();

            bool preventClipping = VRConfig.PreventTerrainClipping.Value;

            // 1. One cached clone of the standard UI material with ZTest Always
            if (preventClipping && s_OverlayDefaultMat == null)
            {
                var baseMat = Canvas.GetDefaultCanvasMaterial();
                if (baseMat != null)
                {
                    s_OverlayDefaultMat = new Material(baseMat)
                    {
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    s_OverlayDefaultMat.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                    s_OverlayDefaultMat.renderQueue = 4000;
                    s_OwnedOverlayMaterials.Add(s_OverlayDefaultMat);
                }
            }

            var defaultMat = Canvas.GetDefaultCanvasMaterial();

            // 2. Patch TextMeshPro font shared materials via isolated clones without re-cloning
            s_TmpList.Clear();
            root.GetComponentsInChildren(true, s_TmpList);
            for (int i = 0; i < s_TmpList.Count; i++)
            {
                var tmp = s_TmpList[i];
                if (tmp == null) continue;

                if (uiLayer >= 0 && tmp.gameObject.layer != uiLayer)
                    tmp.gameObject.layer = uiLayer;

                if (!preventClipping)
                    continue;

                var fontMat = tmp.fontSharedMaterial;
                if (fontMat == null || s_OwnedOverlayMaterials.Contains(fontMat))
                    continue;

                if (!s_FontMaterialClones.TryGetValue(fontMat, out var clone) || clone == null)
                {
                    clone = new Material(fontMat)
                    {
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    clone.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                    clone.renderQueue = 4000;
                    s_FontMaterialClones[fontMat] = clone;
                    s_OwnedOverlayMaterials.Add(clone);
                }
                tmp.fontSharedMaterial = clone;
            }
            s_TmpList.Clear();

            // 3. Patch Graphic materials without mutating shared global materials or re-cloning
            s_GraphicList.Clear();
            root.GetComponentsInChildren(true, s_GraphicList);
            for (int i = 0; i < s_GraphicList.Count; i++)
            {
                var graphic = s_GraphicList[i];
                if (graphic == null) continue;

                if (uiLayer >= 0 && graphic.gameObject.layer != uiLayer)
                    graphic.gameObject.layer = uiLayer;

                if (!preventClipping || graphic is TMP_Text)
                    continue;

                Material currentMat = graphic.material;
                if (currentMat == null || currentMat == defaultMat)
                {
                    if (s_OverlayDefaultMat != null)
                    {
                        graphic.material = s_OverlayDefaultMat;
                    }
                    continue;
                }

                if (s_OwnedOverlayMaterials.Contains(currentMat))
                    continue;

                if (!s_GraphicMaterialClones.TryGetValue(currentMat, out var clone) || clone == null)
                {
                    clone = new Material(currentMat)
                    {
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    clone.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                    clone.renderQueue = 4000;
                    s_GraphicMaterialClones[currentMat] = clone;
                    s_OwnedOverlayMaterials.Add(clone);
                }
                graphic.material = clone;
            }
            s_GraphicList.Clear();
        }

        private static void SetLayerRecursively(GameObject obj, int newLayer)
        {
            if (obj == null) return;
            obj.layer = newLayer;
            Transform t = obj.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                var child = t.GetChild(i);
                if (child != null)
                {
                    SetLayerRecursively(child.gameObject, newLayer);
                }
            }
        }

        public static void CleanupDestroyedMaterials()
        {
            s_VideoPlayers.RemoveAll(v => v == null);
            s_OwnedOverlayMaterials.RemoveWhere(m => m == null);
            CleanupCloneDictionary(s_FontMaterialClones);
            CleanupCloneDictionary(s_GraphicMaterialClones);
        }

        private static void CleanupCloneDictionary(Dictionary<Material, Material> dict)
        {
            var deadKeys = new List<Material>();
            foreach (var kvp in dict)
            {
                Material key = kvp.Key;
                Material? val = kvp.Value;
                bool keyDead = key == null;
                bool valDead = val == null;
                if (keyDead || valDead)
                {
                    if (key is not null)
                    {
                        deadKeys.Add(key);
                    }
                    if (keyDead && !valDead && val is not null)
                    {
                        s_OwnedOverlayMaterials.Remove(val);
                        Destroy(val);
                    }
                }
            }

            for (int i = 0; i < deadKeys.Count; i++)
            {
                dict.Remove(deadKeys[i]);
            }
        }
    }
}
