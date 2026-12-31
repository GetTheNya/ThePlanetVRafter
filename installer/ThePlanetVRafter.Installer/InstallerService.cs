using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace ThePlanetVRafter.Installer
{
    [DataContract]
    internal sealed class GitHubRelease
    {
        [DataMember(Name = "tag_name")]
        public string TagName { get; set; }

        [DataMember(Name = "name")]
        public string Name { get; set; }

        [DataMember(Name = "body")]
        public string Body { get; set; }

        [DataMember(Name = "published_at")]
        public string PublishedAt { get; set; }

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

        [DataMember(Name = "size")]
        public long Size { get; set; }

        [DataMember(Name = "digest")]
        public string Digest { get; set; }
    }

    [DataContract]
    public sealed class InstallerSettings
    {
        [DataMember(Name = "gamePath")]
        public string GamePath { get; set; }

        [DataMember(Name = "useDebugBuilds")]
        public bool UseDebugBuilds { get; set; }

        [DataMember(Name = "createShortcut")]
        public bool CreateShortcut { get; set; } = true;

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            CreateShortcut = true;
        }

        public static string SettingsDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThePlanetVRafter");

        public static string SettingsFilePath =>
            Path.Combine(SettingsDir, "installer-settings.json");

        public static InstallerSettings Load()
        {
            try
            {
                if (!File.Exists(SettingsFilePath))
                    return new InstallerSettings();

                string json = File.ReadAllText(SettingsFilePath, Encoding.UTF8);
                return InstallerService.DeserializeJson<InstallerSettings>(json) ?? new InstallerSettings();
            }
            catch
            {
                return new InstallerSettings();
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                string json = InstallerService.SerializeJson(this);
                File.WriteAllText(SettingsFilePath, json, new UTF8Encoding(false));
            }
            catch { }
        }
    }

    [DataContract]
    public sealed class InstalledModRecord
    {
        [DataMember(Name = "tag")]
        public string Tag { get; set; }

        [DataMember(Name = "channel")]
        public string Channel { get; set; }

        [DataMember(Name = "isLocal")]
        public bool IsLocal { get; set; }

        [DataMember(Name = "assetName")]
        public string AssetName { get; set; }

        [DataMember(Name = "archiveSha256")]
        public string ArchiveSha256 { get; set; }

        [DataMember(Name = "mainDllSha256")]
        public string MainDllSha256 { get; set; }

        [DataMember(Name = "installedAtUtc")]
        public string InstalledAtUtc { get; set; }
    }

    [DataContract]
    public sealed class LocalBackupInfo
    {
        [DataMember(Name = "id")]
        public string Id { get; set; }

        [DataMember(Name = "tag")]
        public string Tag { get; set; }

        [DataMember(Name = "channel")]
        public string Channel { get; set; }

        [DataMember(Name = "modVersion")]
        public string ModVersion { get; set; }

        [DataMember(Name = "isLocal")]
        public bool IsLocal { get; set; }

        [DataMember(Name = "mainDllSha256")]
        public string MainDllSha256 { get; set; }

        [DataMember(Name = "createdAtUtc")]
        public string CreatedAtUtc { get; set; }

        public override string ToString()
        {
            string label = !string.IsNullOrEmpty(Tag)
                ? Tag
                : (!string.IsNullOrEmpty(ModVersion) ? "v" + ModVersion : "Unknown");

            var tags = new List<string>();
            if (!string.IsNullOrEmpty(Channel) && !string.Equals(Channel, "Unknown", StringComparison.OrdinalIgnoreCase))
                tags.Add(Channel);
            if (IsLocal)
                tags.Add("Local");

            string meta = tags.Count > 0 ? $" ({string.Join(", ", tags)})" : "";
            string date = "";
            if (DateTime.TryParse(CreatedAtUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime dt))
                date = " — " + dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

            return $"{label}{meta}{date}";
        }
    }

    public sealed class ModReleaseInfo
    {
        public string TagName { get; set; }
        public string Title { get; set; }
        public string Body { get; set; }
        public string PublishedAt { get; set; }
        public bool IsLatest { get; set; }
        public bool HasReleaseAsset { get; set; }
        public bool HasDebugAsset { get; set; }

        public string FormatPublishedDate()
        {
            if (DateTime.TryParse(PublishedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime dt))
                return dt.ToLocalTime().ToString("yyyy-MM-dd");
            return "Unknown date";
        }

        public override string ToString()
        {
            string latest = IsLatest ? "  (Latest)" : "";
            return $"{TagName}{latest} — {FormatPublishedDate()}";
        }
    }

    public enum GameCompatibility
    {
        Unknown,
        Compatible,
        GameNewer,
        GameOlder
    }

    public sealed class CompatibilityResult
    {
        public GameCompatibility Status { get; set; } = GameCompatibility.Unknown;
        public string ModTag { get; set; }
        public string SupportedGameVersion { get; set; }
        public string InstalledGameVersion { get; set; }
        public string Message { get; set; }
    }

    public sealed class InstallStatus
    {
        public bool GameFound { get; set; }
        public string GameVersion { get; set; }
        public bool BepInExInstalled { get; set; }
        public bool ModHealthy { get; set; }
        public bool ModPartiallyInstalled { get; set; }
        public string ModVersion { get; set; }
        public string InstalledTag { get; set; }
        public string InstalledChannel { get; set; }
        public bool InstalledFromLocal { get; set; }
        public string InstalledAssetName { get; set; }
        public string ModIssueSummary { get; set; }
        public bool OpenXrOk { get; set; }
        public string OpenXrSummary { get; set; }
        public string BootConfigProblem { get; set; }
        public bool ModHashMismatch { get; set; }
        public bool ModCorrupted { get; set; }
    }

    public static class InstallerService
    {
        private const string SteamAppId = "1284190";
        private const string GameExeName = "Planet Crafter.exe";
        private const string StartBatName = "Run_PlanetCrafter_VR.bat";
        private const string DataFolderName = "Planet Crafter_Data";
        private const string ModPluginFolder = @"BepInEx\plugins\ThePlanetVRafter";
        private const string InstallRecordFileName = ".tpvr_install.json";
        private const string BackupMetaFileName = "meta.json";
        private const string BootBackupFileName = "boot.config.vr_backup";
        private const string ShortcutFileName = "Planet Crafter VR.lnk";
        private const int MaxLocalBackups = 2;

        private const string ModReleasesApi = "https://api.github.com/repos/GetTheNya/ThePlanetVRafter/releases?per_page=15";
        private const string ModRawCsprojTemplate = "https://raw.githubusercontent.com/GetTheNya/ThePlanetVRafter/{0}/ThePlanetVRafter.csproj";
        private const string BepInExReleasesApi = "https://api.github.com/repos/BepInEx/BepInEx/releases?per_page=15";

        private static string BackupsRootDir => Path.Combine(InstallerSettings.SettingsDir, "backups");

        private static readonly TimeSpan ReleasesCacheTtl = TimeSpan.FromMinutes(5);
        private static readonly SemaphoreSlim ReleasesCacheLock = new SemaphoreSlim(1, 1);
        private static GitHubRelease[] _cachedModReleases;
        private static DateTime _cachedModReleasesAtUtc = DateTime.MinValue;
        private static readonly Dictionary<string, string> SupportedGameVersionCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Regex VersionStrictRegex = new Regex(@"^\d+\.\d+(\.\d+)?$", RegexOptions.Compiled);
        private static readonly Regex BundleVersionRegex = new Regex(@"^\d+\.\d+(\.\d+)*([a-zA-Z0-9._-]*)?$", RegexOptions.Compiled);
        private static readonly Regex FileNameVersionRegex = new Regex(@"v?(\d+\.\d+\.\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CsprojSupportedVersionRegex = new Regex(@"<ModSupportedGameVersion[^>]*>([^<]+)</ModSupportedGameVersion>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex BodySupportedVersionRegex = new Regex(@"(?:updated for|for game version)\s+(?:\*\*)?(?:The Planet Crafter\s+)?(\d+\.\d+(?:\.\d+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly string[] CriticalManagedDlls =
        {
            "ThePlanetVRafter.dll",
            "Unity.XR.CoreUtils.dll",
            "Unity.XR.Management.dll",
            "Unity.XR.OpenXR.dll",
            "Unity.XR.OpenXR.Features.MetaQuestSupport.dll",
            "Unity.XR.OpenXR.Features.OculusQuestSupport.dll",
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

        private static bool IsValidPeFile(string path)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length < 512)
                    return false;

                using (var fs = File.OpenRead(path))
                {
                    int b0 = fs.ReadByte();
                    int b1 = fs.ReadByte();
                    return b0 == 'M' && b1 == 'Z';
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool IsValidGameFolder(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return false;

            return File.Exists(Path.Combine(dir, GameExeName))
                && Directory.Exists(Path.Combine(dir, DataFolderName));
        }

        public static string TryReadGameVersion(string gameDir)
        {
            if (!IsValidGameFolder(gameDir))
                return null;

            string ggmPath = Path.Combine(gameDir, DataFolderName, "globalgamemanagers");
            if (!File.Exists(ggmPath))
                return null;

            try
            {
                byte[] data = File.ReadAllBytes(ggmPath);
                if (TryFindPlayerSettingsRange(data, out int psOffset, out int psSize))
                {
                    string v = ScanBundleVersion(data, psOffset, psOffset + psSize);
                    if (!string.IsNullOrEmpty(v))
                        return v;
                }

                return ScanBundleVersion(data, 0, data.Length);
            }
            catch
            {
                return null;
            }
        }

        private static bool TryFindPlayerSettingsRange(byte[] data, out int offset, out int size)
        {
            offset = 0;
            size = 0;

            if (data == null || data.Length < 48)
                return false;

            uint version = ReadUInt32BE(data, 8);
            if (version < 22 || version > 30)
                return false;

            if (data[16] != 0) // big endian
                return false;

            long fileSize = ReadInt64BE(data, 24);
            long dataOffset = ReadInt64BE(data, 32);
            if (fileSize != data.Length || dataOffset <= 48 || dataOffset >= data.Length)
                return false;

            int pos = 48;
            int nul = Array.IndexOf(data, (byte)0, pos);
            if (nul < 0 || nul - pos > 64)
                return false;
            pos = nul + 1;

            if (pos + 9 > data.Length)
                return false;

            pos += 4; // targetPlatform
            if (data[pos++] != 0) // enableTypeTree
                return false;

            int typeCount = BitConverter.ToInt32(data, pos);
            pos += 4;
            if (typeCount <= 0 || typeCount > 4096)
                return false;

            var classIds = new int[typeCount];
            for (int i = 0; i < typeCount; i++)
            {
                if (pos + 23 > data.Length)
                    return false;

                int classId = BitConverter.ToInt32(data, pos);
                pos += 4 + 1 + 2; // classID + isStrippedType + scriptTypeIndex
                if (classId == 114)
                    pos += 16; // scriptID
                pos += 16; // oldTypeHash

                if (pos > data.Length)
                    return false;

                classIds[i] = classId;
            }

            if (pos + 4 > data.Length)
                return false;

            int objectCount = BitConverter.ToInt32(data, pos);
            pos += 4;
            if (objectCount <= 0 || objectCount > 65536)
                return false;

            for (int i = 0; i < objectCount; i++)
            {
                pos = (pos + 3) & ~3;
                if (pos + 24 > data.Length)
                    return false;

                pos += 8; // pathID
                long byteStart = BitConverter.ToInt64(data, pos);
                pos += 8;
                uint byteSize = BitConverter.ToUInt32(data, pos);
                pos += 4;
                int typeId = BitConverter.ToInt32(data, pos);
                pos += 4;

                if (typeId < 0 || typeId >= classIds.Length)
                    return false;

                if (classIds[typeId] == 129) // PlayerSettings
                {
                    long absOffset = dataOffset + byteStart;
                    if (absOffset >= dataOffset && byteSize > 0 && absOffset + byteSize <= data.Length)
                    {
                        offset = (int)absOffset;
                        size = (int)byteSize;
                        return true;
                    }
                    return false;
                }
            }

            return false;
        }

        private static string ScanBundleVersion(byte[] data, int start, int end)
        {
            int alignedStart = (Math.Max(0, start) + 3) & ~3;
            int limit = Math.Min(data.Length, end);

            for (int pos = alignedStart; pos + 24 <= limit; pos += 4)
            {
                if (!TryReadAlignedAsciiString(data, pos, limit, out string v1, out int next1))
                    continue;
                if (!VersionStrictRegex.IsMatch(v1))
                    continue;

                if (!TryReadAlignedAsciiString(data, next1, limit, out string v2, out int next2))
                    continue;
                if (!VersionStrictRegex.IsMatch(v2))
                    continue;

                if (!TryReadAlignedAsciiString(data, next2, limit, out string v3, out int next3))
                    continue;
                if (!BundleVersionRegex.IsMatch(v3))
                    continue;

                if (next3 + 4 <= limit)
                {
                    int preloadedCount = BitConverter.ToInt32(data, next3);
                    if (preloadedCount >= 0 && preloadedCount <= 1024)
                        return v3;
                }
            }

            return null;
        }

        private static bool TryReadAlignedAsciiString(byte[] data, int pos, int limit, out string value, out int nextPos)
        {
            value = null;
            nextPos = 0;

            if (pos < 0 || pos + 4 > limit)
                return false;

            int len = BitConverter.ToInt32(data, pos);
            if (len <= 0 || len > 32)
                return false;

            int padded = (len + 3) & ~3;
            if (pos + 4 + padded > limit)
                return false;

            for (int i = 0; i < len; i++)
            {
                byte b = data[pos + 4 + i];
                if (b < 0x20 || b > 0x7E)
                    return false;
            }

            for (int i = len; i < padded; i++)
            {
                if (data[pos + 4 + i] != 0)
                    return false;
            }

            value = Encoding.ASCII.GetString(data, pos + 4, len);
            nextPos = pos + 4 + padded;
            return true;
        }

        private static uint ReadUInt32BE(byte[] b, int o)
        {
            return ((uint)b[o] << 24)
                 | ((uint)b[o + 1] << 16)
                 | ((uint)b[o + 2] << 8)
                 | b[o + 3];
        }

        private static long ReadInt64BE(byte[] b, int o)
        {
            uint hi = ReadUInt32BE(b, o);
            uint lo = ReadUInt32BE(b, o + 4);
            return ((long)hi << 32) | lo;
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
            status.GameVersion = TryReadGameVersion(gameDir);

            string dataPath = Path.Combine(gameDir, DataFolderName);
            string pluginDir = Path.Combine(gameDir, ModPluginFolder);

            status.BepInExInstalled =
                FileNonEmpty(Path.Combine(gameDir, "winhttp.dll")) &&
                FileNonEmpty(Path.Combine(gameDir, @"BepInEx\core\BepInEx.dll"));

            string mainDll = Path.Combine(pluginDir, "ThePlanetVRafter.dll");
            if (FileNonEmpty(mainDll))
            {
                status.ModVersion = TryReadDllVersion(mainDll);

                InstalledModRecord record = ReadInstallRecord(pluginDir);
                if (record != null)
                {
                    bool hashMatches = true;
                    if (!string.IsNullOrEmpty(record.MainDllSha256))
                    {
                        string currentSha = TryComputeFileSha256Hex(mainDll);
                        hashMatches = string.Equals(currentSha, record.MainDllSha256, StringComparison.OrdinalIgnoreCase);
                    }

                    if (hashMatches)
                    {
                        status.InstalledTag = record.Tag;
                        status.InstalledChannel = record.Channel;
                        status.InstalledFromLocal = record.IsLocal;
                        status.InstalledAssetName = record.AssetName;
                    }
                    else
                    {
                        status.ModHashMismatch = true;
                    }
                }
            }

            var missing = new List<string>();
            var corrupted = new List<string>();

            foreach (string dll in CriticalManagedDlls)
            {
                string p = Path.Combine(pluginDir, dll);
                if (!FileNonEmpty(p))
                    missing.Add(dll);
                else if (!IsValidPeFile(p))
                    corrupted.Add(dll);
            }
            foreach (string bundle in RequiredBundles)
            {
                if (!FileNonEmpty(Path.Combine(pluginDir, bundle)))
                    missing.Add(bundle);
            }
            foreach (string nativeDll in new[] { "openxr_loader.dll", "UnityOpenXR.dll" })
            {
                string p = Path.Combine(dataPath, "Plugins", nativeDll);
                if (!FileNonEmpty(p))
                    missing.Add(nativeDll);
                else if (!IsValidPeFile(p))
                    corrupted.Add(nativeDll);
            }
            if (!FileNonEmpty(Path.Combine(dataPath, @"UnitySubsystems\UnityOpenXR\UnitySubsystemsManifest.json")))
                missing.Add("UnitySubsystemsManifest.json");

            int totalExpected = CriticalManagedDlls.Length + RequiredBundles.Length + 3;
            if (corrupted.Count > 0)
            {
                status.ModCorrupted = true;
                status.ModPartiallyInstalled = true;
                status.ModIssueSummary = $"Corrupted file(s): {string.Join(", ", corrupted)} — click Update / Repair";
            }
            else if (missing.Count == 0)
            {
                status.ModHealthy = true;
            }
            else if (missing.Count < totalExpected)
            {
                status.ModPartiallyInstalled = true;
                status.ModIssueSummary = $"Incomplete install ({missing.Count} file(s) missing) — click Update / Repair";
            }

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

        private static string TryReadDllVersion(string dllPath)
        {
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(dllPath);
                string v = !string.IsNullOrWhiteSpace(fvi.ProductVersion) ? fvi.ProductVersion : fvi.FileVersion;
                return string.IsNullOrWhiteSpace(v) ? null : v.Split('+')[0].Trim();
            }
            catch
            {
                return null;
            }
        }

        private static InstalledModRecord ReadInstallRecord(string pluginDir)
        {
            try
            {
                string path = Path.Combine(pluginDir, InstallRecordFileName);
                if (!File.Exists(path))
                    return null;
                return DeserializeJson<InstalledModRecord>(File.ReadAllText(path, Encoding.UTF8));
            }
            catch
            {
                return null;
            }
        }

        private static void WriteInstallRecord(string pluginDir, InstalledModRecord record)
        {
            try
            {
                Directory.CreateDirectory(pluginDir);
                string path = Path.Combine(pluginDir, InstallRecordFileName);
                File.WriteAllText(path, SerializeJson(record), new UTF8Encoding(false));
            }
            catch { }
        }

        public static async Task<IReadOnlyList<ModReleaseInfo>> GetModReleaseListAsync(bool forceRefresh)
        {
            GitHubRelease[] releases = await GetModReleasesAsync(forceRefresh).ConfigureAwait(false);
            var list = new List<ModReleaseInfo>();
            bool firstStable = true;

            foreach (GitHubRelease r in releases)
            {
                if (r == null || r.Draft || r.Prerelease)
                    continue;

                list.Add(new ModReleaseInfo
                {
                    TagName = r.TagName,
                    Title = r.Name,
                    Body = r.Body ?? "",
                    PublishedAt = r.PublishedAt,
                    IsLatest = firstStable,
                    HasReleaseAsset = FindModAssetInRelease(r, debugChannel: false) != null,
                    HasDebugAsset = FindModAssetInRelease(r, debugChannel: true) != null
                });
                firstStable = false;
            }

            return list;
        }

        public static Task<string> GetSupportedGameVersionAsync(string tag, string releaseBody)
        {
            return TryGetSupportedGameVersionAsync(tag, releaseBody);
        }

        public static async Task<CompatibilityResult> CheckLatestCompatibilityAsync(string installedGameVersion)
        {
            var result = new CompatibilityResult
            {
                InstalledGameVersion = installedGameVersion
            };

            GitHubRelease[] releases = await GetModReleasesAsync(forceRefresh: false).ConfigureAwait(false);
            GitHubRelease latest = FindLatestStableRelease(releases);
            if (latest == null)
                return result;

            result.ModTag = latest.TagName;
            string supported = await TryGetSupportedGameVersionAsync(latest.TagName, latest.Body).ConfigureAwait(false);
            result.SupportedGameVersion = supported;

            if (string.IsNullOrWhiteSpace(installedGameVersion) || string.IsNullOrWhiteSpace(supported))
                return result;

            int cmp = CompareNumericVersions(installedGameVersion, supported);
            if (cmp == 0)
            {
                result.Status = GameCompatibility.Compatible;
                result.Message = $"Compatible with {latest.TagName} (game v{supported}).";
            }
            else if (cmp > 0)
            {
                result.Status = GameCompatibility.GameNewer;
                result.Message = $"Game updated to v{installedGameVersion}, while {latest.TagName} targets v{supported}. The mod may need an update.";
            }
            else
            {
                result.Status = GameCompatibility.GameOlder;
                result.Message = $"Your game is v{installedGameVersion}, while {latest.TagName} targets v{supported}. Please update the game in Steam.";
            }

            return result;
        }

        private static async Task<string> TryGetSupportedGameVersionAsync(string tag, string releaseBody)
        {
            if (string.IsNullOrWhiteSpace(tag))
                return null;

            lock (SupportedGameVersionCache)
            {
                if (SupportedGameVersionCache.TryGetValue(tag, out string cached))
                    return cached;
            }

            string found = null;
            try
            {
                string rawUrl = string.Format(ModRawCsprojTemplate, Uri.EscapeDataString(tag));
                using (var req = new HttpRequestMessage(HttpMethod.Get, rawUrl))
                {
                    req.Headers.Accept.ParseAdd("text/plain");
                    using (HttpResponseMessage resp = await Http.SendAsync(req).ConfigureAwait(false))
                    {
                        if (resp.IsSuccessStatusCode)
                        {
                            string csproj = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                            Match m = CsprojSupportedVersionRegex.Match(csproj);
                            if (m.Success)
                                found = m.Groups[1].Value.Trim();
                        }
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(found) && !string.IsNullOrWhiteSpace(releaseBody))
            {
                Match m = BodySupportedVersionRegex.Match(releaseBody);
                if (m.Success)
                    found = m.Groups[1].Value.Trim();
            }

            if (!string.IsNullOrEmpty(found))
            {
                lock (SupportedGameVersionCache)
                {
                    SupportedGameVersionCache[tag] = found;
                }
            }

            return found;
        }

        private static int CompareNumericVersions(string a, string b)
        {
            int[] pa = ParseNumericParts(a);
            int[] pb = ParseNumericParts(b);
            int max = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < max; i++)
            {
                int va = i < pa.Length ? pa[i] : 0;
                int vb = i < pb.Length ? pb[i] : 0;
                if (va != vb)
                    return va.CompareTo(vb);
            }
            return 0;
        }

        private static int[] ParseNumericParts(string version)
        {
            var parts = new List<int>();
            foreach (Match m in Regex.Matches(version ?? "", @"\d+"))
            {
                if (int.TryParse(m.Value, out int n))
                    parts.Add(n);
            }
            return parts.ToArray();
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

        public static async Task InstallOrUpdateAsync(
            string gameDir,
            bool createShortcut,
            IProgress<string> status,
            IProgress<double> progress,
            bool useDebugBuild = false)
        {
            GitHubRelease[] releases = await GetModReleasesAsync(forceRefresh: false).ConfigureAwait(false);
            GitHubRelease latest = FindLatestStableRelease(releases);
            if (latest == null)
                throw new InvalidOperationException("No published releases found on GitHub.");

            await InstallFromModReleaseAsync(gameDir, latest, useDebugBuild, createShortcut, status, progress).ConfigureAwait(false);
        }

        public static async Task InstallReleaseAsync(
            string gameDir,
            string tagName,
            bool createShortcut,
            IProgress<string> status,
            IProgress<double> progress,
            bool useDebugBuild = false)
        {
            GitHubRelease[] releases = await GetModReleasesAsync(forceRefresh: false).ConfigureAwait(false);
            GitHubRelease target = releases.FirstOrDefault(r =>
                r != null && !r.Draft && !r.Prerelease &&
                string.Equals(r.TagName, tagName, StringComparison.OrdinalIgnoreCase));

            if (target == null)
                throw new InvalidOperationException($"Release '{tagName}' was not found on GitHub.");

            await InstallFromModReleaseAsync(gameDir, target, useDebugBuild, createShortcut, status, progress).ConfigureAwait(false);
        }

        private static async Task InstallFromModReleaseAsync(
            string gameDir,
            GitHubRelease release,
            bool useDebugBuild,
            bool createShortcut,
            IProgress<string> status,
            IProgress<double> progress)
        {
            ValidatePreInstall(gameDir);
            string dataPath = Path.Combine(gameDir, DataFolderName);
            string pluginDir = Path.Combine(gameDir, ModPluginFolder);

            GitHubAsset asset = FindModAssetInRelease(release, useDebugBuild);
            if (asset == null)
            {
                string kind = useDebugBuild ? "Debug" : "Release";
                throw new InvalidOperationException($"Could not find ThePlanetVRafter {kind} zip in {release.TagName}.");
            }

            await EnsureBepInExInstalledAsync(gameDir, status, progress, 5, 42).ConfigureAwait(false);

            status.Report($"Downloading {asset.Name}...");
            byte[] modZip = await DownloadBytesAsync(asset.BrowserDownloadUrl, progress, 48, 80).ConfigureAwait(false);

            status.Report("Verifying mod archive integrity (SHA256)...");
            VerifyAssetIntegrity(modZip, asset);

            string backupWarning = TryCreateLocalBackup(gameDir, status);
            progress.Report(86);

            status.Report("Extracting mod files...");
            InstallModZipSafe(modZip, gameDir);
            progress.Report(92);

            string tag = string.IsNullOrWhiteSpace(release.TagName) ? "latest" : release.TagName;
            WriteInstallRecord(pluginDir, new InstalledModRecord
            {
                Tag = tag,
                Channel = useDebugBuild ? "Debug" : "Release",
                IsLocal = false,
                AssetName = asset.Name,
                ArchiveSha256 = ComputeSha256Hex(modZip),
                MainDllSha256 = TryComputeFileSha256Hex(Path.Combine(pluginDir, "ThePlanetVRafter.dll")),
                InstalledAtUtc = DateTime.UtcNow.ToString("o")
            });

            status.Report("Configuring game for OpenXR...");
            PatchBootConfig(dataPath);

            string shortcutWarning = createShortcut ? CreateDesktopShortcut(gameDir) : null;
            progress.Report(100);

            string channelLabel = useDebugBuild ? " (Debug)" : "";
            string finalMsg = $"Done! Installed {tag}{channelLabel}. Ready to launch in VR.";
            if (!string.IsNullOrEmpty(shortcutWarning))
                finalMsg += $" Warning: {shortcutWarning}";
            else if (!string.IsNullOrEmpty(backupWarning))
                finalMsg += $" ({backupWarning})";
            status.Report(finalMsg);
        }

        public static async Task InstallFromLocalZipAsync(
            string gameDir,
            string zipPath,
            bool createShortcut,
            IProgress<string> status,
            IProgress<double> progress)
        {
            ValidatePreInstall(gameDir);

            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                throw new FileNotFoundException("Selected ZIP archive was not found.", zipPath);

            if (!zipPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Please select a .zip archive.");

            string dataPath = Path.Combine(gameDir, DataFolderName);
            string pluginDir = Path.Combine(gameDir, ModPluginFolder);

            try
            {
                await EnsureBepInExInstalledAsync(gameDir, status, progress, 5, 42).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"BepInEx 5 is missing and could not be downloaded automatically ({ex.Message}). Install BepInEx 5 first or check your internet connection.",
                    ex);
            }

            string fileName = Path.GetFileName(zipPath);
            status.Report($"Reading {fileName}...");
            progress.Report(55);
            byte[] modZip = await Task.Run(() => File.ReadAllBytes(zipPath)).ConfigureAwait(false);

            string backupWarning = TryCreateLocalBackup(gameDir, status);
            progress.Report(70);

            status.Report("Verifying and extracting local mod archive...");
            InstallModZipSafe(modZip, gameDir);
            progress.Report(90);

            string tag = InferTagFromFileNameOrDll(fileName, Path.Combine(pluginDir, "ThePlanetVRafter.dll"));
            string channel = InferChannelFromFileName(fileName);

            WriteInstallRecord(pluginDir, new InstalledModRecord
            {
                Tag = tag,
                Channel = channel,
                IsLocal = true,
                AssetName = fileName,
                ArchiveSha256 = ComputeSha256Hex(modZip),
                MainDllSha256 = TryComputeFileSha256Hex(Path.Combine(pluginDir, "ThePlanetVRafter.dll")),
                InstalledAtUtc = DateTime.UtcNow.ToString("o")
            });

            status.Report("Configuring game for OpenXR...");
            PatchBootConfig(dataPath);

            string shortcutWarning = createShortcut ? CreateDesktopShortcut(gameDir) : null;
            progress.Report(100);

            string finalMsg = $"Done! Installed {fileName} (local archive). Ready to launch in VR.";
            if (!string.IsNullOrEmpty(shortcutWarning))
                finalMsg += $" Warning: {shortcutWarning}";
            else if (!string.IsNullOrEmpty(backupWarning))
                finalMsg += $" ({backupWarning})";
            status.Report(finalMsg);
        }

        public static IReadOnlyList<LocalBackupInfo> ListLocalBackups()
        {
            var result = new List<LocalBackupInfo>();
            if (!Directory.Exists(BackupsRootDir))
                return result;

            foreach (string dir in Directory.GetDirectories(BackupsRootDir))
            {
                try
                {
                    string metaPath = Path.Combine(dir, BackupMetaFileName);
                    string dllPath = Path.Combine(dir, "plugin", "ThePlanetVRafter.dll");
                    if (!File.Exists(metaPath) || !FileNonEmpty(dllPath))
                        continue;

                    var meta = DeserializeJson<LocalBackupInfo>(File.ReadAllText(metaPath, Encoding.UTF8));
                    if (meta != null && !string.IsNullOrEmpty(meta.Id))
                        result.Add(meta);
                }
                catch { }
            }

            return result
                .OrderByDescending(b => b.CreatedAtUtc ?? b.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static void DeleteBackup(string backupId)
        {
            if (string.IsNullOrWhiteSpace(backupId))
                return;

            string dir = GetSafeBackupDir(backupId);
            DeleteDirIfExists(dir);
        }

        public static async Task RestoreBackupAsync(
            string gameDir,
            string backupId,
            bool createShortcut,
            IProgress<string> status,
            IProgress<double> progress)
        {
            ValidatePreInstall(gameDir);

            string backupDir = GetSafeBackupDir(backupId);
            string backupPluginDir = Path.Combine(backupDir, "plugin");
            if (!FileNonEmpty(Path.Combine(backupPluginDir, "ThePlanetVRafter.dll")))
                throw new InvalidOperationException("Selected rollback backup is missing or corrupted.");

            LocalBackupInfo meta = null;
            try
            {
                string metaPath = Path.Combine(backupDir, BackupMetaFileName);
                if (File.Exists(metaPath))
                    meta = DeserializeJson<LocalBackupInfo>(File.ReadAllText(metaPath, Encoding.UTF8));
            }
            catch { }

            await EnsureBepInExInstalledAsync(gameDir, status, progress, 5, 42).ConfigureAwait(false);

            status.Report($"Restoring backup {meta?.Tag ?? backupId}...");
            progress.Report(65);

            await Task.Run(() =>
            {
                string stageDir = Path.Combine(gameDir, ".tpvr_stage_" + Guid.NewGuid().ToString("N"));
                string pluginDir = Path.Combine(gameDir, ModPluginFolder);
                string pluginBackupDir = pluginDir + ".old_tmp";

                try
                {
                    string stagedPluginDir = Path.Combine(stageDir, "plugin");
                    CopyDirectoryRecursive(backupPluginDir, stagedPluginDir, null);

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

                        string dataPath = Path.Combine(gameDir, DataFolderName);
                        string nativeBackupDir = Path.Combine(backupDir, "native");
                        if (Directory.Exists(nativeBackupDir))
                            CopyDirectoryRecursive(nativeBackupDir, Path.Combine(dataPath, "Plugins"), null);

                        string subBackupDir = Path.Combine(backupDir, "subsystems", "UnityOpenXR");
                        if (Directory.Exists(subBackupDir))
                            CopyDirectoryRecursive(subBackupDir, Path.Combine(dataPath, "UnitySubsystems", "UnityOpenXR"), null);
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
            }).ConfigureAwait(false);

            progress.Report(90);
            status.Report("Configuring game for OpenXR...");
            PatchBootConfig(Path.Combine(gameDir, DataFolderName));

            string shortcutWarning = createShortcut ? CreateDesktopShortcut(gameDir) : null;
            progress.Report(100);

            string label = meta != null ? meta.ToString() : backupId;
            status.Report(!string.IsNullOrEmpty(shortcutWarning)
                ? $"Restored backup {label}. Warning: {shortcutWarning}"
                : $"Restored backup {label}. Ready to launch in VR.");
        }

        private static string TryCreateLocalBackup(string gameDir, IProgress<string> status)
        {
            string pluginDir = Path.Combine(gameDir, ModPluginFolder);
            string mainDll = Path.Combine(pluginDir, "ThePlanetVRafter.dll");
            if (!FileNonEmpty(mainDll))
                return null;

            try
            {
                string currentSha = TryComputeFileSha256Hex(mainDll);
                IReadOnlyList<LocalBackupInfo> existing = ListLocalBackups();
                if (existing.Count > 0 &&
                    !string.IsNullOrEmpty(currentSha) &&
                    string.Equals(existing[0].MainDllSha256, currentSha, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                status.Report("Saving rollback backup of current mod...");
                InstalledModRecord record = ReadInstallRecord(pluginDir);
                string modVersion = TryReadDllVersion(mainDll);
                string tag = record?.Tag ?? (!string.IsNullOrEmpty(modVersion) ? "v" + modVersion : "backup");
                string safeTag = SanitizeFileName(tag);
                string id = $"{DateTime.UtcNow:yyyyMMdd_HHmmss_fff}_{safeTag}";
                string backupDir = Path.Combine(BackupsRootDir, id);

                CopyDirectoryRecursive(pluginDir, Path.Combine(backupDir, "plugin"), null);

                string dataPath = Path.Combine(gameDir, DataFolderName);
                string nativeDest = Path.Combine(backupDir, "native");
                foreach (string dll in new[] { "UnityOpenXR.dll", "openxr_loader.dll" })
                {
                    string src = Path.Combine(dataPath, "Plugins", dll);
                    if (FileNonEmpty(src))
                    {
                        Directory.CreateDirectory(nativeDest);
                        File.Copy(src, Path.Combine(nativeDest, dll), true);
                    }
                }

                string subSrc = Path.Combine(dataPath, "UnitySubsystems", "UnityOpenXR");
                if (Directory.Exists(subSrc))
                    CopyDirectoryRecursive(subSrc, Path.Combine(backupDir, "subsystems", "UnityOpenXR"), null);

                var meta = new LocalBackupInfo
                {
                    Id = id,
                    Tag = tag,
                    Channel = record?.Channel ?? "Unknown",
                    ModVersion = modVersion,
                    IsLocal = record?.IsLocal ?? false,
                    MainDllSha256 = currentSha,
                    CreatedAtUtc = DateTime.UtcNow.ToString("o")
                };
                File.WriteAllText(Path.Combine(backupDir, BackupMetaFileName), SerializeJson(meta), new UTF8Encoding(false));

                // Prune older backups, keeping MaxLocalBackups
                IReadOnlyList<LocalBackupInfo> updated = ListLocalBackups();
                for (int i = MaxLocalBackups; i < updated.Count; i++)
                {
                    DeleteBackup(updated[i].Id);
                }

                return null;
            }
            catch (Exception ex)
            {
                return $"rollback backup skipped: {ex.Message}";
            }
        }

        private static string GetSafeBackupDir(string backupId)
        {
            string root = Path.GetFullPath(BackupsRootDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(BackupsRootDir, backupId));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Invalid backup identifier.");
            return full;
        }

        private static string SanitizeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "backup";
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(value.Length);
            foreach (char c in value.Trim())
            {
                sb.Append(invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c);
            }
            return sb.Length > 0 ? sb.ToString() : "backup";
        }

        private static void ValidatePreInstall(string gameDir)
        {
            if (!IsValidGameFolder(gameDir))
                throw new InvalidOperationException("Selected folder does not contain Planet Crafter.exe and Planet Crafter_Data.");

            EnsureGameNotRunning();

            string bootPath = Path.Combine(gameDir, DataFolderName, "boot.config");
            if (!File.Exists(bootPath))
                throw new InvalidOperationException("Planet Crafter_Data\\boot.config is missing. Verify game files in Steam first.");
        }

        private static async Task EnsureBepInExInstalledAsync(
            string gameDir,
            IProgress<string> status,
            IProgress<double> progress,
            double startPct,
            double endPct)
        {
            bool hasBepInEx =
                FileNonEmpty(Path.Combine(gameDir, "winhttp.dll")) &&
                FileNonEmpty(Path.Combine(gameDir, @"BepInEx\core\BepInEx.dll"));

            if (hasBepInEx)
            {
                progress.Report(45);
                return;
            }

            status.Report("Finding latest BepInEx 5 (win_x64) release...");
            progress.Report(startPct);
            GitHubAsset bepAsset = await FindLatestBepInExAssetAsync().ConfigureAwait(false);

            status.Report($"Downloading {bepAsset.Name}...");
            byte[] bepZip = await DownloadBytesAsync(bepAsset.BrowserDownloadUrl, progress, startPct + 5, endPct).ConfigureAwait(false);

            status.Report("Verifying BepInEx integrity...");
            VerifyAssetIntegrity(bepZip, bepAsset);

            status.Report("Extracting BepInEx 5...");
            ExtractZipSafe(bepZip, gameDir, skipBootConfig: true);
            progress.Report(45);
        }

        private static string InferTagFromFileNameOrDll(string fileName, string mainDllPath)
        {
            Match m = FileNameVersionRegex.Match(fileName ?? "");
            if (m.Success)
                return "v" + m.Groups[1].Value;

            string v = TryReadDllVersion(mainDllPath);
            if (!string.IsNullOrWhiteSpace(v))
                return "v" + v.TrimStart('v', 'V');

            return "local";
        }

        private static string InferChannelFromFileName(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
                return "Unknown";
            if (fileName.IndexOf("-Debug", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Debug";
            if (fileName.IndexOf("ThePlanetVRafter-v", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Release";
            return "Unknown";
        }

        private static void InstallModZipSafe(byte[] modZip, string gameDir)
        {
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

        internal static T DeserializeJson<T>(string json)
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                return (T)serializer.ReadObject(ms);
            }
        }

        internal static string SerializeJson<T>(T obj)
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, obj);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        internal static async Task<GitHubRelease[]> GetModReleasesAsync(bool forceRefresh)
        {
            await ReleasesCacheLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!forceRefresh &&
                    _cachedModReleases != null &&
                    DateTime.UtcNow - _cachedModReleasesAtUtc < ReleasesCacheTtl)
                {
                    return _cachedModReleases;
                }

                string json = await Http.GetStringAsync(ModReleasesApi).ConfigureAwait(false);
                var releases = DeserializeJson<GitHubRelease[]>(json) ?? Array.Empty<GitHubRelease>();
                _cachedModReleases = releases;
                _cachedModReleasesAtUtc = DateTime.UtcNow;
                return releases;
            }
            finally
            {
                ReleasesCacheLock.Release();
            }
        }

        private static GitHubRelease FindLatestStableRelease(GitHubRelease[] releases)
        {
            if (releases == null)
                return null;

            foreach (GitHubRelease release in releases)
            {
                if (release == null || release.Draft || release.Prerelease)
                    continue;
                return release;
            }
            return null;
        }

        internal static GitHubAsset FindModAssetInRelease(GitHubRelease release, bool debugChannel)
        {
            if (release?.Assets == null)
                return null;

            foreach (GitHubAsset asset in release.Assets)
            {
                string name = asset?.Name ?? "";
                if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (name.IndexOf("ThePlanetVRafter", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (name.IndexOf("Installer", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                bool isDebug = name.IndexOf("-Debug", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isDebug == debugChannel)
                    return asset;
            }

            return null;
        }

        private static async Task<GitHubAsset> FindLatestBepInExAssetAsync()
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
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool isWin64 =
                        name.IndexOf("win_x64", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        (name.IndexOf("_x64_", StringComparison.OrdinalIgnoreCase) >= 0 &&
                         name.IndexOf("unix", StringComparison.OrdinalIgnoreCase) < 0 &&
                         name.IndexOf("linux", StringComparison.OrdinalIgnoreCase) < 0 &&
                         name.IndexOf("macos", StringComparison.OrdinalIgnoreCase) < 0);

                    if (isWin64)
                        return asset;
                }
            }

            throw new InvalidOperationException("Could not find a BepInEx 5.4.x win_x64 zip on GitHub.");
        }

        private static void VerifyAssetIntegrity(byte[] data, GitHubAsset asset)
        {
            if (asset == null)
                return;

            if (asset.Size > 0 && data.LongLength != asset.Size)
            {
                throw new InvalidOperationException(
                    $"Download size mismatch for {asset.Name} (expected {asset.Size} bytes, got {data.LongLength}). Please try again.");
            }

            string digest = asset.Digest?.Trim();
            if (string.IsNullOrEmpty(digest))
                return;

            const string shaPrefix = "sha256:";
            if (!digest.StartsWith(shaPrefix, StringComparison.OrdinalIgnoreCase))
                return;

            string expectedHex = digest.Substring(shaPrefix.Length).Trim();
            string actualHex = ComputeSha256Hex(data);

            if (!string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"SHA256 integrity check failed for {asset.Name}. Download may be corrupted — please try again.");
            }
        }

        internal static string ComputeSha256Hex(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        internal static string TryComputeFileSha256Hex(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return null;
                using (var fs = File.OpenRead(path))
                using (var sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(fs);
                    return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                }
            }
            catch
            {
                return null;
            }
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
                string bat = Path.Combine(gameDir, StartBatName);
                if (!File.Exists(bat))
                    return $"could not create Desktop shortcut ({StartBatName} not found).";

                string exe = Path.Combine(gameDir, GameExeName);

                string lnkPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutFileName);

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null)
                    return "could not create Desktop shortcut (WScript.Shell unavailable).";

                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = shortcut.GetType();
                scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { bat });
                scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { "" });
                scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { gameDir });
                scType.InvokeMember("WindowStyle", BindingFlags.SetProperty, null, shortcut, new object[] { 7 }); // Minimized
                if (File.Exists(exe))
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
