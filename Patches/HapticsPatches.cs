using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Stage 6A: Connects core SpaceCraft gameplay events (damage, fall impact, jetpack,
    /// building, grabbing, tool switching, mining completion, deconstruction) to VRHaptics.
    /// Filters strictly to the local active player for co-op safety.
    /// </summary>
    [HarmonyPatch]
    public static class HapticsPatches
    {
        private static bool IsLocalPlayerComponent(Component? comp)
        {
            if (comp == null || !Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return false;

            var player = VRGameContext.GetActivePlayer();
            return player != null && comp.transform.IsChildOf(player.transform);
        }

        [HarmonyPatch(typeof(PlayerView), nameof(PlayerView.GetDamage))]
        [HarmonyPostfix]
        public static void PlayerView_GetDamage_Postfix(PlayerView __instance, float decreaseSpeed)
        {
            if (IsLocalPlayerComponent(__instance))
            {
                VRHaptics.PulseDamage(decreaseSpeed);
            }
        }

        [HarmonyPatch(typeof(MultiToolMine), nameof(MultiToolMine.StopMining))]
        [HarmonyPostfix]
        public static void MultiToolMine_StopMining_Postfix(MultiToolMine __instance, bool miningComplete)
        {
            if (!miningComplete || !Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            var player = VRGameContext.GetActivePlayer();
            if (player != null && player.GetMultitool()?.GetMultiToolMine() == __instance)
            {
                VRHaptics.PulseMineComplete();
            }
        }

        [HarmonyPatch(typeof(ActionDeconstructible), "StartDeconstructAnim")]
        [HarmonyPostfix]
        public static void ActionDeconstructible_Start_Postfix()
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized && !VRInputManager.IsUiMode)
            {
                VRHaptics.StartDeconstruct();
            }
        }

        [HarmonyPatch(typeof(ActionDeconstructible), "StopDeconstructAnim")]
        [HarmonyPostfix]
        public static void ActionDeconstructible_Stop_Postfix()
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized)
            {
                VRHaptics.StopDeconstruct();
            }
        }

        [HarmonyPatch(typeof(PlayerAudio), nameof(PlayerAudio.SetJetpacking))]
        [HarmonyPostfix]
        public static void PlayerAudio_SetJetpacking_Postfix(PlayerAudio __instance, bool _isJetpacking)
        {
            if (IsLocalPlayerComponent(__instance))
            {
                VRHaptics.SetJetpackActive(_isJetpacking);
                VRComfortOverlay.SetJetpackActive(_isJetpacking);
            }
        }

        [HarmonyPatch(typeof(PlayerAudio), nameof(PlayerAudio.PlayFallDamage))]
        [HarmonyPostfix]
        public static void PlayerAudio_PlayFallDamage_Postfix(PlayerAudio __instance)
        {
            if (IsLocalPlayerComponent(__instance))
            {
                VRHaptics.PulseFallImpact();
            }
        }

        [HarmonyPatch(typeof(PlayerAudio), nameof(PlayerAudio.PlayDie))]
        [HarmonyPostfix]
        public static void PlayerAudio_PlayDie_Postfix(PlayerAudio __instance)
        {
            if (IsLocalPlayerComponent(__instance))
            {
                VRHaptics.PulseDeath();
            }
        }

        [HarmonyPatch(typeof(PlayerAudio), nameof(PlayerAudio.PlayBuildGhost))]
        [HarmonyPostfix]
        public static void PlayerAudio_PlayBuildGhost_Postfix(PlayerAudio __instance)
        {
            if (IsLocalPlayerComponent(__instance))
            {
                VRHaptics.PulseBuildGhost();
            }
        }

        [HarmonyPatch(typeof(PlayerAudio), nameof(PlayerAudio.PlayCreateGhost))]
        [HarmonyPostfix]
        public static void PlayerAudio_PlayCreateGhost_Postfix(PlayerAudio __instance)
        {
            if (IsLocalPlayerComponent(__instance))
            {
                VRHaptics.PulseCreateGhost();
            }
        }

        [HarmonyPatch(typeof(PlayerAudio), nameof(PlayerAudio.PlayChangeTool))]
        [HarmonyPostfix]
        public static void PlayerAudio_PlayChangeTool_Postfix(PlayerAudio __instance)
        {
            if (IsLocalPlayerComponent(__instance))
            {
                VRHaptics.PulseToolSwitch();
            }
        }

        [HarmonyPatch(typeof(PlayerAudio), nameof(PlayerAudio.PlayGrab))]
        [HarmonyPostfix]
        public static void PlayerAudio_PlayGrab_Postfix(PlayerAudio __instance)
        {
            if (IsLocalPlayerComponent(__instance))
            {
                VRHaptics.PulseGrab();
            }
        }
    }
}
