using System;
using BepInEx.Logging;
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
    /// Startup compatibility warning shown in VR before the Main Menu when the installed
    /// game version does not match the version The Planet VRafter was built for.
    /// The player can open the GitHub releases page or continue at their own risk.
    /// </summary>
    [DefaultExecutionOrder(14)]
    public class VRGameVersionWarning : MonoBehaviour
    {
        private const int WarningSortingOrder = 2600;
        private const int WarningPanelRenderQueue = 4060;
        private const int WarningFontRenderQueue = 4070;
        private const float CanvasWidth = 760f;
        private const float CanvasHeight = 430f;
        private const float BasePhysicalScale = 0.00095f;
        private const float AutoOpenSettleSeconds = 0.35f;
        private const float AutoOpenFallbackSeconds = 2.5f;

        private static readonly Color ColHeaderBg = new Color(0.30f, 0.19f, 0.05f, 0.82f);

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRGameVersionWarning? _instance;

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

        private bool _isOpen;
        private bool _versionMismatch;
        private VersionRelation _versionRelation = VersionRelation.Match;
        private bool _autoOpenTriggeredThisSession;
        private float _introSettleTimer;
        private string _gameVersion = "unknown";
        private string _supportedVersion = string.Empty;

        private enum VersionRelation
        {
            Match,
            GameNewer,
            GameOlder,
            Unknown
        }

        public static void Initialize(ManualLogSource log)
        {
            _log = log;

            if (_go == null)
            {
                _go = new GameObject("VRGameVersionWarning");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRGameVersionWarning>();
                _instance.InitInternal();
            }
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.CloseInternal();
                _instance.DestroyVisuals();
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        private void InitInternal()
        {
            _gameVersion = string.IsNullOrWhiteSpace(Application.version) ? "unknown" : Application.version.Trim();
            _supportedVersion = MyPluginInfo.SUPPORTED_GAME_VERSION;
            _versionRelation = CompareVersions(_gameVersion, _supportedVersion);
            _versionMismatch = _versionRelation != VersionRelation.Match;

            if (_versionRelation == VersionRelation.GameOlder)
            {
                _log?.LogWarning($"[VRGameVersionWarning] Installed game v{_gameVersion} is OLDER than the supported build v{_supportedVersion}. The game needs an update before the mod can be fully supported.");
            }
            else if (_versionRelation == VersionRelation.GameNewer)
            {
                _log?.LogWarning($"[VRGameVersionWarning] Installed game v{_gameVersion} is NEWER than the supported build v{_supportedVersion}. The mod may need an update.");
            }
            else if (_versionRelation == VersionRelation.Unknown)
            {
                _log?.LogWarning($"[VRGameVersionWarning] Could not compare installed game v{_gameVersion} with supported build v{_supportedVersion}. A warning will be shown.");
            }
            else
            {
                _log?.LogInfo($"[VRGameVersionWarning] Game version matches supported build v{_supportedVersion}.");
            }

            EnsureStaticAssets();
            BuildWarningCanvas();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            DestroyVisuals();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                CloseInternal();
                _introSettleTimer = 0f;
                _appliedFont = null;
                VRUiOverlayPrimitives.DestroyMaterial(ref _fontMaterial);
            }
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            if (!_versionMismatch)
            {
                if (_isOpen)
                {
                    CloseInternal();
                }
                return;
            }

            if (!_isOpen &&
                !_autoOpenTriggeredThisSession &&
                VRUIManager.IsIntroScene)
            {
                if (VRCanvasHandler.IsVideoPlaying ||
                    VRSetupWizard.IsOpen ||
                    VRSaveDeleteModal.IsOpen)
                {
                    _introSettleTimer = 0f;
                }
                else if (VRCameraController.ActiveRig != null &&
                         VRGameContext.GetActiveCamera() != null &&
                         !VRCameraController.IsWaitingForMenuRigStability)
                {
                    _introSettleTimer += Time.unscaledDeltaTime;
                    if ((VRHeadTracker.IsAnyPoseStable && _introSettleTimer >= AutoOpenSettleSeconds) ||
                        _introSettleTimer >= AutoOpenFallbackSeconds)
                    {
                        _autoOpenTriggeredThisSession = true;
                        OpenInternal();
                    }
                }
                else
                {
                    _introSettleTimer = 0f;
                }
            }

            if (!_isOpen || _canvas == null)
                return;

            if (!VRUIManager.IsIntroScene)
            {
                CloseInternal();
                return;
            }

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam != null && _canvas.worldCamera != cam)
            {
                _canvas.worldCamera = cam;
            }

            if (_appliedFont == null && Time.unscaledTime >= _nextFontAttemptTime)
            {
                _nextFontAttemptTime = Time.unscaledTime + 0.25f;
                TryApplyGameFont();
            }
        }

        private void OpenInternal()
        {
            if (_canvasGo == null)
            {
                EnsureStaticAssets();
                BuildWarningCanvas();
            }
            if (_canvasGo == null)
                return;

            _isOpen = true;

            if (!_canvasGo.activeSelf)
            {
                _canvasGo.SetActive(true);
            }

            TryApplyGameFont();
            AnchorInFrontOfCamera();

            _log?.LogWarning($"[VRGameVersionWarning] Opened compatibility warning (game v{_gameVersion}, mod supports v{_supportedVersion}).");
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

            _log?.LogInfo("[VRGameVersionWarning] Warning dismissed.");
        }

        private void AnchorInFrontOfCamera()
        {
            if (_canvasGo == null)
                return;

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam == null)
                return;

            if (_canvas != null)
            {
                _canvas.worldCamera = cam;
            }

            Vector3 origin;
            Vector3 planarFwd;
            Quaternion rot;

            if (VRUIManager.IsIntroScene)
            {
                VRMenuAnchorManager.EnsureStandAnchor(cam);
            }

            if (VRMenuAnchorManager.TryGetActiveAnchorForCanvas(
                out Vector3 mgrOrigin,
                out Vector3 mgrFwd,
                out Quaternion mgrRot,
                out _))
            {
                origin = mgrOrigin;
                planarFwd = mgrFwd;
                rot = mgrRot;
            }
            else
            {
                origin = cam.transform.position;
                planarFwd = VRMenuAnchorManager.ComputeHorizonForward(cam);
                rot = Quaternion.LookRotation(planarFwd, Vector3.up);
            }

            float dist = Mathf.Clamp(VRConfig.MenuDistance.Value - 0.10f, 1.10f, 2.20f);
            Vector3 pos = origin + planarFwd * dist;

            Transform t = _canvasGo.transform;
            t.SetPositionAndRotation(pos, rot);
            float scaleFactor = Mathf.Clamp(dist / 1.65f, 0.78f, 1.25f);
            t.localScale = Vector3.one * (BasePhysicalScale * scaleFactor);
        }

        private void BuildWarningCanvas()
        {
            string titleText;
            string headlineText;
            string bodyText;
            string hintText;

            if (_versionRelation == VersionRelation.GameOlder)
            {
                titleText = "GAME UPDATE REQUIRED";
                headlineText = "Your game is older than this mod build.";
                bodyText = $"This version of {MyPluginInfo.PLUGIN_NAME} was made for The Planet Crafter v{_supportedVersion}, " +
                           $"but your game is v{_gameVersion}. Please update The Planet Crafter before playing with the mod.";
                hintText = "Your saves and settings are safe. Update the game, then relaunch the mod.";
            }
            else if (_versionRelation == VersionRelation.GameNewer)
            {
                titleText = "GAME VERSION WARNING";
                headlineText = "The Planet Crafter has been updated.";
                bodyText = "The mod may not work as expected with this game build. Some VR features could be missing, " +
                           "misaligned, or broken. Watch the main-menu badge for a compatible mod update.";
                hintText = "Your saves and settings are safe. Update the mod when a compatible release is available.";
            }
            else
            {
                titleText = "GAME VERSION WARNING";
                headlineText = "Game version mismatch.";
                bodyText = "The installed game version could not be compared with the version this mod was built for. " +
                           "The mod may not work as expected. Watch the main-menu badge for a compatible mod update.";
                hintText = "Your saves and settings are safe. Check your game and mod versions before playing.";
            }

            string supportedLineText = _versionRelation == VersionRelation.GameOlder
                ? $"{MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION} requires game: v{_supportedVersion}"
                : $"{MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION} was built for: v{_supportedVersion}";

            _canvasGo = new GameObject(
                "VRGameVersionWarning_Canvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(GraphicRaycaster));
            DontDestroyOnLoad(_canvasGo);

            int uiLayer = VRUiOverlayPrimitives.UiLayer;
            _canvasGo.layer = uiLayer;

            VRUiOverlayPrimitives.EnsureSharedSprites();
            _panelMaterial ??= VRUiOverlayPrimitives.CreatePanelMaterial(WarningPanelRenderQueue);

            _canvas = _canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.overrideSorting = true;
            _canvas.sortingLayerID = 0;
            _canvas.sortingOrder = WarningSortingOrder;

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

            var headerBg = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "HeaderStrip",
                VRUiOverlayPrimitives.WhiteSprite,
                ColHeaderBg,
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(headerBg.rectTransform, 14f, 14f, CanvasWidth - 28f, 54f);

            var title = VRUiOverlayPrimitives.CreateText(
                headerBg.transform,
                "Title",
                titleText,
                27f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColWarn);
            VRUiOverlayPrimitives.StretchFill(title.rectTransform, 12f, 4f, 12f, 4f);
            title.fontStyle = FontStyles.Bold;
            title.enableAutoSizing = true;
            title.fontSizeMin = 20f;
            title.fontSizeMax = 27f;

            var infoCard = VRUiOverlayPrimitives.CreateImage(
                _canvasGo.transform,
                "InfoCard",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColCard,
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(infoCard.rectTransform, 22f, 82f, CanvasWidth - 44f, 200f);

            var headline = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "Headline",
                headlineText,
                23f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColTextMain);
            VRUiOverlayPrimitives.SetTopLeftBox(headline.rectTransform, 18f, 14f, CanvasWidth - 80f, 32f);
            headline.enableAutoSizing = true;
            headline.fontSizeMin = 18f;
            headline.fontSizeMax = 23f;

            var installedLine = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "InstalledVersion",
                $"Installed game: v{_gameVersion}",
                19f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColWarn);
            VRUiOverlayPrimitives.SetTopLeftBox(installedLine.rectTransform, 18f, 51f, CanvasWidth - 80f, 26f);

            var supportedLine = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "SupportedVersion",
                supportedLineText,
                19f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(supportedLine.rectTransform, 18f, 79f, CanvasWidth - 80f, 26f);
            supportedLine.enableAutoSizing = true;
            supportedLine.fontSizeMin = 15f;
            supportedLine.fontSizeMax = 19f;

            var body = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "Body",
                bodyText,
                18f,
                TextAlignmentOptions.TopLeft,
                VRUiOverlayPrimitives.ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(body.rectTransform, 18f, 112f, CanvasWidth - 80f, 76f);
            body.enableAutoSizing = true;
            body.fontSizeMin = 15f;
            body.fontSizeMax = 18f;

            const float btnTop = 304f;
            const float btnHeight = 56f;
            const float btnWidth = 360f;

            var btnContinue = VRUiOverlayPrimitives.CreateButton(
                _canvasGo.transform,
                "BtnContinue",
                "CONTINUE ANYWAY",
                20f,
                OnContinueClicked,
                _panelMaterial,
                VRUiOverlayPrimitives.ColBtnBase,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)btnContinue.transform, (CanvasWidth - btnWidth) * 0.5f, btnTop, btnWidth, btnHeight);

            var hint = VRUiOverlayPrimitives.CreateText(
                _canvasGo.transform,
                "Hint",
                hintText,
                16f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(hint.rectTransform, 22f, 374f, CanvasWidth - 44f, 34f);
            hint.enableAutoSizing = true;
            hint.fontSizeMin = 13f;
            hint.fontSizeMax = 16f;

            VRGameContext.SetLayerRecursively(_canvasGo, uiLayer);
            TryApplyGameFont();
            _canvasGo.SetActive(false);
        }

        private void TryApplyGameFont()
        {
            if (_canvasGo != null)
            {
                VRUiOverlayPrimitives.ApplyGameFont(
                    _canvasGo,
                    ref _appliedFont,
                    ref _fontMaterial,
                    WarningFontRenderQueue);
            }
        }

        private void OnContinueClicked()
        {
            CloseInternal();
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
            _appliedFont = null;
            VRUiOverlayPrimitives.DestroyMaterial(ref _panelMaterial);
            VRUiOverlayPrimitives.DestroyMaterial(ref _fontMaterial);
        }

        private static void EnsureStaticAssets()
        {
            VRUiOverlayPrimitives.EnsureSharedSprites();
        }

        private static VersionRelation CompareVersions(string installed, string supported)
        {
            if (string.IsNullOrWhiteSpace(installed) || string.IsNullOrWhiteSpace(supported))
            {
                return string.Equals(installed, supported, StringComparison.OrdinalIgnoreCase)
                    ? VersionRelation.Match
                    : VersionRelation.Unknown;
            }

            if (TryNormalizeVersion(installed, out Version? installedVersion) &&
                TryNormalizeVersion(supported, out Version? supportedVersion))
            {
                int comparison = installedVersion!.CompareTo(supportedVersion!);
                if (comparison == 0)
                    return VersionRelation.Match;

                return comparison > 0
                    ? VersionRelation.GameNewer
                    : VersionRelation.GameOlder;
            }

            return string.Equals(installed.Trim(), supported.Trim(), StringComparison.OrdinalIgnoreCase)
                ? VersionRelation.Match
                : VersionRelation.Unknown;
        }

        private static bool TryNormalizeVersion(string raw, out Version? version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string cleaned = raw.Trim();
            if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(1);
            }

            int suffixIndex = cleaned.IndexOfAny(new[] { '-', '+', ' ' });
            if (suffixIndex >= 0)
            {
                cleaned = cleaned.Substring(0, suffixIndex);
            }

            // Treat 2.206 and 2.206.0.0 as the same build.
            int dotCount = 0;
            for (int i = 0; i < cleaned.Length; i++)
            {
                if (cleaned[i] == '.') dotCount++;
            }
            while (dotCount < 3)
            {
                cleaned += ".0";
                dotCount++;
            }

            return Version.TryParse(cleaned, out version);
        }
    }
}
