using BepInEx.Logging;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Angled right side wing for the in-game Pause Menu (UiWindowPause).
    /// Auto-selects the active gameplay context (On Foot, Nomad Rover, or 3rd-Person Emote)
    /// and provides quick tabs to inspect all VR controller bindings on demand.
    /// </summary>
    [DefaultExecutionOrder(20)]
    public class VRPauseWing : MonoBehaviour
    {
        private const int WingSortingOrder = 2202;
        private const int WingPanelRenderQueue = 4030;
        private const int WingFontRenderQueue = 4035;
        private const float CanvasWidth = 860f;
        private const float CanvasHeight = 946f;
        private const float BasePhysicalScale = 0.00086f;
        private const int MaxBindingRows = 16;

        private sealed class BindingRowWidget
        {
            public GameObject Root = null!;
            public Image Bg = null!;
            public TextMeshProUGUI KeyText = null!;
            public TextMeshProUGUI ActionText = null!;
        }

        private static readonly VRControlCategoryId[] s_TabCategories =
        {
            VRControlCategoryId.OnFootAndBuilding,
            VRControlCategoryId.NomadRover,
            VRControlCategoryId.MenusAndWatch,
            VRControlCategoryId.EmoteThirdPerson
        };

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRPauseWing? _instance;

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

        private TextMeshProUGUI? _activeContextBadge;
        private TextMeshProUGUI? _categoryHeadingText;
        private Image? _watchMenuHintBg;
        private TextMeshProUGUI? _watchMenuHintText;
        private TextMeshProUGUI? _footerStatusText;
        private readonly VRSetupButton[] _tabButtons = new VRSetupButton[s_TabCategories.Length];
        private readonly BindingRowWidget[] _rows = new BindingRowWidget[MaxBindingRows];

        private VRControlCategoryId _selectedTab = VRControlCategoryId.OnFootAndBuilding;
        private WindowsHandler? _cachedWindowsHandler;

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
                _go = new GameObject("VRPauseWing");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRPauseWing>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRPauseWing] Initialized Pause Menu VR Controls Wing.");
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

        public static void SyncRigPose()
        {
            if (_instance == null || !_instance._isVisible)
                return;

            if (VRMenuAnchorManager.TryGetActiveAnchorForCanvas(out Vector3 origin, out Vector3 fwd, out _, out _))
            {
                _instance.SyncAnchor(origin, fwd);
            }
        }

        public static void NotifyPauseOpened()
        {
            if (_instance == null)
                return;

            _instance.SelectActiveContextCategory();
            _instance.RefreshContent();
            _instance._hasAnchor = false;
        }

        private void InitInternal()
        {
            VRUiOverlayPrimitives.EnsureSharedSprites();
            _panelMaterial ??= VRUiOverlayPrimitives.CreatePanelMaterial(WingPanelRenderQueue);
            BuildWingCanvas();
            RefreshContent();
            VRInputMarkup.OnPresentationChanged += RefreshContent;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            VRInputMarkup.OnPresentationChanged -= RefreshContent;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            DestroyVisuals();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _hasAnchor = false;
                _cachedWindowsHandler = null;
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

            Vector3 anchorOrigin = Vector3.zero;
            Vector3 anchorForward = Vector3.forward;
            bool pauseOpen = IsPauseWindowActive();
            bool shouldShow = !VRUIManager.IsIntroScene &&
                              pauseOpen &&
                              !VRCanvasHandler.IsVideoPlaying &&
                              !VRGameVersionWarning.IsOpen &&
                              !VRSetupWizard.IsOpen &&
                              !VRVirtualKeyboard.IsVisible &&
                              VRCameraController.ActiveRig != null &&
                              VRMenuAnchorManager.TryGetActiveAnchorForCanvas(
                                  out anchorOrigin,
                                  out anchorForward,
                                  out _,
                                  out _);

            if (!shouldShow)
            {
                SetVisible(false);
                _hasAnchor = false;
                return;
            }

            if (!_isVisible)
            {
                SelectActiveContextCategory();
                RefreshContent();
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

            if (_watchMenuHintBg != null)
            {
                _watchMenuHintBg.color = VRControlBindingsRegistry.HidePhysicalMenuButton
                    ? new Color(0.24f, 0.16f, 0.05f, 0.90f)
                    : new Color(0.06f, 0.16f, 0.24f, 0.90f);
            }
            if (_watchMenuHintText != null)
            {
                _watchMenuHintText.color = VRControlBindingsRegistry.HidePhysicalMenuButton
                    ? VRUiOverlayPrimitives.ColWarn
                    : VRUiOverlayPrimitives.ColAccent;
                _watchMenuHintText.text = VRControlBindingsRegistry.GetPauseWingWatchMenuHint();
            }

            RefreshFooterStatus();
            SyncAnchor(anchorOrigin, anchorForward);
        }

        private bool IsPauseWindowActive()
        {
            if (_cachedWindowsHandler == null)
            {
                _cachedWindowsHandler = Managers.GetManager<WindowsHandler>();
            }
            return _cachedWindowsHandler != null &&
                   _cachedWindowsHandler.GetOpenedUi() == DataConfig.UiType.Pause;
        }

        private void SetVisible(bool visible)
        {
            _isVisible = visible;
            if (_canvasGo != null && _canvasGo.activeSelf != visible)
            {
                _canvasGo.SetActive(visible);
            }
        }

        private void SyncAnchor(Vector3 anchorOrigin, Vector3 anchorForward)
        {
            if (_canvasGo == null)
                return;

            float dist = VRConfig.MenuDistance.Value;
            float scale = VRConfig.MenuScale.Value;

            if (!_hasAnchor ||
                (anchorOrigin - _lastAnchorOrigin).sqrMagnitude > 0.0001f ||
                Vector3.Angle(anchorForward, _lastAnchorForward) > 0.1f ||
                !Mathf.Approximately(dist, _lastAnchorMenuDistance) ||
                !Mathf.Approximately(scale, _lastAnchorMenuScale))
            {
                _lastAnchorOrigin = anchorOrigin;
                _lastAnchorForward = anchorForward;
                _lastAnchorMenuDistance = dist;
                _lastAnchorMenuScale = scale;

                VRMenuAnchorManager.ComputeSideWingTransform(
                    anchorOrigin,
                    anchorForward,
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

        private void SelectActiveContextCategory()
        {
            _selectedTab = ResolveActiveContextCategory();
        }

        private static VRControlCategoryId ResolveActiveContextCategory()
        {
            if (VRVehicleController.IsDriving)
                return VRControlCategoryId.NomadRover;
            if (VREmoteController.IsActive)
                return VRControlCategoryId.EmoteThirdPerson;
            return VRControlCategoryId.OnFootAndBuilding;
        }

        private static string GetContextDisplayName(VRControlCategoryId id)
        {
            return id switch
            {
                VRControlCategoryId.NomadRover => "ROVER",
                VRControlCategoryId.EmoteThirdPerson => "EMOTE",
                VRControlCategoryId.MenusAndWatch => "MENUS",
                _ => "ON FOOT"
            };
        }

        private void OnTabClicked(VRControlCategoryId categoryId)
        {
            _selectedTab = categoryId;
            RefreshContent();
        }

        private void RefreshContent()
        {
            VRControlCategoryId activeContext = ResolveActiveContextCategory();
            if (_activeContextBadge != null)
            {
                _activeContextBadge.text = $"ACTIVE MODE: {GetContextDisplayName(activeContext)}";
            }

            for (int i = 0; i < s_TabCategories.Length; i++)
            {
                if (_tabButtons[i] != null)
                {
                    _tabButtons[i].SetSelected(s_TabCategories[i] == _selectedTab);
                }
            }

            VRControlCategory cat = VRControlBindingsRegistry.BuildCategory(_selectedTab);
            if (_categoryHeadingText != null)
            {
                _categoryHeadingText.text = cat.Title.ToUpperInvariant();
            }

            int count = cat.Entries.Count;
            for (int i = 0; i < MaxBindingRows; i++)
            {
                var row = _rows[i];
                if (row == null) continue;

                if (i < count)
                {
                    var entry = cat.Entries[i];
                    row.Root.SetActive(true);
                    row.KeyText.text = entry.FormatBadge();
                    row.ActionText.text = entry.ActionLabel;
                }
                else
                {
                    row.Root.SetActive(false);
                }
            }

            if (_watchMenuHintBg != null)
            {
                _watchMenuHintBg.color = VRControlBindingsRegistry.HidePhysicalMenuButton
                    ? new Color(0.24f, 0.16f, 0.05f, 0.90f)
                    : new Color(0.06f, 0.16f, 0.24f, 0.90f);
            }
            if (_watchMenuHintText != null)
            {
                _watchMenuHintText.color = VRControlBindingsRegistry.HidePhysicalMenuButton
                    ? VRUiOverlayPrimitives.ColWarn
                    : VRUiOverlayPrimitives.ColAccent;
                _watchMenuHintText.text = VRControlBindingsRegistry.GetPauseWingWatchMenuHint();
            }

            RefreshFooterStatus();
        }

        private void RefreshFooterStatus()
        {
            if (_footerStatusText == null)
                return;

            string summary = VRControlBindingsRegistry.GetHandSummaryLine();
#if DEBUG
            summary += VRInputManager.IsKbmInputAllowed ? "  |  F10 KBM: ON" : "  |  F10 KBM: OFF";
#endif
            _footerStatusText.text = summary;
        }

        private void BuildWingCanvas()
        {
            _canvasGo = new GameObject(
                "VRPauseWing_Canvas",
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

            // Header bar
            var titleTxt = VRUiOverlayPrimitives.CreateText(
                _canvasGo.transform,
                "Title",
                "VR CONTROLS",
                24f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColAccent);
            VRUiOverlayPrimitives.SetTopLeftBox(titleTxt.rectTransform, 22f, 12f, 300f, 32f);

            _activeContextBadge = VRUiOverlayPrimitives.CreateText(
                _canvasGo.transform,
                "ActiveContext",
                "ACTIVE MODE: ON FOOT",
                16f,
                TextAlignmentOptions.Right,
                VRUiOverlayPrimitives.ColWarn);
            VRUiOverlayPrimitives.SetTopLeftBox(_activeContextBadge.rectTransform, 320f, 14f, CanvasWidth - 342f, 28f);

            var divider = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "Divider",
                VRUiOverlayPrimitives.WhiteSprite,
                new Color(VRUiOverlayPrimitives.ColAccent.r, VRUiOverlayPrimitives.ColAccent.g, VRUiOverlayPrimitives.ColAccent.b, 0.35f),
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(divider.rectTransform, 22f, 48f, CanvasWidth - 44f, 2f);

            // Quick mode tabs (On Foot | Rover | Menus & Watch | Emote)
            const float tabGap = 10f;
            float tabsTotalW = CanvasWidth - 44f;
            float tabW = (tabsTotalW - tabGap * (s_TabCategories.Length - 1)) / s_TabCategories.Length;

            for (int i = 0; i < s_TabCategories.Length; i++)
            {
                VRControlCategoryId catId = s_TabCategories[i];
                string label = catId switch
                {
                    VRControlCategoryId.OnFootAndBuilding => "ON FOOT",
                    VRControlCategoryId.NomadRover => "ROVER",
                    VRControlCategoryId.MenusAndWatch => "MENUS & WATCH",
                    VRControlCategoryId.EmoteThirdPerson => "EMOTE",
                    _ => "CONTROLS"
                };

                var btn = VRUiOverlayPrimitives.CreateButton(
                    _canvasGo.transform,
                    "Tab_" + catId,
                    label,
                    15f,
                    () => OnTabClicked(catId),
                    _panelMaterial,
                    VRUiOverlayPrimitives.ColBtnBase,
                    VRUiOverlayPrimitives.ColBtnHover,
                    VRUiOverlayPrimitives.ColBtnPress,
                    out var btnLabel);
                if (btnLabel != null)
                {
                    btnLabel.enableAutoSizing = true;
                    btnLabel.fontSizeMin = 12f;
                    btnLabel.fontSizeMax = 16f;
                }
                float x = 22f + i * (tabW + tabGap);
                VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)btn.transform, x, 58f, tabW, 40f);
                _tabButtons[i] = btn;
            }

            // Card containing category title + binding rows
            const float cardTop = 108f;
            const float cardH = 744f;
            var card = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "BindingsCard",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColCard,
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(card.rectTransform, 22f, cardTop, CanvasWidth - 44f, cardH);

            _categoryHeadingText = VRUiOverlayPrimitives.CreateText(
                card.transform,
                "CategoryHeading",
                "ON FOOT & BASE BUILDING",
                19f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColAccent);
            VRUiOverlayPrimitives.SetTopLeftBox(_categoryHeadingText.rectTransform, 14f, 10f, CanvasWidth - 72f, 26f);

            float innerW = CanvasWidth - 68f;
            const float rowsStartY = 42f;
            const float rowStep = 43f;
            float keyBadgeW = VRControlIconAtlas.IsAvailable ? 240f : 300f;
            float actionW = innerW - keyBadgeW - 14f;

            for (int i = 0; i < MaxBindingRows; i++)
            {
                var rowGo = new GameObject($"Row_{i}", typeof(RectTransform));
                rowGo.transform.SetParent(card.transform, false);
                rowGo.layer = uiLayer;

                var rowRt = rowGo.GetComponent<RectTransform>();
                VRUiOverlayPrimitives.SetTopLeftBox(rowRt, 12f, rowsStartY + i * rowStep, innerW, rowStep - 2f);

                Color rowBgCol = (i % 2 == 0)
                    ? new Color(0.11f, 0.17f, 0.26f, 0.70f)
                    : new Color(0.08f, 0.13f, 0.21f, 0.45f);
                var rowBg = rowGo.AddComponent<Image>();
                rowBg.sprite = VRUiOverlayPrimitives.WhiteSprite;
                rowBg.color = rowBgCol;
                rowBg.raycastTarget = false;
                if (_panelMaterial != null) rowBg.material = _panelMaterial;

                var keyBg = VRUiOverlayPrimitives.CreateImage(
                    rowGo.transform,
                    "KeyPill",
                    VRUiOverlayPrimitives.WhiteSprite,
                    new Color(0.12f, 0.27f, 0.40f, 0.90f),
                    _panelMaterial,
                    raycastTarget: false);
                if (VRControlIconAtlas.IsAvailable)
                {
                    keyBg.enabled = false;
                    VRUiOverlayPrimitives.SetTopLeftBox(keyBg.rectTransform, 4f, 0f, keyBadgeW, rowStep - 2f);
                }
                else
                {
                    VRUiOverlayPrimitives.SetTopLeftBox(keyBg.rectTransform, 4f, 2f, keyBadgeW, rowStep - 6f);
                }

                var keyTxt = VRUiOverlayPrimitives.CreateText(
                    keyBg.transform,
                    "KeyLabel",
                    string.Empty,
                    20f,
                    TextAlignmentOptions.Center,
                    VRUiOverlayPrimitives.ColTextMain);
                VRUiOverlayPrimitives.StretchFill(keyTxt.rectTransform, 6f, 0f, 6f, 0f);
                keyTxt.richText = true;
                keyTxt.enableAutoSizing = true;
                keyTxt.fontSizeMin = 14f;
                keyTxt.fontSizeMax = 24f;
                keyTxt.textWrappingMode = TextWrappingModes.NoWrap;
                keyTxt.overflowMode = TextOverflowModes.Overflow;

                var actionTxt = VRUiOverlayPrimitives.CreateText(
                    rowGo.transform,
                    "ActionLabel",
                    string.Empty,
                    18f,
                    TextAlignmentOptions.Left,
                    VRUiOverlayPrimitives.ColTextDim);
                VRUiOverlayPrimitives.SetTopLeftBox(actionTxt.rectTransform, keyBadgeW + 14f, 2f, actionW, rowStep - 6f);
                actionTxt.enableAutoSizing = true;
                actionTxt.fontSizeMin = 14f;
                actionTxt.fontSizeMax = 20f;
                actionTxt.textWrappingMode = TextWrappingModes.NoWrap;

                _rows[i] = new BindingRowWidget
                {
                    Root = rowGo,
                    Bg = rowBg,
                    KeyText = keyTxt,
                    ActionText = actionTxt
                };
            }

            // Watch Menu icon hint banner (highlights watch-only Pause Menu on SteamVR)
            _watchMenuHintBg = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "WatchMenuHintBanner",
                VRUiOverlayPrimitives.PanelSprite,
                new Color(0.06f, 0.16f, 0.24f, 0.90f),
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(_watchMenuHintBg.rectTransform, 22f, 860f, CanvasWidth - 44f, 38f);

            _watchMenuHintText = VRUiOverlayPrimitives.CreateText(
                _watchMenuHintBg.transform,
                "WatchMenuHintText",
                string.Empty,
                16f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColAccent);
            VRUiOverlayPrimitives.StretchFill(_watchMenuHintText.rectTransform, 12f, 2f, 12f, 2f);
            _watchMenuHintText.richText = true;
            _watchMenuHintText.enableAutoSizing = true;
            _watchMenuHintText.fontSizeMin = 13f;
            _watchMenuHintText.fontSizeMax = 17f;
            _watchMenuHintText.textWrappingMode = TextWrappingModes.NoWrap;

            // Footer status line
            _footerStatusText = VRUiOverlayPrimitives.CreateText(
                _canvasGo.transform,
                "FooterStatus",
                string.Empty,
                16f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(_footerStatusText.rectTransform, 22f, CanvasHeight - 40f, CanvasWidth - 44f, 28f);

            VRGameContext.SetLayerRecursively(_canvasGo, uiLayer);
            _canvasGo.SetActive(false);
        }
    }
}
