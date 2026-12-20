using HarmonyLib;
using SpaceCraft;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Adapts PlayerThirdPersonView strictly for VR emote animations (PlayAnimation)
    /// while keeping standard 3rd-person gameplay disabled in VR.
    /// </summary>
    [HarmonyPatch]
    public static class ThirdPersonPatches
    {
        private static int s_PlayAnimationDepth;
        private static bool s_PendingCutscene;

        /// <summary>
        /// Prevents toggling into 3rd-person gameplay mode (F4 / flat save cameraView == 1) in VR.
        /// Allows toggling off if somehow active.
        /// </summary>
        [HarmonyPatch(typeof(PlayerThirdPersonController), nameof(PlayerThirdPersonController.Toggle))]
        [HarmonyPrefix]
        public static bool PlayerThirdPersonController_Toggle_Prefix(PlayerThirdPersonController __instance)
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized && __instance != null && !__instance.enabled)
                return false;

            return true;
        }

        [HarmonyPatch(typeof(PlayerThirdPersonView), nameof(PlayerThirdPersonView.PlayAnimation))]
        [HarmonyPrefix]
        public static bool PlayerThirdPersonView_PlayAnimation_Prefix(int emoteIndex, ref bool __result)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return true;

            if (emoteIndex == 0)
            {
                __result = false;
                return false;
            }

            if (IsDeparturePlatformCaller())
            {
                s_PendingCutscene = true;
            }

            s_PlayAnimationDepth++;
            return true;
        }

        [HarmonyPatch(typeof(PlayerThirdPersonView), nameof(PlayerThirdPersonView.PlayAnimation))]
        [HarmonyPostfix]
        public static void PlayerThirdPersonView_PlayAnimation_Postfix(
            PlayerThirdPersonView __instance,
            int emoteIndex,
            bool __result)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            if (__result && emoteIndex != 0 && !VRVehicleController.IsDriving)
            {
                VREmoteController.NotifyEmoteStarted(__instance, isCutscene: s_PendingCutscene);
            }
        }

        [HarmonyPatch(typeof(PlayerThirdPersonView), nameof(PlayerThirdPersonView.PlayAnimation))]
        [HarmonyFinalizer]
        public static void PlayerThirdPersonView_PlayAnimation_Finalizer()
        {
            if (s_PlayAnimationDepth > 0)
            {
                s_PlayAnimationDepth--;
            }

            if (s_PlayAnimationDepth == 0)
            {
                s_PendingCutscene = false;
            }
        }

        [HarmonyPatch(typeof(PlayerThirdPersonView), nameof(PlayerThirdPersonView.Activate))]
        [HarmonyPrefix]
        public static bool PlayerThirdPersonView_Activate_Prefix(PlayerThirdPersonView __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return true;

            // Only allow 3rd-person activation for emotes (or Rover/rocket PlayAnimation callers)
            if (s_PlayAnimationDepth <= 0)
                return false;

            if (!__instance.GetIsActive() && !VRVehicleController.IsDriving)
            {
                VREmoteController.CapturePreEmoteState(__instance);
            }

            return true;
        }

        [HarmonyPatch(typeof(PlayerThirdPersonView), nameof(PlayerThirdPersonView.Activate))]
        [HarmonyPostfix]
        public static void PlayerThirdPersonView_Activate_Postfix(PlayerThirdPersonView __instance, bool __result)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            if (__result && !VRVehicleController.IsDriving)
            {
                VREmoteController.OnActivated(__instance);
            }
        }

        [HarmonyPatch(typeof(PlayerThirdPersonView), nameof(PlayerThirdPersonView.StopAnimation))]
        [HarmonyPostfix]
        public static void PlayerThirdPersonView_StopAnimation_Postfix(PlayerThirdPersonView __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            VREmoteController.NotifyEmoteStopped(__instance);
        }

        [HarmonyPatch(typeof(PlayerThirdPersonView), nameof(PlayerThirdPersonView.Leave))]
        [HarmonyPostfix]
        public static void PlayerThirdPersonView_Leave_Postfix(PlayerThirdPersonView __instance, bool __result)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            if (__result)
            {
                VREmoteController.NotifyLeft(__instance);
            }
        }

        [HarmonyPatch(typeof(PlayerThirdPersonView), "LateUpdate")]
        [HarmonyPostfix]
        public static void PlayerThirdPersonView_LateUpdate_Postfix(PlayerThirdPersonView __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            if (VREmoteController.IsActive)
            {
                VREmoteController.SuppressMousePov(__instance);
            }
        }

        private static bool IsDeparturePlatformCaller()
        {
            var st = new System.Diagnostics.StackTrace(1, false);
            int limit = System.Math.Min(st.FrameCount, 12);
            for (int i = 0; i < limit; i++)
            {
                var t = st.GetFrame(i)?.GetMethod()?.DeclaringType;
                while (t != null)
                {
                    if (t == typeof(MachineDeparturePlatform))
                        return true;
                    t = t.DeclaringType;
                }
            }
            return false;
        }
    }
}
