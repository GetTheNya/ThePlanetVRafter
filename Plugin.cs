using System.Collections;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;

namespace ThePlanetVRafter
{
    public static class MyPluginInfo
    {
        public const string PLUGIN_GUID = "com.theplanetvrafter.vr";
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

            NativeLoader.SetupDllDirectory(Info.Location, Logger);
        }

        private IEnumerator Start()
        {
            Logger.LogInfo("Waiting for graphics device to settle...");
            yield return new WaitForSeconds(1.5f);

            Logger.LogInfo("Graphics device ready. Initializing VR subsystem...");
            VRManager.Initialize(Logger);
        }

        private void OnDestroy()
        {
            VRManager.Shutdown(Logger);
        }
    }
}
