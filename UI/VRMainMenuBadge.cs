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
    /// Compact WorldSpace VR status banner floating above the Main Menu.
    /// Shows mod title, build version, author credit, active XR headset/Hz/render mode info,
    /// and a clickable GitHub update button when a newer stable release is detected.
    /// </summary>
    [DefaultExecutionOrder(18)]
    public class VRMainMenuBadge : MonoBehaviour
    {
        private const int BadgeSortingOrder = 2200;
        private const float CanvasWidth = 920f;
#if DEBUG
        private const float CanvasHeight = 196f;
#else
        private const float CanvasHeight = 166f;
#endif
        private const float BasePhysicalScale = 0.00080f;

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRMainMenuBadge? _instance;

        public static bool IsVisible => _instance != null && _instance._isVisible;
        public static Canvas? ActiveCanvas => _instance != null && _instance._isVisible ? _instance._canvas : null;
        public static RectTransform? ActiveRectTransform => _instance != null && _instance._isVisible ? _instance._rectTransform : null;
        public static GraphicRaycaster? ActiveRaycaster => _instance != null && _instance._isVisible ? _instance._raycaster : null;

        private static Sprite? s_PanelSprite;
        private static Sprite? s_WhiteSprite;
        private static Material? s_PanelMaterial;
        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");

        private static readonly Color ColBg = new Color(0.03f, 0.08f, 0.14f, 0.90f);
        private static readonly Color ColAccent = new Color(0.32f, 0.90f, 1.00f, 1f);
        private static readonly Color ColTextMain = new Color(0.94f, 0.98f, 1.00f, 1f);
        private static readonly Color ColTextDim = new Color(0.64f, 0.79f, 0.89f, 0.94f);
        private static readonly Color ColError = new Color(1.00f, 0.36f, 0.32f, 1f);
#if DEBUG
        private static readonly Color ColWarn = new Color(1.00f, 0.76f, 0.30f, 1f);
#endif
        private static readonly Color ColBtnUpdate = new Color(0.10f, 0.48f, 0.32f, 0.96f);
        private static readonly Color ColBtnUpdateHover = new Color(0.16f, 0.68f, 0.46f, 1.00f);
        private static readonly Color ColBtnPress = new Color(0.36f, 0.85f, 1.00f, 1.00f);

        private static readonly string[] s_Tips =
        {
            "TIP: Pull Trigger on your OTHER hand in any menu to hand off the laser pointer.",
            "TIP: Hold Grip + Trigger in inventory or storage to transfer an entire stack at once.",
            "TIP: Click Active Grip on food, water, or oxygen in inventory to consume it.",
            "TIP: Raise your offhand wrist to view oxygen, compass, Ti, objectives, and pinned recipes.",
            "TIP: Bring your other hand near the wrist watch to tap tabs or swipe Vitals / Terra.",
            "TIP: While building, hold Offhand Trigger + Right Stick Up/Down to adjust hologram distance.",
            "TIP: In the Nomad Rover, press Y for headlights, X to unflip, and A for Rover jetpack.",
            "TIP: Reopen Quick Setup or calibrate your height anytime from Options -> VR.",
            "SENTINEL CORP: Reminder — falling meteors are not collectible resources.",
            "SENTINEL CORP: Please refrain from deconstructing your own habitat while standing inside it."
        };

        private GameObject? _canvasGo;
        private Canvas? _canvas;
        private RectTransform? _rectTransform;
        private GraphicRaycaster? _raycaster;

        private TMP_Text? _runtimeInfoText;
        private TMP_Text? _statusText;
        private GameObject? _updateBtnGo;
        private TMP_Text? _updateBtnLabel;

        private TMP_FontAsset? _appliedFont;
        private Material? _fontMaterial;
        private float _nextFontAttemptTime;
        private float _nextRuntimeInfoPollTime;
        private bool _runtimeInfoResolved;
        private int _eyeResWidth;
        private int _eyeResHeight;
        private float _eyeRefreshHz;
        private bool _eyeResHooked;
        private string _currentTip = string.Empty;

        private bool _isVisible;
        private bool _hasAnchor;
        private Canvas? _hostMenuCanvas;
        private Vector3 _lastHostPos;
        private Quaternion _lastHostRot;
        private float _lastHostScaleY;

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

            DestroyStaticAssets();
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
            EnsureStaticAssets();
            BuildBadgeCanvas();
            VRUpdateChecker.OnStatusChanged += RefreshUpdateBanner;
            SceneManager.sceneLoaded += OnSceneLoaded;
            HookEyeResCapture();
            UpdateRuntimeInfoLine();
            RefreshUpdateBanner();
        }

        private void OnDestroy()
        {
            UnhookEyeResCapture();
            VRUpdateChecker.OnStatusChanged -= RefreshUpdateBanner;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            DestroyVisuals();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _hasAnchor = false;
                _hostMenuCanvas = null;
                _appliedFont = null;
                _currentTip = PickRandomTip();
                DestroyMat(ref _fontMaterial);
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
            DestroyMat(ref _fontMaterial);
            _appliedFont = null;
        }

        private static void DestroyStaticAssets()
        {
            DestroySpriteWithTexture(ref s_PanelSprite);
            DestroySpriteWithTexture(ref s_WhiteSprite);
            DestroyMat(ref s_PanelMaterial);
        }

        private static void DestroySpriteWithTexture(ref Sprite? sprite)
        {
            if (sprite == null) return;
            var tex = sprite.texture;
            Destroy(sprite);
            sprite = null;
            if (tex != null) Destroy(tex);
        }

        private static void DestroyMat(ref Material? mat)
        {
            if (mat == null) return;
            Destroy(mat);
            mat = null;
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
            {
                SetVisible(false);
                return;
            }

            bool shouldShow = VRUIManager.IsIntroScene &&
                              !VRCanvasHandler.IsVideoPlaying &&
                              !VRSetupWizard.IsOpen &&
                              VRCameraController.ActiveRig != null;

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

            SyncAnchor(cam);
        }

        private void SetVisible(bool visible)
        {
            _isVisible = visible;
            if (_canvasGo != null && _canvasGo.activeSelf != visible)
            {
                _canvasGo.SetActive(visible);
            }
        }

        private void SyncAnchor(Camera? cam)
        {
            if (_canvasGo == null)
                return;

            if (_hostMenuCanvas == null || !_hostMenuCanvas.gameObject.activeInHierarchy || !_hostMenuCanvas.enabled)
            {
                _hostMenuCanvas = FindMainMenuCanvas();
            }

            if (_hostMenuCanvas != null)
            {
                Transform ht = _hostMenuCanvas.transform;
                float scaleY = ht.lossyScale.y;
                if (!_hasAnchor ||
                    (ht.position - _lastHostPos).sqrMagnitude > 0.0004f ||
                    Quaternion.Angle(ht.rotation, _lastHostRot) > 0.5f ||
                    Mathf.Abs(scaleY - _lastHostScaleY) > 0.00002f)
                {
                    _lastHostPos = ht.position;
                    _lastHostRot = ht.rotation;
                    _lastHostScaleY = scaleY;

                    RectTransform? hostRt = _hostMenuCanvas.GetComponent<RectTransform>();
                    float halfH = hostRt != null ? (hostRt.rect.height * 0.5f * scaleY) : 0.54f;

                    Vector3 pos = ht.position + ht.up * (halfH + 0.14f) - ht.forward * 0.04f;
                    Quaternion rot = ht.rotation * Quaternion.Euler(10f, 0f, 0f);
                    float dist = cam != null ? Vector3.Distance(cam.transform.position, pos) : VRConfig.MenuDistance.Value;
                    float scaleFactor = Mathf.Clamp(dist / 1.8f, 0.70f, 1.30f);

                    _canvasGo.transform.SetPositionAndRotation(pos, rot);
                    _canvasGo.transform.localScale = Vector3.one * (BasePhysicalScale * scaleFactor);
                    _hasAnchor = true;
                }
            }
            else if (!_hasAnchor && cam != null)
            {
                Vector3 fwd = cam.transform.forward;
                Vector3 planar = new Vector3(fwd.x, 0f, fwd.z);
                if (planar.sqrMagnitude < 0.01f) planar = Vector3.forward;
                planar.Normalize();

                float dist = VRConfig.MenuDistance.Value;
                Vector3 pos = cam.transform.position + planar * dist + Vector3.up * 0.64f;
                Quaternion rot = Quaternion.LookRotation(planar, Vector3.up) * Quaternion.Euler(10f, 0f, 0f);
                float scaleFactor = Mathf.Clamp(dist / 1.8f, 0.70f, 1.30f);

                _canvasGo.transform.SetPositionAndRotation(pos, rot);
                _canvasGo.transform.localScale = Vector3.one * (BasePhysicalScale * scaleFactor);
                _hasAnchor = true;
            }
        }

        private static Canvas? FindMainMenuCanvas()
        {
            var handlers = VRUIManager.Handlers;
            for (int i = 0; i < handlers.Count; i++)
            {
                var h = handlers[i];
                if (h == null || h.Canvas == null || h.IsScreenOverlay || h.IsTooltipCanvas || h.IsHud)
                    continue;
                if (h.Canvas.gameObject.activeInHierarchy && h.Canvas.enabled)
                    return h.Canvas;
            }
            return null;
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

        private static string PickRandomTip()
        {
            return s_Tips[UnityEngine.Random.Range(0, s_Tips.Length)];
        }

        private void RefreshUpdateBanner()
        {
            if (_statusText == null || _updateBtnGo == null || _updateBtnLabel == null)
                return;

            // Priority 1: Broken/incomplete mod installation warning
            string? assetError = GetAssetInstallError();
            if (assetError != null)
            {
                _updateBtnGo.SetActive(false);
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
                _updateBtnLabel.text = $"NEW VERSION: v{VRUpdateChecker.LatestVersion}  —  OPEN GITHUB";
                return;
            }

            // Priority 3: All good -> random VR tip
            _updateBtnGo.SetActive(false);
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

        private void TryApplyGameFont()
        {
            if (_canvasGo == null)
                return;

            TMP_FontAsset? targetFont = TMP_Settings.defaultFontAsset;
            if (targetFont == null)
            {
                var handlers = VRUIManager.Handlers;
                for (int i = 0; i < handlers.Count; i++)
                {
                    var h = handlers[i];
                    if (h == null || h.Canvas == null) continue;
                    var sample = h.Canvas.GetComponentInChildren<TMP_Text>(true);
                    if (sample != null && sample.font != null)
                    {
                        targetFont = sample.font;
                        break;
                    }
                }
            }

            if (targetFont == null || (_appliedFont == targetFont && _fontMaterial != null))
                return;

            _appliedFont = targetFont;

            if (targetFont.material != null)
            {
                DestroyMat(ref _fontMaterial);
                _fontMaterial = new Material(targetFont.material) { hideFlags = HideFlags.HideAndDontSave };
                _fontMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                // Strictly above badge panel (4030) and strictly below virtual keyboard (4040) & cursor (4100)
                _fontMaterial.renderQueue = 4035;
            }

            var texts = _canvasGo.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t == null) continue;
                t.font = targetFont;
                if (_fontMaterial != null)
                {
                    t.fontSharedMaterial = _fontMaterial;
                }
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

            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer < 0) uiLayer = 5;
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

            var bg = CreateImage(_canvasGo.transform, "BG", s_PanelSprite, ColBg, raycastTarget: true);
            StretchFill(bg.rectTransform);

            // Row 1: Mod Name + Version + [DEBUG] (left) & Author (right)
#if DEBUG
            string titleStr = $"THE PLANET VRAFTER  v{MyPluginInfo.PLUGIN_VERSION}  [DEBUG]";
#else
            string titleStr = $"THE PLANET VRAFTER  v{MyPluginInfo.PLUGIN_VERSION}";
#endif
            var titleTxt = CreateText(
                _canvasGo.transform,
                "Title",
                titleStr,
                30f,
                TextAlignmentOptions.Left,
                ColAccent);
            SetTopLeftBox(titleTxt.rectTransform, 24f, 14f, 610f, 38f);

            var authorTxt = CreateText(
                _canvasGo.transform,
                "Author",
                "by GetTheNya",
                22f,
                TextAlignmentOptions.Right,
                ColTextMain);
            SetTopLeftBox(authorTxt.rectTransform, 630f, 18f, 266f, 34f);

            // Row 2: Build flavor | Eye resolution @ Hz | OpenXR runtime
            _runtimeInfoText = CreateText(
                _canvasGo.transform,
                "RuntimeInfo",
                string.Empty,
                20f,
                TextAlignmentOptions.Left,
                ColTextDim);
            SetTopLeftBox(_runtimeInfoText.rectTransform, 24f, 56f, CanvasWidth - 48f, 28f);

#if DEBUG
            var debugWarnTxt = CreateText(
                _canvasGo.transform,
                "DebugWarning",
                "DEBUG BUILD: For testing only — hope you know what you're doing!",
                18f,
                TextAlignmentOptions.Left,
                ColWarn);
            SetTopLeftBox(debugWarnTxt.rectTransform, 24f, 86f, CanvasWidth - 48f, 26f);
            const float bottomY = 124f;
#else
            const float bottomY = 98f;
#endif

            // Row 3: Asset install error / Update button / Random VR tip
            _statusText = CreateText(
                _canvasGo.transform,
                "BottomStatus",
                string.Empty,
                20f,
                TextAlignmentOptions.Left,
                ColTextDim);
            SetTopLeftBox(_statusText.rectTransform, 24f, bottomY + 2f, CanvasWidth - 48f, 50f);
            _statusText.textWrappingMode = TextWrappingModes.Normal;
            _statusText.enableAutoSizing = true;
            _statusText.fontSizeMin = 15f;
            _statusText.fontSizeMax = 20f;

            var btnImg = CreateImage(_canvasGo.transform, "BtnUpdate", s_PanelSprite, ColBtnUpdate, raycastTarget: true);
            SetTopLeftBox(btnImg.rectTransform, 24f, bottomY, CanvasWidth - 48f, 52f);
            _updateBtnGo = btnImg.gameObject;

            _updateBtnLabel = CreateText(btnImg.transform, "Label", string.Empty, 23f, TextAlignmentOptions.Center, ColTextMain);
            StretchFill(_updateBtnLabel.rectTransform, 8f, 4f, 8f, 4f);

            var btn = btnImg.gameObject.AddComponent<VRSetupButton>();
            btn.Initialize(btnImg, ColBtnUpdate, ColBtnUpdateHover, ColBtnPress, ColBtnUpdate, OnOpenUpdateClicked);
            _updateBtnGo.SetActive(false);

            VRGameContext.SetLayerRecursively(_canvasGo, uiLayer);
            _canvasGo.SetActive(false);
        }

        private static Image CreateImage(Transform parent, string name, Sprite? sprite, Color color, bool raycastTarget)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = raycastTarget;
            if (s_PanelMaterial != null) img.material = s_PanelMaterial;
            return img;
        }

        private static TMP_Text CreateText(Transform parent, string name, string text, float size, TextAlignmentOptions align, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.alignment = align;
            tmp.color = color;
            tmp.raycastTarget = false;
            tmp.richText = false;
            return tmp;
        }

        private static void StretchFill(RectTransform rt, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private static void SetTopLeftBox(RectTransform rt, float left, float top, float width, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(left, -top);
            rt.sizeDelta = new Vector2(width, height);
        }

        private static void EnsureStaticAssets()
        {
            if (s_WhiteSprite == null)
            {
                var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                var px = new Color[16];
                for (int i = 0; i < 16; i++) px[i] = Color.white;
                tex.SetPixels(px);
                tex.Apply(false, false);
                s_WhiteSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
                s_WhiteSprite.hideFlags = HideFlags.HideAndDontSave;
            }

            if (s_PanelSprite == null)
            {
                const int sz = 64;
                var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                for (int y = 0; y < sz; y++)
                {
                    for (int x = 0; x < sz; x++)
                    {
                        bool border = x < 2 || x >= sz - 2 || y < 2 || y >= sz - 2;
                        tex.SetPixel(x, y, border ? new Color(0.32f, 0.85f, 1f, 1f) : Color.white);
                    }
                }
                tex.Apply(false, false);
                s_PanelSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(4, 4, 4, 4));
                s_PanelSprite.hideFlags = HideFlags.HideAndDontSave;
            }

            if (s_PanelMaterial == null)
            {
                Shader? uiShader = VRShaderFixup.FindShader("UI/Default", "Sprites/Default");
                if (uiShader != null)
                {
                    s_PanelMaterial = new Material(uiShader)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        renderQueue = 4030
                    };
                    s_PanelMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                }
            }
        }
    }
}
