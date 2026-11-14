using System;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx.Logging;

namespace ThePlanetVRafter
{
    internal static class NativeLoader
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        public static void SetupDllDirectory(string pluginLocation, ManualLogSource log)
        {
            string pluginDir = Path.GetDirectoryName(pluginLocation) ?? AppDomain.CurrentDomain.BaseDirectory;
            if (SetDllDirectory(pluginDir))
            {
                log.LogInfo($"Native DLL directory registered: {pluginDir}");
            }
            else
            {
                int error = Marshal.GetLastWin32Error();
                log.LogWarning($"SetDllDirectory returned false (Win32 Error: {error})");
            }
        }
    }
}
