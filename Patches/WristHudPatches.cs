using HarmonyLib;
using SpaceCraft;
using TMPro;
using UnityEngine;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    [HarmonyPatch(typeof(TutorialHandler))]
    public static class WristHudPatches
    {
        [HarmonyPatch(nameof(TutorialHandler.AddTutorialLine))]
        [HarmonyPostfix]
        public static void AddTutorialLine_Postfix(string _text)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || string.IsNullOrWhiteSpace(_text))
                return;

            VRWristHud.ShowTaskToast("NEW OBJECTIVE", _text, isComplete: false);
        }

        [HarmonyPatch("Validate")]
        [HarmonyPrefix]
        public static void Validate_Prefix(GameObject _gameObject)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || _gameObject == null)
                return;

            var tmp = _gameObject.GetComponentInChildren<TMP_Text>(true);
            string text = tmp != null ? tmp.text : string.Empty;
            if (!string.IsNullOrWhiteSpace(text))
            {
                VRWristHud.ShowTaskToast("OBJECTIVE COMPLETE", text, isComplete: true);
            }
        }
    }
}
