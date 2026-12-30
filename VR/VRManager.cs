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
using ThePlanetVRafter.Core;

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
        public static string ActiveRuntimeName { get; private set; } = string.Empty;
        public static bool IsSteamVrRuntime { get; private set; }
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

        private static bool DetectSteamVrRuntime(string? runtimeName, string? fallbackDetectedRuntime)
        {
            string? candidate = !string.IsNullOrWhiteSpace(runtimeName)
                ? runtimeName
                : fallbackDetectedRuntime;

            if (string.IsNullOrWhiteSpace(candidate))
                return false;

            return candidate!.IndexOf("SteamVR", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   candidate.IndexOf("steamxr", StringComparison.OrdinalIgnoreCase) >= 0;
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
                var openXrSettings = OpenXRSettings.Instance;
                if (openXrSettings == null)
                {
                    VRStartupDiagnostics.RecordStep(
                        "OpenXR Loader",
                        VrStageStatus.Failed,
                        "OpenXRSettings.Instance is null.",
                        log,
                        recommendation: "Ensure Unity.XR.OpenXR.dll and OpenXR files in Planet Crafter_Data are intact, then reinstall the mod.");
                    Shutdown(log);
                    return false;
                }

                _generalSettings = ScriptableObject.CreateInstance<XRGeneralSettings>();
                _generalSettings.hideFlags = HideFlags.HideAndDontSave;

                _managerSettings = ScriptableObject.CreateInstance<XRManagerSettings>();
                _managerSettings.hideFlags = HideFlags.HideAndDontSave;
                _generalSettings.Manager = _managerSettings;

                _openXrLoader = ScriptableObject.CreateInstance<OpenXRLoader>();
                _openXrLoader.hideFlags = HideFlags.HideAndDontSave;

                openXrSettings.renderMode = OpenXRSettings.RenderMode.MultiPass;
                log.LogInfo($"Configured OpenXR RenderMode: {openXrSettings.renderMode}");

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

                var featuresField = typeof(OpenXRSettings).GetField(
                    "features",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);

                if (featuresField != null)
                {
                    featuresField.SetValue(openXrSettings, _features);
                    log.LogInfo($"[VRManager] Successfully registered {_features.Length} standard OpenXR interaction profiles (QuestTouchPlus, QuestTouchPro, OculusTouch, KHRSimple, ValveIndex, HTCVive, WMR).");
                }
                else
                {
                    VRStartupDiagnostics.RecordStep(
                        "OpenXR Profiles",
                        VrStageStatus.Warning,
                        "Could not find 'features' field on OpenXRSettings.",
                        log,
                        recommendation: "VR may still render, but controller bindings may not register correctly.");
                }

#pragma warning disable CS0618
                _managerSettings.loaders.Add(_openXrLoader);
#pragma warning restore CS0618

                _managerSettings.InitializeLoaderSync();

                if (_managerSettings.activeLoader == null)
                {
                    VRStartupDiagnostics.RecordStep(
                        "OpenXR Loader",
                        VrStageStatus.Failed,
                        "OpenXR loader failed to initialize (activeLoader is null).",
                        log,
                        VRStartupDiagnostics.DetectedRuntime,
                        "Make sure your headset is connected/streaming and an OpenXR runtime (SteamVR, VDXR, Meta Quest Link) is active.");
                    Shutdown(log);
                    return false;
                }

                string? runtimeDetail = null;
                string runtimeName = string.Empty;
                try
                {
                    string rtName = OpenXRRuntime.name;
                    string rtVer = OpenXRRuntime.version;
                    if (!string.IsNullOrWhiteSpace(rtName))
                    {
                        runtimeName = rtName.Trim();
                        runtimeDetail = string.IsNullOrWhiteSpace(rtVer) ? runtimeName : $"{runtimeName} v{rtVer}";
                        VRStartupDiagnostics.SetDetectedRuntime(runtimeDetail);
                    }
                }
                catch
                {
                    // Runtime metadata is optional
                }

                ActiveRuntimeName = runtimeName;
                IsSteamVrRuntime = DetectSteamVrRuntime(runtimeName, VRStartupDiagnostics.DetectedRuntime);
                log.LogInfo($"[VRManager] Active OpenXR runtime: '{(string.IsNullOrEmpty(ActiveRuntimeName) ? "unknown" : ActiveRuntimeName)}' (IsSteamVrRuntime={IsSteamVrRuntime}).");

                VRStartupDiagnostics.RecordStep(
                    "OpenXR Loader",
                    VrStageStatus.Ok,
                    $"Active loader: {_managerSettings.activeLoader.GetType().Name}.",
                    log,
                    runtimeDetail);

                _managerSettings.StartSubsystems();

                // Display subsystem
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

                if (DisplaySubsystem == null || !DisplaySubsystem.running)
                {
                    string detail = DisplaySubsystem == null
                        ? "No XRDisplaySubsystem returned by SubsystemManager."
                        : $"Display subsystem '{DisplaySubsystem.subsystemDescriptor?.id}' failed to enter running state.";

                    VRStartupDiagnostics.RecordStep(
                        "XR Subsystems",
                        VrStageStatus.Failed,
                        "VR display subsystem is unavailable or not running.",
                        log,
                        detail,
                        "Verify headset connection/streaming (Link, Air Link, VDXR, SteamVR) and check UnitySubsystemsManifest.json.");
                    Shutdown(log);
                    return false;
                }

                // Input subsystem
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

                if (InputSubsystem == null || !InputSubsystem.running)
                {
                    VRStartupDiagnostics.RecordStep(
                        "XR Subsystems",
                        VrStageStatus.Warning,
                        "VR display is running, but XR input subsystem is unavailable or not running.",
                        log,
                        recommendation: "Wake your controllers and check OpenXR runtime status.");
                }
                else
                {
                    VRStartupDiagnostics.RecordStep(
                        "XR Subsystems",
                        VrStageStatus.Ok,
                        $"Display '{DisplaySubsystem.subsystemDescriptor?.id}' and Input '{InputSubsystem.subsystemDescriptor?.id}' running.",
                        log);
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
                VRStartupDiagnostics.RecordStep(
                    "OpenXR Loader",
                    VrStageStatus.Failed,
                    $"Exception during VR initialization: {ex.GetType().Name}.",
                    log,
                    ex.Message,
                    "Check BepInEx/LogOutput.log for the full stack trace; ensure headset software and GPU drivers are up to date.");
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
                ActiveRuntimeName = string.Empty;
                IsSteamVrRuntime = false;
                DisplaySubsystem = null;
                InputSubsystem = null;
            }
        }
    }
}
