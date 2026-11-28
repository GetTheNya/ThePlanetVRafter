using HarmonyLib;
using TMPro;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Opens the WorldSpace VR virtual keyboard whenever any TMP_InputField is activated
    /// (e.g., UiWindowTextInput signs/lockers, new save name, chat, multiplayer join code).
    /// </summary>
    [HarmonyPatch(typeof(TMP_InputField), nameof(TMP_InputField.ActivateInputField))]
    public static class VirtualKeyboardPatch
    {
        public static void Postfix(TMP_InputField __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            if (!__instance.readOnly && __instance.interactable && __instance.gameObject.activeInHierarchy)
            {
                VRVirtualKeyboard.OpenFor(__instance);
            }
        }
    }
}
