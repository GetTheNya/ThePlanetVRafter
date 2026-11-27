using System;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Redirects PlayerAimController._aimingRay to the 6DOF multitool barrel ray (Zero-GC FieldRef).
    /// Automatically drives HandleAiming(), MultiToolMine particles, ConstraintOnAim, and ConstraintOnSurfaces.
    /// </summary>
    [HarmonyPatch(typeof(PlayerAimController), "Update")]
    public static class PlayerAimControllerUpdatePatch
    {
        private static readonly AccessTools.FieldRef<PlayerAimController, Ray>? s_AimingRayRef;

        static PlayerAimControllerUpdatePatch()
        {
            try
            {
                s_AimingRayRef = AccessTools.FieldRefAccess<PlayerAimController, Ray>("_aimingRay");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[AimAndBuildPatches] Failed to bind PlayerAimController._aimingRay: {ex.Message}");
            }
        }

        public static void Postfix(PlayerAimController __instance)
        {
            if (s_AimingRayRef == null || !Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            var activePlayer = VRGameContext.GetActivePlayer();
            if (activePlayer == null || __instance.gameObject != activePlayer.gameObject)
                return;

            if (VRMultitoolController.TryGetAimRay(out Ray handRay))
            {
                s_AimingRayRef(__instance) = handRay;
            }
        }
    }

    /// <summary>
    /// Enables dynamic placement depth adjustment on building holograms (Offhand Trigger + Right Stick Y).
    /// </summary>
    [HarmonyPatch(typeof(ConstraintOnAim))]
    public static class ConstraintOnAimPatch
    {
        private static readonly AccessTools.FieldRef<ConstraintOnAim, float>? s_DistanceRef;

        private static float s_BaseGhostDistance = 9f;
        private static float s_GhostDistanceOffset;
        private static bool s_HasGhostDistanceOverride;

        static ConstraintOnAimPatch()
        {
            try
            {
                s_DistanceRef = AccessTools.FieldRefAccess<ConstraintOnAim, float>("distance");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[AimAndBuildPatches] Failed to bind ConstraintOnAim.distance: {ex.Message}");
            }
        }

        public static void ResetGhostDistanceOffset()
        {
            s_GhostDistanceOffset = 0f;
            s_HasGhostDistanceOverride = false;
        }

        public static void AdjustGhostDistance(float deltaMeters)
        {
            s_HasGhostDistanceOverride = true;
            float minOffset = 2.5f - s_BaseGhostDistance;
            float maxOffset = 22.0f - s_BaseGhostDistance;
            s_GhostDistanceOffset = Mathf.Clamp(s_GhostDistanceOffset + deltaMeters, minOffset, maxOffset);
        }

        [HarmonyPatch("Start")]
        [HarmonyPostfix]
        public static void Start_Postfix(ConstraintOnAim __instance)
        {
            if (s_DistanceRef == null || !Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            ResetGhostDistanceOffset();
            s_BaseGhostDistance = s_DistanceRef(__instance);
        }

        [HarmonyPatch("Update")]
        [HarmonyPrefix]
        public static void Update_Prefix(ConstraintOnAim __instance)
        {
            if (s_DistanceRef == null || !Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            if (s_HasGhostDistanceOverride)
            {
                s_DistanceRef(__instance) = Mathf.Clamp(
                    s_BaseGhostDistance + s_GhostDistanceOffset,
                    2.5f,
                    22.0f);
            }
        }
    }
}
