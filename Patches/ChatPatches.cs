using System.Collections;
using HarmonyLib;
using SpaceCraft;
using TMPro;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Adapts UiWindowChat for VR: supports toggling chat via Right Stick Click (R3),
    /// auto-focuses the TMP_InputField and opens VRVirtualKeyboard immediately on open,
    /// hides non-VR gamepad send prompts, and routes VR keyboard ENTER / DONE actions
    /// through UiWindowChat.OnSendText.
    /// </summary>
    [HarmonyPatch(typeof(UiWindowChat))]
    public static class ChatPatches
    {
        private static AccessTools.FieldRef<UiWindowChat, GameObject?>? s_GamepadSendButtonRef;
        private static AccessTools.FieldRef<UiWindowChat, TMP_InputField?>? s_InputFieldRef;
        private static bool s_FieldRefsBound;

        private static void EnsureFieldRefs()
        {
            if (s_FieldRefsBound)
                return;

            s_FieldRefsBound = true;
            try
            {
                s_GamepadSendButtonRef = AccessTools.FieldRefAccess<UiWindowChat, GameObject?>("_gamepadSendButton");
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"[ChatPatches] Failed to bind UiWindowChat._gamepadSendButton: {ex.Message}");
            }

            try
            {
                s_InputFieldRef = AccessTools.FieldRefAccess<UiWindowChat, TMP_InputField?>("_inputField");
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"[ChatPatches] Failed to bind UiWindowChat._inputField: {ex.Message}");
            }
        }
        public static bool IsChatWindowOpen()
        {
            var wh = Managers.GetManager<WindowsHandler>();
            return wh != null && wh.GetOpenedUi() == DataConfig.UiType.Chat;
        }

        public static bool IsChatInputField(TMP_InputField? field)
        {
            if (field == null)
                return false;

            var chat = field.GetComponentInParent<UiWindowChat>();
            return chat != null && chat.isActiveAndEnabled;
        }

        public static void ToggleChatFromVr()
        {
            if (VRUIManager.IsIntroScene || VRSetupWizard.IsOpen || VRGameVersionWarning.IsOpen)
                return;

            var wh = Managers.GetManager<WindowsHandler>();
            if (wh == null)
                return;

            // Check _openedUi rather than window.activeSelf so a 5s incoming-message toast doesn't block opening chat
            if (wh.GetOpenedUi() == DataConfig.UiType.Chat)
            {
                VRVirtualKeyboard.Hide();
                wh.CloseAllWindows();
                return;
            }

            if (!wh.GetHasUiOpen())
            {
                wh.OpenAndReturnUi(DataConfig.UiType.Chat);
            }
        }

        public static bool TrySubmitFromVirtualKeyboard(TMP_InputField? field, bool closeKeyboardOnly)
        {
            if (field == null)
                return false;

            var chat = field.GetComponentInParent<UiWindowChat>();
            if (chat == null || !chat.isActiveAndEnabled)
                return false;

            string text = (field.text ?? string.Empty).Trim();

            if (closeKeyboardOnly)
            {
                if (text.Length > 0 && ChatHandler.Instance != null)
                {
                    chat.OnSendText(default);
                }
                return true;
            }

            if (text.Length > 0)
            {
                if (ChatHandler.Instance != null)
                {
                    chat.OnSendText(default);
                }
                else
                {
                    field.text = string.Empty;
                }
                FocusAndOpenKeyboard(field);
            }
            else
            {
                VRVirtualKeyboard.Hide();
                Managers.GetManager<WindowsHandler>()?.CloseAllWindows();
            }

            return true;
        }

        private static void FocusAndOpenKeyboard(TMP_InputField? field)
        {
            if (field == null || field.readOnly || !field.interactable || !field.gameObject.activeInHierarchy)
                return;

            EventSystem? es = EventSystem.current;
            if (es != null && es.currentSelectedGameObject != field.gameObject)
            {
                es.SetSelectedGameObject(field.gameObject);
            }

            field.Select();
            field.ActivateInputField();
            VRVirtualKeyboard.OpenFor(field);
        }

        private static IEnumerator EnsureChatFocusedNextFrame(UiWindowChat window, TMP_InputField? field)
        {
            yield return null;

            if (!Plugin.IsVrEnabled || VRManager.IsShuttingDown || !VRManager.IsInitialized)
                yield break;

            if (window == null || !window.isActiveAndEnabled || field == null || !field.gameObject.activeInHierarchy)
                yield break;

            var wh = Managers.GetManager<WindowsHandler>();
            if (wh == null || wh.GetOpenedUi() != DataConfig.UiType.Chat)
                yield break;

            if (!field.isFocused || !VRVirtualKeyboard.IsVisible)
            {
                FocusAndOpenKeyboard(field);
            }

            VRVirtualKeyboard.Recenter();
        }

        [HarmonyPatch("OnOpen")]
        [HarmonyPostfix]
        private static void OnOpenPostfix(UiWindowChat __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            EnsureFieldRefs();

            GameObject? gamepadSendButton = s_GamepadSendButtonRef != null ? s_GamepadSendButtonRef(__instance) : null;
            if (gamepadSendButton != null && gamepadSendButton.activeSelf)
            {
                gamepadSendButton.SetActive(false);
            }

            TMP_InputField? inputField = s_InputFieldRef != null ? s_InputFieldRef(__instance) : __instance.GetComponentInChildren<TMP_InputField>(true);
            if (inputField != null)
            {
                FocusAndOpenKeyboard(inputField);
                __instance.StartCoroutine(EnsureChatFocusedNextFrame(__instance, inputField));
            }
        }

        [HarmonyPatch("OnClose")]
        [HarmonyPostfix]
        private static void OnClosePostfix()
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            if (VRVirtualKeyboard.IsVisible)
            {
                VRVirtualKeyboard.Hide();
            }
        }
    }
}
