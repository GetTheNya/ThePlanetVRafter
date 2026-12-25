using HarmonyLib;
using SpaceCraft;
using TMPro;
using UnityEngine;
using ThePlanetVRafter.Config;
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
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || !VRConfig.EnableWristHud.Value || string.IsNullOrWhiteSpace(_text))
                return;

            VRWristHud.ShowTaskToast("NEW OBJECTIVE", _text, isComplete: false);
        }

        [HarmonyPatch("Validate")]
        [HarmonyPrefix]
        public static void Validate_Prefix(GameObject _gameObject)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || !VRConfig.EnableWristHud.Value || _gameObject == null)
                return;

            var tmp = _gameObject.GetComponentInChildren<TMP_Text>(true);
            string text = tmp != null ? tmp.text : string.Empty;
            if (!string.IsNullOrWhiteSpace(text))
            {
                VRWristHud.ShowTaskToast("OBJECTIVE COMPLETE", text, isComplete: true);
            }
        }
    }

    [HarmonyPatch(typeof(CanvasPinedRecipes))]
    public static class PinnedRecipesPatches
    {
        [HarmonyPatch(nameof(CanvasPinedRecipes.Update))]
        [HarmonyPrefix]
        public static bool Update_Prefix(CanvasPinedRecipes __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return true;

            if (!__instance.TryGetComponent<Canvas>(out var canvas) || canvas.renderMode != RenderMode.WorldSpace)
                return true;

            if (__instance.transform.childCount == 0)
                return false;

            // Vanilla CanvasPinedRecipes.Update assigns world RectTransform.position = (0, y, 0),
            // which teleports ContentPins to the world origin away from the player's WorldSpace HUD.
            if (__instance.transform.GetChild(0) is RectTransform contentRt)
            {
                var th = Managers.GetManager<TutorialHandler>();
                var wh = Managers.GetManager<WindowsHandler>();
                bool tutorialActive = th != null && th.gameObject.activeSelf;
                bool hasUiOpen = wh != null && wh.GetHasUiOpen();

                float yOffset = (!hasUiOpen && tutorialActive) ? __instance.tutorialOffset : 0f;
                contentRt.anchoredPosition = new Vector2(0f, yOffset);
                Vector3 lp = contentRt.localPosition;
                if (Mathf.Abs(lp.z) > 0.001f)
                {
                    contentRt.localPosition = new Vector3(lp.x, lp.y, 0f);
                }
            }

            return false;
        }

        [HarmonyPatch(nameof(CanvasPinedRecipes.AddPinedRecipe))]
        [HarmonyPrefix]
        public static void AddPinedRecipe_Prefix(CanvasPinedRecipes __instance, Group _group, out bool __state)
        {
            __state = Plugin.IsVrEnabled &&
                      VRManager.IsInitialized &&
                      __instance != null &&
                      _group != null &&
                      VRWristHud.TryGetPinnedGroups(__instance, out var groups) &&
                      groups != null &&
                      groups.Contains(_group);
        }

        [HarmonyPatch(nameof(CanvasPinedRecipes.AddPinedRecipe))]
        [HarmonyPostfix]
        public static void AddPinedRecipe_Postfix(CanvasPinedRecipes __instance, Group _group, bool __state)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null || _group == null)
                return;

            if (!VRWristHud.TryGetPinnedGroups(__instance, out var groups) || groups == null)
                return;

            bool nowPinned = groups.Contains(_group);
            if (nowPinned == __state)
                return;

            VRWristHud.NotifyPinsChanged();

            var audio = Managers.GetManager<GlobalAudioHandler>();
            if (audio != null && audio.isActiveAndEnabled)
            {
                audio.PlayUiSelectElement();
            }

            string recipeName = Readable.GetGroupName(_group);
            if (!string.IsNullOrWhiteSpace(recipeName))
            {
                VRWristHud.ShowTaskToast(
                    nowPinned ? "PINNED RECIPE" : "UNPINNED RECIPE",
                    recipeName,
                    isComplete: !nowPinned);
            }
        }

        [HarmonyPatch(nameof(CanvasPinedRecipes.SetMaxPinedItems))]
        [HarmonyPostfix]
        public static void SetMaxPinedItems_Postfix()
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized)
            {
                VRWristHud.NotifyPinsChanged();
            }
        }

        [HarmonyPatch("OnPinClicked")]
        [HarmonyPostfix]
        public static void OnPinClicked_Postfix()
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized)
            {
                VRWristHud.NotifyPinsChanged();
            }
        }
    }
}
