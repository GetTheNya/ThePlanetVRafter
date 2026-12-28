using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Logging;
using UnityEngine;

namespace ThePlanetVRafter.Core
{
    /// <summary>
    /// Unified AssetBundle registry for loading, caching, and unloading mod AssetBundles
    /// (controller/teleport prefabs and XR URP shaders).
    /// </summary>
    public static class VRAssetBundles
    {
        public const string ControllersBundle = "theplanetvrafter_controllers";
        public const string ShadersBundle = "theplanetvrafter_shaders";

        private sealed class BundleEntry
        {
            public readonly AssetBundle Bundle;
            public readonly string[] AssetNames;
            public readonly bool UnloadObjectsOnShutdown;

            public BundleEntry(AssetBundle bundle, bool unloadObjectsOnShutdown)
            {
                Bundle = bundle;
                AssetNames = bundle.GetAllAssetNames();
                UnloadObjectsOnShutdown = unloadObjectsOnShutdown;
            }
        }

        private static ManualLogSource? _log;
        private static string? _pluginDir;
        private static readonly Dictionary<string, BundleEntry> s_Bundles = new Dictionary<string, BundleEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> s_FailedBundles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, GameObject?> s_PrefabCache = new Dictionary<string, GameObject?>(StringComparer.OrdinalIgnoreCase);

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            _pluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty;
            s_FailedBundles.Clear();
            s_PrefabCache.Clear();
        }

        public static void Shutdown()
        {
            foreach (var kvp in s_Bundles)
            {
                var entry = kvp.Value;
                if (entry.Bundle != null)
                {
                    entry.Bundle.Unload(entry.UnloadObjectsOnShutdown);
                }
            }

            s_Bundles.Clear();
            s_FailedBundles.Clear();
            s_PrefabCache.Clear();
            _log = null;
        }

        public static AssetBundle? LoadBundle(string bundleName, bool unloadObjectsOnShutdown = false)
        {
            if (string.IsNullOrEmpty(bundleName))
                return null;

            if (s_Bundles.TryGetValue(bundleName, out var existing) && existing.Bundle != null)
                return existing.Bundle;

            if (s_FailedBundles.Contains(bundleName))
                return null;

            string? bundlePath = ResolveBundlePath(_pluginDir, bundleName);
            
            if (string.IsNullOrEmpty(bundlePath) || !File.Exists(bundlePath))
            {
                s_FailedBundles.Add(bundleName);
                _log?.LogWarning($"[VRAssetBundles] AssetBundle '{bundleName}' not found at '{bundlePath}'.");
                return null;
            }

            if (!File.Exists(bundlePath))
            {
                s_FailedBundles.Add(bundleName);
                _log?.LogWarning($"[VRAssetBundles] AssetBundle '{bundleName}' not found at '{bundlePath}'.");
                return null;
            }

            try
            {
                var bundle = AssetBundle.LoadFromFile(bundlePath);
                if (bundle == null)
                {
                    s_FailedBundles.Add(bundleName);
                    _log?.LogError($"[VRAssetBundles] AssetBundle.LoadFromFile returned null for '{bundlePath}'.");
                    return null;
                }

                var entry = new BundleEntry(bundle, unloadObjectsOnShutdown);
                s_Bundles[bundleName] = entry;
                _log?.LogInfo($"[VRAssetBundles] Loaded '{bundleName}' ({entry.AssetNames.Length} assets) from: {bundlePath}");
                return bundle;
            }
            catch (Exception ex)
            {
                s_FailedBundles.Add(bundleName);
                _log?.LogError($"[VRAssetBundles] Failed loading AssetBundle '{bundleName}': {ex.Message}\n{ex.StackTrace}");
                return null;
            }
        }

        public static bool IsBundleLoaded(string bundleName)
        {
            return !string.IsNullOrEmpty(bundleName) &&
                   s_Bundles.TryGetValue(bundleName, out var entry) &&
                   entry.Bundle != null;
        }

        public static GameObject? LoadPrefab(string bundleName, string prefabName, bool unloadObjectsOnShutdown = true)
        {
            if (string.IsNullOrEmpty(bundleName) || string.IsNullOrEmpty(prefabName))
                return null;

            string cacheKey = bundleName + ":" + prefabName;
            if (s_PrefabCache.TryGetValue(cacheKey, out var cached))
                return cached;

            GameObject? prefab = LoadAsset<GameObject>(bundleName, prefabName, unloadObjectsOnShutdown);
            s_PrefabCache[cacheKey] = prefab;
            return prefab;
        }

        public static T? LoadAsset<T>(string bundleName, string assetName, bool unloadObjectsOnShutdown = true) where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(bundleName) || string.IsNullOrEmpty(assetName))
                return null;

            var bundle = LoadBundle(bundleName, unloadObjectsOnShutdown);
            if (bundle == null || !s_Bundles.TryGetValue(bundleName, out var entry))
                return null;

            T? asset = bundle.LoadAsset<T>(assetName);
            if (asset == null)
            {
                string[] assetNames = entry.AssetNames;
                for (int i = 0; i < assetNames.Length; i++)
                {
                    string candidate = assetNames[i];
                    if (candidate.IndexOf(assetName, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        asset = bundle.LoadAsset<T>(candidate);
                        if (asset != null)
                            break;
                    }
                }
            }

            return asset;
        }

        public static T[] LoadAllAssets<T>(string bundleName, bool unloadObjectsOnShutdown = true) where T : UnityEngine.Object
        {
            var bundle = LoadBundle(bundleName, unloadObjectsOnShutdown);
            if (bundle == null)
                return Array.Empty<T>();

            return bundle.LoadAllAssets<T>();
        }

        public static Shader[] LoadAllShaders(string bundleName, bool unloadObjectsOnShutdown = false)
        {
            return LoadAllAssets<Shader>(bundleName, unloadObjectsOnShutdown);
        }

        public static string? ResolveBundlePath(string? pluginDir, string bundleName)
        {
            if (string.IsNullOrEmpty(pluginDir) || string.IsNullOrEmpty(bundleName))
                return null;

            string bundlePath = Path.Combine(pluginDir, bundleName);
            if (File.Exists(bundlePath))
                return bundlePath;

            string subPath = Path.Combine(pluginDir, "Assets", bundleName);
            if (File.Exists(subPath))
                return subPath;

            return bundlePath;
        }
    }
}
