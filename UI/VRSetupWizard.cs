using System;
using System.Globalization;
using BepInEx.Logging;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// First-time and on-demand 4-step VR Quick Setup Wizard themed around Sentinel Corp:
    /// Step 0: Humorous AS-IS disclaimer & laser hand-off tip
    /// Step 1: Dominant hand, Seated/Standing mode & Player Height calibration
    /// Step 2: One-click VR Comfort preset (Comfort / Balanced / Veteran) & Haptics test
    /// Step 3: Controls cheat sheet & send-off
    /// Shown once before the Main Menu (CompletedSetupVersion < CurrentSetupVersion)
    /// and relaunchable anytime as the first row in Options -> VR.
    /// </summary>
    [DefaultExecutionOrder(15)]
    public class VRSetupWizard : MonoBehaviour
    {
        public const int CurrentSetupVersion = 1;

        private const int StepCount = 4;
        private const int WizardSortingOrder = 2600;
        private const float CanvasWidth = 1280f;
        private const float CanvasHeight = 760f;
        private const float BasePhysicalScale = 0.00095f;
        private const float AutoOpenSettleSeconds = 0.35f;

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRSetupWizard? _instance;

        public static bool IsOpen => _instance != null && _instance._isOpen;
        public static Canvas? ActiveCanvas => _instance != null && _instance._isOpen ? _instance._canvas : null;
        public static RectTransform? ActiveRectTransform => _instance != null && _instance._isOpen ? _instance._rectTransform : null;
        public static GraphicRaycaster? ActiveRaycaster => _instance != null && _instance._isOpen ? _instance._raycaster : null;

        private static Sprite? s_PanelSprite;
        private static Sprite? s_WhiteSprite;
        private static Material? s_PanelMaterial;
        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");

        // Palette (Sentinel holographic cyan/slate)
        private static readonly Color ColFrameBg = new Color(0.03f, 0.07f, 0.13f, 0.96f);
        private static readonly Color ColHeaderBg = new Color(0.05f, 0.13f, 0.22f, 0.96f);
        private static readonly Color ColCardBg = new Color(0.06f, 0.12f, 0.20f, 0.94f);
        private static readonly Color ColBtnNormal = new Color(0.11f, 0.20f, 0.31f, 0.95f);
        private static readonly Color ColBtnHover = new Color(0.22f, 0.56f, 0.78f, 0.98f);
        private static readonly Color ColBtnPress = new Color(0.36f, 0.85f, 1.00f, 1.00f);
        private static readonly Color ColBtnSelected = new Color(0.14f, 0.48f, 0.68f, 0.98f);
        private static readonly Color ColBtnPrimary = new Color(0.10f, 0.46f, 0.32f, 0.96f);
        private static readonly Color ColBtnPrimaryHover = new Color(0.16f, 0.64f, 0.44f, 0.98f);
        private static readonly Color ColBtnSubtle = new Color(0.18f, 0.14f, 0.16f, 0.90f);
        private static readonly Color ColTextMain = new Color(0.94f, 0.98f, 1.00f, 1f);
        private static readonly Color ColTextDim = new Color(0.66f, 0.80f, 0.90f, 0.94f);
        private static readonly Color ColAccent = new Color(0.30f, 0.90f, 1.00f, 1f);
        private static readonly Color ColWarn = new Color(1.00f, 0.76f, 0.30f, 1f);
        private static readonly Color ColOk = new Color(0.34f, 0.94f, 0.58f, 1f);

        private GameObject? _canvasGo;
        private Canvas? _canvas;
        private RectTransform? _rectTransform;
        private GraphicRaycaster? _raycaster;

        private TMP_FontAsset? _appliedFont;
        private Material? _fontMaterial;
        private float _nextFontAttemptTime;

        private bool _isOpen;
        private bool _isFirstRun;
        private bool _autoOpenTriggeredThisSession;
        private float _introSettleTimer;
        private int _currentStep;
        private Action? _onClosedCallback;

        // Shared chrome
        private TMP_Text? _stepIndicatorText;
        private VRSetupButton? _btnBack;
        private VRSetupButton? _btnNext;
        private TMP_Text? _btnNextLabel;
        private VRSetupButton? _btnSkip;
        private TMP_Text? _btnSkipLabel;

        // Step containers
        private readonly GameObject?[] _stepPages = new GameObject?[StepCount];

        // Step 1 controls (Hand, PlayMode, Height)
        private VRSetupButton? _btnHandLeft;
        private VRSetupButton? _btnHandRight;
        private VRSetupButton? _btnModeSeated;
        private VRSetupButton? _btnModeStanding;
        private TMP_Text? _heightValueText;
        private TMP_Text? _heightStatusText;

        // Step 2 controls (Comfort presets & Haptics)
        private VRSetupButton? _btnPresetComfort;
        private VRSetupButton? _btnPresetBalanced;
        private VRSetupButton? _btnPresetVeteran;
        private TMP_Text? _presetSummaryText;
        private VRSetupButton? _btnHapticsOn;
        private VRSetupButton? _btnHapticsOff;
        private VRSetupButton? _btnUiHapticsOn;
        private VRSetupButton? _btnUiHapticsOff;
        private TMP_Text? _hapticsIntensityText;

        // Step 0 & Step 3 controls (synced from VRControlBindingsRegistry / VRInputMarkup)
        private TMP_Text? _step0TipText;
        private TMP_Text? _step3LeftBodyText;
        private TMP_Text? _step3RightBodyText;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRSetupWizard");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRSetupWizard>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRSetupWizard] Initialized First-Time VR Quick Setup Wizard.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.CloseInternal(markCompleted: false);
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

        public static void Open(bool isFirstRun = false, Action? onClosed = null)
        {
            _instance?.OpenInternal(isFirstRun, onClosed);
        }

        public static void Recenter()
        {
            if (_instance != null && _instance._isOpen)
            {
                _instance.AnchorInFrontOfCamera();
            }
        }

        public static void HandleBackButton()
        {
            var inst = _instance;
            if (inst == null || !inst._isOpen)
                return;

            if (inst._currentStep > 0)
            {
                inst.ShowStep(inst._currentStep - 1);
            }
            else if (!inst._isFirstRun)
            {
                inst.CloseInternal(markCompleted: true);
            }
        }

        public static void HandleMenuButton()
        {
            var inst = _instance;
            if (inst == null || !inst._isOpen)
                return;

            if (!inst._isFirstRun)
            {
                inst.CloseInternal(markCompleted: true);
            }
        }

        private void InitInternal()
        {
            EnsureStaticAssets();
            BuildWizardCanvas();
            VRInputMarkup.OnPresentationChanged += RefreshControlTexts;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            VRInputMarkup.OnPresentationChanged -= RefreshControlTexts;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            DestroyVisuals();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                CloseInternal(markCompleted: false);
                _introSettleTimer = 0f;
                _appliedFont = null;
                DestroyMat(ref _fontMaterial);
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

        // =====================================================================
        // UPDATE & FIRST-RUN AUTO-TRIGGER BEFORE MAIN MENU
        // =====================================================================

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            // Auto-open once before the Main Menu when CompletedSetupVersion < CurrentSetupVersion
            if (!_isOpen &&
                !_autoOpenTriggeredThisSession &&
                !VRGameVersionWarning.IsOpen &&
                VRUIManager.IsIntroScene &&
                VRConfig.CompletedSetupVersion != null &&
                VRConfig.CompletedSetupVersion.Value < CurrentSetupVersion)
            {
                if (!VRCanvasHandler.IsVideoPlaying &&
                    VRCameraController.ActiveRig != null &&
                    VRGameContext.GetActiveCamera() != null &&
                    !VRCameraController.IsWaitingForMenuRigStability)
                {
                    _introSettleTimer += Time.unscaledDeltaTime;
                    if ((VRHeadTracker.IsAnyPoseStable && _introSettleTimer >= AutoOpenSettleSeconds) ||
                        _introSettleTimer >= 2.5f)
                    {
                        _autoOpenTriggeredThisSession = true;
                        OpenInternal(isFirstRun: true, onClosed: null);
                    }
                }
                else
                {
                    _introSettleTimer = 0f;
                }
            }

            if (!_isOpen || _canvas == null)
                return;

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

        private void OpenInternal(bool isFirstRun, Action? onClosed)
        {
            if (_canvasGo == null)
            {
                EnsureStaticAssets();
                BuildWizardCanvas();
            }
            if (_canvasGo == null)
                return;

            _isFirstRun = isFirstRun;
            _onClosedCallback = onClosed;
            _isOpen = true;

            if (!_canvasGo.activeSelf)
            {
                _canvasGo.SetActive(true);
            }

            TryApplyGameFont();
            AnchorInFrontOfCamera();
            ShowStep(0);
            RefreshInteractiveStates();

            if (_heightStatusText != null)
            {
                _heightStatusText.text = GetDefaultHeightHint();
                _heightStatusText.color = ColTextDim;
            }

            _log?.LogInfo($"[VRSetupWizard] Opened VR Quick Setup Wizard (firstRun={isFirstRun}).");
        }

        private void CloseInternal(bool markCompleted)
        {
            if (!_isOpen)
                return;

            _isOpen = false;
            if (_canvasGo != null && _canvasGo.activeSelf)
            {
                _canvasGo.SetActive(false);
            }

            if (markCompleted && VRConfig.CompletedSetupVersion != null)
            {
                if (VRConfig.CompletedSetupVersion.Value < CurrentSetupVersion)
                {
                    VRConfig.CompletedSetupVersion.Value = CurrentSetupVersion;
                }

                try
                {
                    VRConfig.File?.Save();
                }
                catch (Exception ex)
                {
                    _log?.LogWarning($"[VRSetupWizard] Failed saving config on close: {ex.Message}");
                }
            }

            Action? cb = _onClosedCallback;
            _onClosedCallback = null;
            cb?.Invoke();

            _log?.LogInfo($"[VRSetupWizard] Closed VR Quick Setup Wizard (completed={markCompleted}).");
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

            float dist = Mathf.Clamp(VRConfig.MenuDistance.Value - 0.12f, 1.15f, 2.20f);
            Vector3 pos = origin + planarFwd * dist;

            Transform t = _canvasGo.transform;
            t.SetPositionAndRotation(pos, rot);
            float scaleFactor = Mathf.Clamp(dist / 1.65f, 0.78f, 1.25f);
            t.localScale = Vector3.one * (BasePhysicalScale * scaleFactor);
        }

        // =====================================================================
        // STEP NAVIGATION & ACTIONS
        // =====================================================================

        private void ShowStep(int stepIndex)
        {
            _currentStep = Mathf.Clamp(stepIndex, 0, StepCount - 1);

            for (int i = 0; i < _stepPages.Length; i++)
            {
                var page = _stepPages[i];
                if (page != null && page.activeSelf != (i == _currentStep))
                {
                    page.SetActive(i == _currentStep);
                }
            }

            if (_stepIndicatorText != null)
            {
                _stepIndicatorText.text = $"STEP {_currentStep + 1} / {StepCount}";
            }

            if (_btnBack != null)
            {
                _btnBack.gameObject.SetActive(_currentStep > 0);
            }

            if (_btnSkipLabel != null)
            {
                _btnSkipLabel.text = _isFirstRun ? "SKIP SETUP" : "CLOSE";
            }

            if (_btnNextLabel != null)
            {
                _btnNextLabel.text = _currentStep switch
                {
                    0 => "SIGN & RISK IT  >",
                    StepCount - 1 => _isFirstRun ? "FINISH & PLAY" : "DONE",
                    _ => "NEXT  >"
                };
            }

            if (_currentStep == 3)
            {
                RefreshStep3ControlsManual();
            }

            RefreshInteractiveStates();
        }

        private void OnNextClicked()
        {
            if (_currentStep < StepCount - 1)
            {
                ShowStep(_currentStep + 1);
            }
            else
            {
                CloseInternal(markCompleted: true);
            }
        }

        private void OnBackClicked()
        {
            if (_currentStep > 0)
            {
                ShowStep(_currentStep - 1);
            }
        }

        private void SetDominantHand(Handedness hand)
        {
            if (VRConfig.DominantHand != null)
            {
                VRConfig.DominantHand.Value = hand;
            }
            RefreshStep3ControlsManual();
            RefreshInteractiveStates();
        }

        private void SetPlayMode(PlayMode mode)
        {
            if (VRConfig.PlayStyle != null)
            {
                VRConfig.PlayStyle.Value = mode;
            }
            VRManager.ApplyTrackingOriginMode(_log);
            VRCameraController.ScheduleRecenter(alignYaw: false, recenterUi: false, delayFrames: 2);
            VRMainMenuEnvironment.RefreshFloorHeight();

            if (_heightStatusText != null)
            {
                _heightStatusText.text = GetDefaultHeightHint();
                _heightStatusText.color = ColTextDim;
            }
            RefreshInteractiveStates();
        }

        private void AdjustPlayerHeight(float delta)
        {
            if (VRConfig.PlayerHeight == null)
                return;

            float next = Mathf.Clamp((float)Math.Round(VRConfig.PlayerHeight.Value + delta, 2), 1.00f, 2.20f);
            VRConfig.PlayerHeight.Value = next;
            VRCameraController.ApplyLivePlayerHeight();
            VRMainMenuEnvironment.RefreshFloorHeight();
            RefreshInteractiveStates();
        }

        private void OnCalibrateHeightClicked()
        {
            bool ok = VRCameraController.CalibratePlayerHeight(out float measured, out bool fromFloor);
            VRMainMenuEnvironment.RefreshFloorHeight();
            if (_heightStatusText != null)
            {
                if (ok && fromFloor)
                {
                    _heightStatusText.text = string.Format(
                        CultureInfo.InvariantCulture,
                        "Auto-calibrated from floor! Player Height set to {0:0.00} m.",
                        measured);
                    _heightStatusText.color = ColOk;
                }
                else if (ok)
                {
                    _heightStatusText.text = string.Format(
                        CultureInfo.InvariantCulture,
                        "Seated eye level synced to {0:0.00} m. Switch to Standing to auto-measure real height.",
                        measured);
                    _heightStatusText.color = ColAccent;
                }
                else
                {
                    _heightStatusText.text = "Headset looks too close to the floor. Stand up straight and press Calibrate again.";
                    _heightStatusText.color = ColWarn;
                }
            }
            RefreshInteractiveStates();
        }

        private void ApplyComfortPreset(int preset)
        {
            switch (preset)
            {
                case 0: // Comfort
                    VRConfig.LocomotionType.Value = LocomotionMode.Hybrid;
                    VRConfig.TurningMode.Value = TurnMode.Snap;
                    VRConfig.SnapTurnAngle.Value = 45f;
                    VRConfig.ComfortVignetteIntensity.Value = 0.60f;
                    VRConfig.TeleportBlink.Value = true;
                    VRConfig.VehicleHorizonStabilization.Value = VehicleHorizonMode.Full;
                    break;

                case 1: // Balanced
                    VRConfig.LocomotionType.Value = LocomotionMode.Hybrid;
                    VRConfig.TurningMode.Value = TurnMode.Snap;
                    VRConfig.SnapTurnAngle.Value = 45f;
                    VRConfig.ComfortVignetteIntensity.Value = 0.35f;
                    VRConfig.TeleportBlink.Value = true;
                    VRConfig.VehicleHorizonStabilization.Value = VehicleHorizonMode.Full;
                    break;

                case 2: // Veteran
                    VRConfig.LocomotionType.Value = LocomotionMode.Smooth;
                    VRConfig.TurningMode.Value = TurnMode.Smooth;
                    VRConfig.SmoothTurnSpeed.Value = 120f;
                    VRConfig.ComfortVignetteIntensity.Value = 0.0f;
                    VRConfig.TeleportBlink.Value = false;
                    VRConfig.VehicleHorizonStabilization.Value = VehicleHorizonMode.Soft;
                    break;
            }

            RefreshInteractiveStates();
        }

        private int DetectMatchingPreset()
        {
            var loco = VRConfig.LocomotionType.Value;
            var turn = VRConfig.TurningMode.Value;
            float vig = VRConfig.ComfortVignetteIntensity.Value;
            bool blink = VRConfig.TeleportBlink.Value;
            var rover = VRConfig.VehicleHorizonStabilization.Value;

            if (loco == LocomotionMode.Hybrid && turn == TurnMode.Snap && blink && rover == VehicleHorizonMode.Full)
            {
                if (Mathf.Abs(vig - 0.60f) < 0.03f) return 0;
                if (Mathf.Abs(vig - 0.35f) < 0.03f) return 1;
            }

            if (loco == LocomotionMode.Smooth && turn == TurnMode.Smooth && !blink && vig < 0.03f && rover == VehicleHorizonMode.Soft)
            {
                return 2;
            }

            return -1;
        }

        private void SetHapticsEnabled(bool enabled)
        {
            VRConfig.EnableHaptics.Value = enabled;
            if (enabled)
            {
                VRHaptics.PulseTestDemo();
            }
            RefreshInteractiveStates();
        }

        private void SetUiHapticsEnabled(bool enabled)
        {
            VRConfig.EnableUiHaptics.Value = enabled;
            RefreshInteractiveStates();
        }

        private void AdjustHapticsIntensity(float delta)
        {
            float next = Mathf.Clamp((float)Math.Round(VRConfig.HapticsIntensity.Value + delta, 2), 0.10f, 1.50f);
            VRConfig.HapticsIntensity.Value = next;
            VRHaptics.PulseTestDemo();
            RefreshInteractiveStates();
        }

        private void RefreshInteractiveStates()
        {
            bool leftHanded = VRConfig.DominantHand != null && VRConfig.DominantHand.Value == Handedness.Left;
            _btnHandLeft?.SetSelected(leftHanded);
            _btnHandRight?.SetSelected(!leftHanded);

            bool standing = VRConfig.PlayStyle != null && VRConfig.PlayStyle.Value == PlayMode.Standing;
            _btnModeSeated?.SetSelected(!standing);
            _btnModeStanding?.SetSelected(standing);

            if (_heightValueText != null && VRConfig.PlayerHeight != null)
            {
                _heightValueText.text = string.Format(CultureInfo.InvariantCulture, "{0:0.00} m", VRConfig.PlayerHeight.Value);
            }

            int preset = DetectMatchingPreset();
            _btnPresetComfort?.SetSelected(preset == 0);
            _btnPresetBalanced?.SetSelected(preset == 1);
            _btnPresetVeteran?.SetSelected(preset == 2);

            if (_presetSummaryText != null)
            {
                _presetSummaryText.text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Active: {0}  |  {1} Turn  |  Vignette {2:0}%  |  Blink {3}  |  Rover Horizon: {4}",
                    VRConfig.LocomotionType.Value,
                    VRConfig.TurningMode.Value,
                    VRConfig.ComfortVignetteIntensity.Value * 100f,
                    VRConfig.TeleportBlink.Value ? "ON" : "OFF",
                    VRConfig.VehicleHorizonStabilization.Value);
            }

            bool hapticsOn = VRConfig.EnableHaptics.Value;
            _btnHapticsOn?.SetSelected(hapticsOn);
            _btnHapticsOff?.SetSelected(!hapticsOn);

            bool uiHapticsOn = VRConfig.EnableUiHaptics.Value;
            _btnUiHapticsOn?.SetSelected(uiHapticsOn);
            _btnUiHapticsOff?.SetSelected(!uiHapticsOn);

            if (_hapticsIntensityText != null)
            {
                _hapticsIntensityText.text = string.Format(CultureInfo.InvariantCulture, "{0:0}%", VRConfig.HapticsIntensity.Value * 100f);
            }
        }

        private static string GetDefaultHeightHint()
        {
            bool standing = VRConfig.PlayStyle != null && VRConfig.PlayStyle.Value == PlayMode.Standing;
            return standing
                ? "Standing mode: stand up straight and press CALIBRATE to measure your real height from the floor."
                : "Seated mode: use - / + to pick your preferred virtual height (or switch to Standing to auto-measure).";
        }

        // =====================================================================
        // FONT DISCOVERY
        // =====================================================================

        private void TryApplyGameFont()
        {
            if (_canvasGo == null)
                return;

            TMP_FontAsset? targetFont = TMP_Settings.defaultFontAsset;
            if (targetFont == null)
            {
                var hud = Managers.GetManager<BaseHudHandler>();
                if (hud != null && hud.textPositionDecoration != null)
                {
                    targetFont = hud.textPositionDecoration.font;
                }
            }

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
                // Strictly above wizard panels (4060) and strictly below VRVirtualCursor (4100)
                _fontMaterial.renderQueue = 4070;
            }

            TMP_SpriteAsset? iconAsset = VRControlIconAtlas.GetSpriteAssetForQueue(4070, CompareFunction.Always);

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
                if (iconAsset != null)
                {
                    t.spriteAsset = iconAsset;
                }
            }
        }

        // =====================================================================
        // PROCEDURAL UI CONSTRUCTION
        // =====================================================================

        private void BuildWizardCanvas()
        {
            _canvasGo = new GameObject(
                "VRSetupWizard_Canvas",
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
            _canvas.sortingOrder = WizardSortingOrder;

            _raycaster = _canvasGo.GetComponent<GraphicRaycaster>();
            _raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            _rectTransform = _canvasGo.GetComponent<RectTransform>();
            _rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _rectTransform.sizeDelta = new Vector2(CanvasWidth, CanvasHeight);
            _rectTransform.localScale = Vector3.one * BasePhysicalScale;

            // Main Frame (raycastTarget = true so laser never bleeds through)
            var frame = CreateImage(_canvasGo.transform, "Frame", s_PanelSprite, ColFrameBg, raycastTarget: true);
            StretchFill(frame.rectTransform);

            // Top Header Bar (82 px)
            var header = CreateImage(_canvasGo.transform, "Header", s_WhiteSprite, ColHeaderBg, raycastTarget: false);
            SetTopLeftBox(header.rectTransform, 6f, 6f, CanvasWidth - 12f, 76f);

            var brandText = CreateText(header.transform, "Brand", "SENTINEL CORP // THE PLANET VRAFTER  -  QUICK SETUP", 26f, TextAlignmentOptions.Left, ColAccent);
            SetTopLeftBox(brandText.rectTransform, 26f, 0f, 820f, 76f);

            _stepIndicatorText = CreateText(header.transform, "StepIndicator", "STEP 1 / 4", 22f, TextAlignmentOptions.Right, ColTextDim);
            SetTopLeftBox(_stepIndicatorText.rectTransform, 840f, 0f, 220f, 76f);

            (_btnSkip, _btnSkipLabel) = CreateButton(
                header.transform,
                "BtnSkip",
                "SKIP SETUP",
                1080f,
                14f,
                168f,
                48f,
                ColBtnSubtle,
                ColBtnHover,
                20f,
                () => CloseInternal(markCompleted: true));

            // Content Area (y: 96 .. 652)
            BuildStep0Disclaimer(_canvasGo.transform);
            BuildStep1Ergonomics(_canvasGo.transform);
            BuildStep2ComfortAndHaptics(_canvasGo.transform);
            BuildStep3ControlsAndFinish(_canvasGo.transform);

            // Bottom Footer Bar (90 px)
            var footer = CreateImage(_canvasGo.transform, "Footer", s_WhiteSprite, ColHeaderBg, raycastTarget: false);
            SetTopLeftBox(footer.rectTransform, 6f, CanvasHeight - 92f, CanvasWidth - 12f, 86f);

            (_btnBack, _) = CreateButton(
                footer.transform,
                "BtnBack",
                "<  BACK",
                26f,
                15f,
                210f,
                56f,
                ColBtnNormal,
                ColBtnHover,
                24f,
                OnBackClicked);

            var footerHint = CreateText(
                footer.transform,
                "FooterHint",
                "You can reopen this wizard anytime from Options -> VR",
                19f,
                TextAlignmentOptions.Center,
                ColTextDim);
            SetTopLeftBox(footerHint.rectTransform, 250f, 0f, 670f, 86f);

            (_btnNext, _btnNextLabel) = CreateButton(
                footer.transform,
                "BtnNext",
                "SIGN & RISK IT  >",
                936f,
                15f,
                308f,
                56f,
                ColBtnPrimary,
                ColBtnPrimaryHover,
                24f,
                OnNextClicked);

            VRGameContext.SetLayerRecursively(_canvasGo, uiLayer);
            _canvasGo.SetActive(false);
        }

        private GameObject CreateStepPage(Transform parent, int index, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            SetTopLeftBox(rt, 28f, 98f, CanvasWidth - 56f, 554f);
            _stepPages[index] = go;
            return go;
        }

        private void BuildStep0Disclaimer(Transform parent)
        {
            var page = CreateStepPage(parent, 0, "Step0_Disclaimer");
            float w = CanvasWidth - 56f;

            var title = CreateText(page.transform, "Title", "CONVICT NEURAL VISOR WAIVER (AS-IS)", 36f, TextAlignmentOptions.Left, ColTextMain);
            SetTopLeftBox(title.rectTransform, 10f, 4f, w - 20f, 48f);

            var subtitle = CreateText(
                page.transform,
                "Subtitle",
                "Welcome to The Planet VRafter! Before Sentinel Corp drops you on a barren rock, please acknowledge the fine print:",
                22f,
                TextAlignmentOptions.Left,
                ColTextDim);
            SetTopLeftBox(subtitle.rectTransform, 10f, 56f, w - 20f, 36f);

            var card = CreateImage(page.transform, "WaiverCard", s_PanelSprite, ColCardBg, raycastTarget: false);
            SetTopLeftBox(card.rectTransform, 10f, 106f, w - 20f, 326f);

            string waiverBody =
                "This unofficial VR mod is provided strictly AS-IS, with zero warranty and maximum enthusiasm.\n" +
                "The author assumes NO responsibility for:\n\n" +
                "  *  Unexpected crashes, weird physics, or vanished save files  (back up your saves!)\n" +
                "  *  Direct meteor strikes to the forehead while admiring the view in stereo 3D\n" +
                "  *  Accidentally deconstructing your own habitat instead of a storage locker\n" +
                "  *  Forgetting to glance at your wrist watch and suffocating 2 meters from the airlock\n" +
                "  *  Punching your desk or monitor while passionately mining Cobalt";

            var bodyTxt = CreateText(card.transform, "WaiverText", waiverBody, 23f, TextAlignmentOptions.TopLeft, ColTextMain);
            SetTopLeftBox(bodyTxt.rectTransform, 28f, 24f, w - 76f, 284f);
            bodyTxt.textWrappingMode = TextWrappingModes.Normal;

            var tipCard = CreateImage(page.transform, "TipCard", s_WhiteSprite, ColHeaderBg, raycastTarget: false);
            SetTopLeftBox(tipCard.rectTransform, 10f, 450f, w - 20f, 88f);

            _step0TipText = CreateText(
                tipCard.transform,
                "TipText",
                BuildStep0TipText(),
                22f,
                TextAlignmentOptions.Center,
                ColAccent);
            _step0TipText.richText = true;
            _step0TipText.lineSpacing = 8f;
            SetTopLeftBox(_step0TipText.rectTransform, 24f, 8f, w - 68f, 72f);
            _step0TipText.textWrappingMode = TextWrappingModes.Normal;
        }

        private void BuildStep1Ergonomics(Transform parent)
        {
            var page = CreateStepPage(parent, 1, "Step1_Ergonomics");
            float w = CanvasWidth - 56f;

            var title = CreateText(page.transform, "Title", "HANDS, PLAY MODE & HEIGHT", 36f, TextAlignmentOptions.Left, ColTextMain);
            SetTopLeftBox(title.rectTransform, 10f, 4f, w - 20f, 48f);

            // Row 1: Dominant Hand
            var handCard = CreateImage(page.transform, "HandCard", s_PanelSprite, ColCardBg, raycastTarget: false);
            SetTopLeftBox(handCard.rectTransform, 10f, 70f, w - 20f, 118f);

            var handLbl = CreateText(handCard.transform, "Lbl", "DOMINANT HAND", 25f, TextAlignmentOptions.Left, ColTextMain);
            SetTopLeftBox(handLbl.rectTransform, 28f, 16f, 460f, 36f);
            var handDesc = CreateText(handCard.transform, "Desc", "Holds your 6DOF Multitool. Holographic watch sits on the opposite wrist.", 19f, TextAlignmentOptions.Left, ColTextDim);
            SetTopLeftBox(handDesc.rectTransform, 28f, 56f, 540f, 44f);
            handDesc.textWrappingMode = TextWrappingModes.Normal;

            (_btnHandLeft, _) = CreateButton(handCard.transform, "BtnHandLeft", "LEFT HAND", 630f, 26f, 250f, 66f, ColBtnNormal, ColBtnHover, 23f, () => SetDominantHand(Handedness.Left));
            (_btnHandRight, _) = CreateButton(handCard.transform, "BtnHandRight", "RIGHT HAND", 904f, 26f, 250f, 66f, ColBtnNormal, ColBtnHover, 23f, () => SetDominantHand(Handedness.Right));

            // Row 2: Play Mode
            var modeCard = CreateImage(page.transform, "ModeCard", s_PanelSprite, ColCardBg, raycastTarget: false);
            SetTopLeftBox(modeCard.rectTransform, 10f, 206f, w - 20f, 118f);

            var modeLbl = CreateText(modeCard.transform, "Lbl", "PLAY MODE", 25f, TextAlignmentOptions.Left, ColTextMain);
            SetTopLeftBox(modeLbl.rectTransform, 28f, 16f, 460f, 36f);
            var modeDesc = CreateText(modeCard.transform, "Desc", "Seated locks virtual eye height; Standing uses your real-world floor 1:1.", 19f, TextAlignmentOptions.Left, ColTextDim);
            SetTopLeftBox(modeDesc.rectTransform, 28f, 56f, 540f, 44f);
            modeDesc.textWrappingMode = TextWrappingModes.Normal;

            (_btnModeSeated, _) = CreateButton(modeCard.transform, "BtnSeated", "SEATED", 630f, 26f, 250f, 66f, ColBtnNormal, ColBtnHover, 23f, () => SetPlayMode(PlayMode.Seated));
            (_btnModeStanding, _) = CreateButton(modeCard.transform, "BtnStanding", "STANDING", 904f, 26f, 250f, 66f, ColBtnNormal, ColBtnHover, 23f, () => SetPlayMode(PlayMode.Standing));

            // Row 3: Height Calibration
            var heightCard = CreateImage(page.transform, "HeightCard", s_PanelSprite, ColCardBg, raycastTarget: false);
            SetTopLeftBox(heightCard.rectTransform, 10f, 342f, w - 20f, 186f);

            var heightLbl = CreateText(heightCard.transform, "Lbl", "PLAYER HEIGHT CALIBRATION", 25f, TextAlignmentOptions.Left, ColTextMain);
            SetTopLeftBox(heightLbl.rectTransform, 28f, 18f, 480f, 36f);

            CreateButton(heightCard.transform, "BtnHeightMinus", "-", 530f, 22f, 76f, 64f, ColBtnNormal, ColBtnHover, 34f, () => AdjustPlayerHeight(-0.02f));
            _heightValueText = CreateText(heightCard.transform, "HeightVal", "1.75 m", 30f, TextAlignmentOptions.Center, ColAccent);
            SetTopLeftBox(_heightValueText.rectTransform, 614f, 22f, 160f, 64f);
            CreateButton(heightCard.transform, "BtnHeightPlus", "+", 782f, 22f, 76f, 64f, ColBtnNormal, ColBtnHover, 34f, () => AdjustPlayerHeight(0.02f));

            CreateButton(heightCard.transform, "BtnCalibrate", "CALIBRATE HEIGHT", 884f, 22f, 270f, 64f, ColBtnPrimary, ColBtnPrimaryHover, 22f, OnCalibrateHeightClicked);

            _heightStatusText = CreateText(heightCard.transform, "HeightStatus", GetDefaultHeightHint(), 20f, TextAlignmentOptions.Left, ColTextDim);
            SetTopLeftBox(_heightStatusText.rectTransform, 28f, 108f, w - 76f, 60f);
            _heightStatusText.textWrappingMode = TextWrappingModes.Normal;
        }

        private void BuildStep2ComfortAndHaptics(Transform parent)
        {
            var page = CreateStepPage(parent, 2, "Step2_Comfort");
            float w = CanvasWidth - 56f;

            var title = CreateText(page.transform, "Title", "VR COMFORT PRESET & HAPTICS", 36f, TextAlignmentOptions.Left, ColTextMain);
            SetTopLeftBox(title.rectTransform, 10f, 4f, w - 20f, 48f);

            var sub = CreateText(page.transform, "Sub", "Choose a starting comfort profile (every single option can be tweaked later in Options -> VR):", 21f, TextAlignmentOptions.Left, ColTextDim);
            SetTopLeftBox(sub.rectTransform, 10f, 54f, w - 20f, 32f);

            float cardW = (w - 20f - 36f) / 3f;
            float cardY = 98f;
            float cardH = 212f;

            _btnPresetComfort = CreatePresetCard(
                page.transform,
                "PresetComfort",
                "COMFORT",
                "New to VR / Motion Sensitive",
                "Hybrid Walk + Teleport\nSnap Turn 45 deg\nVignette 60%  |  Blink ON\nRover Horizon: Full",
                10f,
                cardY,
                cardW,
                cardH,
                () => ApplyComfortPreset(0));

            _btnPresetBalanced = CreatePresetCard(
                page.transform,
                "PresetBalanced",
                "BALANCED",
                "Recommended Default",
                "Hybrid Walk + Teleport\nSnap Turn 45 deg\nVignette 35%  |  Blink ON\nRover Horizon: Full",
                10f + cardW + 18f,
                cardY,
                cardW,
                cardH,
                () => ApplyComfortPreset(1));

            _btnPresetVeteran = CreatePresetCard(
                page.transform,
                "PresetVeteran",
                "VR VETERAN",
                "Strong VR Legs / Max Immersion",
                "Smooth Locomotion\nSmooth Turn 120 deg/s\nVignette OFF  |  Blink OFF\nRover Horizon: Soft",
                10f + (cardW + 18f) * 2f,
                cardY,
                cardW,
                cardH,
                () => ApplyComfortPreset(2));

            _presetSummaryText = CreateText(page.transform, "PresetSummary", string.Empty, 19f, TextAlignmentOptions.Center, ColAccent);
            SetTopLeftBox(_presetSummaryText.rectTransform, 10f, 320f, w - 20f, 30f);

            // Haptics Card
            var hapCard = CreateImage(page.transform, "HapticsCard", s_PanelSprite, ColCardBg, raycastTarget: false);
            SetTopLeftBox(hapCard.rectTransform, 10f, 362f, w - 20f, 172f);

            var hapTitle = CreateText(hapCard.transform, "HapTitle", "CONTROLLER HAPTIC FEEDBACK", 24f, TextAlignmentOptions.Left, ColTextMain);
            SetTopLeftBox(hapTitle.rectTransform, 26f, 14f, 520f, 34f);

            // Row A: Master + UI toggles
            var masterLbl = CreateText(hapCard.transform, "MasterLbl", "Haptics:", 21f, TextAlignmentOptions.Left, ColTextDim);
            SetTopLeftBox(masterLbl.rectTransform, 26f, 60f, 100f, 44f);
            (_btnHapticsOn, _) = CreateButton(hapCard.transform, "BtnHapOn", "ON", 130f, 58f, 94f, 46f, ColBtnNormal, ColBtnHover, 20f, () => SetHapticsEnabled(true));
            (_btnHapticsOff, _) = CreateButton(hapCard.transform, "BtnHapOff", "OFF", 232f, 58f, 94f, 46f, ColBtnNormal, ColBtnHover, 20f, () => SetHapticsEnabled(false));

            var uiLbl = CreateText(hapCard.transform, "UiLbl", "UI Clicks:", 21f, TextAlignmentOptions.Left, ColTextDim);
            SetTopLeftBox(uiLbl.rectTransform, 360f, 60f, 114f, 44f);
            (_btnUiHapticsOn, _) = CreateButton(hapCard.transform, "BtnUiHapOn", "ON", 476f, 58f, 94f, 46f, ColBtnNormal, ColBtnHover, 20f, () => SetUiHapticsEnabled(true));
            (_btnUiHapticsOff, _) = CreateButton(hapCard.transform, "BtnUiHapOff", "OFF", 578f, 58f, 94f, 46f, ColBtnNormal, ColBtnHover, 20f, () => SetUiHapticsEnabled(false));

            // Row B: Strength
            var strLbl = CreateText(hapCard.transform, "StrLbl", "Strength:", 21f, TextAlignmentOptions.Left, ColTextDim);
            SetTopLeftBox(strLbl.rectTransform, 26f, 118f, 110f, 44f);
            CreateButton(hapCard.transform, "BtnHapMinus", "-", 130f, 114f, 64f, 46f, ColBtnNormal, ColBtnHover, 28f, () => AdjustHapticsIntensity(-0.10f));
            _hapticsIntensityText = CreateText(hapCard.transform, "HapVal", "100%", 23f, TextAlignmentOptions.Center, ColAccent);
            SetTopLeftBox(_hapticsIntensityText.rectTransform, 200f, 114f, 104f, 46f);
            CreateButton(hapCard.transform, "BtnHapPlus", "+", 310f, 114f, 64f, 46f, ColBtnNormal, ColBtnHover, 28f, () => AdjustHapticsIntensity(0.10f));

            // Right side: Big Test Haptics button
            CreateButton(
                hapCard.transform,
                "BtnTestHaptics",
                "TEST HAPTICS",
                876f,
                56f,
                280f,
                74f,
                ColBtnPrimary,
                ColBtnPrimaryHover,
                24f,
                VRHaptics.PulseTestDemo);
        }

        private void BuildStep3ControlsAndFinish(Transform parent)
        {
            var page = CreateStepPage(parent, 3, "Step3_Controls");
            float w = CanvasWidth - 56f;

            var title = CreateText(page.transform, "Title", "QUICK FIELD MANUAL", 36f, TextAlignmentOptions.Left, ColTextMain);
            SetTopLeftBox(title.rectTransform, 10f, 4f, w - 20f, 48f);

            float colW = (w - 20f - 20f) * 0.5f;

            var leftCard = CreateImage(page.transform, "LeftControls", s_PanelSprite, ColCardBg, raycastTarget: false);
            SetTopLeftBox(leftCard.rectTransform, 10f, 66f, colW, 356f);

            var leftHdr = CreateText(leftCard.transform, "Hdr", "ON FOOT & MULTITOOL", 23f, TextAlignmentOptions.Left, ColAccent);
            SetTopLeftBox(leftHdr.rectTransform, 24f, 16f, colW - 48f, 32f);

            VRControlBindingsRegistry.BuildQuickFieldManualBodies(out string leftBody, out string rightBody);

            _step3LeftBodyText = CreateText(leftCard.transform, "Body", leftBody, 21f, TextAlignmentOptions.TopLeft, ColTextMain);
            _step3LeftBodyText.richText = true;
            _step3LeftBodyText.enableAutoSizing = true;
            _step3LeftBodyText.fontSizeMin = 16f;
            _step3LeftBodyText.fontSizeMax = 21f;
            _step3LeftBodyText.lineSpacing = 12f;
            SetTopLeftBox(_step3LeftBodyText.rectTransform, 24f, 58f, colW - 48f, 286f);
            _step3LeftBodyText.textWrappingMode = TextWrappingModes.Normal;

            var rightCard = CreateImage(page.transform, "RightControls", s_PanelSprite, ColCardBg, raycastTarget: false);
            SetTopLeftBox(rightCard.rectTransform, 10f + colW + 20f, 66f, colW, 356f);

            var rightHdr = CreateText(rightCard.transform, "Hdr", "VR FEATURES & ROVER", 23f, TextAlignmentOptions.Left, ColAccent);
            SetTopLeftBox(rightHdr.rectTransform, 24f, 16f, colW - 48f, 32f);

            _step3RightBodyText = CreateText(rightCard.transform, "Body", rightBody, 21f, TextAlignmentOptions.TopLeft, ColTextMain);
            _step3RightBodyText.richText = true;
            _step3RightBodyText.enableAutoSizing = true;
            _step3RightBodyText.fontSizeMin = 16f;
            _step3RightBodyText.fontSizeMax = 21f;
            _step3RightBodyText.lineSpacing = 12f;
            SetTopLeftBox(_step3RightBodyText.rectTransform, 24f, 58f, colW - 48f, 286f);
            _step3RightBodyText.textWrappingMode = TextWrappingModes.Normal;

            var sendOff = CreateImage(page.transform, "SendOff", s_WhiteSprite, ColHeaderBg, raycastTarget: false);
            SetTopLeftBox(sendOff.rectTransform, 10f, 440f, w - 20f, 94f);

            var sendOffTxt = CreateText(
                sendOff.transform,
                "SendOffTxt",
                "Keep an eye on your wrist — oxygen won't breathe itself.\nGood luck out there, and enjoy terraforming the planet in VR!",
                23f,
                TextAlignmentOptions.Center,
                ColOk);
            SetTopLeftBox(sendOffTxt.rectTransform, 24f, 10f, w - 68f, 74f);
            sendOffTxt.textWrappingMode = TextWrappingModes.Normal;
        }

        private static string BuildStep0TipText()
        {
            return VRInputMarkup.Format(
                "LASER TIP: Aim at any button and pull {vr:dom_trigger} to click. Pull {vr:off_trigger} on your other hand at any time to hand off the laser.");
        }

        private void RefreshControlTexts()
        {
            if (_step0TipText != null)
            {
                _step0TipText.text = BuildStep0TipText();
            }
            RefreshStep3ControlsManual();
        }

        private void RefreshStep3ControlsManual()
        {
            if (_step3LeftBodyText == null && _step3RightBodyText == null)
                return;

            VRControlBindingsRegistry.BuildQuickFieldManualBodies(out string leftBody, out string rightBody);
            if (_step3LeftBodyText != null) _step3LeftBodyText.text = leftBody;
            if (_step3RightBodyText != null) _step3RightBodyText.text = rightBody;
        }

        private VRSetupButton CreatePresetCard(
            Transform parent,
            string name,
            string title,
            string subtitle,
            string details,
            float left,
            float top,
            float width,
            float height,
            Action onClick)
        {
            var img = CreateImage(parent, name, s_PanelSprite, ColBtnNormal, raycastTarget: true);
            SetTopLeftBox(img.rectTransform, left, top, width, height);

            var titleTxt = CreateText(img.transform, "Title", title, 28f, TextAlignmentOptions.Center, ColTextMain);
            SetTopLeftBox(titleTxt.rectTransform, 12f, 14f, width - 24f, 36f);

            var subTxt = CreateText(img.transform, "Sub", subtitle, 17f, TextAlignmentOptions.Center, ColAccent);
            SetTopLeftBox(subTxt.rectTransform, 12f, 50f, width - 24f, 26f);

            var detTxt = CreateText(img.transform, "Details", details, 18f, TextAlignmentOptions.Center, ColTextDim);
            SetTopLeftBox(detTxt.rectTransform, 14f, 84f, width - 28f, height - 96f);
            detTxt.textWrappingMode = TextWrappingModes.Normal;

            var btn = img.gameObject.AddComponent<VRSetupButton>();
            btn.Initialize(img, ColBtnNormal, ColBtnHover, ColBtnPress, ColBtnSelected, onClick);
            return btn;
        }

        private (VRSetupButton button, TMP_Text label) CreateButton(
            Transform parent,
            string name,
            string text,
            float left,
            float top,
            float width,
            float height,
            Color baseColor,
            Color hoverColor,
            float fontSize,
            Action onClick)
        {
            var img = CreateImage(parent, name, s_PanelSprite, baseColor, raycastTarget: true);
            SetTopLeftBox(img.rectTransform, left, top, width, height);

            var lbl = CreateText(img.transform, "Label", text, fontSize, TextAlignmentOptions.Center, ColTextMain);
            StretchFill(lbl.rectTransform, 6f, 4f, 6f, 4f);

            var btn = img.gameObject.AddComponent<VRSetupButton>();
            btn.Initialize(img, baseColor, hoverColor, ColBtnPress, ColBtnSelected, onClick);
            return (btn, lbl);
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
                        renderQueue = 4060
                    };
                    s_PanelMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                }
            }
        }
    }

    /// <summary>
    /// Interactive button used inside VRSetupWizard with hover/press/selected visual states.
    /// Implements IPointerClickHandler so VRLaserPointer automatically drives hover & click haptics.
    /// </summary>
    public sealed class VRSetupButton : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerDownHandler,
        IPointerUpHandler,
        IPointerClickHandler
    {
        private Image? _image;
        private Color _baseColor;
        private Color _hoverColor;
        private Color _pressColor;
        private Color _selectedColor;
        private Action? _onClick;

        private bool _isHovered;
        private bool _isPressed;
        private bool _isSelected;

        public void Initialize(
            Image image,
            Color baseColor,
            Color hoverColor,
            Color pressColor,
            Color selectedColor,
            Action onClick)
        {
            _image = image;
            _baseColor = baseColor;
            _hoverColor = hoverColor;
            _pressColor = pressColor;
            _selectedColor = selectedColor;
            _onClick = onClick;
            UpdateColor();
        }

        public void SetSelected(bool selected)
        {
            if (_isSelected == selected)
                return;
            _isSelected = selected;
            UpdateColor();
        }

        private void OnDisable()
        {
            _isHovered = false;
            _isPressed = false;
            UpdateColor();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _isHovered = true;
            UpdateColor();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _isHovered = false;
            _isPressed = false;
            UpdateColor();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;
            _isPressed = true;
            UpdateColor();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _isPressed = false;
            UpdateColor();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;
            _onClick?.Invoke();
        }

        private void UpdateColor()
        {
            if (_image == null)
                return;

            if (_isPressed) _image.color = _pressColor;
            else if (_isHovered) _image.color = _hoverColor;
            else if (_isSelected) _image.color = _selectedColor;
            else _image.color = _baseColor;
        }
    }
}