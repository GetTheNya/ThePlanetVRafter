using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using UnityEngine.Video;
using TMPro;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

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
        private RectTransform? _backdropRect;

        private bool _isAnchored;
        private bool _needsSanitizeOnEnable;
        private Vector3 _anchorPosition;
        private Quaternion _anchorRotation;
        private Vector3 _anchorOriginPos;
        private Vector3 _anchorForward = Vector3.forward;
        private float _lastAnchorDistance = -1f;
        private Transform? _anchorAttachedRig;
        private Vector3 _anchorRigLocalOrigin;
        private Vector3 _anchorRigLocalForward = Vector3.forward;
        private bool _hudWasHidden;
        private bool _hiddenByMod;
        private bool _hiddenByWizard;
        private CanvasGroup? _hudCanvasGroup;
        private bool _addedHudCanvasGroup;
        private float _savedHudCgAlpha = 1f;
        private bool _savedHudCgBlocksRaycasts = true;
        private bool _savedHudCgInteractable = true;
        private int _lastHiddenHierarchyCount = -1;
        private readonly List<Canvas> _disabledNestedCanvases = new List<Canvas>(16);
        private int _lastHierarchyCount = -1;
        private float _nextSanitizeTime;
        private int _initialSanitizeFrames;
        private const float UiSanitizeInterval = 0.1f;
        private const string BackdropObjectName = "VRWindowBackdrop";
        private const int TooltipBaseSortingOrder = 25000;
        private const int MaxCanvasSortingOrder = 32760;
        private static readonly Color BackdropColor = new Color(0.02f, 0.03f, 0.05f, 0.72f);

        private static Material? s_OverlayDefaultMat;
        private static readonly HashSet<Material> s_OwnedOverlayMaterials = new HashSet<Material>();
        private static readonly Dictionary<Material, Material> s_FontMaterialClones = new Dictionary<Material, Material>();
        private static readonly Dictionary<Material, Material> s_GraphicMaterialClones = new Dictionary<Material, Material>();
        private static readonly List<Material> s_DeadMaterialKeys = new List<Material>(16);
        private static readonly List<Canvas> s_CanvasList = new List<Canvas>(16);
        private static readonly List<TMP_Text> s_TmpList = new List<TMP_Text>(64);
        private static readonly List<Graphic> s_GraphicList = new List<Graphic>(128);
        private static readonly List<RectTransform> s_RectList = new List<RectTransform>(256);
        private static readonly HashSet<RectTransform> s_DirtyLayouts = new HashSet<RectTransform>();
        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");
        private static readonly List<VideoPlayer> s_VideoPlayers = new List<VideoPlayer>(2);

        public Canvas? Canvas => _canvas;
        public RectTransform? RectTransform => _rectTransform;
        public GraphicRaycaster? Raycaster => _raycaster;
        public bool IsHud { get; private set; }
        public bool IsSuppressedByWristHud { get; private set; }
        public bool IsAlwaysHiddenHud { get; private set; }
        public bool IsScreenOverlay { get; private set; }
        public bool IsTooltipCanvas { get; private set; }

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

        public static void ShutdownStaticResources()
        {
            foreach (var mat in s_OwnedOverlayMaterials)
            {
                if (mat != null)
                {
                    Destroy(mat);
                }
            }

            s_OverlayDefaultMat = null;
            s_OwnedOverlayMaterials.Clear();
            s_FontMaterialClones.Clear();
            s_GraphicMaterialClones.Clear();
            s_DeadMaterialKeys.Clear();
            s_VideoPlayers.Clear();
            s_CanvasList.Clear();
            s_TmpList.Clear();
            s_GraphicList.Clear();
            s_RectList.Clear();
            s_DirtyLayouts.Clear();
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
                if (g != null &&
                    g.enabled &&
                    g.gameObject.activeInHierarchy &&
                    g.gameObject.name != BackdropObjectName)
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
                VRGameContext.SetLayerRecursively(canvas.gameObject, uiLayer);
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
            IsTooltipCanvas = !IsScreenOverlay && CheckIsTooltipCanvas(canvas);
            IsHud = !IsScreenOverlay && !IsTooltipCanvas && CheckIsHud(canvas);
            IsSuppressedByWristHud = IsHud && CheckSuppressedByWristHud(canvas);
            IsAlwaysHiddenHud = IsHud && CheckAlwaysHiddenHud(canvas);

            // Convert to WorldSpace
            if (_canvas.renderMode != RenderMode.WorldSpace)
            {
                _canvas.renderMode = RenderMode.WorldSpace;
            }

            /// Preserve relative sorting order while boosting above standard 3D opaque geometry
            _canvas.overrideSorting = true;
            _canvas.sortingLayerID = 0;
            if (IsTooltipCanvas)
            {
                ElevateCanvasSorting(_canvas, TooltipBaseSortingOrder);
            }
            else if (_canvas.sortingOrder < 1000)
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
            if (IsTooltipCanvas)
            {
                _raycaster.enabled = false;
            }

            if (_rectTransform != null)
            {
                _rectTransform.pivot = new Vector2(0.5f, 0.5f);
                _rectTransform.sizeDelta = targetSize;
            }

            EnsureBackdrop();

            // Apply ZTest Always to avoid terrain/prop clipping without mutating global materials
            ApplyOverlayShader(_canvas);
            _lastHierarchyCount = _canvas.transform.hierarchyCount;

            // Initial alignment
            Recenter();

            if (IsAlwaysHiddenHud)
            {
                SetHudHidden(true);
            }
        }

        private void OnEnable()
        {
            _needsSanitizeOnEnable = true;
            _initialSanitizeFrames = 3;

            if (_hiddenByMod)
            {
                _lastHiddenHierarchyCount = -1;
            }

            if (IsAlwaysHiddenHud)
            {
                SetHudHidden(true);
            }

            if (_backdropRect != null)
            {
                _backdropRect.SetAsFirstSibling();
            }

            if (!VRGameContext.IsAnyWindowOrMenuOpen())
            {
                _isAnchored = false;
                _anchorAttachedRig = null;
            }
        }

        private void OnDisable()
        {
            if (!VRGameContext.IsAnyWindowOrMenuOpen())
            {
                _isAnchored = false;
                _anchorAttachedRig = null;
            }
        }

        private void OnDestroy()
        {
            _disabledNestedCanvases.Clear();
            VRUIManager.UnregisterHandler(this);
        }

        private void LateUpdate()
        {
            if (_canvas == null)
                return;

            Camera? activeCam = VRGameContext.GetActiveCamera();
            if (activeCam == null)
                return;

            if (_canvas.worldCamera != activeCam)
            {
                _canvas.worldCamera = activeCam;
            }

            if (IsScreenOverlay)
            {
                SyncOverlayShadersIfHierarchyChanged();
                PlaceFacingCamera(activeCam, VRConfig.MenuDistance.Value, VRConfig.MenuScale.Value);
                return;
            }

            if (VRSetupWizard.IsOpen || VRGameVersionWarning.IsOpen || VRUpdateChangelogPopup.IsOpen)
            {
                if (_canvas.enabled)
                {
                    _canvas.enabled = false;
                    _hiddenByWizard = true;
                }
                return;
            }
            else if (_hiddenByWizard)
            {
                _canvas.enabled = true;
                _hiddenByWizard = false;
            }

            if (IsTooltipCanvas)
            {
                SyncOverlayShadersIfHierarchyChanged();
                if (VRLaserPointer.HasValidHit && VRLaserPointer.LastHitCanvas != null)
                {
                    AlignTooltipToCanvas(transform, VRLaserPointer.LastHitCanvas);
                }
                else if (!_isAnchored)
                {
                    AnchorToCamera(activeCam, VRConfig.MenuDistance.Value, VRConfig.MenuScale.Value);
                    _isAnchored = true;
                }
                return;
            }

            bool isWindowOpen = VRGameContext.IsAnyWindowOrMenuOpen();

            if (IsHud)
            {
                bool suppressForWrist = IsSuppressedByWristHud && VRConfig.EnableWristHud.Value;

                // Hide HUD canvas (including nested overrideSorting canvases) when a menu is open, moved to the wrist watch, or always hidden
                SetHudHidden(isWindowOpen || suppressForWrist || IsAlwaysHiddenHud);

                if (_canvas.enabled)
                {
                    SyncOverlayShadersIfHierarchyChanged();
                    if (_hudWasHidden)
                    {
                        _hudWasHidden = false;
                    }

                    if (VRMenuAnchorManager.TryGetGameplayHudAnchor(
                        activeCam,
                        out Vector3 hudOrigin,
                        out Vector3 hudForward,
                        out Quaternion hudRot))
                    {
                        ApplyHudAnchorPose(hudOrigin, hudForward, hudRot);
                    }
                }
            }
            else
            {
                if (isWindowOpen)
                {
                    if (!_isAnchored || _needsSanitizeOnEnable)
                    {
                        bool lockedToManager = TryAnchorFromManager(activeCam, VRConfig.MenuDistance.Value, VRConfig.MenuScale.Value);
                        _isAnchored = lockedToManager;
                        _needsSanitizeOnEnable = false;
                        _initialSanitizeFrames = 3;
                        _nextSanitizeTime = Time.unscaledTime + UiSanitizeInterval;

                        SanitizeUiHierarchy(_canvas);
                        ApplyOverlayShader(_canvas);
                    }

                    if (_anchorAttachedRig != null)
                    {
                        if (!VRVehicleController.IsDriving)
                        {
                            _anchorAttachedRig = null;
                        }
                        else
                        {
                            UpdateRigAnchoredPose(_anchorAttachedRig);
                        }
                    }

                    float liveDist = VRConfig.MenuDistance.Value;
                    if (!Mathf.Approximately(liveDist, _lastAnchorDistance))
                    {
                        _lastAnchorDistance = liveDist;
                        _anchorPosition = ComputeAnchoredPosition(_anchorOriginPos, _anchorForward, liveDist, _canvas.sortingOrder);
                    }

                    transform.position = _anchorPosition;
                    transform.rotation = _anchorRotation;
                    transform.localScale = Vector3.one * VRConfig.MenuScale.Value;

                    if (_initialSanitizeFrames > 0)
                    {
                        _initialSanitizeFrames--;
                        if (SanitizeUiHierarchy(_canvas))
                        {
                            ApplyOverlayShader(_canvas);
                        }
                    }
                    else if (Time.unscaledTime >= _nextSanitizeTime)
                    {
                        _nextSanitizeTime = Time.unscaledTime + UiSanitizeInterval;
                        if (SanitizeUiHierarchy(_canvas))
                        {
                            ApplyOverlayShader(_canvas);
                        }
                    }
                }
                else
                {
                    _isAnchored = false;
                    _anchorAttachedRig = null;
                    _initialSanitizeFrames = 0;
                }
            }
        }

        private void SetHudHidden(bool hide)
        {
            if (_canvas == null)
                return;

            if (hide)
            {
                bool enteringHidden = !_hiddenByMod;
                _hiddenByMod = true;

                if (_canvas.enabled)
                {
                    _canvas.enabled = false;
                }

                if (enteringHidden)
                {
                    if (_hudCanvasGroup == null)
                    {
                        _hudCanvasGroup = _canvas.GetComponent<CanvasGroup>();
                        if (_hudCanvasGroup == null)
                        {
                            _hudCanvasGroup = _canvas.gameObject.AddComponent<CanvasGroup>();
                            _addedHudCanvasGroup = true;
                        }
                    }

                    if (!_addedHudCanvasGroup && _hudCanvasGroup != null)
                    {
                        _savedHudCgAlpha = _hudCanvasGroup.alpha;
                        _savedHudCgBlocksRaycasts = _hudCanvasGroup.blocksRaycasts;
                        _savedHudCgInteractable = _hudCanvasGroup.interactable;
                    }
                }

                if (_hudCanvasGroup != null)
                {
                    if (_hudCanvasGroup.alpha != 0f) _hudCanvasGroup.alpha = 0f;
                    if (_hudCanvasGroup.blocksRaycasts) _hudCanvasGroup.blocksRaycasts = false;
                    if (_hudCanvasGroup.interactable) _hudCanvasGroup.interactable = false;
                }

                int hierarchyCount = _canvas.transform.hierarchyCount;
                if (enteringHidden || hierarchyCount != _lastHiddenHierarchyCount)
                {
                    _lastHiddenHierarchyCount = hierarchyCount;
                    DisableNestedCanvases();
                }
            }
            else if (_hiddenByMod)
            {
                _canvas.enabled = true;

                if (_hudCanvasGroup != null)
                {
                    _hudCanvasGroup.alpha = _addedHudCanvasGroup ? 1f : _savedHudCgAlpha;
                    _hudCanvasGroup.blocksRaycasts = _addedHudCanvasGroup || _savedHudCgBlocksRaycasts;
                    _hudCanvasGroup.interactable = _addedHudCanvasGroup || _savedHudCgInteractable;
                }

                for (int i = 0; i < _disabledNestedCanvases.Count; i++)
                {
                    var nested = _disabledNestedCanvases[i];
                    if (nested != null && nested != _canvas)
                    {
                        nested.enabled = true;
                    }
                }
                _disabledNestedCanvases.Clear();

                _hiddenByMod = false;
                _hudWasHidden = true; // Snap gaze on return
                _lastHiddenHierarchyCount = -1;
            }
        }

        private void DisableNestedCanvases()
        {
            if (_canvas == null)
                return;

            for (int i = _disabledNestedCanvases.Count - 1; i >= 0; i--)
            {
                if (_disabledNestedCanvases[i] == null)
                {
                    _disabledNestedCanvases.RemoveAt(i);
                }
            }

            s_CanvasList.Clear();
            _canvas.GetComponentsInChildren(true, s_CanvasList);
            for (int i = 0; i < s_CanvasList.Count; i++)
            {
                var nested = s_CanvasList[i];
                if (nested == null || nested == _canvas || !nested.enabled)
                    continue;

                nested.enabled = false;
                if (!_disabledNestedCanvases.Contains(nested))
                {
                    _disabledNestedCanvases.Add(nested);
                }
            }
            s_CanvasList.Clear();
        }

        private void PlaceFacingCamera(Camera cam, float distance, float scale)
        {
            Vector3 forward = cam.transform.forward;
            transform.position = cam.transform.position + forward * distance;
            transform.rotation = Quaternion.LookRotation(forward, cam.transform.up);
            transform.localScale = Vector3.one * scale;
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

        /// <summary>
        /// Repairs UI elements corrupted by SetParent(container, worldPositionStays: true)
        /// under a rotated, 0.001-scaled WorldSpace canvas.
        /// Returns true if any element needed fixing.
        /// </summary>
        public static bool SanitizeUiHierarchy(Canvas canvas)
        {
            if (canvas == null || !canvas.gameObject.activeInHierarchy)
                return false;

            int uiLayer = LayerMask.NameToLayer("UI");
            RectTransform? rootRect = canvas.GetComponent<RectTransform>();
            bool anyFixed = false;

            s_RectList.Clear();
            s_DirtyLayouts.Clear();
            canvas.GetComponentsInChildren(false, s_RectList);

            for (int i = 0; i < s_RectList.Count; i++)
            {
                var rt = s_RectList[i];
                if (rt == null || rt == rootRect || rt.TryGetComponent<VRVirtualCursor>(out _))
                    continue;

                bool fixedThis = false;

                if (uiLayer >= 0 && rt.gameObject.layer != uiLayer)
                {
                    rt.gameObject.layer = uiLayer;
                    fixedThis = true;
                }

                // 1. Flatten Z drift (preserving deliberate popup depth markers) and extreme X/Y explosions
                Vector3 lp = rt.localPosition;
                float expectedZ = 0f;
                if (rt.TryGetComponent<VRPopupDepthMarker>(out var depthMarker) && depthMarker.IsActive)
                {
                    expectedZ = depthMarker.TargetLocalZ;
                }

                bool badZ = Mathf.Abs(lp.z - expectedZ) > 0.01f;
                bool badX = Mathf.Abs(lp.x) > 15000f;
                bool badY = Mathf.Abs(lp.y) > 15000f;
                if (badZ || badX || badY)
                {
                    rt.localPosition = new Vector3(badX ? 0f : lp.x, badY ? 0f : lp.y, expectedZ);
                    fixedThis = true;
                }

                // 2. Strip X/Y tilt (from inverse canvas Yaw) while preserving valid 2D Z-roll
                Quaternion lr = rt.localRotation;
                if (Mathf.Abs(lr.x) > 0.001f || Mathf.Abs(lr.y) > 0.001f)
                {
                    float zwLenSq = lr.z * lr.z + lr.w * lr.w;
                    if (zwLenSq > 0.0001f)
                    {
                        float invLen = 1f / Mathf.Sqrt(zwLenSq);
                        rt.localRotation = new Quaternion(0f, 0f, lr.z * invLen, lr.w * invLen);
                    }
                    else
                    {
                        rt.localRotation = Quaternion.identity;
                    }
                    fixedThis = true;
                }

                // 3. Clamp exploded localScale (e.g., 1 / 0.001 = 1000)
                Vector3 ls = rt.localScale;
                if (Mathf.Abs(ls.x) > 10f || Mathf.Abs(ls.y) > 10f || Mathf.Abs(ls.z) > 10f)
                {
                    rt.localScale = Vector3.one;
                    fixedThis = true;
                }

                if (fixedThis)
                {
                    anyFixed = true;
                    if (rt.parent is RectTransform parentRect)
                    {
                        s_DirtyLayouts.Add(parentRect);
                    }
                }
            }

            if (s_DirtyLayouts.Count > 0)
            {
                foreach (var parentRect in s_DirtyLayouts)
                {
                    if (parentRect != null)
                    {
                        LayoutRebuilder.MarkLayoutForRebuild(parentRect);
                    }
                }
                s_DirtyLayouts.Clear();
            }

            s_RectList.Clear();
            return anyFixed;
        }

        public void Recenter()
        {
            Camera? activeCam = VRGameContext.GetActiveCamera();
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
                PlaceFacingCamera(activeCam, VRConfig.MenuDistance.Value, VRConfig.MenuScale.Value);
            }
            else if (IsHud)
            {
                if (VRMenuAnchorManager.TryGetGameplayHudAnchor(
                    activeCam,
                    out Vector3 hudOrigin,
                    out Vector3 hudForward,
                    out Quaternion hudRot))
                {
                    ApplyHudAnchorPose(hudOrigin, hudForward, hudRot);
                }
            }
            else
            {
                AnchorToCamera(activeCam, VRConfig.MenuDistance.Value, VRConfig.MenuScale.Value);
            }
        }

        private static Vector3 ComputeAnchoredPosition(Vector3 origin, Vector3 forward, float distance, int sortingOrder)
        {
            float zOffset = sortingOrder >= 1000
                ? Mathf.Clamp(0.025f + (sortingOrder - 1000) * 0.0005f, 0.025f, 0.12f)
                : Mathf.Clamp(sortingOrder * 0.0005f, 0f, 0.06f);
            return origin + forward * Mathf.Max(0.2f, distance - zOffset);
        }

        private bool TryAnchorFromManager(Camera cam, float distance, float scale)
        {
            if (VRMenuAnchorManager.TryGetActiveAnchorForCanvas(
                out Vector3 mgrOrigin,
                out Vector3 mgrForward,
                out Quaternion mgrRotation,
                out Transform? mgrRig))
            {
                ApplyAnchorPose(mgrOrigin, mgrForward, mgrRotation, mgrRig, distance, scale);
                return true;
            }

            // While waiting for HMD pose tracking to stabilize in Intro, hold softly along horizon without locking
            Vector3 tempFwd = VRMenuAnchorManager.ComputeHorizonForward(cam);
            ApplyAnchorPose(cam.transform.position, tempFwd, Quaternion.LookRotation(tempFwd, Vector3.up), null, distance, scale);
            return false;
        }

        private void AnchorToCamera(Camera cam, float distance, float scale)
        {
            if (VRMenuAnchorManager.TryGetActiveAnchorForCanvas(
                out Vector3 mgrOrigin,
                out Vector3 mgrForward,
                out Quaternion mgrRotation,
                out Transform? mgrRig))
            {
                ApplyAnchorPose(mgrOrigin, mgrForward, mgrRotation, mgrRig, distance, scale);
                _isAnchored = true;
                return;
            }

            Vector3 planarForward = VRMenuAnchorManager.ComputeHorizonForward(cam);
            Transform? drivingRig = VRVehicleController.IsDriving ? VRCameraController.ActiveRig : null;
            ApplyAnchorPose(
                cam.transform.position,
                planarForward,
                Quaternion.LookRotation(planarForward, Vector3.up),
                drivingRig,
                distance,
                scale);
            _isAnchored = !VRUIManager.IsIntroScene && VRGameContext.IsAnyWindowOrMenuOpen();
        }

        private void ApplyAnchorPose(
            Vector3 origin,
            Vector3 forward,
            Quaternion rotation,
            Transform? drivingRig,
            float distance,
            float scale)
        {
            _anchorOriginPos = origin;
            _anchorForward = forward;
            _lastAnchorDistance = distance;

            if (drivingRig != null)
            {
                _anchorAttachedRig = drivingRig;
                if (VRMenuAnchorManager.TryGetSessionRigLocalAnchor(
                    drivingRig,
                    out Vector3 sessionLocalOrigin,
                    out Vector3 sessionLocalForward))
                {
                    _anchorRigLocalOrigin = sessionLocalOrigin;
                    _anchorRigLocalForward = sessionLocalForward;
                    _anchorOriginPos = drivingRig.TransformPoint(_anchorRigLocalOrigin);

                    Vector3 worldFwd = drivingRig.TransformDirection(_anchorRigLocalForward);
                    Vector3 planarFwd = new Vector3(worldFwd.x, 0f, worldFwd.z);
                    if (planarFwd.sqrMagnitude > 0.0001f)
                    {
                        _anchorForward = planarFwd.normalized;
                    }
                    rotation = Quaternion.LookRotation(_anchorForward, Vector3.up);
                }
                else
                {
                    _anchorRigLocalOrigin = drivingRig.InverseTransformPoint(_anchorOriginPos);
                    _anchorRigLocalForward = drivingRig.InverseTransformDirection(_anchorForward);
                }
            }
            else
            {
                _anchorAttachedRig = null;
            }

            int order = _canvas != null ? _canvas.sortingOrder : 1000;
            _anchorPosition = ComputeAnchoredPosition(_anchorOriginPos, _anchorForward, distance, order);
            _anchorRotation = rotation;

            transform.position = _anchorPosition;
            transform.rotation = _anchorRotation;
            transform.localScale = Vector3.one * scale;
        }

        private void UpdateRigAnchoredPose(Transform rig)
        {
            if (!_isAnchored || _canvas == null || _anchorAttachedRig != rig)
                return;

            _anchorOriginPos = rig.TransformPoint(_anchorRigLocalOrigin);

            Vector3 worldFwd = rig.TransformDirection(_anchorRigLocalForward);
            Vector3 planarFwd = new Vector3(worldFwd.x, 0f, worldFwd.z);
            if (planarFwd.sqrMagnitude > 0.0001f)
            {
                _anchorForward = planarFwd.normalized;
            }

            float liveDist = VRConfig.MenuDistance.Value;
            _lastAnchorDistance = liveDist;
            _anchorPosition = ComputeAnchoredPosition(_anchorOriginPos, _anchorForward, liveDist, _canvas.sortingOrder);
            _anchorRotation = Quaternion.LookRotation(_anchorForward, Vector3.up);

            transform.position = _anchorPosition;
            transform.rotation = _anchorRotation;
            transform.localScale = Vector3.one * VRConfig.MenuScale.Value;
        }

        private void EnsureBackdrop()
        {
            if (_canvas == null || _backdropRect != null || !CheckNeedsBackdrop(_canvas))
                return;

            Transform existing = _canvas.transform.Find(BackdropObjectName);
            if (existing != null)
            {
                _backdropRect = existing as RectTransform;
                _backdropRect?.SetAsFirstSibling();
                return;
            }

            var img = VRUiOverlayPrimitives.CreateImage(
                _canvas.transform,
                BackdropObjectName,
                VRUiOverlayPrimitives.WhiteSprite,
                BackdropColor,
                panelMaterial: null,
                raycastTarget: false);

            var rt = img.rectTransform;
            VRUiOverlayPrimitives.StretchFill(rt);
            rt.localPosition = Vector3.zero;
            rt.localRotation = Quaternion.identity;
            rt.localScale = Vector3.one;

            var le = img.gameObject.AddComponent<LayoutElement>();
            le.ignoreLayout = true;

            rt.SetAsFirstSibling();
            _backdropRect = rt;
        }

        private bool CheckNeedsBackdrop(Canvas canvas)
        {
            if (canvas == null || VRUIManager.IsIntroScene || IsScreenOverlay || IsTooltipCanvas || IsHud)
                return false;

            var win = canvas.GetComponent<SpaceCraft.UiWindow>() ??
                    canvas.GetComponentInChildren<SpaceCraft.UiWindow>(true);
            if (win == null)
                return false;

            if (win is SpaceCraft.UiWindowPause ||
                win is SpaceCraft.UiWindowOptions ||
                win is SpaceCraft.UiWindowFeedback)
                return false;

            return true;
        }

        private static void ElevateCanvasSorting(Canvas rootCanvas, int targetOrder)
        {
            int clampedTarget = Mathf.Clamp(targetOrder, 0, MaxCanvasSortingOrder);
            int delta = clampedTarget - rootCanvas.sortingOrder;
            if (delta <= 0)
                return;

            rootCanvas.overrideSorting = true;
            rootCanvas.sortingOrder = clampedTarget;

            s_CanvasList.Clear();
            rootCanvas.GetComponentsInChildren(true, s_CanvasList);
            for (int i = 0; i < s_CanvasList.Count; i++)
            {
                var nested = s_CanvasList[i];
                if (nested == null || nested == rootCanvas || !nested.overrideSorting)
                    continue;

                nested.sortingOrder = Mathf.Clamp(nested.sortingOrder + delta, -MaxCanvasSortingOrder, MaxCanvasSortingOrder);
            }
            s_CanvasList.Clear();
        }

        private void ApplyHudAnchorPose(Vector3 hudOrigin, Vector3 hudForward, Quaternion hudRot)
        {
            int order = _canvas != null ? _canvas.sortingOrder : 1000;
            _anchorOriginPos = hudOrigin;
            _anchorForward = hudForward;
            _anchorPosition = ComputeAnchoredPosition(hudOrigin, hudForward, VRConfig.HudDistance.Value, order);
            _anchorRotation = hudRot;
            transform.position = _anchorPosition;
            transform.rotation = _anchorRotation;
            transform.localScale = Vector3.one * VRConfig.HudScale.Value;
        }

        public static void SyncDrivingHudCanvases()
        {
            Camera? activeCam = VRGameContext.GetActiveCamera();
            if (activeCam == null)
                return;

            VRMenuAnchorManager.SyncDrivingHudAnchor(activeCam);
            if (!VRMenuAnchorManager.TryGetGameplayHudAnchor(
                activeCam,
                out Vector3 hudOrigin,
                out Vector3 hudForward,
                out Quaternion hudRot))
            {
                return;
            }

            var handlers = VRUIManager.Handlers;
            for (int i = 0; i < handlers.Count; i++)
            {
                var h = handlers[i];
                if (h != null &&
                    h.IsHud &&
                    h._canvas != null &&
                    h._canvas.enabled &&
                    h.gameObject.activeInHierarchy)
                {
                    h.ApplyHudAnchorPose(hudOrigin, hudForward, hudRot);
                }
            }
        }

        public static void SyncRigAttachedCanvases(Transform? rig)
        {
            if (rig == null)
                return;

            VRMenuAnchorManager.SyncRigPose(rig);

            bool syncTooltip = VRLaserPointer.HasValidHit && VRLaserPointer.LastHitCanvas != null;
            var handlers = VRUIManager.Handlers;
            for (int i = 0; i < handlers.Count; i++)
            {
                var h = handlers[i];
                if (h == null || !h.gameObject.activeInHierarchy)
                    continue;

                if (h._anchorAttachedRig == rig && h._isAnchored)
                {
                    h.UpdateRigAnchoredPose(rig);
                }
                else if (h._isAnchored &&
                         h._anchorAttachedRig == null &&
                         !h.IsHud &&
                         !h.IsTooltipCanvas &&
                         !h.IsScreenOverlay &&
                         h._canvas != null &&
                         h._canvas.enabled &&
                         VRVehicleController.IsDriving &&
                         VRMenuAnchorManager.TryGetSessionRigLocalAnchor(
                             rig,
                             out Vector3 sessionLocalOrigin,
                             out Vector3 sessionLocalForward))
                {
                    h._anchorAttachedRig = rig;
                    h._anchorRigLocalOrigin = sessionLocalOrigin;
                    h._anchorRigLocalForward = sessionLocalForward;
                    h.UpdateRigAnchoredPose(rig);
                }
                else if (syncTooltip && h.IsTooltipCanvas && h._canvas != null && h._canvas.enabled)
                {
                    AlignTooltipToCanvas(h.transform, VRLaserPointer.LastHitCanvas!);
                }
            }

            VRPauseWing.SyncRigPose();
            VRVirtualKeyboard.SyncRigPose();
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
                name.Equals("DriveInputHints", System.StringComparison.OrdinalIgnoreCase) ||
                name.Equals("CanvasSaving", System.StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return canvas.GetComponentInChildren<SpaceCraft.BaseHudHandler>(true) != null ||
                   canvas.GetComponentInChildren<SpaceCraft.CanvasCompass>(true) != null ||
                   canvas.GetComponentInChildren<SpaceCraft.PopupDisplayer>(true) != null ||
                   canvas.GetComponentInChildren<SpaceCraft.PopupsHandler>(true) != null;
        }

        public static bool CheckIsTooltipCanvas(Canvas canvas)
        {
            if (canvas == null) return false;
            string name = canvas.gameObject.name;
            return name.Equals("CanvasGroupInfosDisplayer", System.StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("CanvasPlanetInfosDisplayer", System.StringComparison.OrdinalIgnoreCase);
        }

        public static void AlignTooltipToCanvas(Transform tooltipTransform, Canvas hostCanvas)
        {
            Transform hostT = hostCanvas.transform;
            tooltipTransform.SetPositionAndRotation(hostT.position - hostT.forward * 0.028f, hostT.rotation);
            tooltipTransform.localScale = hostT.lossyScale;

            if (tooltipTransform.TryGetComponent<Canvas>(out var tooltipCanvas) && tooltipCanvas.isRootCanvas)
            {
                int hostOrder = hostCanvas.rootCanvas != null
                    ? Mathf.Max(hostCanvas.sortingOrder, hostCanvas.rootCanvas.sortingOrder)
                    : hostCanvas.sortingOrder;
                int requiredOrder = Mathf.Clamp(
                    Mathf.Max(TooltipBaseSortingOrder, hostOrder + 50),
                    TooltipBaseSortingOrder,
                    MaxCanvasSortingOrder);
                if (tooltipCanvas.sortingOrder < requiredOrder)
                {
                    ElevateCanvasSorting(tooltipCanvas, requiredOrder);
                }
            }
        }

        public static bool CheckSuppressedByWristHud(Canvas canvas)
        {
            if (canvas == null) return false;
            string name = canvas.gameObject.name;
            return name.Equals("CanvasCompass", System.StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("CanvasTutorial", System.StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("CanvasPins", System.StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("CanvasEarlyAccess", System.StringComparison.OrdinalIgnoreCase);
        }

        public static bool CheckAlwaysHiddenHud(Canvas canvas)
        {
            if (canvas == null) return false;
            return canvas.gameObject.name.Equals("DriveInputHints", System.StringComparison.OrdinalIgnoreCase);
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

                if (nested != rootCanvas && nested.overrideSorting && nested.sortingOrder >= 0 && nested.sortingOrder < 1000)
                {
                    int baseOrder = Mathf.Max(1000, rootCanvas.sortingOrder + 1);
                    nested.sortingOrder = Mathf.Clamp(baseOrder + nested.sortingOrder, 0, MaxCanvasSortingOrder);
                }
            }
            s_CanvasList.Clear();

            bool preventClipping = VRConfig.PreventTerrainClipping.Value;
            VRControlIconAtlas.EnsureGlobalRegistration();

            // 1. One cached clone of the standard UI material with ZTest Always
            if (preventClipping && s_OverlayDefaultMat == null)
            {
                var baseMat = Canvas.GetDefaultCanvasMaterial();
                if (baseMat != null)
                {
                    s_OverlayDefaultMat = CreateOverlayMaterialClone(baseMat);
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

                if (tmp.spriteAsset != null)
                {
                    VRControlIconAtlas.EnsureFallbackOn(tmp.spriteAsset);
                }

                if (!preventClipping)
                    continue;

                var fontMat = tmp.fontSharedMaterial;
                if (fontMat == null || s_OwnedOverlayMaterials.Contains(fontMat) || fontMat.renderQueue > 4000)
                    continue;

                tmp.fontSharedMaterial = GetOrCloneOverlayMaterial(fontMat, s_FontMaterialClones);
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

                if (graphic is TMP_SubMeshUI subMesh)
                {
                    var subMat = subMesh.sharedMaterial;
                    if (subMat != null && subMat.renderQueue <= 4000 && !s_OwnedOverlayMaterials.Contains(subMat))
                    {
                        subMesh.sharedMaterial = GetOrCloneOverlayMaterial(subMat, s_FontMaterialClones);
                    }
                    continue;
                }

                Material currentMat = graphic.material;
                if (currentMat != null && currentMat.renderQueue > 4000)
                    continue;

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

                graphic.material = GetOrCloneOverlayMaterial(currentMat, s_GraphicMaterialClones);
            }
            s_GraphicList.Clear();
        }

        private static Material CreateOverlayMaterialClone(Material sourceMat)
        {
            var clone = new Material(sourceMat)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            clone.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
            clone.renderQueue = 4000;
            s_OwnedOverlayMaterials.Add(clone);
            return clone;
        }

        private static Material GetOrCloneOverlayMaterial(Material sourceMat, Dictionary<Material, Material> cache)
        {
            if (!cache.TryGetValue(sourceMat, out var clone) || clone == null)
            {
                clone = CreateOverlayMaterialClone(sourceMat);
                cache[sourceMat] = clone;
            }
            return clone;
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
            s_DeadMaterialKeys.Clear();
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
                        s_DeadMaterialKeys.Add(key);
                    }
                    if (keyDead && !valDead && val is not null)
                    {
                        s_OwnedOverlayMaterials.Remove(val);
                        Destroy(val);
                    }
                }
            }

            for (int i = 0; i < s_DeadMaterialKeys.Count; i++)
            {
                dict.Remove(s_DeadMaterialKeys[i]);
            }
            s_DeadMaterialKeys.Clear();
        }
    }
}
