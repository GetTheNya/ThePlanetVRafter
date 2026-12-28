using System;
using BepInEx.Logging;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR.OpenXR;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Angled left side wing of the Main Menu terminal stand.
    /// Displays mod version, XR headset/Hz/runtime info, play-mode status,
    /// VR tips, and a clickable GitHub update button when available.
    /// </summary>
    [DefaultExecutionOrder(18)]
    public class VRMainMenuBadge : MonoBehaviour
    {
        private const int BadgeSortingOrder = 2200;
        private const int BadgePanelRenderQueue = 4030;
        private const int BadgeFontRenderQueue = 4035;
        private const float CanvasWidth = 760f;
        private const float CanvasHeight = 400f;
        private const float BasePhysicalScale = 0.00086f;

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRMainMenuBadge? _instance;

        public static bool IsVisible => _instance != null && _instance._isVisible;
        public static Canvas? ActiveCanvas => _instance != null && _instance._isVisible ? _instance._canvas : null;
        public static RectTransform? ActiveRectTransform => _instance != null && _instance._isVisible ? _instance._rectTransform : null;
        public static GraphicRaycaster? ActiveRaycaster => _instance != null && _instance._isVisible ? _instance._raycaster : null;

        private static readonly Color ColBg = new Color(0.03f, 0.08f, 0.14f, 0.92f);
        private static readonly Color ColCard = new Color(0.07f, 0.13f, 0.21f, 0.88f);
        private static readonly Color ColAccent = new Color(0.32f, 0.90f, 1.00f, 1f);
        private static readonly Color ColTextMain = new Color(0.94f, 0.98f, 1.00f, 1f);
        private static readonly Color ColTextDim = new Color(0.64f, 0.79f, 0.89f, 0.94f);
        private static readonly Color ColError = new Color(1.00f, 0.36f, 0.32f, 1f);
#if DEBUG
        private static readonly Color ColWarn = new Color(1.00f, 0.76f, 0.30f, 1f);
#endif
        private static readonly Color ColBtnUpdate = new Color(0.10f, 0.48f, 0.32f, 0.96f);
        private static readonly Color ColBtnUpdateHover = new Color(0.16f, 0.68f, 0.46f, 1.00f);
        private static readonly Color ColBtnChangelog = new Color(0.10f, 0.34f, 0.52f, 0.96f);
        private static readonly Color ColBtnChangelogHover = new Color(0.16f, 0.50f, 0.72f, 1.00f);
        private static readonly Color ColBtnPress = new Color(0.36f, 0.85f, 1.00f, 1.00f);

        private GameObject? _canvasGo;
        private Canvas? _canvas;
        private RectTransform? _rectTransform;
        private GraphicRaycaster? _raycaster;
        private Material? _panelMaterial;

        private TMP_Text? _runtimeInfoText;
        private TMP_Text? _trackingInfoText;
        private TMP_Text? _statusText;
        private GameObject? _updateBtnGo;
        private TMP_Text? _updateBtnLabel;
        private GameObject? _changelogBtnGo;

        private TMP_FontAsset? _appliedFont;
        private Material? _fontMaterial;
        private float _nextFontAttemptTime;
        private float _nextRuntimeInfoPollTime;
        private bool _runtimeInfoResolved;
        private int _eyeResWidth;
        private int _eyeResHeight;
        private float _eyeRefreshHz;
        private bool _eyeResHooked;
        private int _currentTipIndex = -1;
        private string _currentTip = string.Empty;

        private PlayMode _lastTrackingPlayMode = (PlayMode)(-1);
        private float _lastTrackingHeight = -1f;

        private bool _isVisible;
        private bool _hasAnchor;
        private Vector3 _lastAnchorOrigin;
        private Vector3 _lastAnchorForward;
        private float _lastAnchorMenuDistance = -1f;
        private float _lastAnchorMenuScale = -1f;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRMainMenuBadge");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRMainMenuBadge>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRMainMenuBadge] Initialized Main Menu VR Status & Update Banner.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.DestroyVisuals();
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        public static void Recenter()
        {
            if (_instance != null)
            {
                _instance._hasAnchor = false;
            }
        }

        private void InitInternal()
        {
            _currentTip = PickRandomTip();
            VRUiOverlayPrimitives.EnsureSharedSprites();
            _panelMaterial ??= VRUiOverlayPrimitives.CreatePanelMaterial(BadgePanelRenderQueue);
            BuildBadgeCanvas();
            VRUpdateChecker.OnStatusChanged += RefreshUpdateBanner;
            VRInputMarkup.OnPresentationChanged += OnPresentationChanged;
            SceneManager.sceneLoaded += OnSceneLoaded;
            HookEyeResCapture();
            UpdateRuntimeInfoLine();
            UpdateTrackingInfoLine();
            RefreshUpdateBanner();
        }

        private void OnDestroy()
        {
            UnhookEyeResCapture();
            VRUpdateChecker.OnStatusChanged -= RefreshUpdateBanner;
            VRInputMarkup.OnPresentationChanged -= OnPresentationChanged;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            DestroyVisuals();
        }

        private void OnPresentationChanged()
        {
            string[] tips = VRControlBindingsRegistry.BuildMainMenuTips();
            if (tips.Length > 0 && _currentTipIndex >= 0 && _currentTipIndex < tips.Length)
            {
                _currentTip = tips[_currentTipIndex];
            }
            RefreshUpdateBanner();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _hasAnchor = false;
                _appliedFont = null;
                _currentTip = PickRandomTip();
                VRUiOverlayPrimitives.DestroyMaterial(ref _fontMaterial);
                SetVisible(false);
                RefreshUpdateBanner();
            }
        }

        private void DestroyVisuals()
        {
            if (_canvasGo != null)
            {
                Destroy(_canvasGo);
                _canvasGo = null;
            }
            _canvas = null;
            _rectTransform = null;
            _raycaster = null;
            _isVisible = false;
            VRUiOverlayPrimitives.DestroyMaterial(ref _panelMaterial);
            VRUiOverlayPrimitives.DestroyMaterial(ref _fontMaterial);
            _appliedFont = null;
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
            {
                SetVisible(false);
                return;
            }

            bool hasStand = VRMenuAnchorManager.TryGetStandAnchor(
                out Vector3 standOrigin,
                out Vector3 standForward,
                out _);

            bool shouldShow = VRUIManager.IsIntroScene &&
                              !VRCanvasHandler.IsVideoPlaying &&
                              !VRGameVersionWarning.IsOpen &&
                              !VRSetupWizard.IsOpen &&
                              !VRUpdateChangelogPopup.IsOpen &&
                              VRCameraController.ActiveRig != null &&
                              hasStand;

            if (!shouldShow)
            {
                SetVisible(false);
                _hasAnchor = false;
                return;
            }

            SetVisible(true);

            Camera? cam = VRGameContext.GetActiveCamera();
            if (_canvas != null && cam != null && _canvas.worldCamera != cam)
            {
                _canvas.worldCamera = cam;
            }

            if (_appliedFont == null && Time.unscaledTime >= _nextFontAttemptTime)
            {
                _nextFontAttemptTime = Time.unscaledTime + 0.25f;
                TryApplyGameFont();
            }

            if (!_runtimeInfoResolved && Time.unscaledTime >= _nextRuntimeInfoPollTime)
            {
                _nextRuntimeInfoPollTime = Time.unscaledTime + 0.75f;
                UpdateRuntimeInfoLine();
            }

            UpdateTrackingInfoLine();
            SyncAnchor(standOrigin, standForward);
        }

        private void SetVisible(bool visible)
        {
            _isVisible = visible;
            if (_canvasGo != null && _canvasGo.activeSelf != visible)
            {
                _canvasGo.SetActive(visible);
            }
        }

        private void SyncAnchor(Vector3 standOrigin, Vector3 standForward)
        {
            if (_canvasGo == null)
                return;

            float dist = VRConfig.MenuDistance.Value;
            float scale = VRConfig.MenuScale.Value;

            if (!_hasAnchor ||
                (standOrigin - _lastAnchorOrigin).sqrMagnitude > 0.0001f ||
                Vector3.Angle(standForward, _lastAnchorForward) > 0.1f ||
                !Mathf.Approximately(dist, _lastAnchorMenuDistance) ||
                !Mathf.Approximately(scale, _lastAnchorMenuScale))
            {
                _lastAnchorOrigin = standOrigin;
                _lastAnchorForward = standForward;
                _lastAnchorMenuDistance = dist;
                _lastAnchorMenuScale = scale;

                VRMenuAnchorManager.ComputeSideWingTransform(
                    standOrigin,
                    standForward,
                    CanvasWidth,
                    BasePhysicalScale,
                    sideSign: -1,
                    out Vector3 pos,
                    out Quaternion rot,
                    out float finalScale);

                _canvasGo.transform.SetPositionAndRotation(pos, rot);
                _canvasGo.transform.localScale = Vector3.one * finalScale;
                _hasAnchor = true;
            }
        }

        private void UpdateTrackingInfoLine()
        {
            if (_trackingInfoText == null)
                return;

            PlayMode playStyle = VRConfig.PlayStyle != null ? VRConfig.PlayStyle.Value : PlayMode.Seated;
            float height = VRConfig.PlayerHeight != null ? VRConfig.PlayerHeight.Value : 1.75f;
            if (playStyle == _lastTrackingPlayMode && Mathf.Approximately(height, _lastTrackingHeight))
                return;

            _lastTrackingPlayMode = playStyle;
            _lastTrackingHeight = height;

            string modeLabel = playStyle == PlayMode.Standing ? "Standing (Floor)" : "Seated (Eye-Level)";
            _trackingInfoText.text = $"TRACKING: {modeLabel}  |  Height: {height:0.00} m";
        }

        private void HookEyeResCapture()
        {
            if (_eyeResHooked || _eyeResWidth > 0)
                return;

            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            _eyeResHooked = true;
        }

        private void UnhookEyeResCapture()
        {
            if (!_eyeResHooked)
                return;

            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            _eyeResHooked = false;
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (cam != Camera.main || _eyeResWidth > 0)
                return;

            var disp = VRManager.DisplaySubsystem;
            if (disp == null || !disp.running || disp.GetRenderPassCount() <= 0)
                return;

            disp.GetRenderPass(0, out var pass);
            int w = pass.renderTargetDesc.width;
            int h = pass.renderTargetDesc.height;
            if (w > 0 && h > 0)
            {
                _eyeResWidth = w;
                _eyeResHeight = h;
                UnhookEyeResCapture();
                UpdateRuntimeInfoLine();
            }
        }

        private void UpdateRuntimeInfoLine()
        {
            if (_runtimeInfoText == null)
                return;

            var disp = VRManager.DisplaySubsystem;
            if (_eyeRefreshHz <= 10f && disp != null && disp.TryGetDisplayRefreshRate(out float hz) && hz > 10f)
            {
                _eyeRefreshHz = hz;
            }

            if (_eyeRefreshHz > 10f && _eyeResWidth > 0)
            {
                _runtimeInfoResolved = true;
            }

            string buildTag =
#if DEBUG
                "DEBUG";
#else
                "Release";
#endif
            string resPart = _eyeResWidth > 0 && _eyeResHeight > 0
                ? $"{_eyeResWidth}x{_eyeResHeight}"
                : string.Empty;
            string hzPart = _eyeRefreshHz > 10f
                ? $"{Mathf.RoundToInt(_eyeRefreshHz)} Hz"
                : string.Empty;

            string displayPart;
            if (resPart.Length > 0 && hzPart.Length > 0)
                displayPart = $"{resPart} @ {hzPart}";
            else if (resPart.Length > 0)
                displayPart = resPart;
            else
                displayPart = hzPart;

            string runtimePart = GetShortRuntimeName();

            string line = buildTag;
            if (displayPart.Length > 0) line += $"  |  {displayPart}";
            if (runtimePart.Length > 0) line += $"  |  {runtimePart}";

            _runtimeInfoText.text = line;
        }

        private static string GetShortRuntimeName()
        {
            string raw = OpenXRRuntime.name;
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            if (raw.IndexOf("VirtualDesktop", StringComparison.OrdinalIgnoreCase) >= 0)
                return "VDXR";
            if (raw.IndexOf("SteamVR", StringComparison.OrdinalIgnoreCase) >= 0)
                return "SteamVR";
            if (raw.IndexOf("Oculus", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Oculus";

            return raw.Length > 18 ? raw.Substring(0, 18) : raw;
        }

        private static string? GetAssetInstallError()
        {
            bool hasControllers = VRAssetBundles.IsBundleLoaded(VRAssetBundles.ControllersBundle);
            bool hasShaders = VRAssetBundles.IsBundleLoaded(VRAssetBundles.ShadersBundle);

            if (!hasControllers && !hasShaders)
                return "INSTALL ERROR: Missing 'Assets' folder (controllers & shaders bundles not found)!";
            if (!hasShaders)
                return "ASSET WARNING: 'theplanetvrafter_shaders' missing (VR post-processing disabled).";
            if (!VRPostProcessFixup.IsPostProcessReady)
                return "ASSET WARNING: 'theplanetvrafter_shaders' has no XR passes (rebuild bundle).";
            if (!hasControllers)
                return "ASSET WARNING: 'theplanetvrafter_controllers' missing (using fallback models).";

            return null;
        }

        private string PickRandomTip()
        {
            string[] tips = VRControlBindingsRegistry.BuildMainMenuTips();
            if (tips.Length == 0)
            {
                _currentTipIndex = -1;
                return string.Empty;
            }
            _currentTipIndex = UnityEngine.Random.Range(0, tips.Length);
            return tips[_currentTipIndex];
        }

        private void RefreshUpdateBanner()
        {
            if (_statusText == null || _updateBtnGo == null || _updateBtnLabel == null || _changelogBtnGo == null)
                return;

            // Priority 1: Broken/incomplete mod installation warning
            string? assetError = GetAssetInstallError();
            if (assetError != null)
            {
                _updateBtnGo.SetActive(false);
                _changelogBtnGo.SetActive(false);
                _statusText.gameObject.SetActive(true);
                _statusText.color = ColError;
                _statusText.text = assetError;
                return;
            }

            // Priority 2: Newer stable GitHub release available
            if (VRUpdateChecker.State == UpdateCheckState.UpdateAvailable &&
                !string.IsNullOrEmpty(VRUpdateChecker.LatestVersion))
            {
                _statusText.gameObject.SetActive(false);
                _updateBtnGo.SetActive(true);
                _changelogBtnGo.SetActive(true);
                _updateBtnLabel.text = $"NEW VERSION: v{VRUpdateChecker.LatestVersion}";
                return;
            }

            // Priority 3: All good -> random VR tip
            _updateBtnGo.SetActive(false);
            _changelogBtnGo.SetActive(false);
            _statusText.gameObject.SetActive(true);
            _statusText.color = ColTextDim;
            _statusText.text = string.IsNullOrEmpty(_currentTip) ? PickRandomTip() : _currentTip;
        }

        private void OnOpenUpdateClicked()
        {
            VRUpdateChecker.OpenReleasesPage();
            if (_updateBtnLabel != null)
            {
                _updateBtnLabel.text = "OPENED IN DESKTOP BROWSER";
            }
        }

        private void OnOpenChangelogClicked()
        {
            VRUpdateChangelogPopup.Open();
        }

        private void TryApplyGameFont()
        {
            if (_canvasGo != null)
            {
                VRUiOverlayPrimitives.ApplyGameFont(
                    _canvasGo,
                    ref _appliedFont,
                    ref _fontMaterial,
                    BadgeFontRenderQueue);
            }
        }

        private void BuildBadgeCanvas()
        {
            _canvasGo = new GameObject(
                "VRMainMenuBadge_Canvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(GraphicRaycaster));
            DontDestroyOnLoad(_canvasGo);

            int uiLayer = VRUiOverlayPrimitives.UiLayer;
            _canvasGo.layer = uiLayer;

            _canvas = _canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.overrideSorting = true;
            _canvas.sortingLayerID = 0;
            _canvas.sortingOrder = BadgeSortingOrder;

            _raycaster = _canvasGo.GetComponent<GraphicRaycaster>();
            _raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            _rectTransform = _canvasGo.GetComponent<RectTransform>();
            _rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _rectTransform.sizeDelta = new Vector2(CanvasWidth, CanvasHeight);
            _rectTransform.localScale = Vector3.one * BasePhysicalScale;

            var bg = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "BG",
                VRUiOverlayPrimitives.PanelSprite,
                ColBg,
                _panelMaterial,
                raycastTarget: true);
            VRUiOverlayPrimitives.StretchFill(bg.rectTransform);

            // Wing Header: Mod Title + Version + Author
#if DEBUG
            string titleStr = $"THE PLANET VRAFTER  v{MyPluginInfo.PLUGIN_VERSION} [DBG] Game: v{UnityEngine.Application.version}";
#else
            string titleStr = $"THE PLANET VRAFTER  v{MyPluginInfo.PLUGIN_VERSION} Game: v{UnityEngine.Application.version}";
#endif
            var titleTxt = VRUiOverlayPrimitives.CreateText(
                _canvasGo.transform,
                "Title",
                titleStr,
                23f,
                TextAlignmentOptions.Left,
                ColAccent);
            VRUiOverlayPrimitives.SetTopLeftBox(titleTxt.rectTransform, 22f, 14f, 552f, 30f);
            titleTxt.enableAutoSizing = true;
            titleTxt.fontSizeMin = 17f;
            titleTxt.fontSizeMax = 23f;

            var authorTxt = VRUiOverlayPrimitives.CreateText(
                _canvasGo.transform,
                "Author",
                "by GetTheNya",
                17f,
                TextAlignmentOptions.Right,
                ColTextMain);
            VRUiOverlayPrimitives.SetTopLeftBox(authorTxt.rectTransform, 580f, 16f, 158f, 26f);

            var divider = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "Divider",
                VRUiOverlayPrimitives.WhiteSprite,
                new Color(ColAccent.r, ColAccent.g, ColAccent.b, 0.35f),
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(divider.rectTransform, 22f, 48f, CanvasWidth - 44f, 2f);

            // Runtime & Tracking card
            var infoCard = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "InfoCard",
                VRUiOverlayPrimitives.PanelSprite,
                ColCard,
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(infoCard.rectTransform, 22f, 58f, CanvasWidth - 44f, 92f);

            _runtimeInfoText = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "RuntimeInfo",
                string.Empty,
                18f,
                TextAlignmentOptions.Left,
                ColTextMain);
            VRUiOverlayPrimitives.SetTopLeftBox(_runtimeInfoText.rectTransform, 14f, 8f, CanvasWidth - 72f, 28f);
            _runtimeInfoText.textWrappingMode = TextWrappingModes.Normal;
            _runtimeInfoText.enableAutoSizing = true;
            _runtimeInfoText.fontSizeMin = 14f;
            _runtimeInfoText.fontSizeMax = 18f;

            _trackingInfoText = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "TrackingInfo",
                string.Empty,
                17f,
                TextAlignmentOptions.Left,
                ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(_trackingInfoText.rectTransform, 14f, 36f, CanvasWidth - 72f, 26f);
            _trackingInfoText.textWrappingMode = TextWrappingModes.Normal;
            _trackingInfoText.enableAutoSizing = true;
            _trackingInfoText.fontSizeMin = 14f;
            _trackingInfoText.fontSizeMax = 17f;

#if DEBUG
            var debugWarnTxt = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "DebugWarning",
                "DEBUG BUILD: For testing only!",
                15f,
                TextAlignmentOptions.Left,
                ColWarn);
            VRUiOverlayPrimitives.SetTopLeftBox(debugWarnTxt.rectTransform, 14f, 63f, CanvasWidth - 72f, 22f);
#endif

            // Lower Card: Asset Error / GitHub Update button / Random VR Tip
            var bottomCard = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "BottomCard",
                VRUiOverlayPrimitives.PanelSprite,
                ColCard,
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(bottomCard.rectTransform, 22f, 160f, CanvasWidth - 44f, 220f);

            _statusText = VRUiOverlayPrimitives.CreateText(
                bottomCard.transform,
                "BottomStatus",
                string.Empty,
                22f,
                TextAlignmentOptions.TopLeft,
                ColTextDim);
            _statusText.richText = true;
            _statusText.lineSpacing = 12f;
            VRUiOverlayPrimitives.StretchFill(_statusText.rectTransform, 14f, 12f, 14f, 12f);
            _statusText.textWrappingMode = TextWrappingModes.Normal;
            _statusText.enableAutoSizing = true;
            _statusText.fontSizeMin = 17f;
            _statusText.fontSizeMax = 23f;

            const float updateBtnTop = 68f;
            const float updateBtnHeight = 84f;
            const float btnGap = 12f;
            const float btnWidthTotal = CanvasWidth - 44f - 32f;
            float updateBtnWidth = Mathf.Round(btnWidthTotal * 0.60f);
            float changelogBtnWidth = btnWidthTotal - updateBtnWidth - btnGap;

            var btn = VRUiOverlayPrimitives.CreateButton(
                bottomCard.transform,
                "BtnUpdate",
                string.Empty,
                20f,
                OnOpenUpdateClicked,
                _panelMaterial,
                ColBtnUpdate,
                ColBtnUpdateHover,
                ColBtnPress,
                out var updateLabel,
                ColTextMain);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)btn.transform, 16f, updateBtnTop, updateBtnWidth, updateBtnHeight);
            _updateBtnGo = btn.gameObject;
            _updateBtnLabel = (TMP_Text)updateLabel;
            updateLabel.enableAutoSizing = true;
            updateLabel.fontSizeMin = 13f;
            updateLabel.fontSizeMax = 20f;
            _updateBtnGo.SetActive(false);

            var changelogBtn = VRUiOverlayPrimitives.CreateButton(
                bottomCard.transform,
                "BtnChangelog",
                "CHANGELOG",
                19f,
                OnOpenChangelogClicked,
                _panelMaterial,
                ColBtnChangelog,
                ColBtnChangelogHover,
                ColBtnPress,
                out var changelogLabel,
                ColTextMain);
            VRUiOverlayPrimitives.SetTopLeftBox(
                (RectTransform)changelogBtn.transform,
                16f + updateBtnWidth + btnGap,
                updateBtnTop,
                changelogBtnWidth,
                updateBtnHeight);
            changelogLabel.enableAutoSizing = true;
            changelogLabel.fontSizeMin = 13f;
            changelogLabel.fontSizeMax = 19f;
            _changelogBtnGo = changelogBtn.gameObject;
            _changelogBtnGo.SetActive(false);

            VRGameContext.SetLayerRecursively(_canvasGo, uiLayer);
            _canvasGo.SetActive(false);
        }
    }
}
