using System;
using System.Collections;
using System.Text.RegularExpressions;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter
{
    public static class MyPluginInfo
    {
        public const string PLUGIN_GUID = "com.getthenya.theplanetvrafter";
        public const string PLUGIN_NAME = "The Planet VRafter";
        public const string PLUGIN_VERSION = "0.1.0";
    }

    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        internal static new ManualLogSource Logger { get; private set; } = null!;
        public static bool IsVrEnabled { get; private set; }

        private void Awake()
        {
            Logger = base.Logger;

            Logger.LogInfo("========================================");
            Logger.LogInfo($" {MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION}");
            Logger.LogInfo(" Target: Meta Quest 3 / VDXR (OpenXR)");
            Logger.LogInfo("========================================");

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
                var harmony = new HarmonyLib.Harmony(MyPluginInfo.PLUGIN_GUID);
                harmony.PatchAll();
                Patches.PlanetChangerPatch.Initialize();
                Logger.LogInfo("Harmony patches applied successfully!");
            }
            catch (Exception ex)
            {
                Logger.LogError($"Failed to apply Harmony patches: {ex.Message}\n{ex.StackTrace}");
            }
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
            if (VRManager.Initialize(Logger))
            {
                VRUIManager.Initialize(this, Logger);
                VRCameraController.Initialize(this, Logger);
                VRControllerManager.Initialize(this, Logger);
            }
        }

        private void OnDestroy()
        {
            if (!IsVrEnabled)
                return;

            Patches.PlanetChangerPatch.Shutdown();
            VRControllerManager.Shutdown();
            VRUIManager.Shutdown();
            VRCameraController.Shutdown();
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

            string cmdLine = Environment.CommandLine;
            if (!string.IsNullOrEmpty(cmdLine))
            {
                if (Regex.IsMatch(cmdLine, @"(?:\s|^)[-/]{1,2}vr(?:\s|$)", RegexOptions.IgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
