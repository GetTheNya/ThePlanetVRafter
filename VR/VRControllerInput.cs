using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using ThePlanetVRafter.Config;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Unified OpenXR InputDevice + Unity InputSystem XRController + InputTracking polling,
    /// deadzone scaling, and stick detent/hysteresis helpers.
    /// Zero per-frame GC allocations via cached control references and static device/node buffers.
    /// </summary>
    public static class VRControllerInput
    {
        public const float DefaultStickDeadzone = 0.15f;
        public const float SnapEngageThreshold = 0.65f;
        public const float SnapReleaseThreshold = 0.25f;
        public const float TriggerPressThreshold = 0.55f;
        public const float GripPressThreshold = 0.55f;

        private sealed class HandInputCache
        {
            public XRController? Controller;
            public StickControl? Thumbstick;
            public AxisControl? TriggerAxis;
            public ButtonControl? TriggerButton;
            public AxisControl? GripAxis;
            public ButtonControl? GripButton;
            public ButtonControl? PrimaryButton;
            public ButtonControl? SecondaryButton;
            public ButtonControl? StickClickButton;
            public ButtonControl? MenuButton;

            public void Clear()
            {
                Controller = null;
                Thumbstick = null;
                TriggerAxis = null;
                TriggerButton = null;
                GripAxis = null;
                GripButton = null;
                PrimaryButton = null;
                SecondaryButton = null;
                StickClickButton = null;
                MenuButton = null;
            }
        }

        private static readonly List<InputDevice> s_DeviceBuffer = new List<InputDevice>(4);
        private static readonly List<XRNodeState> s_NodeStateBuffer = new List<XRNodeState>(8);

        private static readonly HandInputCache s_LeftCache = new HandInputCache();
        private static readonly HandInputCache s_RightCache = new HandInputCache();

        public static void ResetCaches()
        {
            s_LeftCache.Clear();
            s_RightCache.Clear();
            s_DeviceBuffer.Clear();
            s_NodeStateBuffer.Clear();
        }

        public static bool AcquireDevice(XRNode node, ref InputDevice device)
        {
            if (device.isValid)
                return true;

            device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid)
            {
                InputDeviceCharacteristics chars = (node == XRNode.LeftHand)
                    ? (InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Controller)
                    : (InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller);

                s_DeviceBuffer.Clear();
                InputDevices.GetDevicesWithCharacteristics(chars, s_DeviceBuffer);
                if (s_DeviceBuffer.Count > 0)
                {
                    device = s_DeviceBuffer[0];
                }
            }

            return device.isValid;
        }

        public static bool TryReadNodePose(
            XRNode node,
            InputDevice device,
            out Vector3 pos,
            out Quaternion rot,
            out bool gotPos,
            out bool gotRot)
        {
            pos = Vector3.zero;
            rot = Quaternion.identity;
            gotPos = false;
            gotRot = false;

            // Tier 1: Cached InputDevice
            if (device.isValid)
            {
                if (device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && !tracked)
                    return false;

                if (device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 dp))
                {
                    pos = dp;
                    gotPos = true;
                }
                if (device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion dr))
                {
                    rot = dr;
                    gotRot = true;
                }
            }

            // Tier 2: Unity InputSystem XRController
            if (!gotPos || !gotRot)
            {
                var cache = GetCache(node);
                if (cache != null)
                {
                    var isTrackedCtrl = cache.Controller!.isTracked;
                    if (isTrackedCtrl != null && !isTrackedCtrl.isPressed)
                        return false;

                    if (!gotPos && cache.Controller.devicePosition != null)
                    {
                        Vector3 pVal = cache.Controller.devicePosition.ReadValue();
                        if (pVal != Vector3.zero)
                        {
                            pos = pVal;
                            gotPos = true;
                        }
                    }
                    if (!gotRot && cache.Controller.deviceRotation != null)
                    {
                        Quaternion rVal = cache.Controller.deviceRotation.ReadValue();
                        if (rVal != Quaternion.identity)
                        {
                            rot = rVal;
                            gotRot = true;
                        }
                    }
                }
            }

            // Tier 3: Native InputTracking.GetNodeStates
            if (!gotPos || !gotRot)
            {
                s_NodeStateBuffer.Clear();
                InputTracking.GetNodeStates(s_NodeStateBuffer);
                for (int i = 0; i < s_NodeStateBuffer.Count; i++)
                {
                    var state = s_NodeStateBuffer[i];
                    if (state.nodeType == node && state.tracked)
                    {
                        if (!gotPos && state.TryGetPosition(out Vector3 p))
                        {
                            pos = p;
                            gotPos = true;
                        }
                        if (!gotRot && state.TryGetRotation(out Quaternion r))
                        {
                            rot = r;
                            gotRot = true;
                        }
                        if (gotPos && gotRot)
                            break;
                    }
                }
            }

            return gotPos || gotRot;
        }

        public static Vector2 ReadStick(XRNode node, InputDevice device)
        {
            if (device.isValid && device.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 val))
                return val;

            var cache = GetCache(node);
            if (cache?.Thumbstick != null)
            {
                try
                {
                    return cache.Thumbstick.ReadValue();
                }
                catch { }
            }

            return Vector2.zero;
        }

        public static bool ReadTriggerPressed(XRNode node, InputDevice device, float threshold = TriggerPressThreshold)
        {
            if (device.isValid)
            {
                if (device.TryGetFeatureValue(CommonUsages.triggerButton, out bool pressed) && pressed)
                    return true;
                if (device.TryGetFeatureValue(CommonUsages.trigger, out float val) && val > threshold)
                    return true;
            }

            var cache = GetCache(node);
            if (cache != null)
            {
                try
                {
                    if (cache.TriggerButton != null && cache.TriggerButton.isPressed)
                        return true;
                    if (cache.TriggerAxis != null && cache.TriggerAxis.ReadValue() > threshold)
                        return true;
                }
                catch { }
            }

            return false;
        }

        public static float ReadTriggerValue(XRNode node, InputDevice device)
        {
            if (device.isValid)
            {
                if (device.TryGetFeatureValue(CommonUsages.trigger, out float val))
                    return Mathf.Clamp01(val);
                if (device.TryGetFeatureValue(CommonUsages.triggerButton, out bool pressed) && pressed)
                    return 1f;
            }

            var cache = GetCache(node);
            if (cache != null)
            {
                try
                {
                    if (cache.TriggerAxis != null)
                        return Mathf.Clamp01(cache.TriggerAxis.ReadValue());
                    if (cache.TriggerButton != null && cache.TriggerButton.isPressed)
                        return 1f;
                }
                catch { }
            }

            return 0f;
        }

        public static float ReadGripValue(XRNode node, InputDevice device)
        {
            if (device.isValid)
            {
                if (device.TryGetFeatureValue(CommonUsages.grip, out float val))
                    return Mathf.Clamp01(val);
                if (device.TryGetFeatureValue(CommonUsages.gripButton, out bool pressed) && pressed)
                    return 1f;
            }

            var cache = GetCache(node);
            if (cache != null)
            {
                try
                {
                    if (cache.GripAxis != null)
                        return Mathf.Clamp01(cache.GripAxis.ReadValue());
                    if (cache.GripButton != null && cache.GripButton.isPressed)
                        return 1f;
                }
                catch { }
            }

            return 0f;
        }

        public static bool ReadGripPressed(XRNode node, InputDevice device, float threshold = GripPressThreshold)
        {
            if (device.isValid)
            {
                if (device.TryGetFeatureValue(CommonUsages.gripButton, out bool pressed) && pressed)
                    return true;
                if (device.TryGetFeatureValue(CommonUsages.grip, out float val) && val > threshold)
                    return true;
            }

            var cache = GetCache(node);
            if (cache != null)
            {
                try
                {
                    if (cache.GripButton != null && cache.GripButton.isPressed)
                        return true;
                    if (cache.GripAxis != null && cache.GripAxis.ReadValue() > threshold)
                        return true;
                }
                catch { }
            }

            return false;
        }

        public static bool ReadPrimaryButton(XRNode node, InputDevice device)
        {
            if (device.isValid && device.TryGetFeatureValue(CommonUsages.primaryButton, out bool v) && v)
                return true;

            var cache = GetCache(node);
            try { return cache?.PrimaryButton != null && cache.PrimaryButton.isPressed; }
            catch { return false; }
        }

        public static bool ReadSecondaryButton(XRNode node, InputDevice device)
        {
            if (device.isValid && device.TryGetFeatureValue(CommonUsages.secondaryButton, out bool v) && v)
                return true;

            var cache = GetCache(node);
            try { return cache?.SecondaryButton != null && cache.SecondaryButton.isPressed; }
            catch { return false; }
        }

        public static bool ReadStickClick(XRNode node, InputDevice device)
        {
            if (device.isValid && device.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool v) && v)
                return true;

            var cache = GetCache(node);
            try { return cache?.StickClickButton != null && cache.StickClickButton.isPressed; }
            catch { return false; }
        }

        public static bool ReadMenuButton(XRNode node, InputDevice device)
        {
            if (device.isValid && device.TryGetFeatureValue(CommonUsages.menuButton, out bool v) && v)
                return true;

            var cache = GetCache(node);
            try { return cache?.MenuButton != null && cache.MenuButton.isPressed; }
            catch { return false; }
        }

        public static float GetStickDeadzone()
        {
            return VRConfig.ThumbstickDeadzone != null
                ? Mathf.Clamp(VRConfig.ThumbstickDeadzone.Value, 0f, 0.9f)
                : DefaultStickDeadzone;
        }

        public static Vector2 ApplyRadialDeadzone(Vector2 input, float deadzone)
        {
            float mag = input.magnitude;
            if (mag <= deadzone)
                return Vector2.zero;

            float rescaled = Mathf.Clamp01((mag - deadzone) / (1f - deadzone));
            return (input / mag) * rescaled;
        }

        public static float ApplyAxialDeadzone(float axisValue, float deadzone)
        {
            float abs = Mathf.Abs(axisValue);
            if (abs <= deadzone)
                return 0f;

            return Mathf.Sign(axisValue) * Mathf.Clamp01((abs - deadzone) / (1f - deadzone));
        }

        public static float GetSnapReleaseThreshold(float deadzone)
        {
            return Mathf.Min(SnapEngageThreshold - 0.1f, Mathf.Max(SnapReleaseThreshold, deadzone));
        }

        /// <summary>
        /// Hysteresis detent edge-detector for thumbstick axes (snap turn, hologram/chip cycle).
        /// Returns -1, 0, or +1 on engagement and resets once deflected back below release threshold.
        /// </summary>
        public static int TryTriggerDetent(float axisValue, ref bool readyFlag, float engageThreshold = SnapEngageThreshold)
        {
            float abs = Mathf.Abs(axisValue);
            float snapRelease = GetSnapReleaseThreshold(GetStickDeadzone());

            if (readyFlag && abs >= engageThreshold)
            {
                readyFlag = false;
                return axisValue >= 0f ? 1 : -1;
            }

            if (!readyFlag && abs <= snapRelease)
            {
                readyFlag = true;
            }

            return 0;
        }

        private static HandInputCache? GetCache(XRNode node)
        {
            HandInputCache cache = (node == XRNode.LeftHand) ? s_LeftCache : s_RightCache;
            try
            {
                if (cache.Controller == null || !cache.Controller.added)
                {
                    cache.Clear();
                    var ctrl = (node == XRNode.LeftHand) ? XRController.leftHand : XRController.rightHand;
                    if (ctrl == null)
                        return null;

                    cache.Controller = ctrl;
                    cache.Thumbstick = ctrl.TryGetChildControl<StickControl>("thumbstick");
                    cache.TriggerAxis = ctrl.TryGetChildControl<AxisControl>("trigger");
                    cache.TriggerButton = ctrl.TryGetChildControl<ButtonControl>("triggerPressed")
                                       ?? ctrl.TryGetChildControl<ButtonControl>("triggerButton");
                    cache.GripAxis = ctrl.TryGetChildControl<AxisControl>("grip");
                    cache.GripButton = ctrl.TryGetChildControl<ButtonControl>("gripPressed")
                                    ?? ctrl.TryGetChildControl<ButtonControl>("gripButton");
                    cache.PrimaryButton = ctrl.TryGetChildControl<ButtonControl>("primaryButton");
                    cache.SecondaryButton = ctrl.TryGetChildControl<ButtonControl>("secondaryButton");
                    cache.StickClickButton = ctrl.TryGetChildControl<ButtonControl>("thumbstickClicked")
                                          ?? ctrl.TryGetChildControl<ButtonControl>("thumbstickClick");
                    cache.MenuButton = ctrl.TryGetChildControl<ButtonControl>("menu")
                                    ?? ctrl.TryGetChildControl<ButtonControl>("menuButton");
                }
                return cache.Controller != null ? cache : null;
            }
            catch
            {
                cache.Clear();
                return null;
            }
        }
    }
}
