using System;
using HarmonyLib;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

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
                VRPopupDepthManager.ElevateTooltip(__instance);
            }
        }

        [HarmonyPatch(typeof(UiTooltip), nameof(UiTooltip.ShowTooltip), new[] { typeof(string) })]
        [HarmonyPostfix]
        public static void UiTooltip_ShowTooltipText_Postfix(UiTooltip __instance)
        {
            if (__instance != null)
            {
                VRCanvasHandler.ApplyOverlayShaderToHierarchy(__instance.gameObject);
                VRPopupDepthManager.ElevateTooltip(__instance);
            }
        }

        [HarmonyPatch(typeof(TMP_Dropdown), nameof(TMP_Dropdown.Show))]
        [HarmonyPrefix]
        public static void TMP_Dropdown_Show_Prefix(TMP_Dropdown __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            VRPopupDepthManager.PrepareDropdownTemplate(__instance);
        }

        [HarmonyPatch(typeof(TMP_Dropdown), nameof(TMP_Dropdown.Show))]
        [HarmonyPostfix]
        public static void TMP_Dropdown_Show_Postfix(TMP_Dropdown __instance)
        {
            if (__instance != null)
            {
                VRCanvasHandler.ApplyOverlayShaderToHierarchy(__instance.gameObject);
                VRPopupDepthManager.ElevateDropdown(__instance);
            }
        }

        [HarmonyPatch(typeof(UiWindow), nameof(UiWindow.OnOpen))]
        [HarmonyPostfix]
        public static void UiWindow_OnOpen_Postfix(UiWindow __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            VRUIManager.RegisterCanvasFromObject(__instance.gameObject);
            VRCanvasHandler.ApplyOverlayShaderToHierarchy(__instance.gameObject);
            VRUiOverlayPrimitives.ScheduleScrollResetsInHierarchy(__instance.gameObject);
        }

        [HarmonyPatch(typeof(ScrollRect), "OnEnable")]
        [HarmonyPostfix]
        public static void ScrollRect_OnEnable_Postfix(ScrollRect __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            VRUiOverlayPrimitives.ScheduleScrollReset(__instance);
        }

        [HarmonyPatch(typeof(CanvasScaler), "OnEnable")]
        [HarmonyPostfix]
        public static void CanvasScaler_OnEnable_Postfix(CanvasScaler __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            if (__instance.TryGetComponent<Canvas>(out var canvas) &&
                canvas.isRootCanvas &&
                canvas.renderMode != RenderMode.WorldSpace)
            {
                VRUIManager.EnqueueCanvasCandidate(canvas);
            }
        }

        [HarmonyPatch(typeof(BaseRaycaster), "OnEnable")]
        [HarmonyPostfix]
        public static void BaseRaycaster_OnEnable_Postfix(BaseRaycaster __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            if (__instance is GraphicRaycaster &&
                __instance.TryGetComponent<Canvas>(out var canvas) &&
                canvas.isRootCanvas &&
                canvas.renderMode != RenderMode.WorldSpace)
            {
                VRUIManager.EnqueueCanvasCandidate(canvas);
            }
        }
    }
}
