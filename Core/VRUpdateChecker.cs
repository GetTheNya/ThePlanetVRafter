using System;
using System.Collections;
using System.Collections.Generic;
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
    /// One published GitHub release, reduced to the fields the VR changelog popup needs.
    /// </summary>
    public readonly struct ChangelogRelease
    {
        public readonly string Tag;
        public readonly Version Version;
        public readonly string Body;
        public readonly string HtmlUrl;

        public ChangelogRelease(string tag, Version version, string body, string htmlUrl)
        {
            Tag = tag;
            Version = version;
            Body = body;
            HtmlUrl = htmlUrl;
        }

        public string DisplayVersion => Tag.TrimStart('v', 'V');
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

        private static readonly List<ChangelogRelease> s_Changelog = new List<ChangelogRelease>(8);

        /// <summary>Releases newer than the installed mod version, newest first.</summary>
        public static IReadOnlyList<ChangelogRelease> Changelog => s_Changelog;

        public static bool IsChangelogLoading { get; private set; }
        public static bool IsChangelogLoaded { get; private set; }
        public static string? ChangelogError { get; private set; }

        public static event Action? OnChangelogChanged;

        private bool _isChecking;
        private bool _isLoadingChangelog;
        private float _lastCheckTime = float.NegativeInfinity;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            State = UpdateCheckState.Idle;
            LatestVersion = null;
            LatestReleaseUrl = null;
            StatusSummary = "Not checked yet";
            s_Changelog.Clear();
            IsChangelogLoading = false;
            IsChangelogLoaded = false;
            ChangelogError = null;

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
            OnChangelogChanged = null;
            s_Changelog.Clear();
            IsChangelogLoading = false;
            IsChangelogLoaded = false;
            ChangelogError = null;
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

        /// <summary>
        /// Downloads the published release list once and keeps every release newer than
        /// the installed mod version. Safe to call repeatedly; concurrent calls are ignored.
        /// </summary>
        public static void EnsureChangelogLoaded()
        {
            if (_instance == null || _instance._isLoadingChangelog || IsChangelogLoaded)
                return;

            _instance.StartCoroutine(_instance.LoadChangelogCoroutine());
        }

        public static void RetryChangelog()
        {
            if (_instance == null || _instance._isLoadingChangelog)
                return;

            IsChangelogLoaded = false;
            ChangelogError = null;
            s_Changelog.Clear();
            NotifyChangelogChanged();
            _instance.StartCoroutine(_instance.LoadChangelogCoroutine());
        }

        public static void OpenLatestReleasePage()
        {
            OpenReleasesPage();
        }

        private IEnumerator LoadChangelogCoroutine()
        {
            if (string.IsNullOrWhiteSpace(MyPluginInfo.GITHUB_REPO))
                yield break;

            _isLoadingChangelog = true;
            IsChangelogLoading = true;
            ChangelogError = null;
            s_Changelog.Clear();
            NotifyChangelogChanged();

            string apiUrl = $"https://api.github.com/repos/{MyPluginInfo.GITHUB_REPO}/releases?per_page=100";
            List<ChangelogRelease>? releases = null;

            using (var req = UnityWebRequest.Get(apiUrl))
            {
                req.timeout = RequestTimeoutSeconds;
                req.SetRequestHeader("User-Agent", $"ThePlanetVRafter/{MyPluginInfo.PLUGIN_VERSION}");
                req.SetRequestHeader("Accept", "application/vnd.github+json");

                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    ChangelogError = req.responseCode > 0
                        ? $"Could not load changelog (HTTP {req.responseCode})."
                        : "Could not load changelog (offline).";
                    _log?.LogWarning($"[VRUpdateChecker] Changelog fetch failed: {req.error} (HTTP {req.responseCode})");
                }
                else
                {
                    string json = req.downloadHandler != null ? req.downloadHandler.text : string.Empty;
                    releases = ParseReleaseList(json, out string parseError);
                    if (releases == null)
                    {
                        ChangelogError = parseError;
                        _log?.LogWarning($"[VRUpdateChecker] Changelog parse failed: {parseError}");
                    }
                }
            }

            if (releases != null && releases.Count > 0)
            {
                // Release bodies for older versions are sometimes only a "Full Changelog"
                // link. Prefer the matching CHANGELOG.md section at the newest tag; it
                // contains the real notes for every version.
                yield return EnrichFromChangelogFile(releases);

                s_Changelog.Clear();
                s_Changelog.AddRange(releases);
                IsChangelogLoaded = true;
                _log?.LogInfo($"[VRUpdateChecker] Loaded {s_Changelog.Count} changelog release(s) newer than v{MyPluginInfo.PLUGIN_VERSION}.");
            }

            _isLoadingChangelog = false;
            IsChangelogLoading = false;
            NotifyChangelogChanged();
        }

        private IEnumerator EnrichFromChangelogFile(List<ChangelogRelease> releases)
        {
            string tag = releases[0].Tag;
            if (string.IsNullOrWhiteSpace(tag))
                yield break;

            string rawUrl =
                $"https://raw.githubusercontent.com/{MyPluginInfo.GITHUB_REPO}/{Uri.EscapeDataString(tag)}/CHANGELOG.md";
            int replaced = 0;

            using (var req = UnityWebRequest.Get(rawUrl))
            {
                req.timeout = RequestTimeoutSeconds;
                req.SetRequestHeader("User-Agent", $"ThePlanetVRafter/{MyPluginInfo.PLUGIN_VERSION}");

                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    _log?.LogInfo($"[VRUpdateChecker] CHANGELOG.md at {tag} unavailable; using release bodies. ({req.responseCode})");
                    yield break;
                }

                string markdown = req.downloadHandler != null ? req.downloadHandler.text : string.Empty;
                var sections = ParseChangelogSections(markdown);
                if (sections.Count == 0)
                    yield break;

                for (int i = 0; i < releases.Count; i++)
                {
                    if (sections.TryGetValue(releases[i].Version, out string? body) &&
                        !string.IsNullOrWhiteSpace(body))
                    {
                        releases[i] = new ChangelogRelease(
                            releases[i].Tag,
                            releases[i].Version,
                            body!,
                            releases[i].HtmlUrl);
                        replaced++;
                    }
                }
            }

            _log?.LogInfo($"[VRUpdateChecker] Enriched {replaced} release note(s) from CHANGELOG.md at {tag}.");
        }

        private static List<ChangelogRelease>? ParseReleaseList(string json, out string error)
        {
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(json))
            {
                error = "GitHub returned an empty release list.";
                return null;
            }

            json = json.TrimStart('\uFEFF');

            var rawReleases = new List<RawRelease>(32);
            if (!GitHubReleaseJson.TryParseReleaseArray(json, rawReleases))
            {
                error = "Could not read release data.";
                string preview = json.Length > 160 ? json.Substring(0, 160) : json;
                _log?.LogWarning($"[VRUpdateChecker] Release list JSON could not be parsed: {preview}");
                return null;
            }

            bool hasCurrent = TryParseSemVer(MyPluginInfo.PLUGIN_VERSION, out Version? currentVer);

            var collected = new List<ChangelogRelease>(rawReleases.Count);
            for (int i = 0; i < rawReleases.Count; i++)
            {
                RawRelease release = rawReleases[i];
                if (release.Draft || release.Prerelease)
                    continue;

                if (!TryParseSemVer(release.Tag, out Version? releaseVer))
                    continue;

                // Accumulate every published stable release newer than the installed build.
                if (hasCurrent && releaseVer!.CompareTo(currentVer!) <= 0)
                    continue;

                collected.Add(new ChangelogRelease(
                    release.Tag.Trim(),
                    releaseVer!,
                    release.Body,
                    release.HtmlUrl));
            }

            collected.Sort((a, b) => b.Version.CompareTo(a.Version));

            if (collected.Count == 0)
            {
                error = "No changelog entries newer than your installed version were found.";
                return null;
            }

            return collected;
        }

        /// <summary>
        /// Splits a CHANGELOG.md into version sections such as "## [0.3.0]".
        /// </summary>
        private static Dictionary<Version, string> ParseChangelogSections(string markdown)
        {
            var sections = new Dictionary<Version, string>();
            if (string.IsNullOrWhiteSpace(markdown))
                return sections;

            string normalized = markdown
                .Replace("\r\n", "\n")
                .Replace('\r', '\n');

            string[] lines = normalized.Split('\n');
            Version? currentVersion = null;
            var body = new StringBuilder(2048);

            void Commit()
            {
                if (currentVersion == null)
                    return;

                string text = body.ToString().Trim('\n', ' ', '\t');
                if (text.Length > 0)
                {
                    sections[currentVersion] = text;
                }
                body.Clear();
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmedStart = line.TrimStart();

                if (trimmedStart.StartsWith("## ", StringComparison.Ordinal) &&
                    !trimmedStart.StartsWith("### ", StringComparison.Ordinal))
                {
                    Commit();
                    currentVersion = TryParseHeadingVersion(trimmedStart, out Version? headingVersion)
                        ? headingVersion
                        : null;
                    continue;
                }

                if (currentVersion != null)
                {
                    body.Append(line).Append('\n');
                }
            }

            Commit();
            return sections;
        }

        private static bool TryParseHeadingVersion(string heading, out Version? version)
        {
            version = null;

            string text = heading.Trim();
            if (text.StartsWith("##", StringComparison.Ordinal))
                text = text.Substring(2).Trim();

            if (text.StartsWith("[", StringComparison.Ordinal))
            {
                int close = text.IndexOf(']');
                if (close > 1)
                {
                    text = text.Substring(1, close - 1).Trim();
                }
            }
            else
            {
                int cut = text.IndexOfAny(new[] { ' ', '\t', '-', '(', '—' });
                if (cut > 0)
                {
                    text = text.Substring(0, cut).Trim();
                }
            }

            return TryParseSemVer(text, out version);
        }

        private static void NotifyChangelogChanged()
        {
            try
            {
                OnChangelogChanged?.Invoke();
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRUpdateChecker] Changelog listener error: {ex.Message}");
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
