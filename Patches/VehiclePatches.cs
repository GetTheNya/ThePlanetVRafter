using System;
using HarmonyLib;
using SpaceCraft;
using UnityEngine.InputSystem;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Stage 5: Connects Nomad Rover (ActionTakeControl & VehicleJetpack) to VRVehicleController.
    /// Prevents vanilla 3rd-person / flat-screen mouse look from hijacking Camera.main while driving,
    /// and feeds analog VR triggers, thumbstick steering, and Rover jetpack thrust.
    /// </summary>
    [HarmonyPatch]
    public static class VehiclePatches
    {
        private static readonly AccessTools.FieldRef<ActionTakeControl, InputActionReference>? s_SwitchLightsRef;
        private static readonly AccessTools.FieldRef<ActionTakeControl, VehicleShareData>? s_ShareDataRef;
        private static readonly AccessTools.FieldRef<ActionTakeControl, VehicleEquipment>? s_VehicleEquipRef;

        static VehiclePatches()
        {
            try
            {
                s_SwitchLightsRef = AccessTools.FieldRefAccess<ActionTakeControl, InputActionReference>("_switchLights");
                s_ShareDataRef = AccessTools.FieldRefAccess<ActionTakeControl, VehicleShareData>("_vehicleShareData");
                s_VehicleEquipRef = AccessTools.FieldRefAccess<ActionTakeControl, VehicleEquipment>("_vehicleEquipment");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"[VehiclePatches] Failed to bind ActionTakeControl fields: {ex.Message}");
            }
        }

        [HarmonyPatch(typeof(ActionTakeControl), "InitInputs")]
        [HarmonyPostfix]
        public static void ActionTakeControl_InitInputs_Postfix(ActionTakeControl __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            if (__instance.enabled)
            {
                VRVehicleController.NotifyDrivingActive(__instance);
                RefreshDriveHints(__instance);
            }
        }

        [HarmonyPatch(typeof(ActionTakeControl), "OnUiWindowEvent")]
        [HarmonyPostfix]
        public static void ActionTakeControl_OnUiWindowEvent_Postfix(ActionTakeControl __instance, bool isOpen)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null || isOpen)
                return;

            RefreshDriveHints(__instance);
        }

        private static void RefreshDriveHints(ActionTakeControl control)
        {
            VehicleEquipment? equip = s_VehicleEquipRef != null ? s_VehicleEquipRef(control) : null;
            bool hasLights = equip != null && equip.GetHasEquipment(DataConfig.EquipableType.MultiToolLight);
            bool hasJetpack = equip != null && equip.GetHasEquipment(DataConfig.EquipableType.Jetpack);
            VRDriveHintsAdapter.EnsureAndRefresh(hasLights, hasJetpack);
        }

        [HarmonyPatch(typeof(ActionTakeControl), "EmoteFinishedCallback")]
        [HarmonyPostfix]
        public static void ActionTakeControl_EmoteFinishedCallback_Postfix(ActionTakeControl __instance)
        {
            if (__instance != null)
            {
                VRVehicleController.NotifyDrivingEnded(__instance);
            }
        }

        [HarmonyPatch(typeof(ActionTakeControl), "OnDestroy")]
        [HarmonyPrefix]
        public static void ActionTakeControl_OnDestroy_Prefix(ActionTakeControl __instance)
        {
            if (__instance != null)
            {
                VRVehicleController.NotifyDrivingEnded(__instance);
            }
        }

        [HarmonyPatch(typeof(ActionTakeControl), "LateUpdate")]
        [HarmonyPrefix]
        public static bool ActionTakeControl_LateUpdate_Prefix(ActionTakeControl __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return true;

            // Only allow keyboard headlights toggle in DEBUG KBM override mode; VR uses Y button
            if (VRInputManager.IsKbmInputAllowed && s_SwitchLightsRef != null && s_ShareDataRef != null)
            {
                var lightAction = s_SwitchLightsRef(__instance);
                var shareData = s_ShareDataRef(__instance);
                if (lightAction != null && lightAction.action != null &&
                    lightAction.action.WasPerformedThisFrame() && shareData != null)
                {
                    shareData.SwitchLights();
                    VRGameContext.GetActivePlayer()?.GetMultitool()?.SwitchOffLight();
                }
            }

            return false;
        }

        [HarmonyPatch(typeof(ActionTakeControl), nameof(ActionTakeControl.GetThrottleAndBrakeInputValues))]
        [HarmonyPostfix]
        public static void ActionTakeControl_GetThrottleAndBrake_Postfix(
            ActionTakeControl __instance,
            ref float throttleInput,
            ref float brakeInput)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            if (VRVehicleController.TryComputeVrThrottleAndBrake(__instance, out float vrThrottle, out float vrBrake))
            {
                throttleInput = vrThrottle;
                brakeInput = vrBrake;
            }
        }

        [HarmonyPatch(typeof(ActionTakeControl), "FixedUpdate")]
        [HarmonyPostfix]
        public static void ActionTakeControl_FixedUpdate_Postfix(ActionTakeControl __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            VRVehicleController.TryApplyVrSteering(__instance);
        }

        [HarmonyPatch(typeof(VehicleJetpack), "Update")]
        [HarmonyPrefix]
        public static bool VehicleJetpack_Update_Prefix(VehicleJetpack __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return true;

            return !VRVehicleController.TryHandleVehicleJetpack(__instance);
        }
    }
}
