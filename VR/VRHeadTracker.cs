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
    public class VRHeadTracker : MonoBehaviour
    {
        private ManualLogSource? _log;
        private InputDevice _headDevice;
        private bool _hasLoggedTracking;
        private int _failedFrames;

        private static readonly List<InputDevice> s_DeviceBuffer = new List<InputDevice>(8);
        private static readonly List<XRNodeState> s_NodeStateBuffer = new List<XRNodeState>(16);

        public void Initialize(ManualLogSource? log)
        {
            _log = log;
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
            InputDevices.deviceConnected += OnDeviceConnected;
            AcquireDevice();
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRender;
            InputDevices.deviceConnected -= OnDeviceConnected;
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
                return;
            }

            // 3. Fallback to CenterEye (legacy OpenVR / Oculus runtimes)
            _headDevice = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
        }

        private void Update()
        {
            UpdatePose();
        }

        private void LateUpdate()
        {
            UpdatePose();
        }

        private void OnBeforeRender()
        {
            UpdatePose();
        }

        public void UpdatePose()
        {
            if (!_headDevice.isValid)
            {
                AcquireDevice();
            }

            bool gotRot = false;
            bool gotPos = false;
            Vector3 pos = Vector3.zero;
            Quaternion rot = Quaternion.identity;

            // Path 1: Query InputDevice feature values
            if (_headDevice.isValid)
            {
                if (_headDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out rot) ||
                    _headDevice.TryGetFeatureValue(CommonUsages.centerEyeRotation, out rot))
                {
                    gotRot = true;
                }

                if (_headDevice.TryGetFeatureValue(CommonUsages.devicePosition, out pos) ||
                    _headDevice.TryGetFeatureValue(CommonUsages.centerEyePosition, out pos))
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
                    if (state.nodeType == XRNode.Head || state.nodeType == XRNode.CenterEye)
                    {
                        if (!gotRot && state.TryGetRotation(out Quaternion r))
                        {
                            rot = r;
                            gotRot = true;
                        }
                        if (!gotPos && state.TryGetPosition(out Vector3 p))
                        {
                            pos = p;
                            gotPos = true;
                        }
                        if (gotRot && gotPos) break;
                    }
                }
            }

            // Path 3: Direct XRNode query fallback
#pragma warning disable CS0618
            if (!gotRot)
            {
                Quaternion r = InputTracking.GetLocalRotation(XRNode.Head);
                if (r != Quaternion.identity)
                {
                    rot = r;
                    gotRot = true;
                }
                else
                {
                    r = InputTracking.GetLocalRotation(XRNode.CenterEye);
                    if (r != Quaternion.identity)
                    {
                        rot = r;
                        gotRot = true;
                    }
                }
            }

            if (!gotPos)
            {
                Vector3 p = InputTracking.GetLocalPosition(XRNode.Head);
                if (p != Vector3.zero)
                {
                    pos = p;
                    gotPos = true;
                }
                else
                {
                    p = InputTracking.GetLocalPosition(XRNode.CenterEye);
                    if (p != Vector3.zero)
                    {
                        pos = p;
                        gotPos = true;
                    }
                }
            }
#pragma warning restore CS0618

            // Apply tracked local pose to Camera transform
            if (gotPos)
            {
                transform.localPosition = pos;
            }

            if (gotRot)
            {
                transform.localRotation = rot;
            }

            if (!_hasLoggedTracking && (gotPos || gotRot))
            {
                _hasLoggedTracking = true;
                _log?.LogInfo($"[VRHeadTracker] Active HMD pose tracking established on '{gameObject.name}' (6DOF position: {gotPos} {pos}, rotation: {gotRot} {rot.eulerAngles})");
            }
            else if (!_hasLoggedTracking)
            {
                _failedFrames++;
                if (_failedFrames == 120) // Diagnostic warning once after ~2 seconds at 60fps
                {
                    _log?.LogWarning($"[VRHeadTracker] Waiting for HMD tracking on '{gameObject.name}'... Device valid: {_headDevice.isValid}, Name: '{_headDevice.name}', Characteristics: {_headDevice.characteristics}");
                }
            }
        }
    }
}
