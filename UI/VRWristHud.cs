using System;
using System.Collections.Generic;
using System.Text;
using BepInEx.Logging;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Stage 4: Diegetic holographic wrist watch on the offhand forearm with:
    /// - Thin physical wrist cuff + glance-activated 2-page hologram (Vitals & Terraformation)
    /// - Side holographic wing mirroring active CanvasTutorial objectives and CanvasPins recipes
    /// - Proximity auto-holster of the multitool + dominant-hand fingertip tap & horizontal swipe
    /// - Peripheral visor micro-alerts (low O2 < 15% pulse and 5.5s objective update toasts)
    /// - Non-destructive suppression of moved vanilla HUD elements via CanvasGroup
    /// </summary>
    [DefaultExecutionOrder(10)]
    public class VRWristHud : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRWristHud? _instance;

        public static bool IsInteractingWithWatch => _instance != null && _instance._isInteractingWithWatch;

        // Shared procedural sprites & materials
        private static Sprite? s_RingSprite;
        private static Sprite? s_PanelSprite;
        private static Sprite? s_WhiteSprite;
        private static Sprite? s_TouchReticleSprite;
        private static Material? s_HoloUiMaterial;
        private static Material? s_VisorUiMaterial;
        private static Material? s_CuffMaterial;
        private static Material? s_EmitterMaterial;
        private static Material? s_FingerTipMaterial;

        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");
        private static readonly int BaseColorID = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorID = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorID = Shader.PropertyToID("_EmissionColor");

        // Palette
        private static readonly Color ColBgDark = new Color(0.03f, 0.08f, 0.14f, 0.92f);
        private static readonly Color ColHeaderBg = new Color(0.05f, 0.14f, 0.22f, 0.90f);
        private static readonly Color ColTabActive = new Color(0.10f, 0.45f, 0.65f, 0.95f);
        private static readonly Color ColTabIdle = new Color(0.08f, 0.18f, 0.28f, 0.72f);
        private static readonly Color ColTabHover = new Color(0.18f, 0.62f, 0.82f, 0.98f);
        private static readonly Color ColTrack = new Color(0.12f, 0.22f, 0.30f, 0.55f);
        private static readonly Color ColO2 = new Color(0.18f, 0.90f, 1.0f, 1f);
        private static readonly Color ColWater = new Color(0.28f, 0.65f, 1.0f, 1f);
        private static readonly Color ColHealth = new Color(0.30f, 0.92f, 0.50f, 1f);
        private static readonly Color ColWarn = new Color(1.0f, 0.28f, 0.22f, 1f);
        private static readonly Color ColToxic = new Color(0.75f, 0.92f, 0.20f, 1f);
        private static readonly Color ColTextMain = new Color(0.92f, 0.97f, 1.0f, 1f);
        private static readonly Color ColTextDim = new Color(0.62f, 0.78f, 0.88f, 0.92f);
        private static readonly Color ColAccent = new Color(0.32f, 0.90f, 1.0f, 1f);

        // Watch geometry & canvases
        private Transform? _watchRoot;
        private Transform? _cuffVisual;
        private Transform? _holoRoot;
        private Canvas? _watchCanvas;
        private RectTransform? _watchRect;
        private CanvasGroup? _watchGroup;

        private Canvas? _wingCanvas;
        private RectTransform? _wingRect;
        private CanvasGroup? _wingGroup;

        private GameObject? _pageVitals;
        private GameObject? _pageTerra;

        // Interactive header buttons
        private RectTransform? _btnVitalsRect;
        private Image? _btnVitalsImg;
        private RectTransform? _btnTerraRect;
        private Image? _btnTerraImg;
        private RectTransform? _btnWingRect;
        private Image? _btnWingImg;

        // Vitals widgets
        private Image? _o2Fill;
        private TMP_Text? _o2Text;
        private Image? _waterFill;
        private TMP_Text? _waterText;
        private Image? _healthFill;
        private TMP_Text? _healthText;
        private GameObject? _toxicRow;
        private Image? _toxicFill;
        private TMP_Text? _toxicText;
        private TMP_Text? _compassText;
        private TMP_Text? _coordsText;
        private TMP_Text? _tiFooterText;

        // Terra widgets
        private TMP_Text? _stageNameText;
        private TMP_Text? _tiBigText;
        private Image? _stageProgressFill;
        private TMP_Text? _stageProgressText;
        private TMP_Text? _unitO2Text;
        private TMP_Text? _unitHeatText;
        private TMP_Text? _unitPressText;
        private TMP_Text? _unitBioText;

        // Wing widgets
        private TMP_Text? _tasksBodyText;
        private TMP_Text? _pinsBodyText;
        private GameObject? _tasksSection;
        private GameObject? _pinsSection;
        private bool _wingEnabled = true;
        private bool _wingHasContent;

        // Canonical Right-wrist watch pose (mirrored by offSign = -1 for Left wrist, +1 for Right wrist)
        private static readonly Vector3 WatchRootCanonicalPos = new Vector3(0.0131f, 0.0613f, -0.0690f);
        private static readonly Vector3 WatchRootCanonicalEuler = new Vector3(42.53f, 0.21f, -88.77f);

        // Dial-facing gaze thresholds (hysteresis prevents flicker at the edge)
        private const float GazeDialDotOpen = 0.62f;   // watch dial (+Y) facing eye (~52° cone)
        private const float GazeDialDotClose = 0.45f;  // (~63° cone)
        private const float GazeLookDotOpen = 0.76f;   // player looking at watch (~40° cone)
        private const float GazeLookDotClose = 0.62f;  // (~52° cone)
        private const float GazeMaxDistance = 0.75f;

        // Projected touch-hint reticle on WatchCanvas
        private const float ReticleAppearDistance = 0.18f;
        private const float ReticleTouchDistance = 0.022f;
        private RectTransform? _touchReticleRt;
        private Image? _touchReticleImg;

        // Fingertip pointer & gesture state
        private GameObject? _fingerTipGo;
        private bool _isInteractingWithWatch;
        private bool _tipWasTouching;
        private bool _tipSwipeTracking;
        private float _tipSwipeStartX;
        private float _lastGestureTime;
        private bool _prevDomTrigger;
        private int _hoveredButton = -1; // 0=Vitals, 1=Terra, 2=Wing
        private int _activePage; // 0=Vitals, 1=Terra

        // Glance visibility state
        private bool _glanceOpen;
        private float _visibilityAlpha;
        private bool _fontApplied;
        private TMP_FontAsset? _gameFont;
        private Material? _visorFontMaterial;
        private Material? _watchFontMaterial;

        // Visor micro-alerts
        private Transform? _visorRoot;
        private Canvas? _visorCanvas;
        private CanvasGroup? _lowO2Group;
        private TMP_Text? _lowO2Text;
        private CanvasGroup? _toastGroup;
        private TMP_Text? _toastHeaderText;
        private TMP_Text? _toastBodyText;
        private Image? _toastFrameImg;
        private float _toastTimer;
        private const float ToastDuration = 5.5f;

        // Throttled polling caches
        private float _nextDataPollTime;
        private float _nextWingPollTime;
        private float _nextVanillaHudCheckTime;
        private readonly StringBuilder _sb = new StringBuilder(256);
        private readonly List<TMP_Text> _tmpScanBuffer = new List<TMP_Text>(8);
        private string _lastTasksStr = string.Empty;
        private string _lastPinsStr = string.Empty;
        private int _lastCompassDeg = int.MinValue;
        private string _lastCoordsStr = string.Empty;
        private float _lastO2Ratio = 1f;
        private bool _lastO2Infinite;
        private int _lastO2Displayed = int.MinValue;
        private int _lastWaterDisplayed = int.MinValue;
        private int _lastHealthDisplayed = int.MinValue;
        private int _lastToxicDisplayed = int.MinValue;
        private int _lastLowO2Pct = -1;
        private string _lastTiStr = string.Empty;
        private TerraformStage? _lastStageCur;
        private TerraformStage? _lastStageNext;
        private int _lastStagePctTenths = int.MinValue;

        private BaseHudHandler? _cachedBaseHud;
        private CanvasCompass? _cachedCompass;
        private WorldUnitsHandler? _cachedWuh;
        private TerraformStagesHandler? _cachedTsh;
        private GridLayoutGroup? _cachedTutorialGrid;
        private GridLayoutGroup? _cachedPinsGrid;

        // Non-destructive CanvasGroup list for suppressed vanilla HUD sub-objects
        private readonly List<CanvasGroup> _vanillaSuppressedGroups = new List<CanvasGroup>(12);
        private bool _hudBaseCollected;
        private bool _worldStatusCollected;
        private bool _vanillaCurrentlyHidden;

        private static readonly string[] s_CompassDirs = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        private static readonly string[] s_HudBaseHideNames =
        {
            "Gauges", "UiGaugeToxic", "Position", "Crosshair",
            "LinesBorders", "Early Alpha", "Dev Branch", "Tool"
        };
        private static readonly string[] s_WorldStatusHideNames =
        {
            "TerraUnits", "Terraformation"
        };

        private const float WatchCanvasScale = 0.00038f;
        private const float HolsterEnterDist = 0.28f;
        private const float HolsterExitDist = 0.36f;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRWristHud");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRWristHud>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRWristHud] Initialized Holographic Wrist Watch & Visor Micro-Alerts.");
        }

        public static void Shutdown()
        {
            VRMultitoolController.RequestHolster = false;

            if (_instance != null)
            {
                _instance.RestoreVanillaHudElements();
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

        public static void ShowTaskToast(string header, string message, bool isComplete)
        {
            if (_instance == null || !VRConfig.EnableWristHud.Value)
                return;

            _instance.TriggerToast(header, message, isComplete);
        }

        public static bool TryRaycastWatch(Ray ray, float maxDistance, out Vector3 hitPoint, out Vector3 hitNormal)
        {
            hitPoint = default;
            hitNormal = default;

            var inst = _instance;
            if (inst == null || inst._visibilityAlpha < 0.25f)
                return false;

            float bestDist = maxDistance;
            bool found = false;

            if (TryRaycastRect(ray, inst._watchRect, ref bestDist, out Vector3 pt, out Vector3 norm))
            {
                hitPoint = pt;
                hitNormal = norm;
                found = true;
            }

            if (inst._wingCanvas != null && inst._wingCanvas.gameObject.activeInHierarchy &&
                TryRaycastRect(ray, inst._wingRect, ref bestDist, out pt, out norm))
            {
                hitPoint = pt;
                hitNormal = norm;
                found = true;
            }

            return found;
        }

        private static bool TryRaycastRect(Ray ray, RectTransform? rt, ref float bestDist, out Vector3 hitPoint, out Vector3 hitNormal)
        {
            hitPoint = default;
            hitNormal = default;

            if (rt == null || !rt.gameObject.activeInHierarchy)
                return false;

            Vector3 normal = -rt.forward;
            Plane plane = new Plane(normal, rt.position);
            if (!plane.Raycast(ray, out float enter) || enter <= 0.02f || enter >= bestDist)
                return false;

            Vector3 worldPt = ray.GetPoint(enter);
            Vector3 localPt = rt.InverseTransformPoint(worldPt);
            if (!rt.rect.Contains((Vector2)localPt))
                return false;

            bestDist = enter;
            hitPoint = worldPt;
            hitNormal = normal;
            return true;
        }

        private void InitInternal()
        {
            EnsureStaticAssets();
            BuildWatchHierarchy();
            BuildVisorHierarchy();
            BuildFingerTip();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            VRMultitoolController.RequestHolster = false;
            RestoreVanillaHudElements();
            DestroyVisuals();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _hudBaseCollected = false;
                _worldStatusCollected = false;
                _vanillaSuppressedGroups.Clear();
                _vanillaCurrentlyHidden = false;
                _fontApplied = false;
                _gameFont = null;
                DestroyMat(ref _watchFontMaterial);
                DestroyMat(ref _visorFontMaterial);
                _toastTimer = 0f;
                _lastTasksStr = string.Empty;
                _lastPinsStr = string.Empty;
                _lastCoordsStr = string.Empty;
                _lastCompassDeg = int.MinValue;
                _lastO2Displayed = int.MinValue;
                _lastWaterDisplayed = int.MinValue;
                _lastHealthDisplayed = int.MinValue;
                _lastToxicDisplayed = int.MinValue;
                _lastLowO2Pct = -1;
                _lastTiStr = string.Empty;
                _lastStageCur = null;
                _lastStageNext = null;
                _lastStagePctTenths = int.MinValue;
                _cachedBaseHud = null;
                _cachedCompass = null;
                _cachedWuh = null;
                _cachedTsh = null;
                _cachedTutorialGrid = null;
                _cachedPinsGrid = null;
                _isInteractingWithWatch = false;
                VRMultitoolController.RequestHolster = false;
            }
        }

        private void DestroyVisuals()
        {
            if (_watchRoot != null) { Destroy(_watchRoot.gameObject); _watchRoot = null; }
            _touchReticleRt = null;
            _touchReticleImg = null;
            if (_visorRoot != null) { Destroy(_visorRoot.gameObject); _visorRoot = null; }
            if (_fingerTipGo != null) { Destroy(_fingerTipGo); _fingerTipGo = null; }
            DestroyMat(ref _watchFontMaterial);
            DestroyMat(ref _visorFontMaterial);
        }

        private static void DestroyStaticAssets()
        {
            DestroySpriteWithTexture(ref s_RingSprite);
            DestroySpriteWithTexture(ref s_PanelSprite);
            DestroySpriteWithTexture(ref s_WhiteSprite);
            DestroySpriteWithTexture(ref s_TouchReticleSprite);
            DestroyMat(ref s_HoloUiMaterial);
            DestroyMat(ref s_VisorUiMaterial);
            DestroyMat(ref s_CuffMaterial);
            DestroyMat(ref s_EmitterMaterial);
            DestroyMat(ref s_FingerTipMaterial);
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

        // =====================================================================
        // UPDATE LOOP
        // =====================================================================

        private void LateUpdate()
        {
#if DEBUG
            if (Diagnostics.VROffsetCalibrator.IsActive)
                return;
#endif

            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            bool gameplayActive = !VRUIManager.IsIntroScene && VRGameContext.GetActivePlayer() != null;
            bool enabled = gameplayActive && VRConfig.EnableWristHud.Value;

            SyncVanillaHudSuppression(enabled);

            if (!enabled)
            {
                SetWatchActive(false);
                SetVisorActive(false);
                SetFingerTipActive(false);
                _isInteractingWithWatch = false;
                VRMultitoolController.RequestHolster = false;
                return;
            }

            if (_watchRoot == null)
            {
                BuildWatchHierarchy();
                _fontApplied = false;
                _gameFont = null;
                _lastTasksStr = string.Empty;
                _lastPinsStr = string.Empty;
                _lastCoordsStr = string.Empty;
                _lastCompassDeg = int.MinValue;
                _lastO2Displayed = int.MinValue;
                _lastWaterDisplayed = int.MinValue;
                _lastHealthDisplayed = int.MinValue;
                _lastToxicDisplayed = int.MinValue;
                _lastTiStr = string.Empty;
                _lastStageCur = null;
                _lastStageNext = null;
                _lastStagePctTenths = int.MinValue;
            }

            if (_visorRoot == null)
            {
                BuildVisorHierarchy();
                _fontApplied = false;
                _lastLowO2Pct = -1;
            }

            if (_fingerTipGo == null)
            {
                BuildFingerTip();
            }

            if (!_fontApplied)
            {
                TryApplyGameFont();
            }

            bool uiOpen = VRGameContext.IsAnyWindowOrMenuOpen();
            bool teleportAiming = VRTeleportController.IsAiming;

            UpdateWatchTransformAndGlance(uiOpen, teleportAiming);
            UpdateProximityInteraction(uiOpen, teleportAiming);
            UpdateVisorAlerts(uiOpen);

            float now = Time.unscaledTime;
            if (_visibilityAlpha > 0.02f || _lastO2Ratio < 0.2f)
            {
                if (now >= _nextDataPollTime)
                {
                    _nextDataPollTime = now + 0.2f; // 5 Hz, matching PlayerGaugesHandler
                    PollVitalsAndWorldData();
                }

                if (_visibilityAlpha > 0.02f && now >= _nextWingPollTime)
                {
                    _nextWingPollTime = now + 0.5f;
                    PollTasksAndPins();
                }
            }
        }

        private void UpdateWatchTransformAndGlance(bool uiOpen, bool teleportAiming)
        {
            if (_watchRoot == null || _holoRoot == null || _watchGroup == null)
                return;

            Transform? offhand = VRControllerManager.OffhandControllerTransform;
            if (offhand == null)
            {
                SetWatchActive(false);
                return;
            }

            if (_watchRoot.parent != offhand)
            {
                _watchRoot.SetParent(offhand, false);
            }

            bool showWatchRoot = !uiOpen && !teleportAiming;
            SetWatchActive(showWatchRoot);
            if (!showWatchRoot)
            {
                _visibilityAlpha = 0f;
                _glanceOpen = false;
                return;
            }

            // Mirror wrist layout cleanly for Right-handed (Left wrist) vs Left-handed (Right wrist)
            float offSign = -VRControllerManager.DominantHandSign;
#if DEBUG
            if (Diagnostics.VROffsetCalibrator.TryGetWatchOverride(out Vector3 calWatchPos, out Quaternion calWatchRot, out float calWatchScale))
            {
                _watchRoot.localPosition = calWatchPos;
                _watchRoot.localRotation = calWatchRot;
                _watchRoot.localScale = Vector3.one * calWatchScale;
            }
            else
#endif
            {
                // 1. Calibrated watch cuff on back of wrist (+Y = EmitterBezel dial normal)
                _watchRoot.localPosition = new Vector3(
                    offSign * WatchRootCanonicalPos.x,
                    WatchRootCanonicalPos.y,
                    WatchRootCanonicalPos.z);
                _watchRoot.localRotation = Quaternion.Euler(
                    WatchRootCanonicalEuler.x,
                    offSign * WatchRootCanonicalEuler.y,
                    offSign * WatchRootCanonicalEuler.z);
            }

            // 2. Hologram floats directly out of the watch dial (+Y) and stays upright for the viewer:
            //    Canvas -Z faces viewer (+Y of watchRoot), Canvas +Y points toward pinky side (offSign * +X)
            _holoRoot.localPosition = new Vector3(offSign * 0.036f, 0.072f, 0.010f);
            _holoRoot.localRotation = Quaternion.LookRotation(Vector3.down, new Vector3(offSign, 0f, 0f)) * Quaternion.Euler(10f, 0f, 0f);

            // 3. WingCanvas curves slightly inward toward the player's eyes
            if (_wingCanvas != null)
            {
                _wingCanvas.transform.localPosition = new Vector3(-offSign * 0.162f, 0f, -0.014f);
                _wingCanvas.transform.localRotation = Quaternion.Euler(0f, -offSign * 16f, 0f);
            }

            Camera? cam = VRGameContext.GetActiveCamera();
            if (_watchCanvas != null && cam != null && _watchCanvas.worldCamera != cam)
            {
                _watchCanvas.worldCamera = cam;
                if (_wingCanvas != null) _wingCanvas.worldCamera = cam;
            }

            // Glance activation check (strict dial-facing cone with hysteresis)
            bool wantVisible = !VRConfig.WristHudGlanceOnly.Value;
            bool wasGlanceOpen = _glanceOpen;
            if (!wantVisible && cam != null)
            {
                _glanceOpen = IsLookingAtWatchDial(cam, _glanceOpen);
                if (_glanceOpen && !wasGlanceOpen)
                {
                    VRHaptics.PulseWatchWake();
                }
                wantVisible = _glanceOpen;
            }

            float targetAlpha = wantVisible ? 1f : 0f;
            _visibilityAlpha = Mathf.MoveTowards(_visibilityAlpha, targetAlpha, Time.unscaledDeltaTime * 6.5f);

            bool holoActive = _visibilityAlpha > 0.01f;
            if (_holoRoot.gameObject.activeSelf != holoActive)
            {
                _holoRoot.gameObject.SetActive(holoActive);
            }

            if (holoActive)
            {
                _watchGroup.alpha = _visibilityAlpha;
                float pop = Mathf.Lerp(0.88f, 1.0f, _visibilityAlpha);
                _holoRoot.localScale = new Vector3(pop, pop, pop);

                if (_wingCanvas != null && _wingGroup != null)
                {
                    bool showWing = _wingEnabled && _wingHasContent;
                    if (_wingCanvas.gameObject.activeSelf != showWing)
                    {
                        _wingCanvas.gameObject.SetActive(showWing);
                    }
                    if (showWing)
                    {
                        _wingGroup.alpha = _visibilityAlpha;
                    }
                }
            }
        }

        private bool IsLookingAtWatchDial(Camera cam, bool currentlyOpen)
        {
            if (_watchRoot == null)
                return false;

            Vector3 toEye = cam.transform.position - _watchRoot.position;
            float dist = toEye.magnitude;
            if (dist < 0.05f || dist > GazeMaxDistance)
                return false;

            Vector3 toEyeDir = toEye / dist;
            // _watchRoot.up is the calibrated EmitterBezel normal (the green ray)
            float dialFacingEye = Vector3.Dot(_watchRoot.up, toEyeDir);
            float eyeLookingAtDial = Vector3.Dot(cam.transform.forward, -toEyeDir);

            float dialMin = currentlyOpen ? GazeDialDotClose : GazeDialDotOpen;
            float lookMin = currentlyOpen ? GazeLookDotClose : GazeLookDotOpen;
            return dialFacingEye >= dialMin && eyeLookingAtDial >= lookMin;
        }

        private void UpdateProximityInteraction(bool uiOpen, bool teleportAiming)
        {
            Transform? domHand = VRControllerManager.DominantControllerTransform;
            bool building = VRInputManager.CurrentState == VRInputState.Building_Hologram;

            if (uiOpen || teleportAiming || building || domHand == null || _watchRect == null || _visibilityAlpha < 0.35f)
            {
                _isInteractingWithWatch = false;
                _tipWasTouching = false;
                _tipSwipeTracking = false;
                _prevDomTrigger = VRControllerInput.ReadTriggerPressed(VRControllerManager.DominantNode, VRControllerManager.DominantDevice);
                SetHoveredButton(-1);
                SetFingerTipActive(false);
                if (_touchReticleRt != null && _touchReticleRt.gameObject.activeSelf)
                    _touchReticleRt.gameObject.SetActive(false);
                VRMultitoolController.RequestHolster = false;
                return;
            }

            // Compute shared index fingertip position on dominant hand
            XRNode domNode = VRControllerManager.IsLeftHanded ? XRNode.LeftHand : XRNode.RightHand;
            bool glovesActive = VRHandGloves.IsActiveForNode(domNode);

            Vector3 tipWorld;
            if (!VRHandGloves.TryGetFingerTipWorldPos(domHand, domNode, out tipWorld))
            {
                float domSign = VRControllerManager.DominantHandSign;
                tipWorld = domHand.TransformPoint(new Vector3(-domSign * 0.012f, 0.015f, 0.075f));
            }

            UpdateTouchReticle(tipWorld);

            float distToWatch = Vector3.Distance(tipWorld, _watchRect.position);

            float threshold = _isInteractingWithWatch ? HolsterExitDist : HolsterEnterDist;
            _isInteractingWithWatch = distToWatch <= threshold;
            VRMultitoolController.RequestHolster = _isInteractingWithWatch;

            bool domTrigger = VRControllerInput.ReadTriggerPressed(VRControllerManager.DominantNode, VRControllerManager.DominantDevice);
            bool triggerJustPressed = domTrigger && !_prevDomTrigger;
            _prevDomTrigger = domTrigger;

            if (!_isInteractingWithWatch)
            {
                _tipWasTouching = false;
                _tipSwipeTracking = false;
                SetHoveredButton(-1);
                SetFingerTipActive(false);
                return;
            }

            bool showAirDot = !glovesActive && _visibilityAlpha > 0.25f;
            SetFingerTipActive(showAirDot);
            if (showAirDot && _fingerTipGo != null)
            {
                _fingerTipGo.transform.position = tipWorld;
            }

            Vector3 localTip = _watchRect.InverseTransformPoint(tipWorld);
            float absZ = Mathf.Abs(localTip.z);
            bool inPanelBounds = Mathf.Abs(localTip.x) <= 235f && Mathf.Abs(localTip.y) <= 155f;

            // Detect hovered header button
            int hovered = -1;
            if (absZ < 95f)
            {
                if (IsPointInRect(_btnVitalsRect, tipWorld)) hovered = 0;
                else if (IsPointInRect(_btnTerraRect, tipWorld)) hovered = 1;
                else if (IsPointInRect(_btnWingRect, tipWorld)) hovered = 2;
            }
            SetHoveredButton(hovered);

            // Optional trigger tap while pointing at a watch button
            float now = Time.unscaledTime;
            bool touching = inPanelBounds && absZ < 24f;
            if (triggerJustPressed && hovered >= 0 && now - _lastGestureTime > 0.22f)
            {
                ExecuteWatchButton(hovered);
                _lastGestureTime = now;
                _tipWasTouching = touching;
                return;
            }

            // Physical fingertip tap & swipe across the holographic plane
            if (touching && !_tipWasTouching && now - _lastGestureTime > 0.30f)
            {
                if (hovered >= 0)
                {
                    ExecuteWatchButton(hovered);
                    _lastGestureTime = now;
                }
                else
                {
                    _tipSwipeTracking = true;
                    _tipSwipeStartX = localTip.x;
                }
            }
            else if (inPanelBounds && absZ < 42f && _tipSwipeTracking)
            {
                float dx = localTip.x - _tipSwipeStartX;
                if (Mathf.Abs(dx) > 55f && now - _lastGestureTime > 0.35f)
                {
                    SetActivePage(_activePage == 0 ? 1 : 0);
                    VRHaptics.PulseWatchTap();
                    _lastGestureTime = now;
                    _tipSwipeTracking = false;
                }
            }
            else if (!touching && absZ > 45f)
            {
                _tipSwipeTracking = false;
            }

            _tipWasTouching = touching;
        }

        private void ExecuteWatchButton(int index)
        {
            VRHaptics.PulseWatchTap();
            switch (index)
            {
                case 0:
                    SetActivePage(0);
                    break;
                case 1:
                    SetActivePage(1);
                    break;
                case 2:
                    _wingEnabled = !_wingEnabled;
                    RefreshTabVisuals();
                    break;
            }
        }

        private void SetActivePage(int page)
        {
            _activePage = page == 1 ? 1 : 0;
            if (_pageVitals != null) _pageVitals.SetActive(_activePage == 0);
            if (_pageTerra != null) _pageTerra.SetActive(_activePage == 1);
            RefreshTabVisuals();
            _nextDataPollTime = 0f;
        }

        private void SetHoveredButton(int idx)
        {
            if (_hoveredButton == idx)
                return;
            _hoveredButton = idx;
            RefreshTabVisuals();
        }

        private void RefreshTabVisuals()
        {
            if (_btnVitalsImg != null)
                _btnVitalsImg.color = _hoveredButton == 0 ? ColTabHover : (_activePage == 0 ? ColTabActive : ColTabIdle);
            if (_btnTerraImg != null)
                _btnTerraImg.color = _hoveredButton == 1 ? ColTabHover : (_activePage == 1 ? ColTabActive : ColTabIdle);
            if (_btnWingImg != null)
                _btnWingImg.color = _hoveredButton == 2 ? ColTabHover : (_wingEnabled ? ColTabActive : ColTabIdle);
        }

        private static bool IsPointInRect(RectTransform? rt, Vector3 worldPos)
        {
            if (rt == null || !rt.gameObject.activeInHierarchy)
                return false;

            Vector3 local = rt.InverseTransformPoint(worldPos);
            Rect r = rt.rect;
            r.xMin -= 8f;
            r.xMax += 8f;
            r.yMin -= 8f;
            r.yMax += 8f;
            return r.Contains((Vector2)local);
        }

        // =====================================================================
        // DATA POLLING (5 Hz, low/zero allocation when unchanged)
        // =====================================================================

        private void PollVitalsAndWorldData()
        {
            // 1. Oxygen
            var o2 = PlayerGaugeOxygen.Instance;
            if (o2 != null && o2.gaugeSlider != null && _o2Fill != null && _o2Text != null)
            {
                bool inf = o2.infitinityContainer != null && o2.infitinityContainer.activeSelf;
                float val = o2.gaugeSlider.value;
                float max = Mathf.Max(1f, o2.gaugeSlider.maxValue);
                float ratio = inf ? 1f : Mathf.Clamp01(val / max);
                _lastO2Ratio = ratio;
                _lastO2Infinite = inf;

                _o2Fill.fillAmount = ratio;
                _o2Fill.color = (!inf && ratio < 0.2f) ? ColWarn : ColO2;

                int dispVal = inf ? -1 : Mathf.Max(0, Mathf.CeilToInt(val));
                if (dispVal != _lastO2Displayed)
                {
                    _lastO2Displayed = dispVal;
                    _o2Text.text = inf ? "∞" : dispVal.ToString();
                }
            }

            // 2. Water / Thirst
            var water = PlayerGaugeThirst.Instance;
            if (water != null && water.gaugeSlider != null && _waterFill != null && _waterText != null)
            {
                bool inf = water.infitinityContainer != null && water.infitinityContainer.activeSelf;
                float val = water.gaugeSlider.value;
                float max = Mathf.Max(1f, water.gaugeSlider.maxValue);
                float ratio = inf ? 1f : Mathf.Clamp01(val / max);

                _waterFill.fillAmount = ratio;
                _waterFill.color = (!inf && ratio < 0.2f) ? ColWarn : ColWater;

                int dispVal = inf ? -1 : Mathf.Max(0, Mathf.CeilToInt(val));
                if (dispVal != _lastWaterDisplayed)
                {
                    _lastWaterDisplayed = dispVal;
                    _waterText.text = inf ? "∞" : dispVal.ToString();
                }
            }

            // 3. Health
            var health = PlayerGaugeHealth.Instance;
            if (health != null && health.gaugeSlider != null && _healthFill != null && _healthText != null)
            {
                bool inf = health.infitinityContainer != null && health.infitinityContainer.activeSelf;
                float val = health.gaugeSlider.value;
                float max = Mathf.Max(1f, health.gaugeSlider.maxValue);
                float ratio = inf ? 1f : Mathf.Clamp01(val / max);

                _healthFill.fillAmount = ratio;
                _healthFill.color = (!inf && ratio < 0.3f) ? ColWarn : ColHealth;

                int dispVal = inf ? -1 : Mathf.Max(0, Mathf.CeilToInt(val));
                if (dispVal != _lastHealthDisplayed)
                {
                    _lastHealthDisplayed = dispVal;
                    _healthText.text = inf ? "∞" : dispVal.ToString();
                }
            }

            // 4. Toxic (shown only when active/non-zero)
            var toxic = PlayerGaugeToxic.Instance;
            if (_toxicRow != null && _toxicFill != null && _toxicText != null)
            {
                Slider? toxSlider = toxic != null ? toxic.gaugeSlider : null;
                bool showToxic = toxSlider != null && toxSlider.value > 0.01f;
                if (_toxicRow.activeSelf != showToxic)
                    _toxicRow.SetActive(showToxic);

                if (showToxic && toxSlider != null)
                {
                    float val = toxSlider.value;
                    float max = Mathf.Max(1f, toxSlider.maxValue);
                    _toxicFill.fillAmount = Mathf.Clamp01(val / max);

                    int dispVal = Mathf.RoundToInt(val);
                    if (dispVal != _lastToxicDisplayed)
                    {
                        _lastToxicDisplayed = dispVal;
                        _toxicText.text = $"TOX {dispVal}";
                    }
                }
            }

            // 5. Compass (respects vanilla Compass microchip unlock via CanvasCompass)
            if (_compassText != null)
            {
                if (_cachedCompass == null) _cachedCompass = Managers.GetManager<CanvasCompass>();
                bool hasCompass = _cachedCompass != null && _cachedCompass.compass != null && _cachedCompass.compass.gameObject.activeInHierarchy;
                if (hasCompass)
                {
                    Camera? cam = VRGameContext.GetActiveCamera();
                    if (cam != null)
                    {
                        int deg = Mathf.RoundToInt(Mathf.Repeat(cam.transform.eulerAngles.y, 360f)) % 360;
                        if (deg != _lastCompassDeg)
                        {
                            _lastCompassDeg = deg;
                            int dirIdx = Mathf.RoundToInt(deg / 45f) & 7;
                            _compassText.text = $"{s_CompassDirs[dirIdx]} {deg:000}°";
                        }
                    }
                }
                else if (_lastCompassDeg != -1)
                {
                    _lastCompassDeg = -1;
                    _compassText.text = "---";
                }
            }

            // 6. Coordinates (reads BaseHudHandler.textPositionDecoration so wreck/instance names work natively)
            if (_coordsText != null)
            {
                if (_cachedBaseHud == null) _cachedBaseHud = Managers.GetManager<BaseHudHandler>();
                string coords = (_cachedBaseHud != null && _cachedBaseHud.textPositionDecoration != null)
                    ? _cachedBaseHud.textPositionDecoration.text
                    : string.Empty;

                if (string.IsNullOrEmpty(coords))
                {
                    var player = VRGameContext.GetActivePlayer();
                    if (player != null)
                    {
                        Vector3 p = player.transform.position;
                        coords = $"{Mathf.RoundToInt(p.x)}:{Mathf.RoundToInt(p.y)}:{Mathf.RoundToInt(p.z)}";
                    }
                }

                if (!string.Equals(coords, _lastCoordsStr, StringComparison.Ordinal))
                {
                    _lastCoordsStr = coords;
                    _coordsText.text = coords;
                }
            }

            // 7. Terraformation Index & World Units
            if (_cachedWuh == null) _cachedWuh = Managers.GetManager<WorldUnitsHandler>();
            if (_cachedWuh != null && _cachedWuh.AreUnitsInited())
            {
                var tiUnit = _cachedWuh.GetUnit(DataConfig.WorldUnitType.Terraformation);
                string tiStr = tiUnit != null ? tiUnit.GetValueString() : "0 Ti";

                if (!string.Equals(tiStr, _lastTiStr, StringComparison.Ordinal))
                {
                    _lastTiStr = tiStr;
                    if (_tiFooterText != null) _tiFooterText.text = tiStr;
                    if (_tiBigText != null) _tiBigText.text = tiStr;
                }

                if (_activePage == 1)
                {
                    UpdateUnitCell(_unitO2Text, "O2", _cachedWuh.GetUnit(DataConfig.WorldUnitType.Oxygen));
                    UpdateUnitCell(_unitHeatText, "HEAT", _cachedWuh.GetUnit(DataConfig.WorldUnitType.Heat));
                    UpdateUnitCell(_unitPressText, "PRES", _cachedWuh.GetUnit(DataConfig.WorldUnitType.Pressure));
                    UpdateUnitCell(_unitBioText, "BIO", _cachedWuh.GetUnit(DataConfig.WorldUnitType.Biomass));

                    if (_cachedTsh == null) _cachedTsh = Managers.GetManager<TerraformStagesHandler>();
                    if (_cachedTsh != null)
                    {
                        var cur = _cachedTsh.GetCurrentGlobalStage();
                        var next = _cachedTsh.GetNextGlobalStage();
                        double pct = _cachedTsh.GetNextGlobalStageCompletion();

                        if (cur != _lastStageCur)
                        {
                            _lastStageCur = cur;
                            if (_stageNameText != null)
                                _stageNameText.text = cur != null ? Readable.GetTerraformStageName(cur) : "Terraformation";
                        }

                        if (_stageProgressFill != null)
                            _stageProgressFill.fillAmount = Mathf.Clamp01((float)(pct / 100.0));

                        int pctTenths = next != null ? Mathf.RoundToInt((float)(pct * 10.0)) : -1;
                        if (next != _lastStageNext || pctTenths != _lastStagePctTenths)
                        {
                            _lastStageNext = next;
                            _lastStagePctTenths = pctTenths;
                            if (_stageProgressText != null)
                            {
                                string nextName = next != null ? Readable.GetTerraformStageName(next) : "MAX";
                                _stageProgressText.text = next != null ? $"{pct:0.0}%  →  {nextName}" : "100%  COMPLETE";
                            }
                        }
                    }
                }
            }
        }

        private static void UpdateUnitCell(TMP_Text? target, string label, WorldUnit? unit)
        {
            if (target == null || unit == null)
                return;

            float perSec = unit.GetCurrentValuePersSec();
            string rateStr = perSec > 0.0001f
                ? $"+{unit.GetDisplayStringForValue(perSec)}/s"
                : "0/s";
            target.text = $"{label}\n{unit.GetValueString()}\n{rateStr}";
        }

        private void PollTasksAndPins()
        {
            if (_cachedTutorialGrid == null)
            {
                var th = Managers.GetManager<TutorialHandler>();
                if (th != null) _cachedTutorialGrid = th.GetComponentInChildren<GridLayoutGroup>(true);
            }

            if (_cachedPinsGrid == null)
            {
                var pins = Managers.GetManager<CanvasPinedRecipes>();
                if (pins != null) _cachedPinsGrid = pins.GetComponentInChildren<GridLayoutGroup>(true);
            }

            string tasksText = ReadInformationDisplayers(_cachedTutorialGrid, maxItems: 5);
            string pinsText = ReadInformationDisplayers(_cachedPinsGrid, maxItems: 4);

            bool hasTasks = tasksText.Length > 0;
            bool hasPins = pinsText.Length > 0;
            _wingHasContent = hasTasks || hasPins;

            if (_tasksSection != null && _tasksSection.activeSelf != hasTasks)
                _tasksSection.SetActive(hasTasks);
            if (_pinsSection != null && _pinsSection.activeSelf != hasPins)
                _pinsSection.SetActive(hasPins);

            if (hasTasks && !string.Equals(tasksText, _lastTasksStr, StringComparison.Ordinal))
            {
                _lastTasksStr = tasksText;
                if (_tasksBodyText != null) _tasksBodyText.text = tasksText;
            }

            if (hasPins && !string.Equals(pinsText, _lastPinsStr, StringComparison.Ordinal))
            {
                _lastPinsStr = pinsText;
                if (_pinsBodyText != null) _pinsBodyText.text = pinsText;
            }
        }

        private string ReadInformationDisplayers(GridLayoutGroup? grid, int maxItems)
        {
            if (grid == null)
                return string.Empty;

            _sb.Length = 0;
            int added = 0;
            Transform gt = grid.transform;

            for (int i = 0; i < gt.childCount && added < maxItems; i++)
            {
                var child = gt.GetChild(i);
                if (child == null || !child.gameObject.activeSelf)
                    continue;

                _tmpScanBuffer.Clear();
                child.GetComponentsInChildren(false, _tmpScanBuffer);

                bool lineStarted = false;
                for (int t = 0; t < _tmpScanBuffer.Count; t++)
                {
                    var txt = _tmpScanBuffer[t];
                    if (txt == null || !txt.enabled || string.IsNullOrWhiteSpace(txt.text))
                        continue;

                    string piece = txt.text.Trim();
                    if (!lineStarted)
                    {
                        if (_sb.Length > 0) _sb.Append('\n');
                        _sb.Append("- ");
                        lineStarted = true;
                    }
                    else
                    {
                        _sb.Append("  ");
                    }
                    _sb.Append(piece);
                }

                if (lineStarted) added++;
            }

            _tmpScanBuffer.Clear();
            return _sb.ToString();
        }

        // =====================================================================
        // VISOR MICRO-ALERTS (Low O2 Pulse + 5.5s Task Toast)
        // =====================================================================

        private void TriggerToast(string header, string message, bool isComplete)
        {
            if (_toastHeaderText == null || _toastBodyText == null)
                return;

            _toastHeaderText.text = header;
            _toastHeaderText.color = isComplete ? ColHealth : ColAccent;
            _toastBodyText.text = message.Trim();
            if (_toastFrameImg != null)
            {
                _toastFrameImg.color = isComplete
                    ? new Color(0.05f, 0.22f, 0.14f, 0.88f)
                    : new Color(0.04f, 0.14f, 0.22f, 0.88f);
            }
            _toastTimer = ToastDuration;
        }

        private void UpdateVisorAlerts(bool uiOpen)
        {
            if (_visorRoot == null || _visorCanvas == null)
                return;

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam == null || uiOpen)
            {
                SetVisorActive(false);
                if (_toastTimer > 0f) _toastTimer = Mathf.Max(0f, _toastTimer - Time.unscaledDeltaTime);
                return;
            }

            bool lowO2 = !_lastO2Infinite && _lastO2Ratio < 0.15f;
            bool hasToast = _toastTimer > 0f;

            if (hasToast)
            {
                _toastTimer = Mathf.Max(0f, _toastTimer - Time.unscaledDeltaTime);
            }

            bool showAny = lowO2 || hasToast;
            SetVisorActive(showAny);
            if (!showAny)
                return;

            if (_visorRoot.parent != cam.transform)
            {
                _visorRoot.SetParent(cam.transform, false);
                _visorRoot.localPosition = new Vector3(0f, 0f, 0.65f);
                _visorRoot.localRotation = Quaternion.identity;
            }
            if (_visorCanvas.worldCamera != cam)
            {
                _visorCanvas.worldCamera = cam;
            }

            if (_lowO2Group != null)
            {
                _lowO2Group.gameObject.SetActive(lowO2);
                if (lowO2)
                {
                    float pulse = 0.45f + 0.55f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 7.5f));
                    _lowO2Group.alpha = pulse;
                    if (_lowO2Text != null)
                    {
                        int pct = Mathf.CeilToInt(_lastO2Ratio * 100f);
                        if (pct != _lastLowO2Pct)
                        {
                            _lastLowO2Pct = pct;
                            _lowO2Text.text = $"LOW OXYGEN  {pct}%";
                        }
                    }
                }
            }

            if (_toastGroup != null)
            {
                _toastGroup.gameObject.SetActive(hasToast);
                if (hasToast)
                {
                    float elapsed = ToastDuration - _toastTimer;
                    float alpha = elapsed < 0.25f
                        ? (elapsed / 0.25f)
                        : (_toastTimer < 0.8f ? (_toastTimer / 0.8f) : 1f);
                    _toastGroup.alpha = Mathf.Clamp01(alpha);
                }
            }
        }

        // =====================================================================
        // VANILLA HUD NON-DESTRUCTIVE SUPPRESSION
        // =====================================================================

        private void SyncVanillaHudSuppression(bool hideForWrist)
        {
            if (hideForWrist && (!_hudBaseCollected || !_worldStatusCollected) && Time.unscaledTime >= _nextVanillaHudCheckTime)
            {
                _nextVanillaHudCheckTime = Time.unscaledTime + 0.5f;
                CollectVanillaHudGroups();
            }

            if (_vanillaSuppressedGroups.Count == 0)
                return;

            if (_vanillaCurrentlyHidden == hideForWrist)
                return;

            _vanillaCurrentlyHidden = hideForWrist;
            ApplySuppressionStateToGroups(hideForWrist);
        }

        private void CollectVanillaHudGroups()
        {
            bool addedAny = false;

            if (!_hudBaseCollected)
            {
                var baseHud = Managers.GetManager<BaseHudHandler>();
                if (baseHud != null)
                {
                    int before = _vanillaSuppressedGroups.Count;
                    AddChildGroups(baseHud.transform, s_HudBaseHideNames);
                    if (_vanillaSuppressedGroups.Count > before)
                    {
                        _hudBaseCollected = true;
                        addedAny = true;
                    }
                }
            }

            if (!_worldStatusCollected)
            {
                var displayers = FindObjectsByType<WorldUnitsDisplayer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int i = 0; i < displayers.Length; i++)
                {
                    var w = displayers[i];
                    if (w == null) continue;
                    if (!w.gameObject.name.Equals("CanvasWorldStatus", StringComparison.OrdinalIgnoreCase) &&
                        w.GetComponent<VRCanvasHandler>() == null)
                        continue;

                    int before = _vanillaSuppressedGroups.Count;
                    AddChildGroups(w.transform, s_WorldStatusHideNames);
                    if (_vanillaSuppressedGroups.Count > before)
                    {
                        _worldStatusCollected = true;
                        addedAny = true;
                    }
                }
            }

            if (addedAny && _vanillaCurrentlyHidden)
            {
                ApplySuppressionStateToGroups(true);
            }
        }

        private void ApplySuppressionStateToGroups(bool hide)
        {
            float targetAlpha = hide ? 0f : 1f;
            for (int i = _vanillaSuppressedGroups.Count - 1; i >= 0; i--)
            {
                var cg = _vanillaSuppressedGroups[i];
                if (cg == null)
                {
                    _vanillaSuppressedGroups.RemoveAt(i);
                    continue;
                }
                cg.alpha = targetAlpha;
                cg.blocksRaycasts = !hide;
                cg.interactable = !hide;
            }
        }

        private void AddChildGroups(Transform root, string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                Transform? child = root.Find(names[i]);
                if (child == null)
                    continue;

                var cg = child.GetComponent<CanvasGroup>() ?? child.gameObject.AddComponent<CanvasGroup>();
                _vanillaSuppressedGroups.Add(cg);
            }
        }

        private void RestoreVanillaHudElements()
        {
            for (int i = 0; i < _vanillaSuppressedGroups.Count; i++)
            {
                var cg = _vanillaSuppressedGroups[i];
                if (cg == null) continue;
                cg.alpha = 1f;
                cg.blocksRaycasts = true;
                cg.interactable = true;
            }
            _vanillaCurrentlyHidden = false;
        }

        // =====================================================================
        // PROCEDURAL UI & GEOMETRY CONSTRUCTION
        // =====================================================================

        private void BuildWatchHierarchy()
        {
            var rootGo = new GameObject("VRWristWatch_Root");
            DontDestroyOnLoad(rootGo);
            _watchRoot = rootGo.transform;

            // 1. Sleek physical wrist cuff (thin flattened band + glowing emitter bezel)
            var cuffHolder = new GameObject("Cuff");
            cuffHolder.transform.SetParent(_watchRoot, false);
            _cuffVisual = cuffHolder.transform;

            var band = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            band.name = "Band";
            band.transform.SetParent(_cuffVisual, false);
            band.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            band.transform.localScale = new Vector3(0.068f, 0.013f, 0.052f);
            ApplyPrimitiveMaterial(band, s_CuffMaterial);

            var bezel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bezel.name = "EmitterBezel";
            bezel.transform.SetParent(_cuffVisual, false);
            bezel.transform.localPosition = new Vector3(0f, 0.027f, 0f);
            bezel.transform.localScale = new Vector3(0.026f, 0.004f, 0.018f);
            ApplyPrimitiveMaterial(bezel, s_EmitterMaterial);

            VRGameContext.StripColliders(cuffHolder);

            // 2. Hologram container
            var holoGo = new GameObject("HologramRoot");
            holoGo.transform.SetParent(_watchRoot, false);
            _holoRoot = holoGo.transform;

            // 3. Main Watch Canvas (440 x 280 px)
            var watchGo = new GameObject("WatchCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            watchGo.transform.SetParent(_holoRoot, false);
            _watchCanvas = watchGo.GetComponent<Canvas>();
            _watchCanvas.renderMode = RenderMode.WorldSpace;
            _watchCanvas.overrideSorting = true;
            _watchCanvas.sortingOrder = 50;

            _watchRect = watchGo.GetComponent<RectTransform>();
            _watchRect.sizeDelta = new Vector2(440f, 280f);
            _watchRect.localScale = Vector3.one * WatchCanvasScale;
            _watchGroup = watchGo.GetComponent<CanvasGroup>();
            _watchGroup.blocksRaycasts = false;

            var bgImg = CreateImage(watchGo.transform, "BG", s_PanelSprite, ColBgDark, s_HoloUiMaterial);
            StretchFill(bgImg.rectTransform);

            // Header bar (44 px)
            var header = CreateImage(watchGo.transform, "Header", s_WhiteSprite, ColHeaderBg, s_HoloUiMaterial);
            SetAnchorBox(header.rectTransform, 0f, 1f, 1f, 1f, 4f, -46f, -4f, -4f);

            (_btnVitalsRect, _btnVitalsImg) = CreateHeaderTab(header.transform, "TabVitals", "VITALS", 6f, 92f);
            (_btnTerraRect, _btnTerraImg) = CreateHeaderTab(header.transform, "TabTerra", "TERRA", 104f, 92f);
            (_btnWingRect, _btnWingImg) = CreateHeaderTab(header.transform, "TabWing", "TASKS", 202f, 88f);

            _compassText = CreateText(header.transform, "Compass", "---", 22f, TextAlignmentOptions.Right, ColAccent);
            SetAnchorBox(_compassText.rectTransform, 0f, 0f, 1f, 1f, 296f, 2f, -12f, -2f);

            // Page 0: VITALS
            _pageVitals = new GameObject("PageVitals", typeof(RectTransform));
            _pageVitals.transform.SetParent(watchGo.transform, false);
            SetAnchorBox(_pageVitals.GetComponent<RectTransform>(), 0f, 0f, 1f, 1f, 8f, 8f, -8f, -50f);

            (_o2Fill, _o2Text) = CreateRadialGauge(_pageVitals.transform, "O2", "O2", new Vector2(-132f, 22f), ColO2);
            (_waterFill, _waterText) = CreateRadialGauge(_pageVitals.transform, "H2O", "H2O", new Vector2(0f, 22f), ColWater);
            (_healthFill, _healthText) = CreateRadialGauge(_pageVitals.transform, "HP", "HP", new Vector2(132f, 22f), ColHealth);

            // Optional Toxic slim bar
            _toxicRow = new GameObject("ToxicRow", typeof(RectTransform));
            _toxicRow.transform.SetParent(_pageVitals.transform, false);
            SetAnchorBox(_toxicRow.GetComponent<RectTransform>(), 0f, 0f, 1f, 0f, 10f, 44f, -10f, 66f);
            var toxTrack = CreateImage(_toxicRow.transform, "Track", s_WhiteSprite, ColTrack, s_HoloUiMaterial);
            StretchFill(toxTrack.rectTransform);
            _toxicFill = CreateImage(_toxicRow.transform, "Fill", s_WhiteSprite, ColToxic, s_HoloUiMaterial);
            StretchFill(_toxicFill.rectTransform);
            _toxicFill.type = Image.Type.Filled;
            _toxicFill.fillMethod = Image.FillMethod.Horizontal;
            _toxicText = CreateText(_toxicRow.transform, "Label", "TOX 0", 16f, TextAlignmentOptions.Center, ColTextMain);
            StretchFill(_toxicText.rectTransform);
            _toxicRow.SetActive(false);

            // Bottom Footer (Coords + Ti)
            var footer = CreateImage(_pageVitals.transform, "Footer", s_WhiteSprite, ColHeaderBg, s_HoloUiMaterial);
            SetAnchorBox(footer.rectTransform, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 38f);
            _coordsText = CreateText(footer.transform, "Coords", "0:0:0", 20f, TextAlignmentOptions.Left, ColTextDim);
            SetAnchorBox(_coordsText.rectTransform, 0f, 0f, 0.55f, 1f, 12f, 0f, -4f, 0f);
            _tiFooterText = CreateText(footer.transform, "Ti", "0 Ti", 22f, TextAlignmentOptions.Right, ColAccent);
            SetAnchorBox(_tiFooterText.rectTransform, 0.5f, 0f, 1f, 1f, 4f, 0f, -12f, 0f);

            // Page 1: TERRAFORMATION
            _pageTerra = new GameObject("PageTerra", typeof(RectTransform));
            _pageTerra.transform.SetParent(watchGo.transform, false);
            SetAnchorBox(_pageTerra.GetComponent<RectTransform>(), 0f, 0f, 1f, 1f, 12f, 10f, -12f, -52f);

            _stageNameText = CreateText(_pageTerra.transform, "Stage", "Terraformation", 24f, TextAlignmentOptions.Left, ColTextMain);
            SetAnchorBox(_stageNameText.rectTransform, 0f, 1f, 0.62f, 1f, 0f, -34f, 0f, 0f);
            _tiBigText = CreateText(_pageTerra.transform, "TiBig", "0 Ti", 24f, TextAlignmentOptions.Right, ColAccent);
            SetAnchorBox(_tiBigText.rectTransform, 0.60f, 1f, 1f, 1f, 0f, -34f, 0f, 0f);

            var progTrack = CreateImage(_pageTerra.transform, "ProgTrack", s_WhiteSprite, ColTrack, s_HoloUiMaterial);
            SetAnchorBox(progTrack.rectTransform, 0f, 1f, 1f, 1f, 0f, -56f, 0f, -40f);
            _stageProgressFill = CreateImage(progTrack.transform, "ProgFill", s_WhiteSprite, ColAccent, s_HoloUiMaterial);
            StretchFill(_stageProgressFill.rectTransform);
            _stageProgressFill.type = Image.Type.Filled;
            _stageProgressFill.fillMethod = Image.FillMethod.Horizontal;

            _stageProgressText = CreateText(_pageTerra.transform, "ProgText", "0%", 17f, TextAlignmentOptions.Center, ColTextDim);
            SetAnchorBox(_stageProgressText.rectTransform, 0f, 1f, 1f, 1f, 0f, -82f, 0f, -58f);

            _unitO2Text = CreateUnitCellBox(_pageTerra.transform, "UnitO2", 0f, 0.5f, 0.48f, 0.96f, ColO2);
            _unitHeatText = CreateUnitCellBox(_pageTerra.transform, "UnitHeat", 0.52f, 0.5f, 1f, 0.96f, new Color(1f, 0.58f, 0.25f, 1f));
            _unitPressText = CreateUnitCellBox(_pageTerra.transform, "UnitPress", 0f, 0f, 0.48f, 0.46f, new Color(0.75f, 0.62f, 1f, 1f));
            _unitBioText = CreateUnitCellBox(_pageTerra.transform, "UnitBio", 0.52f, 0f, 1f, 0.46f, ColHealth);

            BuildTouchHintVisuals(watchGo.transform);

            // 4. Holographic Side Wing (Tasks & Pinned Recipes)
            var wingGo = new GameObject("WingCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            wingGo.transform.SetParent(_holoRoot, false);
            _wingCanvas = wingGo.GetComponent<Canvas>();
            _wingCanvas.renderMode = RenderMode.WorldSpace;
            _wingCanvas.overrideSorting = true;
            _wingCanvas.sortingOrder = 50;

            _wingRect = wingGo.GetComponent<RectTransform>();
            _wingRect.sizeDelta = new Vector2(340f, 260f);
            _wingRect.localScale = Vector3.one * WatchCanvasScale;
            _wingGroup = wingGo.GetComponent<CanvasGroup>();
            _wingGroup.blocksRaycasts = false;

            var wingBg = CreateImage(wingGo.transform, "WingBG", s_PanelSprite, ColBgDark, s_HoloUiMaterial);
            StretchFill(wingBg.rectTransform);
            var wingBgLayout = wingBg.gameObject.AddComponent<LayoutElement>();
            wingBgLayout.ignoreLayout = true;

            var wingLayout = wingGo.AddComponent<VerticalLayoutGroup>();
            wingLayout.padding = new RectOffset(14, 14, 12, 12);
            wingLayout.spacing = 8f;
            wingLayout.childControlWidth = true;
            wingLayout.childControlHeight = true;
            wingLayout.childForceExpandWidth = true;
            wingLayout.childForceExpandHeight = false;

            (_tasksSection, _tasksBodyText) = CreateWingSection(wingGo.transform, "OBJECTIVES", ColAccent);
            (_pinsSection, _pinsBodyText) = CreateWingSection(wingGo.transform, "PINNED RECIPES", ColHealth);

            SetActivePage(0);
            RefreshTabVisuals();
            rootGo.SetActive(false);
        }

        private void BuildVisorHierarchy()
        {
            var rootGo = new GameObject("VRVisorAlerts_Root");
            DontDestroyOnLoad(rootGo);
            _visorRoot = rootGo.transform;

            var canvasGo = new GameObject("VisorCanvas", typeof(RectTransform), typeof(Canvas));
            canvasGo.transform.SetParent(_visorRoot, false);
            _visorCanvas = canvasGo.GetComponent<Canvas>();
            _visorCanvas.renderMode = RenderMode.WorldSpace;
            _visorCanvas.overrideSorting = true;
            _visorCanvas.sortingOrder = 950;

            var rt = canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(900f, 520f);
            rt.localScale = Vector3.one * 0.00055f;

            // Low O2 bottom peripheral warning
            var lowO2Go = new GameObject("LowO2Alert", typeof(RectTransform), typeof(CanvasGroup));
            lowO2Go.transform.SetParent(canvasGo.transform, false);
            SetAnchorBox(lowO2Go.GetComponent<RectTransform>(), 0.5f, 0f, 0.5f, 0f, -180f, 18f, 180f, 70f);
            _lowO2Group = lowO2Go.GetComponent<CanvasGroup>();
            var lowBg = CreateImage(lowO2Go.transform, "BG", s_PanelSprite, new Color(0.45f, 0.05f, 0.05f, 0.85f), s_VisorUiMaterial);
            StretchFill(lowBg.rectTransform);
            _lowO2Text = CreateText(lowO2Go.transform, "Text", "LOW OXYGEN", 28f, TextAlignmentOptions.Center, ColWarn);
            StretchFill(_lowO2Text.rectTransform);
            lowO2Go.SetActive(false);

            // Task Update Toast (top periphery, 5.5s)
            var toastGo = new GameObject("TaskToast", typeof(RectTransform), typeof(CanvasGroup));
            toastGo.transform.SetParent(canvasGo.transform, false);
            SetAnchorBox(toastGo.GetComponent<RectTransform>(), 0.5f, 1f, 0.5f, 1f, -260f, -110f, 260f, -18f);
            _toastGroup = toastGo.GetComponent<CanvasGroup>();
            _toastFrameImg = CreateImage(toastGo.transform, "BG", s_PanelSprite, new Color(0.04f, 0.14f, 0.22f, 0.88f), s_VisorUiMaterial);
            StretchFill(_toastFrameImg.rectTransform);

            _toastHeaderText = CreateText(toastGo.transform, "Header", "NEW OBJECTIVE", 19f, TextAlignmentOptions.Center, ColAccent);
            SetAnchorBox(_toastHeaderText.rectTransform, 0f, 1f, 1f, 1f, 12f, -34f, -12f, -6f);

            _toastBodyText = CreateText(toastGo.transform, "Body", string.Empty, 23f, TextAlignmentOptions.Center, ColTextMain);
            SetAnchorBox(_toastBodyText.rectTransform, 0f, 0f, 1f, 1f, 14f, 8f, -14f, -34f);
            _toastBodyText.enableAutoSizing = true;
            _toastBodyText.fontSizeMin = 15f;
            _toastBodyText.fontSizeMax = 23f;
            toastGo.SetActive(false);

            rootGo.SetActive(false);
        }

        private void BuildFingerTip()
        {
            _fingerTipGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _fingerTipGo.name = "VRWatchFingerTip";
            DontDestroyOnLoad(_fingerTipGo);
            _fingerTipGo.transform.localScale = Vector3.one * 0.013f;
            VRGameContext.StripColliders(_fingerTipGo);
            ApplyPrimitiveMaterial(_fingerTipGo, s_FingerTipMaterial);
            if (_fingerTipGo.TryGetComponent<Renderer>(out var tipRenderer))
            {
                tipRenderer.sortingOrder = 100;
            }
            _fingerTipGo.SetActive(false);
        }

        private void BuildTouchHintVisuals(Transform watchCanvasTransform)
        {
            // Soft holographic touch cursor projected onto the watch screen surface
            if (s_TouchReticleSprite == null)
                s_TouchReticleSprite = CreateRingSprite(64);

            var retGo = new GameObject("TouchReticle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            retGo.transform.SetParent(watchCanvasTransform, false);
            _touchReticleRt = retGo.GetComponent<RectTransform>();
            _touchReticleRt.anchorMin = new Vector2(0.5f, 0.5f);
            _touchReticleRt.anchorMax = new Vector2(0.5f, 0.5f);
            _touchReticleRt.pivot = new Vector2(0.5f, 0.5f);
            _touchReticleRt.sizeDelta = new Vector2(24f, 24f);
            _touchReticleImg = retGo.GetComponent<Image>();
            _touchReticleImg.sprite = s_TouchReticleSprite;
            _touchReticleImg.color = new Color(0.35f, 0.95f, 1f, 0f);
            _touchReticleImg.raycastTarget = false;
            if (s_HoloUiMaterial != null) _touchReticleImg.material = s_HoloUiMaterial;
            retGo.SetActive(false);
        }

        private static Sprite CreateRingSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            float half = (size - 1) * 0.5f;
            float outerR = half - 1f;
            float innerR = outerR * 0.62f;
            var pixels = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half));
                    float a = 0f;
                    if (d <= outerR && d >= innerR)
                    {
                        float edgeOut = Mathf.Clamp01((outerR - d) * 1.2f);
                        float edgeIn = Mathf.Clamp01((d - innerR) * 1.2f);
                        a = Mathf.Min(edgeOut, edgeIn);
                    }
                    else if (d < innerR * 0.35f)
                    {
                        a = 0.85f; // tiny center dot
                    }
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }

        private void UpdateTouchReticle(Vector3 fingerWorldPos)
        {
            if (_touchReticleRt == null || _touchReticleImg == null || _watchCanvas == null)
                return;

            if (_visibilityAlpha < 0.35f)
            {
                if (_touchReticleRt.gameObject.activeSelf)
                    _touchReticleRt.gameObject.SetActive(false);
                return;
            }

            var canvasRt = _watchCanvas.GetComponent<RectTransform>();
            Vector3 local = canvasRt.InverseTransformPoint(fingerWorldPos);
            float scale = Mathf.Max(0.0001f, canvasRt.lossyScale.z);
            float distMeters = Mathf.Abs(local.z) * scale;

            Rect rect = canvasRt.rect;
            const float pad = 40f;
            bool withinBounds =
                distMeters <= ReticleAppearDistance &&
                local.x >= rect.xMin - pad && local.x <= rect.xMax + pad &&
                local.y >= rect.yMin - pad && local.y <= rect.yMax + pad;

            if (!withinBounds)
            {
                if (_touchReticleRt.gameObject.activeSelf)
                    _touchReticleRt.gameObject.SetActive(false);
                return;
            }

            if (!_touchReticleRt.gameObject.activeSelf)
                _touchReticleRt.gameObject.SetActive(true);

            // t = 0 far (18 cm), t = 1 touching screen (<= 2.2 cm)
            float t = 1f - Mathf.InverseLerp(ReticleTouchDistance, ReticleAppearDistance, distMeters);
            float pxSize = Mathf.Lerp(32f, 13f, t);

            _touchReticleRt.anchoredPosition3D = new Vector3(
                Mathf.Clamp(local.x, rect.xMin, rect.xMax),
                Mathf.Clamp(local.y, rect.yMin, rect.yMax),
                -1.5f);
            _touchReticleRt.sizeDelta = new Vector2(pxSize, pxSize);
            _touchReticleImg.color = Color.Lerp(
                new Color(0.28f, 0.88f, 1f, 0.32f),
                new Color(0.92f, 1f, 1f, 0.98f),
                t);
        }

        private (RectTransform, Image) CreateHeaderTab(Transform parent, string name, string label, float leftX, float width)
        {
            var img = CreateImage(parent, name, s_WhiteSprite, ColTabIdle, s_HoloUiMaterial);
            SetAnchorBox(img.rectTransform, 0f, 0f, 0f, 1f, leftX, 4f, leftX + width, -4f);
            var txt = CreateText(img.transform, "Text", label, 18f, TextAlignmentOptions.Center, ColTextMain);
            StretchFill(txt.rectTransform);
            return (img.rectTransform, img);
        }

        private (Image fill, TMP_Text valText) CreateRadialGauge(Transform parent, string name, string title, Vector2 pos, Color fillColor)
        {
            var holder = new GameObject("Gauge_" + name, typeof(RectTransform));
            holder.transform.SetParent(parent, false);
            var rt = holder.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(114f, 114f);
            rt.anchoredPosition = pos;

            var track = CreateImage(holder.transform, "Track", s_RingSprite, ColTrack, s_HoloUiMaterial);
            StretchFill(track.rectTransform);

            var fill = CreateImage(holder.transform, "Fill", s_RingSprite, fillColor, s_HoloUiMaterial);
            StretchFill(fill.rectTransform);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Radial360;
            fill.fillOrigin = (int)Image.Origin360.Top;
            fill.fillClockwise = true;
            fill.fillAmount = 1f;

            var valTxt = CreateText(holder.transform, "Value", "100", 28f, TextAlignmentOptions.Center, ColTextMain);
            SetAnchorBox(valTxt.rectTransform, 0f, 0.35f, 1f, 0.82f, 0f, 0f, 0f, 0f);

            var lblTxt = CreateText(holder.transform, "Title", title, 16f, TextAlignmentOptions.Center, fillColor);
            SetAnchorBox(lblTxt.rectTransform, 0f, 0.14f, 1f, 0.42f, 0f, 0f, 0f, 0f);

            return (fill, valTxt);
        }

        private TMP_Text CreateUnitCellBox(Transform parent, string name, float ax0, float ay0, float ax1, float ay1, Color accent)
        {
            var box = CreateImage(parent, name, s_WhiteSprite, ColHeaderBg, s_HoloUiMaterial);
            var rt = box.rectTransform;
            rt.anchorMin = new Vector2(ax0, ay0 * 0.58f);
            rt.anchorMax = new Vector2(ax1, ay1 * 0.58f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var txt = CreateText(box.transform, "Text", "--", 18f, TextAlignmentOptions.Center, accent);
            SetAnchorBox(txt.rectTransform, 0f, 0f, 1f, 1f, 6f, 4f, -6f, -4f);
            txt.enableAutoSizing = true;
            txt.fontSizeMin = 13f;
            txt.fontSizeMax = 18f;
            return txt;
        }

        private (GameObject section, TMP_Text body) CreateWingSection(Transform parent, string title, Color headerColor)
        {
            var sec = new GameObject("Sec_" + title, typeof(RectTransform));
            sec.transform.SetParent(parent, false);
            var vlg = sec.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var header = CreateText(sec.transform, "Header", title, 18f, TextAlignmentOptions.Left, headerColor);
            var hLe = header.gameObject.AddComponent<LayoutElement>();
            hLe.preferredHeight = 24f;

            var body = CreateText(sec.transform, "Body", string.Empty, 16f, TextAlignmentOptions.TopLeft, ColTextMain);
            body.textWrappingMode = TextWrappingModes.Normal;
            body.overflowMode = TextOverflowModes.Ellipsis;
            var bLe = body.gameObject.AddComponent<LayoutElement>();
            bLe.flexibleHeight = 1f;

            sec.SetActive(false);
            return (sec, body);
        }

        private void TryApplyGameFont()
        {
            if (_cachedBaseHud == null) _cachedBaseHud = Managers.GetManager<BaseHudHandler>();
            TMP_FontAsset? targetFont = _cachedBaseHud != null && _cachedBaseHud.textPositionDecoration != null
                ? _cachedBaseHud.textPositionDecoration.font
                : null;

            if (targetFont == null)
            {
                if (_gameFont == null && TMP_Settings.defaultFontAsset != null)
                {
                    targetFont = TMP_Settings.defaultFontAsset;
                }
                else
                {
                    return;
                }
            }
            else
            {
                _fontApplied = true;
            }

            if (_gameFont == targetFont)
                return;

            _gameFont = targetFont;
            ApplyFontToSubtree(_watchRoot, _gameFont, overlayZTestAlways: false);
            ApplyFontToSubtree(_visorRoot, _gameFont, overlayZTestAlways: true);
        }

        private void ApplyFontToSubtree(Transform? root, TMP_FontAsset font, bool overlayZTestAlways)
        {
            if (root == null) return;
            var texts = root.GetComponentsInChildren<TMP_Text>(true);

            Material? targetMat = null;
            if (font.material != null)
            {
                if (overlayZTestAlways)
                {
                    DestroyMat(ref _visorFontMaterial);
                    _visorFontMaterial = new Material(font.material) { hideFlags = HideFlags.HideAndDontSave };
                    _visorFontMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                    _visorFontMaterial.renderQueue = 3960;
                    targetMat = _visorFontMaterial;
                }
                else
                {
                    DestroyMat(ref _watchFontMaterial);
                    _watchFontMaterial = new Material(font.material) { hideFlags = HideFlags.HideAndDontSave };
                    _watchFontMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.LessEqual);
                    _watchFontMaterial.renderQueue = 3060;
                    targetMat = _watchFontMaterial;
                }
            }

            for (int i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t == null) continue;
                t.font = font;

                if (targetMat != null)
                {
                    t.fontSharedMaterial = targetMat;
                }
            }
        }

        private static Image CreateImage(Transform parent, string name, Sprite? sprite, Color color, Material? mat)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            if (mat != null) img.material = mat;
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

        private static void StretchFill(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static void SetAnchorBox(RectTransform rt, float ax0, float ay0, float ax1, float ay1, float left, float bottom, float right, float top)
        {
            rt.anchorMin = new Vector2(ax0, ay0);
            rt.anchorMax = new Vector2(ax1, ay1);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(right, top);
        }

        private static void ApplyPrimitiveMaterial(GameObject go, Material? mat)
        {
            if (go.TryGetComponent<Renderer>(out var r))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (mat != null) r.sharedMaterial = mat;
            }
        }

        private void SetWatchActive(bool active)
        {
            if (_watchRoot != null && _watchRoot.gameObject.activeSelf != active)
                _watchRoot.gameObject.SetActive(active);
        }

        private void SetVisorActive(bool active)
        {
            if (_visorRoot != null && _visorRoot.gameObject.activeSelf != active)
                _visorRoot.gameObject.SetActive(active);
        }

        private void SetFingerTipActive(bool active)
        {
            if (_fingerTipGo != null && _fingerTipGo.activeSelf != active)
                _fingerTipGo.SetActive(active);
        }

        // =====================================================================
        // PROCEDURAL SPRITE & MATERIAL GENERATION
        // =====================================================================

        private static void EnsureStaticAssets()
        {
            if (s_RingSprite == null) s_RingSprite = GenerateRingSprite(128);
            if (s_PanelSprite == null) s_PanelSprite = GeneratePanelSprite(64);
            if (s_WhiteSprite == null) s_WhiteSprite = GenerateWhiteSprite();

            if (s_HoloUiMaterial == null)
            {
                Shader? uiShader = VRShaderFixup.FindShader("UI/Default", "Sprites/Default");
                if (uiShader != null)
                {
                    s_HoloUiMaterial = new Material(uiShader)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        renderQueue = 3050
                    };
                    s_HoloUiMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.LessEqual);

                    s_VisorUiMaterial = new Material(uiShader)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        renderQueue = 3950
                    };
                    s_VisorUiMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                }
            }

            if (s_CuffMaterial == null)
            {
                Shader? lit = VRShaderFixup.GetNativeUrpShader();
                if (lit != null)
                {
                    s_CuffMaterial = new Material(lit) { hideFlags = HideFlags.HideAndDontSave };
                    if (s_CuffMaterial.HasProperty(BaseColorID)) s_CuffMaterial.SetColor(BaseColorID, new Color(0.14f, 0.17f, 0.21f, 1f));
                    if (s_CuffMaterial.HasProperty(ColorID)) s_CuffMaterial.SetColor(ColorID, new Color(0.14f, 0.17f, 0.21f, 1f));

                    s_EmitterMaterial = new Material(lit) { hideFlags = HideFlags.HideAndDontSave };
                    if (s_EmitterMaterial.HasProperty(BaseColorID)) s_EmitterMaterial.SetColor(BaseColorID, ColAccent);
                    if (s_EmitterMaterial.HasProperty(EmissionColorID))
                    {
                        s_EmitterMaterial.EnableKeyword("_EMISSION");
                        s_EmitterMaterial.SetColor(EmissionColorID, ColAccent * 1.6f);
                    }
                }
            }

            if (s_FingerTipMaterial == null)
            {
                Shader? tipShader = VRShaderFixup.FindShader("Sprites/Default", "UI/Default");
                if (tipShader != null)
                {
                    s_FingerTipMaterial = new Material(tipShader)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        renderQueue = 3200
                    };
                    if (s_FingerTipMaterial.HasProperty(ColorID)) s_FingerTipMaterial.SetColor(ColorID, new Color(0.35f, 0.95f, 1f, 0.85f));
                }
            }
        }

        private static Sprite GenerateRingSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            float center = (size - 1) * 0.5f;
            float outer = size * 0.47f;
            float inner = size * 0.35f;
            float mid = (outer + inner) * 0.5f;
            float halfW = (outer - inner) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - center, dy = y - center;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float edge = Mathf.Abs(dist - mid) - halfW;
                    float alpha = Mathf.Clamp01(0.75f - edge);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply(false, false);

            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static Sprite GeneratePanelSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool border = x < 2 || x >= size - 2 || y < 2 || y >= size - 2;
                    tex.SetPixel(x, y, border ? new Color(0.38f, 0.92f, 1f, 1f) : Color.white);
                }
            }
            tex.Apply(false, false);

            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(4, 4, 4, 4));
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static Sprite GenerateWhiteSprite()
        {
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color[16];
            for (int i = 0; i < 16; i++) pixels[i] = Color.white;
            tex.SetPixels(pixels);
            tex.Apply(false, false);

            var sprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }
    }
}