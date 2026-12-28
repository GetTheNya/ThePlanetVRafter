using BepInEx.Logging;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Angled right side wing of the Main Menu terminal stand.
    /// Provides one-click VR Recenter, Seated/Standing mode toggle, Quick Setup Wizard
    /// shortcut, and a concise VR controller quick-reference card.
    /// </summary>
    [DefaultExecutionOrder(19)]
    public class VRMainMenuWing : MonoBehaviour
    {
        private const int WingSortingOrder = 2201;
        private const int WingPanelRenderQueue = 4030;
        private const int WingFontRenderQueue = 4035;
        private const float CanvasWidth = 760f;
        private const float CanvasHeight = 400f;
        private const float BasePhysicalScale = 0.00086f;

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRMainMenuWing? _instance;

        public static bool IsVisible => _instance != null && _instance._isVisible;
        public static Canvas? ActiveCanvas => _instance != null && _instance._isVisible ? _instance._canvas : null;
        public static RectTransform? ActiveRectTransform => _instance != null && _instance._isVisible ? _instance._rectTransform : null;
        public static GraphicRaycaster? ActiveRaycaster => _instance != null && _instance._isVisible ? _instance._raycaster : null;

        private GameObject? _canvasGo;
        private Canvas? _canvas;
        private RectTransform? _rectTransform;
        private GraphicRaycaster? _raycaster;
        private Material? _panelMaterial;
        private Material? _fontMaterial;
        private TMP_FontAsset? _appliedFont;
        private float _nextFontAttemptTime;

        private VRSetupButton? _playModeBtn;
        private TextMeshProUGUI? _playModeLabel;
        private TextMeshProUGUI? _hintsBodyText;
        private PlayMode _lastDisplayedMode = (PlayMode)(-1);
        private Handedness _lastDisplayedHandedness = (Handedness)(-1);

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
                _go = new GameObject("VRMainMenuWing");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRMainMenuWing>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRMainMenuWing] Initialized Main Menu VR Right Controls Wing.");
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
            VRUiOverlayPrimitives.EnsureSharedSprites();
            _panelMaterial ??= VRUiOverlayPrimitives.CreatePanelMaterial(WingPanelRenderQueue);
            BuildWingCanvas();
            RefreshPlayModeLabel();
            VRInputMarkup.OnPresentationChanged += OnPresentationChanged;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            VRInputMarkup.OnPresentationChanged -= OnPresentationChanged;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            DestroyVisuals();
        }

        private void OnPresentationChanged()
        {
            if (_hintsBodyText != null)
            {
                _hintsBodyText.text = VRControlBindingsRegistry.BuildMainMenuQuickGuideText();
            }
            _lastDisplayedHandedness = VRConfig.DominantHand != null ? VRConfig.DominantHand.Value : Handedness.Right;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _hasAnchor = false;
                _appliedFont = null;
                VRUiOverlayPrimitives.DestroyMaterial(ref _fontMaterial);
                SetVisible(false);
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
                VRUiOverlayPrimitives.ApplyGameFont(
                    _canvasGo!,
                    ref _appliedFont,
                    ref _fontMaterial,
                    WingFontRenderQueue);
            }

            RefreshPlayModeLabel();
            RefreshHintsGuide();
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
                    sideSign: +1,
                    out Vector3 pos,
                    out Quaternion rot,
                    out float finalScale);

                _canvasGo.transform.SetPositionAndRotation(pos, rot);
                _canvasGo.transform.localScale = Vector3.one * finalScale;
                _hasAnchor = true;
            }
        }

        private void BuildWingCanvas()
        {
            _canvasGo = new GameObject(
                "VRMainMenuWing_Canvas",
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
            _canvas.sortingOrder = WingSortingOrder;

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
                VRUiOverlayPrimitives.ColBg,
                _panelMaterial,
                raycastTarget: true);
            VRUiOverlayPrimitives.StretchFill(bg.rectTransform);

            var titleTxt = VRUiOverlayPrimitives.CreateText(
                _canvasGo.transform,
                "Title",
                "VR TERMINAL WING",
                23f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColAccent);
            VRUiOverlayPrimitives.SetTopLeftBox(titleTxt.rectTransform, 22f, 14f, CanvasWidth - 44f, 30f);

            var divider = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "Divider",
                VRUiOverlayPrimitives.WhiteSprite,
                new Color(VRUiOverlayPrimitives.ColAccent.r, VRUiOverlayPrimitives.ColAccent.g, VRUiOverlayPrimitives.ColAccent.b, 0.35f),
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(divider.rectTransform, 22f, 48f, CanvasWidth - 44f, 2f);

            // Row 1 quick actions: Recenter View + Seated/Standing Toggle
            const float btnGap = 14f;
            float halfBtnW = (CanvasWidth - 44f - btnGap) * 0.5f;

            var recenterBtn = VRUiOverlayPrimitives.CreateButton(
                _canvasGo.transform,
                "BtnRecenterView",
                "RECENTER VIEW",
                18f,
                OnRecenterClicked,
                _panelMaterial,
                VRUiOverlayPrimitives.ColBtnBase,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)recenterBtn.transform, 22f, 58f, halfBtnW, 42f);

            _playModeBtn = VRUiOverlayPrimitives.CreateButton(
                _canvasGo.transform,
                "BtnPlayMode",
                "MODE: SEATED",
                18f,
                OnTogglePlayModeClicked,
                _panelMaterial,
                VRUiOverlayPrimitives.ColBtnBase,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _playModeLabel);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)_playModeBtn.transform, 22f + halfBtnW + btnGap, 58f, halfBtnW, 42f);

            // Row 2 quick action: Launch Quick Setup Wizard
            var setupBtn = VRUiOverlayPrimitives.CreateButton(
                _canvasGo.transform,
                "BtnQuickSetup",
                "OPEN VR QUICK SETUP WIZARD",
                18f,
                OnQuickSetupClicked,
                _panelMaterial,
                VRUiOverlayPrimitives.ColBtnBase,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)setupBtn.transform, 22f, 108f, CanvasWidth - 44f, 42f);

            // Lower Card: Controller Quick-Reference
            var hintsCard = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "HintsCard",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColCard,
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(hintsCard.rectTransform, 22f, 160f, CanvasWidth - 44f, 220f);

            var hintsHeader = VRUiOverlayPrimitives.CreateText(
                hintsCard.transform,
                "HintsHeader",
                "CONTROLLER QUICK GUIDE",
                16f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColAccent);
            VRUiOverlayPrimitives.SetTopLeftBox(hintsHeader.rectTransform, 14f, 8f, CanvasWidth - 72f, 24f);

            _hintsBodyText = VRUiOverlayPrimitives.CreateText(
                hintsCard.transform,
                "HintsBody",
                VRControlBindingsRegistry.BuildMainMenuQuickGuideText(),
                21f,
                TextAlignmentOptions.TopLeft,
                VRUiOverlayPrimitives.ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(_hintsBodyText.rectTransform, 14f, 36f, CanvasWidth - 72f, 174f);
            _hintsBodyText.richText = true;
            _hintsBodyText.textWrappingMode = TextWrappingModes.Normal;
            _hintsBodyText.enableAutoSizing = true;
            _hintsBodyText.fontSizeMin = 16f;
            _hintsBodyText.fontSizeMax = 22f;
            _hintsBodyText.lineSpacing = 14f;
            _lastDisplayedHandedness = VRConfig.DominantHand != null ? VRConfig.DominantHand.Value : Handedness.Right;

            VRGameContext.SetLayerRecursively(_canvasGo, uiLayer);
            _canvasGo.SetActive(false);
        }

        private void RefreshPlayModeLabel()
        {
            PlayMode current = VRConfig.PlayStyle != null ? VRConfig.PlayStyle.Value : PlayMode.Seated;
            if (current == _lastDisplayedMode || _playModeLabel == null || _playModeBtn == null)
                return;

            _lastDisplayedMode = current;
            _playModeLabel.text = current == PlayMode.Standing ? "MODE: STANDING" : "MODE: SEATED";
            _playModeBtn.SetSelected(current == PlayMode.Standing);
        }

        private void RefreshHintsGuide()
        {
            if (_hintsBodyText == null)
                return;

            Handedness hand = VRConfig.DominantHand != null ? VRConfig.DominantHand.Value : Handedness.Right;
            if (hand == _lastDisplayedHandedness)
                return;

            _lastDisplayedHandedness = hand;
            _hintsBodyText.text = VRControlBindingsRegistry.BuildMainMenuQuickGuideText();
        }

        private static void OnRecenterClicked()
        {
            _log?.LogInfo("[VRMainMenuWing] Recenter View clicked.");
            VRCameraController.ScheduleRecenter(alignYaw: true, recenterUi: true, delayFrames: 1);
        }

        private static void OnTogglePlayModeClicked()
        {
            if (VRConfig.PlayStyle == null)
                return;

            PlayMode next = VRConfig.PlayStyle.Value == PlayMode.Standing ? PlayMode.Seated : PlayMode.Standing;
            VRConfig.PlayStyle.Value = next;
            VRManager.ApplyTrackingOriginMode(_log);
            VRCameraController.ScheduleRecenter(alignYaw: false, recenterUi: false, delayFrames: 2);
            VRMainMenuEnvironment.RefreshFloorHeight();
            _log?.LogInfo($"[VRMainMenuWing] Switched Play Mode to {next}.");
        }

        private static void OnQuickSetupClicked()
        {
            _log?.LogInfo("[VRMainMenuWing] Quick Setup Wizard opened from terminal wing.");
            VRSetupWizard.Open();
        }
    }
}
