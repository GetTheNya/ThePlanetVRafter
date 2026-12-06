using System;
using HarmonyLib;
using SpaceCraft;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;
using UnityEngine;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Extracts SaveFileDisplayer's inline delete confirmation into VRSaveDeleteModal
    /// and promotes nested confirmation/alert popups forward in 3D depth so layered
    /// menus never overlap flatly or suffer Z-fighting.
    /// </summary>
    [HarmonyPatch]
    public static class MenuPopupPatches
    {
        private static readonly AccessTools.FieldRef<ConfirmRebindContainerController, GameObject>? s_ConfirmRebindRef =
            AccessTools.FieldRefAccess<ConfirmRebindContainerController, GameObject>("confirmRebindContainer");

        private static readonly AccessTools.FieldRef<global::ResetAllBindings, GameObject>? s_ConfirmResetRef =
            AccessTools.FieldRefAccess<global::ResetAllBindings, GameObject>("confirmResetContainer");

        private static readonly AccessTools.FieldRef<TextWorldDisplayer, GameObject>? s_TextWorldLookingEntityRef =
            AccessTools.FieldRefAccess<TextWorldDisplayer, GameObject>("lookingEntity");

        [HarmonyPatch(typeof(SaveFileDisplayer), nameof(SaveFileDisplayer.TryToDeleteSaveFile))]
        [HarmonyPrefix]
        public static bool SaveFileDisplayer_TryToDeleteSaveFile_Prefix(SaveFileDisplayer __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return true;

            VRSaveDeleteModal.OpenFor(__instance);
            return false;
        }

        [HarmonyPatch(typeof(ConfirmRebindContainerController), nameof(ConfirmRebindContainerController.ShowRebindContainer))]
        [HarmonyPostfix]
        public static void ConfirmRebind_Show_Postfix(ConfirmRebindContainerController __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null || s_ConfirmRebindRef == null)
                return;

            GameObject container = s_ConfirmRebindRef(__instance);
            if (container != null)
            {
                VRPopupDepthManager.PromoteContainer(container, depthMeters: 0.035f, sortingOrder: 2500);
            }
        }

        [HarmonyPatch(typeof(ConfirmRebindContainerController), "HideRebindContainer")]
        [HarmonyPostfix]
        public static void ConfirmRebind_Hide_Postfix(ConfirmRebindContainerController __instance)
        {
            if (__instance == null || s_ConfirmRebindRef == null)
                return;

            GameObject container = s_ConfirmRebindRef(__instance);
            if (container != null)
            {
                VRPopupDepthManager.DemoteContainer(container);
            }
        }

        [HarmonyPatch(typeof(global::ResetAllBindings), nameof(global::ResetAllBindings.ShowResetContainer))]
        [HarmonyPostfix]
        public static void ResetAllBindings_Show_Postfix(global::ResetAllBindings __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null || s_ConfirmResetRef == null)
                return;

            GameObject container = s_ConfirmResetRef(__instance);
            if (container != null)
            {
                VRPopupDepthManager.PromoteContainer(container, depthMeters: 0.035f, sortingOrder: 2500);
            }
        }

        [HarmonyPatch(typeof(global::ResetAllBindings), nameof(global::ResetAllBindings.HideResetContainer))]
        [HarmonyPostfix]
        public static void ResetAllBindings_Hide_Postfix(global::ResetAllBindings __instance)
        {
            if (__instance == null || s_ConfirmResetRef == null)
                return;

            GameObject container = s_ConfirmResetRef(__instance);
            if (container != null)
            {
                VRPopupDepthManager.DemoteContainer(container);
            }
        }

        [HarmonyPatch(typeof(PopupDisplayer), nameof(PopupDisplayer.Pop))]
        [HarmonyPostfix]
        public static void PopupDisplayer_Pop_Postfix(PopupDisplayer __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            VRUIManager.RegisterCanvasFromObject(__instance.gameObject);
            VRPopupDepthManager.PromoteContainer(__instance.gameObject, depthMeters: 0.030f, sortingOrder: 2400);
        }

        [HarmonyPatch(typeof(PopupDisplayer), nameof(PopupDisplayer.HideNow))]
        [HarmonyPostfix]
        public static void PopupDisplayer_HideNow_Postfix(PopupDisplayer __instance)
        {
            if (__instance != null)
            {
                VRPopupDepthManager.DemoteContainer(__instance.gameObject);
            }
        }

        [HarmonyPatch(typeof(PopupDisplayer), "HideAfterDelay")]
        [HarmonyPostfix]
        public static void PopupDisplayer_HideAfterDelay_Postfix(PopupDisplayer __instance)
        {
            if (__instance != null)
            {
                VRPopupDepthManager.DemoteContainer(__instance.gameObject);
            }
        }

        [HarmonyPatch(typeof(PopupOneTimeInfos), nameof(PopupOneTimeInfos.SetDependingOnStoryEventStatus))]
        [HarmonyPostfix]
        public static void PopupOneTimeInfos_Status_Postfix(PopupOneTimeInfos __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null || __instance.container == null)
                return;

            if (__instance.container.activeSelf)
            {
                VRUIManager.RegisterCanvasFromObject(__instance.gameObject);
                VRPopupDepthManager.PromoteContainer(__instance.container, depthMeters: 0.032f, sortingOrder: 2450);
            }
            else
            {
                VRPopupDepthManager.DemoteContainer(__instance.container);
            }
        }

        [HarmonyPatch(typeof(PopupOneTimeInfos), nameof(PopupOneTimeInfos.CloseFirstTimeDisplay))]
        [HarmonyPostfix]
        public static void PopupOneTimeInfos_Close_Postfix(PopupOneTimeInfos __instance)
        {
            if (__instance != null && __instance.container != null)
            {
                VRPopupDepthManager.DemoteContainer(__instance.container);
            }
        }

        [HarmonyPatch(typeof(TextWorldDisplayer), nameof(TextWorldDisplayer.ShowTo))]
        [HarmonyPostfix]
        public static void TextWorldDisplayer_ShowTo_Postfix(TextWorldDisplayer __instance, GameObject _lookingEntity)
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized && __instance != null && _lookingEntity != null)
            {
                AlignWorldLabelHorizonUp(__instance.transform, _lookingEntity.transform);
            }
        }

        [HarmonyPatch(typeof(TextWorldDisplayer), "Update")]
        [HarmonyPostfix]
        public static void TextWorldDisplayer_Update_Postfix(TextWorldDisplayer __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null || s_TextWorldLookingEntityRef == null)
                return;

            GameObject lookEntity = s_TextWorldLookingEntityRef(__instance);
            if (lookEntity != null)
            {
                AlignWorldLabelHorizonUp(__instance.transform, lookEntity.transform);
            }
        }

        private static void AlignWorldLabelHorizonUp(Transform labelTransform, Transform targetTransform)
        {
            Vector3 toTarget = targetTransform.position - labelTransform.position;
            if (toTarget.sqrMagnitude < 0.0001f)
                return;

            Vector3 dir = toTarget.normalized;
            if (Mathf.Abs(Vector3.Dot(dir, Vector3.up)) < 0.96f)
            {
                labelTransform.LookAt(targetTransform, Vector3.up);
            }
        }
    }
}
