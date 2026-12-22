using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace ThePlanetVRafter.Installer
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            if (e.Args != null && e.Args.Length >= 2 &&
                string.Equals(e.Args[0], "--cleanup-old", StringComparison.OrdinalIgnoreCase))
            {
                string oldPath = e.Args[1];
                Task.Run(() => TryDeleteOldExecutable(oldPath));
            }
        }

        private static void TryDeleteOldExecutable(string oldPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(oldPath))
                    return;

                string fullOld = Path.GetFullPath(oldPath);
                if (!fullOld.EndsWith(".old", StringComparison.OrdinalIgnoreCase))
                    return;

                string currentExe = InstallerUpdateService.GetCurrentExecutablePath();
                if (string.IsNullOrEmpty(currentExe))
                    return;

                string currentDir = Path.GetDirectoryName(Path.GetFullPath(currentExe));
                string oldDir = Path.GetDirectoryName(fullOld);
                if (!string.Equals(currentDir, oldDir, StringComparison.OrdinalIgnoreCase))
                    return;

                for (int i = 0; i < 20; i++)
                {
                    if (!File.Exists(fullOld))
                        return;

                    try
                    {
                        File.Delete(fullOld);
                        return;
                    }
                    catch
                    {
                        Thread.Sleep(250);
                    }
                }
            }
            catch { }
        }
    }
}