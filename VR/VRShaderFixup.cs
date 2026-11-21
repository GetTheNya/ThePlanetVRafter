using System;
using UnityEngine;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Utility to ensure controller models loaded from AssetBundles
    /// bind reliably to the host game's native in-memory URP shaders.
    /// </summary>
    public static class VRShaderFixup
    {
        private static Shader? _nativeUrpLitShader;
        private static float _lastSearchTime = float.NegativeInfinity;
        
        private static readonly int MainTexID = Shader.PropertyToID("_MainTex");
        private static readonly int ColorID = Shader.PropertyToID("_Color");
        private static readonly int BaseMapID = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorID = Shader.PropertyToID("_BaseColor");
        private static readonly int SmoothnessID = Shader.PropertyToID("_Smoothness");

        /// <summary>
        /// Finds the game's native in-memory URP Lit shader, using Resources.FindObjectsOfTypeAll as a robust fallback.
        /// </summary>
        public static Shader? GetNativeUrpShader()
        {
            if (_nativeUrpLitShader != null)
                return _nativeUrpLitShader;

            // Throttle retries to 1.0s if shaders aren't loaded in memory yet
            if (Time.unscaledTime - _lastSearchTime < 1.0f)
                return null;

            _lastSearchTime = Time.unscaledTime;

            // 1. Try standard Shader.Find
            _nativeUrpLitShader = Shader.Find("Universal Render Pipeline/Lit")
                               ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                               ?? Shader.Find("Universal Render Pipeline/Unlit");

            // 2. If not found in Always Included, scan in-memory loaded shaders
            if (_nativeUrpLitShader == null)
            {
                var allShaders = Resources.FindObjectsOfTypeAll<Shader>();
                for (int i = 0; i < allShaders.Length; i++)
                {
                    var s = allShaders[i];
                    if (s == null) continue;
                    if (string.Equals(s.name, "Universal Render Pipeline/Lit", StringComparison.OrdinalIgnoreCase))
                    {
                        _nativeUrpLitShader = s;
                        break;
                    }
                    if (_nativeUrpLitShader == null && string.Equals(s.name, "Universal Render Pipeline/Simple Lit", StringComparison.OrdinalIgnoreCase))
                    {
                        _nativeUrpLitShader = s;
                    }
                    if (_nativeUrpLitShader == null && string.Equals(s.name, "Universal Render Pipeline/Unlit", StringComparison.OrdinalIgnoreCase))
                    {
                        _nativeUrpLitShader = s;
                    }
                }
            }

            return _nativeUrpLitShader;
        }

        /// <summary>
        /// Fixes up materials using sharedMaterials to avoid duplicate allocations in memory,
        /// guarantees shaders bind to the host runtime's native compiled shader, and ensures
        /// meshes have visible, lit colors in dark space environments.
        /// </summary>
        public static void FixupMaterials(GameObject root)
        {
            var nativeShader = GetNativeUrpShader();
            if (nativeShader == null) return;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < renderers.Length; r++)
            {
                var renderer = renderers[r];
                if (renderer == null) continue;

                // Above WorldSpace UI (sortingOrder 1000+) and the laser beam (29000)
                renderer.sortingLayerID = 0;
                renderer.sortingOrder = 30000;

                var sharedMats = renderer.sharedMaterials;
                bool changed = false;

                for (int m = 0; m < sharedMats.Length; m++)
                {
                    var mat = sharedMats[m];
                    if (mat == null) continue;

                    Texture? mainTex = mat.HasProperty(MainTexID) ? mat.GetTexture(MainTexID) : null;
                    Color? legacyColor = mat.HasProperty(ColorID) ? mat.GetColor(ColorID) : null;

                    // Always reassign to the game's native in-memory shader to prevent URP batching artifacts
                    if (mat.shader != nativeShader)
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

                    if (mat.renderQueue != 4250)
                    {
                        mat.renderQueue = 4250;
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
        }
    }
}
