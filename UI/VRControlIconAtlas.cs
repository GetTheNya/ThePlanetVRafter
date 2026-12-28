using System;
using System.Collections.Generic;
using BepInEx.Logging;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Loads VRControlIcons_TMP from theplanetvrafter_controllers, registers it globally for vanilla
    /// TextMeshPro UI, caches per-renderQueue/ZTest clones for custom WorldSpace VR overlays,
    /// and exposes direct Sprite lookups for UI.Image widgets.
    /// Falls back transparently to text when the asset bundle or sprite asset is unavailable.
    /// </summary>
    public static class VRControlIconAtlas
    {
        public const string SpriteAssetName = "VRControlIcons_TMP";
        public const int VanillaRenderQueue = 4000;
        private const float GlobalCharacterScale = 1.55f;

        private static readonly int MainTexID = Shader.PropertyToID("_MainTex");
        private static readonly int ColorID = Shader.PropertyToID("_Color");
        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");

        private static ManualLogSource? _log;
        private static TMP_SpriteAsset? _baseAsset;
        private static Material? _baseMaterial;
        private static TMP_SpriteAsset? _previousDefaultSpriteAsset;
        private static bool _installedAsDefault;
        private static bool _addedToDefaultFallbacks;
        private static TMP_SpriteAsset? _fallbackParentAsset;
        private static bool _sceneHooked;

        private static readonly Dictionary<(int queue, CompareFunction zTest), TMP_SpriteAsset> s_QueueAssetCache =
            new Dictionary<(int queue, CompareFunction zTest), TMP_SpriteAsset>(12);
        private static readonly HashSet<TMP_SpriteAsset> s_OwnedClones = new HashSet<TMP_SpriteAsset>();
        private static readonly HashSet<TMP_SpriteAsset> s_PatchedFallbackParents = new HashSet<TMP_SpriteAsset>();
        private static readonly List<Material> s_OwnedMaterials = new List<Material>(16);
        private static readonly Dictionary<string, Sprite> s_SpritesByName =
            new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

        private static ControllerIconProfile s_AutoDetectedProfile = ControllerIconProfile.MetaQuest;

        public static bool IsAvailable =>
            _baseAsset != null &&
            _baseAsset.spriteCharacterTable != null &&
            _baseAsset.spriteCharacterTable.Count > 0;

        public static TMP_SpriteAsset? BaseAsset => _baseAsset;

        public static ControllerIconProfile EffectiveProfile
        {
            get
            {
                if (VRConfig.ControllerIcons != null && VRConfig.ControllerIcons.Value != ControllerIconProfile.Auto)
                    return VRConfig.ControllerIcons.Value;

                return s_AutoDetectedProfile;
            }
        }

        public static void Initialize(ManualLogSource log)
        {
            Shutdown();

            _log = log;

            TMP_SpriteAsset? loaded = VRAssetBundles.LoadAsset<TMP_SpriteAsset>(
                VRAssetBundles.ControllersBundle,
                SpriteAssetName,
                unloadObjectsOnShutdown: true);

            if (loaded == null)
            {
                TMP_SpriteAsset[] allAssets = VRAssetBundles.LoadAllAssets<TMP_SpriteAsset>(
                    VRAssetBundles.ControllersBundle,
                    unloadObjectsOnShutdown: true);
                for (int i = 0; i < allAssets.Length; i++)
                {
                    if (allAssets[i] != null)
                    {
                        loaded = allAssets[i];
                        break;
                    }
                }
            }

            if (loaded == null)
            {
                _log?.LogWarning($"[VRControlIconAtlas] '{SpriteAssetName}' not found in '{VRAssetBundles.ControllersBundle}'. Falling back to text control labels.");
                return;
            }

            _baseAsset = loaded;

            // Index raw Sprites for direct UI.Image usage
            s_SpritesByName.Clear();
            Sprite[] bundleSprites = VRAssetBundles.LoadAllAssets<Sprite>(
                VRAssetBundles.ControllersBundle,
                unloadObjectsOnShutdown: true);
            for (int i = 0; i < bundleSprites.Length; i++)
            {
                Sprite sp = bundleSprites[i];
                if (sp != null && !string.IsNullOrEmpty(sp.name))
                {
                    s_SpritesByName[sp.name] = sp;
                }
            }

            // Rebind material through a safe shader so icons never render magenta if TextMeshPro/Sprite is stripped
            Shader? spriteShader = VRShaderFixup.FindShader("TextMeshPro/Sprite", "UI/Default", "Sprites/Default");
            if (spriteShader == null)
            {
                _log?.LogWarning("[VRControlIconAtlas] Could not find a supported shader for TMP sprites. Falling back to text labels.");
                _baseAsset = null;
                s_SpritesByName.Clear();
                return;
            }

            _baseMaterial = new Material(spriteShader)
            {
                name = "VRControlIcons_BaseMat",
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = VanillaRenderQueue
            };
            if (_baseAsset.spriteSheet != null && _baseMaterial.HasProperty(MainTexID))
            {
                _baseMaterial.SetTexture(MainTexID, _baseAsset.spriteSheet);
            }
            if (_baseMaterial.HasProperty(UnityGuizTestModeID))
            {
                _baseMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
            }
            if (_baseMaterial.HasProperty(ColorID))
            {
                _baseMaterial.SetColor(ColorID, Color.white);
            }

            // Scale all sprite characters proportionally so button outlines and inner labels (LT/RG/L1/R2)
            // are crisp and legible in VR across every vanilla and mod TMP_Text (including <size=...> tags).
            if (_baseAsset.spriteCharacterTable != null)
            {
                for (int i = 0; i < _baseAsset.spriteCharacterTable.Count; i++)
                {
                    TMP_SpriteCharacter ch = _baseAsset.spriteCharacterTable[i];
                    if (ch != null)
                    {
                        ch.scale = GlobalCharacterScale;
                    }
                }
            }

            _baseAsset.material = _baseMaterial;
            _baseAsset.UpdateLookupTables();

            EnsureGlobalRegistration();
            RefreshAutoDetectedProfile(notify: false);

            if (!_sceneHooked)
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                _sceneHooked = true;
            }

            int glyphCount = _baseAsset.spriteCharacterTable != null ? _baseAsset.spriteCharacterTable.Count : 0;
            _log?.LogInfo($"[VRControlIconAtlas] Loaded '{_baseAsset.name}' ({glyphCount} glyphs, {s_SpritesByName.Count} sprites, shader='{spriteShader.name}', profile={s_AutoDetectedProfile}).");
        }

        public static void Shutdown()
        {
            if (_sceneHooked)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                _sceneHooked = false;
            }

            // Restore TMP_Settings.defaultSpriteAsset & remove fallbacks cleanly
            if (_baseAsset != null)
            {
                if (_installedAsDefault && TMP_Settings.defaultSpriteAsset == _baseAsset)
                {
                    TMP_Settings.defaultSpriteAsset = _previousDefaultSpriteAsset;
                }

                if (_addedToDefaultFallbacks && _fallbackParentAsset != null && _fallbackParentAsset.fallbackSpriteAssets != null)
                {
                    _fallbackParentAsset.fallbackSpriteAssets.Remove(_baseAsset);
                }

                foreach (TMP_SpriteAsset parent in s_PatchedFallbackParents)
                {
                    if (parent != null && parent.fallbackSpriteAssets != null)
                    {
                        parent.fallbackSpriteAssets.Remove(_baseAsset);
                    }
                }
            }

            s_PatchedFallbackParents.Clear();
            _installedAsDefault = false;
            _addedToDefaultFallbacks = false;
            _fallbackParentAsset = null;
            _previousDefaultSpriteAsset = null;

            foreach (TMP_SpriteAsset clone in s_OwnedClones)
            {
                if (clone != null)
                {
                    UnityEngine.Object.Destroy(clone);
                }
            }
            s_OwnedClones.Clear();
            s_QueueAssetCache.Clear();

            for (int i = 0; i < s_OwnedMaterials.Count; i++)
            {
                if (s_OwnedMaterials[i] != null)
                {
                    UnityEngine.Object.Destroy(s_OwnedMaterials[i]);
                }
            }
            s_OwnedMaterials.Clear();

            if (_baseMaterial != null)
            {
                UnityEngine.Object.Destroy(_baseMaterial);
                _baseMaterial = null;
            }

            s_SpritesByName.Clear();
            _baseAsset = null;
            s_AutoDetectedProfile = ControllerIconProfile.MetaQuest;
            _log = null;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            EnsureGlobalRegistration();
            RefreshAutoDetectedProfile(notify: false);
        }

        public static void EnsureGlobalRegistration()
        {
            if (_baseAsset == null)
                return;

            TMP_SpriteAsset? currentDefault = TMP_Settings.defaultSpriteAsset;
            if (currentDefault == null)
            {
                _previousDefaultSpriteAsset = null;
                TMP_Settings.defaultSpriteAsset = _baseAsset;
                _installedAsDefault = true;
                _addedToDefaultFallbacks = false;
                _fallbackParentAsset = null;
                return;
            }

            if (currentDefault == _baseAsset)
                return;

            if (currentDefault.fallbackSpriteAssets == null)
            {
                currentDefault.fallbackSpriteAssets = new List<TMP_SpriteAsset>(2);
            }

            if (!currentDefault.fallbackSpriteAssets.Contains(_baseAsset))
            {
                currentDefault.fallbackSpriteAssets.Add(_baseAsset);
            }

            _fallbackParentAsset = currentDefault;
            _addedToDefaultFallbacks = true;
        }

        public static void EnsureFallbackOn(TMP_SpriteAsset? existingAsset)
        {
            if (_baseAsset == null || existingAsset == null || existingAsset == _baseAsset)
                return;

            if (s_OwnedClones.Contains(existingAsset))
                return;

            if (s_PatchedFallbackParents.Contains(existingAsset) &&
                existingAsset.fallbackSpriteAssets != null &&
                existingAsset.fallbackSpriteAssets.Contains(_baseAsset))
                return;

            if (existingAsset.fallbackSpriteAssets == null)
            {
                existingAsset.fallbackSpriteAssets = new List<TMP_SpriteAsset>(2);
            }

            if (!existingAsset.fallbackSpriteAssets.Contains(_baseAsset))
            {
                existingAsset.fallbackSpriteAssets.Add(_baseAsset);
            }

            s_PatchedFallbackParents.Add(existingAsset);
        }

        /// <summary>
        /// Returns a TMP_SpriteAsset sharing the same atlas texture and glyph table as _baseAsset,
        /// paired with a material rendered at the exact requested renderQueue and ZTest mode.
        /// </summary>
        public static TMP_SpriteAsset? GetSpriteAssetForQueue(int renderQueue, CompareFunction zTest = CompareFunction.Always)
        {
            if (_baseAsset == null || _baseMaterial == null)
                return null;

            if (renderQueue == VanillaRenderQueue && zTest == CompareFunction.Always)
                return _baseAsset;

            var key = (renderQueue, zTest);
            if (s_QueueAssetCache.TryGetValue(key, out TMP_SpriteAsset? cached) && cached != null)
                return cached;

            // Instantiate preserves m_Version="1.1.0", m_FaceInfo, m_GlyphTable, m_SpriteCharacterTable, and spriteSheet
            TMP_SpriteAsset clone = UnityEngine.Object.Instantiate(_baseAsset);
            clone.name = $"{_baseAsset.name}_Q{renderQueue}_{(int)zTest}";
            clone.hideFlags = HideFlags.HideAndDontSave;

            var mat = new Material(_baseMaterial)
            {
                name = $"{_baseAsset.name}_Mat_Q{renderQueue}_{(int)zTest}",
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = renderQueue
            };
            if (mat.HasProperty(UnityGuizTestModeID))
            {
                mat.SetInt(UnityGuizTestModeID, (int)zTest);
            }

            clone.material = mat;
            clone.UpdateLookupTables();

            s_QueueAssetCache[key] = clone;
            s_OwnedClones.Add(clone);
            s_OwnedMaterials.Add(mat);
            return clone;
        }

        public static bool HasSprite(string? spriteName)
        {
            return !string.IsNullOrEmpty(spriteName) &&
                   _baseAsset != null &&
                   _baseAsset.GetSpriteIndexFromName(spriteName) >= 0;
        }

        public static bool TryGetSprite(string? spriteName, out Sprite? sprite)
        {
            if (!string.IsNullOrEmpty(spriteName) && s_SpritesByName.TryGetValue(spriteName, out Sprite? found) && found != null)
            {
                sprite = found;
                return true;
            }

            sprite = null;
            return false;
        }

        public static void RefreshAutoDetectedProfile(bool notify = true)
        {
            ControllerIconProfile detected = DetectConnectedProfile(out bool anyValidDevice);
            if (!anyValidDevice)
                return;

            if (detected == s_AutoDetectedProfile)
                return;

            s_AutoDetectedProfile = detected;
            _log?.LogInfo($"[VRControlIconAtlas] Auto-detected controller icon profile: {detected}");

            if (notify && (VRConfig.ControllerIcons == null || VRConfig.ControllerIcons.Value == ControllerIconProfile.Auto))
            {
                VRInputMarkup.NotifyPresentationChanged();
            }
        }

        private static ControllerIconProfile DetectConnectedProfile(out bool anyValidDevice)
        {
            anyValidDevice = false;

            if (TryMatchDevice(VRControllerManager.LeftDevice, ref anyValidDevice, out ControllerIconProfile profile))
                return profile;
            if (TryMatchDevice(VRControllerManager.RightDevice, ref anyValidDevice, out profile))
                return profile;

            try
            {
                if (TryMatchXrController(XRController.leftHand, ref anyValidDevice, out profile))
                    return profile;
                if (TryMatchXrController(XRController.rightHand, ref anyValidDevice, out profile))
                    return profile;
            }
            catch
            {
                // InputSystem XRController lookup is best-effort
            }

            return ControllerIconProfile.MetaQuest;
        }

        private static bool TryMatchDevice(InputDevice device, ref bool anyValidDevice, out ControllerIconProfile profile)
        {
            profile = ControllerIconProfile.MetaQuest;
            if (!device.isValid)
                return false;

            anyValidDevice = true;
            return TryMatchIdentity(device.name, device.manufacturer, out profile);
        }

        private static bool TryMatchXrController(XRController? controller, ref bool anyValidDevice, out ControllerIconProfile profile)
        {
            profile = ControllerIconProfile.MetaQuest;
            if (controller == null)
                return false;

            anyValidDevice = true;
            if (TryMatchIdentity(controller.name, controller.layout, out profile))
                return true;

            return TryMatchIdentity(controller.description.product, controller.description.manufacturer, out profile);
        }

        private static bool TryMatchIdentity(string? a, string? b, out ControllerIconProfile profile)
        {
            if (ContainsAny(a, "psvr", "playstation", "sense", "sony") ||
                ContainsAny(b, "psvr", "playstation", "sense", "sony"))
            {
                profile = ControllerIconProfile.PSVR2;
                return true;
            }

            if (ContainsAny(a, "index", "knuckles") ||
                ContainsAny(b, "index", "knuckles"))
            {
                profile = ControllerIconProfile.ValveIndex;
                return true;
            }

            profile = ControllerIconProfile.MetaQuest;
            return false;
        }

        private static bool ContainsAny(string? haystack, params string[] needles)
        {
            if (string.IsNullOrEmpty(haystack))
                return false;

            for (int i = 0; i < needles.Length; i++)
            {
                if (haystack.IndexOf(needles[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
