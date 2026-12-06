using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using BepInEx.Logging;
using SpaceCraft;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Manages the 6DOF / 3DOF VR Camera Rig across all scenes (Intro/Menus and Gameplay).
    /// In gameplay: wraps player Camera in VRCameraRig so player body controller rotates
    /// Yaw without fighting or locking HMD head tracking on the child Camera.
    /// In menus: wraps menu Camera in VRMenuRig with VRHeadTracker for 1:1 room head look.
    /// Single owner of the active rig transform and intro rig lighting.
    /// </summary>
    public class VRCameraController : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _controllerGo;
        private static VRCameraController? _instance;
        private static bool _isQuitting;

        private const float EyeToCrownOffset = 0.12f;
        private const float MinPlayerHeight = 1.00f;
        private const float MaxPlayerHeight = 2.20f;
        private const float DefaultPlayerHeight = 1.75f;

        private Vector3 _playerBaseEyeLocalPos = new Vector3(0f, 1.6f, 0f);
        private float _playerFeetLocalY;
        private float _vanillaEyeHeight = 1.63f;
        private float _appliedPlayerHeight = DefaultPlayerHeight;

        // Cached references for Zero-GC room-scale capsule sync
        private PlayerMainController? _roomScalePlayer;
        private CharacterController? _roomScaleCc;
        private PlayerCanAct? _roomScaleCanAct;
        private PlayerThirdPersonView? _roomScaleTpv;
        private Camera? _playerCamera;
        private Transform? _playerRigTransform;

        private Vector3 _menuBaseWorldPos;
        private float _menuBaseWorldYaw;

        private int _pendingRecenterFrames;
        private bool _pendingRecenterAlignYaw;
        private bool _pendingRecenterUi;
        private bool _pendingWaitForStableMenuRig;
        private float _menuStabilityWaitElapsed;

        public static Transform? ActiveRig { get; private set; }
        public static bool IsWaitingForMenuRigStability => _instance != null && _instance._pendingWaitForStableMenuRig;
        public static event Action<Transform>? OnRigChanged;

        private PlayerLookable? _currentLookable;
        private Camera? _currentMenuCam;
        private float _lastLookableSearchTime = float.NegativeInfinity;

        private int _uiLayerMask;
        private bool _inCinemaMode;
        private Camera? _cinemaCamera;
        private CameraClearFlags _savedClearFlags;
        private Color _savedBgColor;
        private int _savedCullingMask;

        private static readonly FieldInfo? s_PitchField = typeof(PlayerLookable).GetField("_pitch", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo? s_CamField = typeof(PlayerLookable).GetField("_camera", BindingFlags.NonPublic | BindingFlags.Instance);

        private void SetActiveRig(Transform? rig)
        {
            bool changed = ActiveRig != rig;
            ActiveRig = rig;
            UpdateRigLight(rig);

            if (changed && rig != null)
            {
                OnRigChanged?.Invoke(rig);
            }
        }

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            _isQuitting = false;
            _log.LogInfo("Initializing VR Camera Controller...");

            if (_controllerGo == null)
            {
                _controllerGo = new GameObject("VRCameraController");
                DontDestroyOnLoad(_controllerGo);
                _controllerGo.AddComponent<VRCameraController>();
            }

            _log.LogInfo("VR Camera Controller initialized!");
        }

        public static void Shutdown()
        {
            _isQuitting = true;
            ActiveRig = null;
            if (_controllerGo != null)
            {
                Destroy(_controllerGo);
                _controllerGo = null;
            }
            VRGameContext.ClearCachedCamera();
        }

        public static void ScheduleRecenter(bool alignYaw = true, bool recenterUi = true, int delayFrames = 2)
        {
            if (_instance == null) return;
            _instance._pendingWaitForStableMenuRig = false;
            _instance._pendingRecenterFrames = Mathf.Max(_instance._pendingRecenterFrames, delayFrames);
            _instance._pendingRecenterAlignYaw |= alignYaw;
            _instance._pendingRecenterUi |= recenterUi;
        }

        public static void ApplyLivePlayerHeight()
        {
            if (_instance == null)
                return;

            Transform? rig = ActiveRig;
            if (rig == null || rig != _instance._playerRigTransform || VRVehicleController.IsDriving || VREmoteController.IsActive)
                return;

            float newHeight = VRConfig.PlayerHeight != null ? VRConfig.PlayerHeight.Value : DefaultPlayerHeight;
            float delta = newHeight - _instance._appliedPlayerHeight;
            if (Mathf.Abs(delta) < 0.0001f)
                return;

            Vector3 lp = rig.localPosition;
            if (VRManager.IsFloorOriginActive)
            {
                float configuredEyeHeight = newHeight - EyeToCrownOffset;
                lp.y = _instance._playerFeetLocalY + (_instance._vanillaEyeHeight - configuredEyeHeight);
            }
            else
            {
                lp.y += delta;
            }

            rig.localPosition = lp;
            _instance._appliedPlayerHeight = newHeight;
        }

        public static bool CalibratePlayerHeight(out float calibratedMeters, out bool measuredFromFloor)
        {
            calibratedMeters = VRConfig.PlayerHeight != null ? VRConfig.PlayerHeight.Value : DefaultPlayerHeight;
            measuredFromFloor = false;

            var inst = _instance;
            if (inst == null)
                return false;

            Camera? cam = inst._playerCamera != null ? inst._playerCamera : inst._currentMenuCam;
            if (cam == null)
                return false;

            if (cam.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker.UpdatePose();
            }

            float hmdLocalY = cam.transform.localPosition.y;

            if (VRManager.IsFloorOriginActive)
            {
                if (hmdLocalY > 0.4f)
                {
                    float measured = Mathf.Clamp(
                        Mathf.Round((hmdLocalY + EyeToCrownOffset) * 100f) / 100f,
                        MinPlayerHeight,
                        MaxPlayerHeight);

                    if (VRConfig.PlayerHeight != null)
                    {
                        VRConfig.PlayerHeight.Value = measured;
                    }

                    calibratedMeters = measured;
                    measuredFromFloor = true;
                    _log?.LogInfo($"[VRCameraController] Auto-calibrated Standing PlayerHeight = {measured:F2} m (HMD eye Y = {hmdLocalY:F2} m).");
                }
                else
                {
                    _log?.LogWarning($"[VRCameraController] Floor calibration skipped: HMD eye Y ({hmdLocalY:F2} m) is too low.");
                    return false;
                }
            }
            else
            {
                _log?.LogInfo($"[VRCameraController] Calibrated Seated eye level to PlayerHeight = {calibratedMeters:F2} m.");
            }

            Transform? rig = ActiveRig;
            if (rig != null && rig == inst._playerRigTransform && !VRVehicleController.IsDriving && !VREmoteController.IsActive)
            {
                float configuredEyeHeight = calibratedMeters - EyeToCrownOffset;
                Vector3 lp = rig.localPosition;
                lp.y = VRManager.IsFloorOriginActive
                    ? (inst._playerFeetLocalY + (inst._vanillaEyeHeight - configuredEyeHeight))
                    : (inst._playerFeetLocalY + configuredEyeHeight - hmdLocalY);

                rig.localPosition = lp;
                inst._appliedPlayerHeight = calibratedMeters;
            }
            else if (VRVehicleController.IsDriving)
            {
                VRVehicleController.RecenterDriver(alignYaw: false);
            }
            else if (VREmoteController.IsActive)
            {
                VREmoteController.RecenterEmoteView(alignYaw: false);
            }

            return true;
        }

        private void OnNativeTrackingOriginUpdated()
        {
            _log?.LogInfo("[VRCameraController] Native XR recenter event received (Meta button / runtime). Scheduling rig & UI alignment...");
            ScheduleRecenter(alignYaw: true, recenterUi: true, delayFrames: 2);
        }

        private void Awake()
        {
            _instance = this;
            _isQuitting = false;
            int uiLayer = LayerMask.NameToLayer("UI");
            _uiLayerMask = uiLayer >= 0 ? (1 << uiLayer) : 0;
            SceneManager.sceneLoaded += OnSceneLoaded;
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            VRManager.OnTrackingOriginUpdated += OnNativeTrackingOriginUpdated;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            VRManager.OnTrackingOriginUpdated -= OnNativeTrackingOriginUpdated;
            if (_instance == this) _instance = null;
        }

        private void OnBeginCameraRendering(UnityEngine.Rendering.ScriptableRenderContext context, Camera cam)
        {
            if (_isQuitting || VRManager.IsShuttingDown || !VRManager.IsInitialized)
                return;

            // 1. Disable the secondary black UI camera (depth=10), which renders the helmet over Camera.main
            if (cam != Camera.main &&
                cam.targetTexture == null &&
                cam.depth > 0f &&
                cam.clearFlags == CameraClearFlags.SolidColor &&
                _uiLayerMask != 0 &&
                cam.cullingMask == _uiLayerMask)
            {
                cam.stereoTargetEye = StereoTargetEyeMask.None;
                if (cam.TryGetComponent<UniversalAdditionalCameraData>(out var secondaryUrp))
                {
                    secondaryUrp.allowXRRendering = false;
                    secondaryUrp.renderPostProcessing = false;
                }
                cam.enabled = false;
                return;
            }

            // 2. VR Cinema mode during video playback: solid black background + UI layer only + sufficient farClipPlane
            if (cam == Camera.main && _uiLayerMask != 0)
            {
                if (VRCanvasHandler.IsVideoPlaying)
                {
                    if (!_inCinemaMode || _cinemaCamera != cam)
                    {
                        _savedClearFlags = cam.clearFlags;
                        _savedBgColor = cam.backgroundColor;
                        _savedCullingMask = cam.cullingMask;
                        _cinemaCamera = cam;
                        _inCinemaMode = true;
                    }

                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = Color.black;
                    cam.cullingMask = _uiLayerMask;

                    float minFar = VRConfig.MenuDistance.Value + 2f;
                    if (cam.farClipPlane < minFar)
                    {
                        cam.farClipPlane = minFar;
                    }
                }
                else if (_inCinemaMode && _cinemaCamera == cam)
                {
                    cam.clearFlags = _savedClearFlags;
                    cam.backgroundColor = _savedBgColor;
                    cam.cullingMask = _savedCullingMask | _uiLayerMask;
                    _inCinemaMode = false;
                    _cinemaCamera = null;
                }
            }

            if (cam.TryGetComponent<UniversalAdditionalCameraData>(out var urpData))
            {
                if (cam.targetTexture != null || Patches.MapPatches.IsMapCamera(cam))
                {
                    if (Patches.MapPatches.IsMapCamera(cam))
                    {
                        cam.stereoTargetEye = StereoTargetEyeMask.None;
                        urpData.allowXRRendering = false;
                    }
                    if (urpData.renderPostProcessing)
                    {
                        urpData.renderPostProcessing = false;
                    }
                    return;
                }

                bool allowPost = !_inCinemaMode &&
                                 VRConfig.EnablePostProcessing.Value &&
                                 VRPostProcessFixup.IsPostProcessReady;

                if (allowPost)
                {
                    VRPostProcessFixup.EnsureRendererPatched(urpData.scriptableRenderer);
                    if (!urpData.renderPostProcessing)
                    {
                        urpData.renderPostProcessing = true;
                    }
                }
                else if (urpData.renderPostProcessing)
                {
                    urpData.renderPostProcessing = false;
                }
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single)
                return;

            _inCinemaMode = false;
            _cinemaCamera = null;

            _currentLookable = null;
            _currentMenuCam = null;
            _playerCamera = null;
            _playerRigTransform = null;
            _roomScalePlayer = null;
            _roomScaleCc = null;
            _roomScaleCanAct = null;
            _roomScaleTpv = null;
            _appliedPlayerHeight = VRConfig.PlayerHeight != null ? VRConfig.PlayerHeight.Value : DefaultPlayerHeight;
            _pendingRecenterFrames = 0;
            _pendingRecenterAlignYaw = false;
            _pendingRecenterUi = false;
            _pendingWaitForStableMenuRig = false;
            _menuStabilityWaitElapsed = 0f;
            _lastLookableSearchTime = float.NegativeInfinity;
            VRHeadTracker.ResetGlobalStability();
            VRGameContext.ClearCachedCamera();
            SetActiveRig(null);
        }

        private void Update()
        {
            if (_isQuitting || VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            VRManager.EnsureSubsystemsRunning(_log);
            VRGameContext.UpdateActiveCamera();

            // 1. In Gameplay: Rig player camera if PlayerLookable exists (skip full-scene searches in Intro/Menu)
            if (!VRUIManager.IsIntroScene && (_currentLookable == null || _currentLookable.m_Camera == null || _currentLookable.m_Camera != _playerRigTransform))
            {
                CheckAndSetupPlayerCamera();
            }

            // 2. In Menus/Intro: If no gameplay player exists, ensure active menu camera has VR tracking
            if (_currentLookable == null)
            {
                CheckAndSetupMenuCamera();
            }
        }

        private void UpdateRigLight(Transform? rig)
        {
            if (rig == null)
                return;

            var rigLight = rig.Find("VR_RigLight")?.gameObject;
            if (rigLight == null && VRUIManager.IsIntroScene)
            {
                var lightGo = new GameObject("VR_RigLight");
                lightGo.transform.SetParent(rig, false);
                lightGo.transform.localPosition = new Vector3(0f, 0.25f, -0.1f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.range = 5.0f;
                light.intensity = 1.5f;
                light.color = new Color(0.95f, 0.95f, 1.0f);
                light.shadows = LightShadows.None;
                light.cullingMask = ~0;
                rigLight = lightGo;
                _log?.LogInfo("[VRCameraController] Added VR_RigLight point light to illuminate controllers in dark menus.");
            }

            if (rigLight != null)
            {
                rigLight.SetActive(VRUIManager.IsIntroScene);
            }
        }

        private void CheckAndSetupPlayerCamera()
        {
            PlayerLookable? lookable = null;

            var activePlayer = VRGameContext.GetActivePlayer();
            if (activePlayer != null)
            {
                lookable = activePlayer.GetPlayerLookable();
            }

            // Fallback to finding PlayerLookable in scene with 0.25s throttling
            if (lookable == null)
            {
                if (Time.unscaledTime - _lastLookableSearchTime >= 0.25f)
                {
                    _lastLookableSearchTime = Time.unscaledTime;
                    lookable = FindAnyObjectByType<PlayerLookable>();
                }
            }

            if (lookable == null)
                return;

            // If already rigged to this lookable, nothing to do
            if (lookable == _currentLookable && lookable.m_Camera != null && lookable.m_Camera == _playerRigTransform)
                return;

            SetupPlayerRig(lookable);
        }

        private void SetupPlayerRig(PlayerLookable lookable)
        {
            Camera? cam = null;
            if (lookable.m_Camera != null)
            {
                cam = lookable.m_Camera.GetComponent<Camera>();
            }
            if (cam == null)
            {
                cam = lookable.GetComponentInChildren<Camera>();
            }

            if (cam == null)
                return;

            Transform camTransform = cam.transform;

            // If already child of VRCameraRig, ensure m_Camera points to it
            if (camTransform.parent != null && camTransform.parent.name == "VRCameraRig")
            {
                lookable.m_Camera = camTransform.parent;
                _playerCamera = cam;
                _currentLookable = lookable;
                _playerRigTransform = camTransform.parent;
                SetActiveRig(camTransform.parent);
                EnsureHeadTracker(cam);
                VREmoteController.BindPlayerCamera(cam);
                return;
            }

            _log?.LogInfo($"[VRCameraController] Wrapping player camera '{cam.name}' in VRCameraRig...");

            Transform? originalParent = camTransform.parent;
            Vector3 originalLocalPos = camTransform.localPosition;
            _playerBaseEyeLocalPos = originalLocalPos;
            if (lookable.TryGetComponent<CharacterController>(out var cc))
            {
                Vector3 feetWorld = cc.transform.TransformPoint(
                    new Vector3(cc.center.x, cc.center.y - cc.height * 0.5f, cc.center.z));
                _playerFeetLocalY = originalParent != null
                    ? originalParent.InverseTransformPoint(feetWorld).y
                    : (originalLocalPos.y - 1.6f);
            }
            else
            {
                _playerFeetLocalY = originalLocalPos.y - 1.6f;
            }
            _vanillaEyeHeight = Mathf.Clamp(_playerBaseEyeLocalPos.y - _playerFeetLocalY, 1.0f, 2.0f);
            _appliedPlayerHeight = VRConfig.PlayerHeight != null ? VRConfig.PlayerHeight.Value : DefaultPlayerHeight;
            _playerCamera = cam;

            // Create VRCameraRig GameObject as new parent for the Camera
            // Level horizon: Player body already controls Yaw, so rig localRotation is Quaternion.identity
            GameObject rigGo = new GameObject("VRCameraRig");
            rigGo.transform.SetParent(originalParent, false);
            rigGo.transform.localPosition = originalLocalPos;
            rigGo.transform.localRotation = Quaternion.identity;
            rigGo.transform.localScale = Vector3.one;

            // Reparent player camera under VRCameraRig with zeroed local offsets
            camTransform.SetParent(rigGo.transform, false);
            camTransform.localPosition = Vector3.zero;
            camTransform.localRotation = Quaternion.identity;

            // Let PlayerLookable drive VRCameraRig (Yaw/Pitch) instead of child Camera
            lookable.m_Camera = rigGo.transform;

            // Disable vertical mouse pitch on player body in VR (HMD drives vertical pitch directly)
            lookable.PitchSpeed = 0f;
            s_PitchField?.SetValue(lookable, 0f);

            // Update private _camera on PlayerLookable to point to the real Camera component
            s_CamField?.SetValue(lookable, cam);

            // Attach VRHeadTracker to the child Camera for HMD 6DOF tracking
            EnsureHeadTracker(cam);
            VREmoteController.BindPlayerCamera(cam);

            // Mitigate artificial camera shake from meteor impacts for VR vestibular comfort
            var shake = lookable.GetComponent<PlayerCameraShake>();
            if (shake != null)
            {
                shake.SetShakeSensitivity(0f);
                _log?.LogInfo("[VRCameraController] Disabled PlayerCameraShake for VR comfort.");
            }

            _currentLookable = lookable;
            _playerRigTransform = rigGo.transform;
            SetActiveRig(rigGo.transform);

            _log?.LogInfo("[VRCameraController] VRCameraRig successfully created! Player controller now drives rig, child Camera drives 6DOF HMD pose.");
            ScheduleRecenter(alignYaw: true, recenterUi: false, delayFrames: 2);
        }

        private void CheckAndSetupMenuCamera()
        {
            Camera? cam = VRGameContext.GetActiveCamera();
            if (!VRGameContext.IsValidSceneCamera(cam))
                return;

            if (cam == _currentMenuCam && cam!.GetComponent<VRHeadTracker>() != null)
                return;

            if (cam!.GetComponentInParent<PlayerLookable>() != null)
                return;

            SetupMenuRig(cam);
        }

        private void SetupMenuRig(Camera cam)
        {
            Transform camTransform = cam.transform;
            Transform? parent = camTransform.parent;

            // If already child of VRMenuRig or VRCameraRig, just ensure tracker
            if (parent != null && (parent.name == "VRMenuRig" || parent.name == "VRCameraRig"))
            {
                EnsureHeadTracker(cam);
                _currentMenuCam = cam;
                SetActiveRig(parent);
                return;
            }

            _log?.LogInfo($"[VRCameraController] Wrapping menu camera '{cam.name}' in VRMenuRig...");

            Vector3 worldPos = camTransform.position;
            Quaternion worldRot = camTransform.rotation;
            _menuBaseWorldPos = worldPos;
            _menuBaseWorldYaw = worldRot.eulerAngles.y;

            // Level horizon: keep only Yaw so roll/pitch do not tilt the menu horizon
            GameObject menuRig = new GameObject("VRMenuRig");
            menuRig.transform.SetParent(parent, false);
            menuRig.transform.position = worldPos;
            menuRig.transform.rotation = Quaternion.Euler(0f, worldRot.eulerAngles.y, 0f);
            menuRig.transform.localScale = Vector3.one;

            camTransform.SetParent(menuRig.transform, false);
            camTransform.localPosition = Vector3.zero;
            camTransform.localRotation = Quaternion.identity;

            EnsureHeadTracker(cam);
            _currentMenuCam = cam;
            SetActiveRig(menuRig.transform);

            _log?.LogInfo($"[VRCameraController] Menu camera '{cam.name}' wrapped in VRMenuRig with active VRHeadTracker.");
            _pendingWaitForStableMenuRig = true;
            _menuStabilityWaitElapsed = 0f;
        }

        private void EnsureHeadTracker(Camera cam)
        {
            cam.stereoTargetEye = StereoTargetEyeMask.Both;
            cam.nearClipPlane = 0.02f;
            cam.backgroundColor = Color.black;

            if (_uiLayerMask != 0)
            {
                cam.cullingMask |= _uiLayerMask;
            }

            var additionalData = cam.GetComponent<UniversalAdditionalCameraData>();
            if (additionalData != null)
            {
                additionalData.allowXRRendering = true;
                // Flat URP builds strip XR passes from post-processing shaders (UberPost/FinalPost pass 1),
                // which causes RenderingCommandBuffer invalid pass index crashes. Disabling post-processing
                // on the VR camera eliminates this crash and provides maximum clarity and performance.
                bool allowPost = VRConfig.EnablePostProcessing.Value && VRPostProcessFixup.IsPostProcessReady;
                if (allowPost)
                {
                    VRPostProcessFixup.EnsureRendererPatched(additionalData.scriptableRenderer);
                }
                additionalData.renderPostProcessing = allowPost;
            }

            if (!cam.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker = cam.gameObject.AddComponent<VRHeadTracker>();
                tracker.Initialize(_log);
                _log?.LogInfo($"[VRCameraController] Attached VRHeadTracker to '{cam.name}'");
            }
        }

        private void LateUpdate()
        {
            if (_pendingWaitForStableMenuRig)
            {
                _menuStabilityWaitElapsed += Time.unscaledDeltaTime;
                if (VRHeadTracker.IsAnyPoseStable || _menuStabilityWaitElapsed >= 2.0f)
                {
                    _pendingWaitForStableMenuRig = false;
                    ApplyRecenterNow(alignYaw: false, recenterUi: false);
                }
                return;
            }

            if (_pendingRecenterFrames > 0)
            {
                _pendingRecenterFrames--;
                if (_pendingRecenterFrames == 0)
                {
                    bool alignYaw = _pendingRecenterAlignYaw;
                    bool recenterUi = _pendingRecenterUi;
                    _pendingRecenterAlignYaw = false;
                    _pendingRecenterUi = false;

                    ApplyRecenterNow(alignYaw, recenterUi);
                }
                return;
            }

            UpdateRoomScaleCapsuleSync();
        }

        private void ApplyRecenterNow(bool alignYaw, bool recenterUi)
        {
            Transform? rig = ActiveRig;
            if (rig == null)
                return;

            if (VRVehicleController.IsDriving)
            {
                VRVehicleController.RecenterDriver(alignYaw);
                VRMenuAnchorManager.RecenterGameplayHud();
                if (recenterUi)
                {
                    VRUIManager.RecenterAll();
                }
                VRComfortOverlay.NotifyTeleported();
                return;
            }

            if (VREmoteController.IsActive)
            {
                VREmoteController.RecenterEmoteView(alignYaw);
                VRMenuAnchorManager.RecenterGameplayHud();
                if (recenterUi)
                {
                    VRUIManager.RecenterAll();
                }
                VRComfortOverlay.NotifyTeleported();
                return;
            }

            // Gameplay rig
            if (_currentLookable != null && _playerCamera != null && rig == _playerRigTransform)
            {
                if (_playerCamera.TryGetComponent<VRHeadTracker>(out var tracker))
                {
                    tracker.UpdatePose();
                }

                Vector3 hmdLocalPos = _playerCamera.transform.localPosition;
                float hmdYaw = _playerCamera.transform.localEulerAngles.y;
                float playerHeight = VRConfig.PlayerHeight != null ? VRConfig.PlayerHeight.Value : DefaultPlayerHeight;
                float configuredEyeHeight = playerHeight - EyeToCrownOffset;

                Quaternion rigRot = alignYaw
                    ? Quaternion.Euler(0f, -hmdYaw, 0f)
                    : rig.localRotation;

                Vector3 rotatedHmd = rigRot * hmdLocalPos;
                rig.localRotation = rigRot;

                if (VRManager.IsFloorOriginActive)
                {
                    // Standing (Floor): align calibrated standing eye height to the game's canonical eye height
                    rig.localPosition = new Vector3(
                        _playerBaseEyeLocalPos.x - rotatedHmd.x,
                        _playerFeetLocalY + (_vanillaEyeHeight - configuredEyeHeight),
                        _playerBaseEyeLocalPos.z - rotatedHmd.z);
                }
                else
                {
                    // Seated (Device): place seated eye level at configured PlayerHeight above in-game feet
                    rig.localPosition = new Vector3(
                        _playerBaseEyeLocalPos.x - rotatedHmd.x,
                        _playerFeetLocalY + configuredEyeHeight - rotatedHmd.y,
                        _playerBaseEyeLocalPos.z - rotatedHmd.z);
                }

                _appliedPlayerHeight = playerHeight;
                VRMenuAnchorManager.RecenterGameplayHud();

                _log?.LogInfo($"[VRCameraController] Recentered VRCameraRig (floor={VRManager.IsFloorOriginActive}, alignYaw={alignYaw}, height={playerHeight:F2}m, vanillaEye={_vanillaEyeHeight:F2}m, hmdLocalPos={hmdLocalPos}, hmdYaw={hmdYaw:F1}).");
            }
            // Menu rig
            else if (_currentMenuCam != null && rig.name == "VRMenuRig")
            {
                if (_currentMenuCam.TryGetComponent<VRHeadTracker>(out var tracker))
                {
                    tracker.UpdatePose();
                }

                Vector3 hmdLocalPos = _currentMenuCam.transform.localPosition;
                float hmdYaw = _currentMenuCam.transform.localEulerAngles.y;

                Quaternion rigRot = alignYaw
                    ? Quaternion.Euler(0f, _menuBaseWorldYaw - hmdYaw, 0f)
                    : rig.rotation;

                rig.rotation = rigRot;
                rig.position = _menuBaseWorldPos - (rigRot * hmdLocalPos);
                VRMainMenuEnvironment.RefreshFloorHeight();

                _log?.LogInfo($"[VRCameraController] Recentered VRMenuRig (alignYaw={alignYaw}, hmdYaw={hmdYaw:F1}).");
            }

            if (recenterUi)
            {
                VRUIManager.RecenterAll();
            }

            VRComfortOverlay.NotifyTeleported();
        }

        private void UpdateRoomScaleCapsuleSync()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            if (_currentLookable == null || _playerCamera == null)
                return;

            Transform? rig = ActiveRig;
            if (rig == null || rig != _playerRigTransform)
                return;

            if (VRVehicleController.IsDriving ||
                VRTeleportController.IsAiming ||
                VRGameContext.IsAnyWindowOrMenuOpen())
            {
                return;
            }

            var player = VRGameContext.GetActivePlayer();
            if (player == null)
                return;

            if (player != _roomScalePlayer)
            {
                _roomScalePlayer = player;
                _roomScaleCc = player.GetComponent<CharacterController>();
                _roomScaleCanAct = player.GetComponent<PlayerCanAct>();
                _roomScaleTpv = player.GetPlayerThirdPersonView();
            }

            if (_roomScaleCc == null || !_roomScaleCc.enabled)
                return;

            if (_roomScaleCanAct != null && !_roomScaleCanAct.GetCanMove())
                return;

            if (_roomScaleTpv != null && _roomScaleTpv.GetIsActive())
                return;

            if (_playerCamera.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker.UpdatePose();
            }

            Vector3 ccCenterWorld = player.transform.TransformPoint(_roomScaleCc.center);
            Vector3 hmdWorld = _playerCamera.transform.position;

            float dx = hmdWorld.x - ccCenterWorld.x;
            float dz = hmdWorld.z - ccCenterWorld.z;
            float distSq = dx * dx + dz * dz;

            // Ignore micro head tremor (< 1.5 cm)
            if (distSq <= 0.000225f)
                return;

            Vector3 step = new Vector3(dx, 0f, dz);
            const float maxStepPerFrame = 0.25f;
            if (distSq > maxStepPerFrame * maxStepPerFrame)
            {
                step *= maxStepPerFrame / Mathf.Sqrt(distSq);
            }

            bool wasGrounded = _roomScaleCc.isGrounded;
            Vector3 posBefore = player.transform.position;

            // Keep CharacterController.isGrounded intact during horizontal room-scale steps on ground
            _roomScaleCc.Move(new Vector3(step.x, wasGrounded ? -0.02f : 0f, step.z));

            Vector3 actualMoved = player.transform.position - posBefore;
            float movedX = actualMoved.x;
            float movedZ = actualMoved.z;

            if (movedX * movedX + movedZ * movedZ > 0.0000001f)
            {
                Vector3 rigPos = rig.position;
                rig.position = new Vector3(rigPos.x - movedX, rigPos.y, rigPos.z - movedZ);
            }
        }
    }
}
