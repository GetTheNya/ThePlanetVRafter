using UnityEngine;
using UnityEngine.XR;
using BepInEx.Logging;

namespace ThePlanetVRafter
{
    /// <summary>
    /// Tracks 6DOF / 3DOF HMD pose directly from OpenXR / XR subsystem
    /// and applies it to the player camera's local transform.
    /// Runs on Update, LateUpdate, and right before render (onBeforeRender)
    /// to provide minimal latency head tracking.
    /// </summary>
    public class VRHeadTracker : MonoBehaviour
    {
        private ManualLogSource? _log;
        private InputDevice _centerEyeDevice;
        private bool _hasLoggedTracking;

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
                _centerEyeDevice = device;
            }
        }

        private void AcquireDevice()
        {
            _centerEyeDevice = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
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
            if (!_centerEyeDevice.isValid)
            {
                AcquireDevice();
            }

            bool gotRot = false;
            bool gotPos = false;
            Vector3 pos = Vector3.zero;
            Quaternion rot = Quaternion.identity;

            if (_centerEyeDevice.isValid)
            {
                if (_centerEyeDevice.TryGetFeatureValue(CommonUsages.centerEyeRotation, out rot) ||
                    _centerEyeDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out rot))
                {
                    gotRot = true;
                }

                if (_centerEyeDevice.TryGetFeatureValue(CommonUsages.centerEyePosition, out pos) ||
                    _centerEyeDevice.TryGetFeatureValue(CommonUsages.devicePosition, out pos))
                {
                    gotPos = true;
                }
            }

            // Fallback to legacy/direct XR subsystem query
#pragma warning disable CS0618
            if (!gotRot)
            {
                rot = InputTracking.GetLocalRotation(XRNode.CenterEye);
                if (rot != Quaternion.identity)
                {
                    gotRot = true;
                }
            }

            if (!gotPos)
            {
                pos = InputTracking.GetLocalPosition(XRNode.CenterEye);
                if (pos != Vector3.zero)
                {
                    gotPos = true;
                }
            }
#pragma warning restore CS0618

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
                _log?.LogInfo($"[VRHeadTracker] Active HMD pose tracking established (6DOF position: {gotPos}, rotation: {gotRot})");
            }
        }
    }
}