using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Prevents PlayerLookable.UpdateRotation from overwriting VRCameraRig.localEulerAngles
    /// and fighting HMD head tracking / recenter yaw compensation.
    /// </summary>
    [HarmonyPatch(typeof(PlayerLookable), "UpdateRotation")]
    public static class PlayerLookableUpdatePatch
    {
        public static bool Prefix()
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized)
                return false;

            return true;
        }
    }

    /// <summary>
    /// Triggers Zero-Drift Recenter whenever the player spawns, respawns, teleports, or uses Unstuck.
    /// </summary>
    [HarmonyPatch(typeof(PlayerMainController), "SetPlayerPlacement", new[] { typeof(Vector3), typeof(Quaternion), typeof(bool) })]
    public static class PlayerPlacementRecenterPatch
    {
        public static void Postfix(PlayerMainController __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            var activePlayer = Core.VRGameContext.GetActivePlayer();
            if (activePlayer != null && __instance != activePlayer)
                return;

            VRCameraController.ScheduleRecenter(alignYaw: true, recenterUi: false, delayFrames: 2);
        }
    }

    /// <summary>
    /// Feeds VR smooth locomotion, sprint, and jump/jetpack right after PlayerInputDispatcher.Update
    /// so the game's per-frame KBM polling does not overwrite VR values with zero.
    /// </summary>
    [HarmonyPatch(typeof(PlayerInputDispatcher), "Update")]
    public static class PlayerInputDispatcherUpdatePatch
    {
        public static void Postfix(PlayerInputDispatcher __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            VRInputManager.ApplyContinuousLocomotion(__instance);
        }
    }

    /// <summary>
    /// PlayerBuilder.InputOnAction does not check PlayerCanAct.GetCanMove();
    /// block it while UI is open so laser trigger clicks never place a building ghost.
    /// </summary>
    [HarmonyPatch(typeof(PlayerBuilder), "InputOnAction")]
    public static class PlayerBuilderUiGuardPatch
    {
        public static bool Prefix()
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized && VRInputManager.IsUiMode)
                return false;

            return true;
        }
    }

    /// <summary>
    /// Blocks PlayerCameraShake in VR so asteroid impacts never shake the HMD
    /// or throw NullReferenceException inside StopShaking().
    /// </summary>
    [HarmonyPatch(typeof(PlayerCameraShake))]
    public static class PlayerCameraShakePatch
    {
        [HarmonyPatch("SetShaking")]
        [HarmonyPrefix]
        public static bool SetShaking_Prefix() => !(Plugin.IsVrEnabled && VRManager.IsInitialized);

        [HarmonyPatch("StopShaking")]
        [HarmonyPrefix]
        public static bool StopShaking_Prefix() => !(Plugin.IsVrEnabled && VRManager.IsInitialized);
    }
}
