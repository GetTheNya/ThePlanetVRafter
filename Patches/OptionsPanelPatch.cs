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
            }
        }
    }
}
