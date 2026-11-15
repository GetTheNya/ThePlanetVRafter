using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using BepInEx.Logging;
using ThePlanetVRafter.Config;

namespace ThePlanetVRafter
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
                    log.LogInfo($"XR Display Subsystem: {DisplaySubsystem.subsystemDescriptor?.id} (running: {DisplaySubsystem.running})");
                }

                // Retrieve active input subsystem
                var inputs = new List<XRInputSubsystem>();
                SubsystemManager.GetSubsystems(inputs);
                if (inputs.Count > 0)
                {
                    InputSubsystem = inputs[0];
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
