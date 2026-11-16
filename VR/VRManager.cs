using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;
using BepInEx.Logging;
using ThePlanetVRafter.Config;

namespace ThePlanetVRafter.VR
{
    public static class VRManager
    {
        private static XRGeneralSettings? _generalSettings;
        private static XRManagerSettings? _managerSettings;

        public static bool IsInitialized { get; private set; }
        public static XRDisplaySubsystem? DisplaySubsystem { get; private set; }
        public static XRInputSubsystem? InputSubsystem { get; private set; }

        public static bool Initialize(ManualLogSource log)
        {
            if (IsInitialized)
            {
                log.LogWarning("VRManager is already initialized.");
                return true;
            }

            log.LogInfo("Initializing OpenXR via Unity XR Management...");

            try
            {
                _generalSettings = ScriptableObject.CreateInstance<XRGeneralSettings>();
                _managerSettings = ScriptableObject.CreateInstance<XRManagerSettings>();
                _generalSettings.Manager = _managerSettings;

                var openXrLoader = ScriptableObject.CreateInstance<OpenXRLoader>();
                OpenXRSettings.Instance.renderMode = VRConfig.RenderMode.Value;
                log.LogInfo($"Configured OpenXR RenderMode: {VRConfig.RenderMode.Value}");

                // Register Quest Touch Plus (Quest 3), Touch Pro, Oculus Touch, Valve Index, HTC Vive, WMR, and KHR Simple profiles
                // for native 6DOF controller pose & button tracking across all OpenXR runtimes (VDXR, Oculus, SteamVR)
                var quest3Profile = ScriptableObject.CreateInstance<MetaQuestTouchPlusControllerProfile>();
                quest3Profile.enabled = true;

                var questProProfile = ScriptableObject.CreateInstance<MetaQuestTouchProControllerProfile>();
                questProProfile.enabled = true;

                var oculusProfile = ScriptableObject.CreateInstance<OculusTouchControllerProfile>();
                oculusProfile.enabled = true;

                var simpleProfile = ScriptableObject.CreateInstance<KHRSimpleControllerProfile>();
                simpleProfile.enabled = true;

                var indexProfile = ScriptableObject.CreateInstance<ValveIndexControllerProfile>();
                indexProfile.enabled = true;

                var viveProfile = ScriptableObject.CreateInstance<HTCViveControllerProfile>();
                viveProfile.enabled = true;

                var wmrProfile = ScriptableObject.CreateInstance<MicrosoftMotionControllerProfile>();
                wmrProfile.enabled = true;

                var touchProfile = ScriptableObject.CreateInstance<MetaQuestTouchProfile>();
                touchProfile.InitializeMetadata();
                touchProfile.enabled = true;

                var featureList = new OpenXRFeature[]
                {
                    quest3Profile,
                    questProProfile,
                    oculusProfile,
                    simpleProfile,
                    indexProfile,
                    viveProfile,
                    wmrProfile,
                    touchProfile
                };

                var featuresField = typeof(OpenXRSettings).GetField("features", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                if (featuresField != null)
                {
                    featuresField.SetValue(OpenXRSettings.Instance, featureList);
                    log.LogInfo($"[VRManager] Successfully registered {featureList.Length} OpenXR interaction profiles (OculusTouch, KHRSimple, ValveIndex, HTCVive, WMR, MetaQuestTouch).");
                }
                else
                {
                    log.LogWarning("[VRManager] Could not find 'features' field on OpenXRSettings");
                }

#pragma warning disable CS0618
                _managerSettings.loaders.Add(openXrLoader);
#pragma warning restore CS0618

                _managerSettings.InitializeLoaderSync();

                if (_managerSettings.activeLoader == null)
                {
                    log.LogError("Failed to initialize OpenXR loader. Make sure your headset or OpenXR runtime is active.");
                    return false;
                }

                log.LogInfo($"Active XR Loader: {_managerSettings.activeLoader.GetType().Name}");

                _managerSettings.StartSubsystems();

                // Retrieve active display subsystem
                var displays = new List<XRDisplaySubsystem>();
                SubsystemManager.GetSubsystems(displays);
                if (displays.Count > 0)
                {
                    DisplaySubsystem = displays[0];
                    if (!DisplaySubsystem.running)
                    {
                        DisplaySubsystem.Start();
                    }
                    log.LogInfo($"XR Display Subsystem: {DisplaySubsystem.subsystemDescriptor?.id} (running: {DisplaySubsystem.running})");
                }

                // Retrieve active input subsystem
                var inputs = new List<XRInputSubsystem>();
                SubsystemManager.GetSubsystems(inputs);
                if (inputs.Count > 0)
                {
                    InputSubsystem = inputs[0];
                    if (!InputSubsystem.running)
                    {
                        InputSubsystem.Start();
                    }
                    log.LogInfo($"XR Input Subsystem: {InputSubsystem.subsystemDescriptor?.id} (running: {InputSubsystem.running})");
                }

                IsInitialized = true;
                log.LogInfo("VRManager initialized successfully!");
                return true;
            }
            catch (Exception ex)
            {
                log.LogError($"Exception during VR initialization: {ex.Message}\n{ex.StackTrace}");
                return false;
            }
        }

        public static void Shutdown(ManualLogSource log)
        {
            if (!IsInitialized || _managerSettings == null)
                return;

            log.LogInfo("Shutting down VRManager and deinitializing XR loaders...");
            try
            {
                _managerSettings.DeinitializeLoader();
                IsInitialized = false;
                DisplaySubsystem = null;
                InputSubsystem = null;
            }
            catch (Exception ex)
            {
                log.LogError($"Exception during VR shutdown: {ex.Message}");
            }
        }
    }
}
