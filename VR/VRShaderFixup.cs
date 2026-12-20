using System;
using System.Collections.Generic;
using UnityEngine;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Shared shader discovery and material fixup helpers.
    /// Provides generic shader lookup / invalid-material rebinding for reticles, lasers, and cursors,
    /// plus controller-specific visibility overrides.
    /// </summary>
    public static class VRShaderFixup
    {
        private static Shader? _nativeUrpLitShader;
        private static float _lastSearchTime = float.NegativeInfinity;

        private static readonly Dictionary<string, Shader> s_ShaderCache = new Dictionary<string, Shader>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Renderer> s_RendererBuffer = new List<Renderer>(16);

        private static readonly int MainTexID = Shader.PropertyToID("_MainTex");
        private static readonly int ColorID = Shader.PropertyToID("_Color");
        private static readonly int BaseMapID = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorID = Shader.PropertyToID("_BaseColor");
        private static readonly int SmoothnessID = Shader.PropertyToID("_Smoothness");
        private static readonly int SurfaceID = Shader.PropertyToID("_Surface");
        private static readonly int BlendID = Shader.PropertyToID("_Blend");
        private static readonly int SrcBlendID = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendID = Shader.PropertyToID("_DstBlend");
        private static readonly int ZWriteID = Shader.PropertyToID("_ZWrite");
        private static readonly int ReceiveShadowsID = Shader.PropertyToID("_ReceiveShadows");

        // Layering above WorldSpace UI (4000-4070) and laser (4200):
        // gloves -> wrist clock -> controllers. Both queue and sortingOrder are stepped so the
        // order holds regardless of which sort key the renderer uses.
        public const int GloveOverlayRenderQueue = 4230;
        public const int WristClockHoloRenderQueue = 4240;
        public const int WristClockFontRenderQueue = 4245;
        public const int OverlayWorldRenderQueue = 4250;
        public const int GloveOverlaySortingOrder = 30000;
        public const int WristClockSortingOrder = 30100;
        public const int OverlayWorldSortingOrder = 30200;

        public static void Shutdown()
        {
            _nativeUrpLitShader = null;
            _lastSearchTime = float.NegativeInfinity;
            s_ShaderCache.Clear();
            s_RendererBuffer.Clear();
        }

        /// <summary>
        /// Resolves the first supported shader matching the preferred names via Shader.Find,
        /// falling back to scanning loaded shaders via Resources.FindObjectsOfTypeAll.
        /// </summary>
        public static Shader? FindShader(params string[] preferredNames)
        {
            if (preferredNames == null || preferredNames.Length == 0)
                return null;

            for (int i = 0; i < preferredNames.Length; i++)
            {
                string name = preferredNames[i];
                if (string.IsNullOrEmpty(name))
                    continue;

                if (s_ShaderCache.TryGetValue(name, out var cached) && cached != null && cached.isSupported)
                    return cached;

                var found = Shader.Find(name);
                if (found != null && found.isSupported)
                {
                    s_ShaderCache[name] = found;
                    return found;
                }
            }

            var allShaders = Resources.FindObjectsOfTypeAll<Shader>();
            // Exact case-insensitive match first
            for (int p = 0; p < preferredNames.Length; p++)
            {
                string pref = preferredNames[p];
                if (string.IsNullOrEmpty(pref)) continue;

                for (int i = 0; i < allShaders.Length; i++)
                {
                    var s = allShaders[i];
                    if (s != null && s.isSupported && string.Equals(s.name, pref, StringComparison.OrdinalIgnoreCase))
                    {
                        s_ShaderCache[pref] = s;
                        return s;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Finds the game's native in-memory URP Lit shader, throttling retries when shaders aren't loaded yet.
        /// </summary>
        public static Shader? GetNativeUrpShader()
        {
            if (_nativeUrpLitShader != null)
                return _nativeUrpLitShader;

            if (Time.unscaledTime - _lastSearchTime < 1.0f)
                return null;

            _lastSearchTime = Time.unscaledTime;
            _nativeUrpLitShader = FindShader(
                "Universal Render Pipeline/Particles/Simple Lit",
                "Universal Render Pipeline/Lit",
                "Universal Render Pipeline/Simple Lit",
                "Universal Render Pipeline/Unlit");

            return _nativeUrpLitShader;
        }

        /// <summary>
        /// Disables shadow casting/receiving on all renderers under root and rebinds any broken/unsupported
        /// shaders to a valid native shader while preserving color.
        /// </summary>
        public static void RebindInvalidMaterials(GameObject root, Color fallbackColor)
        {
            if (root == null)
                return;

            Shader? fallbackShader = GetNativeUrpShader()
                                  ?? FindShader("Sprites/Default");

            s_RendererBuffer.Clear();
            root.GetComponentsInChildren(true, s_RendererBuffer);
            for (int i = 0; i < s_RendererBuffer.Count; i++)
            {
                var r = s_RendererBuffer[i];
                if (r == null)
                    continue;

                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;

                var mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    var mat = mats[m];
                    if (mat == null)
                        continue;

                    bool badShader = mat.shader == null ||
                                     !mat.shader.isSupported ||
                                     mat.shader.name == "Hidden/InternalErrorShader";

                    if (badShader && fallbackShader != null)
                    {
                        Color preservedColor = fallbackColor;
                        if (mat.HasProperty(BaseColorID)) preservedColor = mat.GetColor(BaseColorID);
                        else if (mat.HasProperty(ColorID)) preservedColor = mat.GetColor(ColorID);

                        mat.shader = fallbackShader;
                        if (mat.HasProperty(BaseColorID)) mat.SetColor(BaseColorID, preservedColor);
                        if (mat.HasProperty(ColorID)) mat.SetColor(ColorID, preservedColor);
                    }
                }
            }
            s_RendererBuffer.Clear();
        }

        /// <summary>
        /// Fixes up controller materials using sharedMaterials to avoid duplicate allocations in memory,
        /// enforces renderQueue 4250 / sortingOrder 30200 above WorldSpace UI, wrist clock, and laser,
        /// and ensures controller meshes remain visible in dark space environments.
        /// </summary>
        public static void FixupControllerMaterials(GameObject root)
        {
            if (root == null)
                return;

            var nativeShader = GetNativeUrpShader();
            if (nativeShader == null)
            {
                Plugin.Logger.LogWarning("[VRShaderFixup] Native URP Lit shader not found (nativeShader == null); skipping material fixup.");
                return;
            }

            s_RendererBuffer.Clear();
            root.GetComponentsInChildren(true, s_RendererBuffer);
            for (int r = 0; r < s_RendererBuffer.Count; r++)
            {
                var renderer = s_RendererBuffer[r];
                if (renderer == null)
                    continue;

                // Above WorldSpace UI (sortingOrder 1000+) and the laser beam (29000)
                renderer.sortingLayerID = 0;
                renderer.sortingOrder = OverlayWorldSortingOrder;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                var sharedMats = renderer.sharedMaterials;
                bool changed = false;

                for (int m = 0; m < sharedMats.Length; m++)
                {
                    var mat = sharedMats[m];
                    if (mat == null)
                        continue;

                    Texture? mainTex = mat.HasProperty(MainTexID) ? mat.GetTexture(MainTexID) : null;
                    Color? legacyColor = mat.HasProperty(ColorID) ? mat.GetColor(ColorID) : null;

                    bool isCustomShader = mat.shader != null &&
                                          mat.shader.isSupported &&
                                          mat.shader.name == "ThePlanetVRafter/ControllerLit";

                    if (!isCustomShader && mat.shader != nativeShader)
                    {
                        mat.shader = nativeShader;
                        changed = true;

                        if (mainTex != null && mat.HasProperty(BaseMapID) && mat.GetTexture(BaseMapID) == null)
                        {
                            mat.SetTexture(BaseMapID, mainTex);
                        }

                        if (legacyColor.HasValue && mat.HasProperty(BaseColorID))
                        {
                            Color currentBaseColor = mat.GetColor(BaseColorID);
                            if (currentBaseColor == Color.white || currentBaseColor.a == 0f)
                            {
                                mat.SetColor(BaseColorID, legacyColor.Value);
                            }
                        }
                    }

                    if (ConfigureOverlayWorldMaterial(mat, OverlayWorldRenderQueue))
                    {
                        mat.EnableKeyword("_RECEIVE_SHADOWS_OFF");
                        if (mat.HasProperty(ReceiveShadowsID)) mat.SetFloat(ReceiveShadowsID, 0f);

                        if (mat.HasProperty(BaseColorID))
                        {
                            Color c = mat.GetColor(BaseColorID);
                            if (c.a < 0.99f) { c.a = 1f; mat.SetColor(BaseColorID, c); }
                        }
                        changed = true;
                    }

                    // Ensure controller material is bright and clearly visible against dark space
                    if (mat.HasProperty(BaseColorID))
                    {
                        Color c = mat.GetColor(BaseColorID);
                        if (c.r < 0.25f && c.g < 0.25f && c.b < 0.25f)
                        {
                            mat.SetColor(BaseColorID, new Color(0.85f, 0.87f, 0.90f, 1f));
                            changed = true;
                        }
                    }
                    else if (mat.HasProperty(ColorID))
                    {
                        Color c = mat.GetColor(ColorID);
                        if (c.r < 0.25f && c.g < 0.25f && c.b < 0.25f)
                        {
                            mat.SetColor(ColorID, new Color(0.85f, 0.87f, 0.90f, 1f));
                            changed = true;
                        }
                    }

                    if (mat.HasProperty(SmoothnessID))
                    {
                        mat.SetFloat(SmoothnessID, 0.4f);
                    }
                }

                if (changed)
                {
                    renderer.sharedMaterials = sharedMats;
                }
            }
            s_RendererBuffer.Clear();
        }

        /// <summary>
        /// Creates an isolated runtime material clone rendered in the requested above-UI
        /// render queue (default 4250) while keeping opaque color output and depth writes.
        /// The source material is never modified.
        /// </summary>
        public static Material? CreateOverlayWorldMaterialClone(
            Material sourceMat,
            int renderQueue = OverlayWorldRenderQueue,
            bool disableReceiveShadows = false)
        {
            if (sourceMat == null)
                return null;

            var clone = new Material(sourceMat)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            ConfigureOverlayWorldMaterial(clone, renderQueue);

            if (disableReceiveShadows)
            {
                clone.EnableKeyword("_RECEIVE_SHADOWS_OFF");
                if (clone.HasProperty(ReceiveShadowsID))
                {
                    clone.SetFloat(ReceiveShadowsID, 0f);
                }
            }

            return clone;
        }

        private static bool ConfigureOverlayWorldMaterial(Material mat, int renderQueue)
        {
            if (mat == null || mat.renderQueue == renderQueue)
                return false;

            mat.renderQueue = renderQueue;
            if (mat.HasProperty(SurfaceID)) mat.SetFloat(SurfaceID, 0f);
            if (mat.HasProperty(BlendID)) mat.SetFloat(BlendID, 0f);
            if (mat.HasProperty(SrcBlendID)) mat.SetInt(SrcBlendID, (int)UnityEngine.Rendering.BlendMode.One);
            if (mat.HasProperty(DstBlendID)) mat.SetInt(DstBlendID, (int)UnityEngine.Rendering.BlendMode.Zero);
            if (mat.HasProperty(ZWriteID)) mat.SetInt(ZWriteID, 1);
            // Enable the keyword so URP/Lit does NOT sample background SSAO and Screen-Space Shadows,
            // while Src=One, Dst=Zero, ZWrite=1 keep the mesh 100% opaque
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.DisableKeyword("_ALPHABLEND_ON");
            return true;
        }
    }
}
