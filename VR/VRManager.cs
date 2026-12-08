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
        private static OpenXRLoader? _openXrLoader;
        private static OpenXRFeature[]? _features;
        private static bool _subsystemsRunning;

        public static bool IsInitialized { get; private set; }
        public static bool IsShuttingDown { get; private set; }
        public static bool IsQuitting { get; private set; }
        public static XRDisplaySubsystem? DisplaySubsystem { get; private set; }
        public static XRInputSubsystem? InputSubsystem { get; private set; }
        private static float s_SuppressOriginEventUntil;
        public static bool IsFloorOriginActive { get; private set; }

        public static event Action? OnTrackingOriginUpdated;

        private static void HandleTrackingOriginUpdated(XRInputSubsystem subsystem)
        {
            if (subsystem != null)
            {
                IsFloorOriginActive = subsystem.GetTrackingOriginMode() == TrackingOriginModeFlags.Floor;
            }

            if (Time.unscaledTime < s_SuppressOriginEventUntil)
                return;

            OnTrackingOriginUpdated?.Invoke();
        }

        public static void NotifyQuitting()
        {
            IsQuitting = true;
            IsShuttingDown = true;
        }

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
                _generalSettings.hideFlags = HideFlags.HideAndDontSave;

                _managerSettings = ScriptableObject.CreateInstance<XRManagerSettings>();
                _managerSettings.hideFlags = HideFlags.HideAndDontSave;
                _generalSettings.Manager = _managerSettings;

                _openXrLoader = ScriptableObject.CreateInstance<OpenXRLoader>();
                _openXrLoader.hideFlags = HideFlags.HideAndDontSave;

                OpenXRSettings.Instance.renderMode = OpenXRSettings.RenderMode.MultiPass;
                log.LogInfo($"Configured OpenXR RenderMode: {OpenXRSettings.Instance.renderMode}");

                // Register standard Unity OpenXR interaction profiles
                // for native 6DOF controller pose & button tracking across all OpenXR runtimes (VDXR, Oculus, SteamVR)
                var quest3Profile = ScriptableObject.CreateInstance<MetaQuestTouchPlusControllerProfile>();
                var questProProfile = ScriptableObject.CreateInstance<MetaQuestTouchProControllerProfile>();
                var oculusProfile = ScriptableObject.CreateInstance<OculusTouchControllerProfile>();
                var simpleProfile = ScriptableObject.CreateInstance<KHRSimpleControllerProfile>();
                var indexProfile = ScriptableObject.CreateInstance<ValveIndexControllerProfile>();
                var viveProfile = ScriptableObject.CreateInstance<HTCViveControllerProfile>();
                var wmrProfile = ScriptableObject.CreateInstance<MicrosoftMotionControllerProfile>();

                _features = new OpenXRFeature[]
                {
                    quest3Profile,
                    questProProfile,
                    oculusProfile,
                    simpleProfile,
                    indexProfile,
                    viveProfile,
                    wmrProfile
                };

                for (int i = 0; i < _features.Length; i++)
                {
                    var f = _features[i];
                    f.hideFlags = HideFlags.HideAndDontSave;
                    f.enabled = true;
                }

                var featuresField = typeof(OpenXRSettings).GetField("features", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
                if (featuresField != null)
                {
                    featuresField.SetValue(OpenXRSettings.Instance, _features);
                    log.LogInfo($"[VRManager] Successfully registered {_features.Length} standard OpenXR interaction profiles (QuestTouchPlus, QuestTouchPro, OculusTouch, KHRSimple, ValveIndex, HTCVive, WMR).");
                }
                else
                {
                    log.LogWarning("[VRManager] Could not find 'features' field on OpenXRSettings");
                }

#pragma warning disable CS0618
                _managerSettings.loaders.Add(_openXrLoader);
#pragma warning restore CS0618

                _managerSettings.InitializeLoaderSync();

                if (_managerSettings.activeLoader == null)
                {
                    log.LogError("Failed to initialize OpenXR loader. Make sure your headset or OpenXR runtime is active.");
                    Shutdown(log);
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
                    InputSubsystem.trackingOriginUpdated -= HandleTrackingOriginUpdated;
                    InputSubsystem.trackingOriginUpdated += HandleTrackingOriginUpdated;
                    if (!InputSubsystem.running)
                    {
                        InputSubsystem.Start();
                    }
                    log.LogInfo($"XR Input Subsystem: {InputSubsystem.subsystemDescriptor?.id} (running: {InputSubsystem.running})");

                    ApplyTrackingOriginMode(log);
                }

                IsShuttingDown = false;
                IsQuitting = false;
                _subsystemsRunning = false;
                IsInitialized = true;
                Patches.DisplaySettingsPatches.EnforceVrFramePacing();
                log.LogInfo("VRManager initialized successfully!");
                return true;
            }
            catch (Exception ex)
            {
                log.LogError($"Exception during VR initialization: {ex.Message}\n{ex.StackTrace}");
                Shutdown(log);
                return false;
            }
        }

        public static void EnsureSubsystemsRunning(ManualLogSource? log = null)
        {
            if (_subsystemsRunning || IsQuitting || IsShuttingDown || !IsInitialized)
                return;

            try
            {
                var display = DisplaySubsystem;
                if (display != null && !display.running)
                {
                    display.Start();
                }

                var input = InputSubsystem;
                if (input != null && !input.running)
                {
                    input.Start();
                }

                if ((display == null || display.running) && (input == null || input.running))
                {
                    _subsystemsRunning = true;
                }
            }
            catch (Exception ex)
            {
                // Subsystems may be shutting down or in transition natively; swallow to prevent exit crash
                log?.LogDebug($"[VRManager] Subsystem check skipped: {ex.Message}");
            }
        }

        public static bool ApplyTrackingOriginMode(ManualLogSource? log = null)
        {
            var input = InputSubsystem;
            if (input == null)
            {
                IsFloorOriginActive = false;
                return false;
            }

            PlayMode desiredPlayMode = VRConfig.PlayStyle != null ? VRConfig.PlayStyle.Value : PlayMode.Seated;
            TrackingOriginModeFlags desired = desiredPlayMode == PlayMode.Standing
                ? TrackingOriginModeFlags.Floor
                : TrackingOriginModeFlags.Device;

            // Suppress the runtime's trackingOriginUpdated callback so programmatic switches from Options
            // do not force a yaw-aligned recenter away from the open Settings menu.
            s_SuppressOriginEventUntil = Time.unscaledTime + 0.35f;

            bool modeSet = input.TrySetTrackingOriginMode(desired);
            TrackingOriginModeFlags actual = input.GetTrackingOriginMode();
            IsFloorOriginActive = actual == TrackingOriginModeFlags.Floor;

            if (modeSet && actual == desired)
            {
                log?.LogInfo($"[VRManager] TrackingOriginMode set to {actual} ({desiredPlayMode}).");
            }
            else
            {
                log?.LogWarning($"[VRManager] Requested TrackingOriginMode={desired} ({desiredPlayMode}), runtime active={actual}. Supported: {input.GetSupportedTrackingOriginModes()}");
            }

            return modeSet;
        }

        public static void Shutdown(ManualLogSource log)
        {
            IsShuttingDown = true;
            if (!IsInitialized && _generalSettings == null && _managerSettings == null && _openXrLoader == null && _features == null)
                return;

            log.LogInfo("Shutting down VRManager and deinitializing XR loaders...");
            try
            {
                if (_managerSettings != null && _managerSettings.activeLoader != null)
                {
                    _managerSettings.StopSubsystems();
                }
            }
            catch (Exception ex)
            {
                log.LogWarning($"Exception stopping XR subsystems: {ex.Message}");
            }

            try
            {
                if (_managerSettings != null)
                {
                    _managerSettings.DeinitializeLoader();
                }
            }
            catch (Exception ex)
            {
                log.LogError($"Exception during VR loader deinitialization: {ex.Message}");
            }

            try
            {
                if (_features != null)
                {
                    for (int i = 0; i < _features.Length; i++)
                    {
                        var f = _features[i];
                        if (f != null)
                        {
                            UnityEngine.Object.Destroy(f);
                        }
                    }
                    _features = null;
                }

                if (_openXrLoader != null)
                {
                    UnityEngine.Object.Destroy(_openXrLoader);
                    _openXrLoader = null;
                }

                if (_managerSettings != null)
                {
                    UnityEngine.Object.Destroy(_managerSettings);
                    _managerSettings = null;
                }

                if (_generalSettings != null)
                {
                    UnityEngine.Object.Destroy(_generalSettings);
                    _generalSettings = null;
                }
            }
            catch (Exception ex)
            {
                log.LogError($"Exception destroying ScriptableObjects during VR shutdown: {ex.Message}");
            }
            finally
            {
                if (InputSubsystem != null)
                {
                    InputSubsystem.trackingOriginUpdated -= HandleTrackingOriginUpdated;
                }
                IsInitialized = false;
                _subsystemsRunning = false;
                IsFloorOriginActive = false;
                DisplaySubsystem = null;
                InputSubsystem = null;
            }
        }
    }
}
