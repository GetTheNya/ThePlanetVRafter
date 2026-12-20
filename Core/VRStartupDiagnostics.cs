using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx.Logging;
using UnityEngine;

namespace ThePlanetVRafter.Core
{
    public enum VrStageStatus
    {
        Ok,
        Info,
        Skipped,
        Warning,
        Failed
    }

    public enum VrVersionRelation
    {
        Match,
        GameNewer,
        GameOlder,
        Unknown
    }

    public enum VrStartupOutcome
    {
        NotAttempted,
        Ok,
        SkippedNoVrFlag,
        Failed
    }

    public sealed class VrDiagnosticStep
    {
        public string Stage { get; }
        public VrStageStatus Status { get; }
        public string Summary { get; }
        public string? Detail { get; }
        public string? Recommendation { get; }

        public VrDiagnosticStep(
            string stage,
            VrStageStatus status,
            string summary,
            string? detail = null,
            string? recommendation = null)
        {
            Stage = stage;
            Status = status;
            Summary = summary;
            Detail = detail;
            Recommendation = recommendation;
        }
    }

    /// <summary>
    /// Stores read-only pre-flight checks and runtime VR startup stages
    /// so flat-mode UI and bug reports can display exact failure points.
    /// </summary>
    public static class VRStartupDiagnostics
    {
        private const uint RrfRtRegSz = 0x00000002u;
        private const uint RrfRtRegExpandSz = 0x00000004u;
        private const uint RrfSubkeyWow6464Key = 0x00010000u;
        private static readonly IntPtr HkeyLocalMachine = new IntPtr(unchecked((int)0x80000002));

        private static readonly string[] CriticalManagedDlls =
        {
            "ThePlanetVRafter.dll",
            "Unity.XR.CoreUtils.dll",
            "Unity.XR.Management.dll",
            "Unity.XR.OpenXR.dll",
            "UnityEngine.SpatialTracking.dll"
        };

        private static readonly string[] OptionalManagedDlls =
        {
            "Unity.XR.OpenXR.Features.MetaQuestSupport.dll",
            "Unity.XR.OpenXR.Features.OculusQuestSupport.dll"
        };

        private static readonly List<VrDiagnosticStep> s_Steps = new List<VrDiagnosticStep>();

        public static IReadOnlyList<VrDiagnosticStep> Steps => s_Steps;
        public static VrStartupOutcome Outcome { get; private set; } = VrStartupOutcome.NotAttempted;
        public static VrStageStatus OverallStatus { get; private set; } = VrStageStatus.Info;
        public static int WarningCount { get; private set; }
        public static int FailureCount { get; private set; }
        public static bool HasCriticalFailure => FailureCount > 0;
        public static bool RunBatExists { get; private set; }
        public static string? DetectedRuntime { get; private set; }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegGetValueW")]
        private static extern int RegGetValue(
            IntPtr hkey,
            string? lpSubKey,
            string? lpValue,
            uint dwFlags,
            out uint pdwType,
            StringBuilder? pvData,
            ref uint pcbData);

        public static void Reset()
        {
            s_Steps.Clear();
            Outcome = VrStartupOutcome.NotAttempted;
            OverallStatus = VrStageStatus.Info;
            WarningCount = 0;
            FailureCount = 0;
            RunBatExists = false;
            DetectedRuntime = null;
        }

        public static void SetOutcome(VrStartupOutcome outcome)
        {
            Outcome = outcome;
        }

        public static void SetDetectedRuntime(string? runtimeInfo)
        {
            if (!string.IsNullOrWhiteSpace(runtimeInfo))
            {
                DetectedRuntime = runtimeInfo;
            }
        }

        public static void RecordStep(
            string stage,
            VrStageStatus status,
            string summary,
            ManualLogSource? log = null,
            string? detail = null,
            string? recommendation = null)
        {
            s_Steps.Add(new VrDiagnosticStep(stage, status, summary, detail, recommendation));

            if (status == VrStageStatus.Warning)
            {
                WarningCount++;
            }
            else if (status == VrStageStatus.Failed)
            {
                FailureCount++;
            }

            if (GetSeverity(status) > GetSeverity(OverallStatus))
            {
                OverallStatus = status;
            }

            if (log == null)
                return;

            string line = string.IsNullOrWhiteSpace(detail)
                ? $"[VRDiag] [{status}] {stage}: {summary}"
                : $"[VRDiag] [{status}] {stage}: {summary} | {detail}";

            if (status == VrStageStatus.Failed)
                log.LogError(line);
            else if (status == VrStageStatus.Warning)
                log.LogWarning(line);
            else
                log.LogInfo(line);
        }

        public static void RunPreFlightChecks(
            string pluginLocation,
            bool hasVrArg,
            bool requireVrFlag,
            ManualLogSource log)
        {
            Reset();

            string pluginDir = Path.GetDirectoryName(pluginLocation) ?? AppDomain.CurrentDomain.BaseDirectory;
            string dataPath = Application.dataPath;
            string? gameRoot = Directory.GetParent(dataPath)?.FullName;
            RunBatExists = !string.IsNullOrEmpty(gameRoot) && File.Exists(Path.Combine(gameRoot, "Run_PlanetCrafter_VR.bat"));

            CheckGameVersion(log);
            CheckManagedFiles(pluginDir, log);
            CheckAssetBundles(pluginDir, log);
            CheckGameXrFiles(dataPath, log);
            CheckBootConfig(dataPath, log);
            CheckOpenXrEnvironment(log);
            CheckLaunchFlag(hasVrArg, requireVrFlag, log);
        }

        public static void RecordSkippedRuntimeStages(ManualLogSource log)
        {
            const string reason = "Skipped (flat mode — launched without -vr).";
            RecordStep("Native Loader", VrStageStatus.Skipped, reason, log);
            RecordStep("Harmony Patches", VrStageStatus.Skipped, reason, log);
            RecordStep("OpenXR Loader", VrStageStatus.Skipped, reason, log);
            RecordStep("XR Subsystems", VrStageStatus.Skipped, reason, log);
        }

        public static string GetBadgeHeadline()
        {
            if (HasCriticalFailure)
            {
                for (int i = 0; i < s_Steps.Count; i++)
                {
                    if (s_Steps[i].Status == VrStageStatus.Failed)
                        return $"VR Error: {s_Steps[i].Stage}";
                }
                return "VR Startup Failed";
            }

            if (Outcome == VrStartupOutcome.SkippedNoVrFlag)
            {
                return WarningCount > 0
                    ? $"{MyPluginInfo.PLUGIN_NAME} • {WarningCount} warning(s)"
                    : $"{MyPluginInfo.PLUGIN_NAME} Ready";
            }

            return Outcome == VrStartupOutcome.Failed
                ? "VR Startup Failed"
                : MyPluginInfo.PLUGIN_NAME;
        }

        public static string GetBadgeSubtitle()
        {
            if (Outcome == VrStartupOutcome.SkippedNoVrFlag)
            {
                return RunBatExists
                    ? "Flat mode: pass -vr or run Run_PlanetCrafter_VR.bat"
                    : "Flat mode: add -vr to Steam Launch Options";
            }

            if (HasCriticalFailure || Outcome == VrStartupOutcome.Failed)
            {
                return "Fell back to flat mode • Open Status Log for details";
            }

            return "Open Status Log for details";
        }

        public static string BuildPlainTextReport()
        {
            var sb = new StringBuilder(1024);
            sb.AppendLine($"=== {MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION} Diagnostics ===");
            sb.AppendLine($"Game version: {GetSafeGameVersion()} (supported: {MyPluginInfo.SUPPORTED_GAME_VERSION})");
            sb.AppendLine($"Outcome: {Outcome} | Overall: {OverallStatus} | Errors: {FailureCount} | Warnings: {WarningCount}");
            if (!string.IsNullOrWhiteSpace(DetectedRuntime))
            {
                sb.AppendLine($"OpenXR runtime: {DetectedRuntime}");
            }
            sb.AppendLine();

            for (int i = 0; i < s_Steps.Count; i++)
            {
                var step = s_Steps[i];
                sb.AppendLine($"[{FormatStatusTag(step.Status)}] {step.Stage}: {step.Summary}");
                if (!string.IsNullOrWhiteSpace(step.Detail))
                {
                    sb.AppendLine($"    Detail: {step.Detail}");
                }
                if (!string.IsNullOrWhiteSpace(step.Recommendation))
                {
                    sb.AppendLine($"    Fix: {step.Recommendation}");
                }
            }

            sb.AppendLine();
            sb.AppendLine("Full log: BepInEx/LogOutput.log");
            return sb.ToString();
        }

        public static string FormatStatusTag(VrStageStatus status)
        {
            return status switch
            {
                VrStageStatus.Ok => "OK",
                VrStageStatus.Info => "INFO",
                VrStageStatus.Skipped => "SKIP",
                VrStageStatus.Warning => "WARN",
                VrStageStatus.Failed => "FAIL",
                _ => "INFO"
            };
        }

        public static VrVersionRelation CompareVersions(string installed, string supported)
        {
            if (string.IsNullOrWhiteSpace(installed) || string.IsNullOrWhiteSpace(supported))
            {
                return string.Equals(installed, supported, StringComparison.OrdinalIgnoreCase)
                    ? VrVersionRelation.Match
                    : VrVersionRelation.Unknown;
            }

            if (TryNormalizeVersion(installed, out Version? installedVersion) &&
                TryNormalizeVersion(supported, out Version? supportedVersion))
            {
                int comparison = installedVersion!.CompareTo(supportedVersion!);
                if (comparison == 0)
                    return VrVersionRelation.Match;

                return comparison > 0
                    ? VrVersionRelation.GameNewer
                    : VrVersionRelation.GameOlder;
            }

            return string.Equals(installed.Trim(), supported.Trim(), StringComparison.OrdinalIgnoreCase)
                ? VrVersionRelation.Match
                : VrVersionRelation.Unknown;
        }

        private static void CheckGameVersion(ManualLogSource log)
        {
            string gameVer = GetSafeGameVersion();
            string supportedVer = MyPluginInfo.SUPPORTED_GAME_VERSION;
            VrVersionRelation relation = CompareVersions(gameVer, supportedVer);

            if (relation == VrVersionRelation.Match)
            {
                RecordStep("Game Version", VrStageStatus.Ok, $"Matches supported build v{supportedVer}.", log);
            }
            else if (relation == VrVersionRelation.GameNewer)
            {
                RecordStep(
                    "Game Version",
                    VrStageStatus.Warning,
                    $"Game v{gameVer} is newer than supported v{supportedVer}.",
                    log,
                    recommendation: "Some VR features may break after a game update. Check for a newer mod release.");
            }
            else if (relation == VrVersionRelation.GameOlder)
            {
                RecordStep(
                    "Game Version",
                    VrStageStatus.Warning,
                    $"Game v{gameVer} is older than supported v{supportedVer}.",
                    log,
                    recommendation: "Update The Planet Crafter in Steam to match the mod build.");
            }
            else
            {
                RecordStep(
                    "Game Version",
                    VrStageStatus.Warning,
                    $"Could not compare game v{gameVer} with supported v{supportedVer}.",
                    log,
                    recommendation: "Verify both your game and mod versions.");
            }
        }

        private static void CheckManagedFiles(string pluginDir, ManualLogSource log)
        {
            var missingCritical = new List<string>();
            var missingOptional = new List<string>();

            for (int i = 0; i < CriticalManagedDlls.Length; i++)
            {
                string file = CriticalManagedDlls[i];
                if (!FileExistsAndNonEmpty(Path.Combine(pluginDir, file)))
                {
                    missingCritical.Add(file);
                }
            }

            for (int i = 0; i < OptionalManagedDlls.Length; i++)
            {
                string file = OptionalManagedDlls[i];
                if (!FileExistsAndNonEmpty(Path.Combine(pluginDir, file)))
                {
                    missingOptional.Add(file);
                }
            }

            if (missingCritical.Count > 0)
            {
                string detail = "Missing/empty critical: " + string.Join(", ", missingCritical);
                if (missingOptional.Count > 0)
                    detail += " | Missing optional: " + string.Join(", ", missingOptional);

                RecordStep(
                    "Mod Managed DLLs",
                    VrStageStatus.Failed,
                    $"{missingCritical.Count} critical DLL(s) missing or empty.",
                    log,
                    detail,
                    "Reinstall the full mod archive into BepInEx/plugins/ThePlanetVRafter and check antivirus quarantine.");
            }
            else if (missingOptional.Count > 0)
            {
                RecordStep(
                    "Mod Managed DLLs",
                    VrStageStatus.Warning,
                    $"{missingOptional.Count} optional Quest/Oculus DLL(s) missing.",
                    log,
                    "Missing/empty: " + string.Join(", ", missingOptional),
                    "Reinstall the full mod archive if you use Meta/Oculus features.");
            }
            else
            {
                RecordStep(
                    "Mod Managed DLLs",
                    VrStageStatus.Ok,
                    $"All {CriticalManagedDlls.Length + OptionalManagedDlls.Length} plugin DLLs present.",
                    log,
                    pluginDir);
            }
        }

        private static void CheckAssetBundles(string pluginDir, ManualLogSource log)
        {
            string[] bundles =
            {
                VRAssetBundles.ShadersBundle,
                VRAssetBundles.ControllersBundle
            };

            var missing = new List<string>();
            for (int i = 0; i < bundles.Length; i++)
            {
                string? path = VRAssetBundles.ResolveBundlePath(pluginDir, bundles[i]);
                if (string.IsNullOrEmpty(path) || !FileExistsAndNonEmpty(path))
                {
                    missing.Add(bundles[i]);
                }
            }

            if (missing.Count > 0)
            {
                RecordStep(
                    "AssetBundles",
                    VrStageStatus.Warning,
                    $"{missing.Count} AssetBundle(s) missing or empty.",
                    log,
                    "Missing: " + string.Join(", ", missing),
                    "Reinstall the mod archive so controller models and XR shaders load correctly.");
            }
            else
            {
                RecordStep(
                    "AssetBundles",
                    VrStageStatus.Ok,
                    "Shaders and controllers bundles found (not loaded in flat mode).",
                    log);
            }
        }

        private static void CheckGameXrFiles(string dataPath, ManualLogSource log)
        {
            string pluginsDir = Path.Combine(dataPath, "Plugins");
            string manifestPath = Path.Combine(dataPath, "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json");

            var issues = new List<string>();
            if (!FileExistsAndNonEmpty(Path.Combine(pluginsDir, "openxr_loader.dll")))
                issues.Add("Plugins/openxr_loader.dll missing or empty");
            if (!FileExistsAndNonEmpty(Path.Combine(pluginsDir, "UnityOpenXR.dll")))
                issues.Add("Plugins/UnityOpenXR.dll missing or empty");

            string? manifestVersion = null;
            if (!FileExistsAndNonEmpty(manifestPath))
            {
                issues.Add("UnitySubsystems/UnityOpenXR/UnitySubsystemsManifest.json missing or empty");
            }
            else
            {
                try
                {
                    string json = File.ReadAllText(manifestPath);
                    bool validStructure =
                        json.IndexOf('{') >= 0 &&
                        json.IndexOf('}') >= 0 &&
                        json.IndexOf("\"libraryName\"", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        json.IndexOf("UnityOpenXR", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        json.IndexOf("OpenXR Display", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        json.IndexOf("OpenXR Input", StringComparison.OrdinalIgnoreCase) >= 0;

                    if (!validStructure)
                    {
                        issues.Add("UnitySubsystemsManifest.json is missing required OpenXR entries");
                    }
                    else
                    {
                        manifestVersion = TryExtractJsonStringValue(json, "version");
                    }
                }
                catch (Exception ex)
                {
                    issues.Add($"Could not read UnitySubsystemsManifest.json ({ex.GetType().Name})");
                }
            }

            if (issues.Count > 0)
            {
                RecordStep(
                    "OpenXR Game Files",
                    VrStageStatus.Failed,
                    $"{issues.Count} OpenXR file issue(s) detected in Planet Crafter_Data.",
                    log,
                    string.Join(" | ", issues),
                    "Reinstall the mod archive (make sure Planet Crafter_Data files are copied).");
            }
            else
            {
                string summary = string.IsNullOrEmpty(manifestVersion)
                    ? "Native OpenXR DLLs and subsystem manifest are valid."
                    : $"Native OpenXR DLLs and manifest v{manifestVersion} are valid.";
                RecordStep("OpenXR Game Files", VrStageStatus.Ok, summary, log);
            }
        }

        private static void CheckBootConfig(string dataPath, ManualLogSource log)
        {
            string bootConfigPath = Path.Combine(dataPath, "boot.config");
            if (!File.Exists(bootConfigPath))
            {
                RecordStep(
                    "boot.config",
                    VrStageStatus.Failed,
                    "Planet Crafter_Data/boot.config is missing.",
                    log,
                    bootConfigPath,
                    "Verify game files in Steam, then reinstall the mod archive.");
                return;
            }

            try
            {
                string[] lines = File.ReadAllLines(bootConfigPath);
                string? foundValue = null;

                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = lines[i].Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith("#") || trimmed.StartsWith(";"))
                        continue;

                    int eq = trimmed.IndexOf('=');
                    if (eq <= 0)
                        continue;

                    string key = trimmed.Substring(0, eq).Trim();
                    if (string.Equals(key, "xrsdk-pre-init-library", StringComparison.OrdinalIgnoreCase))
                    {
                        foundValue = trimmed.Substring(eq + 1).Trim();
                        break;
                    }
                }

                if (string.Equals(foundValue, "UnityOpenXR", StringComparison.OrdinalIgnoreCase))
                {
                    RecordStep(
                        "boot.config",
                        VrStageStatus.Ok,
                        "Contains xrsdk-pre-init-library=UnityOpenXR.",
                        log);
                }
                else if (foundValue == null)
                {
                    RecordStep(
                        "boot.config",
                        VrStageStatus.Failed,
                        "Missing 'xrsdk-pre-init-library=UnityOpenXR' entry.",
                        log,
                        bootConfigPath,
                        "A Steam update or file verification may have overwritten boot.config. Reinstall the mod archive.");
                }
                else
                {
                    RecordStep(
                        "boot.config",
                        VrStageStatus.Failed,
                        $"Unexpected xrsdk-pre-init-library value: '{foundValue}'.",
                        log,
                        "Expected: UnityOpenXR",
                        "Reinstall the mod archive to restore the VR boot.config entry.");
                }
            }
            catch (Exception ex)
            {
                RecordStep(
                    "boot.config",
                    VrStageStatus.Warning,
                    $"Could not read boot.config ({ex.GetType().Name}).",
                    log,
                    ex.Message);
            }
        }

        private static void CheckOpenXrEnvironment(ManualLogSource log)
        {
            string? source = null;
            string? runtimeJson = null;

            try
            {
                string? envPath = Environment.GetEnvironmentVariable("XR_RUNTIME_JSON");
                if (!string.IsNullOrWhiteSpace(envPath))
                {
                    source = "XR_RUNTIME_JSON";
                    runtimeJson = envPath.Trim();
                }
                else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    string? regPath = TryReadActiveRuntimeFromRegistry();
                    if (!string.IsNullOrWhiteSpace(regPath))
                    {
                        source = "Registry ActiveRuntime";
                        runtimeJson = regPath!.Trim();
                    }
                }
            }
            catch (Exception ex)
            {
                RecordStep(
                    "OpenXR Runtime",
                    VrStageStatus.Warning,
                    $"Could not inspect OpenXR runtime ({ex.GetType().Name}).",
                    log,
                    ex.Message,
                    "Make sure SteamVR, Virtual Desktop VDXR, or Meta Quest Link is installed and active.");
                return;
            }

            if (string.IsNullOrWhiteSpace(runtimeJson))
            {
                RecordStep(
                    "OpenXR Runtime",
                    VrStageStatus.Warning,
                    "No active OpenXR runtime found in XR_RUNTIME_JSON or registry.",
                    log,
                    recommendation: "Install and set an active OpenXR runtime (SteamVR, Virtual Desktop VDXR, or Meta Quest Link).");
                return;
            }

            DetectedRuntime = runtimeJson;

            if (File.Exists(runtimeJson))
            {
                RecordStep(
                    "OpenXR Runtime",
                    VrStageStatus.Ok,
                    $"Active runtime JSON found ({source}).",
                    log,
                    runtimeJson);
            }
            else
            {
                RecordStep(
                    "OpenXR Runtime",
                    VrStageStatus.Warning,
                    $"Configured runtime JSON does not exist on disk ({source}).",
                    log,
                    runtimeJson,
                    "The previous VR runtime may have been uninstalled. Re-activate OpenXR in SteamVR, VDXR, or Meta Quest Link.");
            }
        }

        private static void CheckLaunchFlag(bool hasVrArg, bool requireVrFlag, ManualLogSource log)
        {
            if (requireVrFlag && !hasVrArg)
            {
                string rec = RunBatExists
                    ? "Run Run_PlanetCrafter_VR.bat, or add -vr to Steam Launch Options."
                    : "Add -vr to Steam Launch Options to start in VR.";

                RecordStep(
                    "Launch Flag (-vr)",
                    VrStageStatus.Info,
                    "Launched in flat mode without -vr flag.",
                    log,
                    recommendation: rec);
            }
            else if (hasVrArg)
            {
                RecordStep("Launch Flag (-vr)", VrStageStatus.Ok, "-vr launch flag detected.", log);
            }
            else
            {
                RecordStep("Launch Flag (-vr)", VrStageStatus.Ok, "RequireVrFlag is disabled in config; VR launch forced.", log);
            }
        }

        private static string? TryReadActiveRuntimeFromRegistry()
        {
            var buffer = new StringBuilder(1024);
            uint sizeBytes = (uint)(buffer.Capacity * 2);
            uint flags = RrfRtRegSz | RrfRtRegExpandSz | RrfSubkeyWow6464Key;

            int result = RegGetValue(
                HkeyLocalMachine,
                @"SOFTWARE\Khronos\OpenXR\1",
                "ActiveRuntime",
                flags,
                out _,
                buffer,
                ref sizeBytes);

            return result == 0 && buffer.Length > 0 ? buffer.ToString() : null;
        }

        private static string? TryExtractJsonStringValue(string json, string key)
        {
            string pattern = "\"" + key + "\"";
            int keyIdx = json.IndexOf(pattern, StringComparison.OrdinalIgnoreCase);
            if (keyIdx < 0)
                return null;

            int colonIdx = json.IndexOf(':', keyIdx + pattern.Length);
            if (colonIdx < 0)
                return null;

            int openQuote = json.IndexOf('"', colonIdx + 1);
            if (openQuote < 0)
                return null;

            int closeQuote = json.IndexOf('"', openQuote + 1);
            if (closeQuote < 0)
                return null;

            return json.Substring(openQuote + 1, closeQuote - openQuote - 1).Trim();
        }

        private static bool FileExistsAndNonEmpty(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists && info.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryNormalizeVersion(string raw, out Version? version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string cleaned = raw.Trim();
            if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(1);
            }

            int suffixIndex = cleaned.IndexOfAny(new[] { '-', '+', ' ' });
            if (suffixIndex >= 0)
            {
                cleaned = cleaned.Substring(0, suffixIndex);
            }

            int dotCount = 0;
            for (int i = 0; i < cleaned.Length; i++)
            {
                if (cleaned[i] == '.') dotCount++;
            }
            while (dotCount < 3)
            {
                cleaned += ".0";
                dotCount++;
            }

            return Version.TryParse(cleaned, out version);
        }

        private static int GetSeverity(VrStageStatus status)
        {
            return status switch
            {
                VrStageStatus.Failed => 4,
                VrStageStatus.Warning => 3,
                VrStageStatus.Info => 2,
                VrStageStatus.Ok => 1,
                _ => 0
            };
        }

        private static string GetSafeGameVersion()
        {
            return string.IsNullOrWhiteSpace(Application.version) ? "unknown" : Application.version.Trim();
        }
    }
}