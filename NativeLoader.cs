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

        public static bool SetupDllDirectory(string pluginLocation, ManualLogSource log, out int win32Error)
        {
            string pluginDir = Path.GetDirectoryName(pluginLocation) ?? AppDomain.CurrentDomain.BaseDirectory;
            if (SetDllDirectory(pluginDir))
            {
                win32Error = 0;
                log.LogInfo($"Native DLL directory registered: {pluginDir}");
                return true;
            }

            win32Error = Marshal.GetLastWin32Error();
            log.LogWarning($"SetDllDirectory returned false (Win32 Error: {win32Error})");
            return false;
        }
    }
}
