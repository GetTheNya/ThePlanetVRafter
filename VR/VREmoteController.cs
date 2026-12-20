using System;
using BepInEx.Logging;
using Cinemachine;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using UnityEngine.SceneManagement;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Adapts vanilla 3rd-person emote animations (PlayerThirdPersonView.PlayAnimation) to VR
    /// without enabling 3rd-person gameplay.
    /// Redirects CinemachineBrain.ControlledObject to an invisible proxy Transform so Cinemachine
    /// never overwrites Camera.main or fights VRHeadTracker, then positions VRCameraRig at the
    /// computed 3rd-person viewpoint with level horizon, wall anti-clipping, and full 6DOF head look.
    /// </summary>
    [DefaultExecutionOrder(210)]
    public class VREmoteController : MonoBehaviour
    {
        private const float WallProbeRadius = 0.16f;
        private const float MinFurnitureIgnoreDist = 0.40f;
        private const float MinPullInDist = 0.55f;
        private const float WallPullInMargin = 0.18f;
        private const float StickCancelGraceSeconds = 0.25f;

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VREmoteController? _instance;

        private static AccessTools.FieldRef<PlayerThirdPersonView, CinemachinePOV>? s_PovFieldRef;

        private readonly RaycastHit[] _hitBuffer = new RaycastHit[16];
        private int _occlusionMask;

        private GameObject? _proxyGo;
        private Transform? _proxyTransform;
        private CinemachineBrain? _boundBrain;

        private PlayerThirdPersonView? _activeTpv;
        private CinemachineVirtualCamera? _vCam;
        private CinemachinePOV? _pov;

        private bool _hasSavedState;
        private Transform? _savedPlayerTransform;
        private Quaternion _savedPlayerWorldRot = Quaternion.identity;
        private Transform? _savedRigTransform;
        private Vector3 _savedRigLocalPos;
        private Quaternion _savedRigLocalRot = Quaternion.identity;

        private Vector3 _entryHmdPos;
        private float _entryHmdYaw;
        private float _emoteStartTime;
        private bool _isCutscene;

        public static bool IsActive =>
            _instance != null &&
            _instance._activeTpv != null &&
            _instance._activeTpv.GetIsActive() &&
            !VRVehicleController.IsDriving;

        private bool IsExternalCameraActive =>
            _boundBrain != null &&
            _boundBrain.ActiveVirtualCamera != null &&
            _vCam != null &&
            !ReferenceEquals(_boundBrain.ActiveVirtualCamera, _vCam);

        public static bool IsCutsceneActive =>
            IsActive && _instance != null && (_instance._isCutscene || _instance.IsExternalCameraActive);

        public static bool CanCancelWithStick =>
            _instance != null &&
            !IsCutsceneActive &&
            (Time.unscaledTime - _instance._emoteStartTime) >= StickCancelGraceSeconds;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            CacheReflection();

            if (_go == null)
            {
                _go = new GameObject("VREmoteController");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VREmoteController>();
                _instance.InitInternal();
            }

            _log.LogInfo("[VREmoteController] Initialized VR Emote 3rd-Person Controller.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                SceneManager.sceneLoaded -= _instance.OnSceneLoaded;
                _instance.RestoreOnShutdown();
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
            try
            {
                s_PovFieldRef = AccessTools.FieldRefAccess<PlayerThirdPersonView, CinemachinePOV>("_pov");
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VREmoteController] Failed to bind PlayerThirdPersonView._pov: {ex.Message}");
            }
        }

        private void InitInternal()
        {
            int exclude = 0;
            ExcludeLayer(ref exclude, "Ignore Raycast");
            ExcludeLayer(ref exclude, "UI");
            ExcludeLayer(ref exclude, "OnlyOnMap");
            ExcludeLayer(ref exclude, "PlayerAndRover");
            ExcludeLayer(ref exclude, "Water");
            _occlusionMask = ~exclude;

            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void ExcludeLayer(ref int mask, string layerName)
        {
            int idx = LayerMask.NameToLayer(layerName);
            if (idx >= 0) mask |= (1 << idx);
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                ClearSessionState();
                _boundBrain = null;
            }
        }

        private void RestoreOnShutdown()
        {
            if (_hasSavedState)
            {
                RestorePreEmoteStateInternal();
            }
            ClearSessionState();

            if (_boundBrain != null)
            {
                _boundBrain.ControlledObject = _boundBrain.gameObject;
                _boundBrain = null;
            }

            if (_proxyGo != null)
            {
                Destroy(_proxyGo);
                _proxyGo = null;
                _proxyTransform = null;
            }
        }

        private void ClearSessionState()
        {
            _activeTpv = null;
            _vCam = null;
            _pov = null;
            _hasSavedState = false;
            _isCutscene = false;
            _savedPlayerTransform = null;
            _savedRigTransform = null;
        }

        private Transform? EnsureProxyTransform()
        {
            if (_proxyGo == null)
            {
                _proxyGo = new GameObject("VRThirdPersonProxy");
                DontDestroyOnLoad(_proxyGo);
                _proxyTransform = _proxyGo.transform;
            }
            return _proxyTransform;
        }

        // =====================================================================
        // CAMERA & EMOTE LIFECYCLE HOOKS
        // =====================================================================

        /// <summary>
        /// Redirects CinemachineBrain on the player camera to an invisible proxy object so
        /// Cinemachine never overwrites Camera.main transform or lens settings during emotes.
        /// </summary>
        public static void BindPlayerCamera(Camera? cam)
        {
            if (_instance == null || cam == null)
                return;

            if (!cam.TryGetComponent<CinemachineBrain>(out var brain))
                return;

            Transform? proxy = _instance.EnsureProxyTransform();
            if (proxy == null)
                return;

            if (brain.ControlledObject != proxy.gameObject)
            {
                brain.ControlledObject = proxy.gameObject;
                _log?.LogInfo($"[VREmoteController] Bound CinemachineBrain on '{cam.name}' to VRThirdPersonProxy.");
            }
            _instance._boundBrain = brain;
        }

        /// <summary>
        /// Captures the player's 1st-person rotation, VRCameraRig offsets, and current HMD pose
        /// immediately before PlayerThirdPersonView.Activate resets player localRotation.
        /// </summary>
        public static void CapturePreEmoteState(PlayerThirdPersonView tpv)
        {
            var inst = _instance;
            if (inst == null || tpv == null || VRVehicleController.IsDriving)
                return;

            // Preserve the original 1st-person baseline when chaining one emote into another
            if (inst._hasSavedState && inst._activeTpv == tpv)
                return;

            var player = VRGameContext.GetActivePlayer();
            Transform? rig = VRCameraController.ActiveRig;
            Camera? cam = VRGameContext.GetActiveCamera();
            if (player == null || rig == null || cam == null)
                return;

            if (cam.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker.UpdatePose();
            }

            inst._savedPlayerTransform = player.transform;
            inst._savedPlayerWorldRot = player.transform.rotation;
            inst._savedRigTransform = rig;
            inst._savedRigLocalPos = rig.localPosition;
            inst._savedRigLocalRot = rig.localRotation;
            inst._entryHmdPos = cam.transform.localPosition;
            inst._entryHmdYaw = cam.transform.localEulerAngles.y;
            inst._hasSavedState = true;

            Transform? proxy = inst.EnsureProxyTransform();
            if (proxy != null)
            {
                proxy.SetPositionAndRotation(cam.transform.position, cam.transform.rotation);
            }
        }

        public static void OnActivated(PlayerThirdPersonView tpv)
        {
            if (_instance == null || tpv == null || VRVehicleController.IsDriving)
                return;

            var vCam = tpv.GetVirtualCamera();
            if (vCam != null)
            {
                vCam.PreviousStateIsValid = false;
            }
        }

        public static void NotifyEmoteStarted(PlayerThirdPersonView tpv, bool isCutscene = false)
        {
            var inst = _instance;
            if (inst == null || tpv == null || VRVehicleController.IsDriving)
                return;

            inst._activeTpv = tpv;
            inst._isCutscene = isCutscene;
            inst._vCam = tpv.GetVirtualCamera();
            if (inst._vCam != null)
            {
                inst._vCam.PreviousStateIsValid = false;
                inst._pov = s_PovFieldRef != null
                    ? s_PovFieldRef(tpv)
                    : inst._vCam.GetCinemachineComponent<CinemachinePOV>();
            }
            inst._emoteStartTime = Time.unscaledTime;

            VRComfortOverlay.NotifyTeleported();
            _log?.LogInfo(isCutscene
                ? "[VREmoteController] Entered VR departure cutscene view."
                : "[VREmoteController] Entered 3rd-person VR emote view.");
        }

        public static void NotifyEmoteStopped(PlayerThirdPersonView tpv)
        {
            var inst = _instance;
            if (inst == null || tpv == null || inst._activeTpv != tpv)
                return;

            if (!tpv.GetIsActive())
            {
                inst.FinishEmoteSession();
            }
        }

        public static void NotifyLeft(PlayerThirdPersonView tpv)
        {
            var inst = _instance;
            if (inst == null || tpv == null)
                return;

            if (inst._activeTpv != tpv && !inst._hasSavedState)
                return;

            if (VRVehicleController.IsDriving)
            {
                inst.ClearSessionState();
                return;
            }

            inst.FinishEmoteSession();
        }

        /// <summary>
        /// Called by VRVehicleController when entering the Nomad Rover so 1st-person cockpit takes over cleanly.
        /// </summary>
        public static void YieldToVehicle()
        {
            if (_instance == null)
                return;

            if (_instance._activeTpv != null || _instance._hasSavedState)
            {
                _instance.ClearSessionState();
                _log?.LogInfo("[VREmoteController] Yielded PlayerThirdPersonView session to VRVehicleController.");
            }
        }

        private void FinishEmoteSession()
        {
            RestorePreEmoteStateInternal();
            ClearSessionState();
            VRComfortOverlay.NotifyTeleported();
            VRMenuAnchorManager.RecenterGameplayHud();
            _log?.LogInfo("[VREmoteController] Restored 1st-person VR camera after emote.");
        }

        private void RestorePreEmoteStateInternal()
        {
            if (!_hasSavedState)
                return;

            if (_savedPlayerTransform != null)
            {
                _savedPlayerTransform.rotation = _savedPlayerWorldRot;
            }

            if (_savedRigTransform != null)
            {
                _savedRigTransform.localPosition = _savedRigLocalPos;
                _savedRigTransform.localRotation = _savedRigLocalRot;
            }

            // Overwrite Leave()'s _savedCameraPosition / Quaternion.identity reset on Camera immediately
            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam != null && cam.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker.UpdatePose();
            }
        }

        // =====================================================================
        // CAMERA RIG UPDATE, ORBIT & RECENTER
        // =====================================================================

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            if (_activeTpv == null)
                return;

            if (VRVehicleController.IsDriving)
            {
                ClearSessionState();
                return;
            }

            if (!_activeTpv.gameObject.activeInHierarchy || !_activeTpv.GetIsActive())
            {
                FinishEmoteSession();
                return;
            }

            UpdateRigInEmoteView();
        }

        private void UpdateRigInEmoteView()
        {
            Transform? rig = VRCameraController.ActiveRig;
            Transform? proxy = _proxyTransform;
            var player = VRGameContext.GetActivePlayer();
            if (rig == null || proxy == null || player == null)
                return;

            Vector3 desiredPos = proxy.position;
            Quaternion desiredRot = proxy.rotation;

            Vector3 lookOrigin = (_vCam != null && _vCam.LookAt != null)
                ? _vCam.LookAt.position
                : (player.transform.position + Vector3.up * 1.4f);

            Vector3 finalPos = (_isCutscene || IsExternalCameraActive)
                ? desiredPos
                : ResolveWallCollision(lookOrigin, desiredPos, player.transform);

            // Keep VR horizon strictly level (Yaw only) while matching Cinemachine's orbit direction
            Vector3 fwd = desiredRot * Vector3.forward;
            Vector3 flatFwd = new Vector3(fwd.x, 0f, fwd.z);
            if (flatFwd.sqrMagnitude < 0.001f)
            {
                flatFwd = Vector3.Cross(desiredRot * Vector3.right, Vector3.up);
                flatFwd.y = 0f;
            }
            if (flatFwd.sqrMagnitude < 0.0001f)
            {
                flatFwd = new Vector3(player.transform.forward.x, 0f, player.transform.forward.z);
            }
            if (flatFwd.sqrMagnitude < 0.0001f)
            {
                flatFwd = Vector3.forward;
            }

            Quaternion levelCamYaw = Quaternion.LookRotation(flatFwd.normalized, Vector3.up);
            Quaternion rigWorldRot = levelCamYaw * Quaternion.Euler(0f, -_entryHmdYaw, 0f);
            Vector3 rigWorldPos = finalPos - (rigWorldRot * _entryHmdPos);

            rig.SetPositionAndRotation(rigWorldPos, rigWorldRot);

            if (VRGameContext.IsAnyWindowOrMenuOpen())
            {
                VRCanvasHandler.SyncRigAttachedCanvases(rig);
            }
        }

        private Vector3 ResolveWallCollision(Vector3 lookOrigin, Vector3 desiredPos, Transform playerRoot)
        {
            Vector3 toCam = desiredPos - lookOrigin;
            float dist = toCam.magnitude;
            if (dist <= 0.2f)
                return desiredPos;

            Vector3 dir = toCam / dist;
            int count = Physics.SphereCastNonAlloc(
                lookOrigin,
                WallProbeRadius,
                dir,
                _hitBuffer,
                dist,
                _occlusionMask,
                QueryTriggerInteraction.Ignore);

            float closestDist = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var hit = _hitBuffer[i];
                if (hit.collider == null)
                    continue;
                if (hit.collider.transform.IsChildOf(playerRoot))
                    continue;
                if (hit.distance < MinFurnitureIgnoreDist)
                    continue;

                if (hit.distance < closestDist)
                {
                    closestDist = hit.distance;
                }
            }

            if (closestDist < dist)
            {
                float safeDist = Mathf.Max(MinPullInDist, closestDist - WallPullInMargin);
                return lookOrigin + dir * safeDist;
            }

            return desiredPos;
        }

        public static void ApplyOrbitTurn(float deltaYaw)
        {
            var inst = _instance;
            if (inst == null || !IsActive || inst._pov == null)
                return;

            float next = inst._pov.m_HorizontalAxis.Value + deltaYaw;
            inst._pov.m_HorizontalAxis.Value = Mathf.Repeat(next + 180f, 360f) - 180f;
        }

        public static void SuppressMousePov(PlayerThirdPersonView tpv)
        {
            var inst = _instance;
            if (inst == null || inst._activeTpv != tpv)
                return;

            var pov = inst._pov ?? (s_PovFieldRef != null ? s_PovFieldRef(tpv) : null);
            if (pov != null)
            {
                pov.m_HorizontalAxis.m_MaxSpeed = 0f;
                pov.m_VerticalAxis.m_MaxSpeed = 0f;
            }
        }

        public static void RecenterEmoteView(bool alignYaw)
        {
            var inst = _instance;
            if (inst == null || !IsActive)
                return;

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam != null)
            {
                if (cam.TryGetComponent<VRHeadTracker>(out var tracker))
                {
                    tracker.UpdatePose();
                }

                inst._entryHmdPos = cam.transform.localPosition;
                if (alignYaw)
                {
                    inst._entryHmdYaw = cam.transform.localEulerAngles.y;
                }
            }

            inst.UpdateRigInEmoteView();
        }

        public static void TriggerExitEmote()
        {
            if (_instance == null || !IsActive || IsCutsceneActive)
                return;

            _instance._activeTpv?.StopAnimation(forced: false);
        }
    }
}
