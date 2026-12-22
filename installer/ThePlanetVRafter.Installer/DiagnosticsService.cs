using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace ThePlanetVRafter.Installer
{
    public enum DiagnosticSeverity
    {
        Ok,
        Warning,
        Error
    }

    public sealed class DiagnosticCheck
    {
        public DiagnosticSeverity Severity { get; set; }
        public string Title { get; set; }
        public string Detail { get; set; }
    }

    public static class DiagnosticsService
    {
        public const string BugReportUrl = "https://github.com/GetTheNya/ThePlanetVRafter/issues/new?template=bug_report.yml";
        public const string FeatureRequestUrl = "https://github.com/GetTheNya/ThePlanetVRafter/issues/new?template=feature_request.yml";

        private const string DataFolderName = "Planet Crafter_Data";
        private const string ModPluginFolder = @"BepInEx\plugins\ThePlanetVRafter";
        private const string InstallRecordFileName = ".tpvr_install.json";
        private const int MaxLogBytes = 5 * 1024 * 1024;

        private static readonly string[] RootOrManagedForbiddenDlls =
        {
            "ThePlanetVRafter.dll",
            "BepInEx.dll",
            "BepInEx.Preloader.dll",
            "0Harmony.dll",
            "0Harmony20.dll",
            "UnityOpenXR.dll",
            "openxr_loader.dll"
        };

        private static readonly string[] ModXrManagedDlls =
        {
            "Unity.XR.CoreUtils.dll",
            "Unity.XR.Management.dll",
            "Unity.XR.OpenXR.dll",
            "Unity.XR.OpenXR.Features.MetaQuestSupport.dll",
            "Unity.XR.OpenXR.Features.OculusQuestSupport.dll",
            "UnityEngine.SpatialTracking.dll"
        };

        private static readonly string[] ModBundles =
        {
            "theplanetvrafter_shaders",
            "theplanetvrafter_controllers"
        };

        public static IReadOnlyList<DiagnosticCheck> RunChecks(string gameDir)
        {
            var checks = new List<DiagnosticCheck>();

            // 1. Running game process
            bool gameRunning = IsProcessRunning("Planet Crafter");
            checks.Add(gameRunning
                ? new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Warning,
                    Title = "Game process is running",
                    Detail = "Close Planet Crafter before installing, updating, or uninstalling."
                }
                : new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Ok,
                    Title = "Game is closed",
                    Detail = "Planet Crafter is not running."
                });

            // 2. OpenXR runtime & active process
            string runtimeJson = GetActiveOpenXrRuntimeJson();
            if (string.IsNullOrWhiteSpace(runtimeJson))
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Error,
                    Title = "OpenXR runtime not configured",
                    Detail = "Set active OpenXR runtime in SteamVR, Virtual Desktop (VDXR), or Meta Horizon Link."
                });
            }
            else if (!File.Exists(runtimeJson))
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Error,
                    Title = "OpenXR runtime JSON missing",
                    Detail = $"Configured file not found: {Path.GetFileName(runtimeJson)}"
                });
            }
            else
            {
                var rt = InspectRuntimeProcess(runtimeJson);
                checks.Add(new DiagnosticCheck
                {
                    Severity = rt.running ? DiagnosticSeverity.Ok : DiagnosticSeverity.Warning,
                    Title = $"OpenXR runtime: {rt.name}",
                    Detail = rt.running
                        ? "Runtime is active and running."
                        : $"{rt.hint} (not currently running — start it before launching VR)."
                });
            }

            if (!InstallerService.IsValidGameFolder(gameDir))
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Error,
                    Title = "Game folder not found",
                    Detail = "Select a valid Planet Crafter folder on the Install & Play tab."
                });
                return checks;
            }

            // 3. Steam running check (if Steam install)
            if (gameDir.IndexOf(@"\steamapps\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                bool steamRunning = IsProcessRunning("steam");
                checks.Add(steamRunning
                    ? new DiagnosticCheck
                    {
                        Severity = DiagnosticSeverity.Ok,
                        Title = "Steam is running",
                        Detail = "Ready to launch the Steam version with -vr."
                    }
                    : new DiagnosticCheck
                    {
                        Severity = DiagnosticSeverity.Warning,
                        Title = "Steam is not running",
                        Detail = "Launching directly without Steam running can trigger a Steam restart and drop the -vr flag."
                    });
            }

            // 4. Write permission & risky paths
            CheckFolderEnvironment(gameDir, checks);

            // 5. Duplicate / misplaced files
            CheckDuplicates(gameDir, checks);

            // 6. BepInEx HideManagerGameObject
            CheckBepInExConfig(gameDir, checks);

            // 7. Install & boot.config summary
            InstallStatus status = InstallerService.InspectStatus(gameDir);
            if (!string.IsNullOrEmpty(status.BootConfigProblem))
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Error,
                    Title = "boot.config issue",
                    Detail = status.BootConfigProblem
                });
            }
            else if (status.ModCorrupted)
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Error,
                    Title = "Corrupted mod files",
                    Detail = status.ModIssueSummary
                });
            }
            else if (status.ModHealthy && status.ModHashMismatch)
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Warning,
                    Title = "Mod DLL modified (SHA256 mismatch)",
                    Detail = "ThePlanetVRafter.dll differs from the installed archive (replaced or corrupted). Click Update / Repair on Install & Play to restore."
                });
            }
            else if (status.ModHealthy)
            {
                string ver = string.IsNullOrEmpty(status.ModVersion) ? "" : $" v{status.ModVersion}";
                string ch = string.IsNullOrEmpty(status.InstalledChannel) ? "" : $" ({status.InstalledChannel})";
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Ok,
                    Title = "Mod files & boot.config",
                    Detail = $"All required files present{ver}{ch}."
                });
            }
            else if (status.ModPartiallyInstalled)
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Warning,
                    Title = "Mod files incomplete",
                    Detail = status.ModIssueSummary
                });
            }

            return checks;
        }

        private static void CheckFolderEnvironment(string gameDir, List<DiagnosticCheck> checks)
        {
            if (gameDir.IndexOf(@"\OneDrive\", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Warning,
                    Title = "OneDrive folder detected",
                    Detail = "Cloud sync inside OneDrive can lock or overwrite game/mod files. Moving the game outside OneDrive is recommended."
                });
            }

            bool hasNonAscii = gameDir.Any(c => c > 127);
            if (hasNonAscii)
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Warning,
                    Title = "Non-ASCII characters in path",
                    Detail = "Some native loaders can struggle with non-ASCII folder names. Move the game to an ASCII path if VR fails to initialize."
                });
            }

            string writeErr = TestWriteAccess(gameDir);
            if (writeErr == null)
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Ok,
                    Title = "Folder permissions",
                    Detail = "Write access to the game folder is OK."
                });
            }
            else
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Error,
                    Title = "No write access to game folder",
                    Detail = $"Cannot write files ({writeErr}). Run as Administrator or move the Steam library out of Program Files."
                });
            }
        }

        private static void CheckDuplicates(string gameDir, List<DiagnosticCheck> checks)
        {
            string allowedPluginDir = Path.GetFullPath(Path.Combine(gameDir, ModPluginFolder))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            var errors = new List<string>();
            var warnings = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void RecordIssue(string fullPath, bool isError)
            {
                if (!seen.Add(fullPath))
                    return;
                string rel = ToRelativePath(gameDir, fullPath);
                if (isError)
                    errors.Add(rel);
                else
                    warnings.Add(rel);
            }

            // 1. Game root & Planet Crafter_Data\Managed (top-level only)
            foreach (string dir in new[] { gameDir, Path.Combine(gameDir, DataFolderName, "Managed") })
            {
                if (!Directory.Exists(dir))
                    continue;

                try
                {
                    foreach (string file in Directory.GetFiles(dir, "*", SearchOption.TopDirectoryOnly))
                    {
                        string name = Path.GetFileName(file);
                        if (RootOrManagedForbiddenDlls.Any(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase)))
                            RecordIssue(file, isError: true);
                    }
                }
                catch { }
            }

            // 2. BepInEx root & core (top-level only)
            foreach (string dir in new[] { Path.Combine(gameDir, "BepInEx"), Path.Combine(gameDir, @"BepInEx\core") })
            {
                ScanBepInExFolder(dir, SearchOption.TopDirectoryOnly, allowedPluginDir, RecordIssue);
            }

            // 3. BepInEx patchers & plugins (recursive, skipping BepInEx\plugins\ThePlanetVRafter)
            ScanBepInExFolder(Path.Combine(gameDir, @"BepInEx\patchers"), SearchOption.AllDirectories, allowedPluginDir, RecordIssue);
            ScanBepInExFolder(Path.Combine(gameDir, @"BepInEx\plugins"), SearchOption.AllDirectories, allowedPluginDir, RecordIssue);

            if (errors.Count == 0 && warnings.Count == 0)
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Ok,
                    Title = "No duplicate or misplaced mod files",
                    Detail = "Checked game root, BepInEx, plugins, patchers, and Managed."
                });
                return;
            }

            if (errors.Count > 0)
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Error,
                    Title = $"Conflicting mod DLLs found ({errors.Count})",
                    Detail = FormatPathPreview(errors)
                });
            }

            if (warnings.Count > 0)
            {
                checks.Add(new DiagnosticCheck
                {
                    Severity = DiagnosticSeverity.Warning,
                    Title = $"Extra/duplicate XR or bundle files ({warnings.Count})",
                    Detail = FormatPathPreview(warnings)
                });
            }
        }

        private static void ScanBepInExFolder(
            string dir,
            SearchOption option,
            string allowedPluginDir,
            Action<string, bool> onIssue)
        {
            if (!Directory.Exists(dir))
                return;

            try
            {
                foreach (string file in Directory.GetFiles(dir, "*", option))
                {
                    string full = Path.GetFullPath(file);
                    if (full.StartsWith(allowedPluginDir, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string name = Path.GetFileName(full);
                    if (string.Equals(name, "ThePlanetVRafter.dll", StringComparison.OrdinalIgnoreCase))
                    {
                        onIssue(full, true);
                    }
                    else if (ModBundles.Any(b => string.Equals(b, name, StringComparison.OrdinalIgnoreCase)) ||
                             ModXrManagedDlls.Any(d => string.Equals(d, name, StringComparison.OrdinalIgnoreCase)))
                    {
                        onIssue(full, false);
                    }
                }
            }
            catch { }
        }

        private static void CheckBepInExConfig(string gameDir, List<DiagnosticCheck> checks)
        {
            string cfgPath = Path.Combine(gameDir, @"BepInEx\config\BepInEx.cfg");
            if (!File.Exists(cfgPath))
                return;

            try
            {
                bool? hideManager = TryReadIniBool(cfgPath, "Chainloader", "HideManagerGameObject");
                if (hideManager == false)
                {
                    checks.Add(new DiagnosticCheck
                    {
                        Severity = DiagnosticSeverity.Warning,
                        Title = "BepInEx HideManagerGameObject is false",
                        Detail = "Setting HideManagerGameObject = true in BepInEx\\config\\BepInEx.cfg is recommended on Unity 6."
                    });
                }
                else if (hideManager == true)
                {
                    checks.Add(new DiagnosticCheck
                    {
                        Severity = DiagnosticSeverity.Ok,
                        Title = "BepInEx Chainloader config",
                        Detail = "HideManagerGameObject = true."
                    });
                }
            }
            catch { }
        }

        public static string OpenLogsFolder(string gameDir)
        {
            if (!InstallerService.IsValidGameFolder(gameDir))
                return "Select a valid game folder first.";

            string logPath = Path.Combine(gameDir, @"BepInEx\LogOutput.log");
            string bepDir = Path.Combine(gameDir, "BepInEx");

            try
            {
                if (File.Exists(logPath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"/select,\"{logPath}\"",
                        UseShellExecute = true
                    });
                    return "Opened BepInEx folder (selected LogOutput.log).";
                }

                if (Directory.Exists(bepDir))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = bepDir,
                        UseShellExecute = true
                    });
                    return "Opened BepInEx folder (LogOutput.log not generated yet).";
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = gameDir,
                    UseShellExecute = true
                });
                return "BepInEx folder not found yet — opened game folder.";
            }
            catch (Exception ex)
            {
                return "Could not open folder: " + ex.Message;
            }
        }

        public static async Task ExportDiagnosticsZipAsync(string gameDir, string outputZipPath)
        {
            await Task.Run(() =>
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string userName = Environment.UserName;
                string tempZip = outputZipPath + ".tmp";

                try
                {
                    if (File.Exists(tempZip))
                        File.Delete(tempZip);

                    using (var fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
                    {
                        var report = new StringBuilder();
                        report.AppendLine("=== The Planet VRafter Diagnostics Report ===");
                        report.AppendLine($"Generated (UTC): {DateTime.UtcNow:o}");
                        report.AppendLine($"Installer Version: {GetInstallerVersion()}");
                        report.AppendLine($"OS: {GetFriendlyOsVersion()} ({(Environment.Is64BitOperatingSystem ? "x64" : "x86")})");
                        report.AppendLine($"Game Folder: {RedactSensitiveText(gameDir, userProfile, userName)}");

                        InstallStatus status = InstallerService.InspectStatus(gameDir);
                        report.AppendLine($"Game Found: {status.GameFound}");
                        report.AppendLine($"Game Version: {status.GameVersion ?? "unknown"}");
                        report.AppendLine($"BepInEx Installed: {status.BepInExInstalled}");
                        report.AppendLine($"Mod Healthy: {status.ModHealthy}");
                        report.AppendLine($"Mod Partially Installed: {status.ModPartiallyInstalled}");
                        report.AppendLine($"Mod Version: {status.ModVersion ?? "not installed"}");
                        report.AppendLine($"Installed Tag: {status.InstalledTag ?? "unknown"}");
                        report.AppendLine($"Installed Channel: {status.InstalledChannel ?? "unknown"}");
                        report.AppendLine($"Installed From Local ZIP: {status.InstalledFromLocal}");
                        report.AppendLine($"Installed Asset Name: {status.InstalledAssetName ?? "unknown"}");

                        string runtimeJson = GetActiveOpenXrRuntimeJson();
                        report.AppendLine($"OpenXR ActiveRuntime: {RedactSensitiveText(runtimeJson ?? "(none)", userProfile, userName)}");
                        report.AppendLine($"OpenXR Summary: {status.OpenXrSummary}");
                        report.AppendLine();

                        report.AppendLine("=== Environment Checks ===");
                        foreach (DiagnosticCheck check in RunChecks(gameDir))
                        {
                            report.AppendLine($"[{check.Severity.ToString().ToUpperInvariant()}] {check.Title}: {RedactSensitiveText(check.Detail, userProfile, userName)}");
                        }
                        report.AppendLine();

                        // Add install record JSON if present
                        string recordPath = Path.Combine(gameDir, ModPluginFolder, InstallRecordFileName);
                        AddFileToArchive(archive, "install_record.json", recordPath, MaxLogBytes, userProfile, userName, report);

                        // List BepInEx plugins & patchers
                        AppendDirectoryListing(report, "BepInEx/plugins", Path.Combine(gameDir, @"BepInEx\plugins"));
                        AppendDirectoryListing(report, "BepInEx/patchers", Path.Combine(gameDir, @"BepInEx\patchers"));

                        // Add key logs & config files
                        string dataPath = Path.Combine(gameDir, DataFolderName);
                        AddFileToArchive(archive, "LogOutput.log", Path.Combine(gameDir, @"BepInEx\LogOutput.log"), MaxLogBytes, userProfile, userName, report);
                        AddFileToArchive(archive, "LogOutput.log.1", Path.Combine(gameDir, @"BepInEx\LogOutput.log.1"), MaxLogBytes, userProfile, userName, report);
                        AddFileToArchive(archive, "BepInEx.cfg", Path.Combine(gameDir, @"BepInEx\config\BepInEx.cfg"), MaxLogBytes, userProfile, userName, report);
                        AddFileToArchive(archive, "boot.config", Path.Combine(dataPath, "boot.config"), MaxLogBytes, userProfile, userName, report);
                        AddFileToArchive(archive, "boot.config.vr_backup", Path.Combine(dataPath, "boot.config.vr_backup"), MaxLogBytes, userProfile, userName, report);
                        AddFileToArchive(archive, "UnitySubsystemsManifest.json", Path.Combine(dataPath, @"UnitySubsystems\UnityOpenXR\UnitySubsystemsManifest.json"), MaxLogBytes, userProfile, userName, report);

                        string playerLog = Path.Combine(
                            userProfile,
                            "AppData", "LocalLow", "MijuGames", "Planet Crafter", "Player.log");
                        AddFileToArchive(archive, "Player.log", playerLog, MaxLogBytes, userProfile, userName, report);

                        // Add report last so any file read warnings are included
                        AddTextEntry(archive, "diagnostics_report.txt", report.ToString());
                    }

                    if (File.Exists(outputZipPath))
                        File.Delete(outputZipPath);
                    File.Move(tempZip, outputZipPath);
                }
                catch
                {
                    try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                    throw;
                }
            }).ConfigureAwait(false);
        }

        public static void OpenUrl(string url)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }

        public static void RevealFileInExplorer(string filePath)
        {
            try
            {
                if (File.Exists(filePath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"/select,\"{filePath}\"",
                        UseShellExecute = true
                    });
                }
            }
            catch { }
        }

        private static void AddFileToArchive(
            ZipArchive archive,
            string entryName,
            string sourcePath,
            int maxBytes,
            string userProfile,
            string userName,
            StringBuilder report)
        {
            if (!File.Exists(sourcePath))
                return;

            try
            {
                string raw = ReadTextFileSharedCapped(sourcePath, maxBytes);
                string redacted = RedactSensitiveText(raw, userProfile, userName);
                AddTextEntry(archive, entryName, redacted);
            }
            catch (Exception ex)
            {
                report.AppendLine($"[WARNING] Could not include {entryName}: {ex.Message}");
            }
        }

        private static void AddTextEntry(ZipArchive archive, string entryName, string content)
        {
            ZipArchiveEntry entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using (Stream s = entry.Open())
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(content ?? "");
                s.Write(bytes, 0, bytes.Length);
            }
        }

        private static string ReadTextFileSharedCapped(string path, int maxBytes)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bool truncated = fs.Length > maxBytes;
                if (truncated)
                    fs.Seek(-maxBytes, SeekOrigin.End);

                int toRead = (int)(fs.Length - fs.Position);
                byte[] buffer = new byte[toRead];
                int offset = 0;
                while (offset < toRead)
                {
                    int read = fs.Read(buffer, offset, toRead - offset);
                    if (read <= 0)
                        break;
                    offset += read;
                }

                string text = Encoding.UTF8.GetString(buffer, 0, offset);
                return truncated
                    ? $"... [truncated to last {maxBytes / (1024 * 1024)} MB] ...\r\n{text}"
                    : text;
            }
        }

        private static string RedactSensitiveText(string text, string userProfile, string userName)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            string result = text;
            if (!string.IsNullOrWhiteSpace(userProfile))
            {
                string normBack = userProfile.TrimEnd('\\', '/');
                string normFwd = normBack.Replace('\\', '/');
                result = ReplaceIgnoreCase(result, normBack, "<USERPROFILE>");
                result = ReplaceIgnoreCase(result, normFwd, "<USERPROFILE>");
            }

            if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 3)
            {
                string pattern = $@"(?<=[\\/]){Regex.Escape(userName)}(?=[\\/]|$)";
                result = Regex.Replace(result, pattern, "<USER>", RegexOptions.IgnoreCase);
            }

            return result;
        }

        private static string ReplaceIgnoreCase(string input, string search, string replacement)
        {
            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(search))
                return input;
            return Regex.Replace(input, Regex.Escape(search), replacement.Replace("$", "$$"), RegexOptions.IgnoreCase);
        }

        private static void AppendDirectoryListing(StringBuilder report, string title, string rootDir)
        {
            report.AppendLine($"=== {title} ===");
            if (!Directory.Exists(rootDir))
            {
                report.AppendLine("(folder not found)");
                report.AppendLine();
                return;
            }

            try
            {
                string[] files = Directory.GetFiles(rootDir, "*", SearchOption.AllDirectories)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                if (files.Length == 0)
                {
                    report.AppendLine("(empty)");
                }
                else
                {
                    foreach (string file in files)
                    {
                        var fi = new FileInfo(file);
                        string rel = ToRelativePath(rootDir, file);
                        report.AppendLine($"  {rel}  ({fi.Length:N0} bytes)");
                    }
                }
            }
            catch (Exception ex)
            {
                report.AppendLine($"(error reading directory: {ex.Message})");
            }
            report.AppendLine();
        }

        private static string GetActiveOpenXrRuntimeJson()
        {
            string env = Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
            if (!string.IsNullOrWhiteSpace(env))
                return env;

            try
            {
                using (var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                    .OpenSubKey(@"SOFTWARE\Khronos\OpenXR\1"))
                {
                    return key?.GetValue("ActiveRuntime") as string;
                }
            }
            catch
            {
                return null;
            }
        }

        private static (string name, bool running, string hint) InspectRuntimeProcess(string runtimeJson)
        {
            string lower = runtimeJson.ToLowerInvariant();
            if (lower.Contains("steamxr") || lower.Contains("steamvr"))
                return ("SteamVR", IsProcessRunning("vrserver"), "vrserver.exe");
            if (lower.Contains("virtualdesktop") || lower.Contains("vdxr"))
                return ("Virtual Desktop (VDXR)", IsProcessRunning("VirtualDesktop.Streamer"), "VirtualDesktop.Streamer.exe");
            if (lower.Contains("oculus") || lower.Contains("meta"))
                return ("Meta Horizon Link", IsProcessRunning("OVRServer_x64"), "OVRServer_x64.exe");

            return (Path.GetFileNameWithoutExtension(runtimeJson), true, "Custom OpenXR runtime configured");
        }

        private static string GetInstallerVersion()
        {
            Version v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "unknown";
        }

        private static string GetFriendlyOsVersion()
        {
            try
            {
                using (var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                    .OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string product = key?.GetValue("ProductName") as string;
                    string display = key?.GetValue("DisplayVersion") as string;
                    string build = key?.GetValue("CurrentBuild") as string;
                    if (!string.IsNullOrEmpty(product))
                        return $"{product} {display} (build {build})".Trim();
                }
            }
            catch { }

            return Environment.OSVersion.VersionString;
        }

        private static bool? TryReadIniBool(string path, string targetSection, string targetKey)
        {
            string currentSection = "";
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                    continue;

                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    currentSection = line.Substring(1, line.Length - 2).Trim();
                    continue;
                }

                if (!string.Equals(currentSection, targetSection, StringComparison.OrdinalIgnoreCase))
                    continue;

                int eq = line.IndexOf('=');
                if (eq <= 0)
                    continue;

                string key = line.Substring(0, eq).Trim();
                if (!string.Equals(key, targetKey, StringComparison.OrdinalIgnoreCase))
                    continue;

                string val = line.Substring(eq + 1).Trim();
                if (bool.TryParse(val, out bool parsed))
                    return parsed;
            }
            return null;
        }

        private static string TestWriteAccess(string dir)
        {
            string probe = Path.Combine(dir, ".tpvr_write_probe_" + Guid.NewGuid().ToString("N"));
            try
            {
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return null;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(probe)) File.Delete(probe); } catch { }
                return ex.Message;
            }
        }

        private static bool IsProcessRunning(string processName)
        {
            try
            {
                Process[] procs = Process.GetProcessesByName(processName);
                try
                {
                    return procs.Length > 0;
                }
                finally
                {
                    foreach (Process p in procs)
                        p.Dispose();
                }
            }
            catch
            {
                return false;
            }
        }

        private static string ToRelativePath(string rootDir, string fullPath)
        {
            string root = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(fullPath);
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return full.Substring(root.Length);
            return full;
        }

        private static string FormatPathPreview(List<string> paths)
        {
            const int maxShow = 4;
            if (paths.Count <= maxShow)
                return string.Join(", ", paths);
            return string.Join(", ", paths.Take(maxShow)) + $" (+{paths.Count - maxShow} more)";
        }
    }
}