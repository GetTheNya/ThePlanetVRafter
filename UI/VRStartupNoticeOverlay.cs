using System;
using BepInEx.Logging;
using TMPro;
using ThePlanetVRafter.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Flat-mode ScreenSpaceOverlay shown only on the main menu when VR was skipped
    /// (no -vr flag) or failed to initialize. Displays a compact corner badge and an
    /// expandable staged diagnostics modal.
    /// </summary>
    public class VRStartupNoticeOverlay : MonoBehaviour
    {
        private const int OverlaySortingOrder = 30000;
        private const float BadgeWidth = 450f;
        private const float BadgeHeight = 86f;
        private const float ModalWidth = 980f;
        private const float ModalHeight = 680f;

        private static readonly Color ColOk = new Color(0.24f, 0.86f, 0.56f, 1f);
        private static readonly Color ColBackdrop = new Color(0f, 0f, 0f, 0.62f);
        private static readonly Color ColRowBg = new Color(0.08f, 0.115f, 0.18f, 0.96f);

        private static GameObject? s_Go;
        private static VRStartupNoticeOverlay? s_Instance;
        private static ManualLogSource? s_Log;

        private GameObject? _canvasGo;
        private GameObject? _badgeGo;
        private GameObject? _modalBackdropGo;
        private ScrollRect? _stepsScrollRect;
        private RectTransform? _stepsContent;
        private Image? _badgeAccentBar;
        private TextMeshProUGUI? _badgeTitle;
        private TextMeshProUGUI? _badgeSubtitle;
        private TextMeshProUGUI? _modalSummary;
        private TextMeshProUGUI? _copyBtnLabel;

        private TMP_FontAsset? _appliedFont;
        private float _nextFontAttemptTime;
        private float _copyResetTime;
        private bool _isModalOpen;

        public static void Show(ManualLogSource log)
        {
            s_Log = log;

            if (s_Go == null)
            {
                s_Go = new GameObject("VRStartupNoticeOverlay");
                DontDestroyOnLoad(s_Go);
                s_Instance = s_Go.AddComponent<VRStartupNoticeOverlay>();
            }

            s_Instance?.RefreshState();
        }

        public static void Shutdown()
        {
            if (s_Instance != null)
            {
                s_Instance.DestroyCanvas();
            }

            if (s_Go != null)
            {
                Destroy(s_Go);
                s_Go = null;
                s_Instance = null;
            }
        }

        private void Awake()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void Start()
        {
            RefreshState();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            DestroyCanvas();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            RefreshState(scene);
        }

        private void Update()
        {
            if (_copyResetTime > 0f && Time.unscaledTime >= _copyResetTime)
            {
                _copyResetTime = 0f;
                if (_copyBtnLabel != null)
                {
                    _copyBtnLabel.text = "COPY REPORT";
                }
            }

            if (_canvasGo != null && _canvasGo.activeSelf && _appliedFont == null && Time.unscaledTime >= _nextFontAttemptTime)
            {
                _nextFontAttemptTime = Time.unscaledTime + 0.25f;
                TryApplySceneFont();
            }
        }

        private void RefreshState()
        {
            RefreshState(SceneManager.GetActiveScene());
        }

        private void RefreshState(Scene activeScene)
        {
            bool showHere = IsMainMenuScene(activeScene);
            if (!showHere)
            {
                _isModalOpen = false;
                if (_canvasGo != null)
                {
                    _canvasGo.SetActive(false);
                }
                return;
            }

            if (_canvasGo == null)
            {
                BuildCanvas();
            }

            if (_canvasGo == null)
                return;

            _canvasGo.SetActive(true);
            PopulateBadge();
            RebuildModalContent();
            if (_modalBackdropGo != null)
            {
                _modalBackdropGo.SetActive(_isModalOpen);
            }
            TryApplySceneFont();
        }

        private static bool IsMainMenuScene(Scene scene)
        {
            if (!scene.IsValid() || string.IsNullOrEmpty(scene.name))
                return false;

            string name = scene.name;
            if (name.IndexOf("boot", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            // Double-check exact scene name condition against VRUIManager.SetCurrentScene
            return name.IndexOf("intro", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void BuildCanvas()
        {
            VRUiOverlayPrimitives.EnsureSharedSprites();

            _canvasGo = new GameObject(
                "VRStartupNoticeOverlay_Canvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            DontDestroyOnLoad(_canvasGo);
            _canvasGo.layer = VRUiOverlayPrimitives.UiLayer;

            var canvas = _canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = OverlaySortingOrder;

            var scaler = _canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            var raycaster = _canvasGo.GetComponent<GraphicRaycaster>();
            raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            BuildCornerBadge(_canvasGo.transform);
            BuildDiagnosticsModal(_canvasGo.transform);
            _canvasGo.SetActive(false);
        }

        private void BuildCornerBadge(Transform parent)
        {
            var badgeImg = CreateFlatImage(
                parent,
                "StatusBadge",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColBg,
                raycastTarget: false);
            _badgeGo = badgeImg.gameObject;

            var rt = badgeImg.rectTransform;
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-24f, -24f);
            rt.sizeDelta = new Vector2(BadgeWidth, BadgeHeight);

            _badgeAccentBar = CreateFlatImage(
                badgeImg.transform,
                "AccentBar",
                VRUiOverlayPrimitives.WhiteSprite,
                VRUiOverlayPrimitives.ColAccent,
                raycastTarget: false);
            var barRt = _badgeAccentBar.rectTransform;
            barRt.anchorMin = new Vector2(0f, 0f);
            barRt.anchorMax = new Vector2(0f, 1f);
            barRt.pivot = new Vector2(0f, 0.5f);
            barRt.offsetMin = new Vector2(3f, 6f);
            barRt.offsetMax = new Vector2(8f, -6f);

            _badgeTitle = CreateFlatText(
                badgeImg.transform,
                "BadgeTitle",
                string.Empty,
                18f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColTextMain);
            _badgeTitle.fontStyle = FontStyles.Bold;
            _badgeTitle.enableAutoSizing = true;
            _badgeTitle.fontSizeMin = 14f;
            _badgeTitle.fontSizeMax = 18f;
            var titleRt = _badgeTitle.rectTransform;
            titleRt.anchorMin = new Vector2(0f, 0.5f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.offsetMin = new Vector2(20f, 0f);
            titleRt.offsetMax = new Vector2(-138f, -10f);

            _badgeSubtitle = CreateFlatText(
                badgeImg.transform,
                "BadgeSubtitle",
                string.Empty,
                13.5f,
                TextAlignmentOptions.TopLeft,
                VRUiOverlayPrimitives.ColTextDim);
            _badgeSubtitle.enableAutoSizing = true;
            _badgeSubtitle.fontSizeMin = 11f;
            _badgeSubtitle.fontSizeMax = 13.5f;
            var subRt = _badgeSubtitle.rectTransform;
            subRt.anchorMin = new Vector2(0f, 0f);
            subRt.anchorMax = new Vector2(1f, 0.5f);
            subRt.offsetMin = new Vector2(20f, 10f);
            subRt.offsetMax = new Vector2(-138f, -2f);

            var openBtn = CreateFlatButton(
                badgeImg.transform,
                "BtnOpenLog",
                "STATUS LOG",
                14f,
                OpenModal,
                VRUiOverlayPrimitives.ColBtnBase,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _);
            var btnRt = (RectTransform)openBtn.transform;
            btnRt.anchorMin = new Vector2(1f, 0.5f);
            btnRt.anchorMax = new Vector2(1f, 0.5f);
            btnRt.pivot = new Vector2(1f, 0.5f);
            btnRt.anchoredPosition = new Vector2(-14f, 0f);
            btnRt.sizeDelta = new Vector2(114f, 44f);
        }

        private void BuildDiagnosticsModal(Transform parent)
        {
            var modalRoot = new GameObject("DiagnosticsModalRoot", typeof(RectTransform));
            modalRoot.transform.SetParent(parent, false);
            modalRoot.layer = VRUiOverlayPrimitives.UiLayer;
            var modalRootRt = modalRoot.GetComponent<RectTransform>();
            VRUiOverlayPrimitives.StretchFill(modalRootRt);
            _modalBackdropGo = modalRoot;

            var backdropImg = CreateFlatImage(
                modalRoot.transform,
                "DiagnosticsBackdrop",
                VRUiOverlayPrimitives.WhiteSprite,
                ColBackdrop,
                raycastTarget: true);
            VRUiOverlayPrimitives.StretchFill(backdropImg.rectTransform);

            var backdropBtn = backdropImg.gameObject.AddComponent<FlatOverlayButton>();
            backdropBtn.Initialize(backdropImg, ColBackdrop, ColBackdrop, ColBackdrop, CloseModal);

            var panel = CreateFlatImage(
                modalRoot.transform,
                "DiagnosticsPanel",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColBg,
                raycastTarget: true);
            var panelRt = panel.rectTransform;
            panelRt.anchorMin = new Vector2(0.5f, 0.5f);
            panelRt.anchorMax = new Vector2(0.5f, 0.5f);
            panelRt.pivot = new Vector2(0.5f, 0.5f);
            panelRt.sizeDelta = new Vector2(ModalWidth, ModalHeight);

            var header = CreateFlatImage(
                panel.transform,
                "Header",
                VRUiOverlayPrimitives.WhiteSprite,
                VRUiOverlayPrimitives.ColCard,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(header.rectTransform, 14f, 14f, ModalWidth - 28f, 74f);

            var title = CreateFlatText(
                header.transform,
                "Title",
                $"{MyPluginInfo.PLUGIN_NAME.ToUpperInvariant()} — STARTUP DIAGNOSTICS",
                22f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColAccent);
            title.fontStyle = FontStyles.Bold;
            VRUiOverlayPrimitives.SetTopLeftBox(title.rectTransform, 18f, 10f, ModalWidth - 64f, 30f);

            _modalSummary = CreateFlatText(
                header.transform,
                "Summary",
                string.Empty,
                14.5f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(_modalSummary.rectTransform, 18f, 42f, ModalWidth - 64f, 24f);

            // ScrollView
            var scrollImg = CreateFlatImage(
                panel.transform,
                "StepsScrollView",
                VRUiOverlayPrimitives.PanelSprite,
                new Color(0.04f, 0.06f, 0.10f, 0.90f),
                raycastTarget: true);
            VRUiOverlayPrimitives.SetTopLeftBox(scrollImg.rectTransform, 18f, 102f, ModalWidth - 36f, ModalHeight - 190f);

            var scrollRect = scrollImg.gameObject.AddComponent<ScrollRect>();
            _stepsScrollRect = scrollRect;
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 32f;

            var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(scrollImg.transform, false);
            viewportGo.layer = VRUiOverlayPrimitives.UiLayer;
            var viewportRt = viewportGo.GetComponent<RectTransform>();
            VRUiOverlayPrimitives.StretchFill(viewportRt, 6f, 6f, 6f, 6f);

            var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(viewportGo.transform, false);
            contentGo.layer = VRUiOverlayPrimitives.UiLayer;
            _stepsContent = contentGo.GetComponent<RectTransform>();
            _stepsContent.anchorMin = new Vector2(0f, 1f);
            _stepsContent.anchorMax = new Vector2(1f, 1f);
            _stepsContent.pivot = new Vector2(0.5f, 1f);
            _stepsContent.offsetMin = Vector2.zero;
            _stepsContent.offsetMax = Vector2.zero;

            var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var fitter = contentGo.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scrollRect.viewport = viewportRt;
            scrollRect.content = _stepsContent;

            // Footer
            var footerHint = CreateFlatText(
                panel.transform,
                "FooterHint",
                "Full stack traces: BepInEx/LogOutput.log",
                14f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(footerHint.rectTransform, 22f, ModalHeight - 62f, 460f, 34f);

            var copyBtn = CreateFlatButton(
                panel.transform,
                "BtnCopy",
                "COPY REPORT",
                15f,
                OnCopyClicked,
                VRUiOverlayPrimitives.ColBtnBase,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _copyBtnLabel);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)copyBtn.transform, ModalWidth - 360f, ModalHeight - 68f, 168f, 46f);

            var closeBtn = CreateFlatButton(
                panel.transform,
                "BtnClose",
                "CLOSE",
                15f,
                CloseModal,
                VRUiOverlayPrimitives.ColBtnSelected,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)closeBtn.transform, ModalWidth - 178f, ModalHeight - 68f, 156f, 46f);

            _modalBackdropGo.SetActive(false);
        }

        private void PopulateBadge()
        {
            Color accent = GetBadgeAccentColor();
            if (_badgeAccentBar != null)
            {
                _badgeAccentBar.color = accent;
            }
            if (_badgeTitle != null)
            {
                _badgeTitle.text = VRStartupDiagnostics.GetBadgeHeadline();
                _badgeTitle.color = VRStartupDiagnostics.HasCriticalFailure
                    ? VRUiOverlayPrimitives.ColError
                    : (VRStartupDiagnostics.WarningCount > 0 ? VRUiOverlayPrimitives.ColWarn : VRUiOverlayPrimitives.ColTextMain);
            }
            if (_badgeSubtitle != null)
            {
                _badgeSubtitle.text = VRStartupDiagnostics.GetBadgeSubtitle();
            }
        }

        private void RebuildModalContent()
        {
            if (_stepsContent == null)
                return;

            for (int i = _stepsContent.childCount - 1; i >= 0; i--)
            {
                Destroy(_stepsContent.GetChild(i).gameObject);
            }

            if (_modalSummary != null)
            {
                string gameVer = string.IsNullOrWhiteSpace(Application.version) ? "unknown" : Application.version.Trim();
                _modalSummary.text =
                    $"Mod v{MyPluginInfo.PLUGIN_VERSION}  •  Game v{gameVer}  •  Errors: {VRStartupDiagnostics.FailureCount}  •  Warnings: {VRStartupDiagnostics.WarningCount}";
            }

            var steps = VRStartupDiagnostics.Steps;
            for (int i = 0; i < steps.Count; i++)
            {
                CreateStepCard(_stepsContent, steps[i]);
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_stepsContent);
            if (_stepsScrollRect != null)
            {
                _stepsScrollRect.StopMovement();
                _stepsScrollRect.verticalNormalizedPosition = 1f;
            }
            TryApplySceneFont();
        }

        private static void CreateStepCard(Transform parent, VrDiagnosticStep step)
        {
            Color statusCol = GetStatusColor(step.Status);
            string tag = VRStartupDiagnostics.FormatStatusTag(step.Status);

            var cardImg = CreateFlatImage(
                parent,
                "Step_" + step.Stage,
                VRUiOverlayPrimitives.PanelSprite,
                ColRowBg,
                raycastTarget: false);

            var vlg = cardImg.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(14, 14, 10, 10);
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            string hex = ColorUtility.ToHtmlStringRGB(statusCol);
            var header = CreateFlatText(
                cardImg.transform,
                "StepHeader",
                $"<color=#{hex}><b>[{tag}]</b></color>  <b>{step.Stage}</b>  —  {step.Summary}",
                15.5f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColTextMain);
            header.richText = true;

            if (!string.IsNullOrWhiteSpace(step.Detail))
            {
                var detailText = CreateFlatText(
                    cardImg.transform,
                    "StepDetail",
                    step.Detail!,
                    13f,
                    TextAlignmentOptions.Left,
                    VRUiOverlayPrimitives.ColTextDim);
                detailText.richText = false;
            }

            if (!string.IsNullOrWhiteSpace(step.Recommendation))
            {
                var fixText = CreateFlatText(
                    cardImg.transform,
                    "StepFix",
                    $"Fix: {step.Recommendation}",
                    13.5f,
                    TextAlignmentOptions.Left,
                    step.Status == VrStageStatus.Failed ? VRUiOverlayPrimitives.ColError : VRUiOverlayPrimitives.ColWarn);
                fixText.richText = false;
            }
        }

        private void OpenModal()
        {
            _isModalOpen = true;
            RebuildModalContent();
            if (_modalBackdropGo != null)
            {
                _modalBackdropGo.SetActive(true);
            }
        }

        private void CloseModal()
        {
            _isModalOpen = false;
            if (_modalBackdropGo != null)
            {
                _modalBackdropGo.SetActive(false);
            }
        }

        private void OnCopyClicked()
        {
            try
            {
                GUIUtility.systemCopyBuffer = VRStartupDiagnostics.BuildPlainTextReport();
                if (_copyBtnLabel != null)
                {
                    _copyBtnLabel.text = "COPIED!";
                    _copyResetTime = Time.unscaledTime + 1.5f;
                }
            }
            catch (Exception ex)
            {
                s_Log?.LogWarning($"[VRStartupNoticeOverlay] Failed to copy report: {ex.Message}");
            }
        }

        private void TryApplySceneFont()
        {
            if (_canvasGo == null)
                return;

            TMP_FontAsset? target = _appliedFont ?? TMP_Settings.defaultFontAsset;
            if (target == null)
            {
                Scene scene = SceneManager.GetActiveScene();
                if (scene.IsValid())
                {
                    var roots = scene.GetRootGameObjects();
                    for (int i = 0; i < roots.Length; i++)
                    {
                        var sample = roots[i].GetComponentInChildren<TMP_Text>(true);
                        if (sample != null && sample.font != null)
                        {
                            target = sample.font;
                            break;
                        }
                    }
                }
            }

            if (target == null)
                return;

            _appliedFont = target;
            var texts = _canvasGo.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t != null && t.font != target)
                {
                    t.font = target;
                }
            }
        }

        private void DestroyCanvas()
        {
            if (_canvasGo != null)
            {
                Destroy(_canvasGo);
                _canvasGo = null;
            }

            _badgeGo = null;
            _modalBackdropGo = null;
            _stepsScrollRect = null;
            _stepsContent = null;
            _badgeAccentBar = null;
            _badgeTitle = null;
            _badgeSubtitle = null;
            _modalSummary = null;
            _copyBtnLabel = null;
            _appliedFont = null;
        }

        private static Color GetBadgeAccentColor()
        {
            if (VRStartupDiagnostics.HasCriticalFailure || VRStartupDiagnostics.Outcome == VrStartupOutcome.Failed)
                return VRUiOverlayPrimitives.ColError;
            if (VRStartupDiagnostics.WarningCount > 0)
                return VRUiOverlayPrimitives.ColWarn;
            return ColOk;
        }

        private static Color GetStatusColor(VrStageStatus status)
        {
            return status switch
            {
                VrStageStatus.Ok => ColOk,
                VrStageStatus.Warning => VRUiOverlayPrimitives.ColWarn,
                VrStageStatus.Failed => VRUiOverlayPrimitives.ColError,
                VrStageStatus.Info => VRUiOverlayPrimitives.ColAccent,
                _ => VRUiOverlayPrimitives.ColTextDim
            };
        }

        private static Image CreateFlatImage(
            Transform parent,
            string name,
            Sprite? sprite,
            Color color,
            bool raycastTarget)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            go.layer = VRUiOverlayPrimitives.UiLayer;

            var img = go.GetComponent<Image>();
            img.sprite = sprite ?? VRUiOverlayPrimitives.WhiteSprite;
            img.type = sprite == VRUiOverlayPrimitives.PanelSprite ? Image.Type.Sliced : Image.Type.Simple;
            img.color = color;
            img.raycastTarget = raycastTarget;
            img.material = null;
            return img;
        }

        private static TextMeshProUGUI CreateFlatText(
            Transform parent,
            string name,
            string text,
            float fontSize,
            TextAlignmentOptions align,
            Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            go.layer = VRUiOverlayPrimitives.UiLayer;

            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = align;
            tmp.color = color;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.parseCtrlCharacters = false;
            if (TMP_Settings.defaultFontAsset != null)
            {
                tmp.font = TMP_Settings.defaultFontAsset;
            }
            return tmp;
        }

        private static FlatOverlayButton CreateFlatButton(
            Transform parent,
            string name,
            string labelText,
            float fontSize,
            Action onClick,
            Color baseCol,
            Color hoverCol,
            Color pressCol,
            out TextMeshProUGUI label)
        {
            var img = CreateFlatImage(parent, name, VRUiOverlayPrimitives.PanelSprite, baseCol, raycastTarget: true);
            var btn = img.gameObject.AddComponent<FlatOverlayButton>();
            btn.Initialize(img, baseCol, hoverCol, pressCol, onClick);

            label = CreateFlatText(img.transform, "Label", labelText, fontSize, TextAlignmentOptions.Center, VRUiOverlayPrimitives.ColTextMain);
            label.fontStyle = FontStyles.Bold;
            VRUiOverlayPrimitives.StretchFill(label.rectTransform, 8f, 4f, 8f, 4f);
            return btn;
        }

        private sealed class FlatOverlayButton : MonoBehaviour,
            IPointerEnterHandler,
            IPointerExitHandler,
            IPointerDownHandler,
            IPointerUpHandler,
            IPointerClickHandler
        {
            private Image? _graphic;
            private Color _baseCol;
            private Color _hoverCol;
            private Color _pressCol;
            private Action? _onClick;
            private bool _isHovered;
            private bool _isPressed;

            public void Initialize(Image graphic, Color baseCol, Color hoverCol, Color pressCol, Action onClick)
            {
                _graphic = graphic;
                _baseCol = baseCol;
                _hoverCol = hoverCol;
                _pressCol = pressCol;
                _onClick = onClick;
                ApplyColor();
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                _isHovered = true;
                ApplyColor();
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _isHovered = false;
                _isPressed = false;
                ApplyColor();
            }

            public void OnPointerDown(PointerEventData eventData)
            {
                if (eventData.button != PointerEventData.InputButton.Left)
                    return;

                _isPressed = true;
                ApplyColor();
            }

            public void OnPointerUp(PointerEventData eventData)
            {
                if (eventData.button != PointerEventData.InputButton.Left)
                    return;

                _isPressed = false;
                ApplyColor();
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                if (eventData.button != PointerEventData.InputButton.Left)
                    return;

                _onClick?.Invoke();
            }

            private void OnDisable()
            {
                _isHovered = false;
                _isPressed = false;
                ApplyColor();
            }

            private void ApplyColor()
            {
                if (_graphic == null)
                    return;

                _graphic.color = _isPressed
                    ? _pressCol
                    : (_isHovered ? _hoverCol : _baseCol);
            }
        }
    }
}