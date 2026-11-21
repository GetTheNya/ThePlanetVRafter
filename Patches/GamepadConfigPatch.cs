using HarmonyLib;
using SpaceCraft;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Forces Keyboard & Mouse UI mode in VR so OpenXR controllers never trigger
    /// Gamepad hints (HideForGamepad), hide Settings back/save buttons, or warp the cursor to (5, 5).
    /// </summary>
    [HarmonyPatch(typeof(GamepadConfig))]
    public static class GamepadConfigPatch
    {
        [HarmonyPatch("GetIsUsingController")]
        [HarmonyPrefix]
        public static bool GetIsUsingController_Prefix(ref bool __result)
        {
            __result = false;
            return false;
        }

        [HarmonyPatch("SetIsUsingController")]
        [HarmonyPrefix]
        public static void SetIsUsingController_Prefix(ref bool isUsingController)
        {
            isUsingController = false;
        }

        [HarmonyPatch("InputActionChangeCallback")]
        [HarmonyPrefix]
        public static bool InputActionChangeCallback_Prefix()
        {
            return false;
        }
    }
}