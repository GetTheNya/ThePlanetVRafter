using HarmonyLib;
using SpaceCraft;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.Patches
{
    [HarmonyPatch]
    public static class OptionsPanelPatch
    {
        [HarmonyPatch(typeof(OptionsPanel), "Start")]
        [HarmonyPrefix]
        public static void OptionsPanel_Start_Prefix(OptionsPanel __instance)
        {
            if (!Plugin.IsVrEnabled || __instance == null)
                return;

            VROptionsTab.EnsureInjected(__instance);
            VRControlsTabAdapter.EnsureAdapted(__instance);
            VRVanillaOptionsAdapter.EnsureAdapted(__instance);
        }

        [HarmonyPatch(typeof(OptionsPanel), "Start")]
        [HarmonyPostfix]
        public static void OptionsPanel_Start_Postfix(OptionsPanel __instance)
        {
            if (!Plugin.IsVrEnabled || __instance == null)
                return;

            VRControlsTabAdapter.EnsureAdapted(__instance);
            VRVanillaOptionsAdapter.EnsureAdapted(__instance);
        }

        [HarmonyPatch(typeof(OptionsPanel), nameof(OptionsPanel.OnClickTab))]
        [HarmonyPostfix]
        public static void OptionsPanel_OnClickTab_Postfix(OptionsPanel __instance)
        {
            if (!Plugin.IsVrEnabled || __instance == null)
                return;

            VRControlsTabAdapter.RefreshIfPresent(__instance);
            VRVanillaOptionsAdapter.RefreshIfPresent(__instance);
            VRUiOverlayPrimitives.ScheduleScrollResetsInHierarchy(__instance.gameObject);
        }

        [HarmonyPatch(typeof(UiWindowOptions), nameof(UiWindowOptions.OnOpen))]
        [HarmonyPostfix]
        public static void UiWindowOptions_OnOpen_Postfix(UiWindowOptions __instance)
        {
            if (!Plugin.IsVrEnabled || __instance == null)
                return;

            var panel = __instance.GetComponentInChildren<OptionsPanel>(true);
            if (panel != null)
            {
                VROptionsTab.EnsureInjected(panel);
                VRControlsTabAdapter.EnsureAdapted(panel);
                VRVanillaOptionsAdapter.EnsureAdapted(panel);
            }
            VRUiOverlayPrimitives.ScheduleScrollResetsInHierarchy(__instance.gameObject);
        }
    }
}
