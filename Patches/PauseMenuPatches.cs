using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Hides the vanilla keyboard/mouse controls legend inside UiWindowPause
    /// (preventing HideForGamepad from re-enabling it) and notifies VRPauseWing on open.
    /// </summary>
    [HarmonyPatch(typeof(UiWindowPause))]
    public static class PauseMenuPatches
    {
        [HarmonyPatch(nameof(UiWindowPause.OnOpen))]
        [HarmonyPostfix]
        private static void UiWindowPause_OnOpen_Postfix(UiWindowPause __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            var hideScripts = __instance.GetComponents<HideForGamepad>();
            for (int i = 0; i < hideScripts.Length; i++)
            {
                if (hideScripts[i] != null)
                {
                    hideScripts[i].enabled = false;
                }
            }

            Transform? controlsTransform = __instance.transform.Find("Controls");
            if (controlsTransform != null && controlsTransform.gameObject.activeSelf)
            {
                controlsTransform.gameObject.SetActive(false);
            }

            VRPauseWing.NotifyPauseOpened();
        }
    }
}
