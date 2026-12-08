using System;
using System.Reflection;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Ensures desktop-only display limiters (VSync, TargetFramerate, RefreshRate, ExclusiveFullScreen)
    /// do not throttle or disrupt VR rendering when GameOptions.Apply() or Intro.Update() runs,
    /// while keeping Window Mode, Mirror Resolution, and all Graphics quality settings working normally
    /// and leaving flat-screen PlayerPrefs untouched.
    /// </summary>
    public static class DisplaySettingsPatches
    {
        private static int s_GraphicOptionApplyDepth;
        private static Type? s_GraphicOptionType;
        private static MethodInfo? s_GraphicOptionApplyMethod;

        public static void EnforceVrFramePacing()
        {
            if (QualitySettings.vSyncCount != 0)
            {
                QualitySettings.vSyncCount = 0;
            }

            if (Application.targetFrameRate != -1)
            {
                Application.targetFrameRate = -1;
            }
        }

        [HarmonyPatch]
        public static class GraphicOptionApplyPatch
        {
            [HarmonyPrepare]
            private static bool Prepare()
            {
                s_GraphicOptionType = Type.GetType("GameOptionsUtility.GraphicOption, GameOptions")
                                      ?? AccessTools.TypeByName("GameOptionsUtility.GraphicOption");
                if (s_GraphicOptionType == null)
                {
                    Plugin.Logger.LogWarning("[DisplaySettingsPatches] GameOptionsUtility.GraphicOption type not found; skipping GraphicOption.Apply patch.");
                    return false;
                }

                s_GraphicOptionApplyMethod = AccessTools.Method(s_GraphicOptionType, "Apply");
                if (s_GraphicOptionApplyMethod == null)
                {
                    Plugin.Logger.LogWarning("[DisplaySettingsPatches] GraphicOption.Apply method not found; skipping patch.");
                    return false;
                }

                return true;
            }

            [HarmonyTargetMethod]
            private static MethodBase? TargetMethod() => s_GraphicOptionApplyMethod;

            [HarmonyPrefix]
            private static void Prefix()
            {
                if (Plugin.IsVrEnabled)
                {
                    s_GraphicOptionApplyDepth++;
                }
            }

            [HarmonyFinalizer]
            private static void Finalizer()
            {
                if (s_GraphicOptionApplyDepth > 0)
                {
                    s_GraphicOptionApplyDepth--;
                }

                if (Plugin.IsVrEnabled)
                {
                    EnforceVrFramePacing();
                }
            }
        }

        [HarmonyPatch(
            typeof(Screen),
            nameof(Screen.SetResolution),
            new[] { typeof(int), typeof(int), typeof(FullScreenMode), typeof(RefreshRate) })]
        public static class ScreenSetResolutionPatch
        {
            [HarmonyPrefix]
            private static bool Prefix(
                int width,
                int height,
                ref FullScreenMode fullscreenMode,
                ref RefreshRate preferredRefreshRate)
            {
                if (s_GraphicOptionApplyDepth <= 0 || !Plugin.IsVrEnabled)
                    return true;

                // Keep desktop mirror windowed or borderless so VR compositor focus isn't disrupted.
                if (fullscreenMode == FullScreenMode.ExclusiveFullScreen)
                {
                    fullscreenMode = FullScreenMode.FullScreenWindow;
                }

                // Skip redundant resolution switches (e.g. during PlayerMainController.Start) to avoid mirror flicker.
                if (width > 0 && height > 0 &&
                    Screen.width == width &&
                    Screen.height == height &&
                    Screen.fullScreenMode == fullscreenMode)
                {
                    return false;
                }

                // Clear stale flat RefreshRate from PlayerPrefs so the monitor uses its native refresh behavior.
                preferredRefreshRate = new RefreshRate
                {
                    numerator = 0u,
                    denominator = 1u
                };
                return true;
            }
        }

        [HarmonyPatch(typeof(Intro), "Update")]
        public static class IntroFrameRatePatch
        {
            [HarmonyPostfix]
            private static void Postfix()
            {
                if (Plugin.IsVrEnabled && Application.targetFrameRate != -1)
                {
                    Application.targetFrameRate = -1;
                }
            }
        }
    }
}
