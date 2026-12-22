using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ThePlanetVRafter.Installer
{
    public sealed class InstallerUpdateInfo
    {
        public Version Version { get; set; }
        public string AssetName { get; set; }
        public string DownloadUrl { get; set; }
        public long ExpectedSize { get; set; }
        public string ExpectedDigest { get; set; }
        public string ReleaseTag { get; set; }

        public string VersionString => $"{Version.Major}.{Version.Minor}.{Version.Build}";
    }

    public static class InstallerUpdateService
    {
        private static readonly Regex InstallerAssetRegex =
            new Regex(@"^ThePlanetVRafter-Installer-v?(\d+\.\d+\.\d+)\.exe$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly HttpClient Http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ThePlanetVRafter-Installer/1.0");
            return client;
        }

        public static Version GetCurrentVersion()
        {
            Version v = Assembly.GetExecutingAssembly().GetName().Version;
            if (v == null)
                return new Version(1, 0, 0);
            return new Version(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));
        }

        public static string GetCurrentVersionString()
        {
            Version v = GetCurrentVersion();
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }

        public static string GetCurrentExecutablePath()
        {
            try
            {
                using (Process current = Process.GetCurrentProcess())
                {
                    string path = current.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path))
                        return Path.GetFullPath(path);
                }
            }
            catch { }

            string location = Assembly.GetExecutingAssembly().Location;
            return string.IsNullOrWhiteSpace(location) ? null : Path.GetFullPath(location);
        }

        public static async Task<InstallerUpdateInfo> CheckForUpdateAsync()
        {
            GitHubRelease[] releases = await InstallerService.GetModReleasesAsync(forceRefresh: false).ConfigureAwait(false);
            if (releases == null || releases.Length == 0)
                return null;

            Version currentVersion = GetCurrentVersion();
            InstallerUpdateInfo best = null;

            foreach (GitHubRelease release in releases)
            {
                if (release == null || release.Draft || release.Prerelease || release.Assets == null)
                    continue;

                foreach (GitHubAsset asset in release.Assets)
                {
                    string name = asset?.Name ?? "";
                    Match m = InstallerAssetRegex.Match(name);
                    if (!m.Success)
                        continue;

                    if (!Version.TryParse(m.Groups[1].Value, out Version parsed))
                        continue;

                    var normalized = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
                    if (normalized <= currentVersion)
                        continue;

                    if (best == null || normalized > best.Version)
                    {
                        best = new InstallerUpdateInfo
                        {
                            Version = normalized,
                            AssetName = name,
                            DownloadUrl = asset.BrowserDownloadUrl,
                            ExpectedSize = asset.Size,
                            ExpectedDigest = asset.Digest,
                            ReleaseTag = release.TagName
                        };
                    }
                }
            }

            return best;
        }

        public static async Task DownloadAndRestartAsync(InstallerUpdateInfo update, IProgress<string> status)
        {
            if (update == null || string.IsNullOrWhiteSpace(update.DownloadUrl))
                throw new InvalidOperationException("Invalid installer update metadata.");

            string currentExe = GetCurrentExecutablePath();
            if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
                throw new InvalidOperationException("Could not determine the path of the running installer.");

            status?.Report($"Downloading {update.AssetName}...");
            byte[] exeBytes = await DownloadAndVerifyAsync(update).ConfigureAwait(false);

            string dir = Path.GetDirectoryName(currentExe);
            string currentFileName = Path.GetFileName(currentExe);
            bool usesVersionedName = InstallerAssetRegex.IsMatch(currentFileName);

            string targetExe = usesVersionedName
                ? Path.Combine(dir, update.AssetName)
                : currentExe;

            string tempNewExe = targetExe + ".new";
            string oldExe = currentExe + ".old";

            status?.Report("Replacing installer executable...");

            // Write new file first so permission errors abort before touching the running exe
            File.WriteAllBytes(tempNewExe, exeBytes);

            bool renamedCurrent = false;
            try
            {
                if (File.Exists(oldExe))
                {
                    try { File.Delete(oldExe); }
                    catch { oldExe = currentExe + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".old"; }
                }

                // NTFS allows renaming a running executable in the same directory
                File.Move(currentExe, oldExe);
                renamedCurrent = true;

                if (!string.Equals(targetExe, currentExe, StringComparison.OrdinalIgnoreCase) && File.Exists(targetExe))
                    File.Delete(targetExe);

                File.Move(tempNewExe, targetExe);
            }
            catch
            {
                try { if (File.Exists(tempNewExe)) File.Delete(tempNewExe); } catch { }
                if (renamedCurrent && !File.Exists(currentExe) && File.Exists(oldExe))
                {
                    try { File.Move(oldExe, currentExe); } catch { }
                }
                throw;
            }

            status?.Report("Restarting installer...");
            Process.Start(new ProcessStartInfo
            {
                FileName = targetExe,
                Arguments = $"--cleanup-old \"{oldExe}\"",
                WorkingDirectory = dir,
                UseShellExecute = true
            });
        }

        public static async Task DownloadToPathAndLaunchAsync(InstallerUpdateInfo update, string targetPath)
        {
            byte[] exeBytes = await DownloadAndVerifyAsync(update).ConfigureAwait(false);
            string parent = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);

            File.WriteAllBytes(targetPath, exeBytes);

            Process.Start(new ProcessStartInfo
            {
                FileName = targetPath,
                WorkingDirectory = parent,
                UseShellExecute = true
            });
        }

        private static async Task<byte[]> DownloadAndVerifyAsync(InstallerUpdateInfo update)
        {
            byte[] bytes = await Http.GetByteArrayAsync(update.DownloadUrl).ConfigureAwait(false);

            if (update.ExpectedSize > 0 && bytes.LongLength != update.ExpectedSize)
            {
                throw new InvalidOperationException(
                    $"Download size mismatch for {update.AssetName} (expected {update.ExpectedSize} bytes, got {bytes.LongLength}).");
            }

            if (bytes.Length < 1024 || bytes[0] != 'M' || bytes[1] != 'Z')
            {
                throw new InvalidOperationException($"Downloaded file {update.AssetName} is not a valid Windows executable.");
            }

            string digest = update.ExpectedDigest?.Trim();
            const string shaPrefix = "sha256:";
            if (!string.IsNullOrEmpty(digest) && digest.StartsWith(shaPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string expectedHex = digest.Substring(shaPrefix.Length).Trim();
                string actualHex = InstallerService.ComputeSha256Hex(bytes);
                if (!string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        $"SHA256 integrity check failed for {update.AssetName}. Update aborted.");
                }
            }

            return bytes;
        }
    }
}