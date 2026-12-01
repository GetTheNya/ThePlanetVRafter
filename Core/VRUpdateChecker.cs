using System;
using System.Collections;
using System.Text;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Networking;
using ThePlanetVRafter.Config;

namespace ThePlanetVRafter.Core
{
    public enum UpdateCheckState
    {
        Idle,
        Checking,
        UpToDate,
        UpdateAvailable,
        Error
    }

    /// <summary>
    /// Checks GitHub Releases (/releases/latest — stable releases only) via UnityWebRequest.
    /// Performs one background check on startup (if enabled) and supports manual checks from Options -> VR.
    /// Zero external JSON library dependencies.
    /// </summary>
    public class VRUpdateChecker : MonoBehaviour
    {
        private const float StartupCheckDelaySeconds = 1.5f;
        private const float ManualCheckCooldownSeconds = 5.0f;
        private const int RequestTimeoutSeconds = 10;

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRUpdateChecker? _instance;

        public static UpdateCheckState State { get; private set; } = UpdateCheckState.Idle;
        public static string CurrentVersion => MyPluginInfo.PLUGIN_VERSION;
        public static string? LatestVersion { get; private set; }
        public static string? LatestReleaseUrl { get; private set; }
        public static string StatusSummary { get; private set; } = "Not checked yet";

        public static event Action? OnStatusChanged;

        private bool _isChecking;
        private float _lastCheckTime = float.NegativeInfinity;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            State = UpdateCheckState.Idle;
            LatestVersion = null;
            LatestReleaseUrl = null;
            StatusSummary = "Not checked yet";

            if (_go == null)
            {
                _go = new GameObject("VRUpdateChecker");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRUpdateChecker>();
            }

            if (VRConfig.CheckForUpdates != null && VRConfig.CheckForUpdates.Value)
            {
                _instance!.StartCoroutine(_instance.StartupCheckRoutine());
            }
            else
            {
                StatusSummary = "Auto-check disabled";
                NotifyChanged();
            }
        }

        public static void Shutdown()
        {
            OnStatusChanged = null;
            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        public static void CheckNow()
        {
            if (_instance == null || _instance._isChecking)
                return;

            if (Time.unscaledTime - _instance._lastCheckTime < ManualCheckCooldownSeconds && State != UpdateCheckState.Idle)
                return;

            _instance.StartCoroutine(_instance.RunCheckCoroutine());
        }

        public static void OpenReleasesPage()
        {
            string url = !string.IsNullOrEmpty(LatestReleaseUrl)
                ? LatestReleaseUrl!
                : $"https://github.com/{MyPluginInfo.GITHUB_REPO}/releases";

            if (url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            {
                Application.OpenURL(url);
            }
        }

        private IEnumerator StartupCheckRoutine()
        {
            yield return new WaitForSecondsRealtime(StartupCheckDelaySeconds);
            yield return RunCheckCoroutine();
        }

        private IEnumerator RunCheckCoroutine()
        {
            if (string.IsNullOrWhiteSpace(MyPluginInfo.GITHUB_REPO))
                yield break;

            _isChecking = true;
            _lastCheckTime = Time.unscaledTime;
            State = UpdateCheckState.Checking;
            StatusSummary = "Checking GitHub...";
            NotifyChanged();

            string apiUrl = $"https://api.github.com/repos/{MyPluginInfo.GITHUB_REPO}/releases/latest";

            using (var req = UnityWebRequest.Get(apiUrl))
            {
                req.timeout = RequestTimeoutSeconds;
                req.SetRequestHeader("User-Agent", $"ThePlanetVRafter/{MyPluginInfo.PLUGIN_VERSION}");
                req.SetRequestHeader("Accept", "application/vnd.github+json");

                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    if (req.responseCode == 404)
                    {
                        State = UpdateCheckState.UpToDate;
                        StatusSummary = "No releases published yet";
                        _log?.LogInfo("[VRUpdateChecker] GitHub returned 404 (no published releases yet).");
                    }
                    else
                    {
                        State = UpdateCheckState.Error;
                        StatusSummary = req.responseCode > 0 ? $"Check failed (HTTP {req.responseCode})" : "Check failed (offline)";
                        _log?.LogWarning($"[VRUpdateChecker] Update check failed: {req.error} (HTTP {req.responseCode})");
                    }
                }
                else
                {
                    string json = req.downloadHandler != null ? req.downloadHandler.text : string.Empty;
                    if (!TryExtractTopLevelJsonString(json, "tag_name", out string tagName) ||
                        !TryParseSemVer(tagName, out Version? latestVer))
                    {
                        State = UpdateCheckState.Error;
                        StatusSummary = "Invalid release data";
                        _log?.LogWarning("[VRUpdateChecker] Could not parse 'tag_name' from GitHub release response.");
                    }
                    else
                    {
                        LatestVersion = tagName.TrimStart('v', 'V');

                        if (TryExtractTopLevelJsonString(json, "html_url", out string htmlUrl) &&
                            htmlUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                        {
                            LatestReleaseUrl = htmlUrl;
                        }
                        else
                        {
                            LatestReleaseUrl = $"https://github.com/{MyPluginInfo.GITHUB_REPO}/releases/latest";
                        }

                        bool parsedCurrent = TryParseSemVer(MyPluginInfo.PLUGIN_VERSION, out Version? currentVer);
                        if (parsedCurrent && latestVer!.CompareTo(currentVer!) > 0)
                        {
                            State = UpdateCheckState.UpdateAvailable;
                            StatusSummary = $"New version: v{LatestVersion}";
                            _log?.LogInfo($"[VRUpdateChecker] Update available: v{LatestVersion} (current: v{MyPluginInfo.PLUGIN_VERSION}) -> {LatestReleaseUrl}");
                        }
                        else
                        {
                            State = UpdateCheckState.UpToDate;
                            StatusSummary = "Up to date";
                            _log?.LogInfo($"[VRUpdateChecker] Mod is up to date (current: v{MyPluginInfo.PLUGIN_VERSION}, latest: v{LatestVersion}).");
                        }
                    }
                }
            }

            _isChecking = false;
            NotifyChanged();
        }

        private static void NotifyChanged()
        {
            try
            {
                OnStatusChanged?.Invoke();
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRUpdateChecker] Listener error: {ex.Message}");
            }
        }

        private static bool TryParseSemVer(string raw, out Version? version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(raw))
                return false;

            string cleaned = raw.Trim();
            if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(1);
            }

            int suffixIdx = cleaned.IndexOfAny(new[] { '-', '+' });
            if (suffixIdx >= 0)
            {
                cleaned = cleaned.Substring(0, suffixIdx);
            }

            // Ensure at least major.minor.patch
            int dotCount = 0;
            for (int i = 0; i < cleaned.Length; i++)
            {
                if (cleaned[i] == '.') dotCount++;
            }
            if (dotCount == 1)
            {
                cleaned += ".0";
            }

            return Version.TryParse(cleaned, out version);
        }

        /// <summary>
        /// Extracts a string property strictly at JSON object depth 1, ignoring nested objects
        /// such as "author": { "html_url": "..." } or "assets": [...].
        /// </summary>
        private static bool TryExtractTopLevelJsonString(string json, string targetKey, out string value)
        {
            value = string.Empty;
            if (string.IsNullOrEmpty(json))
                return false;

            int len = json.Length;
            int depth = 0;
            int i = 0;

            while (i < len)
            {
                char c = json[i];
                if (c == '{' || c == '[')
                {
                    depth++;
                    i++;
                }
                else if (c == '}' || c == ']')
                {
                    depth--;
                    i++;
                }
                else if (c == '"')
                {
                    if (!TryReadJsonString(json, ref i, out string token))
                        return false;

                    if (depth == 1)
                    {
                        SkipWhitespace(json, ref i);
                        if (i < len && json[i] == ':')
                        {
                            i++;
                            SkipWhitespace(json, ref i);
                            if (string.Equals(token, targetKey, StringComparison.Ordinal) &&
                                i < len && json[i] == '"')
                            {
                                return TryReadJsonString(json, ref i, out value);
                            }
                        }
                    }
                }
                else
                {
                    i++;
                }
            }

            return false;
        }

        private static void SkipWhitespace(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i]))
            {
                i++;
            }
        }

        private static bool TryReadJsonString(string json, ref int index, out string result)
        {
            result = string.Empty;
            if (index >= json.Length || json[index] != '"')
                return false;

            index++; // skip opening quote
            var sb = new StringBuilder(64);
            while (index < json.Length)
            {
                char c = json[index++];
                if (c == '"')
                {
                    result = sb.ToString();
                    return true;
                }
                if (c == '\\' && index < json.Length)
                {
                    char esc = json[index++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        default: sb.Append(esc); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }

            return false;
        }
    }
}
