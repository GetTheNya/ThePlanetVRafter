using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Converts flat ScreenSpaceOverlay fades and fullscreen transitions into native 360-degree VR effects:
    /// - PlayerStatus Dying overlay (BaseStack/UI/CanvasPlayerView/Dying) -> top-most 360-degree tint/blackout sphere (queue 4300)
    /// - BlackScreen (sleep, teleporter, ending) -> 360-degree backdrop sphere (queue 4100) + logos/ending text at 4150
    /// - IntroVideoPlayer (Video + CanvasBlack) -> 360-degree cinema void, smooth video dissolve on post-roll, 360-degree 5s fade-in
    /// - CanvasLoading -> 360-degree orbital starfield loading room with holographic terraforming planet and VR tips
    /// </summary>
    [DefaultExecutionOrder(45)]
    public class VRScreenFadeController : MonoBehaviour
    {
        private const int StarfieldQueue = 4120;
        private const int LoadingHoloQueue = 4140;
        private const int OverlayContentQueue = 4150;
        private const int OverlayCanvasSortingOrder = 32150; // Above VRComfortBackdrop360 (32100), below VRComfortBlackout (32400)
        private const float LoadingWidgetDistance = 2.15f;
        private const float IntroVideoFadeOutSeconds = 0.55f;

        private static readonly Color LoadingVoidColor = new Color(0.012f, 0.022f, 0.048f, 1f);
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int UnityGuiZTestId = Shader.PropertyToID("unity_GUIZTestMode");

        private static string FormatLoadingTip(int index)
        {
            if (index == 1 && VRManager.IsSteamVrRuntime)
            {
                return VRInputMarkup.Format("SteamVR: hold {vr:btn_b} or tap the Menu icon on your {vr:watch} wrist watch to open the Pause Menu.");
            }

            return VRInputMarkup.Format(VrLoadingTips[index]);
        }

        private static readonly string[] VrLoadingTips =
        {
            "Raise your {vr:off_ctrl} wrist {vr:watch} and look at the dial to open the holographic HUD.",
            "Hold {vr:btn_b} or tap the Menu icon on your wrist watch {vr:watch} to open the Pause Menu — tap tabs, Map, or swipe pages.",
            "Bring your multitool hand close to the wrist watch {vr:watch} to auto-holster the tool.",
            "Adjust Seated/Standing height, comfort vignette, or handedness in Options -> VR.",
            "Hold {vr:off_grip} to arc-teleport across terrain and bases.",
            "Point with your index finger and pull {vr:dom_trigger} to interact with menus, lockers, and terminals."
        };

        private static readonly FieldInfo? DyingOverlayField =
            typeof(PlayerStatus).GetField("_dyingOveraly", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo? LoadingImageGoField =
            typeof(CanvasLoading).GetField("LoadingImageGo", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo? LoadingCanvasField =
            typeof(CanvasLoading).GetField("canvas", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo? IntroBgField =
            typeof(IntroVideoPlayer).GetField("_background", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo? IntroVideoTexField =
            typeof(IntroVideoPlayer).GetField("_videoTexture", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo? IntroPlayerField =
            typeof(IntroVideoPlayer).GetField("_player", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRScreenFadeController? _instance;

        // Cached game references
        private Image? _dyingImage;
        private Canvas? _dyingCanvas;
        private PlayerMainController? _dyingBoundPlayer;
        private BlackScreen? _blackScreen;
        private Image? _blackScreenBg;
        private IntroVideoPlayer? _introVideo;
        private Image? _introBlackBg;
        private Canvas? _introBlackCanvas;
        private GameObject? _introVideoTexGo;
        private RawImage? _introVideoRawImg;
        private VideoPlayer? _introVideoPlayer;
        private float _introPostRollTimer;
        private bool _introWasPlaying;

        private float _nextSceneScanTime;
        private readonly HashSet<int> _boostedRenderers = new HashSet<int>();
        private readonly List<Material> _boostedMaterials = new List<Material>(8);
        private readonly List<Canvas> _sceneLoadingCanvases = new List<Canvas>(4);

        // 360-degree VR Loading Room objects
        private GameObject? _loadingRoomRoot;
        private Transform? _starfieldTransform;
        private Material? _starfieldMat;
        private Mesh? _starfieldMesh;
        private Transform? _widgetAnchor;
        private Transform? _planetCore;
        private Mesh? _planetMesh;
        private Transform? _ringOuter;
        private Mesh? _ringOuterMesh;
        private Transform? _ringInner;
        private Mesh? _ringInnerMesh;
        private Transform? _orbitDot;
        private Mesh? _satMesh;
        private Material? _planetMat;
        private Material? _ringCyanMat;
        private Material? _ringAmberMat;
        private Material? _panelUiMat;
        private Canvas? _loadingStatusCanvas;
        private CanvasGroup? _loadingPanelGroup;
        private TMP_Text? _loadingStatusText;
        private TMP_Text? _loadingTipText;
        private RectTransform? _shimmerBarRt;
        private TMP_FontAsset? _loadingFont;
        private bool _wasLoadingVisible;
        private int _tipIndex;
        private float _loadingAnchorYaw;

        public static bool IsIntroSequenceActive =>
            _instance != null && _instance._introVideo != null && _instance._introVideo.gameObject.activeInHierarchy;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRScreenFadeController");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRScreenFadeController>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRScreenFadeController] Initialized 360-degree VR screen fade & loading room controller.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.CleanupLoadingRoom();
                VRComfortOverlay.SetBackdropFade(Color.clear);
                VRComfortOverlay.SetTopFade(Color.clear);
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
            SceneManager.sceneLoaded += OnSceneLoaded;
            Application.onBeforeRender += OnBeforeRender;
            BuildLoadingRoom();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            Application.onBeforeRender -= OnBeforeRender;
            CleanupLoadingRoom();
        }

        private void OnBeforeRender()
        {
            if (_loadingRoomRoot == null || !_loadingRoomRoot.activeSelf)
                return;

            var activeCam = VRGameContext.GetActiveCamera();
            if (activeCam != null)
            {
                _loadingRoomRoot.transform.position = activeCam.transform.position;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _dyingImage = null;
                _dyingCanvas = null;
                _dyingBoundPlayer = null;
                _blackScreen = null;
                _blackScreenBg = null;
                _introVideo = null;
                _introBlackBg = null;
                _introBlackCanvas = null;
                _introVideoTexGo = null;
                _introVideoRawImg = null;
                _introVideoPlayer = null;
                _introWasPlaying = false;
                _introPostRollTimer = 0f;
                _nextSceneScanTime = 0f;
                _sceneLoadingCanvases.Clear();
                CleanupBoostedMaterials();
            }
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            if (Time.unscaledTime >= _nextSceneScanTime)
            {
                _nextSceneScanTime = Time.unscaledTime + 0.35f;
                ScanSceneReferences();
            }

            // 1. Top-most 360-degree fade: PlayerStatus Dying overlay (BaseStack/UI/CanvasPlayerView/Dying)
            Color topFade = EvaluateDyingOverlay();
            VRComfortOverlay.SetTopFade(topFade);

            // 2. Scene 360-degree backdrop fade: combine CanvasLoading, BlackScreen, and IntroVideo
            Color backdrop = Color.clear;

            float loadingAlpha = EvaluateLoadingOverlay();
            if (loadingAlpha > 0.002f)
            {
                backdrop = new Color(LoadingVoidColor.r, LoadingVoidColor.g, LoadingVoidColor.b, loadingAlpha);
            }

            Color blackScreenCol = EvaluateBlackScreenOverlay();
            if (blackScreenCol.a > backdrop.a)
            {
                backdrop = blackScreenCol;
            }

            Color introCol = EvaluateIntroVideoOverlay();
            if (introCol.a > backdrop.a)
            {
                backdrop = introCol;
            }

            VRComfortOverlay.SetBackdropFade(backdrop);
            UpdateLoadingRoom(loadingAlpha);
        }

        // =====================================================================
        // SCENE REFERENCE DISCOVERY
        // =====================================================================

        private void ScanSceneReferences()
        {
            // Dying overlay lives under BaseStack/UI/CanvasPlayerView/Dying and is cached on PlayerStatus._dyingOveraly
            var player = VRGameContext.GetActivePlayer();
            if (player != null && (player != _dyingBoundPlayer || _dyingImage == null))
            {
                _dyingBoundPlayer = player;
                var status = player.GetPlayerStatus();
                _dyingImage = status != null ? DyingOverlayField?.GetValue(status) as Image : null;

                if (_dyingImage == null)
                {
                    var baseStack = GameObject.Find("BaseStack");
                    var dyingTr = baseStack != null ? baseStack.transform.Find("UI/CanvasPlayerView/Dying") : null;
                    _dyingImage = dyingTr != null ? dyingTr.GetComponent<Image>() : null;
                }

                _dyingCanvas = _dyingImage != null ? _dyingImage.GetComponentInParent<Canvas>(true) : null;
            }

            // BlackScreen (Sleep / Teleporter / Ending)
            if (_blackScreen == null)
            {
                _blackScreen = FindFirstObjectByType<BlackScreen>(FindObjectsInactive.Include);
                if (_blackScreen != null)
                {
                    var bgTr = _blackScreen.transform.Find("Background");
                    _blackScreenBg = bgTr != null ? bgTr.GetComponent<Image>() : null;
                }
            }

            // IntroVideoPlayer (new game cinematic + 5s CanvasBlack wake-up fade)
            if (_introVideo == null)
            {
                _introVideo = FindFirstObjectByType<IntroVideoPlayer>(FindObjectsInactive.Include);
                if (_introVideo != null)
                {
                    _introBlackBg = IntroBgField?.GetValue(_introVideo) as Image;
                    _introBlackCanvas = _introBlackBg != null ? _introBlackBg.GetComponentInParent<Canvas>(true) : null;
                    _introVideoTexGo = IntroVideoTexField?.GetValue(_introVideo) as GameObject;
                    _introVideoRawImg = _introVideoTexGo != null ? _introVideoTexGo.GetComponent<RawImage>() : null;
                    _introVideoPlayer = IntroPlayerField?.GetValue(_introVideo) as VideoPlayer;
                }
            }

            // Cache any scene-local CanvasLoading canvases (e.g., Intro/Canvases/CanvasLoading) so they never draw flat on desktop mirror
            _sceneLoadingCanvases.Clear();
            var allCanvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < allCanvases.Length; i++)
            {
                var c = allCanvases[i];
                if (c != null && c.gameObject.name.IndexOf("CanvasLoading", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _sceneLoadingCanvases.Add(c);
                }
            }
        }

        // =====================================================================
        // 1. DYING OVERLAY (360-DEGREE TOP FADE)
        // =====================================================================

        private Color EvaluateDyingOverlay()
        {
            if (_dyingImage == null)
                return Color.clear;

            // Suppress flat CanvasPlayerView rendering while PlayerStatus.Update() continues animating _dyingImage.color
            if (_dyingCanvas != null && _dyingCanvas.enabled)
                _dyingCanvas.enabled = false;
            if (_dyingImage.enabled)
                _dyingImage.enabled = false;

            Color c = _dyingImage.color;
            c.a = Mathf.Clamp01(c.a);
            return c.a > 0.002f ? c : Color.clear;
        }

        // =====================================================================
        // 2. BLACKSCREEN OVERLAY (360-DEGREE BACKDROP + LOGOS / ENDING TEXT AT 4150)
        // =====================================================================

        private Color EvaluateBlackScreenOverlay()
        {
            if (_blackScreen == null || !_blackScreen.gameObject.activeInHierarchy)
                return Color.clear;

            if (_blackScreenBg != null && _blackScreenBg.enabled)
                _blackScreenBg.enabled = false;

            // Boost foreground graphics (LogoPlanetCrafter, LogoMiju, EndingText) above the 4100/32100 backdrop
            BoostCanvasSortingOrder(_blackScreen.gameObject);
            BoostOverlayGraphics(_blackScreen.transform, skip: _blackScreenBg);

            if (_blackScreenBg == null)
                return Color.clear;

            Color c = _blackScreenBg.color;
            c.a = Mathf.Clamp01(c.a);
            return c.a > 0.002f ? c : Color.clear;
        }

        // =====================================================================
        // 3. INTRO VIDEO + 5s CANVASBLACK FADE (SEAMLESS 360-DEGREE TRANSITION)
        // =====================================================================

        private Color EvaluateIntroVideoOverlay()
        {
            if (_introVideo == null)
                return Color.clear;

            // Suppress flat CanvasBlack rendering while still reading _introBlackBg.color.a
            if (_introBlackCanvas != null && _introBlackCanvas.enabled)
                _introBlackCanvas.enabled = false;

            bool isPlaying = _introVideoPlayer != null && _introVideoPlayer.isPlaying;
            bool videoGoActive = _introVideoTexGo != null && _introVideoTexGo.activeInHierarchy;

            if (isPlaying)
            {
                _introWasPlaying = true;
                _introPostRollTimer = 0f;
                BoostCanvasSortingOrder(_introVideo.gameObject);
                if (_introVideoRawImg != null)
                {
                    BoostSingleGraphic(_introVideoRawImg);
                    if (_introVideoRawImg.color.a < 0.999f)
                        _introVideoRawImg.color = Color.white;
                }
                // VRCameraController._inCinemaMode already clears Camera.main to solid black while video plays;
                // keep the 360-degree backdrop sphere off during playback so it cannot occlude the video Canvas.
                return VRCanvasHandler.IsVideoPlaying ? Color.clear : Color.black;
            }

            // During StartSequence's 1.5s post-roll before _videoTexture turns off:
            // keep 360-degree void solid black and smoothly dissolve the floating video frame to black.
            if (videoGoActive && _introWasPlaying)
            {
                _introPostRollTimer += Time.unscaledDeltaTime;
                BoostCanvasSortingOrder(_introVideo.gameObject);
                if (_introVideoRawImg != null)
                {
                    BoostSingleGraphic(_introVideoRawImg);
                    float a = 1f - Mathf.Clamp01(_introPostRollTimer / IntroVideoFadeOutSeconds);
                    _introVideoRawImg.color = new Color(1f, 1f, 1f, a);
                }
                return Color.black;
            }

            // During StartSequence's 5s CanvasBlack fade-out: mirror _background.color.a onto 360-degree backdrop
            if (_introBlackBg != null && _introBlackBg.gameObject.activeInHierarchy)
            {
                Color c = _introBlackBg.color;
                c.a = Mathf.Clamp01(c.a);
                return c.a > 0.002f ? c : Color.clear;
            }

            return Color.clear;
        }

        // =====================================================================
        // 4. CANVASLOADING -> 360-DEGREE VR ORBITAL LOADING ROOM
        // =====================================================================

        private float EvaluateLoadingOverlay()
        {
            // Disable all scene-local ScreenSpaceOverlay CanvasLoading canvases (e.g. Intro/Canvases/CanvasLoading)
            for (int i = 0; i < _sceneLoadingCanvases.Count; i++)
            {
                var c = _sceneLoadingCanvases[i];
                if (c != null && c.enabled)
                    c.enabled = false;
            }

            var loading = CanvasLoading.Instance;
            if (loading == null)
                return 0f;

            var loadingCanvas = LoadingCanvasField?.GetValue(loading) as Canvas;
            var loadingImageGo = LoadingImageGoField?.GetValue(loading) as GameObject;

            // Suppress vanilla flat CanvasLoading rendering while preserving LoadingImageGo.activeInHierarchy & CanvasGroup.alpha
            if (loadingCanvas != null && loadingCanvas.enabled)
                loadingCanvas.enabled = false;

            if (loadingImageGo != null)
            {
                var bgImg = loadingImageGo.GetComponent<Image>();
                if (bgImg != null && bgImg.enabled)
                    bgImg.enabled = false;
            }
            if (loading.Text != null && loading.Text.enabled)
            {
                loading.Text.enabled = false;
            }

            bool isShown = loadingImageGo != null && loadingImageGo.activeInHierarchy;
            if (!isShown)
                return 0f;

            float alpha = loading.CanvasGroup != null ? Mathf.Clamp01(loading.CanvasGroup.alpha) : 1f;
            return alpha;
        }

        private void UpdateLoadingRoom(float alpha)
        {
            if (_loadingRoomRoot == null)
                return;

            bool visible = alpha > 0.002f;
            if (visible && !_wasLoadingVisible)
            {
                // Fresh load started: pick next VR tip and orient widget comfortably on current horizon
                _tipIndex = (_tipIndex + 1) % VrLoadingTips.Length;
                if (_loadingTipText != null)
                    _loadingTipText.text = FormatLoadingTip(_tipIndex);

                var cam = VRGameContext.GetActiveCamera();
                if (cam != null)
                {
                    Vector3 fwd = cam.transform.forward;
                    fwd.y = 0f;
                    _loadingAnchorYaw = fwd.sqrMagnitude > 0.001f
                        ? Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg
                        : 0f;
                }
            }
            _wasLoadingVisible = visible;

            if (_loadingRoomRoot.activeSelf != visible)
                _loadingRoomRoot.SetActive(visible);

            if (!visible)
                return;

            var activeCam = VRGameContext.GetActiveCamera();
            if (activeCam == null)
                return;

            if (_loadingStatusCanvas != null && _loadingStatusCanvas.worldCamera != activeCam)
                _loadingStatusCanvas.worldCamera = activeCam;

            // Follow camera position only (360-degree world-locked starfield — zero motion sickness)
            _loadingRoomRoot.transform.position = activeCam.transform.position;

            // Gently re-center horizontal yaw only if user turns > 65 deg away from the loading widget
            Vector3 camFlat = activeCam.transform.forward;
            camFlat.y = 0f;
            if (camFlat.sqrMagnitude > 0.001f)
            {
                float camYaw = Mathf.Atan2(camFlat.x, camFlat.z) * Mathf.Rad2Deg;
                float delta = Mathf.DeltaAngle(_loadingAnchorYaw, camYaw);
                if (Mathf.Abs(delta) > 65f)
                {
                    _loadingAnchorYaw = Mathf.MoveTowardsAngle(_loadingAnchorYaw, camYaw, Time.unscaledDeltaTime * 90f);
                }
            }

            if (_widgetAnchor != null)
            {
                Quaternion yawRot = Quaternion.Euler(0f, _loadingAnchorYaw, 0f);
                _widgetAnchor.localPosition = yawRot * new Vector3(0f, -0.05f, LoadingWidgetDistance);
                _widgetAnchor.localRotation = yawRot;
            }

            float dt = Time.unscaledDeltaTime;
            float t = Time.unscaledTime;

            // Animate 360-degree stars & orbital terraforming planet
            if (_starfieldTransform != null)
                _starfieldTransform.Rotate(0f, 1.1f * dt, 0.25f * dt, Space.Self);
            if (_planetCore != null)
                _planetCore.Rotate(0f, 18f * dt, 0f, Space.Self);
            if (_ringOuter != null)
                _ringOuter.Rotate(0f, 34f * dt, 0f, Space.Self);
            if (_ringInner != null)
                _ringInner.Rotate(0f, -48f * dt, 0f, Space.Self);
            if (_orbitDot != null)
            {
                float ang = t * 1.9f;
                _orbitDot.localPosition = new Vector3(Mathf.Cos(ang) * 0.24f, 0f, Mathf.Sin(ang) * 0.24f);
            }

            // Shimmer bar sweep
            if (_shimmerBarRt != null)
            {
                float u = Mathf.PingPong(t * 0.85f, 1f);
                float smooth = u * u * (3f - 2f * u);
                _shimmerBarRt.anchoredPosition = new Vector2(Mathf.Lerp(-155f, 155f, smooth), 0f);
            }

            // Sync localized loading text & font
            TryApplyLoadingFont();
            if (_loadingStatusText != null)
            {
                string status = CanvasLoading.Instance != null && CanvasLoading.Instance.Text != null &&
                                !string.IsNullOrWhiteSpace(CanvasLoading.Instance.Text.text)
                    ? CanvasLoading.Instance.Text.text
                    : "Loading...";
                if (_loadingStatusText.text != status)
                    _loadingStatusText.text = status;
            }

            // Smooth alpha fade across stars, planet hologram, and status text
            SetMatAlpha(_starfieldMat, 0.85f * alpha);
            SetMatAlpha(_planetMat, 0.92f * alpha);
            SetMatAlpha(_ringCyanMat, 0.88f * alpha);
            SetMatAlpha(_ringAmberMat, 0.82f * alpha);
            if (_loadingPanelGroup != null)
                _loadingPanelGroup.alpha = alpha;
        }

        private void BuildLoadingRoom()
        {
            Shader? uiShader = VRShaderFixup.FindShader("UI/Default", "Sprites/Default");
            if (uiShader == null)
                return;

            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer < 0) uiLayer = 5;

            _loadingRoomRoot = new GameObject("VRLoadingRoom360");
            DontDestroyOnLoad(_loadingRoomRoot);

            // 1. 360-degree Procedural Starfield Dome
            var starGo = new GameObject("StarfieldDome");
            starGo.transform.SetParent(_loadingRoomRoot.transform, false);
            _starfieldTransform = starGo.transform;
            _starfieldMesh = BuildStarfieldMesh(starCount: 260, minRadius: 5.5f, maxRadius: 8.5f);
            starGo.AddComponent<MeshFilter>().sharedMesh = _starfieldMesh;
            var starMr = starGo.AddComponent<MeshRenderer>();
            _starfieldMat = CreateOverlayMat(uiShader, new Color(0.82f, 0.92f, 1f, 0.85f), StarfieldQueue);
            starMr.sharedMaterial = _starfieldMat;
            starMr.shadowCastingMode = ShadowCastingMode.Off;
            starMr.receiveShadows = false;
            starMr.sortingOrder = 32120;

            // 2. Floating Holographic Planet Widget Anchor
            var anchorGo = new GameObject("WidgetAnchor");
            anchorGo.transform.SetParent(_loadingRoomRoot.transform, false);
            _widgetAnchor = anchorGo.transform;

            var planetRoot = new GameObject("HoloPlanet");
            planetRoot.transform.SetParent(_widgetAnchor, false);
            planetRoot.transform.localPosition = new Vector3(0f, 0.20f, 0f);

            // Stylized terraforming planet core (faceted low-poly sphere with vertex gradient)
            var coreGo = new GameObject("PlanetCore");
            coreGo.transform.SetParent(planetRoot.transform, false);
            _planetCore = coreGo.transform;
            _planetMesh = BuildPlanetCoreMesh(radius: 0.125f, lonSegments: 16, latSegments: 10);
            coreGo.AddComponent<MeshFilter>().sharedMesh = _planetMesh;
            var coreMr = coreGo.AddComponent<MeshRenderer>();
            _planetMat = CreateOverlayMat(uiShader, new Color(1f, 1f, 1f, 0.92f), LoadingHoloQueue);
            coreMr.sharedMaterial = _planetMat;
            coreMr.shadowCastingMode = ShadowCastingMode.Off;
            coreMr.receiveShadows = false;
            coreMr.sortingOrder = 32140;

            // Outer tilted cyan orbital ring + orbiting satellite beacon
            _ringCyanMat = CreateOverlayMat(uiShader, new Color(0.28f, 0.90f, 1f, 0.88f), LoadingHoloQueue + 1);
            var ringOuterGo = CreateOrbitRing("RingOuter", planetRoot.transform, radius: 0.24f, halfWidth: 0.0045f, _ringCyanMat, 32141, out _ringOuterMesh);
            ringOuterGo.transform.localRotation = Quaternion.Euler(22f, 0f, -14f);
            _ringOuter = ringOuterGo.transform;

            var satGo = new GameObject("OrbitSatellite");
            satGo.transform.SetParent(_ringOuter, false);
            _satMesh = BuildPlanetCoreMesh(radius: 0.015f, lonSegments: 8, latSegments: 6);
            satGo.AddComponent<MeshFilter>().sharedMesh = _satMesh;
            var satMr = satGo.AddComponent<MeshRenderer>();
            satMr.sharedMaterial = _ringCyanMat;
            satMr.shadowCastingMode = ShadowCastingMode.Off;
            satMr.receiveShadows = false;
            satMr.sortingOrder = 32142;
            _orbitDot = satGo.transform;

            // Inner counter-rotating amber ring
            _ringAmberMat = CreateOverlayMat(uiShader, new Color(1f, 0.68f, 0.30f, 0.82f), LoadingHoloQueue + 2);
            var ringInnerGo = CreateOrbitRing("RingInner", planetRoot.transform, radius: 0.185f, halfWidth: 0.003f, _ringAmberMat, 32143, out _ringInnerMesh);
            ringInnerGo.transform.localRotation = Quaternion.Euler(-30f, 0f, 24f);
            _ringInner = ringInnerGo.transform;

            // 3. WorldSpace Status & Tip Panel underneath the planet
            var canvasGo = new GameObject("LoadingStatusCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            canvasGo.transform.SetParent(_widgetAnchor, false);
            canvasGo.transform.localPosition = new Vector3(0f, -0.22f, 0f);
            canvasGo.transform.localScale = Vector3.one * 0.0012f;

            _loadingStatusCanvas = canvasGo.GetComponent<Canvas>();
            _loadingStatusCanvas.renderMode = RenderMode.WorldSpace;
            _loadingStatusCanvas.overrideSorting = true;
            _loadingStatusCanvas.sortingOrder = 32150;
            canvasGo.GetComponent<RectTransform>().sizeDelta = new Vector2(720f, 260f);
            _loadingPanelGroup = canvasGo.GetComponent<CanvasGroup>();

            _panelUiMat = CreateOverlayMat(uiShader, Color.white, OverlayContentQueue);

            CreatePanelText(canvasGo.transform, "Brand", "THE PLANET VRAFTER", 20f,
                new Color(0.32f, 0.90f, 1f, 0.88f), new Vector2(0f, 88f), new Vector2(680f, 34f));

            _loadingStatusText = CreatePanelText(canvasGo.transform, "Status", "Loading...", 38f,
                new Color(0.95f, 0.98f, 1f, 1f), new Vector2(0f, 34f), new Vector2(680f, 54f));

            // Progress shimmer track
            var trackGo = new GameObject("ShimmerTrack", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            trackGo.transform.SetParent(canvasGo.transform, false);
            var trackRt = trackGo.GetComponent<RectTransform>();
            trackRt.anchoredPosition = new Vector2(0f, -14f);
            trackRt.sizeDelta = new Vector2(400f, 5f);
            var trackImg = trackGo.GetComponent<Image>();
            trackImg.color = new Color(0.22f, 0.55f, 0.72f, 0.35f);
            trackImg.material = _panelUiMat;
            trackImg.raycastTarget = false;

            var barGo = new GameObject("ShimmerBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            barGo.transform.SetParent(trackGo.transform, false);
            _shimmerBarRt = barGo.GetComponent<RectTransform>();
            _shimmerBarRt.anchoredPosition = Vector2.zero;
            _shimmerBarRt.sizeDelta = new Vector2(90f, 5f);
            var barImg = barGo.GetComponent<Image>();
            barImg.color = new Color(0.35f, 0.94f, 1f, 0.95f);
            barImg.material = _panelUiMat;
            barImg.raycastTarget = false;

            _loadingTipText = CreatePanelText(canvasGo.transform, "Tip", FormatLoadingTip(0), 24f,
                new Color(0.68f, 0.82f, 0.92f, 0.88f), new Vector2(0f, -74f), new Vector2(720f, 86f));
            _loadingTipText.lineSpacing = 10f;

            VRGameContext.SetLayerRecursively(_loadingRoomRoot, uiLayer);
            _loadingRoomRoot.SetActive(false);
        }

        private void TryApplyLoadingFont()
        {
            if (_loadingRoomRoot == null || _loadingFont != null)
                return;

            TMP_FontAsset? font = null;
            if (CanvasLoading.Instance != null && CanvasLoading.Instance.Text != null)
                font = CanvasLoading.Instance.Text.font;
            if (font == null)
                font = TMP_Settings.defaultFontAsset;
            if (font == null)
            {
                var hud = Managers.GetManager<BaseHudHandler>();
                if (hud != null && hud.textPositionDecoration != null)
                    font = hud.textPositionDecoration.font;
            }

            if (font == null)
                return;

            _loadingFont = font;
            TMP_SpriteAsset? iconAsset = VRControlIconAtlas.GetSpriteAssetForQueue(OverlayContentQueue, CompareFunction.Always);
            var texts = _loadingRoomRoot.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var tmp = texts[i];
                if (tmp == null) continue;
                tmp.font = font;
                var instMat = tmp.fontMaterial; // safe per-object instance
                if (instMat != null)
                {
                    instMat.renderQueue = OverlayContentQueue;
                    instMat.SetInt(UnityGuiZTestId, (int)CompareFunction.Always);
                }
                if (iconAsset != null)
                {
                    tmp.spriteAsset = iconAsset;
                }
            }
        }

        private void CleanupBoostedMaterials()
        {
            _boostedRenderers.Clear();
            for (int i = 0; i < _boostedMaterials.Count; i++)
            {
                if (_boostedMaterials[i] != null)
                    Destroy(_boostedMaterials[i]);
            }
            _boostedMaterials.Clear();
        }

        private void CleanupLoadingRoom()
        {
            CleanupBoostedMaterials();
            if (_loadingRoomRoot != null) { Destroy(_loadingRoomRoot); _loadingRoomRoot = null; }
            if (_starfieldMesh != null) { Destroy(_starfieldMesh); _starfieldMesh = null; }
            if (_planetMesh != null) { Destroy(_planetMesh); _planetMesh = null; }
            if (_ringOuterMesh != null) { Destroy(_ringOuterMesh); _ringOuterMesh = null; }
            if (_ringInnerMesh != null) { Destroy(_ringInnerMesh); _ringInnerMesh = null; }
            if (_satMesh != null) { Destroy(_satMesh); _satMesh = null; }
            if (_starfieldMat != null) { Destroy(_starfieldMat); _starfieldMat = null; }
            if (_planetMat != null) { Destroy(_planetMat); _planetMat = null; }
            if (_ringCyanMat != null) { Destroy(_ringCyanMat); _ringCyanMat = null; }
            if (_ringAmberMat != null) { Destroy(_ringAmberMat); _ringAmberMat = null; }
            if (_panelUiMat != null) { Destroy(_panelUiMat); _panelUiMat = null; }
        }

        // =====================================================================
        // OVERLAY RENDER-QUEUE BOOST HELPERS (ABOVE 4100 BACKDROP)
        // =====================================================================

        private static void BoostCanvasSortingOrder(GameObject root)
        {
            var canvas = root.GetComponentInParent<Canvas>(true);
            if (canvas != null)
            {
                canvas.overrideSorting = true;
                if (canvas.sortingOrder < OverlayCanvasSortingOrder)
                    canvas.sortingOrder = OverlayCanvasSortingOrder;
            }
        }

        private void BoostOverlayGraphics(Transform root, Graphic? skip)
        {
            var graphics = root.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                var g = graphics[i];
                if (g == null || g == skip) continue;
                BoostSingleGraphic(g);
            }
        }

        private void BoostSingleGraphic(Graphic g)
        {
            int id = g.GetInstanceID();
            if (_boostedRenderers.Contains(id))
                return;

            _boostedRenderers.Add(id);

            if (g is TMP_Text tmp)
            {
                var mat = tmp.fontMaterial;
                if (mat != null)
                {
                    mat.renderQueue = OverlayContentQueue;
                    mat.SetInt(UnityGuiZTestId, (int)CompareFunction.Always);
                }
                return;
            }

            var srcMat = g.materialForRendering;
            if (srcMat != null)
            {
                var mat = new Material(srcMat)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    renderQueue = OverlayContentQueue
                };
                mat.SetInt(UnityGuiZTestId, (int)CompareFunction.Always);
                g.material = mat;
                g.SetMaterialDirty();
                _boostedMaterials.Add(mat);
            }
        }

        // =====================================================================
        // PROCEDURAL MESH & UI BUILDERS
        // =====================================================================

        private static Material CreateOverlayMat(Shader shader, Color color, int queue)
        {
            var mat = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = queue,
                mainTexture = Texture2D.whiteTexture
            };
            mat.SetInt(UnityGuiZTestId, (int)CompareFunction.Always);
            mat.SetColor(ColorId, color);
            if (mat.HasProperty(BaseColorId))
                mat.SetColor(BaseColorId, color);
            return mat;
        }

        private static void SetMatAlpha(Material? mat, float alpha)
        {
            if (mat == null) return;
            Color c = mat.GetColor(ColorId);
            c.a = alpha;
            mat.SetColor(ColorId, c);
        }

        private static TMP_Text CreatePanelText(
            Transform parent, string name, string text, float fontSize, Color color, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = color;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            return tmp;
        }

        private static GameObject CreateOrbitRing(
            string name, Transform parent, float radius, float halfWidth, Material mat, int sortingOrder, out Mesh ringMesh)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            ringMesh = BuildRingMesh(radius, halfWidth, segments: 56);
            mf.sharedMesh = ringMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.sortingOrder = sortingOrder;
            return go;
        }

        private static Mesh BuildRingMesh(float radius, float halfWidth, int segments)
        {
            var mesh = new Mesh
            {
                name = "VROrbitRing",
                hideFlags = HideFlags.HideAndDontSave
            };
            var verts = new Vector3[(segments + 1) * 2];
            var tris = new int[segments * 6];
            float rIn = radius - halfWidth;
            float rOut = radius + halfWidth;

            for (int i = 0; i <= segments; i++)
            {
                float a = 2f * Mathf.PI * i / segments;
                float c = Mathf.Cos(a);
                float s = Mathf.Sin(a);
                verts[i * 2] = new Vector3(c * rIn, 0f, s * rIn);
                verts[i * 2 + 1] = new Vector3(c * rOut, 0f, s * rOut);
            }

            int t = 0;
            for (int i = 0; i < segments; i++)
            {
                int i0 = i * 2;
                int i1 = i0 + 1;
                int i2 = i0 + 2;
                int i3 = i0 + 3;
                tris[t++] = i0; tris[t++] = i2; tris[t++] = i1;
                tris[t++] = i1; tris[t++] = i2; tris[t++] = i3;
            }

            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildPlanetCoreMesh(float radius, int lonSegments, int latSegments)
        {
            var mesh = new Mesh
            {
                name = "VRHoloPlanetCore",
                hideFlags = HideFlags.HideAndDontSave
            };
            int count = (latSegments + 1) * (lonSegments + 1);
            var verts = new Vector3[count];
            var colors = new Color[count];
            var tris = new int[latSegments * lonSegments * 6];

            int v = 0;
            for (int lat = 0; lat <= latSegments; lat++)
            {
                float theta = Mathf.PI * lat / latSegments;
                float sinT = Mathf.Sin(theta);
                float cosT = Mathf.Cos(theta);
                // Gradient from rusty desert poles/equator to teal-blue atmospheric rim
                Color band = Color.Lerp(
                    new Color(0.86f, 0.36f, 0.18f, 1f),
                    new Color(0.24f, 0.72f, 0.88f, 1f),
                    Mathf.Clamp01((cosT + 1f) * 0.5f));

                for (int lon = 0; lon <= lonSegments; lon++)
                {
                    float phi = 2f * Mathf.PI * lon / lonSegments;
                    verts[v] = new Vector3(radius * sinT * Mathf.Cos(phi), radius * cosT, radius * sinT * Mathf.Sin(phi));
                    colors[v] = band;
                    v++;
                }
            }

            int t = 0;
            int stride = lonSegments + 1;
            for (int lat = 0; lat < latSegments; lat++)
            {
                for (int lon = 0; lon < lonSegments; lon++)
                {
                    int p00 = lat * stride + lon;
                    int p10 = (lat + 1) * stride + lon;
                    int p01 = p00 + 1;
                    int p11 = p10 + 1;
                    tris[t++] = p00; tris[t++] = p01; tris[t++] = p10;
                    tris[t++] = p10; tris[t++] = p01; tris[t++] = p11;
                }
            }

            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildStarfieldMesh(int starCount, float minRadius, float maxRadius)
        {
            var mesh = new Mesh
            {
                name = "VRStarfield360",
                hideFlags = HideFlags.HideAndDontSave
            };
            var verts = new Vector3[starCount * 4];
            var colors = new Color[starCount * 4];
            var tris = new int[starCount * 6];

            var rng = new System.Random(42073);
            for (int i = 0; i < starCount; i++)
            {
                // Uniform distribution on sphere
                float u = (float)rng.NextDouble() * 2f - 1f;
                float phi = (float)rng.NextDouble() * Mathf.PI * 2f;
                float s = Mathf.Sqrt(Mathf.Max(0f, 1f - u * u));
                Vector3 dir = new Vector3(s * Mathf.Cos(phi), u, s * Mathf.Sin(phi));

                float r = Mathf.Lerp(minRadius, maxRadius, (float)rng.NextDouble());
                Vector3 center = dir * r;
                float halfSize = Mathf.Lerp(0.012f, 0.036f, (float)rng.NextDouble());

                Vector3 upRef = Mathf.Abs(dir.y) > 0.9f ? Vector3.right : Vector3.up;
                Vector3 right = Vector3.Cross(upRef, dir).normalized * halfSize;
                Vector3 up = Vector3.Cross(dir, right).normalized * halfSize;

                int vi = i * 4;
                verts[vi] = center - right - up;
                verts[vi + 1] = center + right - up;
                verts[vi + 2] = center + right + up;
                verts[vi + 3] = center - right + up;

                float brightness = Mathf.Lerp(0.45f, 1f, (float)rng.NextDouble());
                Color col = (i % 5 == 0)
                    ? new Color(0.65f, 0.88f, 1f, brightness)
                    : (i % 7 == 0 ? new Color(1f, 0.84f, 0.65f, brightness) : new Color(1f, 1f, 1f, brightness));
                colors[vi] = colors[vi + 1] = colors[vi + 2] = colors[vi + 3] = col;

                int ti = i * 6;
                tris[ti] = vi; tris[ti + 1] = vi + 2; tris[ti + 2] = vi + 1;
                tris[ti + 3] = vi; tris[ti + 4] = vi + 3; tris[ti + 5] = vi + 2;
            }

            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = tris;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (maxRadius * 2.2f));
            return mesh;
        }
    }
}
