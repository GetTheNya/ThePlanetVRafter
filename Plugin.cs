using System;
using System.Collections;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        internal new static ManualLogSource Logger { get; private set; } = null!;
        public static bool IsVrEnabled { get; private set; }

        private HarmonyLib.Harmony? _harmony;

        private void Awake()
        {
            Logger = base.Logger;

            Logger.LogInfo("========================================");
            Logger.LogInfo($" {MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION}");
            Logger.LogInfo("========================================");

            Logger.LogInfo($"Game version: {UnityEngine.Application.version}");
            Logger.LogInfo($"Supported game version: {MyPluginInfo.SUPPORTED_GAME_VERSION}");

            // Initialize BepInEx Configuration Manager
            VRConfig.Initialize(Config);

            // Check for -vr launch argument
            bool hasVrArg = HasVrArgument();
            if (VRConfig.RequireVrFlag.Value && !hasVrArg)
            {
                Logger.LogInfo("No '-vr' launch flag detected. VR mode disabled; running in standard flat desktop mode.");
                IsVrEnabled = false;
                return;
            }

            IsVrEnabled = true;
            Logger.LogInfo("'-vr' launch flag detected (or forced via config). Initializing VR mode...");
            NativeLoader.SetupDllDirectory(Info.Location, Logger);

            // Apply Harmony patches
            try
            {
                Application.quitting += OnAppQuitting;
                _harmony = new HarmonyLib.Harmony(MyPluginInfo.PLUGIN_GUID);
                _harmony.PatchAll();
                Patches.PlanetChangerPatch.Initialize();
                Logger.LogInfo("Harmony patches applied successfully!");
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to apply Harmony patches: {ex.Message}\n{ex.StackTrace}");
            }
        }

        private void OnAppQuitting()
        {
            VRManager.NotifyQuitting();
        }

        private IEnumerator Start()
        {
            if (!IsVrEnabled)
            {
                yield break;
            }

            float delay = VRConfig.StartupDelay.Value;
            Logger.LogInfo($"Waiting {delay:F1}s for graphics device to settle...");
            yield return new WaitForSecondsRealtime(delay);

            Logger.LogInfo("Graphics device ready. Initializing VR subsystem...");
            if (!VRManager.Initialize(Logger))
            {
                Logger.LogError("VRManager initialization failed! Reverting VR patches and falling back to flat mode.");
                IsVrEnabled = false;
                _harmony?.UnpatchSelf();
                Patches.PlanetChangerPatch.Shutdown();
                yield break;
            }

            VRAssetBundles.Initialize(Logger);
            VRPostProcessFixup.Initialize(Logger);
            VRUIManager.Initialize(Logger);
            VRCameraController.Initialize(Logger);
            VRControllerManager.Initialize(Logger);
            VRHaptics.Initialize(Logger);
            VRComfortOverlay.Initialize(Logger);
            VRScreenFadeController.Initialize(Logger);
            VRMultitoolController.Initialize(Logger);
            VRHandGloves.Initialize(Logger);
#if DEBUG
            Diagnostics.VROffsetCalibrator.Initialize(Logger);
#endif
            VRWristHud.Initialize(Logger);
            VRVirtualKeyboard.Initialize(Logger);
            VRGameVersionWarning.Initialize(Logger);
            VRSetupWizard.Initialize(Logger);
            VRUpdateChecker.Initialize(Logger);
            VRMainMenuBadge.Initialize(Logger);
            VRUpdateChangelogPopup.Initialize(Logger);
            VRMainMenuWing.Initialize(Logger);
            VRPauseWing.Initialize(Logger);
            VRMainMenuEnvironment.Initialize(Logger);
            VRSaveDeleteModal.Initialize(Logger);
            VRPopupDepthManager.Initialize(Logger);
            VRDesktopMirror.Initialize(Logger);
            VRTeleportController.Initialize(Logger);
            VRVehicleController.Initialize(Logger);
            VREmoteController.Initialize(Logger);
            VRInputManager.Initialize(Logger);
        }

        private void OnDestroy()
        {
            Application.quitting -= OnAppQuitting;

            if (!IsVrEnabled)
                return;

            VRManager.NotifyQuitting();
            Patches.MapPatches.Shutdown();
            Patches.PlanetChangerPatch.Shutdown();
            _harmony?.UnpatchSelf();
            VRInputManager.Shutdown();
            VREmoteController.Shutdown();
            VRVehicleController.Shutdown();
            Patches.PlayerMovableDirectionPatch.Shutdown();
            VRTeleportController.Shutdown();
            VRDesktopMirror.Shutdown();
            VRMainMenuEnvironment.Shutdown();
            VRPauseWing.Shutdown();
            VRMainMenuWing.Shutdown();
            VRMainMenuBadge.Shutdown();
            VRUpdateChangelogPopup.Shutdown();
            VRUpdateChecker.Shutdown();
            VRGameVersionWarning.Shutdown();
            VRSetupWizard.Shutdown();
            VRVirtualKeyboard.Shutdown();
            VRWristHud.Shutdown();
#if DEBUG
            Diagnostics.VROffsetCalibrator.Shutdown();
#endif
            VRHandGloves.Shutdown();
            VRMultitoolController.Shutdown();
            VRScreenFadeController.Shutdown();
            Patches.VRBeaconPatch.Shutdown();
            VRComfortOverlay.Shutdown();
            VRHaptics.Shutdown();
            VRControllerManager.Shutdown();
            VRLaserPointer.Shutdown();
            VRUIManager.Shutdown();
            VRCameraController.Shutdown();
            VRPostProcessFixup.Shutdown();
            VRShaderFixup.Shutdown();
            VRAssetBundles.Shutdown();
            VRManager.Shutdown(Logger);
        }

        private static bool HasVrArgument()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].Trim();
                if (string.Equals(a, "-vr", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "--vr", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "/vr", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
