using System;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx.Logging;

namespace ThePlanetVRafter
{
    public static class NativeLoader
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        public static string PluginDirectory { get; private set; } = string.Empty;

        public static void Initialize(string pluginPath, ManualLogSource log)
        {
            PluginDirectory = Path.GetDirectoryName(pluginPath) ?? AppDomain.CurrentDomain.BaseDirectory;

            log.LogInfo($"Configuring native DLL directory: {PluginDirectory}");

            if (!SetDllDirectory(PluginDirectory))
            {
                int error = Marshal.GetLastWin32Error();
                log.LogWarning($"SetDllDirectory returned false (Win32 Error: {error})");
            }
            else
            {
                log.LogInfo("SetDllDirectory configured successfully. Mod is fully self-contained in plugins folder.");
            }

            // Check and preload openxr_loader if present
            string openXrLoaderPath = Path.Combine(PluginDirectory, "openxr_loader.dll");
            if (File.Exists(openXrLoaderPath))
            {
                IntPtr handle = LoadLibrary(openXrLoaderPath);
                if (handle != IntPtr.Zero)
                {
                    log.LogInfo($"Successfully preloaded native openxr_loader.dll from {openXrLoaderPath}");
                }
                else
                {
                    int error = Marshal.GetLastWin32Error();
                    log.LogError($"Failed to preload openxr_loader.dll (Win32 Error: {error})");
                }
            }
            else
            {
                log.LogInfo("openxr_loader.dll not present in plugin folder yet.");
            }
        }
    }
}
