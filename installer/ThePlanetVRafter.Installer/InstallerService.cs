using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Microsoft.Win32;

namespace ThePlanetVRafter.Installer
{
    [DataContract]
    internal sealed class GitHubRelease
    {
        [DataMember(Name = "tag_name")]
        public string TagName { get; set; }

        [DataMember(Name = "draft")]
        public bool Draft { get; set; }

        [DataMember(Name = "prerelease")]
        public bool Prerelease { get; set; }

        [DataMember(Name = "assets")]
        public GitHubAsset[] Assets { get; set; }
    }

    [DataContract]
    internal sealed class GitHubAsset
    {
        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "browser_download_url")]
        public string BrowserDownloadUrl { get; set; }
    }

    public sealed class InstallStatus
    {
        public bool GameFound { get; set; }
        public bool BepInExInstalled { get; set; }
        public bool ModHealthy { get; set; }
        public bool ModPartiallyInstalled { get; set; }
        public string ModVersion { get; set; }
        public string ModIssueSummary { get; set; }
        public bool OpenXrOk { get; set; }
        public string OpenXrSummary { get; set; }
        public string BootConfigProblem { get; set; }
    }

    public static class InstallerService
    {
        private const string SteamAppId = "1284190";
        private const string GameExeName = "Planet Crafter.exe";
        private const string DataFolderName = "Planet Crafter_Data";
        private const string ModPluginFolder = @"BepInEx\plugins\ThePlanetVRafter";
        private const string BootBackupFileName = "boot.config.vr_backup";
        private const string ShortcutFileName = "Planet Crafter VR.lnk";

        private const string ModLatestReleaseApi = "https://api.github.com/repos/GetTheNya/ThePlanetVRafter/releases/latest";
        private const string BepInExReleasesApi = "https://api.github.com/repos/BepInEx/BepInEx/releases?per_page=15";

        private static readonly string[] CriticalManagedDlls =
        {
            "ThePlanetVRafter.dll",
            "Unity.XR.CoreUtils.dll",
            "Unity.XR.Management.dll",
            "Unity.XR.OpenXR.dll",
            "UnityEngine.SpatialTracking.dll"
        };

        private static readonly string[] RequiredBundles =
        {
            "theplanetvrafter_shaders",
            "theplanetvrafter_controllers"
        };

        private static readonly string[] ModXrKeys =
        {
            "xr-meta-enabled",
            "xrsdk-pre-init-library",
            "xr-request-additional-vulkan-graphics-queue",
            "xr-use-vulkan-offscreen-swapchain-no-main-display-buffer"
        };

        private static readonly HttpClient Http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ThePlanetVRafter-Installer/1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        public static string TryDetectGameFolder()
        {
            string steamPath = TryGetSteamPath();
            if (string.IsNullOrEmpty(steamPath))
                return null;

            var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steamPath };
            string vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdfPath))
            {
                try
                {
                    string vdf = File.ReadAllText(vdfPath);
                    foreach (Match m in Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase))
                    {
                        string path = m.Groups[1].Value.Replace(@"\\", @"\");
                        if (Directory.Exists(path))
                            libraries.Add(path);
                    }
                }
                catch { }
            }

            foreach (string lib in libraries)
            {
                string manifest = Path.Combine(lib, "steamapps", $"appmanifest_{SteamAppId}.acf");
                if (File.Exists(manifest))
                {
                    try
                    {
                        string acf = File.ReadAllText(manifest);
                        Match dirMatch = Regex.Match(acf, "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
                        if (dirMatch.Success)
                        {
                            string candidate = Path.Combine(lib, "steamapps", "common", dirMatch.Groups[1].Value);
                            if (IsValidGameFolder(candidate))
                                return candidate;
                        }
                    }
                    catch { }
                }

                string fallback = Path.Combine(lib, "steamapps", "common", "The Planet Crafter");
                if (IsValidGameFolder(fallback))
                    return fallback;
            }

            return null;
        }

        private static string TryGetSteamPath()
        {
            string[] keys =
            {
                @"SOFTWARE\WOW6432Node\Valve\Steam",
                @"SOFTWARE\Valve\Steam"
            };

            foreach (string keyPath in keys)
            {
                try
                {
                    using (var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64).OpenSubKey(keyPath))
                    {
                        string val = key?.GetValue("InstallPath") as string;
                        if (!string.IsNullOrEmpty(val) && Directory.Exists(val))
                            return val;
                    }
                }
                catch { }
            }

            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    string val = key?.GetValue("SteamPath") as string;
                    if (!string.IsNullOrEmpty(val))
                    {
                        val = val.Replace('/', '\\');
                        if (Directory.Exists(val))
                            return val;
                    }
                }
            }
            catch { }

            return null;
        }

        public static bool IsValidGameFolder(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return false;

            return File.Exists(Path.Combine(dir, GameExeName))
                && Directory.Exists(Path.Combine(dir, DataFolderName));
        }

        public static InstallStatus InspectStatus(string gameDir)
        {
            var status = new InstallStatus();

            var oxr = CheckOpenXrRuntime();
            status.OpenXrOk = oxr.ok;
            status.OpenXrSummary = oxr.summary;

            if (!IsValidGameFolder(gameDir))
                return status;

            status.GameFound = true;
            string dataPath = Path.Combine(gameDir, DataFolderName);
            string pluginDir = Path.Combine(gameDir, ModPluginFolder);

            status.BepInExInstalled =
                FileNonEmpty(Path.Combine(gameDir, "winhttp.dll")) &&
                FileNonEmpty(Path.Combine(gameDir, @"BepInEx\core\BepInEx.dll"));

            string mainDll = Path.Combine(pluginDir, "ThePlanetVRafter.dll");
            if (FileNonEmpty(mainDll))
            {
                try
                {
                    var fvi = FileVersionInfo.GetVersionInfo(mainDll);
                    string v = !string.IsNullOrWhiteSpace(fvi.ProductVersion) ? fvi.ProductVersion : fvi.FileVersion;
                    status.ModVersion = string.IsNullOrWhiteSpace(v) ? null : v.Split('+')[0].Trim();
                }
                catch { }
            }

            var missing = new List<string>();
            foreach (string dll in CriticalManagedDlls)
            {
                if (!FileNonEmpty(Path.Combine(pluginDir, dll)))
                    missing.Add(dll);
            }
            foreach (string bundle in RequiredBundles)
            {
                if (!FileNonEmpty(Path.Combine(pluginDir, bundle)))
                    missing.Add(bundle);
            }
            if (!FileNonEmpty(Path.Combine(dataPath, @"Plugins\openxr_loader.dll")))
                missing.Add("openxr_loader.dll");
            if (!FileNonEmpty(Path.Combine(dataPath, @"Plugins\UnityOpenXR.dll")))
                missing.Add("UnityOpenXR.dll");
            if (!FileNonEmpty(Path.Combine(dataPath, @"UnitySubsystems\UnityOpenXR\UnitySubsystemsManifest.json")))
                missing.Add("UnitySubsystemsManifest.json");

            int totalExpected = CriticalManagedDlls.Length + RequiredBundles.Length + 3;
            if (missing.Count == 0)
            {
                status.ModHealthy = true;
            }
            else if (missing.Count < totalExpected)
            {
                status.ModPartiallyInstalled = true;
                status.ModIssueSummary = $"Incomplete install ({missing.Count} file(s) missing) — click Update / Repair";
            }

            // Only surface boot.config issues if the mod is installed or boot.config itself is missing/broken
            string bootPath = Path.Combine(dataPath, "boot.config");
            if (!File.Exists(bootPath))
            {
                status.BootConfigProblem = "Planet Crafter_Data\\boot.config is missing. Verify game files in Steam, then click Install / Update.";
            }
            else if (status.ModHealthy || status.ModPartiallyInstalled)
            {
                string bootIssue = ValidateVrBootConfig(bootPath);
                if (!string.IsNullOrEmpty(bootIssue))
                {
                    status.BootConfigProblem = bootIssue;
                    if (status.ModHealthy)
                    {
                        status.ModHealthy = false;
                        status.ModPartiallyInstalled = true;
                        status.ModIssueSummary = "Needs repair (click Update / Repair)";
                    }
                }
            }

            return status;
        }

        private static string ValidateVrBootConfig(string bootPath)
        {
            try
            {
                var map = ParseBootConfig(File.ReadAllLines(bootPath));
                if (!map.TryGetValue("xrsdk-pre-init-library", out string xrLib))
                    return "boot.config is missing the VR entry (a Steam update or file check may have reset it). Click Update / Repair.";
                if (!string.Equals(xrLib, "UnityOpenXR", StringComparison.OrdinalIgnoreCase))
                    return $"boot.config has an unexpected xrsdk-pre-init-library value ('{xrLib}'). Click Update / Repair.";
                return null;
            }
            catch (Exception ex)
            {
                return $"Could not read boot.config: {ex.Message}";
            }
        }

        private static (bool ok, string summary) CheckOpenXrRuntime()
        {
            string runtimeJson = Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
            if (string.IsNullOrWhiteSpace(runtimeJson))
            {
                try
                {
                    using (var key = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)
                        .OpenSubKey(@"SOFTWARE\Khronos\OpenXR\1"))
                    {
                        runtimeJson = key?.GetValue("ActiveRuntime") as string;
                    }
                }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(runtimeJson))
                return (false, "Not configured — set active OpenXR in SteamVR / VDXR / Meta Link");

            if (!File.Exists(runtimeJson))
                return (false, $"Missing JSON: {Path.GetFileName(runtimeJson)}");

            string lower = runtimeJson.ToLowerInvariant();
            string friendly =
                lower.Contains("steamxr") || lower.Contains("steamvr") ? "SteamVR" :
                lower.Contains("virtualdesktop") || lower.Contains("vdxr") ? "Virtual Desktop (VDXR)" :
                lower.Contains("oculus") || lower.Contains("meta") ? "Meta Horizon Link" :
                Path.GetFileNameWithoutExtension(runtimeJson);

            return (true, $"{friendly} (active)");
        }

        private static void InstallModZipSafe(byte[] modZip, string gameDir)
        {
            // Stage on the same volume as the game so Directory.Move is atomic
            string stageDir = Path.Combine(gameDir, ".tpvr_stage_" + Guid.NewGuid().ToString("N"));
            string pluginDir = Path.Combine(gameDir, ModPluginFolder);
            string pluginBackupDir = pluginDir + ".old_tmp";

            try
            {
                Directory.CreateDirectory(stageDir);
                ExtractZipSafe(modZip, stageDir, skipBootConfig: true);

                string stagedPluginDir = Path.Combine(stageDir, ModPluginFolder);
                if (!FileNonEmpty(Path.Combine(stagedPluginDir, "ThePlanetVRafter.dll")))
                {
                    throw new InvalidOperationException(
                        "Archive does not contain BepInEx\\plugins\\ThePlanetVRafter\\ThePlanetVRafter.dll. Existing install was left untouched.");
                }

                DeleteDirIfExists(pluginBackupDir);

                bool hadOldPlugin = Directory.Exists(pluginDir);
                if (hadOldPlugin)
                    Directory.Move(pluginDir, pluginBackupDir);

                try
                {
                    string pluginParent = Path.GetDirectoryName(pluginDir);
                    if (!string.IsNullOrEmpty(pluginParent))
                        Directory.CreateDirectory(pluginParent);

                    Directory.Move(stagedPluginDir, pluginDir);

                    // Copy remaining files (Plugins/, UnitySubsystems/, etc.)
                    string expectedBootPath = Path.GetFullPath(Path.Combine(gameDir, DataFolderName, "boot.config"));
                    CopyDirectoryRecursive(stageDir, gameDir, expectedBootPath);
                }
                catch
                {
                    if (hadOldPlugin && Directory.Exists(pluginBackupDir))
                    {
                        DeleteDirIfExists(pluginDir);
                        Directory.Move(pluginBackupDir, pluginDir);
                    }
                    throw;
                }
                finally
                {
                    DeleteDirIfExists(pluginBackupDir);
                }
            }
            finally
            {
                DeleteDirIfExists(stageDir);
            }
        }

        private static void CopyDirectoryRecursive(string sourceDir, string targetDir, string skipTargetFullPath)
        {
            foreach (string srcFile in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                string relative = srcFile.Substring(sourceDir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string dstFile = Path.Combine(targetDir, relative);
                string fullDst = Path.GetFullPath(dstFile);

                if (!string.IsNullOrEmpty(skipTargetFullPath) &&
                    string.Equals(fullDst, skipTargetFullPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string parent = Path.GetDirectoryName(fullDst);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);

                File.Copy(srcFile, fullDst, true);
            }
        }

        public static async Task InstallOrUpdateAsync(
            string gameDir,
            bool createShortcut,
            IProgress<string> status,
            IProgress<double> progress)
        {
            if (!IsValidGameFolder(gameDir))
                throw new InvalidOperationException("Selected folder does not contain Planet Crafter.exe and Planet Crafter_Data.");

            EnsureGameNotRunning();

            string dataPath = Path.Combine(gameDir, DataFolderName);
            string bootPath = Path.Combine(dataPath, "boot.config");
            if (!File.Exists(bootPath))
                throw new InvalidOperationException("Planet Crafter_Data\\boot.config is missing. Verify game files in Steam first.");

            // 1. BepInEx 5 if missing
            bool hasBepInEx =
                FileNonEmpty(Path.Combine(gameDir, "winhttp.dll")) &&
                FileNonEmpty(Path.Combine(gameDir, @"BepInEx\core\BepInEx.dll"));

            if (!hasBepInEx)
            {
                status.Report("Finding latest BepInEx 5 (win_x64) release...");
                progress.Report(5);
                var bepAsset = await FindLatestBepInExAssetAsync().ConfigureAwait(false);

                status.Report($"Downloading {bepAsset.name}...");
                byte[] bepZip = await DownloadBytesAsync(bepAsset.url, progress, 10, 40).ConfigureAwait(false);

                status.Report("Extracting BepInEx 5...");
                ExtractZipSafe(bepZip, gameDir, skipBootConfig: true);
                progress.Report(45);
            }
            else
            {
                progress.Report(45);
            }

            // 2. Latest The Planet VRafter release
            status.Report("Finding latest The Planet VRafter release...");
            var modAsset = await FindLatestModAssetAsync().ConfigureAwait(false);

            status.Report($"Downloading {modAsset.name}...");
            byte[] modZip = await DownloadBytesAsync(modAsset.url, progress, 50, 85).ConfigureAwait(false);

            status.Report("Verifying and extracting mod files...");
            InstallModZipSafe(modZip, gameDir);
            progress.Report(92);

            // 3. Patch boot.config cleanly (preserving the game's original build-guid)
            status.Report("Configuring game for OpenXR...");
            PatchBootConfig(dataPath);

            string shortcutWarning = null;
            if (createShortcut)
            {
                status.Report("Creating Desktop shortcut...");
                shortcutWarning = CreateDesktopShortcut(gameDir);
            }

            progress.Report(100);
            if (!string.IsNullOrEmpty(shortcutWarning))
                status.Report($"Installed {modAsset.tag}. Warning: {shortcutWarning}");
            else
                status.Report($"Done! Installed {modAsset.tag}. Ready to launch in VR.");
        }

        public static void Uninstall(string gameDir, bool removeBepInEx, IProgress<string> status)
        {
            if (!IsValidGameFolder(gameDir))
                throw new InvalidOperationException("Selected folder is not a valid The Planet Crafter directory.");

            EnsureGameNotRunning();

            string dataPath = Path.Combine(gameDir, DataFolderName);

            status.Report("Removing mod plugin folder...");
            DeleteDirIfExists(Path.Combine(gameDir, ModPluginFolder));

            status.Report("Removing OpenXR subsystem and native plugins...");
            DeleteDirIfExists(Path.Combine(dataPath, @"UnitySubsystems\UnityOpenXR"));
            string subsystemsDir = Path.Combine(dataPath, "UnitySubsystems");
            if (Directory.Exists(subsystemsDir) && Directory.GetFileSystemEntries(subsystemsDir).Length == 0)
                Directory.Delete(subsystemsDir);

            DeleteFileIfExists(Path.Combine(dataPath, @"Plugins\UnityOpenXR.dll"));
            DeleteFileIfExists(Path.Combine(dataPath, @"Plugins\openxr_loader.dll"));
            DeleteFileIfExists(Path.Combine(gameDir, "Run_PlanetCrafter_VR.bat"));
            DeleteFileIfExists(Path.Combine(gameDir, "Uninstall_ThePlanetVRafter.bat"));

            status.Report("Restoring boot.config for flatscreen mode...");
            RestoreBootConfig(dataPath);

            string shortcutPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutFileName);
            DeleteFileIfExists(shortcutPath);

            if (removeBepInEx)
            {
                status.Report("Removing BepInEx...");
                DeleteDirIfExists(Path.Combine(gameDir, "BepInEx"));
                DeleteFileIfExists(Path.Combine(gameDir, "winhttp.dll"));
                DeleteFileIfExists(Path.Combine(gameDir, "doorstop_config.ini"));
                DeleteFileIfExists(Path.Combine(gameDir, ".doorstop_version"));
                DeleteFileIfExists(Path.Combine(gameDir, "changelog.txt"));
            }

            status.Report("Uninstalled! The game is back to standard flatscreen mode.");
        }

        public static async Task<bool> LaunchVrAndWaitAsync(string gameDir, TimeSpan timeout)
        {
            string exe = Path.Combine(gameDir, GameExeName);
            if (!File.Exists(exe))
                throw new FileNotFoundException("Planet Crafter.exe not found.", exe);

            Process startedProc = Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "-vr",
                WorkingDirectory = gameDir,
                UseShellExecute = true
            });

            return await Task.Run(async () =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    TimeSpan? aliveSince = null;
                    TimeSpan? exitedAt = null;

                    while (sw.Elapsed < timeout)
                    {
                        bool anyWindowReady = false;
                        bool anyRunning = false;

                        foreach (Process p in Process.GetProcessesByName("Planet Crafter"))
                        {
                            try
                            {
                                if (!p.HasExited)
                                {
                                    anyRunning = true;
                                    if (p.MainWindowHandle != IntPtr.Zero)
                                        anyWindowReady = true;
                                }
                            }
                            catch { }
                            finally
                            {
                                p.Dispose();
                            }
                        }

                        if (anyWindowReady)
                            return true;

                        if (anyRunning)
                        {
                            exitedAt = null;
                            if (!aliveSince.HasValue)
                                aliveSince = sw.Elapsed;
                            // Even without a window handle yet, staying alive 3s confirms launch (e.g. BepInEx preloader)
                            if (sw.Elapsed - aliveSince.Value >= TimeSpan.FromSeconds(3))
                                return true;
                        }
                        else
                        {
                            aliveSince = null;
                            bool procExited = false;
                            if (startedProc != null)
                            {
                                try { procExited = startedProc.HasExited; } catch { }
                            }

                            if (procExited)
                            {
                                if (!exitedAt.HasValue)
                                    exitedAt = sw.Elapsed;
                                // Wait briefly in case Steam restarts the process
                                if (sw.Elapsed - exitedAt.Value >= TimeSpan.FromSeconds(3))
                                    return false;
                            }
                        }

                        await Task.Delay(250).ConfigureAwait(false);
                    }

                    return false;
                }
                finally
                {
                    startedProc?.Dispose();
                }
            }).ConfigureAwait(false);
        }

        private static void PatchBootConfig(string dataPath)
        {
            string bootPath = Path.Combine(dataPath, "boot.config");
            string backupPath = Path.Combine(dataPath, BootBackupFileName);

            string[] originalLines = File.ReadAllLines(bootPath);
            var existingMap = ParseBootConfig(originalLines);

            // Refresh clean backup whenever boot.config has no VR keys (e.g. after a Steam update)
            if (!existingMap.ContainsKey("xrsdk-pre-init-library"))
            {
                File.Copy(bootPath, backupPath, true);
            }

            var output = new List<string>();
            var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string line in originalLines)
            {
                string trimmed = line.Trim();
                int eq = trimmed.IndexOf('=');
                if (trimmed.Length == 0 || trimmed.StartsWith("#") || trimmed.StartsWith(";") || eq <= 0)
                {
                    output.Add(line);
                    continue;
                }

                string key = trimmed.Substring(0, eq).Trim();
                if (string.Equals(key, "gfx-enable-native-gfx-jobs", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (string.Equals(key, "gfx-threading-mode", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add("gfx-threading-mode=6");
                    handled.Add(key);
                    continue;
                }

                if (Array.Exists(ModXrKeys, k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)))
                {
                    handled.Add(key);
                    continue;
                }

                // Keep original keys intact (including build-guid!)
                if (string.Equals(key, "build-guid", StringComparison.OrdinalIgnoreCase))
                    continue;

                output.Add(line);
            }

            if (!handled.Contains("gfx-threading-mode"))
                output.Add("gfx-threading-mode=6");

            output.Add("xr-meta-enabled=0");
            output.Add("xrsdk-pre-init-library=UnityOpenXR");
            output.Add("xr-request-additional-vulkan-graphics-queue=0");
            output.Add("xr-use-vulkan-offscreen-swapchain-no-main-display-buffer=0");

            if (existingMap.TryGetValue("build-guid", out string buildGuid))
                output.Add("build-guid=" + buildGuid);

            File.WriteAllText(bootPath, string.Join("\n", output) + "\n", new UTF8Encoding(false));
        }

        private static void RestoreBootConfig(string dataPath)
        {
            string bootPath = Path.Combine(dataPath, "boot.config");
            string backupPath = Path.Combine(dataPath, BootBackupFileName);

            if (!File.Exists(bootPath))
            {
                if (File.Exists(backupPath))
                    File.Move(backupPath, bootPath);
                return;
            }

            string[] liveLines = File.ReadAllLines(bootPath);
            var liveMap = ParseBootConfig(liveLines);

            if (File.Exists(backupPath))
            {
                var backupMap = ParseBootConfig(File.ReadAllLines(backupPath));
                bool sameBuild =
                    liveMap.TryGetValue("build-guid", out string liveGuid) &&
                    backupMap.TryGetValue("build-guid", out string bakGuid) &&
                    string.Equals(liveGuid, bakGuid, StringComparison.OrdinalIgnoreCase);

                if (sameBuild)
                {
                    File.Copy(backupPath, bootPath, true);
                    File.Delete(backupPath);
                    return;
                }

                // Game updated since install — keep new build-guid, drop backup
                File.Delete(backupPath);
            }

            var output = new List<string>();
            bool addedNativeJobs = false;
            bool fixedThreading = false;

            foreach (string line in liveLines)
            {
                string trimmed = line.Trim();
                int eq = trimmed.IndexOf('=');
                if (eq > 0 && !trimmed.StartsWith("#") && !trimmed.StartsWith(";"))
                {
                    string key = trimmed.Substring(0, eq).Trim();
                    if (Array.Exists(ModXrKeys, k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)) ||
                        string.Equals(key, "vr-enabled", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (string.Equals(key, "gfx-enable-native-gfx-jobs", StringComparison.OrdinalIgnoreCase))
                        addedNativeJobs = true;

                    if (string.Equals(key, "gfx-threading-mode", StringComparison.OrdinalIgnoreCase))
                    {
                        output.Add("gfx-threading-mode=4");
                        fixedThreading = true;
                        continue;
                    }
                }
                output.Add(line);
                if (!addedNativeJobs && trimmed.StartsWith("gfx-enable-gfx-jobs=", StringComparison.OrdinalIgnoreCase))
                {
                    output.Add("gfx-enable-native-gfx-jobs=1");
                    addedNativeJobs = true;
                }
            }

            if (!fixedThreading)
                output.Insert(Math.Min(2, output.Count), "gfx-threading-mode=4");

            File.WriteAllText(bootPath, string.Join("\n", output) + "\n", new UTF8Encoding(false));
        }

        private static Dictionary<string, string> ParseBootConfig(string[] lines)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in lines)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("#") || trimmed.StartsWith(";"))
                    continue;
                int eq = trimmed.IndexOf('=');
                if (eq <= 0)
                    continue;
                dict[trimmed.Substring(0, eq).Trim()] = trimmed.Substring(eq + 1).Trim();
            }
            return dict;
        }

        private static T DeserializeJson<T>(string json)
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return (T)serializer.ReadObject(ms);
            }
        }

        private static async Task<(string tag, string name, string url)> FindLatestModAssetAsync()
        {
            string json = await Http.GetStringAsync(ModLatestReleaseApi).ConfigureAwait(false);
            var release = DeserializeJson<GitHubRelease>(json);

            string tag = string.IsNullOrWhiteSpace(release?.TagName) ? "latest" : release.TagName;
            if (release?.Assets == null || release.Assets.Length == 0)
                throw new InvalidOperationException("No release assets found on GitHub.");

            foreach (var asset in release.Assets)
            {
                string name = asset?.Name ?? "";
                string url = asset?.BrowserDownloadUrl ?? "";
                bool isDebug = name.IndexOf("-Debug", StringComparison.OrdinalIgnoreCase) >= 0;
                if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                    name.IndexOf("ThePlanetVRafter", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    name.IndexOf("Installer", StringComparison.OrdinalIgnoreCase) < 0 &&
                    !isDebug)
                {
                    return (tag, name, url);
                }
            }

            throw new InvalidOperationException("Could not find ThePlanetVRafter zip in the latest GitHub release.");
        }

        private static async Task<(string name, string url)> FindLatestBepInExAssetAsync()
        {
            string json = await Http.GetStringAsync(BepInExReleasesApi).ConfigureAwait(false);
            var releases = DeserializeJson<GitHubRelease[]>(json);
            if (releases == null)
                throw new InvalidOperationException("Could not read BepInEx releases from GitHub.");

            foreach (var release in releases)
            {
                if (release == null || release.Draft || release.Prerelease)
                    continue;

                string tag = release.TagName ?? "";
                if (!tag.StartsWith("v5.4.", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (release.Assets == null)
                    continue;

                foreach (var asset in release.Assets)
                {
                    string name = asset?.Name ?? "";
                    string url = asset?.BrowserDownloadUrl ?? "";
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool isWin64 =
                        name.IndexOf("win_x64", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (name.IndexOf("_x64_", StringComparison.OrdinalIgnoreCase) >= 0 &&
                         name.IndexOf("unix", StringComparison.OrdinalIgnoreCase) < 0 &&
                         name.IndexOf("linux", StringComparison.OrdinalIgnoreCase) < 0 &&
                         name.IndexOf("macos", StringComparison.OrdinalIgnoreCase) < 0);

                    if (isWin64)
                        return (name, url);
                }
            }

            throw new InvalidOperationException("Could not find a BepInEx 5.4.x win_x64 zip on GitHub.");
        }

        private static async Task<byte[]> DownloadBytesAsync(string url, IProgress<double> progress, double startPct, double endPct)
        {
            using (HttpResponseMessage resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long? total = resp.Content.Headers.ContentLength;

                using (Stream input = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = new MemoryStream())
                {
                    byte[] buffer = new byte[32768];
                    long readTotal = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
                    {
                        output.Write(buffer, 0, read);
                        readTotal += read;
                        if (total.HasValue && total.Value > 0)
                        {
                            double pct = startPct + (endPct - startPct) * (readTotal / (double)total.Value);
                            progress.Report(Math.Min(endPct, pct));
                        }
                    }
                    return output.ToArray();
                }
            }
        }

        private static void ExtractZipSafe(byte[] zipBytes, string destDir, bool skipBootConfig)
        {
            string fullDestRoot = Path.GetFullPath(destDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string expectedBootPath = Path.GetFullPath(Path.Combine(destDir, DataFolderName, "boot.config"));

            using (var ms = new MemoryStream(zipBytes))
            using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                        continue;

                    string targetPath = Path.GetFullPath(Path.Combine(destDir, entry.FullName));
                    if (!targetPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Unsafe archive path blocked: {entry.FullName}");

                    if (skipBootConfig && string.Equals(targetPath, expectedBootPath, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string parent = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);

                    entry.ExtractToFile(targetPath, true);
                }
            }
        }

        private static string CreateDesktopShortcut(string gameDir)
        {
            try
            {
                string exe = Path.Combine(gameDir, GameExeName);
                string lnkPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    ShortcutFileName);

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null)
                    return "could not create Desktop shortcut (WScript.Shell unavailable).";

                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exe });
                scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { "-vr" });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { gameDir });
                scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exe + ",0" });
                scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Launch The Planet Crafter in VR (The Planet VRafter)" });
                scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                return null;
            }
            catch (Exception ex)
            {
                return $"could not create Desktop shortcut ({ex.Message}).";
            }
        }

        private static void EnsureGameNotRunning()
        {
            if (Process.GetProcessesByName("Planet Crafter").Length > 0)
                throw new InvalidOperationException("Please close The Planet Crafter before installing or uninstalling.");
        }

        private static bool FileNonEmpty(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                return fi.Exists && fi.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static void DeleteFileIfExists(string path)
        {
            if (File.Exists(path))
                File.Delete(path);
        }

        private static void DeleteDirIfExists(string path)
        {
            if (Directory.Exists(path))
                Directory.Delete(path, true);
        }
    }
}