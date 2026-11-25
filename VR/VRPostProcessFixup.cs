using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using ThePlanetVRafter.Config;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Injects XR-capable URP 17.3.0 post-processing and XR utility shaders from the
    /// 'theplanetvrafter_shaders' AssetBundle into the game's live UniversalRenderer
    /// (Render Graph PostProcessPassRenderGraph) and GraphicsSettings XR resources.
    /// Also applies VR comfort overrides to active Volumes and BeautifyRendererFeature.
    /// </summary>
    public static class VRPostProcessFixup
    {
        private const string BundleFileName = "theplanetvrafter_shaders";
        private const string UberPostShaderName = "Hidden/Universal Render Pipeline/UberPost";

        private static ManualLogSource? _log;
        private static AssetBundle? _shaderBundle;
        private static readonly Dictionary<string, Shader> s_Shaders = new Dictionary<string, Shader>(StringComparer.Ordinal);
        private static readonly HashSet<ScriptableRenderer> s_PatchedRenderers = new HashSet<ScriptableRenderer>();

        private const BindingFlags AllInstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private static FieldInfo? s_PostProcessPassField;
        private static FieldInfo? s_PostProcessMaterialsField;
        private static FieldInfo? s_ColorGradingLutPassField;
        private static FieldInfo? s_XrOcclusionMeshPassField;
        private static FieldInfo? s_RendererFeaturesField;
        private static FieldInfo? s_InternalProfileField;
        private static readonly string[] s_RendererBlitMatFields =
        {
            "m_BlitMaterial",
            "m_BlitHDRMaterial",
            "m_BlitOffscreenUICoverMaterial",
            "m_DebugBlitMaterial"
        };

        /// <summary>
        /// True only when the shader bundle loaded successfully and UberPost contains its XR pass (passCount >= 2).
        /// Prevents enabling post-processing if the bundle is missing or built without XR passes.
        /// </summary>
        public static bool IsPostProcessReady { get; private set; }

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            IsPostProcessReady = false;
            s_PatchedRenderers.Clear();
            s_Shaders.Clear();

            LoadShaderBundle();
            CacheReflection();

            if (s_Shaders.Count > 0)
            {
                PatchGraphicsSettingsXrResources();
            }

            SceneManager.sceneLoaded += OnSceneLoaded;
            ApplyVolumeComfortOverrides();
        }

        public static void Shutdown()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            s_PatchedRenderers.Clear();
            s_Shaders.Clear();
            IsPostProcessReady = false;

            if (_shaderBundle != null)
            {
                _shaderBundle.Unload(false);
                _shaderBundle = null;
            }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // Volumes change per scene/biome; re-apply comfort overrides safely.
            ApplyVolumeComfortOverrides();
        }

        private static void LoadShaderBundle()
        {
            string pluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty;
            string bundlePath = Path.Combine(pluginDir, BundleFileName);

            if (!File.Exists(bundlePath))
            {
                string subPath = Path.Combine(pluginDir, "Assets", BundleFileName);
                if (File.Exists(subPath))
                {
                    bundlePath = subPath;
                }
            }

            if (!File.Exists(bundlePath))
            {
                _log?.LogWarning($"[VRPostProcessFixup] Shader AssetBundle '{BundleFileName}' not found at '{bundlePath}'. Post-processing will remain disabled.");
                return;
            }

            try
            {
                _shaderBundle = AssetBundle.LoadFromFile(bundlePath);
                if (_shaderBundle == null)
                {
                    _log?.LogError($"[VRPostProcessFixup] AssetBundle.LoadFromFile returned null for '{bundlePath}'.");
                    return;
                }

                var loadedShaders = _shaderBundle.LoadAllAssets<Shader>();
                for (int i = 0; i < loadedShaders.Length; i++)
                {
                    var s = loadedShaders[i];
                    if (s == null) continue;
                    s_Shaders[s.name] = s;
                }

                _log?.LogInfo($"[VRPostProcessFixup] Loaded {s_Shaders.Count} XR shaders from '{bundlePath}'.");

                if (s_Shaders.TryGetValue(UberPostShaderName, out var uber) && uber != null && uber.isSupported)
                {
                    int sub0Passes = uber.subshaderCount > 0 ? uber.GetPassCountInSubshader(0) : 0;
                    if (sub0Passes >= 2)
                    {
                        IsPostProcessReady = true;
                        _log?.LogInfo($"[VRPostProcessFixup] Verified '{UberPostShaderName}' has {sub0Passes} passes (UberPostXR present). VR Post-Processing ready!");
                    }
                    else
                    {
                        _log?.LogError($"[VRPostProcessFixup] '{UberPostShaderName}' in bundle only has {sub0Passes} pass(es)! Rebuild bundle with OpenXR enabled in Unity.");
                    }
                }
                else
                {
                    _log?.LogError($"[VRPostProcessFixup] '{UberPostShaderName}' missing or unsupported in bundle.");
                }
            }
            catch (Exception ex)
            {
                _log?.LogError($"[VRPostProcessFixup] Failed to load shader bundle: {ex.Message}\n{ex.StackTrace}");
            }
        }

        private static void CacheReflection()
        {
            Type urType = typeof(UniversalRenderer);
            s_PostProcessPassField = urType.GetField("m_PostProcessPassRenderGraph", AllInstanceFlags);
            s_ColorGradingLutPassField = urType.GetField("m_ColorGradingLutPass", AllInstanceFlags);
            s_XrOcclusionMeshPassField = urType.GetField("m_XROcclusionMeshPass", AllInstanceFlags);
            s_RendererFeaturesField = typeof(ScriptableRenderer).GetField("m_RendererFeatures", AllInstanceFlags);
            s_InternalProfileField = typeof(Volume).GetField("m_InternalProfile", AllInstanceFlags);

            if (s_PostProcessPassField != null)
            {
                s_PostProcessMaterialsField = s_PostProcessPassField.FieldType.GetField("m_Materials", AllInstanceFlags);
            }
        }

        /// <summary>
        /// Zero-allocation fast path called from VRCameraController.OnBeginCameraRendering.
        /// Patches each ScriptableRenderer instance once.
        /// </summary>
        public static void EnsureRendererPatched(ScriptableRenderer? renderer)
        {
            if (renderer == null || s_Shaders.Count == 0)
                return;

            if (!s_PatchedRenderers.Add(renderer))
                return;

            try
            {
                int replacedCount = 0;

                if (renderer is UniversalRenderer ur)
                {
                    // 1. Patch PostProcessPassRenderGraph.m_Materials (PostProcessMaterialLibrary)
                    object? ppPass = s_PostProcessPassField?.GetValue(ur);
                    object? matLib = (ppPass != null && s_PostProcessMaterialsField != null)
                        ? s_PostProcessMaterialsField.GetValue(ppPass)
                        : null;

                    if (matLib != null)
                    {
                        replacedCount += PatchAllMaterialFields(matLib, "PostProcessMaterialLibrary");
                    }

                    // 2. Patch ColorGradingLutPass materials if present
                    object? lutPass = s_ColorGradingLutPassField?.GetValue(ur);
                    if (lutPass != null)
                    {
                        replacedCount += PatchAllMaterialFields(lutPass, "ColorGradingLutPass");
                    }

                    // 3. Patch XROcclusionMeshPass material if present
                    object? occPass = s_XrOcclusionMeshPassField?.GetValue(ur);
                    if (occPass != null)
                    {
                        replacedCount += PatchAllMaterialFields(occPass, "XROcclusionMeshPass");
                    }

                    // 4. Patch UniversalRenderer blit materials
                    Type urType = typeof(UniversalRenderer);
                    for (int i = 0; i < s_RendererBlitMatFields.Length; i++)
                    {
                        var f = urType.GetField(s_RendererBlitMatFields[i], AllInstanceFlags);
                        if (f?.GetValue(ur) is Material mat && mat != null)
                        {
                            if (TrySwapMaterialShader(mat, s_RendererBlitMatFields[i]))
                                replacedCount++;
                        }
                    }
                }

                // 5. Configure BeautifyRendererFeature according to config
                ConfigureBeautifyFeature(renderer);

                _log?.LogInfo($"[VRPostProcessFixup] Patched renderer '{renderer.GetType().Name}': swapped {replacedCount} material shader(s).");
            }
            catch (Exception ex)
            {
                _log?.LogError($"[VRPostProcessFixup] Error patching renderer: {ex.Message}\n{ex.StackTrace}");
            }
        }

        private static int PatchAllMaterialFields(object target, string ownerName)
        {
            int count = 0;
            var fields = target.GetType().GetFields(AllInstanceFlags);
            for (int i = 0; i < fields.Length; i++)
            {
                var f = fields[i];
                if (f.FieldType != typeof(Material))
                    continue;

                if (f.GetValue(target) is Material mat && mat != null)
                {
                    if (TrySwapMaterialShader(mat, $"{ownerName}.{f.Name}"))
                        count++;
                }
            }
            return count;
        }

        private static bool TrySwapMaterialShader(Material mat, string label)
        {
            if (mat.shader == null)
                return false;

            string shaderName = mat.shader.name;
            if (s_Shaders.TryGetValue(shaderName, out var xrShader) && xrShader != null && xrShader.isSupported && mat.shader != xrShader)
            {
                mat.shader = xrShader;
                _log?.LogDebug($"[VRPostProcessFixup] Swapped {label}: '{shaderName}' (passes={mat.passCount})");
                return true;
            }

            return false;
        }

        private static void PatchGraphicsSettingsXrResources()
        {
            try
            {
                var urpAssembly = typeof(UniversalRenderPipeline).Assembly;
                var xrResType = urpAssembly.GetType("UnityEngine.Rendering.Universal.UniversalRenderPipelineRuntimeXRResources");
                if (xrResType == null)
                    return;

                var getSettingsGeneric = typeof(GraphicsSettings).GetMethod("GetRenderPipelineSettings", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (getSettingsGeneric == null)
                    return;

                var xrRes = getSettingsGeneric.MakeGenericMethod(xrResType).Invoke(null, null);
                if (xrRes == null)
                    return;

                int swapped = 0;
                var fields = xrResType.GetFields(AllInstanceFlags);
                for (int i = 0; i < fields.Length; i++)
                {
                    var f = fields[i];
                    if (f.FieldType != typeof(Shader))
                        continue;

                    if (f.GetValue(xrRes) is Shader oldShader && oldShader != null &&
                        s_Shaders.TryGetValue(oldShader.name, out var newShader) && newShader != null && newShader.isSupported)
                    {
                        f.SetValue(xrRes, newShader);
                        swapped++;
                        _log?.LogInfo($"[VRPostProcessFixup] Replaced XR GraphicsSettings.{f.Name} -> '{newShader.name}'");
                    }
                }

                if (swapped == 0)
                {
                    _log?.LogDebug("[VRPostProcessFixup] No XR GraphicsSettings shader fields needed replacement.");
                }
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRPostProcessFixup] Could not patch UniversalRenderPipelineRuntimeXRResources: {ex.Message}");
            }
        }

        private static void ConfigureBeautifyFeature(ScriptableRenderer renderer)
        {
            if (s_RendererFeaturesField?.GetValue(renderer) is not IList features)
                return;

            bool enableBeautify = VRConfig.EnableBeautify.Value;
            for (int i = 0; i < features.Count; i++)
            {
                if (features[i] is ScriptableRendererFeature feat &&
                    feat.GetType().Name.IndexOf("Beautify", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (feat.isActive != enableBeautify)
                    {
                        feat.SetActive(enableBeautify);
                        _log?.LogInfo($"[VRPostProcessFixup] Set {feat.GetType().Name}.active = {enableBeautify}");
                    }
                }
            }
        }

        public static void ApplyVolumeComfortOverrides()
        {
            bool disableDoF = VRConfig.DisableDepthOfField.Value;
            bool disableCA = VRConfig.DisableChromaticAberration.Value;
            bool disableVignette = VRConfig.DisableGameVignette.Value;

            var volumes = UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            int affected = 0;

            for (int i = 0; i < volumes.Length; i++)
            {
                var vol = volumes[i];
                if (vol == null)
                    continue;

                var instProfile = s_InternalProfileField?.GetValue(vol) as VolumeProfile;
                var sharedProfile = vol.sharedProfile;

                bool isMenuVolume =
                    vol.name.IndexOf("Menus Volume", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (sharedProfile != null && sharedProfile.name.IndexOf("Menus Volume", StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (instProfile != null && instProfile.name.IndexOf("Menus Volume", StringComparison.OrdinalIgnoreCase) >= 0);

                if (sharedProfile != null)
                {
                    affected += ApplyOverridesToProfile(sharedProfile, isMenuVolume, disableDoF, disableCA, disableVignette);
                }

                if (instProfile != null && instProfile != sharedProfile)
                {
                    affected += ApplyOverridesToProfile(instProfile, isMenuVolume, disableDoF, disableCA, disableVignette);
                }
            }

            if (affected > 0)
            {
                _log?.LogInfo($"[VRPostProcessFixup] Applied VR volume overrides to {affected} component(s) across {volumes.Length} Volume(s).");
            }
        }

        private static int ApplyOverridesToProfile(
            VolumeProfile profile,
            bool isMenuVolume,
            bool disableDoF,
            bool disableCA,
            bool disableVignette)
        {
            int count = 0;

            // Unconditionally neutralize the flat-screen menu darkening/grain volume,
            // since WorldSpace UI and controllers render before UberPost in VR.
            if (isMenuVolume)
            {
                var comps = profile.components;
                for (int c = 0; c < comps.Count; c++)
                {
                    var comp = comps[c];
                    if (comp != null && comp.active)
                    {
                        comp.active = false;
                        count++;
                    }
                }
                return count;
            }

            if (disableDoF && profile.TryGet<DepthOfField>(out var dof) && dof.active)
            {
                dof.active = false;
                count++;
            }

            if (disableCA && profile.TryGet<ChromaticAberration>(out var ca) && ca.active)
            {
                ca.active = false;
                count++;
            }

            if (disableVignette && profile.TryGet<Vignette>(out var vig) && vig.active)
            {
                vig.active = false;
                count++;
            }

            return count;
        }
    }
}