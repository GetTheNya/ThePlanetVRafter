using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using SpaceCraft;
using TMPro;
using UnityEngine.InputSystem;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Replaces keyboard &amp; mouse control labels directly from VRControlBindingsRegistry in:
    /// 1. SpaceCraft.UpdateInputBindingText (Pause menu &amp; HUD key badges)
    /// 2. SpaceCraft.BindingTextTranslator.TranslateBinding(string) ({binding:...} localization tags)
    /// 3. SpaceCraft.Localization.GetLocalizedString for right-click item tooltip prompts
    /// while keeping GamepadConfig.GetIsUsingController() == false.
    /// </summary>
    [HarmonyPatch]
    public static class ControlHintsPatches
    {
        private static readonly AccessTools.FieldRef<UpdateInputBindingText, InputActionReference>? s_UpdateActionRef;
        private static readonly AccessTools.FieldRef<UpdateInputBindingText, int>? s_UpdateBindingIndexRef;

        private static readonly Regex s_BindingTagRegex = new Regex(@"\{binding:(.*?)\}", RegexOptions.Compiled);
        private static readonly HashSet<string> s_WarnedUnmappedActions = new HashSet<string>(StringComparer.Ordinal);

        static ControlHintsPatches()
        {
            try
            {
                s_UpdateActionRef = AccessTools.FieldRefAccess<UpdateInputBindingText, InputActionReference>("_action");
                s_UpdateBindingIndexRef = AccessTools.FieldRefAccess<UpdateInputBindingText, int>("bindingIndexToShow");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"[ControlHintsPatches] Failed to bind UpdateInputBindingText fields: {ex.Message}");
            }
        }

        private static string ResolveOrFallback(string? actionName, int bindingIndex)
        {
            if (VRControlBindingsRegistry.TryGetVrBindingText(actionName, bindingIndex, out string vrLabel))
                return vrLabel;

            if (!string.IsNullOrWhiteSpace(actionName) && s_WarnedUnmappedActions.Add(actionName))
            {
                Plugin.Logger.LogDebug($"[ControlHintsPatches] Unmapped VR binding label requested for action '{actionName}'.");
            }

            return VRControlBindingsRegistry.FormatUnmappedVrActionFallback(actionName);
        }

        [HarmonyPatch(typeof(UpdateInputBindingText), "OnEnable")]
        [HarmonyPrefix]
        private static bool UpdateInputBindingText_OnEnable_Prefix(UpdateInputBindingText __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null || s_UpdateActionRef == null)
                return true;

            InputActionReference? actionRef = s_UpdateActionRef(__instance);
            if (actionRef == null || actionRef.action == null)
                return false;

            int idx = s_UpdateBindingIndexRef != null ? s_UpdateBindingIndexRef(__instance) : 0;
            TMP_Text? tmp = __instance.GetComponent<TMP_Text>();
            if (tmp != null)
            {
                VRControlIconAtlas.EnsureGlobalRegistration();
                if (tmp.spriteAsset != null)
                {
                    VRControlIconAtlas.EnsureFallbackOn(tmp.spriteAsset);
                }
                tmp.richText = true;
                tmp.text = ResolveOrFallback(actionRef.action.name, idx);
            }
            return false;
        }

        [HarmonyPatch(typeof(BindingTextTranslator), nameof(BindingTextTranslator.TranslateBinding), new[] { typeof(string) })]
        [HarmonyPrefix]
        private static bool BindingTextTranslator_TranslateBinding_Prefix(
            string text,
            ref string __result)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || string.IsNullOrEmpty(text))
                return true;

            if (text.IndexOf("{binding:", StringComparison.Ordinal) < 0)
                return true;

            __result = s_BindingTagRegex.Replace(text, match =>
                ResolveOrFallback(match.Groups[1].Value, 0));

            return false;
        }

        [HarmonyPatch(typeof(Localization), nameof(Localization.GetLocalizedString))]
        [HarmonyPostfix]
        private static void Localization_GetLocalizedString_Postfix(string stringCode, ref string __result)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || string.IsNullOrEmpty(stringCode) || string.IsNullOrEmpty(__result))
                return;

            if (stringCode == "UI_ClickEquipable")
            {
                string triggerGlyph = VRInputMarkup.Glyph(VRInputGlyph.ActiveLaserTrigger, compact: false);
                ApplyActionPromptReplacement(ref __result, triggerGlyph, @"Left[\s-]+Click|Click", VRInputMarkup.GetPlainLabel(VRInputGlyph.ActiveLaserTrigger));
                return;
            }

            if (stringCode != "UI_ClickUsable" &&
                stringCode != "Ui_clickbuildable" &&
                stringCode != "UI_ClickGainTokens" &&
                stringCode != "UI_consumeAndDrop_value")
            {
                return;
            }

            string gripGlyph = VRInputMarkup.Glyph(VRInputGlyph.ActiveLaserGrip, compact: false);
            ApplyActionPromptReplacement(ref __result, gripGlyph, @"Right[\s-]+Click", VRControlBindingsRegistry.ActiveGripLabel);
        }

        private static void ApplyActionPromptReplacement(ref string result, string glyphOrLabel, string englishPattern, string plainGuard)
        {
            if (result.IndexOf("<sprite ", StringComparison.Ordinal) >= 0)
                return;

            if (Regex.IsMatch(result, englishPattern, RegexOptions.IgnoreCase))
            {
                result = Regex.Replace(result, englishPattern, glyphOrLabel, RegexOptions.IgnoreCase);
            }
            else if (result.IndexOf(plainGuard, StringComparison.OrdinalIgnoreCase) < 0)
            {
                result = $"{glyphOrLabel} {result}";
            }
        }
    }
}
