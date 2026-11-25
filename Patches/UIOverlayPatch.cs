using System;
using HarmonyLib;
using SpaceCraft;
using TMPro;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Ensures dynamically instantiated or activated UI hierarchies (GameSettingsUi options,
    /// UiTooltip popups, TMP_Dropdown lists, and UiWindow panels) receive VR overlay materials
    /// (renderQueue = 4000, ZTest Always) and boosted nested Canvas sorting immediately upon display.
    /// </summary>
    [HarmonyPatch]
    public static class UIOverlayPatch
    {
        [HarmonyPatch(typeof(GameSettingsUi), "CreateUiWithPreset")]
        [HarmonyPostfix]
        public static void GameSettingsUi_CreateUiWithPreset_Postfix(GameSettingsUi __instance)
        {
            if (__instance != null)
            {
                VRCanvasHandler.ApplyOverlayShaderToHierarchy(__instance.gameObject);
            }
        }

        [HarmonyPatch(typeof(UiTooltip), nameof(UiTooltip.ShowTooltip), new Type[0])]
        [HarmonyPostfix]
        public static void UiTooltip_ShowTooltip_Postfix(UiTooltip __instance)
        {
            if (__instance != null)
            {
                VRCanvasHandler.ApplyOverlayShaderToHierarchy(__instance.gameObject);
            }
        }

        [HarmonyPatch(typeof(UiTooltip), nameof(UiTooltip.ShowTooltip), new[] { typeof(string) })]
        [HarmonyPostfix]
        public static void UiTooltip_ShowTooltipText_Postfix(UiTooltip __instance)
        {
            if (__instance != null)
            {
                VRCanvasHandler.ApplyOverlayShaderToHierarchy(__instance.gameObject);
            }
        }

        [HarmonyPatch(typeof(TMP_Dropdown), nameof(TMP_Dropdown.Show))]
        [HarmonyPostfix]
        public static void TMP_Dropdown_Show_Postfix(TMP_Dropdown __instance)
        {
            if (__instance != null)
            {
                VRCanvasHandler.ApplyOverlayShaderToHierarchy(__instance.gameObject);
            }
        }

        [HarmonyPatch(typeof(UiWindow), nameof(UiWindow.OnOpen))]
        [HarmonyPostfix]
        public static void UiWindow_OnOpen_Postfix(UiWindow __instance)
        {
            if (__instance != null)
            {
                VRCanvasHandler.ApplyOverlayShaderToHierarchy(__instance.gameObject);
            }
        }
    }
}
