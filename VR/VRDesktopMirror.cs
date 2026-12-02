using System;
using System.Reflection;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using ThePlanetVRafter.Core;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Ensures desktop monitor mirroring works in URP 17 by binding
    /// Hidden/Universal Render Pipeline/XR/XRMirrorView from theplanetvrafter_shaders
    /// into XRSystem and configuring LeftEye blit mode.
    /// </summary>
    [DefaultExecutionOrder(20)]
    public class VRDesktopMirror : MonoBehaviour
    {
        private const string MirrorShaderName = "Hidden/Universal Render Pipeline/XR/XRMirrorView";

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRDesktopMirror? _instance;

        private Material? _mirrorMaterial;
        private bool _appliedToRunningSubsystem;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRDesktopMirror");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRDesktopMirror>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRDesktopMirror] Initialized Desktop Mirror.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.CleanupInternal();
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        private void InitInternal()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            ApplyMirror(verbose: true);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            CleanupInternal();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _appliedToRunningSubsystem = false;
                ApplyMirror(verbose: false);
            }
        }

        private void CleanupInternal()
        {
            if (_mirrorMaterial != null)
            {
                Destroy(_mirrorMaterial);
                _mirrorMaterial = null;
            }
        }

        private void LateUpdate()
        {
            if (_appliedToRunningSubsystem || VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            var disp = VRManager.DisplaySubsystem;
            if (disp != null && disp.running)
            {
                _appliedToRunningSubsystem = true;
                ApplyMirror(verbose: true);
            }
        }

        private void ApplyMirror(bool verbose)
        {
            SetXRShowDeviceView(true);
            EnsureMirrorShaderWired(verbose);

            var disp = VRManager.DisplaySubsystem;
            if (disp != null)
            {
                disp.SetPreferredMirrorBlitMode(XRMirrorViewBlitMode.LeftEye);
                if (verbose)
                {
                    _log?.LogInfo($"[VRDesktopMirror] PreferredMirrorBlitMode={disp.GetPreferredMirrorBlitMode()} | displayRunning={disp.running}");
                }
            }
        }

        private void EnsureMirrorShaderWired(bool verbose)
        {
            Shader? mirrorShader = FindMirrorViewShader();
            if (mirrorShader == null)
            {
                if (verbose)
                    _log?.LogError($"[VRDesktopMirror] Shader '{MirrorShaderName}' not found in '{VRAssetBundles.ShadersBundle}'.");
                return;
            }

            PatchUniversalXRResources(mirrorShader, verbose);

            if (_mirrorMaterial == null || _mirrorMaterial.shader != mirrorShader)
            {
                if (_mirrorMaterial != null) Destroy(_mirrorMaterial);
                _mirrorMaterial = new Material(mirrorShader) { hideFlags = HideFlags.HideAndDontSave };
            }

            Type? xrSystemType = Type.GetType("UnityEngine.Experimental.Rendering.XRSystem, Unity.RenderPipelines.Core.Runtime");
            FieldInfo? mirrorField = xrSystemType?.GetField("s_MirrorViewMaterial", BindingFlags.Static | BindingFlags.NonPublic);
            if (mirrorField == null)
            {
                if (verbose) _log?.LogError("[VRDesktopMirror] Could not find XRSystem.s_MirrorViewMaterial.");
                return;
            }

            if (!ReferenceEquals(mirrorField.GetValue(null), _mirrorMaterial))
            {
                mirrorField.SetValue(null, _mirrorMaterial);
                _log?.LogInfo($"[VRDesktopMirror] Bound '{mirrorShader.name}' to XRSystem.s_MirrorViewMaterial.");
            }
        }

        private static Shader? FindMirrorViewShader()
        {
            var bundle = VRAssetBundles.LoadBundle(VRAssetBundles.ShadersBundle);
            if (bundle == null)
                return null;

            var shaders = bundle.LoadAllAssets<Shader>();
            for (int i = 0; i < shaders.Length; i++)
            {
                var s = shaders[i];
                if (s != null && string.Equals(s.name, MirrorShaderName, StringComparison.Ordinal))
                    return s;
            }

            return null;
        }

        private static void PatchUniversalXRResources(Shader mirrorShader, bool verbose)
        {
            try
            {
                Type? xrResType = Type.GetType(
                    "UnityEngine.Rendering.Universal.UniversalRenderPipelineRuntimeXRResources, Unity.RenderPipelines.Universal.Runtime");
                if (xrResType == null)
                    return;

                var getMethod = typeof(GraphicsSettings).GetMethod(
                    "GetRenderPipelineSettings",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    Type.EmptyTypes,
                    null);

                if (getMethod == null || !getMethod.IsGenericMethodDefinition)
                    return;

                object? xrRes = getMethod.MakeGenericMethod(xrResType).Invoke(null, null);
                if (xrRes == null)
                    return;

                var prop = xrResType.GetProperty("xrMirrorViewPS", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (prop != null && prop.CanWrite)
                {
                    if ((prop.GetValue(xrRes) as Shader) != mirrorShader)
                    {
                        prop.SetValue(xrRes, mirrorShader);
                        if (verbose) _log?.LogInfo("[VRDesktopMirror] Patched UniversalRenderPipelineRuntimeXRResources.xrMirrorViewPS.");
                    }
                    return;
                }

                var field = xrResType.GetField("m_XrMirrorViewPS", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (field != null && (field.GetValue(xrRes) as Shader) != mirrorShader)
                {
                    field.SetValue(xrRes, mirrorShader);
                    if (verbose) _log?.LogInfo("[VRDesktopMirror] Patched UniversalRenderPipelineRuntimeXRResources.m_XrMirrorViewPS.");
                }
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRDesktopMirror] Failed patching UniversalRenderPipelineRuntimeXRResources: {ex.Message}");
            }
        }

        private static void SetXRShowDeviceView(bool value)
        {
            try
            {
                Type? xrSettingsType = Type.GetType("UnityEngine.XR.XRSettings, UnityEngine.VRModule");
                var prop = xrSettingsType?.GetProperty("showDeviceView", BindingFlags.Public | BindingFlags.Static);
                if (prop != null && prop.CanWrite)
                {
                    prop.SetValue(null, value);
                }
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRDesktopMirror] Failed setting XRSettings.showDeviceView: {ex.Message}");
            }
        }
    }
}