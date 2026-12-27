using System;
using System.Collections.Generic;
using BepInEx.Logging;
using EVP;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using UnityEngine.SceneManagement;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Stage 5: Nomad Rover VR driver controller.
    /// Locks the cockpit to 1st-person VR without disabling CinemachineBrain or _localAnimator,
    /// applies configurable horizon stabilization (Full / Soft / Off) and seated eye calibration
    /// directly to VRCameraRig, hides the local 3rd-person avatar renderers,
    /// and feeds analog VR throttle/brake/steer/jetpack controls.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class VRVehicleController : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRVehicleController? _instance;

        public static bool IsDriving => _instance != null && _instance._activeControl != null && _instance._activeControl.enabled;
        public static ActionTakeControl? ActiveControl => _instance?._activeControl;
        public static float CurrentSpeed => (_instance != null && _instance._vehicleTarget != null) ? Mathf.Abs(_instance._vehicleTarget.speed) : 0f;
        public static Transform? ActiveVehicleRoot => (_instance != null && _instance._vehicleTarget != null) ? _instance._vehicleTarget.transform : null;

        // ActionTakeControl reflection caches (Zero-GC)
        private static AccessTools.FieldRef<ActionTakeControl, Transform>? s_FpsRef;
        private static AccessTools.FieldRef<ActionTakeControl, VehicleController>? s_TargetRef;
        private static AccessTools.FieldRef<ActionTakeControl, VehicleShareData>? s_ShareDataRef;
        private static AccessTools.FieldRef<ActionTakeControl, VehicleEquipment>? s_VehicleEquipRef;
        private static Action<ActionTakeControl>? s_ResetVehicle;

        // PlayerThirdPersonView reflection cache
        private static AccessTools.FieldRef<PlayerThirdPersonView, GameObject>? s_FullModelRef;

        // VehicleJetpack reflection caches (Zero-GC)
        private static AccessTools.FieldRef<VehicleJetpack, float>? s_JpHeightRef;
        private static AccessTools.FieldRef<VehicleJetpack, float>? s_JpUpSpeedRef;
        private static AccessTools.FieldRef<VehicleJetpack, float>? s_JpSmoothTimeRef;
        private static AccessTools.FieldRef<VehicleJetpack, float>? s_JpAccelRef;
        private static AccessTools.FieldRef<VehicleJetpack, Rigidbody>? s_JpRbRef;
        private static AccessTools.FieldRef<VehicleJetpack, CharacterController>? s_JpCcRef;
        private static AccessTools.FieldRef<VehicleJetpack, GameObject[]>? s_JpToActivateRef;
        private static AccessTools.FieldRef<VehicleJetpack, GameObject[]>? s_JpToActivateFwdRef;
        private static AccessTools.FieldRef<VehicleJetpack, ActionTakeControl>? s_JpDriveRef;
        private static AccessTools.FieldRef<VehicleJetpack, float>? s_JpUpRef;
        private static AccessTools.FieldRef<VehicleJetpack, float>? s_JpAngSpeedRef;
        private static AccessTools.FieldRef<VehicleJetpack, float>? s_JpSpeedRef;
        private static AccessTools.FieldRef<VehicleJetpack, Vector3>? s_JpVelFwdRef;
        private static AccessTools.FieldRef<VehicleJetpack, Vector3>? s_JpVelUpRef;
        private static AccessTools.FieldRef<VehicleJetpack, bool>? s_JpActiveRef;
        private static AccessTools.FieldRef<VehicleJetpack, PlayerMainController>? s_JpPlayerRef;
        private static AccessTools.FieldRef<VehicleJetpack, VehicleController>? s_JpVehicleRef;
        private static AccessTools.FieldRef<VehicleJetpack, VehicleAudio>? s_JpAudioRef;
        private static AccessTools.FieldRef<VehicleJetpack, float>? s_JpTargetVolRef;
        private static bool s_JetpackFieldsReady;

        private ActionTakeControl? _activeControl;
        private Transform? _fpsTransform;
        private VehicleController? _vehicleTarget;
        private VehicleShareData? _shareData;
        private VehicleEquipment? _vehicleEquipment;
        private PlayerThirdPersonView? _thirdPersonView;

        private readonly List<Renderer> _hiddenFullModelRenderers = new List<Renderer>(16);

        // Seated calibration & horizon stabilization state
        private Vector3 _calibratedHmdPos;
        private float _calibratedHmdYaw;
        private float _cockpitYawOffset;
        private Quaternion _smoothedTilt = Quaternion.identity;

        private float _airborneTime;
        private bool _wasGrounded = true;
        private Rigidbody? _vehicleRb;
        private Vector3 _prevVehicleVelocity;
        private bool _hasPrevVehicleVelocity;
        private float _lastImpactHapticTime;
        private float _ignoreImpactUntil;

        // Continuous VR driving inputs (set by VRInputManager each frame)
        private float _vrThrottle;
        private float _vrBrake;
        private float _vrSteer;
        private bool _vrJetpackHeld;
        private bool _vrDescendHeld;

        public static float VrThrottle => _instance != null ? _instance._vrThrottle : 0f;
        public static float VrBrake => _instance != null ? _instance._vrBrake : 0f;
        public static float VrSteer => _instance != null ? _instance._vrSteer : 0f;
        public static bool VrJetpackHeld => _instance != null && _instance._vrJetpackHeld;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            CacheReflection();

            if (_go == null)
            {
                _go = new GameObject("VRVehicleController");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRVehicleController>();
                SceneManager.sceneLoaded += _instance.OnSceneLoaded;
            }

            _log.LogInfo("[VRVehicleController] Initialized Nomad Rover VR Controller.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                SceneManager.sceneLoaded -= _instance.OnSceneLoaded;
                _instance.EndDrivingSession(recenterPlayer: false);
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        private static void CacheReflection()
        {
            s_FpsRef = BindField<ActionTakeControl, Transform>("_fps");
            s_TargetRef = BindField<ActionTakeControl, VehicleController>("_target");
            s_ShareDataRef = BindField<ActionTakeControl, VehicleShareData>("_vehicleShareData");
            s_VehicleEquipRef = BindField<ActionTakeControl, VehicleEquipment>("_vehicleEquipment");
            s_FullModelRef = BindField<PlayerThirdPersonView, GameObject>("_fullModel");

            var resetMi = AccessTools.Method(typeof(ActionTakeControl), "ResetVehicle", Type.EmptyTypes);
            if (resetMi != null)
            {
                s_ResetVehicle = (Action<ActionTakeControl>)Delegate.CreateDelegate(typeof(Action<ActionTakeControl>), resetMi);
            }

            s_JpHeightRef = BindField<VehicleJetpack, float>("_height");
            s_JpUpSpeedRef = BindField<VehicleJetpack, float>("_upSpeed");
            s_JpSmoothTimeRef = BindField<VehicleJetpack, float>("_smoothTime");
            s_JpAccelRef = BindField<VehicleJetpack, float>("_acceleration");
            s_JpRbRef = BindField<VehicleJetpack, Rigidbody>("_rigidBody");
            s_JpCcRef = BindField<VehicleJetpack, CharacterController>("_characterController");
            s_JpToActivateRef = BindField<VehicleJetpack, GameObject[]>("_toActivate");
            s_JpToActivateFwdRef = BindField<VehicleJetpack, GameObject[]>("_toActivateOnForward");
            s_JpDriveRef = BindField<VehicleJetpack, ActionTakeControl>("_drive");
            s_JpUpRef = BindField<VehicleJetpack, float>("_up");
            s_JpAngSpeedRef = BindField<VehicleJetpack, float>("_currentAngularSpeed");
            s_JpSpeedRef = BindField<VehicleJetpack, float>("_currentSpeed");
            s_JpVelFwdRef = BindField<VehicleJetpack, Vector3>("_currentVelocityForward");
            s_JpVelUpRef = BindField<VehicleJetpack, Vector3>("_currentVelocityUp");
            s_JpActiveRef = BindField<VehicleJetpack, bool>("_active");
            s_JpPlayerRef = BindField<VehicleJetpack, PlayerMainController>("_player");
            s_JpVehicleRef = BindField<VehicleJetpack, VehicleController>("_vehicle");
            s_JpAudioRef = BindField<VehicleJetpack, VehicleAudio>("_vehicleAudio");
            s_JpTargetVolRef = BindField<VehicleJetpack, float>("_targetVolume");

            s_JetpackFieldsReady =
                s_JpHeightRef != null && s_JpUpSpeedRef != null && s_JpSmoothTimeRef != null &&
                s_JpAccelRef != null && s_JpRbRef != null && s_JpCcRef != null &&
                s_JpToActivateRef != null && s_JpToActivateFwdRef != null && s_JpDriveRef != null &&
                s_JpUpRef != null && s_JpAngSpeedRef != null && s_JpSpeedRef != null &&
                s_JpVelFwdRef != null && s_JpVelUpRef != null && s_JpActiveRef != null &&
                s_JpPlayerRef != null && s_JpVehicleRef != null && s_JpAudioRef != null &&
                s_JpTargetVolRef != null;
        }

        private static AccessTools.FieldRef<T, F>? BindField<T, F>(string fieldName)
        {
            try
            {
                return AccessTools.FieldRefAccess<T, F>(fieldName);
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRVehicleController] Failed to bind {typeof(T).Name}.{fieldName}: {ex.Message}");
                return null;
            }
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRender;
        }

        private void OnBeforeRender()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized || !IsDriving)
                return;

            if (VRGameContext.IsAnyWindowOrMenuOpen())
                return;

            Camera? activeCam = VRGameContext.GetActiveCamera();
            if (activeCam != null && activeCam.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker.UpdatePose();
            }

            VRCanvasHandler.SyncDrivingHudCanvases();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                EndDrivingSession(recenterPlayer: false);
            }
        }

        // =====================================================================
        // SESSION LIFECYCLE
        // =====================================================================

        public static void NotifyDrivingActive(ActionTakeControl control)
        {
            if (_instance == null || control == null || !control.enabled)
                return;

            if (_instance._activeControl == control)
                return;

            _instance.BeginDrivingSession(control);
        }

        public static void NotifyDrivingEnded(ActionTakeControl control)
        {
            if (_instance == null || control == null)
                return;

            if (_instance._activeControl == control)
            {
                _instance.EndDrivingSession(recenterPlayer: true);
            }
        }

        private void BeginDrivingSession(ActionTakeControl control)
        {
            VREmoteController.YieldToVehicle();
            EndDrivingSession(recenterPlayer: false);

            var player = VRGameContext.GetActivePlayer();
            if (player == null)
                return;

            _activeControl = control;
            _fpsTransform = s_FpsRef != null ? s_FpsRef(control) : null;
            _vehicleTarget = s_TargetRef != null ? s_TargetRef(control) : control.GetComponentInParent<VehicleController>();
            _vehicleRb = _vehicleTarget != null ? _vehicleTarget.GetComponent<Rigidbody>() : null;
            _hasPrevVehicleVelocity = false;
            _prevVehicleVelocity = Vector3.zero;
            _ignoreImpactUntil = Time.unscaledTime + 0.25f;
            _shareData = s_ShareDataRef != null ? s_ShareDataRef(control) : null;
            _vehicleEquipment = s_VehicleEquipRef != null
                ? s_VehicleEquipRef(control)
                : (_vehicleTarget != null ? _vehicleTarget.GetComponentInChildren<VehicleEquipment>(true) : null);
            _thirdPersonView = player.GetPlayerThirdPersonView();
            _cockpitYawOffset = 0f;
            _smoothedTilt = Quaternion.identity;

            // Keep CinemachineBrain enabled so PlayerThirdPersonView.GetIsActive() stays true for Leave(),
            // while disabling the virtual camera so Cinemachine never hijacks Camera.main in VR.
            if (_thirdPersonView != null)
            {
                var vCam = _thirdPersonView.GetVirtualCamera();
                if (vCam != null)
                {
                    vCam.enabled = false;
                }

                HideLocalFullModelRenderers(_thirdPersonView);
            }

            CalibrateDriverPose(alignYaw: true);
            UpdateRigInCockpit();
            VRMenuAnchorManager.RecenterGameplayHud();
            VRCanvasHandler.SyncDrivingHudCanvases();
            VRRoverWindshieldHud.OnEnterRover(control, _vehicleTarget, _fpsTransform, _shareData, _vehicleEquipment);

            _airborneTime = 0f;
            _wasGrounded = true;
            VRHaptics.PulseVehicleAction(0.24f, 0.045f);

            _log?.LogInfo($"[VRVehicleController] Entered Nomad Rover VR cockpit (fps={(_fpsTransform != null ? _fpsTransform.name : "null")}, hiddenRenderers={_hiddenFullModelRenderers.Count}).");
        }

        private void EndDrivingSession(bool recenterPlayer)
        {
            bool wasActive = _activeControl != null;

            VRRoverWindshieldHud.OnExitRover();
            RestoreLocalFullModelRenderers();
            ClearDrivingInputsInternal();
            VRHaptics.SetVehicleRumble(0f, false);

            _activeControl = null;
            _fpsTransform = null;
            _vehicleTarget = null;
            _vehicleRb = null;
            _hasPrevVehicleVelocity = false;
            _prevVehicleVelocity = Vector3.zero;
            _shareData = null;
            _vehicleEquipment = null;
            _thirdPersonView = null;
            _cockpitYawOffset = 0f;
            _smoothedTilt = Quaternion.identity;

            if (wasActive)
            {
                VRHaptics.PulseVehicleAction(0.18f, 0.035f);
                VRMenuAnchorManager.RecenterGameplayHud();
                _log?.LogInfo("[VRVehicleController] Exited Nomad Rover VR cockpit.");
                if (recenterPlayer)
                {
                    VRCameraController.ScheduleRecenter(alignYaw: true, recenterUi: false, delayFrames: 2);
                }
            }
        }

        private void HideLocalFullModelRenderers(PlayerThirdPersonView tpv)
        {
            RestoreLocalFullModelRenderers();

            GameObject? fullModel = s_FullModelRef != null ? s_FullModelRef(tpv) : null;
            if (fullModel == null)
                return;

            // Disable Renderer components rather than SetActive(false) so _localAnimator keeps reporting Emote != 0
            var renderers = fullModel.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r != null && r.enabled)
                {
                    r.enabled = false;
                    _hiddenFullModelRenderers.Add(r);
                }
            }
        }

        private void RestoreLocalFullModelRenderers()
        {
            for (int i = 0; i < _hiddenFullModelRenderers.Count; i++)
            {
                if (_hiddenFullModelRenderers[i] != null)
                {
                    _hiddenFullModelRenderers[i].enabled = true;
                }
            }
            _hiddenFullModelRenderers.Clear();
        }

        // =====================================================================
        // SEATED CALIBRATION & HORIZON STABILIZATION
        // =====================================================================

        public static void RecenterDriver(bool alignYaw)
        {
            if (_instance == null || !IsDriving)
                return;

            _instance.CalibrateDriverPose(alignYaw);
            _instance.UpdateRigInCockpit();
        }

        public static void ApplyCockpitTurn(float deltaYaw)
        {
            if (_instance == null || !IsDriving)
                return;

            _instance._cockpitYawOffset = Mathf.Repeat(_instance._cockpitYawOffset + deltaYaw + 180f, 360f) - 180f;
        }

        private void CalibrateDriverPose(bool alignYaw)
        {
            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam == null)
                return;

            if (cam.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker.UpdatePose();
            }

            _calibratedHmdPos = cam.transform.localPosition;
            if (alignYaw)
            {
                _calibratedHmdYaw = cam.transform.localEulerAngles.y;
                _cockpitYawOffset = 0f;
            }
        }

        private void FixedUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            if (_activeControl == null || _vehicleRb == null || !_activeControl.enabled)
            {
                _hasPrevVehicleVelocity = false;
                return;
            }

            if (VRInputManager.IsUiMode || _vehicleRb.isKinematic || Time.timeScale <= 0f)
            {
                _hasPrevVehicleVelocity = false;
                return;
            }

            Vector3 currentVel = _vehicleRb.linearVelocity;
            if (!_hasPrevVehicleVelocity)
            {
                _prevVehicleVelocity = currentVel;
                _hasPrevVehicleVelocity = true;
                return;
            }

            Vector3 deltaV = currentVel - _prevVehicleVelocity;
            _prevVehicleVelocity = currentVel;

            float now = Time.unscaledTime;
            if (now < _ignoreImpactUntil || now - _lastImpactHapticTime < 0.18f)
                return;

            float dt = Time.fixedDeltaTime;
            float horizJolt = Mathf.Sqrt(deltaV.x * deltaV.x + deltaV.z * deltaV.z);
            float vertJolt = Mathf.Abs(deltaV.y);

            float horizThreshold = Mathf.Max(1.35f, 35f * dt);
            float vertThreshold = Mathf.Max(2.2f, 45f * dt);

            float peakJolt = 0f;
            if (horizJolt >= horizThreshold)
            {
                peakJolt = horizJolt;
            }
            if (vertJolt >= vertThreshold && vertJolt > peakJolt)
            {
                peakJolt = vertJolt;
            }

            if (peakJolt > 0f)
            {
                float intensity = Mathf.InverseLerp(1.35f, 11.0f, peakJolt);
                VRHaptics.PulseVehicleImpact(intensity);
                _lastImpactHapticTime = now;
            }
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            if (_activeControl == null)
                return;

            if (!_activeControl.enabled || !_activeControl.gameObject.activeInHierarchy)
            {
                EndDrivingSession(recenterPlayer: true);
                return;
            }

            if (_thirdPersonView != null)
            {
                var vCam = _thirdPersonView.GetVirtualCamera();
                if (vCam != null && vCam.enabled)
                {
                    vCam.enabled = false;
                }
            }

            UpdateRigInCockpit();
            UpdateVehicleHaptics();
        }

        private void UpdateRigInCockpit()
        {
            Transform? rig = VRCameraController.ActiveRig;
            Transform? anchor = _fpsTransform != null ? _fpsTransform : _activeControl?.transform;
            if (rig == null || anchor == null)
                return;

            // Compute level horizontal orientation aligned with the rover's heading
            Vector3 anchorFwd = anchor.forward;
            Vector3 flatFwd = new Vector3(anchorFwd.x, 0f, anchorFwd.z);
            if (flatFwd.sqrMagnitude < 0.001f)
            {
                flatFwd = Vector3.Cross(anchor.right, Vector3.up);
                flatFwd.y = 0f;
            }

            Quaternion levelRot = flatFwd.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(flatFwd.normalized, Vector3.up)
                : Quaternion.Euler(0f, anchor.eulerAngles.y, 0f);

            Quaternion chassisRot;
            VehicleHorizonMode mode = VRConfig.VehicleHorizonStabilization.Value;
            if (mode == VehicleHorizonMode.Off)
            {
                chassisRot = anchor.rotation;
            }
            else if (mode == VehicleHorizonMode.Soft)
            {
                Quaternion rawTilt = Quaternion.Inverse(levelRot) * anchor.rotation;
                Quaternion dampedTarget = Quaternion.Slerp(Quaternion.identity, rawTilt, 0.25f);
                float t = 1f - Mathf.Exp(-6.5f * Time.deltaTime);
                _smoothedTilt = Quaternion.Slerp(_smoothedTilt, dampedTarget, t);
                chassisRot = levelRot * _smoothedTilt;
            }
            else // Full horizon lock
            {
                chassisRot = levelRot;
            }

            // Keep player body yaw aligned with rover heading for clean co-op animation orientation
            var player = VRGameContext.GetActivePlayer();
            if (player != null)
            {
                player.transform.rotation = levelRot;
            }

            Quaternion rigWorldRot = chassisRot * Quaternion.Euler(0f, _cockpitYawOffset - _calibratedHmdYaw, 0f);

            // Apply seated height & forward calibration offsets in rover cabin space
            Vector3 seatTarget = anchor.position
                               + Vector3.up * VRConfig.VehicleSeatHeightOffset.Value
                               + (levelRot * Vector3.forward) * VRConfig.VehicleSeatForwardOffset.Value;

            Vector3 rigWorldPos = seatTarget - (rigWorldRot * _calibratedHmdPos);
            rig.SetPositionAndRotation(rigWorldPos, rigWorldRot);

            if (VRGameContext.IsAnyWindowOrMenuOpen())
            {
                VRCanvasHandler.SyncRigAttachedCanvases(rig);
            }
            else
            {
                VRCanvasHandler.SyncDrivingHudCanvases();
            }
        }

        // =====================================================================
        // VR DRIVING INPUTS & ACTIONS
        // =====================================================================

        public static void SetDrivingInputs(float throttle, float brake, float steer, bool jetpackHeld, bool descendHeld)
        {
            if (_instance == null)
                return;

            _instance._vrThrottle = Mathf.Clamp01(throttle);
            _instance._vrBrake = Mathf.Clamp01(brake);
            _instance._vrSteer = Mathf.Clamp(steer, -1f, 1f);
            _instance._vrJetpackHeld = jetpackHeld;
            _instance._vrDescendHeld = descendHeld;
        }

        public static void ClearDrivingInputs()
        {
            _instance?.ClearDrivingInputsInternal();
        }

        private void ClearDrivingInputsInternal()
        {
            _vrThrottle = 0f;
            _vrBrake = 0f;
            _vrSteer = 0f;
            _vrJetpackHeld = false;
            _vrDescendHeld = false;

            if (!VRInputManager.IsKbmInputAllowed && _vehicleTarget != null)
            {
                _vehicleTarget.throttleInput = 0f;
                _vehicleTarget.brakeInput = 0f;
                _vehicleTarget.steerInput = 0f;
            }
        }

        public static void TriggerExitVehicle()
        {
            var tpv = _instance?._thirdPersonView ?? VRGameContext.GetActivePlayer()?.GetPlayerThirdPersonView();
            if (tpv != null)
            {
                tpv.StopAnimation(forced: false);
            }
        }

        public static void TriggerSwitchLights()
        {
            if (_instance == null || !IsDriving)
                return;

            if (_instance._shareData != null)
            {
                _instance._shareData.SwitchLights();
                VRRoverWindshieldHud.NotifyLightsToggled();
            }

            VRGameContext.GetActivePlayer()?.GetMultitool()?.SwitchOffLight();
            VRHaptics.PulseVehicleAction(0.16f, 0.022f);
        }

        public static void TriggerResetVehicle()
        {
            if (_instance == null || !IsDriving || _instance._activeControl == null)
                return;

            _instance._hasPrevVehicleVelocity = false;
            _instance._ignoreImpactUntil = Time.unscaledTime + 0.35f;
            s_ResetVehicle?.Invoke(_instance._activeControl);
            VRHaptics.PulseVehicleAction(0.32f, 0.06f);
        }

        private void UpdateVehicleHaptics()
        {
            if (_vehicleTarget == null)
            {
                VRHaptics.SetVehicleRumble(0f, false);
                return;
            }

            bool anyGrounded = false;
            var wheels = _vehicleTarget.wheelData;
            if (wheels != null)
            {
                for (int i = 0; i < wheels.Length; i++)
                {
                    if (wheels[i].grounded)
                    {
                        anyGrounded = true;
                        break;
                    }
                }
            }

            if (anyGrounded)
            {
                if (!_wasGrounded && _airborneTime > 0.22f && Time.unscaledTime - _lastImpactHapticTime >= 0.18f)
                {
                    VRHaptics.PulseVehicleLanding(Mathf.Clamp01(_airborneTime * 1.1f));
                    _lastImpactHapticTime = Time.unscaledTime;
                }
                _airborneTime = 0f;
            }
            else
            {
                _airborneTime += Time.deltaTime;
            }
            _wasGrounded = anyGrounded;

            float speedNorm = Mathf.Clamp01(Mathf.Abs(_vehicleTarget.speed) / 20f);
            VRHaptics.SetVehicleRumble(speedNorm, anyGrounded);
        }

        public static bool TryComputeVrThrottleAndBrake(ActionTakeControl control, out float throttleInput, out float brakeInput)
        {
            throttleInput = 0f;
            brakeInput = 0f;

            var inst = _instance;
            if (inst == null || inst._activeControl != control)
                return false;

            // Block rover throttle/brake while a pause/options menu is open
            if (VRInputManager.IsUiMode)
            {
                throttleInput = 0f;
                brakeInput = 1f;
                return true;
            }

            float gas = inst._vrThrottle;
            float rev = inst._vrBrake;
            if (gas <= 0.02f && rev <= 0.02f)
                return !VRInputManager.IsKbmInputAllowed; // Only let KBM W/S pass when DEBUG KBM override is enabled

            VehicleController? target = inst._vehicleTarget;
            if (target == null)
                return false;

            const float speedEps = 0.1f;
            const float inputEps = 0.1f;

            if (target.speed > speedEps)
            {
                throttleInput = gas;
                brakeInput = rev;
            }
            else if (rev > inputEps)
            {
                throttleInput = -rev;
                brakeInput = 0f;
            }
            else if (gas > inputEps)
            {
                if (target.speed < -speedEps)
                {
                    throttleInput = 0f;
                    brakeInput = gas;
                }
                else
                {
                    throttleInput = gas;
                    brakeInput = 0f;
                }
            }

            return true;
        }

        public static bool TryApplyVrSteering(ActionTakeControl control)
        {
            var inst = _instance;
            if (inst == null || inst._activeControl != control || inst._vehicleTarget == null)
                return false;

            if (VRInputManager.IsUiMode)
            {
                inst._vehicleTarget.steerInput = 0f;
                return true;
            }

            if (Mathf.Abs(inst._vrSteer) > 0.001f)
            {
                inst._vehicleTarget.steerInput = inst._vrSteer;
                return true;
            }

            if (!VRInputManager.IsKbmInputAllowed)
            {
                inst._vehicleTarget.steerInput = 0f;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Drives VehicleJetpack cleanly from VR Button A + Left Stick X + Analog Triggers.
        /// Returns true when VR jetpack thrust is active (skipping vanilla Update);
        /// when Button A is released, returns false so vanilla Update cleanly transitions back to Rigidbody physics.
        /// </summary>
        public static bool TryHandleVehicleJetpack(VehicleJetpack jp)
        {
            var inst = _instance;
            if (inst == null || !s_JetpackFieldsReady || !IsDriving || VRInputManager.IsUiMode || !inst._vrJetpackHeld)
                return false;

            ActionTakeControl drive = s_JpDriveRef!(jp);
            if (drive != inst._activeControl)
                return false;

            Rigidbody rb = s_JpRbRef!(jp);
            CharacterController cc = s_JpCcRef!(jp);
            PlayerMainController player = s_JpPlayerRef!(jp);
            VehicleController vehicle = s_JpVehicleRef!(jp);
            VehicleAudio audio = s_JpAudioRef!(jp);
            if (rb == null || cc == null || player == null || vehicle == null || audio == null)
                return false;

            float dt = Time.deltaTime;
            float entrySpeed = rb.linearVelocity.magnitude;

            rb.isKinematic = true;
            cc.enabled = true;

            ref float targetVol = ref s_JpTargetVolRef!(jp);
            audio.engine.maxVolume = Mathf.MoveTowards(
                audio.engine.maxVolume,
                targetVol,
                (targetVol < audio.engine.maxVolume ? 10f : 5f) * dt);

            ref bool active = ref s_JpActiveRef!(jp);
            if (!active)
            {
                GameObject[] toActivate = s_JpToActivateRef!(jp);
                if (toActivate != null)
                {
                    for (int i = 0; i < toActivate.Length; i++)
                    {
                        if (toActivate[i] != null) toActivate[i].SetActive(true);
                    }
                }
                player.GetPlayerParticles().SetJetpackStatus(active: true);
                player.GetPlayerMovable().enabled = false;
                targetVol = -2f;
            }

            drive.GetThrottleAndBrakeInputValues(out float throttleInput, out float brakeInput);

            float height = s_JpHeightRef!(jp);
            float upSpeed = s_JpUpSpeedRef!(jp);
            float smoothTime = s_JpSmoothTimeRef!(jp);
            float accel = s_JpAccelRef!(jp);

            float groundDist = player.GetComponent<PlayerGroundRelation>().GetGroundDistance();
            if (player.GetPlayerDirectEnvironment().GetIsUnderwater())
            {
                groundDist = 0f;
            }

            float targetUp = 0f;
            float upAccel = 40f;
            float steerX = inst._vrSteer;

            if (rb.useGravity)
            {
                if (groundDist > height)
                {
                    targetUp = Mathf.Lerp(0f, 20f, Mathf.InverseLerp(0f, height, groundDist - height));
                }
                else
                {
                    targetUp = Mathf.Lerp(-upSpeed, 0f, Mathf.InverseLerp(0f, height, groundDist));
                    upAccel *= 2f;
                }
            }
            else if (Mathf.Abs(throttleInput) < 1e-6f && Mathf.Abs(brakeInput) < 1e-6f && Mathf.Abs(steerX) < 1e-6f)
            {
                targetUp = -upSpeed * 0.25f * (inst._vrDescendHeld ? -1f : 1f);
            }

            ref float upVal = ref s_JpUpRef!(jp);
            upVal = Mathf.MoveTowards(upVal, targetUp, upAccel * dt);

            ref float angSpeed = ref s_JpAngSpeedRef!(jp);
            angSpeed = Mathf.Abs(steerX) > 0f
                ? Mathf.MoveTowards(angSpeed, 1f, accel * 0.1f * dt)
                : Mathf.MoveTowards(angSpeed, 0f, accel * 0.1f * dt);

            ref float currentSpeed = ref s_JpSpeedRef!(jp);
            if (!active)
            {
                currentSpeed = entrySpeed;
            }

            Vector3 desiredFwd = new Vector3(
                steerX * angSpeed * (currentSpeed < 0f ? -1f : 1f),
                0f,
                Mathf.Abs(throttleInput + brakeInput));
            Vector3 desiredUpTilt = new Vector3(desiredFwd.x, 0f, 0f);

            Transform jpTransform = jp.transform;
            desiredFwd = jpTransform.localToWorldMatrix.MultiplyVector(desiredFwd);
            desiredUpTilt = jpTransform.localToWorldMatrix.MultiplyVector(desiredUpTilt);
            desiredFwd.y = 0f;
            desiredFwd.Normalize();

            Vector3 forward = jpTransform.forward;
            Vector3 up = jpTransform.up;

            ref Vector3 velFwd = ref s_JpVelFwdRef!(jp);
            ref Vector3 velUp = ref s_JpVelUpRef!(jp);

            if (desiredFwd.sqrMagnitude > 1e-12f)
            {
                forward = Vector3.SmoothDamp(forward, desiredFwd, ref velFwd, smoothTime);
            }
            else
            {
                Vector3 levelFwd = new Vector3(forward.x, 0f, forward.z);
                if (levelFwd.sqrMagnitude > 1e-6f)
                {
                    forward = Vector3.SmoothDamp(forward, levelFwd.normalized, ref velFwd, smoothTime);
                }
            }

            desiredUpTilt = new Vector3(desiredUpTilt.x * 0.5f, 1f, desiredUpTilt.z * 0.5f).normalized;
            up = Vector3.SmoothDamp(up, desiredUpTilt, ref velUp, smoothTime * 0.5f);
            jpTransform.rotation = Quaternion.LookRotation(forward, up);

            float targetSpeed = 0f;
            float speedAccel = accel;
            float combined = throttleInput + brakeInput;
            if (combined < 0f)
            {
                targetSpeed = -vehicle.maxSpeedReverse * 0.5f;
                if (currentSpeed > 0f) speedAccel *= 2f;
            }
            else if (combined > 0f)
            {
                targetSpeed = vehicle.maxSpeedForward * 0.5f;
            }

            currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, speedAccel * dt);

            GameObject[] toActivateFwd = s_JpToActivateFwdRef!(jp);
            if (toActivateFwd != null)
            {
                bool showFwd = combined > 0f;
                for (int i = 0; i < toActivateFwd.Length; i++)
                {
                    if (toActivateFwd[i] != null) toActivateFwd[i].SetActive(showFwd);
                }
            }

            cc.Move(forward * currentSpeed * dt + upVal * Vector3.down * dt);
            player.GetPlayerThirdPersonView().SetAutoRecentringEnabled(enabled: true);
            player.GetPlayerParticles().SetGroundDustStatus(spawnDust: true);
            player.GetPlayerAudio().SetJetpacking(_isJetpacking: true);
            active = true;

            return true;
        }
    }
}
