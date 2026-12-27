using System;
using System.Collections.Generic;
using BepInEx.Logging;
using EVP;
using HarmonyLib;
using SpaceCraft;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Diegetic WorldSpace holographic HUD projected onto the inner windshield glass
    /// of the Nomad Rover:
    /// - Top scrolling compass strip (N · E · S · W, degree ticks, bearing) when Compass chip is equipped
    /// - Center digital speedometer (km/h) + subtle curved arc bar (supports REV &amp; JET)
    /// - Left wing: Oxygen (O2) gauge + Rover headlights status (ON/OFF with toggle pulse)
    /// - Right wing: Rover trunk cargo slot usage (e.g., 14 / 24)
    /// Uses renderQueue 3150/3155 with ZTest LessEqual so it renders cleanly over rover glass
    /// (queue 3000) while staying underneath VR menus (4000), gloves (4230), watch (4240), and controllers (4250).
    /// </summary>
    [DefaultExecutionOrder(210)]
    public class VRRoverWindshieldHud : MonoBehaviour
    {
        private const int PanelRenderQueue = 3150;
        private const int FontRenderQueue = 3155;
        private const int WindshieldSortingOrder = 100;

        // Verified against Rover_Structure_LOD0 glass submesh 7 from FirstPersonViewPosition (0, 3.60, 2.00)
        // Perimeter-hugging layout leaves center horizon open and angles side wings along curved glass
        private static readonly Vector3 DefaultEyeLocal = new Vector3(0f, 3.60f, 2.00f);
        private static readonly Vector3 CompassOffsetFromEye = new Vector3(0f, 0.236f, 1.37f);
        private static readonly Quaternion CompassLocalRot = Quaternion.Euler(-30f, 0f, 0f);
        private static readonly Vector3 SpeedOffsetFromEye = new Vector3(0f, -0.305f, 1.90f);
        private static readonly Quaternion SpeedLocalRot = Quaternion.Euler(-34f, 0f, 0f);
        private static readonly Vector3 LeftWingOffsetFromEye = new Vector3(-0.56f, -0.295f, 1.81f);
        private static readonly Quaternion LeftWingLocalRot = Quaternion.Euler(-30f, -15f, 0f);
        private static readonly Vector3 RightWingOffsetFromEye = new Vector3(0.56f, -0.295f, 1.81f);
        private static readonly Quaternion RightWingLocalRot = Quaternion.Euler(-30f, 15f, 0f);

        private const float CanvasScale = 0.0010f;
        private const float CompassCanvasW = 740f;
        private const float CompassCanvasH = 92f;
        private const float CompassViewportW = 640f;
        private const float CompassVisibleSpanDeg = 160f;
        private const float CompassTickCycleDeg = 90f;

        private const float SpeedCanvasW = 280f;
        private const float SpeedCanvasH = 175f;
        private const float WingWidth = 280f;
        private const float WingFullHeight = 136f;
        private const float WingCompactHeight = 84f;

        private const float DataPollInterval = 0.20f;
        private const float FadeSpeed = 5.0f;
        private const float LightsPulseDuration = 0.35f;
        private const float LowO2WarnRatio = 0.35f;
        private const float LowO2CritRatio = 0.20f;

        // Palette
        private static readonly Color ColGlassBg = new Color(0.03f, 0.09f, 0.14f, 0.38f);
        private static readonly Color ColCompassBg = new Color(0.03f, 0.09f, 0.14f, 0.36f);
        private static readonly Color ColAccent = new Color(0.26f, 0.90f, 1.00f, 0.95f);
        private static readonly Color ColNorth = new Color(1.00f, 0.86f, 0.40f, 1.00f);
        private static readonly Color ColTextMain = new Color(0.92f, 0.98f, 1.00f, 0.98f);
        private static readonly Color ColTextDim = new Color(0.62f, 0.82f, 0.92f, 0.88f);
        private static readonly Color ColTrack = new Color(0.18f, 0.38f, 0.48f, 0.34f);
        private static readonly Color ColArcTrack = new Color(0.22f, 0.78f, 0.96f, 0.24f);
        private static readonly Color ColArcTicks = new Color(0.40f, 0.90f, 1.00f, 0.42f);
        private static readonly Color ColO2 = new Color(0.20f, 0.90f, 1.00f, 0.96f);
        private static readonly Color ColAmber = new Color(1.00f, 0.72f, 0.24f, 0.96f);
        private static readonly Color ColDanger = new Color(1.00f, 0.30f, 0.24f, 0.98f);
        private static readonly Color ColLightsOn = new Color(1.00f, 0.90f, 0.50f, 1.00f);
        private static readonly Color ColLightsOnPill = new Color(0.55f, 0.44f, 0.12f, 0.78f);
        private static readonly Color ColLightsOff = new Color(0.56f, 0.70f, 0.78f, 0.78f);
        private static readonly Color ColLightsOffPill = new Color(0.12f, 0.20f, 0.26f, 0.55f);

        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");
        private static readonly int UnderlayColorID = Shader.PropertyToID("_UnderlayColor");
        private static readonly int UnderlayOffsetXID = Shader.PropertyToID("_UnderlayOffsetX");
        private static readonly int UnderlayOffsetYID = Shader.PropertyToID("_UnderlayOffsetY");
        private static readonly int UnderlayDilateID = Shader.PropertyToID("_UnderlayDilate");
        private static readonly int UnderlaySoftnessID = Shader.PropertyToID("_UnderlaySoftness");

        private static readonly string[] s_MarkerLabels = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        private static readonly float[] s_MarkerAngles = { 0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f };
        private static readonly bool[] s_MarkerIsCardinal = { true, false, true, false, true, false, true, false };
        private static string[]? s_DegreeStrings;

        // Cached reflection (Zero-GC)
        private static AccessTools.FieldRef<VehicleEquipment, ActionOpenable>? s_StorageOpenableRef;
        private static AccessTools.FieldRef<VehicleEquipment, WorldObject>? s_EquipWoRef;
        private static AccessTools.FieldRef<VehicleShareData, NetworkVariable<bool>>? s_ShareLightsRef;
        private static AccessTools.FieldRef<VehicleShareData, List<GameObject>>? s_ShareLightsGoRef;
        private static AccessTools.FieldRef<VehicleJetpack, bool>? s_JpActiveRef;
        private static AccessTools.FieldRef<VehicleJetpack, float>? s_JpSpeedRef;

        // Shared procedural sprites & textures
        private static Sprite? s_SpeedArcSprite;
        private static Sprite? s_SpeedTicksSprite;
        private static Sprite? s_SoftStripSprite;
        private static Sprite? s_SoftCardSprite;
        private static Sprite? s_WhiteSprite;
        private static Sprite? s_CaretSprite;
        private static Sprite? s_LightIconSprite;
        private static Sprite? s_CargoIconSprite;
        private static Sprite? s_O2IconSprite;
        private static Texture2D? s_CompassTicksTex;

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRRoverWindshieldHud? _instance;

        // Session references
        private int _sessionToken;
        private ActionTakeControl? _activeControl;
        private VehicleController? _vehicleTarget;
        private Transform? _vehicleRoot;
        private Transform? _fpsTransform;
        private VehicleShareData? _shareData;
        private VehicleEquipment? _vehicleEquipment;
        private VehicleJetpack? _vehicleJetpack;
        private Inventory? _trunkInventory;
        private Inventory? _watchedTrunkInventory;
        private bool _trunkResolvePending;

        // HUD hierarchy & materials
        private Transform? _hudRoot;
        private Canvas? _compassCanvas;
        private CanvasGroup? _compassGroup;
        private RectTransform? _compassRt;
        private RawImage? _compassTicksRaw;
        private TMP_Text? _compassDegText;
        private readonly TMP_Text[] _compassMarkers = new TMP_Text[8];
        private readonly RectTransform[] _compassMarkerRts = new RectTransform[8];
        private readonly Color[] _compassMarkerBaseColors = new Color[8];

        private Canvas? _speedCanvas;
        private CanvasGroup? _speedGroup;
        private RectTransform? _speedRt;
        private Canvas? _leftWingCanvas;
        private CanvasGroup? _leftWingGroup;
        private RectTransform? _leftWingRt;
        private RectTransform? _leftWingCardRt;
        private Canvas? _rightWingCanvas;
        private CanvasGroup? _rightWingGroup;
        private RectTransform? _rightWingRt;

        private Image? _speedArcFill;
        private TMP_Text? _speedValueText;
        private TMP_Text? _speedUnitText;

        private Image? _o2IconImg;
        private Image? _o2Fill;
        private TMP_Text? _o2ValueText;
        private GameObject? _lightsRowGo;
        private Image? _lightsIconImg;
        private Image? _lightsPillImg;
        private TMP_Text? _lightsStateText;

        private Image? _cargoFill;
        private TMP_Text? _cargoCountText;
        private TMP_Text? _cargoSubText;

        private Material? _holoPanelMat;
        private Material? _holoFontMat;
        private TMP_FontAsset? _appliedFont;
        private bool _fontApplied;

        // Runtime & change-cached state
        private float _fadeAlpha;
        private float _smoothedSpeedMs;
        private float _nextSlowPollTime;
        private float _lightsPulseTimer;
        private bool _hasCompass;
        private bool _hasLights;
        private bool _lightsOn;
        private bool _lastLightsOnKnown;
        private bool _lastHasLightsApplied;
        private bool _lowO2Pulsing;
        private float _lastO2Ratio = 1f;
        private bool _lastO2Infinite;
        private int _lastO2Displayed = int.MinValue;
        private int _lastDisplayedKmh = int.MinValue;
        private int _lastSpeedMode = int.MinValue; // 0=normal, 1=rev, 2=jet
        private int _lastHeadingDeg = int.MinValue;
        private int _lastTrunkUsed = int.MinValue;
        private int _lastTrunkTotal = int.MinValue;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            CacheReflection();
            EnsureDegreeStrings();

            if (_go == null)
            {
                _go = new GameObject("VRRoverWindshieldHud");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRRoverWindshieldHud>();
                SceneManager.sceneLoaded += _instance.OnSceneLoaded;
            }

            _log.LogInfo("[VRRoverWindshieldHud] Initialized Nomad Rover Windshield Hologram.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                SceneManager.sceneLoaded -= _instance.OnSceneLoaded;
                _instance.EndSession(stopWatch: true);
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

        public static void OnEnterRover(
            ActionTakeControl control,
            VehicleController? vehicleTarget,
            Transform? fpsTransform,
            VehicleShareData? shareData,
            VehicleEquipment? vehicleEquipment)
        {
            if (_instance == null || control == null)
                return;

            _instance.BeginSession(control, vehicleTarget, fpsTransform, shareData, vehicleEquipment);
        }

        public static void OnExitRover()
        {
            _instance?.EndSession(stopWatch: true);
        }

        public static void NotifyLightsToggled()
        {
            if (_instance == null)
                return;

            _instance._lightsPulseTimer = LightsPulseDuration;
            _instance._nextSlowPollTime = 0f;
        }

        private static void EnsureDegreeStrings()
        {
            if (s_DegreeStrings != null)
                return;

            s_DegreeStrings = new string[360];
            for (int i = 0; i < 360; i++)
            {
                s_DegreeStrings[i] = i.ToString("000") + "°";
            }
        }

        private static void CacheReflection()
        {
            s_StorageOpenableRef = BindField<VehicleEquipment, ActionOpenable>("_storageOpenable");
            s_EquipWoRef = BindField<VehicleEquipment, WorldObject>("_wo");
            s_ShareLightsRef = BindField<VehicleShareData, NetworkVariable<bool>>("_lights");
            s_ShareLightsGoRef = BindField<VehicleShareData, List<GameObject>>("_lightsGo");
            s_JpActiveRef = BindField<VehicleJetpack, bool>("_active");
            s_JpSpeedRef = BindField<VehicleJetpack, float>("_currentSpeed");
        }

        private static AccessTools.FieldRef<T, F>? BindField<T, F>(string fieldName)
        {
            try
            {
                return AccessTools.FieldRefAccess<T, F>(fieldName);
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRRoverWindshieldHud] Failed to bind {typeof(T).Name}.{fieldName}: {ex.Message}");
                return null;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                EndSession(stopWatch: false);
                _fontApplied = false;
                _appliedFont = null;
                DestroyMat(ref _holoFontMat);
            }
        }

        private void BeginSession(
            ActionTakeControl control,
            VehicleController? vehicleTarget,
            Transform? fpsTransform,
            VehicleShareData? shareData,
            VehicleEquipment? vehicleEquipment)
        {
            EndSession(stopWatch: true);
            _sessionToken++;

            _activeControl = control;
            _vehicleTarget = vehicleTarget;
            _vehicleRoot = vehicleTarget != null ? vehicleTarget.transform : control.transform.root;
            _fpsTransform = fpsTransform;
            _shareData = shareData;
            _vehicleEquipment = vehicleEquipment;
            _vehicleJetpack = _vehicleRoot != null ? _vehicleRoot.GetComponent<VehicleJetpack>() : null;

            EnsureHudBuilt();
            AttachHudToRover();
            ResetCachedDisplayState();

            _fadeAlpha = 0f;
            _smoothedSpeedMs = 0f;
            _lightsPulseTimer = 0f;
            _nextSlowPollTime = 0f;

            BeginResolveTrunkInventory();
        }

        private void EndSession(bool stopWatch)
        {
            _sessionToken++;
            StopWatchingTrunkInventory(stopWatch);

            _activeControl = null;
            _vehicleTarget = null;
            _vehicleRoot = null;
            _fpsTransform = null;
            _shareData = null;
            _vehicleEquipment = null;
            _vehicleJetpack = null;
            _trunkInventory = null;
            _trunkResolvePending = false;
            _fadeAlpha = 0f;
            _lightsPulseTimer = 0f;

            if (_hudRoot != null)
            {
                if (_hudRoot.parent != transform)
                {
                    _hudRoot.SetParent(transform, false);
                }
                if (_hudRoot.gameObject.activeSelf)
                {
                    _hudRoot.gameObject.SetActive(false);
                }
            }
        }

        private void AttachHudToRover()
        {
            if (_hudRoot == null || _vehicleRoot == null)
                return;

            _hudRoot.SetParent(_vehicleRoot, false);
            _hudRoot.localPosition = Vector3.zero;
            _hudRoot.localRotation = Quaternion.identity;
            _hudRoot.localScale = Vector3.one;

            Vector3 eyeLocal = _fpsTransform != null
                ? _vehicleRoot.InverseTransformPoint(_fpsTransform.position)
                : DefaultEyeLocal;

            if (_compassRt != null)
            {
                _compassRt.localPosition = eyeLocal + CompassOffsetFromEye;
                _compassRt.localRotation = CompassLocalRot;
                _compassRt.localScale = Vector3.one * CanvasScale;
            }

            if (_speedRt != null)
            {
                _speedRt.localPosition = eyeLocal + SpeedOffsetFromEye;
                _speedRt.localRotation = SpeedLocalRot;
                _speedRt.localScale = Vector3.one * CanvasScale;
            }

            if (_leftWingRt != null)
            {
                _leftWingRt.localPosition = eyeLocal + LeftWingOffsetFromEye;
                _leftWingRt.localRotation = LeftWingLocalRot;
                _leftWingRt.localScale = Vector3.one * CanvasScale;
            }

            if (_rightWingRt != null)
            {
                _rightWingRt.localPosition = eyeLocal + RightWingOffsetFromEye;
                _rightWingRt.localRotation = RightWingLocalRot;
                _rightWingRt.localScale = Vector3.one * CanvasScale;
            }

            ApplyAlpha(0f);
            _hudRoot.gameObject.SetActive(false);
        }

        private void ResetCachedDisplayState()
        {
            _hasCompass = false;
            _hasLights = false;
            _lightsOn = false;
            _lastLightsOnKnown = false;
            _lastHasLightsApplied = false;
            _lowO2Pulsing = false;
            _lastO2Ratio = 1f;
            _lastO2Infinite = false;
            _lastO2Displayed = int.MinValue;
            _lastDisplayedKmh = int.MinValue;
            _lastSpeedMode = int.MinValue;
            _lastHeadingDeg = int.MinValue;
            _lastTrunkUsed = int.MinValue;
            _lastTrunkTotal = int.MinValue;
        }

        // =====================================================================
        // UPDATE LOOP
        // =====================================================================

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            if (_activeControl == null || _vehicleRoot == null)
                return;

            bool shouldShow =
                VRVehicleController.IsDriving &&
                VRConfig.EnableRoverWindshieldHud.Value &&
                !VRGameContext.IsAnyWindowOrMenuOpen() &&
                !VRSetupWizard.IsOpen &&
                !VRGameVersionWarning.IsOpen &&
                !VRUpdateChangelogPopup.IsOpen &&
                !VRCanvasHandler.IsVideoPlaying;

            float targetAlpha = shouldShow ? 1f : 0f;
            _fadeAlpha = Mathf.MoveTowards(_fadeAlpha, targetAlpha, Time.unscaledDeltaTime * FadeSpeed);

            if (_hudRoot == null)
                return;

            bool active = _fadeAlpha > 0.005f;
            if (_hudRoot.gameObject.activeSelf != active)
            {
                _hudRoot.gameObject.SetActive(active);
            }

            if (!active)
                return;

            ApplyAlpha(_fadeAlpha);

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam != null)
            {
                if (_compassCanvas != null && _compassCanvas.worldCamera != cam)
                    _compassCanvas.worldCamera = cam;
                if (_speedCanvas != null && _speedCanvas.worldCamera != cam)
                    _speedCanvas.worldCamera = cam;
                if (_leftWingCanvas != null && _leftWingCanvas.worldCamera != cam)
                    _leftWingCanvas.worldCamera = cam;
                if (_rightWingCanvas != null && _rightWingCanvas.worldCamera != cam)
                    _rightWingCanvas.worldCamera = cam;
            }

            if (Time.unscaledTime >= _nextSlowPollTime)
            {
                _nextSlowPollTime = Time.unscaledTime + DataPollInterval;
                PollSlowData();
            }

            UpdateSpeedometer();
            UpdateCompass();
            UpdatePulses();
        }

        private void ApplyAlpha(float alpha)
        {
            if (_compassGroup != null) _compassGroup.alpha = alpha;
            if (_speedGroup != null) _speedGroup.alpha = alpha;
            if (_leftWingGroup != null) _leftWingGroup.alpha = alpha;
            if (_rightWingGroup != null) _rightWingGroup.alpha = alpha;
        }

        private void PollSlowData()
        {
            if (!_fontApplied)
            {
                TryApplyGameFont();
            }

            // 1. Compass chip availability
            var player = VRGameContext.GetActivePlayer();
            bool hasCompass = false;
            var playerEquip = player != null ? player.GetPlayerEquipment() : null;
            if (playerEquip != null)
            {
                hasCompass = playerEquip.GetHasCompassChip();
            }
            else
            {
                var cc = Managers.GetManager<CanvasCompass>();
                hasCompass = cc != null && cc.compass != null && cc.compass.gameObject.activeInHierarchy;
            }

            if (!hasCompass && _vehicleEquipment != null)
            {
                hasCompass = _vehicleEquipment.GetHasEquipment(DataConfig.EquipableType.CompassHUD);
            }

            _hasCompass = hasCompass;
            if (_compassCanvas != null && _compassCanvas.gameObject.activeSelf != hasCompass)
            {
                _compassCanvas.gameObject.SetActive(hasCompass);
            }

            // 2. Oxygen
            PollOxygen();

            // 3. Headlights
            bool hasLights = _vehicleEquipment != null &&
                             _vehicleEquipment.GetHasEquipment(DataConfig.EquipableType.MultiToolLight);
            bool lightsOn = hasLights && ReadLightsOnState();

            if (hasLights != _hasLights || hasLights != _lastHasLightsApplied)
            {
                _hasLights = hasLights;
                _lastHasLightsApplied = hasLights;
                ApplyLightsVisibilityLayout(hasLights);
            }

            if (hasLights && (!_lastLightsOnKnown || lightsOn != _lightsOn))
            {
                if (_lastLightsOnKnown && lightsOn != _lightsOn)
                {
                    _lightsPulseTimer = LightsPulseDuration;
                }
                _lastLightsOnKnown = true;
                _lightsOn = lightsOn;
                ApplyLightsVisualState(lightsOn, pulseBoost: 0f);
            }

            // 4. Trunk cargo slots
            if (_trunkInventory == null && !_trunkResolvePending)
            {
                BeginResolveTrunkInventory();
            }
            UpdateCargoDisplay();
        }

        private void PollOxygen()
        {
            var o2 = PlayerGaugeOxygen.Instance;
            if (o2 == null || o2.gaugeSlider == null || o2.gaugeSlider.maxValue <= 0.01f)
                return;

            bool inf = o2.infitinityContainer != null && o2.infitinityContainer.activeSelf;
            float val = o2.gaugeSlider.value;
            float max = o2.gaugeSlider.maxValue;
            float ratio = inf ? 1f : Mathf.Clamp01(val / max);
            int dispVal = inf ? -1 : Mathf.Max(0, Mathf.CeilToInt(val));

            _lastO2Infinite = inf;
            _lastO2Ratio = ratio;
            _lowO2Pulsing = !inf && ratio < LowO2CritRatio;

            if (_o2Fill != null)
            {
                _o2Fill.fillAmount = ratio;
                if (!_lowO2Pulsing)
                {
                    Color col = (!inf && ratio < LowO2WarnRatio) ? ColAmber : ColO2;
                    _o2Fill.color = col;
                    if (_o2IconImg != null) _o2IconImg.color = col;
                    if (_o2ValueText != null) _o2ValueText.color = (!inf && ratio < LowO2WarnRatio) ? ColAmber : ColTextMain;
                }
            }

            if (_o2ValueText != null && dispVal != _lastO2Displayed)
            {
                _lastO2Displayed = dispVal;
                _o2ValueText.text = inf ? "∞" : dispVal.ToString();
            }
        }

        private void UpdateSpeedometer()
        {
            if (_speedValueText == null || _speedArcFill == null || _speedUnitText == null)
                return;

            bool jetActive = _vehicleJetpack != null && s_JpActiveRef != null && s_JpActiveRef(_vehicleJetpack);
            float signedMs = jetActive
                ? (s_JpSpeedRef != null ? s_JpSpeedRef(_vehicleJetpack!) : 0f)
                : (_vehicleTarget != null ? _vehicleTarget.speed : 0f);

            float dt = Time.deltaTime;
            float lerpT = 1f - Mathf.Exp(-14f * dt);
            _smoothedSpeedMs = Mathf.Lerp(_smoothedSpeedMs, signedMs, lerpT);

            float absMs = Mathf.Abs(_smoothedSpeedMs);
            if (absMs < 0.08f) absMs = 0f;

            float maxFwd = _vehicleTarget != null ? Mathf.Max(10f, _vehicleTarget.maxSpeedForward) : 27.78f;
            float speedNorm = Mathf.Clamp01(absMs / maxFwd);

            _speedArcFill.fillAmount = speedNorm <= 0.002f ? 0f : (10f + 160f * speedNorm) / 360f;

            bool reversing = !jetActive && signedMs < -0.5f;
            int mode = jetActive ? 2 : (reversing ? 1 : 0);

            Color arcCol;
            if (reversing)
            {
                arcCol = ColAmber;
            }
            else if (speedNorm > 0.85f)
            {
                float hiT = Mathf.InverseLerp(0.85f, 1.0f, speedNorm);
                arcCol = Color.Lerp(ColAccent, ColAmber, hiT * 0.85f);
            }
            else
            {
                arcCol = ColAccent;
            }
            _speedArcFill.color = arcCol;

            int kmh = Mathf.RoundToInt(absMs * 3.6f);
            if (kmh != _lastDisplayedKmh)
            {
                _lastDisplayedKmh = kmh;
                _speedValueText.text = kmh.ToString();
            }

            if (mode != _lastSpeedMode)
            {
                _lastSpeedMode = mode;
                if (mode == 2)
                {
                    _speedUnitText.text = "JET · KM/H";
                    _speedUnitText.color = ColAccent;
                }
                else if (mode == 1)
                {
                    _speedUnitText.text = "REV · KM/H";
                    _speedUnitText.color = ColAmber;
                }
                else
                {
                    _speedUnitText.text = "KM/H";
                    _speedUnitText.color = ColTextDim;
                }
            }
        }

        private void UpdateCompass()
        {
            if (!_hasCompass || _vehicleRoot == null || _compassTicksRaw == null)
                return;

            Vector3 fwd = _vehicleRoot.forward;
            float flatX = fwd.x;
            float flatZ = fwd.z;
            if (flatX * flatX + flatZ * flatZ < 0.001f)
            {
                Vector3 levelFwd = Vector3.Cross(_vehicleRoot.right, Vector3.up);
                flatX = levelFwd.x;
                flatZ = levelFwd.z;
            }

            // Planet Crafter convention: +X = North (0°), -Z = East (90°), -X = South (180°), +Z = West (270°)
            float unityYaw = Mathf.Atan2(flatX, flatZ) * Mathf.Rad2Deg;
            float headingDeg = Mathf.Repeat(unityYaw - 90f, 360f);

            const float cycles = CompassVisibleSpanDeg / CompassTickCycleDeg;
            _compassTicksRaw.uvRect = new Rect(headingDeg / CompassTickCycleDeg - cycles * 0.5f, 0f, cycles, 1f);

            int headingInt = Mathf.RoundToInt(headingDeg) % 360;
            if (_compassDegText != null && headingInt != _lastHeadingDeg && s_DegreeStrings != null)
            {
                _lastHeadingDeg = headingInt;
                _compassDegText.text = s_DegreeStrings[headingInt];
            }

            const float pxPerDeg = CompassViewportW / CompassVisibleSpanDeg;
            const float halfSpan = CompassVisibleSpanDeg * 0.5f;

            for (int i = 0; i < 8; i++)
            {
                TMP_Text marker = _compassMarkers[i];
                if (marker == null)
                    continue;

                float delta = Mathf.DeltaAngle(headingDeg, s_MarkerAngles[i]);
                float absDelta = Mathf.Abs(delta);
                bool visible = absDelta <= halfSpan;
                if (marker.gameObject.activeSelf != visible)
                {
                    marker.gameObject.SetActive(visible);
                }
                if (!visible)
                    continue;

                _compassMarkerRts[i].anchoredPosition = new Vector2(delta * pxPerDeg, 9f);
                float edgeFade = 1f - Mathf.InverseLerp(52f, 78f, absDelta);
                Color baseCol = _compassMarkerBaseColors[i];
                marker.color = new Color(baseCol.r, baseCol.g, baseCol.b, baseCol.a * edgeFade);
            }
        }

        private void UpdatePulses()
        {
            if (_lowO2Pulsing && _o2Fill != null)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 8.5f);
                Color col = Color.Lerp(ColAmber, ColDanger, pulse);
                col.a = Mathf.Lerp(0.68f, 1.0f, pulse);
                _o2Fill.color = col;
                if (_o2IconImg != null) _o2IconImg.color = col;
                if (_o2ValueText != null) _o2ValueText.color = col;
            }

            if (_lightsPulseTimer > 0f)
            {
                _lightsPulseTimer = Mathf.Max(0f, _lightsPulseTimer - Time.unscaledDeltaTime);
                if (_hasLights && _lastLightsOnKnown)
                {
                    float boost = Mathf.Clamp01(_lightsPulseTimer / LightsPulseDuration);
                    ApplyLightsVisualState(_lightsOn, boost);
                }
            }
        }

        private bool ReadLightsOnState()
        {
            if (_shareData == null)
                return false;

            if (s_ShareLightsRef != null)
            {
                NetworkVariable<bool> nv = s_ShareLightsRef(_shareData);
                if (nv != null)
                    return nv.Value;
            }

            if (s_ShareLightsGoRef != null)
            {
                List<GameObject> gos = s_ShareLightsGoRef(_shareData);
                if (gos != null)
                {
                    for (int i = 0; i < gos.Count; i++)
                    {
                        if (gos[i] != null && gos[i].activeSelf)
                            return true;
                    }
                }
            }

            return false;
        }

        private void ApplyLightsVisibilityLayout(bool hasLights)
        {
            if (_lightsRowGo != null && _lightsRowGo.activeSelf != hasLights)
            {
                _lightsRowGo.SetActive(hasLights);
            }

            if (_leftWingCardRt != null)
            {
                _leftWingCardRt.sizeDelta = new Vector2(WingWidth, hasLights ? WingFullHeight : WingCompactHeight);
            }
        }

        private void ApplyLightsVisualState(bool on, float pulseBoost)
        {
            if (_lightsStateText != null)
            {
                _lightsStateText.text = on ? "ON" : "OFF";
                _lightsStateText.color = on
                    ? Color.Lerp(ColLightsOn, Color.white, pulseBoost * 0.65f)
                    : Color.Lerp(ColLightsOff, ColTextMain, pulseBoost * 0.45f);
            }

            if (_lightsIconImg != null)
            {
                _lightsIconImg.color = on
                    ? Color.Lerp(ColLightsOn, Color.white, pulseBoost * 0.6f)
                    : ColLightsOff;
            }

            if (_lightsPillImg != null)
            {
                Color basePill = on ? ColLightsOnPill : ColLightsOffPill;
                Color flashCol = on ? new Color(1.0f, 0.94f, 0.58f, 0.95f) : new Color(0.28f, 0.44f, 0.56f, 0.85f);
                _lightsPillImg.color = Color.Lerp(basePill, flashCol, pulseBoost);
            }
        }

        private void UpdateCargoDisplay()
        {
            if (_cargoCountText == null || _cargoFill == null || _cargoSubText == null)
                return;

            int used = -1;
            int total = -1;
            if (_trunkInventory != null)
            {
                var inside = _trunkInventory.GetInsideWorldObjects();
                used = inside != null ? inside.Count : 0;
                total = _trunkInventory.GetSize();
            }

            if (used == _lastTrunkUsed && total == _lastTrunkTotal)
                return;

            _lastTrunkUsed = used;
            _lastTrunkTotal = total;

            if (used < 0 || total <= 0)
            {
                _cargoCountText.text = "-- / --";
                _cargoCountText.color = ColTextDim;
                _cargoFill.fillAmount = 0f;
                _cargoFill.color = ColAccent;
                _cargoSubText.text = "SYNCING...";
                _cargoSubText.color = ColTextDim;
                return;
            }

            float ratio = Mathf.Clamp01((float)used / total);
            int free = Mathf.Max(0, total - used);

            Color col;
            string sub;
            if (used >= total)
            {
                col = ColDanger;
                sub = "FULL";
            }
            else if (ratio >= 0.80f)
            {
                col = ColAmber;
                sub = free == 1 ? "1 FREE" : $"{free} FREE";
            }
            else if (used == 0)
            {
                col = ColAccent;
                sub = "EMPTY";
            }
            else
            {
                col = ColAccent;
                sub = free == 1 ? "1 FREE" : $"{free} FREE";
            }

            _cargoCountText.text = $"{used} / {total}";
            _cargoCountText.color = used >= total ? ColDanger : ColTextMain;
            _cargoFill.fillAmount = ratio;
            _cargoFill.color = col;
            _cargoSubText.text = sub;
            _cargoSubText.color = used >= total ? ColDanger : (ratio >= 0.80f ? ColAmber : ColTextDim);
        }

        // =====================================================================
        // TRUNK INVENTORY RESOLUTION (SP / HOST / CO-OP CLIENT SAFE)
        // =====================================================================

        private void BeginResolveTrunkInventory()
        {
            if (_vehicleRoot == null || _trunkInventory != null || _trunkResolvePending)
                return;

            int token = _sessionToken;
            ActionOpenable? storageOpenable = (_vehicleEquipment != null && s_StorageOpenableRef != null)
                ? s_StorageOpenableRef(_vehicleEquipment)
                : null;

            // Path 1: Instant synchronous lookup on host / single-player
            InventoryAssociated? assoc = storageOpenable != null
                ? storageOpenable.GetComponentInParent<InventoryAssociated>()
                : _vehicleRoot.GetComponent<InventoryAssociated>();

            if (assoc != null && assoc.GetInventoryId() > 0 && InventoriesHandler.Instance != null)
            {
                Inventory? direct = InventoriesHandler.Instance.GetInventoryById(assoc.GetInventoryId());
                if (direct != null)
                {
                    AttachTrunkInventory(direct);
                    return;
                }
            }

            // Path 2: Primary InventoryAssociatedProxy (secondaryInventoryIndex < 0 so we never pick Equipment)
            InventoryAssociatedProxy? proxy = storageOpenable != null
                ? storageOpenable.GetComponentInParent<InventoryAssociatedProxy>()
                : null;

            if (proxy != null && proxy.GetSecondaryInventoryIndex() >= 0)
            {
                proxy = null;
            }

            if (proxy == null)
            {
                var proxies = _vehicleRoot.GetComponentsInChildren<InventoryAssociatedProxy>(true);
                for (int i = 0; i < proxies.Length; i++)
                {
                    if (proxies[i] != null && proxies[i].GetSecondaryInventoryIndex() < 0)
                    {
                        proxy = proxies[i];
                        break;
                    }
                }
            }

            if (proxy != null)
            {
                _trunkResolvePending = true;
                proxy.GetInventory((Inventory inv, WorldObject wo) =>
                {
                    if (token != _sessionToken)
                        return;

                    _trunkResolvePending = false;
                    if (inv != null)
                    {
                        AttachTrunkInventory(inv);
                    }
                });
                return;
            }

            // Path 3: Fallback via InventoryAssociated.GetInventory or VehicleEquipment._wo
            if (assoc != null)
            {
                _trunkResolvePending = true;
                assoc.GetInventory((Inventory inv) =>
                {
                    if (token != _sessionToken)
                        return;

                    _trunkResolvePending = false;
                    if (inv != null)
                    {
                        AttachTrunkInventory(inv);
                    }
                });
                return;
            }

            if (_vehicleEquipment != null && s_EquipWoRef != null && InventoriesHandler.Instance != null)
            {
                WorldObject? wo = s_EquipWoRef(_vehicleEquipment);
                if (wo != null)
                {
                    int linkedId = wo.GetLinkedInventoryId();
                    if (linkedId > 0)
                    {
                        Inventory? direct = InventoriesHandler.Instance.GetInventoryById(linkedId);
                        if (direct != null)
                        {
                            AttachTrunkInventory(direct);
                            return;
                        }
                    }

                    _trunkResolvePending = true;
                    InventoriesHandler.Instance.GetWorldObjectInventory(wo, (Inventory inv) =>
                    {
                        if (token != _sessionToken)
                            return;

                        _trunkResolvePending = false;
                        if (inv != null)
                        {
                            AttachTrunkInventory(inv);
                        }
                    });
                }
            }
        }

        private void AttachTrunkInventory(Inventory? inv)
        {
            if (inv == null || inv == _trunkInventory)
                return;

            StopWatchingTrunkInventory(sendRpc: true);
            _trunkInventory = inv;

            if (InventoriesHandler.Instance != null &&
                NetworkManager.Singleton != null &&
                NetworkManager.Singleton.IsListening)
            {
                InventoriesHandler.Instance.BeginInventoryWatch(inv);
                _watchedTrunkInventory = inv;
            }

            _lastTrunkUsed = int.MinValue;
            _lastTrunkTotal = int.MinValue;
            UpdateCargoDisplay();
        }

        private void StopWatchingTrunkInventory(bool sendRpc)
        {
            if (_watchedTrunkInventory != null)
            {
                if (sendRpc &&
                    InventoriesHandler.Instance != null &&
                    NetworkManager.Singleton != null &&
                    NetworkManager.Singleton.IsListening)
                {
                    InventoriesHandler.Instance.StopInventoryWatch(_watchedTrunkInventory);
                }
                _watchedTrunkInventory = null;
            }
        }

        // =====================================================================
        // HIERARCHY CONSTRUCTION
        // =====================================================================

        private void EnsureHudBuilt()
        {
            if (_hudRoot != null)
                return;

            EnsureStaticAssets();
            EnsurePanelMaterial();

            int uiLayer = VRUiOverlayPrimitives.UiLayer;

            var rootGo = new GameObject("VR_RoverWindshieldHUD");
            _hudRoot = rootGo.transform;
            _hudRoot.SetParent(transform, false);
            rootGo.layer = uiLayer;

            BuildCompassCanvas(_hudRoot, uiLayer);
            BuildSpeedCanvas(_hudRoot, uiLayer);
            BuildLeftWingCanvas(_hudRoot, uiLayer);
            BuildRightWingCanvas(_hudRoot, uiLayer);

            VRGameContext.SetLayerRecursively(rootGo, uiLayer);
            _fontApplied = false;
            _appliedFont = null;
            TryApplyGameFont();
            rootGo.SetActive(false);
        }

        private void CreateHudCanvas(
            Transform parent,
            string name,
            Vector2 size,
            int uiLayer,
            out Canvas canvas,
            out CanvasGroup group,
            out RectTransform rt)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            go.transform.SetParent(parent, false);
            go.layer = uiLayer;

            canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.overrideSorting = true;
            canvas.sortingLayerID = 0;
            canvas.sortingOrder = WindshieldSortingOrder;

            group = go.GetComponent<CanvasGroup>();
            group.interactable = false;
            group.blocksRaycasts = false;

            rt = go.GetComponent<RectTransform>();
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = size;
            rt.localScale = Vector3.one * CanvasScale;
        }

        private void BuildCompassCanvas(Transform parent, int uiLayer)
        {
            CreateHudCanvas(
                parent,
                "CompassCanvas",
                new Vector2(CompassCanvasW, CompassCanvasH),
                uiLayer,
                out _compassCanvas,
                out _compassGroup,
                out _compassRt);

            Transform root = _compassRt.transform;

            var stripBg = CreateImage(root, "Backdrop", s_SoftStripSprite, ColCompassBg, _holoPanelMat);
            StretchFill(stripBg.rectTransform);

            // Top center numeric bearing + downward caret
            _compassDegText = CreateText(root, "Bearing", "000°", 16f, TextAlignmentOptions.Center, ColAccent);
            SetAnchoredBox(_compassDegText.rectTransform, new Vector2(0f, 32f), new Vector2(90f, 22f));
            _compassDegText.fontStyle = FontStyles.Bold;

            var caret = CreateImage(root, "CenterCaret", s_CaretSprite, ColAccent, _holoPanelMat);
            SetAnchoredBox(caret.rectTransform, new Vector2(0f, 17f), new Vector2(16f, 10f));

            // Clipped scrolling viewport
            var vpGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
            vpGo.transform.SetParent(root, false);
            vpGo.layer = uiLayer;
            var vpRt = vpGo.GetComponent<RectTransform>();
            SetAnchoredBox(vpRt, new Vector2(0f, -11f), new Vector2(CompassViewportW, 54f));

            var mask = vpGo.GetComponent<RectMask2D>();
            mask.softness = new Vector2Int(48, 0);

            // Scrolling tick ruler
            var ticksGo = new GameObject("Ticks", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            ticksGo.transform.SetParent(vpGo.transform, false);
            ticksGo.layer = uiLayer;
            var ticksRt = ticksGo.GetComponent<RectTransform>();
            ticksRt.anchorMin = new Vector2(0f, 0f);
            ticksRt.anchorMax = new Vector2(1f, 0f);
            ticksRt.pivot = new Vector2(0.5f, 0f);
            ticksRt.anchoredPosition = new Vector2(0f, 3f);
            ticksRt.sizeDelta = new Vector2(0f, 19f);

            _compassTicksRaw = ticksGo.GetComponent<RawImage>();
            _compassTicksRaw.texture = s_CompassTicksTex;
            _compassTicksRaw.color = new Color(0.56f, 0.92f, 1.0f, 0.85f);
            _compassTicksRaw.raycastTarget = false;
            if (_holoPanelMat != null) _compassTicksRaw.material = _holoPanelMat;

            // 8 direction markers (N, NE, E, SE, S, SW, W, NW)
            for (int i = 0; i < 8; i++)
            {
                bool cardinal = s_MarkerIsCardinal[i];
                Color baseCol = i == 0
                    ? ColNorth
                    : (cardinal ? ColTextMain : new Color(0.62f, 0.86f, 0.96f, 0.62f));

                var txt = CreateText(
                    vpGo.transform,
                    $"Dir_{s_MarkerLabels[i]}",
                    s_MarkerLabels[i],
                    cardinal ? 23f : 15f,
                    TextAlignmentOptions.Center,
                    baseCol);
                if (cardinal) txt.fontStyle = FontStyles.Bold;
                SetAnchoredBox(txt.rectTransform, new Vector2(0f, 9f), new Vector2(56f, 30f));

                _compassMarkers[i] = txt;
                _compassMarkerRts[i] = txt.rectTransform;
                _compassMarkerBaseColors[i] = baseCol;
            }

            root.gameObject.SetActive(false);
        }

        private void BuildSpeedCanvas(Transform parent, int uiLayer)
        {
            CreateHudCanvas(
                parent,
                "SpeedCanvas",
                new Vector2(SpeedCanvasW, SpeedCanvasH),
                uiLayer,
                out _speedCanvas,
                out _speedGroup,
                out _speedRt);

            Transform root = _speedRt.transform;

            var arcTrack = CreateImage(root, "ArcTrack", s_SpeedArcSprite, ColArcTrack, _holoPanelMat);
            SetAnchoredBox(arcTrack.rectTransform, new Vector2(0f, -38f), new Vector2(244f, 244f));

            var arcTicks = CreateImage(root, "ArcTicks", s_SpeedTicksSprite, ColArcTicks, _holoPanelMat);
            SetAnchoredBox(arcTicks.rectTransform, new Vector2(0f, -38f), new Vector2(244f, 244f));

            _speedArcFill = CreateImage(root, "ArcFill", s_SpeedArcSprite, ColAccent, _holoPanelMat);
            SetAnchoredBox(_speedArcFill.rectTransform, new Vector2(0f, -38f), new Vector2(244f, 244f));
            _speedArcFill.type = Image.Type.Filled;
            _speedArcFill.fillMethod = Image.FillMethod.Radial360;
            _speedArcFill.fillOrigin = (int)Image.Origin360.Left;
            _speedArcFill.fillClockwise = true;
            _speedArcFill.fillAmount = 0f;

            _speedValueText = CreateText(root, "SpeedValue", "0", 56f, TextAlignmentOptions.Center, ColTextMain);
            _speedValueText.fontStyle = FontStyles.Bold;
            SetAnchoredBox(_speedValueText.rectTransform, new Vector2(0f, 8f), new Vector2(196f, 64f));

            _speedUnitText = CreateText(root, "SpeedUnit", "KM/H", 15.5f, TextAlignmentOptions.Center, ColTextDim);
            SetAnchoredBox(_speedUnitText.rectTransform, new Vector2(0f, -32f), new Vector2(170f, 22f));
        }

        private void BuildLeftWingCanvas(Transform parent, int uiLayer)
        {
            CreateHudCanvas(
                parent,
                "LeftWingCanvas",
                new Vector2(WingWidth, WingFullHeight),
                uiLayer,
                out _leftWingCanvas,
                out _leftWingGroup,
                out _leftWingRt);

            // Anchor card to the bottom edge so compact mode (no lights) sits flush with the lower rail
            var leftBg = CreateImage(_leftWingRt.transform, "LeftWingCard", s_SoftCardSprite, ColGlassBg, _holoPanelMat);
            leftBg.type = Image.Type.Sliced;
            _leftWingCardRt = leftBg.rectTransform;
            _leftWingCardRt.anchorMin = new Vector2(0.5f, 0f);
            _leftWingCardRt.anchorMax = new Vector2(0.5f, 0f);
            _leftWingCardRt.pivot = new Vector2(0.5f, 0f);
            _leftWingCardRt.anchoredPosition = Vector2.zero;
            _leftWingCardRt.sizeDelta = new Vector2(WingWidth, WingFullHeight);

            // O2 row pinned to top of card so compact mode collapses bottom cleanly
            var o2Section = new GameObject("O2Section", typeof(RectTransform));
            o2Section.transform.SetParent(leftBg.transform, false);
            o2Section.layer = uiLayer;
            SetTopStretch(o2Section.GetComponent<RectTransform>(), 16f, 14f, 54f);

            _o2IconImg = CreateImage(o2Section.transform, "O2Icon", s_O2IconSprite, ColO2, _holoPanelMat);
            _o2IconImg.preserveAspect = true;
            SetTopLeft(_o2IconImg.rectTransform, 0f, 5f, 24f, 24f);

            var o2Label = CreateText(o2Section.transform, "O2Label", "O2", 18f, TextAlignmentOptions.MidlineLeft, ColO2);
            o2Label.fontStyle = FontStyles.Bold;
            SetTopLeft(o2Label.rectTransform, 32f, 2f, 90f, 30f);

            _o2ValueText = CreateText(o2Section.transform, "O2Value", "100", 28f, TextAlignmentOptions.MidlineRight, ColTextMain);
            _o2ValueText.fontStyle = FontStyles.Bold;
            SetTopRight(_o2ValueText.rectTransform, 0f, 0f, 110f, 34f);

            var o2Track = CreateImage(o2Section.transform, "O2Track", s_WhiteSprite, ColTrack, _holoPanelMat);
            SetTopStretch(o2Track.rectTransform, 0f, 41f, 7f);

            _o2Fill = CreateImage(o2Track.transform, "O2Fill", s_WhiteSprite, ColO2, _holoPanelMat);
            StretchFill(_o2Fill.rectTransform);
            _o2Fill.type = Image.Type.Filled;
            _o2Fill.fillMethod = Image.FillMethod.Horizontal;
            _o2Fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            _o2Fill.fillAmount = 1f;

            // Headlights row (visible only when rover has light module installed)
            _lightsRowGo = new GameObject("LightsRow", typeof(RectTransform));
            _lightsRowGo.transform.SetParent(leftBg.transform, false);
            _lightsRowGo.layer = uiLayer;
            SetTopStretch(_lightsRowGo.GetComponent<RectTransform>(), 16f, 78f, 44f);

            var div = CreateImage(_lightsRowGo.transform, "Divider", s_WhiteSprite, new Color(0.32f, 0.85f, 1f, 0.24f), _holoPanelMat);
            SetTopStretch(div.rectTransform, 0f, 0f, 1.5f);

            _lightsIconImg = CreateImage(_lightsRowGo.transform, "LightIcon", s_LightIconSprite, ColLightsOff, _holoPanelMat);
            _lightsIconImg.preserveAspect = true;
            SetTopLeft(_lightsIconImg.rectTransform, 0f, 12f, 24f, 24f);

            var lightsLabel = CreateText(_lightsRowGo.transform, "LightsLabel", "LIGHTS", 17f, TextAlignmentOptions.MidlineLeft, ColTextDim);
            SetTopLeft(lightsLabel.rectTransform, 32f, 10f, 110f, 28f);

            _lightsPillImg = CreateImage(_lightsRowGo.transform, "LightsPill", s_SoftCardSprite, ColLightsOffPill, _holoPanelMat);
            _lightsPillImg.type = Image.Type.Sliced;
            SetTopRight(_lightsPillImg.rectTransform, 0f, 10f, 74f, 28f);

            _lightsStateText = CreateText(_lightsPillImg.transform, "State", "OFF", 16f, TextAlignmentOptions.Center, ColLightsOff);
            _lightsStateText.fontStyle = FontStyles.Bold;
            StretchFill(_lightsStateText.rectTransform);

            _lightsRowGo.SetActive(false);
        }

        private void BuildRightWingCanvas(Transform parent, int uiLayer)
        {
            CreateHudCanvas(
                parent,
                "RightWingCanvas",
                new Vector2(WingWidth, WingFullHeight),
                uiLayer,
                out _rightWingCanvas,
                out _rightWingGroup,
                out _rightWingRt);

            var rightBg = CreateImage(_rightWingRt.transform, "RightWingCard", s_SoftCardSprite, ColGlassBg, _holoPanelMat);
            rightBg.type = Image.Type.Sliced;
            StretchFill(rightBg.rectTransform);

            var cargoSection = new GameObject("CargoSection", typeof(RectTransform));
            cargoSection.transform.SetParent(rightBg.transform, false);
            cargoSection.layer = uiLayer;
            StretchFill(cargoSection.GetComponent<RectTransform>(), 16f, 14f, 16f, 14f);

            var cargoIcon = CreateImage(cargoSection.transform, "CargoIcon", s_CargoIconSprite, ColAccent, _holoPanelMat);
            cargoIcon.preserveAspect = true;
            SetTopLeft(cargoIcon.rectTransform, 0f, 5f, 24f, 24f);

            var cargoLabel = CreateText(cargoSection.transform, "CargoLabel", "CARGO", 18f, TextAlignmentOptions.MidlineLeft, ColAccent);
            cargoLabel.fontStyle = FontStyles.Bold;
            SetTopLeft(cargoLabel.rectTransform, 32f, 2f, 96f, 30f);

            _cargoCountText = CreateText(cargoSection.transform, "CargoCount", "-- / --", 28f, TextAlignmentOptions.MidlineRight, ColTextMain);
            _cargoCountText.fontStyle = FontStyles.Bold;
            _cargoCountText.enableAutoSizing = true;
            _cargoCountText.fontSizeMin = 18f;
            _cargoCountText.fontSizeMax = 28f;
            SetTopRight(_cargoCountText.rectTransform, 0f, 0f, 128f, 34f);

            var cargoTrack = CreateImage(cargoSection.transform, "CargoTrack", s_WhiteSprite, ColTrack, _holoPanelMat);
            SetTopStretch(cargoTrack.rectTransform, 0f, 46f, 8f);

            _cargoFill = CreateImage(cargoTrack.transform, "CargoFill", s_WhiteSprite, ColAccent, _holoPanelMat);
            StretchFill(_cargoFill.rectTransform);
            _cargoFill.type = Image.Type.Filled;
            _cargoFill.fillMethod = Image.FillMethod.Horizontal;
            _cargoFill.fillOrigin = (int)Image.OriginHorizontal.Left;
            _cargoFill.fillAmount = 0f;

            var cargoDiv = CreateImage(cargoSection.transform, "Divider", s_WhiteSprite, new Color(0.32f, 0.85f, 1f, 0.24f), _holoPanelMat);
            SetTopStretch(cargoDiv.rectTransform, 0f, 68f, 1.5f);

            var trunkTag = CreateText(cargoSection.transform, "TrunkTag", "TRUNK", 15.5f, TextAlignmentOptions.MidlineLeft, ColTextDim);
            SetTopLeft(trunkTag.rectTransform, 0f, 78f, 100f, 26f);

            _cargoSubText = CreateText(cargoSection.transform, "CargoSub", "SYNCING...", 16f, TextAlignmentOptions.MidlineRight, ColTextDim);
            _cargoSubText.fontStyle = FontStyles.Bold;
            SetTopRight(_cargoSubText.rectTransform, 0f, 78f, 140f, 26f);
        }

        // =====================================================================
        // FONT & ASSET HELPERS
        // =====================================================================

        private void EnsurePanelMaterial()
        {
            if (_holoPanelMat != null)
                return;

            Shader? uiShader = VRShaderFixup.FindShader("UI/Default", "Sprites/Default");
            if (uiShader == null)
                return;

            _holoPanelMat = new Material(uiShader)
            {
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = PanelRenderQueue
            };
            _holoPanelMat.SetInt(UnityGuizTestModeID, (int)CompareFunction.LessEqual);
        }

        private void TryApplyGameFont()
        {
            if (_hudRoot == null)
                return;

            TMP_FontAsset? targetFont = VRUiOverlayPrimitives.ResolveGameFont();
            if (targetFont == null)
                return;

            _fontApplied = true;
            if (_appliedFont == targetFont && _holoFontMat != null)
                return;

            _appliedFont = targetFont;
            if (targetFont.material != null)
            {
                DestroyMat(ref _holoFontMat);
                _holoFontMat = new Material(targetFont.material)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    renderQueue = FontRenderQueue
                };
                _holoFontMat.SetInt(UnityGuizTestModeID, (int)CompareFunction.LessEqual);

                // Subtle dark drop-shadow underlay keeps holographic text crisp against bright sky/sand
                if (_holoFontMat.HasProperty(UnderlayColorID))
                {
                    _holoFontMat.EnableKeyword("UNDERLAY_ON");
                    _holoFontMat.SetColor(UnderlayColorID, new Color(0.01f, 0.04f, 0.08f, 0.72f));
                    if (_holoFontMat.HasProperty(UnderlayOffsetXID)) _holoFontMat.SetFloat(UnderlayOffsetXID, 0f);
                    if (_holoFontMat.HasProperty(UnderlayOffsetYID)) _holoFontMat.SetFloat(UnderlayOffsetYID, -0.35f);
                    if (_holoFontMat.HasProperty(UnderlayDilateID)) _holoFontMat.SetFloat(UnderlayDilateID, 0.25f);
                    if (_holoFontMat.HasProperty(UnderlaySoftnessID)) _holoFontMat.SetFloat(UnderlaySoftnessID, 0.45f);
                }
            }

            var texts = _hudRoot.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t == null) continue;
                t.font = targetFont;
                if (_holoFontMat != null)
                {
                    t.fontSharedMaterial = _holoFontMat;
                }
            }
        }

        private void DestroyVisuals()
        {
            if (_hudRoot != null)
            {
                Destroy(_hudRoot.gameObject);
                _hudRoot = null;
            }
            _compassCanvas = null;
            _compassGroup = null;
            _compassRt = null;
            _compassTicksRaw = null;
            _compassDegText = null;
            _speedCanvas = null;
            _speedGroup = null;
            _speedRt = null;
            _leftWingCanvas = null;
            _leftWingGroup = null;
            _leftWingRt = null;
            _leftWingCardRt = null;
            _rightWingCanvas = null;
            _rightWingGroup = null;
            _rightWingRt = null;
            _appliedFont = null;
            _fontApplied = false;
            DestroyMat(ref _holoPanelMat);
            DestroyMat(ref _holoFontMat);
        }

        private static void DestroyStaticAssets()
        {
            VRUiOverlayPrimitives.DestroySprite(ref s_SpeedArcSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_SpeedTicksSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_SoftStripSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_SoftCardSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_WhiteSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_CaretSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_LightIconSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_CargoIconSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_O2IconSprite);
            if (s_CompassTicksTex != null)
            {
                Destroy(s_CompassTicksTex);
                s_CompassTicksTex = null;
            }
        }

        private static void DestroyMat(ref Material? mat)
        {
            if (mat != null)
            {
                Destroy(mat);
                mat = null;
            }
        }

        private static Image CreateImage(Transform parent, string name, Sprite? sprite, Color color, Material? mat)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            go.layer = VRUiOverlayPrimitives.UiLayer;
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            if (mat != null) img.material = mat;
            return img;
        }

        private static TextMeshProUGUI CreateText(Transform parent, string name, string text, float size, TextAlignmentOptions align, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            go.layer = VRUiOverlayPrimitives.UiLayer;
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.alignment = align;
            tmp.color = color;
            tmp.raycastTarget = false;
            tmp.richText = false;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            return tmp;
        }

        private static void StretchFill(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private static void SetAnchoredBox(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        private static void SetTopStretch(RectTransform rt, float padX, float top, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(padX, -(top + height));
            rt.offsetMax = new Vector2(-padX, -top);
        }

        private static void SetTopLeft(RectTransform rt, float left, float top, float width, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(left, -top);
            rt.sizeDelta = new Vector2(width, height);
        }

        private static void SetTopRight(RectTransform rt, float right, float top, float width, float height)
        {
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-right, -top);
            rt.sizeDelta = new Vector2(width, height);
        }

        // =====================================================================
        // PROCEDURAL SPRITE & TEXTURE GENERATION
        // =====================================================================

        private static void EnsureStaticAssets()
        {
            s_SpeedArcSprite ??= CreateSpeedArcSprite(256, 0.835f, 0.925f, 10f, 170f);
            s_SpeedTicksSprite ??= CreateSpeedTicksSprite(256, 0.935f, 0.985f, 10f, 170f, 5);
            s_SoftStripSprite ??= CreateSoftStripSprite(128, 16);
            s_SoftCardSprite ??= CreateSoftCardSprite(64);
            s_WhiteSprite ??= CreateWhiteSprite();
            s_CaretSprite ??= CreateCaretSprite(32, 20);
            s_LightIconSprite ??= CreateLightIconSprite(48);
            s_CargoIconSprite ??= CreateCargoIconSprite(48);
            s_O2IconSprite ??= CreateO2IconSprite(48);
            s_CompassTicksTex ??= CreateCompassTicksTexture(512, 28);
        }

        private static Sprite CreateSpeedArcSprite(int size, float rIn, float rOut, float startCwDeg, float endCwDeg)
        {
            var tex = NewTex(size, size, TextureWrapMode.Clamp);
            var px = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float rMid = (rIn + rOut) * 0.5f;
            float halfThick = (rOut - rIn) * 0.5f;
            float aa = 2.2f / size;

            float aStartRad = (180f - startCwDeg) * Mathf.Deg2Rad;
            float aEndRad = (180f - endCwDeg) * Mathf.Deg2Rad;
            Vector2 pStart = new Vector2(Mathf.Cos(aStartRad) * rMid, Mathf.Sin(aStartRad) * rMid);
            Vector2 pEnd = new Vector2(Mathf.Cos(aEndRad) * rMid, Mathf.Sin(aEndRad) * rMid);

            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r < rIn - aa * 2f || r > rOut + aa * 2f)
                        continue;

                    float cwDeg = Mathf.Repeat(180f - Mathf.Atan2(ny, nx) * Mathf.Rad2Deg, 360f);
                    float sd;
                    if (cwDeg >= startCwDeg && cwDeg <= endCwDeg)
                    {
                        sd = Mathf.Abs(r - rMid) - halfThick;
                    }
                    else
                    {
                        float d0 = Vector2.Distance(new Vector2(nx, ny), pStart);
                        float d1 = Vector2.Distance(new Vector2(nx, ny), pEnd);
                        sd = Mathf.Min(d0, d1) - halfThick;
                    }

                    float a = Mathf.Clamp01(0.5f - sd / aa);
                    if (a > 0f)
                    {
                        px[row + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                    }
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return MakeSprite(tex, Vector4.zero);
        }

        private static Sprite CreateSpeedTicksSprite(int size, float rIn, float rOut, float startCwDeg, float endCwDeg, int count)
        {
            var tex = NewTex(size, size, TextureWrapMode.Clamp);
            var px = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float aa = 2.0f / size;
            float halfAngularWidth = 1.1f;

            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r < rIn - aa || r > rOut + aa)
                        continue;

                    float cwDeg = Mathf.Repeat(180f - Mathf.Atan2(ny, nx) * Mathf.Rad2Deg, 360f);
                    float best = 0f;
                    for (int i = 0; i < count; i++)
                    {
                        float t = count > 1 ? (float)i / (count - 1) : 0.5f;
                        float tickDeg = Mathf.Lerp(startCwDeg, endCwDeg, t);
                        float dAng = Mathf.Abs(Mathf.DeltaAngle(cwDeg, tickDeg));
                        if (dAng <= halfAngularWidth + 1.0f)
                        {
                            float aAng = Mathf.Clamp01(halfAngularWidth + 0.6f - dAng);
                            float aRad = Mathf.Clamp01((r - rIn + aa) / (aa * 1.5f)) *
                                         Mathf.Clamp01((rOut + aa - r) / (aa * 1.5f));
                            best = Mathf.Max(best, aAng * aRad);
                        }
                    }

                    if (best > 0f)
                    {
                        px[row + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(best * 255f));
                    }
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return MakeSprite(tex, Vector4.zero);
        }

        private static Sprite CreateSoftStripSprite(int w, int h)
        {
            var tex = NewTex(w, h, TextureWrapMode.Clamp);
            var px = new Color32[w * h];

            for (int y = 0; y < h; y++)
            {
                bool bottomLine = y == 0;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w;
                    float edge = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min(u, 1f - u) / 0.14f));
                    float a = bottomLine ? edge * 0.9f : edge * 0.85f;
                    byte c = bottomLine ? (byte)255 : (byte)220;
                    px[row + x] = new Color32(c, (byte)(bottomLine ? 255 : 235), 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return MakeSprite(tex, Vector4.zero);
        }

        private static Sprite CreateSoftCardSprite(int size)
        {
            var tex = NewTex(size, size, TextureWrapMode.Clamp);
            var px = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    bool topEdge = y >= size - 2;
                    bool outerEdge = x == 0 || x == size - 1 || y == 0 || y == size - 1;
                    if (topEdge)
                    {
                        px[row + x] = new Color32(120, 232, 255, 255);
                    }
                    else if (outerEdge)
                    {
                        px[row + x] = new Color32(95, 210, 245, 200);
                    }
                    else
                    {
                        px[row + x] = new Color32(255, 255, 255, 255);
                    }
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return MakeSprite(tex, new Vector4(6f, 6f, 6f, 6f));
        }

        private static Sprite CreateWhiteSprite()
        {
            var tex = NewTex(4, 4, TextureWrapMode.Clamp);
            var px = new Color32[16];
            var white = new Color32(255, 255, 255, 255);
            for (int i = 0; i < 16; i++) px[i] = white;
            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return MakeSprite(tex, Vector4.zero);
        }

        private static Texture2D CreateCompassTicksTexture(int w, int h)
        {
            var tex = NewTex(w, h, TextureWrapMode.Repeat);
            var px = new Color32[w * h];

            // 90° cycle divided into 18 ticks of 5°
            for (int t = 0; t < 18; t++)
            {
                int deg = t * 5;
                int cx = Mathf.RoundToInt((t / 18f) * w) % w;
                int tickH;
                int halfW;
                byte alpha;

                if (deg == 0)
                {
                    tickH = h - 2;
                    halfW = 2;
                    alpha = 255;
                }
                else if (deg == 45)
                {
                    tickH = Mathf.RoundToInt(h * 0.65f);
                    halfW = 1;
                    alpha = 210;
                }
                else if (deg % 15 == 0)
                {
                    tickH = Mathf.RoundToInt(h * 0.44f);
                    halfW = 1;
                    alpha = 155;
                }
                else
                {
                    tickH = Mathf.RoundToInt(h * 0.25f);
                    halfW = 0;
                    alpha = 105;
                }

                for (int dx = -halfW; dx <= halfW; dx++)
                {
                    int x = (cx + dx + w) % w;
                    for (int y = 0; y < tickH; y++)
                    {
                        px[y * w + x] = new Color32(255, 255, 255, alpha);
                    }
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return tex;
        }

        private static Sprite CreateCaretSprite(int w, int h)
        {
            var tex = NewTex(w, h, TextureWrapMode.Clamp);
            var px = new Color32[w * h];
            float cx = (w - 1) * 0.5f;

            for (int y = 0; y < h; y++)
            {
                // y=0 bottom tip, y=h-1 wide top
                float t = (float)y / (h - 1);
                float halfW = cx * t * 0.92f;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float d = Mathf.Abs(x - cx) - halfW;
                    float a = Mathf.Clamp01(0.5f - d);
                    if (a > 0f)
                    {
                        px[row + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                    }
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return MakeSprite(tex, Vector4.zero);
        }

        private static Sprite CreateLightIconSprite(int size)
        {
            var tex = NewTex(size, size, TextureWrapMode.Clamp);
            var px = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float ny = y / (float)(size - 1);
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float nx = x / (float)(size - 1);
                    float a = 0f;

                    // D-shaped lamp housing on the left
                    if (nx >= 0.08f && nx <= 0.46f)
                    {
                        float dy = (ny - 0.5f) / 0.31f;
                        float dx = (nx - 0.44f) / 0.36f;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        if (d <= 1.0f) a = 1f;
                        else if (d <= 1.12f) a = Mathf.Clamp01((1.12f - d) / 0.12f);
                    }

                    // 3 forward beam rays on the right
                    if (nx >= 0.56f && nx <= 0.94f)
                    {
                        float raySlope = (nx - 0.56f) * 0.16f;
                        float yTop = 0.72f - raySlope;
                        float yMid = 0.50f;
                        float yBot = 0.28f + raySlope;
                        float minD = Mathf.Min(Mathf.Abs(ny - yTop), Mathf.Min(Mathf.Abs(ny - yMid), Mathf.Abs(ny - yBot)));
                        if (minD < 0.055f)
                        {
                            a = Mathf.Max(a, Mathf.Clamp01((0.055f - minD) / 0.025f));
                        }
                    }

                    if (a > 0f)
                    {
                        px[row + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                    }
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return MakeSprite(tex, Vector4.zero);
        }

        private static Sprite CreateCargoIconSprite(int size)
        {
            var tex = NewTex(size, size, TextureWrapMode.Clamp);
            var px = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float ny = y / (float)(size - 1);
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float nx = x / (float)(size - 1);
                    bool inBox = nx >= 0.12f && nx <= 0.88f && ny >= 0.12f && ny <= 0.88f;
                    if (!inBox) continue;

                    bool border = nx <= 0.21f || nx >= 0.79f || ny <= 0.21f || ny >= 0.79f;
                    bool crossH = Mathf.Abs(ny - 0.50f) <= 0.045f;
                    bool crossV = Mathf.Abs(nx - 0.50f) <= 0.045f;
                    if (border || crossH || crossV)
                    {
                        px[row + x] = new Color32(255, 255, 255, 255);
                    }
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return MakeSprite(tex, Vector4.zero);
        }

        private static Sprite CreateO2IconSprite(int size)
        {
            var tex = NewTex(size, size, TextureWrapMode.Clamp);
            var px = new Color32[size * size];
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ringA = Mathf.Clamp01(1f - Mathf.Abs(r - 0.68f) / 0.11f);
                    float dotD = Vector2.Distance(new Vector2(nx, ny), new Vector2(-0.22f, 0.22f));
                    float dotA = Mathf.Clamp01(1f - (dotD - 0.11f) / 0.07f);
                    float a = Mathf.Max(ringA, dotA * 0.85f);
                    if (a > 0f)
                    {
                        px[row + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                    }
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, makeNoLongerReadable: true);
            return MakeSprite(tex, Vector4.zero);
        }

        private static Texture2D NewTex(int w, int h, TextureWrapMode wrap) =>
            new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = wrap
            };

        private static Sprite MakeSprite(Texture2D tex, Vector4 border)
        {
            var sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }
    }
}
