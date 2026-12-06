using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using BepInEx.Logging;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Tracks 6DOF / 3DOF HMD pose directly from OpenXR / XR subsystem
    /// and applies it to the camera's local transform.
    /// Runs on Update, LateUpdate, and right before render (onBeforeRender)
    /// to provide minimal latency head tracking across all scenes.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class VRHeadTracker : MonoBehaviour
    {
        private const int RequiredStableFrames = 6;
        private const float MaxFrameJumpDegrees = 20f;

        private ManualLogSource? _log;
        private InputDevice _headDevice;
        private float _nextAcquireTime;
        private bool _hasLoggedTracking;
        private int _failedFrames;
        private int _stableFrames;
        private int _lastStabilityEvalFrame = -1;
        private int _localEpoch;
        private bool _hasPrevStabilityRot;
        private Quaternion _prevStabilityRot = Quaternion.identity;

        public static bool IsAnyPoseStable { get; private set; }
        public bool IsPoseStable { get; private set; }

        private static int s_StabilityEpoch;

        private static readonly List<InputDevice> s_DeviceBuffer = new List<InputDevice>(8);
        private static readonly List<XRNodeState> s_NodeStateBuffer = new List<XRNodeState>(16);

        public static void ResetGlobalStability()
        {
            s_StabilityEpoch++;
            IsAnyPoseStable = false;
        }

        public void Initialize(ManualLogSource? log)
        {
            _log = log;
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
            InputDevices.deviceConnected += OnDeviceConnected;
            ResetLocalStability();
            AcquireDevice();
            _nextAcquireTime = Time.unscaledTime + 0.5f;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRender;
            InputDevices.deviceConnected -= OnDeviceConnected;
            ResetLocalStability();
        }

        private void ResetLocalStability()
        {
            _localEpoch = s_StabilityEpoch;
            _stableFrames = 0;
            _lastStabilityEvalFrame = -1;
            _hasPrevStabilityRot = false;
            _prevStabilityRot = Quaternion.identity;
            IsPoseStable = false;
        }

        private void OnDeviceConnected(InputDevice device)
        {
            if ((device.characteristics & InputDeviceCharacteristics.HeadMounted) != 0)
            {
                _headDevice = device;
                _log?.LogInfo($"[VRHeadTracker] HeadMounted device connected: '{device.name}' (characteristics: {device.characteristics})");
            }
        }

        private void AcquireDevice()
        {
            // 1. Primary OpenXR HMD node is XRNode.Head
            _headDevice = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (_headDevice.isValid) return;

            // 2. Query any device with HeadMounted characteristic
            s_DeviceBuffer.Clear();
            InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.HeadMounted, s_DeviceBuffer);
            if (s_DeviceBuffer.Count > 0)
            {
                _headDevice = s_DeviceBuffer[0];
            }
        }

        private void Update()
        {
            if (!_headDevice.isValid && Time.unscaledTime >= _nextAcquireTime)
            {
                _nextAcquireTime = Time.unscaledTime + 0.5f;
                AcquireDevice();
            }

            if (!_hasLoggedTracking)
            {
                _failedFrames++;
                if (_failedFrames == 120) // Diagnostic warning once after ~2 seconds at 60fps
                {
                    _log?.LogWarning($"[VRHeadTracker] Waiting for HMD tracking on '{gameObject.name}'... Device valid: {_headDevice.isValid}, Name: '{_headDevice.name}', Characteristics: {_headDevice.characteristics}");
                }
            }

            UpdatePose();
        }

        private void LateUpdate() => UpdatePose();

        private void OnBeforeRender() => UpdatePose();

        public void UpdatePose()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
                return;

            if (_localEpoch != s_StabilityEpoch)
            {
                ResetLocalStability();
            }

            bool gotRot = false;
            bool gotPos = false;
            Vector3 pos = Vector3.zero;
            Quaternion rot = Quaternion.identity;

            try
            {
                // Path 1: Query InputDevice feature values (prefer centerEye* — more
                // specific for HMDs; deviceRotation can return identity on some runtimes
                // like Oculus Desktop while centerEyeRotation carries the real tracked pose)
                if (_headDevice.isValid)
                {
                    if (_headDevice.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && !tracked)
                    {
                        ResetLocalStability();
                        return;
                    }

                    if ((_headDevice.TryGetFeatureValue(CommonUsages.centerEyeRotation, out rot) && IsValidQuaternion(rot)) ||
                        (_headDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out rot) && IsValidQuaternion(rot)))
                    {
                        gotRot = true;
                    }

                    if ((_headDevice.TryGetFeatureValue(CommonUsages.centerEyePosition, out pos) && IsFinite(pos)) ||
                        (_headDevice.TryGetFeatureValue(CommonUsages.devicePosition, out pos) && IsFinite(pos)))
                    {
                        gotPos = true;
                    }
                }

                // Path 2: Fallback to InputTracking.GetNodeStates (direct native subsystem query)
                if (!gotRot || !gotPos)
                {
                    s_NodeStateBuffer.Clear();
                    InputTracking.GetNodeStates(s_NodeStateBuffer);
                    for (int i = 0; i < s_NodeStateBuffer.Count; i++)
                    {
                        var state = s_NodeStateBuffer[i];
                        if (state.nodeType == XRNode.Head && state.tracked)
                        {
                            if (!gotRot && state.TryGetRotation(out Quaternion r) && IsValidQuaternion(r))
                            {
                                rot = r;
                                gotRot = true;
                            }
                            if (!gotPos && state.TryGetPosition(out Vector3 p) && IsFinite(p))
                            {
                                pos = p;
                                gotPos = true;
                            }
                            if (gotRot && gotPos) break;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Native input system may be tearing down on exit; safe to ignore
                return;
            }

            // Apply tracked local pose to Camera transform
            if (gotPos)
            {
                transform.localPosition = pos;
            }

            if (gotRot)
            {
                transform.localRotation = rot;
                EvaluatePoseStability(rot);
            }

            if (!_hasLoggedTracking && (gotPos || gotRot))
            {
                _hasLoggedTracking = true;
                _log?.LogInfo($"[VRHeadTracker] Active HMD pose tracking established on '{gameObject.name}' (6DOF position: {gotPos} {pos}, rotation: {gotRot} {rot.eulerAngles})");
            }
        }

        private void EvaluatePoseStability(Quaternion rot)
        {
            if (Time.frameCount == _lastStabilityEvalFrame)
                return;

            _lastStabilityEvalFrame = Time.frameCount;

            if (_hasPrevStabilityRot)
            {
                float jumpDeg = Quaternion.Angle(_prevStabilityRot, rot);
                _stableFrames = jumpDeg <= MaxFrameJumpDegrees ? _stableFrames + 1 : 1;
            }
            else
            {
                _stableFrames = 1;
            }

            _prevStabilityRot = rot;
            _hasPrevStabilityRot = true;

            if (_stableFrames >= RequiredStableFrames)
            {
                IsPoseStable = true;
                IsAnyPoseStable = true;
            }
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
            !float.IsNaN(v.z) && !float.IsInfinity(v.z);

        private static bool IsValidQuaternion(Quaternion q)
        {
            if (float.IsNaN(q.x) || float.IsNaN(q.y) || float.IsNaN(q.z) || float.IsNaN(q.w) ||
                float.IsInfinity(q.x) || float.IsInfinity(q.y) || float.IsInfinity(q.z) || float.IsInfinity(q.w))
            {
                return false;
            }

            float sqr = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return sqr > 0.0001f;
        }
    }
}
