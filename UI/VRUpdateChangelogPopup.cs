using System;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// World-space popup showing every GitHub release changelog newer than the
    /// installed mod version. Content is fetched lazily from the GitHub Releases
    /// API, converted from Markdown to TMP rich text, and listed newest first.
    /// </summary>
    [DefaultExecutionOrder(16)]
    public class VRUpdateChangelogPopup : MonoBehaviour
    {
        private const int PopupSortingOrder = 2550;
        private const int PopupPanelRenderQueue = 4044;
        private const int PopupFontRenderQueue = 4046;
        private const float CanvasWidth = 920f;
        private const float CanvasHeight = 652f;
        private const float BasePhysicalScale = 0.00095f;
        private const float DepthPullCloserMeters = 0.060f;
        private const int MaxChunkCharacters = 2800;

        private static readonly Color ColScrollBody = new Color(0.83f, 0.90f, 0.96f, 1f);
        private static readonly Color ColVersionHeader = new Color(0.50f, 0.91f, 1.00f, 1f);
        private static readonly Color ColDivider = new Color(0.24f, 0.78f, 0.98f, 0.30f);
        private static readonly Color ColBtnGithub = new Color(0.10f, 0.48f, 0.32f, 0.96f);
        private static readonly Color ColBtnGithubHover = new Color(0.16f, 0.68f, 0.46f, 1.00f);

        private static ManualLogSource? _log;
        private static VRUpdateChangelogPopup? _instance;

        public static bool IsOpen => _instance != null && _instance._isOpen;
        public static Canvas? ActiveCanvas => IsOpen && _instance != null ? _instance._canvas : null;
        public static RectTransform? ActiveRectTransform => IsOpen && _instance != null ? _instance._rectTransform : null;
        public static GraphicRaycaster? ActiveRaycaster => IsOpen && _instance != null ? _instance._raycaster : null;

        private GameObject? _canvasGo;
        private Canvas? _canvas;
        private RectTransform? _rectTransform;
        private GraphicRaycaster? _raycaster;
        private Material? _panelMaterial;
        private Material? _fontMaterial;
        private TMP_FontAsset? _appliedFont;
        private float _nextFontAttemptTime;

        private RectTransform? _viewportRt;
        private RectTransform? _contentRt;
        private ScrollRect? _scrollRect;
        private RectTransform? _scrollThumbRt;
        private GameObject? _scrollRailGo;
        private float _scrollRailHeight;

        private TMP_Text? _versionCompareText;
        private TMP_Text? _githubBtnLabel;
        private bool _isOpen;
        private bool _pendingScrollReset;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            VRUpdateChecker.OnChangelogChanged += HandleChangelogChanged;
        }

        public static void Shutdown()
        {
            VRUpdateChecker.OnChangelogChanged -= HandleChangelogChanged;

            if (_instance != null)
            {
                _instance.CloseInternal();
                _instance.DestroyVisuals();
                Destroy(_instance.gameObject);
                _instance = null;
            }
        }

        public static void Open()
        {
            EnsureInstance();
            _instance?.OpenInternal();
        }

        public static void Close()
        {
            if (_instance != null)
            {
                _instance.CloseInternal();
            }
        }

        public static void OnSceneLoaded()
        {
            if (_instance != null)
            {
                _instance.CloseInternal();
                _instance._appliedFont = null;
                VRUiOverlayPrimitives.DestroyMaterial(ref _instance._fontMaterial);
                _instance._pendingScrollReset = true;
            }
        }

        public static void Recenter()
        {
            if (_instance != null && _instance._isOpen)
            {
                _instance.UpdateAnchor();
            }
        }

        private static void HandleChangelogChanged()
        {
            if (_instance != null && _instance._isOpen)
            {
                _instance.RefreshContent();
            }
        }

        private static void EnsureInstance()
        {
            if (_instance != null)
                return;

            var go = new GameObject(
                "VRUpdateChangelogPopup_Canvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(GraphicRaycaster),
                typeof(VRUpdateChangelogPopup));
            DontDestroyOnLoad(go);
            _instance = go.GetComponent<VRUpdateChangelogPopup>();
            _instance.BuildCanvas();
        }

        private void BuildCanvas()
        {
            _canvasGo = gameObject;
            int uiLayer = VRUiOverlayPrimitives.UiLayer;
            _canvasGo.layer = uiLayer;

            VRUiOverlayPrimitives.EnsureSharedSprites();
            _panelMaterial ??= VRUiOverlayPrimitives.CreatePanelMaterial(PopupPanelRenderQueue);

            _canvas = GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.overrideSorting = true;
            _canvas.sortingLayerID = 0;
            _canvas.sortingOrder = PopupSortingOrder;

            _raycaster = GetComponent<GraphicRaycaster>();
            _raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            _rectTransform = GetComponent<RectTransform>();
            _rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _rectTransform.sizeDelta = new Vector2(CanvasWidth, CanvasHeight);
            _rectTransform.localScale = Vector3.one * BasePhysicalScale;

            var bg = VRUiOverlayPrimitives.CreateImage(
                transform,
                "BG",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColBg,
                _panelMaterial,
                raycastTarget: true);
            VRUiOverlayPrimitives.StretchFill(bg.rectTransform);

            var headerBg = VRUiOverlayPrimitives.CreateImage(
                transform,
                "HeaderStrip",
                VRUiOverlayPrimitives.WhiteSprite,
                new Color(0.05f, 0.23f, 0.33f, 0.82f),
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(headerBg.rectTransform, 14f, 14f, CanvasWidth - 28f, 58f);

            var title = VRUiOverlayPrimitives.CreateText(
                headerBg.transform,
                "Title",
                "WHAT'S NEW IN THE PLANET VRAFTER",
                25f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColAccent);
            VRUiOverlayPrimitives.StretchFill(title.rectTransform, 12f, 4f, 12f, 4f);
            title.fontStyle = FontStyles.Bold;
            title.enableAutoSizing = true;
            title.fontSizeMin = 18f;
            title.fontSizeMax = 25f;

            var versionCard = VRUiOverlayPrimitives.CreateImage(
                transform,
                "VersionCard",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColCard,
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(versionCard.rectTransform, 22f, 82f, CanvasWidth - 44f, 54f);

            _versionCompareText = VRUiOverlayPrimitives.CreateText(
                versionCard.transform,
                "VersionCompare",
                string.Empty,
                21f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColTextMain);
            VRUiOverlayPrimitives.StretchFill(_versionCompareText.rectTransform, 12f, 4f, 12f, 4f);
            _versionCompareText.enableAutoSizing = true;
            _versionCompareText.fontSizeMin = 15f;
            _versionCompareText.fontSizeMax = 21f;

            var scrollCard = VRUiOverlayPrimitives.CreateImage(
                transform,
                "ScrollCard",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColCard,
                _panelMaterial,
                raycastTarget: false);
            const float scrollCardWidth = CanvasWidth - 44f;
            const float scrollCardHeight = 420f;
            VRUiOverlayPrimitives.SetTopLeftBox(scrollCard.rectTransform, 22f, 146f, scrollCardWidth, scrollCardHeight);

            const float scrollRailWidth = 5f;
            const float scrollRailGap = 8f;
            float cardInnerHeight = scrollCardHeight - 24f;
            float viewportWidth = scrollCardWidth - 24f - scrollRailWidth - scrollRailGap;

            var viewportGo = new GameObject(
                "Viewport",
                typeof(RectTransform),
                typeof(RectMask2D),
                typeof(CanvasRenderer),
                typeof(Image));
            viewportGo.transform.SetParent(scrollCard.transform, false);
            viewportGo.layer = uiLayer;
            var viewportImg = viewportGo.GetComponent<Image>();
            viewportImg.sprite = VRUiOverlayPrimitives.WhiteSprite;
            viewportImg.color = new Color(0f, 0f, 0f, 0f);
            viewportImg.raycastTarget = true;
            if (_panelMaterial != null)
                viewportImg.material = _panelMaterial;

            _viewportRt = viewportGo.GetComponent<RectTransform>();
            VRUiOverlayPrimitives.SetTopLeftBox(_viewportRt, 12f, 12f, viewportWidth, cardInnerHeight);

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            contentGo.layer = uiLayer;
            _contentRt = contentGo.GetComponent<RectTransform>();
            _contentRt.anchorMin = new Vector2(0f, 1f);
            _contentRt.anchorMax = new Vector2(1f, 1f);
            _contentRt.pivot = new Vector2(0.5f, 1f);
            _contentRt.anchoredPosition = Vector2.zero;
            _contentRt.sizeDelta = Vector2.zero;

            var contentLayout = contentGo.AddComponent<VerticalLayoutGroup>();
            contentLayout.padding = new RectOffset(2, 10, 2, 8);
            contentLayout.spacing = 20f;
            contentLayout.childControlWidth = true;
            contentLayout.childControlHeight = true;
            contentLayout.childForceExpandWidth = true;
            contentLayout.childForceExpandHeight = false;

            var contentFitter = contentGo.AddComponent<ContentSizeFitter>();
            contentFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _scrollRect = scrollCard.gameObject.AddComponent<ScrollRect>();
            _scrollRect.horizontal = false;
            _scrollRect.vertical = true;
            _scrollRect.movementType = ScrollRect.MovementType.Clamped;
            _scrollRect.inertia = true;
            _scrollRect.decelerationRate = 0.135f;
            _scrollRect.scrollSensitivity = 34f;
            _scrollRect.viewport = _viewportRt;
            _scrollRect.content = _contentRt;
            _scrollRect.onValueChanged.AddListener(_ => UpdateScrollThumb());

            // Thin position rail at the right edge of the scroll card.
            var railImg = VRUiOverlayPrimitives.CreateImage(
                scrollCard.transform,
                "ScrollRail",
                VRUiOverlayPrimitives.WhiteSprite,
                new Color(0.24f, 0.78f, 0.98f, 0.18f),
                _panelMaterial,
                raycastTarget: false);
            _scrollRailGo = railImg.gameObject;
            VRUiOverlayPrimitives.SetTopLeftBox(
                railImg.rectTransform,
                12f + viewportWidth + scrollRailGap,
                12f,
                scrollRailWidth,
                cardInnerHeight);
            _scrollRailHeight = cardInnerHeight;

            var thumbImg = VRUiOverlayPrimitives.CreateImage(
                railImg.transform,
                "Thumb",
                VRUiOverlayPrimitives.WhiteSprite,
                new Color(0.32f, 0.90f, 1.00f, 0.75f),
                _panelMaterial,
                raycastTarget: false);
            _scrollThumbRt = thumbImg.rectTransform;
            _scrollThumbRt.anchorMin = new Vector2(0f, 1f);
            _scrollThumbRt.anchorMax = new Vector2(1f, 1f);
            _scrollThumbRt.pivot = new Vector2(0.5f, 1f);
            _scrollThumbRt.anchoredPosition = Vector2.zero;
            _scrollThumbRt.sizeDelta = new Vector2(0f, 40f);
            _scrollRailGo.SetActive(false);

            var btnClose = VRUiOverlayPrimitives.CreateButton(
                transform,
                "BtnClose",
                "CLOSE",
                21f,
                CloseInternal,
                _panelMaterial,
                VRUiOverlayPrimitives.ColBtnBase,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)btnClose.transform, 128f, 580f, 220f, 56f);

            var btnGithub = VRUiOverlayPrimitives.CreateButton(
                transform,
                "BtnGithub",
                "GO TO GITHUB",
                21f,
                OnGithubClicked,
                _panelMaterial,
                ColBtnGithub,
                ColBtnGithubHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out var githubLabel);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)btnGithub.transform, 372f, 580f, 420f, 56f);
            _githubBtnLabel = githubLabel;
            githubLabel.enableAutoSizing = true;
            githubLabel.fontSizeMin = 14f;
            githubLabel.fontSizeMax = 21f;

            VRGameContext.SetLayerRecursively(_canvasGo, uiLayer);
            _canvasGo.SetActive(false);
        }

        private void OpenInternal()
        {
            if (_canvasGo == null)
            {
                BuildCanvas();
            }
            if (_canvasGo == null)
                return;

            _pendingScrollReset = true;
            RefreshVersionLine();
            if (_githubBtnLabel != null)
            {
                _githubBtnLabel.text = "GO TO GITHUB";
            }
            VRUpdateChecker.EnsureChangelogLoaded();
            _isOpen = true;
            RefreshContent();
            if (!_canvasGo.activeSelf)
            {
                _canvasGo.SetActive(true);
            }

            VRUiOverlayPrimitives.ApplyGameFont(
                gameObject,
                ref _appliedFont,
                ref _fontMaterial,
                PopupFontRenderQueue);

            UpdateAnchor();

            _log?.LogInfo("[VRUpdateChangelogPopup] Opened changelog popup.");
        }

        private void CloseInternal()
        {
            if (!_isOpen)
                return;

            _isOpen = false;
            if (_canvasGo != null && _canvasGo.activeSelf)
            {
                _canvasGo.SetActive(false);
            }

            _log?.LogInfo("[VRUpdateChangelogPopup] Closed changelog popup.");
        }

        private void LateUpdate()
        {
            if (!_isOpen)
                return;

            if (VRManager.IsShuttingDown ||
                VRManager.IsQuitting ||
                !VRUIManager.IsIntroScene ||
                VRGameVersionWarning.IsOpen ||
                VRSetupWizard.IsOpen ||
                VRCanvasHandler.IsVideoPlaying ||
                VRUpdateChecker.State == UpdateCheckState.UpToDate ||
                VRUpdateChecker.State == UpdateCheckState.Error ||
                VRUpdateChecker.State == UpdateCheckState.Idle)
            {
                CloseInternal();
                return;
            }

            Camera? cam = VRGameContext.GetActiveCamera();
            if (_canvas != null && cam != null && _canvas.worldCamera != cam)
            {
                _canvas.worldCamera = cam;
            }

            if (_appliedFont == null && Time.unscaledTime >= _nextFontAttemptTime)
            {
                _nextFontAttemptTime = Time.unscaledTime + 0.25f;
                VRUiOverlayPrimitives.ApplyGameFont(
                    gameObject,
                    ref _appliedFont,
                    ref _fontMaterial,
                    PopupFontRenderQueue);
            }

            if (_pendingScrollReset && _scrollRect != null && _contentRt != null)
            {
                // Let the layout pass run once before restoring the top position.
                _pendingScrollReset = false;
                _scrollRect.verticalNormalizedPosition = 1f;
            }

            UpdateScrollThumb();
        }

        private void UpdateAnchor()
        {
            Camera? cam = VRGameContext.GetActiveCamera();
            if (_canvas != null && cam != null)
            {
                _canvas.worldCamera = cam;
            }

            Vector3 origin;
            Vector3 fwd;
            Quaternion rot;

            if (VRMenuAnchorManager.TryGetStandAnchor(out origin, out fwd, out rot))
            {
                // Aligned to the locked Main Menu stand.
            }
            else if (cam != null)
            {
                origin = cam.transform.position;
                fwd = VRMenuAnchorManager.ComputeHorizonForward(cam);
                rot = Quaternion.LookRotation(fwd, Vector3.up);
            }
            else
            {
                return;
            }

            float menuDist = VRConfig.MenuDistance.Value;
            Vector3 pos = VRMenuAnchorManager.ComputeAnchoredPosition(origin, fwd, menuDist, DepthPullCloserMeters);
            float scaleFactor = Mathf.Clamp(menuDist / 1.9f, 0.70f, 1.20f);

            transform.SetPositionAndRotation(pos, rot);
            transform.localScale = Vector3.one * (BasePhysicalScale * scaleFactor);
        }

        private void RefreshVersionLine()
        {
            if (_versionCompareText == null)
                return;

            string installed = VRUpdateChecker.CurrentVersion;
            string? latest = VRUpdateChecker.LatestVersion;
            if (string.IsNullOrEmpty(latest) && VRUpdateChecker.Changelog.Count > 0)
            {
                latest = VRUpdateChecker.Changelog[0].DisplayVersion;
            }

            _versionCompareText.text =
                $"INSTALLED  <b>v{installed}</b>   ->   " +
                $"LATEST  <b><color=#7FE9FF>v{latest ?? "?"}</color></b>";
        }

        private void RefreshContent()
        {
            if (_contentRt == null)
                return;

            for (int i = _contentRt.childCount - 1; i >= 0; i--)
            {
                // Deactivate first so the layout group drops the old rows immediately
                // instead of keeping them for the rest of the frame.
                var child = _contentRt.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }

            _pendingScrollReset = true;
            RefreshVersionLine();

            if (VRUpdateChecker.IsChangelogLoading)
            {
                AddMessageBlock("FETCHING CHANGELOG FROM GITHUB...", VRUiOverlayPrimitives.ColTextDim);
                ApplyFontToContent();
                return;
            }

            if (!string.IsNullOrEmpty(VRUpdateChecker.ChangelogError))
            {
                AddMessageBlock(VRUpdateChecker.ChangelogError!, VRUiOverlayPrimitives.ColWarn);
                AddMessageBlock("Close this window and open it again to retry, or read the notes on GitHub.", VRUiOverlayPrimitives.ColTextDim);
                ApplyFontToContent();
                return;
            }

            var releases = VRUpdateChecker.Changelog;
            if (releases.Count == 0)
            {
                AddMessageBlock("No release notes newer than your installed version were found.", VRUiOverlayPrimitives.ColTextDim);
                ApplyFontToContent();
                return;
            }

            for (int i = 0; i < releases.Count; i++)
            {
                if (i > 0)
                {
                    AddDivider();
                }
                AddReleaseBlock(releases[i]);
            }

            ApplyFontToContent();
        }

        private void ApplyFontToContent()
        {
            if (_contentRt == null)
                return;

            var texts = _contentRt.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var text = texts[i];
                if (text == null)
                    continue;
                if (_appliedFont != null)
                    text.font = _appliedFont;
                if (_fontMaterial != null)
                    text.fontSharedMaterial = _fontMaterial;
            }
        }

        private void AddReleaseBlock(ChangelogRelease release)
        {
            if (_contentRt == null)
                return;

            var blockGo = new GameObject("Release_" + release.DisplayVersion, typeof(RectTransform));
            blockGo.transform.SetParent(_contentRt, false);
            blockGo.layer = VRUiOverlayPrimitives.UiLayer;

            var layout = blockGo.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var header = VRUiOverlayPrimitives.CreateText(
                blockGo.transform,
                "Version",
                $"v{release.DisplayVersion}",
                27f,
                TextAlignmentOptions.Left,
                ColVersionHeader);
            header.fontStyle = FontStyles.Bold;
            header.lineSpacing = 0f;

            string body = ChangelogMarkdown.ToTmp(release.Body);
            if (string.IsNullOrWhiteSpace(body))
            {
                var empty = VRUiOverlayPrimitives.CreateText(
                    blockGo.transform,
                    "EmptyBody",
                    "No notes were provided for this release.",
                    18f,
                    TextAlignmentOptions.TopLeft,
                    VRUiOverlayPrimitives.ColTextDim);
                empty.lineSpacing = 2f;
                return;
            }

            AddBodyChunks(blockGo.transform, body);
        }

        private void AddBodyChunks(Transform parent, string body)
        {
            int start = 0;
            int chunkIndex = 0;

            while (start < body.Length)
            {
                int remaining = body.Length - start;
                int length = Mathf.Min(MaxChunkCharacters, remaining);
                int cut = start + length;

                if (remaining > MaxChunkCharacters)
                {
                    int newline = body.LastIndexOf('\n', cut - 1);
                    if (newline > start)
                    {
                        cut = newline;
                    }
                }

                string chunk = body.Substring(start, cut - start).Trim('\n');
                start = cut;
                while (start < body.Length && body[start] == '\n')
                {
                    start++;
                }

                if (chunk.Length == 0)
                    continue;

                var chunkText = VRUiOverlayPrimitives.CreateText(
                    parent,
                    "Body_" + chunkIndex,
                    chunk,
                    18f,
                    TextAlignmentOptions.TopLeft,
                    ColScrollBody);
                chunkText.lineSpacing = 3f;
                chunkText.textWrappingMode = TextWrappingModes.Normal;
                chunkText.overflowMode = TextOverflowModes.Overflow;
                chunkIndex++;
            }
        }

        private void AddDivider()
        {
            if (_contentRt == null)
                return;

            var divider = VRUiOverlayPrimitives.CreateImage(
                _contentRt,
                "Divider",
                VRUiOverlayPrimitives.WhiteSprite,
                ColDivider,
                _panelMaterial,
                raycastTarget: false);
            var layoutElement = divider.gameObject.AddComponent<LayoutElement>();
            layoutElement.minHeight = 2f;
            layoutElement.preferredHeight = 2f;
            layoutElement.flexibleHeight = 0f;
        }

        private void AddMessageBlock(string message, Color color)
        {
            if (_contentRt == null)
                return;

            var text = VRUiOverlayPrimitives.CreateText(
                _contentRt,
                "Message",
                message,
                20f,
                TextAlignmentOptions.TopLeft,
                color);
            text.lineSpacing = 3f;
        }

        private void UpdateScrollThumb()
        {
            if (_scrollRect == null || _contentRt == null || _viewportRt == null ||
                _scrollRailGo == null || _scrollThumbRt == null)
                return;

            float viewportHeight = _viewportRt.rect.height;
            float contentHeight = _contentRt.rect.height;
            bool overflow = contentHeight > viewportHeight + 1f;

            if (_scrollRailGo.activeSelf != overflow)
            {
                _scrollRailGo.SetActive(overflow);
            }
            if (!overflow)
                return;

            float ratio = Mathf.Clamp01(viewportHeight / contentHeight);
            float thumbHeight = Mathf.Max(24f, _scrollRailHeight * ratio);
            _scrollThumbRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, thumbHeight);

            float travel = Mathf.Max(0f, _scrollRailHeight - thumbHeight);
            float t = 1f - Mathf.Clamp01(_scrollRect.verticalNormalizedPosition);
            _scrollThumbRt.anchoredPosition = new Vector2(0f, -travel * t);
        }

        private void OnGithubClicked()
        {
            VRUpdateChecker.OpenLatestReleasePage();
            if (_githubBtnLabel != null)
            {
                _githubBtnLabel.text = "OPENED IN DESKTOP BROWSER";
            }
        }

        private void OnDestroy()
        {
            DestroyVisuals();
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void DestroyVisuals()
        {
            _isOpen = false;
            _canvas = null;
            _rectTransform = null;
            _raycaster = null;
            _viewportRt = null;
            _contentRt = null;
            _scrollRect = null;
            _scrollThumbRt = null;
            _scrollRailGo = null;
            _versionCompareText = null;
            _githubBtnLabel = null;
            VRUiOverlayPrimitives.DestroyMaterial(ref _panelMaterial);
            VRUiOverlayPrimitives.DestroyMaterial(ref _fontMaterial);
            _appliedFont = null;
        }
    }
}
