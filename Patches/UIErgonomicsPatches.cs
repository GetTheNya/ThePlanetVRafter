using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Stage 4 UI & Inventory ergonomics:
    /// 1. Maps VR Grip+Trigger in UI menus to PlayerInputDispatcher.IsPressingAccessibilityKey()
    ///    for one-click TransferAllSameGroup in containers/crafters and keeping GroupSelector open.
    /// 2. Anchors GroupInfosDisplayer / PlanetInfosDisplayer tooltips directly next to the
    ///    VR laser hit point in the active window's plane instead of flat-screen InverseTransformVector.
    /// </summary>
    [HarmonyPatch]
    public static class UIErgonomicsPatches
    {
        private const float CursorGapPx = 44f;
        private const float ScreenMarginPx = 20f;

        [HarmonyPatch(typeof(PlayerInputDispatcher), nameof(PlayerInputDispatcher.IsPressingAccessibilityKey))]
        [HarmonyPostfix]
        public static void IsPressingAccessibilityKey_Postfix(ref bool __result)
        {
            if (__result || !Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            if (VRInputManager.IsUiMode && VRLaserPointer.IsQuickTransferModifierHeld)
            {
                __result = true;
            }
        }

        [HarmonyPatch(typeof(RectTransformPlaceInsideScreen), nameof(RectTransformPlaceInsideScreen.PlaceRectTransformInsideScreen))]
        [HarmonyPrefix]
        public static bool PlaceRectTransformInsideScreen_Prefix(RectTransformPlaceInsideScreen __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return true;

            if (__instance == null || __instance.containerRectTransform == null)
                return true;

            if (!VRLaserPointer.HasValidHit || VRLaserPointer.LastHitCanvas == null)
                return true;

            RectTransform? rootRt = __instance.GetComponent<RectTransform>();
            if (rootRt == null)
                return true;

            // Align tooltip canvas to the hovered window's plane before projecting the laser point
            Canvas? tooltipCanvas = __instance.GetComponent<Canvas>();
            if (tooltipCanvas != null && tooltipCanvas.isRootCanvas)
            {
                VRCanvasHandler.AlignTooltipToCanvas(tooltipCanvas.transform, VRLaserPointer.LastHitCanvas);
            }

            RectTransform box = __instance.containerRectTransform;
            Vector3 localHit = rootRt.InverseTransformPoint(VRLaserPointer.LastHitWorldPoint);

            Rect rootRect = rootRt.rect;
            Rect boxRect = box.rect;

            float leftExtent = boxRect.width * box.pivot.x;
            float rightExtent = boxRect.width * (1f - box.pivot.x);
            float bottomExtent = boxRect.height * box.pivot.y;
            float topExtent = boxRect.height * (1f - box.pivot.y);

            // Place to the right of the cursor; flip to the left if it would clip the right edge
            float x = localHit.x + CursorGapPx + leftExtent;
            if (x + rightExtent > rootRect.xMax - ScreenMarginPx)
            {
                x = localHit.x - CursorGapPx - rightExtent;
            }

            float y = localHit.y;

            float minX = rootRect.xMin + leftExtent + ScreenMarginPx;
            float maxX = rootRect.xMax - rightExtent - ScreenMarginPx;
            x = minX <= maxX ? Mathf.Clamp(x, minX, maxX) : 0f;

            float minY = rootRect.yMin + bottomExtent + ScreenMarginPx;
            float maxY = rootRect.yMax - topExtent - ScreenMarginPx;
            y = minY <= maxY ? Mathf.Clamp(y, minY, maxY) : 0f;

            box.localPosition = new Vector3(x, y, 0f);
            return false;
        }
    }
}
