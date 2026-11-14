using BepInEx;
using BepInEx.Logging;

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
            Logger.LogInfo($"Hello from {MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION}!");
            Logger.LogInfo("========================================");

            // Configure DLL directory so all native dependencies load from BepInEx/plugins/ThePlanetVRafter
            NativeLoader.Initialize(Info.Location, Logger);

            // Check what XR capabilities Unity has registered
            VRManager.CheckXRStatus(Logger);
        }
    }
}
