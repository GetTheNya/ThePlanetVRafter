using System.Collections;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.UI;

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

        private void Awake()
        {
            Logger = base.Logger;

            Logger.LogInfo("========================================");
            Logger.LogInfo($" {MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION}");
            Logger.LogInfo(" Target: Meta Quest 3 / VDXR (OpenXR)");
            Logger.LogInfo("========================================");

            // Initialize BepInEx Configuration Manager
            VRConfig.Initialize(Config);

            NativeLoader.SetupDllDirectory(Info.Location, Logger);
        }

        private IEnumerator Start()
        {
            float delay = VRConfig.StartupDelay.Value;
            Logger.LogInfo($"Waiting {delay:F1}s for graphics device to settle...");
            yield return new WaitForSecondsRealtime(delay);

            Logger.LogInfo("Graphics device ready. Initializing VR subsystem...");
            if (VRManager.Initialize(Logger))
            {
                VRUIManager.Initialize(this, Logger);
                VRCameraController.Initialize(this, Logger);
            }
        }

        private void OnDestroy()
        {
            VRCameraController.Shutdown();
            VRManager.Shutdown(Logger);
        }
    }
}
