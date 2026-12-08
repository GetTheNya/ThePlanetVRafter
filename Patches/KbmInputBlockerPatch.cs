using System.Collections.Generic;
using HarmonyLib;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Disables keyboard &amp; mouse input across gameplay, vehicles, and game UI in VR
    /// (preventing head rotation + stationary desktop mouse cursor from triggering phantom UI hovers),
    /// while preserving VRLaserPointer, VRVirtualKeyboard, external tools (UnityExplorer / BepInEx),
    /// and the DEBUG-only F10 toggle.
    /// Note: GamepadConfig.GetIsUsingController() remains false (KBM UI/physics mode).
    /// </summary>
    [HarmonyPatch]
    public static class KbmInputBlockerPatch
    {
        private static readonly InputBinding s_BlockedBindingMask = new InputBinding
        {
            groups = "__VR_KBM_DISABLED__"
        };

        private static readonly Dictionary<InputActionMap, InputBinding?> s_OriginalMapMasks =
            new Dictionary<InputActionMap, InputBinding?>(4);

        private static bool ShouldBlockKbm =>
            Plugin.IsVrEnabled &&
            VRManager.IsInitialized &&
            !VRInputManager.IsKbmInputAllowed;

        public static void RegisterAndSyncAsset(InputActionAsset? asset)
        {
            if (asset == null || asset.actionMaps.Count == 0)
                return;

            // Mask only actionMaps[0] (PlayerMovable gameplay/vehicle/shortcut bindings) so any shared UI map
            // does not interfere with external tools like UnityExplorer.
            InputActionMap gameplayMap = asset.actionMaps[0];
            if (gameplayMap == null)
                return;

            if (!s_OriginalMapMasks.ContainsKey(gameplayMap))
            {
                s_OriginalMapMasks[gameplayMap] = gameplayMap.bindingMask;
            }

            ApplyMaskToMap(gameplayMap);
        }

        public static void SyncAllKnownAssets()
        {
            foreach (var dispatcher in Object.FindObjectsByType<PlayerInputDispatcher>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (dispatcher != null) RegisterAndSyncAsset(dispatcher.inputMap);
            }

            foreach (var wgh in Object.FindObjectsByType<WindowsGamepadHandler>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (wgh != null) RegisterAndSyncAsset(wgh.InputMap);
            }

            foreach (var intro in Object.FindObjectsByType<Intro>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (intro != null) RegisterAndSyncAsset(intro.inputMap);
            }

            foreach (var kvp in s_OriginalMapMasks)
            {
                if (kvp.Key != null)
                {
                    ApplyMaskToMap(kvp.Key);
                }
            }
        }

        public static void RestoreAllInputAssets()
        {
            foreach (var kvp in s_OriginalMapMasks)
            {
                if (kvp.Key != null)
                {
                    kvp.Key.bindingMask = kvp.Value;
                }
            }
            s_OriginalMapMasks.Clear();
        }

        private static void ApplyMaskToMap(InputActionMap map)
        {
            if (ShouldBlockKbm)
            {
                map.bindingMask = s_BlockedBindingMask;
            }
            else if (s_OriginalMapMasks.TryGetValue(map, out InputBinding? originalMask))
            {
                map.bindingMask = originalMask;
            }
            else
            {
                map.bindingMask = null;
            }
        }

        // =====================================================================
        // 1. REGISTER GAME INPUT ACTION ASSETS ON START
        // =====================================================================

        [HarmonyPatch(typeof(PlayerInputDispatcher), "Start")]
        [HarmonyPostfix]
        private static void PlayerInputDispatcher_Start_Postfix(PlayerInputDispatcher __instance)
        {
            if (__instance != null)
            {
                RegisterAndSyncAsset(__instance.inputMap);
            }
        }

        [HarmonyPatch(typeof(WindowsGamepadHandler), "Start")]
        [HarmonyPostfix]
        private static void WindowsGamepadHandler_Start_Postfix(WindowsGamepadHandler __instance)
        {
            if (__instance != null)
            {
                RegisterAndSyncAsset(__instance.InputMap);
            }
        }

        [HarmonyPatch(typeof(Intro), "Start")]
        [HarmonyPostfix]
        private static void Intro_Start_Postfix(Intro __instance)
        {
            if (__instance != null)
            {
                RegisterAndSyncAsset(__instance.inputMap);
            }
        }

        // =====================================================================
        // 2. GAMEPLAY & VEHICLE INPUT BLOCKING
        // =====================================================================

        [HarmonyPatch(typeof(PlayerInputDispatcher), "Update")]
        [HarmonyPrefix]
        private static bool PlayerInputDispatcher_Update_Prefix()
        {
            // Returning false skips vanilla KBM polling; PlayerInputDispatcherUpdatePatch.Postfix
            // still executes afterwards to drive VR locomotion, sprint, and jump/jetpack.
            return !ShouldBlockKbm;
        }

        [HarmonyPatch(typeof(PlayerInputDispatcher), "OnActionPerformed")]
        [HarmonyPrefix]
        private static bool PlayerInputDispatcher_OnActionPerformed_Prefix()
        {
            return !ShouldBlockKbm;
        }

        // =====================================================================
        // 3. UI MOUSE RAYCAST, KEYBOARD NAVIGATION & TEXT INPUT BLOCKING
        // =====================================================================

        [HarmonyPatch(typeof(GraphicRaycaster), nameof(GraphicRaycaster.Raycast), new[] { typeof(PointerEventData), typeof(List<RaycastResult>) })]
        [HarmonyPrefix]
        private static bool GraphicRaycaster_Raycast_Prefix(
            GraphicRaycaster __instance,
            List<RaycastResult> resultAppendList)
        {
            if (!ShouldBlockKbm || VRLaserPointer.IsDispatchingRaycast || __instance == null)
                return true;

            Canvas? canvas = __instance.GetComponent<Canvas>();
            if (VRUIManager.IsExternalToolCanvas(canvas))
                return true;

            resultAppendList?.Clear();
            return false;
        }

        [HarmonyPatch(typeof(InputSystemUIInputModule), nameof(InputSystemUIInputModule.Process))]
        [HarmonyPrefix]
        private static void InputSystemUIInputModule_Process_Prefix(InputSystemUIInputModule __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            if (VRUIManager.IsExternalToolObject(__instance.gameObject))
                return;

            EventSystem? es = __instance.GetComponent<EventSystem>();
            if (es == null)
                return;

            bool allow = VRInputManager.IsKbmInputAllowed || VRUIManager.IsExternalToolObject(es.currentSelectedGameObject);
            if (es.sendNavigationEvents != allow)
            {
                es.sendNavigationEvents = allow;
            }
        }

        [HarmonyPatch(typeof(TMP_InputField), nameof(TMP_InputField.OnUpdateSelected))]
        [HarmonyPrefix]
        private static bool TMP_InputField_OnUpdateSelected_Prefix(TMP_InputField __instance)
        {
            if (!ShouldBlockKbm || __instance == null)
                return true;

            return VRUIManager.IsExternalToolObject(__instance.gameObject);
        }

        [HarmonyPatch(typeof(GamepadConfig), "OnNavigate")]
        [HarmonyPrefix]
        private static bool GamepadConfig_OnNavigate_Prefix() => !ShouldBlockKbm;

        [HarmonyPatch(typeof(GamepadConfig), "OnSubmit")]
        [HarmonyPrefix]
        private static bool GamepadConfig_OnSubmit_Prefix() => !ShouldBlockKbm;

        [HarmonyPatch(typeof(SaveFilesSelector), "Back")]
        [HarmonyPrefix]
        private static bool SaveFilesSelector_Back_Prefix() => !ShouldBlockKbm;

        [HarmonyPatch(typeof(UiWindowMap), "Update")]
        [HarmonyPrefix]
        private static bool UiWindowMap_Update_Prefix()
        {
            // Skips WASD/arrow keyboard panning; MapPatches.UpdatePostfix still runs VR thumbstick pan/zoom.
            return !ShouldBlockKbm;
        }

        [HarmonyPatch(typeof(UiWindowMap), "OnZoom")]
        [HarmonyPrefix]
        private static bool UiWindowMap_OnZoom_Prefix() => !ShouldBlockKbm;

        [HarmonyPatch(typeof(UiWindowMap), "OnCloseInput")]
        [HarmonyPrefix]
        private static bool UiWindowMap_OnCloseInput_Prefix() => !ShouldBlockKbm;

        [HarmonyPatch(typeof(UiWindowColorPicker), "Update")]
        [HarmonyPrefix]
        private static bool UiWindowColorPicker_Update_Prefix() => !ShouldBlockKbm;

        [HarmonyPatch(typeof(UiWindowChat), "OnNavigate")]
        [HarmonyPrefix]
        private static bool UiWindowChat_OnNavigate_Prefix() => !ShouldBlockKbm;

        [HarmonyPatch(typeof(UiWindowChat), nameof(UiWindowChat.OnSendText))]
        [HarmonyPrefix]
        private static bool UiWindowChat_OnSendText_Prefix(InputAction.CallbackContext context)
        {
            // ChatPatches calls OnSendText(default) where context.action == null; InputSystem callbacks have context.action != null.
            if (ShouldBlockKbm && context.action != null)
                return false;

            return true;
        }
    }
}
