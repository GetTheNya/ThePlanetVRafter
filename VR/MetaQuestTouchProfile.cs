using System;
using System.Collections.Generic;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR.Features;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// OpenXR Interaction Profile for Meta Quest Touch / Touch Pro controllers,
    /// enabling 6DOF pose tracking, triggers, grips, and buttons under OpenXR runtimes (VDXR / Oculus / SteamVR).
    /// </summary>
    public class MetaQuestTouchProfile : OpenXRInteractionFeature
    {
        public const string ProfilePath = "/interaction_profiles/oculus/touch_controller";
        public const string FallbackProfilePath = "/interaction_profiles/khr/simple_controller";

        public void InitializeMetadata()
        {
            var t = typeof(OpenXRFeature);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            t.GetField("nameUi", flags)?.SetValue(this, "Meta Quest Touch Controller Profile");
            t.GetField("version", flags)?.SetValue(this, "1.0.0");
            t.GetField("featureIdInternal", flags)?.SetValue(this, "com.getthenya.theplanetvrafter.touchprofile");
            t.GetField("company", flags)?.SetValue(this, "GetTheNya");
            t.GetField("openxrExtensionStrings", flags)?.SetValue(this, "");
            t.GetField("priority", flags)?.SetValue(this, 0);
            t.GetField("required", flags)?.SetValue(this, false);
        }

        protected override void RegisterActionMapsWithRuntime()
        {
            var map = new ActionMapConfig
            {
                name = "MetaQuestTouchController",
                localizedName = "Meta Quest Touch Controller",
                desiredInteractionProfile = ProfilePath,
                manufacturer = "Meta",
                serialNumber = "",
                deviceInfos = new List<DeviceConfig>
                {
                    new DeviceConfig
                    {
                        characteristics = InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.HeldInHand,
                        userPath = "/user/hand/left"
                    },
                    new DeviceConfig
                    {
                        characteristics = InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.HeldInHand,
                        userPath = "/user/hand/right"
                    }
                },
                actions = new List<ActionConfig>
                {
                    // Grip Pose (6DOF device tracking)
                    new ActionConfig
                    {
                        name = "devicePose",
                        type = ActionType.Pose,
                        localizedName = "Grip Pose",
                        usages = new List<string> { "DevicePose" },
                        bindings = new List<ActionBinding>
                        {
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/left/input/grip/pose", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/right/input/grip/pose", userPaths = new List<string> { "/user/hand/right" } },
                            new ActionBinding { interactionProfileName = FallbackProfilePath, interactionPath = "/user/hand/left/input/grip/pose", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = FallbackProfilePath, interactionPath = "/user/hand/right/input/grip/pose", userPaths = new List<string> { "/user/hand/right" } }
                        }
                    },
                    // Pointer Pose (Aiming laser)
                    new ActionConfig
                    {
                        name = "pointer",
                        type = ActionType.Pose,
                        localizedName = "Aim Pose",
                        usages = new List<string> { "Pointer" },
                        bindings = new List<ActionBinding>
                        {
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/left/input/aim/pose", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/right/input/aim/pose", userPaths = new List<string> { "/user/hand/right" } },
                            new ActionBinding { interactionProfileName = FallbackProfilePath, interactionPath = "/user/hand/left/input/aim/pose", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = FallbackProfilePath, interactionPath = "/user/hand/right/input/aim/pose", userPaths = new List<string> { "/user/hand/right" } }
                        }
                    },
                    // Trigger (Analog value)
                    new ActionConfig
                    {
                        name = "trigger",
                        type = ActionType.Axis1D,
                        localizedName = "Trigger Value",
                        usages = new List<string> { "Trigger" },
                        bindings = new List<ActionBinding>
                        {
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/left/input/trigger/value", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/right/input/trigger/value", userPaths = new List<string> { "/user/hand/right" } }
                        }
                    },
                    // Trigger Button (Click)
                    new ActionConfig
                    {
                        name = "triggerButton",
                        type = ActionType.Binary,
                        localizedName = "Trigger Button",
                        usages = new List<string> { "TriggerButton" },
                        bindings = new List<ActionBinding>
                        {
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/left/input/trigger/value", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/right/input/trigger/value", userPaths = new List<string> { "/user/hand/right" } },
                            new ActionBinding { interactionProfileName = FallbackProfilePath, interactionPath = "/user/hand/left/input/select/click", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = FallbackProfilePath, interactionPath = "/user/hand/right/input/select/click", userPaths = new List<string> { "/user/hand/right" } }
                        }
                    },
                    // Primary Button (X on left, A on right)
                    new ActionConfig
                    {
                        name = "primaryButton",
                        type = ActionType.Binary,
                        localizedName = "Primary Button",
                        usages = new List<string> { "PrimaryButton" },
                        bindings = new List<ActionBinding>
                        {
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/left/input/x/click", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/right/input/a/click", userPaths = new List<string> { "/user/hand/right" } }
                        }
                    },
                    // Secondary Button (Y on left, B on right)
                    new ActionConfig
                    {
                        name = "secondaryButton",
                        type = ActionType.Binary,
                        localizedName = "Secondary Button",
                        usages = new List<string> { "SecondaryButton" },
                        bindings = new List<ActionBinding>
                        {
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/left/input/y/click", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/right/input/b/click", userPaths = new List<string> { "/user/hand/right" } }
                        }
                    },
                    // Grip Button / Squeeze
                    new ActionConfig
                    {
                        name = "gripButton",
                        type = ActionType.Binary,
                        localizedName = "Grip Button",
                        usages = new List<string> { "GripButton" },
                        bindings = new List<ActionBinding>
                        {
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/left/input/squeeze/value", userPaths = new List<string> { "/user/hand/left" } },
                            new ActionBinding { interactionProfileName = ProfilePath, interactionPath = "/user/hand/right/input/squeeze/value", userPaths = new List<string> { "/user/hand/right" } }
                        }
                    }
                }
            };

            AddActionMap(map);
        }
    }
}
