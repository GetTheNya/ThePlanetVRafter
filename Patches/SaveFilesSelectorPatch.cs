using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Patches SpaceCraft.SaveFilesSelector to fix UI element positioning
    /// under converted WorldSpace Canvases.
    ///
    /// When SaveFilesSelector converts to WorldSpace (with localScale 0.001 and world position
    /// 1.8m in front of camera), the game's original call:
    ///   obj.transform.SetParent(displayersContainer.transform);
    /// defaults to worldPositionStays = true.
    /// This causes Unity to preserve world position (0,0,0), offsetting localPosition by
    /// millions of units away in local UI coordinates and throwing the save slot out of view.
    /// </summary>
    [HarmonyPatch(typeof(SaveFilesSelector))]
    public static class SaveFilesSelectorPatch
    {
        [HarmonyPatch("AddSaveToList")]
        [HarmonyPostfix]
        public static void AddSaveToList_Postfix(GameObject __result, SaveFilesSelector __instance)
        {
            if (__result == null)
                return;

            Plugin.Logger.LogDebug($"[SaveFilesSelectorPatch] Intercepted AddSaveToList result: '{__result.name}'. Raw localPos: {__result.transform.localPosition}, localScale: {__result.transform.localScale}");

            // Reset local transform offsets caused by SetParent(..., worldPositionStays: true)
            __result.transform.localPosition = Vector3.zero;
            __result.transform.localRotation = Quaternion.identity;
            __result.transform.localScale = Vector3.one;

            var rect = __result.GetComponent<RectTransform>();
            if (rect != null)
            {
                rect.anchoredPosition3D = Vector3.zero;
            }

            Plugin.Logger.LogDebug($"[SaveFilesSelectorPatch] Corrected save slot '{__result.name}' localPosition to {__result.transform.localPosition}");
        }

        [HarmonyPatch("RefreshList")]
        [HarmonyPostfix]
        public static void RefreshList_Postfix(SaveFilesSelector __instance)
        {
            if (__instance.displayersContainer == null)
                return;

            Transform container = __instance.displayersContainer.transform;
            int count = container.childCount;
            Plugin.Logger.LogDebug($"[SaveFilesSelectorPatch] RefreshList completed. displayersContainer child count: {count}");

            for (int i = 0; i < count; i++)
            {
                Transform child = container.GetChild(i);
                if (child != null)
                {
                    Vector3 localPos = child.localPosition;
                    bool badZ = Mathf.Abs(localPos.z) > 0.01f;
                    bool badY = Mathf.Abs(localPos.y) > 10000f;
                    if (badZ || badY)
                    {
                        float newY = badY ? 0f : localPos.y;
                        Plugin.Logger.LogDebug($"[SaveFilesSelectorPatch] Correcting stray child '{child.name}' localPos from {localPos} (badY: {badY}, badZ: {badZ}).");
                        child.localPosition = new Vector3(localPos.x, newY, 0f);
                        if (child.TryGetComponent<RectTransform>(out var rect))
                        {
                            rect.anchoredPosition3D = new Vector3(rect.anchoredPosition3D.x, badY ? 0f : rect.anchoredPosition3D.y, 0f);
                        }
                    }
                    child.localScale = Vector3.one;
                }
            }

            var canvas = __instance.GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                VRCanvasHandler.ApplyOverlayShader(canvas);
            }
        }
    }
}
