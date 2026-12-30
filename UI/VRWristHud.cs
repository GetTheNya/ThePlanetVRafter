using System;
using System.Collections.Generic;
using BepInEx.Logging;
using HarmonyLib;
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
        public static bool IsHoveringScrollableWing => _instance != null && _instance._isHoveringScrollableWing;

        // Shared procedural sprites & materials
        private static Sprite? s_RingSprite;
        private static Sprite? s_PanelSprite;
        private static Sprite? s_WhiteSprite;
        private static Sprite? s_ArrowSprite;
        private static Sprite? s_MenuIconSprite;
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
        private static readonly Color ColTabDisabled = new Color(0.24f, 0.26f, 0.29f, 0.72f);
        private static readonly Color ColTabDisabledHover = new Color(0.34f, 0.37f, 0.41f, 0.88f);
        private static readonly Color ColTrack = new Color(0.12f, 0.22f, 0.30f, 0.55f);
        private static readonly Color ColO2 = new Color(0.18f, 0.90f, 1.0f, 1f);
        private static readonly Color ColWater = new Color(0.28f, 0.65f, 1.0f, 1f);
        private static readonly Color ColHealth = new Color(0.30f, 0.92f, 0.50f, 1f);
        private static readonly Color ColWarn = new Color(1.0f, 0.28f, 0.22f, 1f);
        private static readonly Color ColToxic = new Color(0.75f, 0.92f, 0.20f, 1f);
        private static readonly Color ColTextMain = new Color(0.92f, 0.97f, 1.0f, 1f);
        private static readonly Color ColTextDim = new Color(0.62f, 0.78f, 0.88f, 0.92f);
        private static readonly Color ColTextDisabled = new Color(0.62f, 0.65f, 0.68f, 0.85f);
        private static readonly Color ColAccent = new Color(0.32f, 0.90f, 1.0f, 1f);
        private static readonly Color ColAlertAmber = new Color(1.0f, 0.72f, 0.22f, 1f);
        private static readonly Color ColVisorAlertRedBg = new Color(0.45f, 0.05f, 0.05f, 0.85f);
        private static readonly Color ColVisorAlertWaterBg = new Color(0.05f, 0.16f, 0.36f, 0.82f);
        private static readonly Color ColVisorAlertHealthBg = new Color(0.34f, 0.20f, 0.04f, 0.82f);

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
        private RectTransform? _btnMapRect;
        private Image? _btnMapImg;
        private TMP_Text? _btnMapText;
        private RectTransform? _btnMenuRect;
        private Image? _btnMenuImg;
        private Image? _btnMenuIconImg;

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
        private RectTransform? _wingViewportRt;
        private RectTransform? _wingContentRt;
        private GameObject? _wingScrollRail;
        private RectTransform? _wingScrollTrackRt;
        private RectTransform? _wingScrollThumbRt;
        private RectTransform? _btnWingUpRect;
        private Image? _btnWingUpImg;
        private RectTransform? _btnWingDownRect;
        private Image? _btnWingDownImg;
        private GameObject? _tasksSection;
        private Transform? _tasksRowsRoot;
        private GameObject? _pinsSection;
        private Transform? _pinsRowsRoot;
        private bool _wingEnabled = true;
        private bool _wingHasContent;
        private bool _wingLayoutDirty;
        private float _wingViewportHeight = 240f;
        private float _wingContentHeight;
        private float _wingScrollY;
        private float _wingScrollTarget;
        private float _wingMaxScroll;
        private bool _isHoveringScrollableWing;

        // Vanilla sprite caches for authentic task & pinned recipe icons
        private Sprite? _vanillaTaskBadgeSprite;
        private Sprite? _vanillaPinBadgeSprite;
        private Sprite? _vanillaSlotLinesSprite;

        // Canonical Right-wrist watch pose (mirrored by offSign = -1 for Left wrist, +1 for Right wrist)
        private static readonly Vector3 WatchRootCanonicalPos = new Vector3(0.0131f, 0.0613f, -0.0690f);
        private static readonly Vector3 WatchRootCanonicalEuler = new Vector3(42.53f, 0.21f, -88.77f);

        // Dial-facing gaze thresholds (hysteresis prevents flicker at the edge)
        private const float GazeDialDotOpen = 0.62f;   // watch dial (+Y) facing eye (~52° cone)
        private const float GazeDialDotClose = 0.45f;  // (~63° cone)
        private const float GazeLookDotOpen = 0.76f;   // player looking at watch (~40° cone)
        private const float GazeLookDotClose = 0.62f;  // (~52° cone)
        private const float GazeMaxDistance = 0.75f;

        // Projected touch-hint reticles on WatchCanvas and WingCanvas
        private const float ReticleAppearDistance = 0.18f;
        private const float ReticleTouchDistance = 0.022f;
        private RectTransform? _touchReticleRt;
        private Image? _touchReticleImg;
        private RectTransform? _wingTouchReticleRt;
        private Image? _wingTouchReticleImg;

        // Fingertip pointer & gesture state
        private GameObject? _fingerTipGo;
        private bool _isInteractingWithWatch;
        private bool _tipWasTouching;
        private bool _tipSwipeTracking;
        private float _tipSwipeStartX;
        private bool _wingWasTouching;
        private bool _wingDragTracking;
        private float _wingDragLastY;
        private float _wingScrollAccum;
        private float _lastGestureTime;
        private bool _prevDomTrigger;
        private int _hoveredButton = -1; // 0=Vitals, 1=Terra, 2=Wing, 3=WingUp, 4=WingDown, 5=Map, 6=Menu
        private int _activePage; // 0=Vitals, 1=Terra
        private bool _hasMapSatellite;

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
        private Image? _lowO2Bg;
        private TMP_Text? _lowO2Text;
        private CanvasGroup? _lowWaterGroup;
        private Image? _lowWaterBg;
        private TMP_Text? _lowWaterText;
        private CanvasGroup? _lowHealthGroup;
        private Image? _lowHealthBg;
        private TMP_Text? _lowHealthText;
        private CanvasGroup? _toastGroup;
        private TMP_Text? _toastHeaderText;
        private TMP_Text? _toastBodyText;
        private Image? _toastFrameImg;
        private float _toastTimer;
        private const int VisorCanvasSortingOrder = 30500;
        private const int VisorPanelRenderQueue = 4216;
        private const int VisorFontRenderQueue = 4218;
        private const float ToastDuration = 5.5f;
        private const float LowO2EnterRatio = 0.20f;
        private const float LowO2ExitRatio = 0.22f;
        private const float LowWaterEnterRatio = 0.15f;
        private const float LowWaterExitRatio = 0.17f;
        private const float LowHealthEnterRatio = 0.15f;
        private const float LowHealthExitRatio = 0.17f;
        private const float CriticalAlertRatio = 0.05f;

        private readonly struct TaskSnapshotEntry : IEquatable<TaskSnapshotEntry>
        {
            public readonly string Text;
            public readonly Sprite? ItemSprite;
            public readonly Sprite? BadgeSprite;

            public TaskSnapshotEntry(string text, Sprite? itemSprite, Sprite? badgeSprite)
            {
                Text = text;
                ItemSprite = itemSprite;
                BadgeSprite = badgeSprite;
            }

            public bool Equals(TaskSnapshotEntry other) =>
                string.Equals(Text, other.Text, StringComparison.Ordinal) &&
                ItemSprite == other.ItemSprite &&
                BadgeSprite == other.BadgeSprite;
        }

        private readonly struct PinSlotEntry : IEquatable<PinSlotEntry>
        {
            public readonly Group Ingredient;
            public readonly bool Available;

            public PinSlotEntry(Group ingredient, bool available)
            {
                Ingredient = ingredient;
                Available = available;
            }

            public bool Equals(PinSlotEntry other) =>
                Ingredient == other.Ingredient && Available == other.Available;
        }

        // Throttled polling caches
        private float _nextDataPollTime;
        private float _nextWingPollTime;
        private float _nextVanillaHudCheckTime;
        private readonly Dictionary<Group, int> _pinHaveCounts = new Dictionary<Group, int>(32);
        private readonly Dictionary<Group, int> _pinUsedCounts = new Dictionary<Group, int>(16);
        private readonly List<TaskSnapshotEntry> _prevTasks = new List<TaskSnapshotEntry>(8);
        private readonly List<TaskSnapshotEntry> _currTasks = new List<TaskSnapshotEntry>(8);
        private readonly List<Group> _prevPinRecipes = new List<Group>(6);
        private readonly List<Group> _currPinRecipes = new List<Group>(6);
        private readonly List<int> _prevPinSlotCounts = new List<int>(6);
        private readonly List<int> _currPinSlotCounts = new List<int>(6);
        private readonly List<PinSlotEntry> _prevPinSlots = new List<PinSlotEntry>(24);
        private readonly List<PinSlotEntry> _currPinSlots = new List<PinSlotEntry>(24);
        private int _lastCompassDeg = int.MinValue;
        private string _lastCoordsStr = string.Empty;
        private float _lastO2Ratio = 1f;
        private bool _lastO2Infinite;
        private int _lastO2Displayed = int.MinValue;
        private int _lastO2Max = 100;
        private float _lastWaterRatio = 1f;
        private bool _lastWaterInfinite;
        private int _lastWaterDisplayed = int.MinValue;
        private int _lastWaterMax = 100;
        private float _lastHealthRatio = 1f;
        private bool _lastHealthInfinite;
        private int _lastHealthDisplayed = int.MinValue;
        private int _lastHealthMax = 100;
        private int _lastToxicDisplayed = int.MinValue;
        private int _lastLowO2Val = -1;
        private int _lastLowO2Max = -1;
        private int _lastLowWaterVal = -1;
        private int _lastLowWaterMax = -1;
        private int _lastLowHealthVal = -1;
        private int _lastLowHealthMax = -1;
        private bool _lowO2Active;
        private bool _lowWaterActive;
        private bool _lowHealthActive;
        private string _lastTiStr = string.Empty;
        private TerraformStage? _lastStageCur;
        private TerraformStage? _lastStageNext;
        private int _lastStagePctTenths = int.MinValue;

        private BaseHudHandler? _cachedBaseHud;
        private CanvasCompass? _cachedCompass;
        private WorldUnitsHandler? _cachedWuh;
        private TerraformStagesHandler? _cachedTsh;
        private GridLayoutGroup? _cachedTutorialGrid;
        private CanvasPinedRecipes? _cachedPins;

        private static AccessTools.FieldRef<CanvasPinedRecipes, List<Group>>? s_PinnedGroupsRef;
        private static bool s_PinnedGroupsRefAttempted;

        // Non-destructive CanvasGroup list for suppressed vanilla HUD sub-objects
        private readonly List<CanvasGroup> _vanillaSuppressedGroups = new List<CanvasGroup>(12);
        private bool _hudBaseCollected;
        private bool _worldStatusCollected;
        private bool _vanillaCurrentlyHidden;

        private static readonly string[] s_CompassDirs = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        private static readonly string[] s_HudBaseHideNames =
        {
            "Gauges", "UiGaugeToxic", "UiGaugeDamages", "Position", "Crosshair",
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
            if (_instance == null)
                return;

            _instance.TriggerToast(header, message, isComplete);
        }

        public static void NotifyPinsChanged()
        {
            if (_instance == null)
                return;

            _instance._nextWingPollTime = 0f;
        }

        internal static bool TryGetPinnedGroups(CanvasPinedRecipes? pins, out List<Group>? groups)
        {
            groups = null;
            if (pins == null)
                return false;

            if (!s_PinnedGroupsRefAttempted)
            {
                s_PinnedGroupsRefAttempted = true;
                try
                {
                    s_PinnedGroupsRef = AccessTools.FieldRefAccess<CanvasPinedRecipes, List<Group>>("_groupsAdded");
                }
                catch (Exception ex)
                {
                    _log?.LogWarning($"[VRWristHud] Failed to bind CanvasPinedRecipes._groupsAdded: {ex.Message}");
                }
            }

            if (s_PinnedGroupsRef == null)
                return false;

            groups = s_PinnedGroupsRef(pins);
            return groups != null;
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
                _prevTasks.Clear();
                _currTasks.Clear();
                _prevPinRecipes.Clear();
                _currPinRecipes.Clear();
                _prevPinSlotCounts.Clear();
                _currPinSlotCounts.Clear();
                _prevPinSlots.Clear();
                _currPinSlots.Clear();
                _vanillaTaskBadgeSprite = null;
                _vanillaPinBadgeSprite = null;
                _vanillaSlotLinesSprite = null;
                _wingScrollY = 0f;
                _wingScrollTarget = 0f;
                _wingMaxScroll = 0f;
                _wingHasContent = false;
                _wingLayoutDirty = false;
                _isHoveringScrollableWing = false;
                ClearWingChildren(_tasksRowsRoot);
                ClearWingChildren(_pinsRowsRoot);
                _lastCoordsStr = string.Empty;
                _lastCompassDeg = int.MinValue;
                _lastO2Displayed = int.MinValue;
                _lastWaterDisplayed = int.MinValue;
                _lastHealthDisplayed = int.MinValue;
                _lastToxicDisplayed = int.MinValue;
                _lastO2Ratio = 1f;
                _lastO2Infinite = false;
                _lastO2Max = 100;
                _lastWaterRatio = 1f;
                _lastWaterInfinite = false;
                _lastWaterMax = 100;
                _lastHealthRatio = 1f;
                _lastHealthInfinite = false;
                _lastHealthMax = 100;
                _lastLowO2Val = -1;
                _lastLowO2Max = -1;
                _lastLowWaterVal = -1;
                _lastLowWaterMax = -1;
                _lastLowHealthVal = -1;
                _lastLowHealthMax = -1;
                _lowO2Active = false;
                _lowWaterActive = false;
                _lowHealthActive = false;
                _lastTiStr = string.Empty;
                _lastStageCur = null;
                _lastStageNext = null;
                _lastStagePctTenths = int.MinValue;
                _cachedBaseHud = null;
                _cachedCompass = null;
                _cachedWuh = null;
                _cachedTsh = null;
                _cachedTutorialGrid = null;
                _cachedPins = null;
                _isInteractingWithWatch = false;
                VRMultitoolController.RequestHolster = false;
            }
        }

        private void DestroyVisuals()
        {
            if (_watchRoot != null) { Destroy(_watchRoot.gameObject); _watchRoot = null; }
            _touchReticleRt = null;
            _touchReticleImg = null;
            _wingTouchReticleRt = null;
            _wingTouchReticleImg = null;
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
            DestroySpriteWithTexture(ref s_ArrowSprite);
            DestroySpriteWithTexture(ref s_MenuIconSprite);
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
            bool uiOpen = VRGameContext.IsAnyWindowOrMenuOpen();

            SyncVanillaHudSuppression(enabled);

            if (!enabled)
            {
                SetWatchActive(false);
                SetFingerTipActive(false);
                _isInteractingWithWatch = false;
                _isHoveringScrollableWing = false;
                VRMultitoolController.RequestHolster = false;

                if (_toastTimer > 0f)
                {
                    if (_visorRoot == null)
                    {
                        BuildVisorHierarchy();
                        _fontApplied = false;
                        if (_gameFont != null)
                        {
                            ApplyFontToSubtree(_visorRoot, _gameFont, overlayZTestAlways: true);
                        }
                    }
                    if (!_fontApplied)
                    {
                        TryApplyGameFont();
                    }
                    UpdateVisorAlerts(uiOpen, allowVitalAlerts: false);
                }
                else
                {
                    SetVisorActive(false);
                }
                return;
            }

            if (_watchRoot == null)
            {
                BuildWatchHierarchy();
                _fontApplied = false;
                _gameFont = null;
                _prevTasks.Clear();
                _prevPinRecipes.Clear();
                _prevPinSlotCounts.Clear();
                _prevPinSlots.Clear();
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
                if (_gameFont != null)
                {
                    ApplyFontToSubtree(_visorRoot, _gameFont, overlayZTestAlways: true);
                }
                _lastLowO2Val = -1;
                _lastLowO2Max = -1;
                _lastLowWaterVal = -1;
                _lastLowWaterMax = -1;
                _lastLowHealthVal = -1;
                _lastLowHealthMax = -1;
            }

            if (_fingerTipGo == null)
            {
                BuildFingerTip();
            }

            if (!_fontApplied)
            {
                TryApplyGameFont();
            }

            bool teleportAiming = VRTeleportController.IsAiming;

            UpdateWatchTransformAndGlance(uiOpen, teleportAiming);

            float now = Time.unscaledTime;
            bool watchVisible = _visibilityAlpha > 0.02f;
            if (now >= _nextDataPollTime)
            {
                _nextDataPollTime = now + 0.2f; // 5 Hz, matching PlayerGaugesHandler
                PollVitalsAndWorldData(watchVisible);
            }

            if (watchVisible && now >= _nextWingPollTime)
            {
                _nextWingPollTime = now + 0.35f;
                PollTasksAndPins();
            }

            SyncWingVisibilityAndLayout();
            UpdateProximityInteraction(uiOpen, teleportAiming);
            UpdateWingScroll();
            UpdateVisorAlerts(uiOpen, allowVitalAlerts: true);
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

            bool showWatchRoot = !uiOpen && !teleportAiming && !VREmoteController.IsActive;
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
                _wingCanvas.transform.localPosition = new Vector3(-offSign * 0.168f, 0f, -0.014f);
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
            }
        }

        private void SyncWingVisibilityAndLayout()
        {
            if (_wingCanvas == null || _wingGroup == null)
                return;

            bool showWing = _visibilityAlpha > 0.01f && _wingEnabled && _wingHasContent;
            if (_wingCanvas.gameObject.activeSelf != showWing)
            {
                _wingCanvas.gameObject.SetActive(showWing);
            }

            if (showWing)
            {
                _wingGroup.alpha = _visibilityAlpha;
                if (_wingLayoutDirty && _wingCanvas.gameObject.activeInHierarchy)
                {
                    RebuildWingLayout();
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

            if (uiOpen || teleportAiming || building || VRBuildWheel.IsOpen || domHand == null || _watchRect == null || _visibilityAlpha < 0.35f)
            {
                _isInteractingWithWatch = false;
                _isHoveringScrollableWing = false;
                _tipWasTouching = false;
                _tipSwipeTracking = false;
                _wingWasTouching = false;
                _wingDragTracking = false;
                _prevDomTrigger = VRControllerInput.ReadTriggerPressed(VRControllerManager.DominantNode, VRControllerManager.DominantDevice);
                SetHoveredButton(-1);
                SetFingerTipActive(false);
                if (_touchReticleRt != null && _touchReticleRt.gameObject.activeSelf)
                    _touchReticleRt.gameObject.SetActive(false);
                if (_wingTouchReticleRt != null && _wingTouchReticleRt.gameObject.activeSelf)
                    _wingTouchReticleRt.gameObject.SetActive(false);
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

            bool wingVisible = _wingCanvas != null && _wingCanvas.gameObject.activeSelf && _wingRect != null;
            var watchHit = EvaluateTouchReticle(_watchRect, tipWorld);
            var wingHit = wingVisible ? EvaluateTouchReticle(_wingRect, tipWorld) : default;

            bool showWatchReticle = watchHit.Valid && (!wingHit.Valid || watchHit.DistMeters <= wingHit.DistMeters);
            bool showWingReticle = wingHit.Valid && !showWatchReticle;

            ApplyTouchReticle(_touchReticleRt, _touchReticleImg, showWatchReticle, watchHit);
            ApplyTouchReticle(_wingTouchReticleRt, _wingTouchReticleImg, showWingReticle, wingHit);

            float distToWatch = Vector3.Distance(tipWorld, _watchRect.position);
            float distToWing = wingVisible ? Vector3.Distance(tipWorld, _wingRect!.position) : float.MaxValue;
            float distToHolo = Mathf.Min(distToWatch, distToWing);

            float threshold = _isInteractingWithWatch ? HolsterExitDist : HolsterEnterDist;
            _isInteractingWithWatch = distToHolo <= threshold;
            VRMultitoolController.RequestHolster = _isInteractingWithWatch;

            bool domTrigger = VRControllerInput.ReadTriggerPressed(VRControllerManager.DominantNode, VRControllerManager.DominantDevice);
            bool triggerJustPressed = domTrigger && !_prevDomTrigger;
            _prevDomTrigger = domTrigger;

            if (!_isInteractingWithWatch)
            {
                _isHoveringScrollableWing = false;
                _tipWasTouching = false;
                _tipSwipeTracking = false;
                _wingWasTouching = false;
                _wingDragTracking = false;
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
            bool inPanelBounds = Mathf.Abs(localTip.x) <= 251f && Mathf.Abs(localTip.y) <= 155f;

            Vector3 wingLocalTip = wingVisible ? _wingRect!.InverseTransformPoint(tipWorld) : Vector3.zero;
            float absWingZ = Mathf.Abs(wingLocalTip.z);
            bool wingCanScroll = wingVisible && _wingMaxScroll > 1f;
            bool inWingBounds = wingVisible && _wingRect!.rect.Contains((Vector2)wingLocalTip);
            bool inWingPadBounds = wingVisible &&
                wingLocalTip.x >= _wingRect!.rect.xMin - 24f && wingLocalTip.x <= _wingRect.rect.xMax + 24f &&
                wingLocalTip.y >= _wingRect.rect.yMin - 24f && wingLocalTip.y <= _wingRect.rect.yMax + 24f;
            _isHoveringScrollableWing = wingCanScroll && inWingPadBounds && absWingZ < 160f;

            // Detect hovered header / wing scroll button
            int hovered = -1;
            if (absZ < 95f)
            {
                if (IsPointInRect(_btnVitalsRect, tipWorld)) hovered = 0;
                else if (IsPointInRect(_btnTerraRect, tipWorld)) hovered = 1;
                else if (IsPointInRect(_btnWingRect, tipWorld)) hovered = 2;
                else if (IsPointInRect(_btnMapRect, tipWorld)) hovered = 5;
                else if (IsPointInRect(_btnMenuRect, tipWorld)) hovered = 6;
            }
            if (hovered < 0 && wingCanScroll && absWingZ < 95f)
            {
                if (IsPointInRect(_btnWingUpRect, tipWorld)) hovered = 3;
                else if (IsPointInRect(_btnWingDownRect, tipWorld)) hovered = 4;
            }
            SetHoveredButton(hovered);

            // Optional trigger tap while pointing at a watch or wing button
            float now = Time.unscaledTime;
            bool touching = inPanelBounds && absZ < 24f;
            bool touchingWing = inWingBounds && absWingZ < 24f;
            if (triggerJustPressed && hovered >= 0 && now - _lastGestureTime > 0.20f)
            {
                ExecuteWatchButton(hovered);
                _lastGestureTime = now;
                _tipWasTouching = touching;
                _wingWasTouching = touchingWing;
                return;
            }

            // Physical fingertip tap & horizontal swipe across WatchCanvas
            if (touching && !_tipWasTouching && now - _lastGestureTime > 0.30f)
            {
                if ((hovered >= 0 && hovered <= 2) || hovered == 5 || hovered == 6)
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

            // Physical fingertip tap & vertical touch-drag scrolling on WingCanvas
            if (wingCanScroll && touchingWing && !_wingWasTouching && now - _lastGestureTime > 0.22f)
            {
                if (hovered == 3 || hovered == 4)
                {
                    ExecuteWatchButton(hovered);
                    _lastGestureTime = now;
                }
                else
                {
                    _wingDragTracking = true;
                    _wingDragLastY = wingLocalTip.y;
                    _wingScrollAccum = 0f;
                }
            }
            else if (wingCanScroll && inWingBounds && absWingZ < 42f && _wingDragTracking)
            {
                float dy = wingLocalTip.y - _wingDragLastY;
                _wingDragLastY = wingLocalTip.y;
                if (Mathf.Abs(dy) > 0.05f)
                {
                    _wingScrollTarget = Mathf.Clamp(_wingScrollTarget + dy, 0f, _wingMaxScroll);
                    _wingScrollY = _wingScrollTarget;
                    ApplyWingScrollVisuals();
                    _wingScrollAccum += Mathf.Abs(dy);
                    if (_wingScrollAccum >= 26f)
                    {
                        _wingScrollAccum = 0f;
                        VRHaptics.PulseUiSliderTick(domNode);
                    }
                }
            }
            else if (!wingCanScroll || (!touchingWing && absWingZ > 45f))
            {
                _wingDragTracking = false;
            }

            _tipWasTouching = touching;
            _wingWasTouching = touchingWing;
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
                case 3:
                    _wingScrollTarget = Mathf.Clamp(_wingScrollTarget - 85f, 0f, _wingMaxScroll);
                    break;
                case 4:
                    _wingScrollTarget = Mathf.Clamp(_wingScrollTarget + 85f, 0f, _wingMaxScroll);
                    break;
                case 5:
                    VRControllerManager.SuppressActiveLaserTriggerUntilRelease();
                    Patches.MapPatches.TryOpenMapFromWrist();
                    break;
                case 6:
                    VRInputManager.TryOpenPauseMenuFromWrist();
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
            if (_btnWingUpImg != null)
                _btnWingUpImg.color = _hoveredButton == 3 ? ColTabHover : ColTabIdle;
            if (_btnWingDownImg != null)
                _btnWingDownImg.color = _hoveredButton == 4 ? ColTabHover : ColTabIdle;
            if (_btnMapImg != null)
            {
                if (_hasMapSatellite)
                {
                    _btnMapImg.color = _hoveredButton == 5
                        ? ColTabHover
                        : (Patches.MapPatches.IsMapWindowOpen() ? ColTabActive : ColTabIdle);
                }
                else
                {
                    _btnMapImg.color = _hoveredButton == 5 ? ColTabDisabledHover : ColTabDisabled;
                }
            }
            if (_btnMapText != null)
                _btnMapText.color = _hasMapSatellite ? ColTextMain : ColTextDisabled;
            if (_btnMenuImg != null)
                _btnMenuImg.color = _hoveredButton == 6 ? ColTabHover : ColTabIdle;
            if (_btnMenuIconImg != null)
                _btnMenuIconImg.color = _hoveredButton == 6 ? Color.white : ColTextMain;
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

        private void PollVitalsAndWorldData(bool watchVisible)
        {
            // 1. Oxygen
            var o2 = PlayerGaugeOxygen.Instance;
            if (o2 != null && o2.gaugeSlider != null && o2.gaugeSlider.maxValue > 0.01f && _o2Fill != null && _o2Text != null)
            {
                bool inf = o2.infitinityContainer != null && o2.infitinityContainer.activeSelf;
                float val = o2.gaugeSlider.value;
                float max = o2.gaugeSlider.maxValue;
                float ratio = inf ? 1f : Mathf.Clamp01(val / max);
                _lastO2Ratio = ratio;
                _lastO2Infinite = inf;
                _lastO2Max = Mathf.Max(1, Mathf.CeilToInt(max));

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
            if (water != null && water.gaugeSlider != null && water.gaugeSlider.maxValue > 0.01f && _waterFill != null && _waterText != null)
            {
                bool inf = water.infitinityContainer != null && water.infitinityContainer.activeSelf;
                float val = water.gaugeSlider.value;
                float max = water.gaugeSlider.maxValue;
                float ratio = inf ? 1f : Mathf.Clamp01(val / max);
                _lastWaterRatio = ratio;
                _lastWaterInfinite = inf;
                _lastWaterMax = Mathf.Max(1, Mathf.CeilToInt(max));

                _waterFill.fillAmount = ratio;
                _waterFill.color = (!inf && ratio < 0.2f) ? ColWarn : ColWater;

                int dispVal = inf ? -1 : Mathf.Max(0, Mathf.CeilToInt(val));
                if (dispVal != _lastWaterDisplayed)
                {
                    _lastWaterDisplayed = dispVal;
                    _waterText.text = inf ? "∞" : dispVal.ToString();
                }
            }

            // 3. Health / Food
            var health = PlayerGaugeHealth.Instance;
            if (health != null && health.gaugeSlider != null && health.gaugeSlider.maxValue > 0.01f && _healthFill != null && _healthText != null)
            {
                bool inf = health.infitinityContainer != null && health.infitinityContainer.activeSelf;
                float val = health.gaugeSlider.value;
                float max = health.gaugeSlider.maxValue;
                float ratio = inf ? 1f : Mathf.Clamp01(val / max);
                _lastHealthRatio = ratio;
                _lastHealthInfinite = inf;
                _lastHealthMax = Mathf.Max(1, Mathf.CeilToInt(max));

                _healthFill.fillAmount = ratio;
                _healthFill.color = (!inf && ratio < 0.3f) ? ColWarn : ColHealth;

                int dispVal = inf ? -1 : Mathf.Max(0, Mathf.CeilToInt(val));
                if (dispVal != _lastHealthDisplayed)
                {
                    _lastHealthDisplayed = dispVal;
                    _healthText.text = inf ? "∞" : dispVal.ToString();
                }
            }

            if (!watchVisible)
                return;

            // 4. Toxic / Environmental Damages (PlayerGaugeToxic was replaced by PlayerGaugeDamages)
            if (_toxicRow != null && _toxicFill != null && _toxicText != null)
            {
                var gaugesHandler = VRGameContext.GetActivePlayer()?.GetPlayerGaugesHandler();
                float dmgVal = gaugesHandler != null ? gaugesHandler.GetPlayerDamagesValue() : 0f;
                bool showToxic = dmgVal > 0.01f;
                if (_toxicRow.activeSelf != showToxic)
                    _toxicRow.SetActive(showToxic);

                if (showToxic && gaugesHandler != null)
                {
                    _toxicFill.fillAmount = Mathf.Clamp01(gaugesHandler.GetDamagesRatio());

                    int dispVal = Mathf.RoundToInt(dmgVal);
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

            // 8. Map satellite availability (gray MAP button until at least one GPS satellite is launched)
            bool hasMapSatellite = Patches.MapPatches.HasLaunchedMapSatellite();
            if (hasMapSatellite != _hasMapSatellite)
            {
                _hasMapSatellite = hasMapSatellite;
                RefreshTabVisuals();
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
            var th = Managers.GetManager<TutorialHandler>();
            if (th != null && _cachedTutorialGrid == null)
            {
                _cachedTutorialGrid = th.GetComponentInChildren<GridLayoutGroup>(true);
            }

            if (_cachedPins == null)
            {
                _cachedPins = Managers.GetManager<CanvasPinedRecipes>();
            }

            ResolveVanillaUiSprites(th, _cachedPins);

            bool hasTasks = SyncTasksSection(th);
            bool hasPins = SyncPinsSection(_cachedPins);
            _wingHasContent = hasTasks || hasPins;

            if (_tasksSection != null && _tasksSection.activeSelf != hasTasks)
            {
                _tasksSection.SetActive(hasTasks);
                _wingLayoutDirty = true;
            }
            if (_pinsSection != null && _pinsSection.activeSelf != hasPins)
            {
                _pinsSection.SetActive(hasPins);
                _wingLayoutDirty = true;
            }
        }

        private bool SyncTasksSection(TutorialHandler? th)
        {
            _currTasks.Clear();
            if (th != null && th.gameObject.activeInHierarchy && _cachedTutorialGrid != null)
            {
                Transform gt = _cachedTutorialGrid.transform;
                for (int i = 0; i < gt.childCount; i++)
                {
                    var child = gt.GetChild(i);
                    if (child == null || !child.gameObject.activeSelf)
                        continue;

                    if (child.TryGetComponent<InformationDisplayer>(out var info))
                    {
                        string text = info.textPlaceHolder != null ? info.textPlaceHolder.text.Trim() : string.Empty;
                        if (string.IsNullOrEmpty(text))
                            continue;

                        Sprite? itemSprite = (info.imageContainer != null &&
                                              info.imageContainer.sprite != null &&
                                              info.imageContainer.color.a > 0.05f)
                            ? info.imageContainer.sprite
                            : null;
                        Sprite? badgeSprite = (info.iconContainer != null && info.iconContainer.sprite != null)
                            ? info.iconContainer.sprite
                            : _vanillaTaskBadgeSprite;

                        _currTasks.Add(new TaskSnapshotEntry(text, itemSprite, badgeSprite));
                    }
                }
            }

            bool changed = _currTasks.Count != _prevTasks.Count;
            if (!changed)
            {
                for (int i = 0; i < _currTasks.Count; i++)
                {
                    if (!_currTasks[i].Equals(_prevTasks[i]))
                    {
                        changed = true;
                        break;
                    }
                }
            }

            if (changed)
            {
                _prevTasks.Clear();
                for (int i = 0; i < _currTasks.Count; i++)
                    _prevTasks.Add(_currTasks[i]);

                RebuildTaskCards();
                _wingLayoutDirty = true;
            }

            return _prevTasks.Count > 0;
        }

        private bool SyncPinsSection(CanvasPinedRecipes? pins)
        {
            _currPinRecipes.Clear();
            _currPinSlotCounts.Clear();
            _currPinSlots.Clear();

            if (TryGetPinnedGroups(pins, out var groups) && groups != null && groups.Count > 0)
            {
                _pinHaveCounts.Clear();
                var player = VRGameContext.GetActivePlayer();
                var backpack = player != null ? player.GetPlayerBackpack() : null;
                var inv = backpack != null ? backpack.GetInventory() : null;
                if (inv != null)
                {
                    var items = inv.GetInsideWorldObjects();
                    if (items != null)
                    {
                        for (int i = 0; i < items.Count; i++)
                        {
                            var wo = items[i];
                            if (wo == null) continue;
                            var g = wo.GetGroup();
                            if (g == null) continue;
                            _pinHaveCounts.TryGetValue(g, out int count);
                            _pinHaveCounts[g] = count + 1;
                        }
                    }
                }

                // Track how many units of each material are already consumed per recipe slot (matching Inventory.ItemsContainsStatus)
                for (int i = 0; i < groups.Count; i++)
                {
                    var recipeGroup = groups[i];
                    if (recipeGroup == null) continue;

                    _currPinRecipes.Add(recipeGroup);
                    var recipe = recipeGroup.GetRecipe();
                    var ingredients = recipe != null ? recipe.GetIngredientsGroupInRecipe() : null;
                    int slotCount = 0;

                    if (ingredients != null && ingredients.Count > 0)
                    {
                        _pinUsedCounts.Clear();
                        for (int k = 0; k < ingredients.Count; k++)
                        {
                            var ing = ingredients[k];
                            if (ing == null) continue;
                            _pinHaveCounts.TryGetValue(ing, out int haveTotal);
                            _pinUsedCounts.TryGetValue(ing, out int used);
                            bool avail = haveTotal > used;
                            if (avail) _pinUsedCounts[ing] = used + 1;
                            _currPinSlots.Add(new PinSlotEntry(ing, avail));
                            slotCount++;
                        }
                    }
                    _currPinSlotCounts.Add(slotCount);
                }
            }

            bool changed = _currPinRecipes.Count != _prevPinRecipes.Count ||
                           _currPinSlots.Count != _prevPinSlots.Count;
            if (!changed)
            {
                for (int i = 0; i < _currPinRecipes.Count; i++)
                {
                    if (_currPinRecipes[i] != _prevPinRecipes[i] ||
                        _currPinSlotCounts[i] != _prevPinSlotCounts[i])
                    {
                        changed = true;
                        break;
                    }
                }
            }
            if (!changed)
            {
                for (int i = 0; i < _currPinSlots.Count; i++)
                {
                    if (!_currPinSlots[i].Equals(_prevPinSlots[i]))
                    {
                        changed = true;
                        break;
                    }
                }
            }

            if (changed)
            {
                _prevPinRecipes.Clear();
                _prevPinSlotCounts.Clear();
                _prevPinSlots.Clear();
                for (int i = 0; i < _currPinRecipes.Count; i++)
                {
                    _prevPinRecipes.Add(_currPinRecipes[i]);
                    _prevPinSlotCounts.Add(_currPinSlotCounts[i]);
                }
                for (int i = 0; i < _currPinSlots.Count; i++)
                {
                    _prevPinSlots.Add(_currPinSlots[i]);
                }

                RebuildPinCards();
                _wingLayoutDirty = true;
            }

            return _prevPinRecipes.Count > 0;
        }

        private void RebuildTaskCards()
        {
            if (_tasksRowsRoot == null)
                return;

            ClearWingChildren(_tasksRowsRoot);

            for (int i = 0; i < _prevTasks.Count; i++)
            {
                var entry = _prevTasks[i];
                var cardImg = CreateImage(_tasksRowsRoot, "TaskCard", s_PanelSprite, ColHeaderBg, s_HoloUiMaterial);
                var hlg = cardImg.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(6, 6, 5, 5);
                hlg.spacing = 7f;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;

                Sprite? mainSprite = entry.ItemSprite ?? entry.BadgeSprite;
                if (mainSprite != null)
                {
                    var iconSlot = CreateImage(
                        cardImg.transform,
                        "IconSlot",
                        s_PanelSprite,
                        new Color(0.26f, 0.42f, 0.52f, 0.68f),
                        s_HoloUiMaterial);
                    var slotLe = iconSlot.gameObject.AddComponent<LayoutElement>();
                    slotLe.minWidth = 28f;
                    slotLe.preferredWidth = 28f;
                    slotLe.minHeight = 28f;
                    slotLe.preferredHeight = 28f;

                    Color iconTint = entry.ItemSprite != null ? Color.white : ColAccent;
                    var mainIcon = CreateImage(iconSlot.transform, "Icon", mainSprite, iconTint, s_HoloUiMaterial);
                    SetAnchorBox(mainIcon.rectTransform, 0f, 0f, 1f, 1f, 3f, 3f, -3f, -3f);
                    mainIcon.preserveAspect = true;

                    if (entry.ItemSprite != null && entry.BadgeSprite != null)
                    {
                        var mini = CreateImage(iconSlot.transform, "Badge", entry.BadgeSprite, ColAccent, s_HoloUiMaterial);
                        SetAnchorBox(mini.rectTransform, 1f, 0f, 1f, 0f, -12f, 1f, -1f, 12f);
                        mini.preserveAspect = true;
                    }
                }

                var label = CreateText(cardImg.transform, "Label", entry.Text, 15f, TextAlignmentOptions.MidlineLeft, ColTextMain);
                label.richText = true;
                label.lineSpacing = 8f;
                label.textWrappingMode = TextWrappingModes.Normal;
                ApplyWatchTextStyle(label);
                var labelLe = label.gameObject.AddComponent<LayoutElement>();
                labelLe.flexibleWidth = 1f;
                labelLe.minHeight = 28f;
            }
        }

        private void RebuildPinCards()
        {
            if (_pinsRowsRoot == null)
                return;

            ClearWingChildren(_pinsRowsRoot);

            int slotOffset = 0;
            for (int i = 0; i < _prevPinRecipes.Count; i++)
            {
                var recipeGroup = _prevPinRecipes[i];
                int slotCount = _prevPinSlotCounts[i];

                var cardImg = CreateImage(_pinsRowsRoot, "PinCard", s_PanelSprite, new Color(0.15f, 0.25f, 0.34f, 0.94f), s_HoloUiMaterial);
                var vlg = cardImg.gameObject.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(7, 7, 6, 6);
                vlg.spacing = 5f;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = false;

                // Header: pin badge + target recipe icon + localized name
                var headerGo = new GameObject("Header", typeof(RectTransform));
                headerGo.transform.SetParent(cardImg.transform, false);
                var hdrHlg = headerGo.AddComponent<HorizontalLayoutGroup>();
                hdrHlg.spacing = 6f;
                hdrHlg.childControlWidth = true;
                hdrHlg.childControlHeight = true;
                hdrHlg.childForceExpandWidth = false;
                hdrHlg.childForceExpandHeight = false;

                if (_vanillaPinBadgeSprite != null)
                {
                    var badgeWrap = new GameObject("PinBadgeWrap", typeof(RectTransform));
                    badgeWrap.transform.SetParent(headerGo.transform, false);
                    var badgeLe = badgeWrap.AddComponent<LayoutElement>();
                    badgeLe.minWidth = 14f;
                    badgeLe.preferredWidth = 14f;
                    badgeLe.minHeight = 26f;
                    badgeLe.preferredHeight = 26f;

                    var pinBadge = CreateImage(badgeWrap.transform, "PinBadge", _vanillaPinBadgeSprite, ColHealth, s_HoloUiMaterial);
                    SetAnchorBox(pinBadge.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, -7f, -7f, 7f, 7f);
                    pinBadge.preserveAspect = true;
                }

                Sprite? recipeSprite = recipeGroup.GetImage();
                var targetSlot = CreateImage(
                    headerGo.transform,
                    "TargetSlot",
                    s_PanelSprite,
                    new Color(0.32f, 0.50f, 0.56f, 0.72f),
                    s_HoloUiMaterial);
                var targetLe = targetSlot.gameObject.AddComponent<LayoutElement>();
                targetLe.minWidth = 26f;
                targetLe.preferredWidth = 26f;
                targetLe.minHeight = 26f;
                targetLe.preferredHeight = 26f;
                if (recipeSprite != null)
                {
                    var targetIcon = CreateImage(targetSlot.transform, "Icon", recipeSprite, Color.white, s_HoloUiMaterial);
                    SetAnchorBox(targetIcon.rectTransform, 0f, 0f, 1f, 1f, 2f, 2f, -2f, -2f);
                    targetIcon.preserveAspect = true;
                }

                var title = CreateText(headerGo.transform, "Name", Readable.GetGroupName(recipeGroup), 14.5f, TextAlignmentOptions.MidlineLeft, ColTextMain);
                title.textWrappingMode = TextWrappingModes.Normal;
                ApplyWatchTextStyle(title);
                var titleLe = title.gameObject.AddComponent<LayoutElement>();
                titleLe.flexibleWidth = 1f;
                titleLe.minHeight = 26f;

                // Ingredient icon grid (vanilla GroupDisplayer style: lit when available, dimmed when missing)
                if (slotCount > 0)
                {
                    var gridGo = new GameObject("Ingredients", typeof(RectTransform));
                    gridGo.transform.SetParent(cardImg.transform, false);
                    var grid = gridGo.AddComponent<GridLayoutGroup>();
                    grid.cellSize = new Vector2(34f, 34f);
                    grid.spacing = new Vector2(4f, 4f);
                    grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                    grid.constraintCount = 7;

                    for (int k = 0; k < slotCount && (slotOffset + k) < _prevPinSlots.Count; k++)
                    {
                        var slot = _prevPinSlots[slotOffset + k];
                        Color frameCol = slot.Available
                            ? new Color(0.30f, 0.52f, 0.50f, 0.74f)
                            : new Color(0.24f, 0.31f, 0.38f, 0.58f);

                        var cellBg = CreateImage(
                            gridGo.transform,
                            "Ing",
                            s_PanelSprite,
                            frameCol,
                            s_HoloUiMaterial);

                        if (slot.Available && _vanillaSlotLinesSprite != null)
                        {
                            var lines = CreateImage(
                                cellBg.transform,
                                "Lines",
                                _vanillaSlotLinesSprite,
                                new Color(0.50f, 1f, 0.78f, 0.85f),
                                s_HoloUiMaterial);
                            StretchFill(lines.rectTransform);
                        }

                        Sprite? ingSprite = slot.Ingredient.GetImage();
                        if (ingSprite != null)
                        {
                            Color itemCol = slot.Available
                                ? Color.white
                                : new Color(0.75f, 0.78f, 0.82f, 0.50f);
                            var ingImg = CreateImage(cellBg.transform, "Icon", ingSprite, itemCol, s_HoloUiMaterial);
                            SetAnchorBox(ingImg.rectTransform, 0f, 0f, 1f, 1f, 3f, 3f, -3f, -3f);
                            ingImg.preserveAspect = true;
                        }
                    }
                }

                slotOffset += slotCount;
            }
        }

        private void RebuildWingLayout()
        {
            _wingLayoutDirty = false;
            if (_wingContentRt == null || _wingViewportRt == null)
                return;

            // Two passes let horizontal rows resolve widths first, then wrapped TMP_Text and grids report exact height.
            LayoutRebuilder.ForceRebuildLayoutImmediate(_wingContentRt);
            LayoutRebuilder.ForceRebuildLayoutImmediate(_wingContentRt);

            _wingViewportHeight = Mathf.Max(1f, _wingViewportRt.rect.height);
            _wingContentHeight = _wingContentRt.rect.height;
            _wingMaxScroll = Mathf.Max(0f, _wingContentHeight - _wingViewportHeight);

            _wingScrollTarget = Mathf.Clamp(_wingScrollTarget, 0f, _wingMaxScroll);
            _wingScrollY = Mathf.Clamp(_wingScrollY, 0f, _wingMaxScroll);

            if (_wingScrollRail != null)
            {
                bool scrollable = _wingMaxScroll > 1f;
                if (_wingScrollRail.activeSelf != scrollable)
                {
                    _wingScrollRail.SetActive(scrollable);
                }
            }

            ApplyWingScrollVisuals();
        }

        private void UpdateWingScroll()
        {
            if (_wingCanvas == null || !_wingCanvas.gameObject.activeInHierarchy || _wingMaxScroll <= 1f)
            {
                _wingScrollY = 0f;
                _wingScrollTarget = 0f;
                return;
            }

            if (_isHoveringScrollableWing && !VRVehicleController.IsDriving && !_wingDragTracking)
            {
                Vector2 rightStick = VRControllerInput.ReadStick(XRNode.RightHand, VRControllerManager.RightDevice);
                float stickScroll = VRControllerInput.ApplyAxialDeadzone(rightStick.y, VRControllerInput.GetStickDeadzone());
                if (Mathf.Abs(stickScroll) > 0f)
                {
                    _wingScrollTarget = Mathf.Clamp(_wingScrollTarget - stickScroll * 220f * Time.unscaledDeltaTime, 0f, _wingMaxScroll);
                }
            }

            if (!Mathf.Approximately(_wingScrollY, _wingScrollTarget))
            {
                _wingScrollY = Mathf.MoveTowards(_wingScrollY, _wingScrollTarget, 650f * Time.unscaledDeltaTime);
                ApplyWingScrollVisuals();
            }
        }

        private void ApplyWingScrollVisuals()
        {
            if (_wingContentRt != null)
            {
                _wingContentRt.anchoredPosition = new Vector2(0f, _wingScrollY);
            }

            if (_wingScrollTrackRt != null && _wingScrollThumbRt != null && _wingMaxScroll > 1f)
            {
                float trackH = _wingScrollTrackRt.rect.height;
                if (trackH > 1f)
                {
                    float viewH = Mathf.Max(1f, _wingViewportHeight);
                    float contentH = Mathf.Max(viewH, _wingContentHeight);
                    float thumbH = Mathf.Clamp(trackH * (viewH / contentH), 22f, trackH);
                    float norm = Mathf.Clamp01(_wingScrollY / _wingMaxScroll);
                    float travel = trackH - thumbH;
                    _wingScrollThumbRt.sizeDelta = new Vector2(0f, thumbH);
                    _wingScrollThumbRt.anchoredPosition = new Vector2(0f, -norm * travel);
                }
            }
        }

        private void ResolveVanillaUiSprites(TutorialHandler? th, CanvasPinedRecipes? pins)
        {
            if (_vanillaTaskBadgeSprite == null && th != null && th.informationDisplayerGameObject != null)
            {
                if (th.informationDisplayerGameObject.TryGetComponent<InformationDisplayer>(out var info))
                {
                    _vanillaTaskBadgeSprite = info.spriteTutorial;
                    ExtractSlotSprites(info);
                }
            }

            if ((_vanillaPinBadgeSprite == null || _vanillaSlotLinesSprite == null) &&
                pins != null && pins.informationDisplayerGameObject != null)
            {
                if (pins.informationDisplayerGameObject.TryGetComponent<InformationDisplayer>(out var info))
                {
                    if (_vanillaPinBadgeSprite == null) _vanillaPinBadgeSprite = info.spritePin;
                    ExtractSlotSprites(info);
                }
            }
        }

        private void ExtractSlotSprites(InformationDisplayer info)
        {
            if (_vanillaSlotLinesSprite != null)
                return;

            var gl = info.groupList;
            if (gl != null && gl.groupDisplayerGameObject != null &&
                gl.groupDisplayerGameObject.TryGetComponent<GroupDisplayer>(out var gd))
            {
                if (gd.backgroundLines != null)
                    _vanillaSlotLinesSprite = gd.backgroundLines.sprite;
            }
        }

        private static void ClearWingChildren(Transform? root)
        {
            if (root == null)
                return;

            for (int i = root.childCount - 1; i >= 0; i--)
            {
                var child = root.GetChild(i);
                if (child == null) continue;
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
        }

        // =====================================================================
        // VISOR MICRO-ALERTS (Low O2 Pulse + 5.5s Task Toast)
        // =====================================================================

        private void TriggerToast(string header, string message, bool isComplete)
        {
            if (_visorRoot == null)
            {
                BuildVisorHierarchy();
                _fontApplied = false;
                if (_gameFont != null)
                {
                    ApplyFontToSubtree(_visorRoot, _gameFont, overlayZTestAlways: true);
                }
            }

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

        private void UpdateVisorAlerts(bool uiOpen, bool allowVitalAlerts)
        {
            if (_visorRoot == null || _visorCanvas == null)
                return;

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam == null || VRCanvasHandler.IsVideoPlaying)
            {
                SetVisorActive(false);
                if (_toastTimer > 0f) _toastTimer = Mathf.Max(0f, _toastTimer - Time.unscaledDeltaTime);
                return;
            }

            if (allowVitalAlerts)
            {
                _lowO2Active = !_lastO2Infinite && _lastO2Displayed >= 0 &&
                    (_lowO2Active ? _lastO2Ratio < LowO2ExitRatio : _lastO2Ratio < LowO2EnterRatio);
                _lowWaterActive = !_lastWaterInfinite && _lastWaterDisplayed >= 0 &&
                    (_lowWaterActive ? _lastWaterRatio < LowWaterExitRatio : _lastWaterRatio < LowWaterEnterRatio);
                _lowHealthActive = !_lastHealthInfinite && _lastHealthDisplayed >= 0 &&
                    (_lowHealthActive ? _lastHealthRatio < LowHealthExitRatio : _lastHealthRatio < LowHealthEnterRatio);
            }

            bool showVitals = allowVitalAlerts && !uiOpen;
            bool showLowO2 = showVitals && _lowO2Active;
            bool showLowWater = showVitals && _lowWaterActive;
            bool showLowHealth = showVitals && _lowHealthActive;

            bool hasToast = _toastTimer > 0f;
            if (hasToast)
            {
                _toastTimer = Mathf.Max(0f, _toastTimer - Time.unscaledDeltaTime);
            }

            bool showAny = showLowO2 || showLowWater || showLowHealth || hasToast;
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

            UpdateAlertBar(
                _lowO2Group, _lowO2Text, _lowO2Bg,
                showLowO2, critical: true,
                "LOW OXYGEN", _lastO2Displayed, _lastO2Max,
                ref _lastLowO2Val, ref _lastLowO2Max,
                ColVisorAlertRedBg, ColWarn, ColVisorAlertRedBg);

            UpdateAlertBar(
                _lowWaterGroup, _lowWaterText, _lowWaterBg,
                showLowWater, critical: _lastWaterRatio < CriticalAlertRatio,
                "LOW WATER", _lastWaterDisplayed, _lastWaterMax,
                ref _lastLowWaterVal, ref _lastLowWaterMax,
                ColVisorAlertWaterBg, ColWater, ColVisorAlertRedBg);

            UpdateAlertBar(
                _lowHealthGroup, _lowHealthText, _lowHealthBg,
                showLowHealth, critical: _lastHealthRatio < CriticalAlertRatio,
                "LOW HEALTH", _lastHealthDisplayed, _lastHealthMax,
                ref _lastLowHealthVal, ref _lastLowHealthMax,
                ColVisorAlertHealthBg, ColAlertAmber, ColVisorAlertRedBg);

            if (_toastGroup != null)
            {
                if (_toastGroup.gameObject.activeSelf != hasToast)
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

        private static void UpdateAlertBar(
            CanvasGroup? group,
            TMP_Text? textComp,
            Image? bgImg,
            bool active,
            bool critical,
            string label,
            int val,
            int max,
            ref int cachedVal,
            ref int cachedMax,
            Color normalBg,
            Color normalText,
            Color criticalBg)
        {
            if (group == null)
                return;

            if (group.gameObject.activeSelf != active)
                group.gameObject.SetActive(active);

            if (!active)
                return;

            float speed = critical ? 7.5f : 2.8f;
            float minAlpha = critical ? 0.45f : 0.58f;
            group.alpha = minAlpha + (1f - minAlpha) * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * speed));

            if (bgImg != null)
                bgImg.color = critical ? criticalBg : normalBg;

            if (textComp != null)
            {
                textComp.color = critical ? ColWarn : normalText;
                if (val != cachedVal || max != cachedMax)
                {
                    cachedVal = val;
                    cachedMax = max;
                    textComp.text = $"{label}  {val}/{max}";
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
            _watchCanvas.sortingOrder = VRShaderFixup.WristClockSortingOrder;

            _watchRect = watchGo.GetComponent<RectTransform>();
            _watchRect.sizeDelta = new Vector2(472f, 280f);
            _watchRect.localScale = Vector3.one * WatchCanvasScale;
            _watchGroup = watchGo.GetComponent<CanvasGroup>();
            _watchGroup.blocksRaycasts = false;

            var bgImg = CreateImage(watchGo.transform, "BG", s_PanelSprite, ColBgDark, s_HoloUiMaterial);
            StretchFill(bgImg.rectTransform);

            // Header bar (44 px)
            var header = CreateImage(watchGo.transform, "Header", s_WhiteSprite, ColHeaderBg, s_HoloUiMaterial);
            SetAnchorBox(header.rectTransform, 0f, 1f, 1f, 1f, 4f, -46f, -4f, -4f);

            (_btnVitalsRect, _btnVitalsImg, _) = CreateHeaderTab(header.transform, "TabVitals", "VITALS", 6f, 74f);
            (_btnTerraRect, _btnTerraImg, _) = CreateHeaderTab(header.transform, "TabTerra", "TERRA", 85f, 68f);
            (_btnWingRect, _btnWingImg, _) = CreateHeaderTab(header.transform, "TabWing", "TASKS", 158f, 68f);
            (_btnMapRect, _btnMapImg, _btnMapText) = CreateHeaderTab(header.transform, "TabMap", "MAP", 231f, 56f);

            _compassText = CreateText(header.transform, "Compass", "---", 20f, TextAlignmentOptions.Right, ColAccent);
            SetAnchorBox(_compassText.rectTransform, 0f, 0f, 1f, 1f, 292f, 2f, -54f, -2f);
            _compassText.enableAutoSizing = true;
            _compassText.fontSizeMin = 15f;
            _compassText.fontSizeMax = 20f;
            _compassText.textWrappingMode = TextWrappingModes.NoWrap;

            var btnMenuBg = CreateImage(header.transform, "TabMenu", s_WhiteSprite, ColTabIdle, s_HoloUiMaterial);
            SetAnchorBox(btnMenuBg.rectTransform, 1f, 0f, 1f, 1f, -46f, 4f, -6f, -4f);
            var menuIcon = CreateImage(btnMenuBg.transform, "Icon", s_MenuIconSprite, ColTextMain, s_HoloUiMaterial);
            SetAnchorBox(menuIcon.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, -11f, -11f, 11f, 11f);
            menuIcon.preserveAspect = true;
            _btnMenuRect = btnMenuBg.rectTransform;
            _btnMenuImg = btnMenuBg;
            _btnMenuIconImg = menuIcon;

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

            (_touchReticleRt, _touchReticleImg) = CreateTouchReticle(watchGo.transform, "TouchReticle");

            // 4. Holographic Side Wing (Scrollable Tasks & Pinned Recipes with vanilla icons)
            var wingGo = new GameObject("WingCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            wingGo.transform.SetParent(_holoRoot, false);
            _wingCanvas = wingGo.GetComponent<Canvas>();
            _wingCanvas.renderMode = RenderMode.WorldSpace;
            _wingCanvas.overrideSorting = true;
            _wingCanvas.sortingOrder = VRShaderFixup.WristClockSortingOrder;

            _wingRect = wingGo.GetComponent<RectTransform>();
            _wingRect.sizeDelta = new Vector2(340f, 260f);
            _wingRect.localScale = Vector3.one * WatchCanvasScale;
            _wingGroup = wingGo.GetComponent<CanvasGroup>();
            _wingGroup.blocksRaycasts = false;

            var wingBg = CreateImage(wingGo.transform, "WingBG", s_PanelSprite, ColBgDark, s_HoloUiMaterial);
            StretchFill(wingBg.rectTransform);

            // Clipped scroll viewport on the left (296 x 240 px)
            var viewportGo = new GameObject("WingViewport", typeof(RectTransform), typeof(RectMask2D));
            viewportGo.transform.SetParent(wingGo.transform, false);
            _wingViewportRt = viewportGo.GetComponent<RectTransform>();
            SetAnchorBox(_wingViewportRt, 0f, 0f, 1f, 1f, 10f, 10f, -34f, -10f);

            var contentGo = new GameObject("WingContent", typeof(RectTransform));
            contentGo.transform.SetParent(viewportGo.transform, false);
            _wingContentRt = contentGo.GetComponent<RectTransform>();
            _wingContentRt.anchorMin = new Vector2(0f, 1f);
            _wingContentRt.anchorMax = new Vector2(1f, 1f);
            _wingContentRt.pivot = new Vector2(0.5f, 1f);
            _wingContentRt.anchoredPosition = Vector2.zero;
            _wingContentRt.sizeDelta = Vector2.zero;

            var contentVlg = contentGo.AddComponent<VerticalLayoutGroup>();
            contentVlg.spacing = 8f;
            contentVlg.childControlWidth = true;
            contentVlg.childControlHeight = true;
            contentVlg.childForceExpandWidth = true;
            contentVlg.childForceExpandHeight = false;

            var fitter = contentGo.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            (_tasksSection, _tasksRowsRoot) = CreateWingSection(contentGo.transform, "OBJECTIVES", ColAccent);
            (_pinsSection, _pinsRowsRoot) = CreateWingSection(contentGo.transform, "PINNED RECIPES", ColHealth);

            // Right-edge scroll rail (visible only when content overflows viewport)
            _wingScrollRail = new GameObject("WingScrollRail", typeof(RectTransform));
            _wingScrollRail.transform.SetParent(wingGo.transform, false);
            SetAnchorBox(_wingScrollRail.GetComponent<RectTransform>(), 1f, 0f, 1f, 1f, -30f, 10f, -6f, -10f);

            var btnUpBg = CreateImage(_wingScrollRail.transform, "BtnScrollUp", s_PanelSprite, ColTabIdle, s_HoloUiMaterial);
            SetAnchorBox(btnUpBg.rectTransform, 0f, 1f, 1f, 1f, 0f, -26f, 0f, 0f);
            var upArrow = CreateImage(btnUpBg.transform, "Arrow", s_ArrowSprite, ColAccent, s_HoloUiMaterial);
            SetAnchorBox(upArrow.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, -7f, -7f, 7f, 7f);
            upArrow.preserveAspect = true;
            _btnWingUpRect = btnUpBg.rectTransform;
            _btnWingUpImg = btnUpBg;

            var trackImg = CreateImage(_wingScrollRail.transform, "Track", s_WhiteSprite, ColTrack, s_HoloUiMaterial);
            SetAnchorBox(trackImg.rectTransform, 0.5f, 0f, 0.5f, 1f, -3f, 32f, 3f, -32f);
            _wingScrollTrackRt = trackImg.rectTransform;

            var thumbImg = CreateImage(trackImg.transform, "Thumb", s_WhiteSprite, ColAccent, s_HoloUiMaterial);
            thumbImg.rectTransform.anchorMin = new Vector2(0f, 1f);
            thumbImg.rectTransform.anchorMax = new Vector2(1f, 1f);
            thumbImg.rectTransform.pivot = new Vector2(0.5f, 1f);
            thumbImg.rectTransform.anchoredPosition = Vector2.zero;
            thumbImg.rectTransform.sizeDelta = new Vector2(0f, 40f);
            _wingScrollThumbRt = thumbImg.rectTransform;

            var btnDownBg = CreateImage(_wingScrollRail.transform, "BtnScrollDown", s_PanelSprite, ColTabIdle, s_HoloUiMaterial);
            SetAnchorBox(btnDownBg.rectTransform, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 26f);
            var downArrow = CreateImage(btnDownBg.transform, "Arrow", s_ArrowSprite, ColAccent, s_HoloUiMaterial);
            SetAnchorBox(downArrow.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, -7f, -7f, 7f, 7f);
            downArrow.preserveAspect = true;
            downArrow.rectTransform.localScale = new Vector3(1f, -1f, 1f);
            _btnWingDownRect = btnDownBg.rectTransform;
            _btnWingDownImg = btnDownBg;

            _wingScrollRail.SetActive(false);

            (_wingTouchReticleRt, _wingTouchReticleImg) = CreateTouchReticle(wingGo.transform, "WingTouchReticle");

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
            _visorCanvas.sortingOrder = VisorCanvasSortingOrder;

            var rt = canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(900f, 520f);
            rt.localScale = Vector3.one * 0.00055f;

            // Bottom peripheral vitals alerts stack (O2 topmost when multiple are active)
            var stackGo = new GameObject("VisorAlertsStack", typeof(RectTransform));
            stackGo.transform.SetParent(canvasGo.transform, false);
            var stackRt = stackGo.GetComponent<RectTransform>();
            stackRt.anchorMin = new Vector2(0.5f, 0f);
            stackRt.anchorMax = new Vector2(0.5f, 0f);
            stackRt.pivot = new Vector2(0.5f, 0f);
            stackRt.anchoredPosition = new Vector2(0f, 18f);
            stackRt.sizeDelta = new Vector2(390f, 160f);

            var stackVlg = stackGo.AddComponent<VerticalLayoutGroup>();
            stackVlg.childAlignment = TextAnchor.LowerCenter;
            stackVlg.spacing = 6f;
            stackVlg.childControlWidth = true;
            stackVlg.childControlHeight = false;
            stackVlg.childForceExpandWidth = true;
            stackVlg.childForceExpandHeight = false;

            (_lowO2Group, _lowO2Bg, _lowO2Text) = CreateVisorAlertBar(
                stackGo.transform, "LowO2Alert", "LOW OXYGEN", 50f, 26f, ColVisorAlertRedBg, ColWarn);
            (_lowWaterGroup, _lowWaterBg, _lowWaterText) = CreateVisorAlertBar(
                stackGo.transform, "LowWaterAlert", "LOW WATER", 42f, 22f, ColVisorAlertWaterBg, ColWater);
            (_lowHealthGroup, _lowHealthBg, _lowHealthText) = CreateVisorAlertBar(
                stackGo.transform, "LowHealthAlert", "LOW HEALTH", 42f, 22f, ColVisorAlertHealthBg, ColAlertAmber);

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
            _toastBodyText.richText = true;
            SetAnchorBox(_toastBodyText.rectTransform, 0f, 0f, 1f, 1f, 14f, 8f, -14f, -34f);
            _toastBodyText.enableAutoSizing = true;
            _toastBodyText.fontSizeMin = 15f;
            _toastBodyText.fontSizeMax = 23f;
            toastGo.SetActive(false);

            VRGameContext.SetLayerRecursively(rootGo, VRUiOverlayPrimitives.UiLayer);
            rootGo.SetActive(false);
        }

        private static (CanvasGroup group, Image bg, TMP_Text text) CreateVisorAlertBar(
            Transform parent, string name, string defaultText, float height, float fontSize, Color bgColor, Color textColor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(0f, height);

            var group = go.GetComponent<CanvasGroup>();
            var bg = CreateImage(go.transform, "BG", s_PanelSprite, bgColor, s_VisorUiMaterial);
            StretchFill(bg.rectTransform);

            var text = CreateText(go.transform, "Text", defaultText, fontSize, TextAlignmentOptions.Center, textColor);
            SetAnchorBox(text.rectTransform, 0f, 0f, 1f, 1f, 10f, 0f, -10f, 0f);
            text.enableAutoSizing = true;
            text.fontSizeMin = 15f;
            text.fontSizeMax = fontSize;

            go.SetActive(false);
            return (group, bg, text);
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

        private static (RectTransform rt, Image img) CreateTouchReticle(Transform canvasTransform, string name)
        {
            if (s_TouchReticleSprite == null)
                s_TouchReticleSprite = CreateRingSprite(64);

            var retGo = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            retGo.transform.SetParent(canvasTransform, false);
            var rt = retGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(24f, 24f);
            var img = retGo.GetComponent<Image>();
            img.sprite = s_TouchReticleSprite;
            img.color = new Color(0.35f, 0.95f, 1f, 0f);
            img.raycastTarget = false;
            if (s_HoloUiMaterial != null) img.material = s_HoloUiMaterial;
            retGo.SetActive(false);
            return (rt, img);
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

        private readonly struct ReticleCandidate
        {
            public readonly bool Valid;
            public readonly Vector2 LocalPos;
            public readonly float DistMeters;

            public ReticleCandidate(bool valid, Vector2 localPos, float distMeters)
            {
                Valid = valid;
                LocalPos = localPos;
                DistMeters = distMeters;
            }
        }

        private ReticleCandidate EvaluateTouchReticle(RectTransform? canvasRt, Vector3 fingerWorldPos)
        {
            if (canvasRt == null || _visibilityAlpha < 0.35f)
                return default;

            Vector3 local = canvasRt.InverseTransformPoint(fingerWorldPos);
            float scale = Mathf.Max(0.0001f, canvasRt.lossyScale.z);
            float distMeters = Mathf.Abs(local.z) * scale;

            if (distMeters > ReticleAppearDistance || !canvasRt.rect.Contains((Vector2)local))
                return default;

            return new ReticleCandidate(true, new Vector2(local.x, local.y), distMeters);
        }

        private static void ApplyTouchReticle(RectTransform? reticleRt, Image? reticleImg, bool show, ReticleCandidate hit)
        {
            if (reticleRt == null || reticleImg == null)
                return;

            if (!show || !hit.Valid)
            {
                if (reticleRt.gameObject.activeSelf)
                    reticleRt.gameObject.SetActive(false);
                return;
            }

            if (!reticleRt.gameObject.activeSelf)
                reticleRt.gameObject.SetActive(true);

            // t = 0 far (18 cm), t = 1 touching screen (<= 2.2 cm)
            float t = 1f - Mathf.InverseLerp(ReticleTouchDistance, ReticleAppearDistance, hit.DistMeters);
            float pxSize = Mathf.Lerp(32f, 13f, t);

            reticleRt.anchoredPosition3D = new Vector3(hit.LocalPos.x, hit.LocalPos.y, -1.5f);
            reticleRt.sizeDelta = new Vector2(pxSize, pxSize);
            reticleImg.color = Color.Lerp(
                new Color(0.28f, 0.88f, 1f, 0.32f),
                new Color(0.92f, 1f, 1f, 0.98f),
                t);
        }

        private (RectTransform, Image, TMP_Text) CreateHeaderTab(Transform parent, string name, string label, float leftX, float width)
        {
            var img = CreateImage(parent, name, s_WhiteSprite, ColTabIdle, s_HoloUiMaterial);
            SetAnchorBox(img.rectTransform, 0f, 0f, 0f, 1f, leftX, 4f, leftX + width, -4f);
            var txt = CreateText(img.transform, "Text", label, 16.5f, TextAlignmentOptions.Center, ColTextMain);
            txt.enableAutoSizing = true;
            txt.fontSizeMin = 12f;
            txt.fontSizeMax = 16.5f;
            StretchFill(txt.rectTransform);
            return (img.rectTransform, img, txt);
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

        private (GameObject section, Transform rowsRoot) CreateWingSection(Transform parent, string title, Color headerColor)
        {
            var sec = new GameObject("Sec_" + title, typeof(RectTransform));
            sec.transform.SetParent(parent, false);
            var vlg = sec.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var header = CreateText(sec.transform, "Header", title, 15f, TextAlignmentOptions.Left, headerColor);
            var hLe = header.gameObject.AddComponent<LayoutElement>();
            hLe.preferredHeight = 20f;

            var rowsGo = new GameObject("Rows", typeof(RectTransform));
            rowsGo.transform.SetParent(sec.transform, false);
            var rowsVlg = rowsGo.AddComponent<VerticalLayoutGroup>();
            rowsVlg.spacing = 5f;
            rowsVlg.childControlWidth = true;
            rowsVlg.childControlHeight = true;
            rowsVlg.childForceExpandWidth = true;
            rowsVlg.childForceExpandHeight = false;

            sec.SetActive(false);
            return (sec, rowsGo.transform);
        }

        private void ApplyWatchTextStyle(TMP_Text tmp)
        {
            if (_gameFont != null)
            {
                tmp.font = _gameFont;
            }
            if (_watchFontMaterial != null)
            {
                tmp.fontSharedMaterial = _watchFontMaterial;
            }
            TMP_SpriteAsset? watchIcons = VRControlIconAtlas.GetSpriteAssetForQueue(
                VRShaderFixup.WristClockFontRenderQueue,
                CompareFunction.LessEqual);
            if (watchIcons != null)
            {
                tmp.spriteAsset = watchIcons;
            }
        }

        private void TryApplyGameFont()
        {
            if (_cachedBaseHud == null) _cachedBaseHud = Managers.GetManager<BaseHudHandler>();
            TMP_FontAsset? targetFont = _cachedBaseHud != null && _cachedBaseHud.textPositionDecoration != null
                ? _cachedBaseHud.textPositionDecoration.font
                : null;

            if (targetFont == null)
            {
                targetFont = VRUiOverlayPrimitives.ResolveGameFont();
            }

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
                    _visorFontMaterial.renderQueue = VisorFontRenderQueue;
                    targetMat = _visorFontMaterial;
                }
                else
                {
                    DestroyMat(ref _watchFontMaterial);
                    _watchFontMaterial = new Material(font.material) { hideFlags = HideFlags.HideAndDontSave };
                    _watchFontMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.LessEqual);
                    _watchFontMaterial.renderQueue = VRShaderFixup.WristClockFontRenderQueue;
                    targetMat = _watchFontMaterial;
                }
            }

            TMP_SpriteAsset? iconAsset = VRControlIconAtlas.GetSpriteAssetForQueue(
                overlayZTestAlways ? VisorFontRenderQueue : VRShaderFixup.WristClockFontRenderQueue,
                overlayZTestAlways ? CompareFunction.Always : CompareFunction.LessEqual);

            for (int i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t == null) continue;
                t.font = font;

                if (targetMat != null)
                {
                    t.fontSharedMaterial = targetMat;
                }
                if (iconAsset != null)
                {
                    t.spriteAsset = iconAsset;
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
            if (s_RingSprite == null) s_RingSprite = VRUiOverlayPrimitives.CreateDiscSprite(128, filled: false, thickness: 0.12f, outerNormR: 0.94f);
            if (s_PanelSprite == null) s_PanelSprite = GeneratePanelSprite(64);
            if (s_WhiteSprite == null) s_WhiteSprite = GenerateWhiteSprite();
            if (s_ArrowSprite == null) s_ArrowSprite = GenerateArrowSprite(32);
            if (s_MenuIconSprite == null) s_MenuIconSprite = GenerateMenuIconSprite(64);

            if (s_HoloUiMaterial == null)
            {
                Shader? uiShader = VRShaderFixup.FindShader("UI/Default", "Sprites/Default");
                if (uiShader != null)
                {
                    s_HoloUiMaterial = new Material(uiShader)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        renderQueue = VRShaderFixup.WristClockHoloRenderQueue
                    };
                    s_HoloUiMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.LessEqual);

                    s_VisorUiMaterial = new Material(uiShader)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        renderQueue = VisorPanelRenderQueue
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

        private static Sprite GenerateArrowSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            float minY = size * 0.22f;
            float maxY = size * 0.78f;
            float halfW = size * 0.36f;
            float centerX = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float a = 0f;
                    if (y >= minY && y <= maxY)
                    {
                        float t = (y - minY) / (maxY - minY); // 0 bottom, 1 tip
                        float rowHalf = halfW * (1f - t);
                        float dist = Mathf.Abs(x - centerX);
                        if (dist <= rowHalf + 1f)
                        {
                            a = Mathf.Clamp01(rowHalf - dist + 1f);
                        }
                    }
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply(false, false);

            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        private static Sprite GenerateMenuIconSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            float xMin = size * 0.18f;
            float xMax = size * 0.82f;
            float radius = size * 0.068f;
            float y0 = size * 0.25f;
            float y1 = size * 0.50f;
            float y2 = size * 0.75f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float clampedX = Mathf.Clamp(px, xMin, xMax);
                    float dx = px - clampedX;
                    float d0 = Mathf.Sqrt(dx * dx + (py - y0) * (py - y0)) - radius;
                    float d1 = Mathf.Sqrt(dx * dx + (py - y1) * (py - y1)) - radius;
                    float d2 = Mathf.Sqrt(dx * dx + (py - y2) * (py - y2)) - radius;
                    float d = Mathf.Min(d0, Mathf.Min(d1, d2));
                    float a = Mathf.Clamp01(0.5f - d);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }

            tex.Apply(false, false);

            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }
    }
}