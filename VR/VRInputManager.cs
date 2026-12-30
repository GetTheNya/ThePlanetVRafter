using System;
using BepInEx.Logging;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using UnityEngine.XR;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;

namespace ThePlanetVRafter.VR
{
    public enum VRInputState
    {
        UI_Menu,
        Gameplay,
        Teleport_Aiming,
        Building_Hologram,
        Driving_Vehicle,
        Emote_ThirdPerson
    }

    /// <summary>
    /// Stage 2 VR Input State Machine, Smooth Locomotion, Snap/Smooth Turn, and Gameplay Action Bindings.
    /// Keeps keyboard &amp; mouse functional when VR controls are idle.
    /// </summary>
    [DefaultExecutionOrder(-30)]
    public class VRInputManager : MonoBehaviour
    {
        private const float BuildWheelHoldThreshold = 0.25f;
        private const float PauseMenuHoldThreshold = 0.45f;

        private static ManualLogSource? _log;
        private static GameObject? _managerGo;
        private static VRInputManager? _instance;

        public static VRInputState CurrentState { get; private set; } = VRInputState.UI_Menu;
        public static bool IsUiMode => CurrentState == VRInputState.UI_Menu;
        public static float ActiveSmoothTurnRatio { get; private set; }

#if DEBUG
        private static bool s_DebugKbmEnabled;
#endif
        public static bool IsKbmInputAllowed
        {
            get
            {
#if DEBUG
                return s_DebugKbmEnabled;
#else
                return false;
#endif
            }
        }

        // Cached zero-GC delegates & FieldRefs for locomotion, audio, and co-op sync
        private static Action<PlayerMovable, Vector2>? s_InputOnMove;
        private static Action<PlayerMovable, float>? s_InputOnJump;
        private static AccessTools.FieldRef<PlayerMovable, float>? s_MovableRunActionRef;
        private static AccessTools.FieldRef<PlayerMovable, float>? s_MovableRunRawRef;

        private static AccessTools.FieldRef<PlayerInputDispatcher, PlayerMovable>? s_DispatcherMovableRef;
        private static AccessTools.FieldRef<PlayerInputDispatcher, PlayerAudio>? s_DispatcherAudioRef;
        private static AccessTools.FieldRef<PlayerInputDispatcher, PlayerShareState>? s_DispatcherShareStateRef;

        private static Action<PlayerAudio, Vector2>? s_AudioInputOnMove;
        private static Action<PlayerAudio, float>? s_AudioInputOnRun;
        private static Action<PlayerShareState, float>? s_ShareStateInputOnJump;

        private static Action<PlayerInputDispatcher>? s_OnAction;
        private static Action<PlayerInputDispatcher>? s_OnCancelAction;
        private static Action<PlayerInputDispatcher>? s_OnOpenInventory;
        private static Action<PlayerInputDispatcher>? s_OnOpenConstruction;
        private static Action<PlayerInputDispatcher>? s_OnEscape;
        private static Action<PlayerInputDispatcher>? s_OnCloseUi;
        private static Action<PlayerInputDispatcher>? s_OnToggleLight;
        private static Action<PlayerInputDispatcher, Vector2>? s_OnRotateObject;

        private static AccessTools.FieldRef<ActionMinable, bool>? s_ActionMinableMiningRef;
        private static Action<Actionnable>? s_ActionnableOnHover;

        // Continuous locomotion outputs (consumed by PlayerInputDispatcherUpdatePatch)
        private Vector2 _currentMoveInput;
        private bool _vrMoveActive;
        private bool _vrWasMoving;

        private bool _sprintToggled;
        private bool _vrWasRunning;

        private bool _jumpHeld;
        private bool _vrWasJumping;
        private bool _vrJumpEdgePending;

        // Turning / tool cycle detent states
        private bool _snapTurnReady = true;
        private bool _rotateToolReady = true;

        // Edge-detection states
        private bool _prevLeftStickClick;
        private bool _prevRightStickClick;
        private bool _prevDomTrigger;
        private bool _prevDomGrip;
        private bool _prevButtonA;
        private bool _prevButtonB;
        private bool _prevButtonX;
        private bool _prevButtonY;
        private bool _prevLeftMenu;

        // Input bleed guards across state transitions
        private bool _suppressTriggerUntilRelease;
        private bool _suppressThrottleUntilRelease;
        private bool _suppressBrakeUntilRelease;
        private bool _suppressDomGripUntilRelease;
        private bool _suppressButtonBUntilRelease;
        private bool _suppressButtonAUntilRelease;
        private bool _suppressButtonXUntilRelease;
        private bool _buildBtnDown;
        private float _buildBtnDownTime;
        private bool _buildBtnHoldTriggered;
        private bool _buildWheelOpenedByCurrentHold;
        private bool _pauseHoldBtnDown;
        private float _pauseHoldBtnDownTime;
        private bool _pauseHoldTriggered;
        private bool _teleportCancelledUntilRelease;
        private bool _emoteStickCancelArmed;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            CacheDelegates();

            if (_managerGo == null)
            {
                _managerGo = new GameObject("VRInputManager");
                DontDestroyOnLoad(_managerGo);
                _instance = _managerGo.AddComponent<VRInputManager>();
            }

            Patches.KbmInputBlockerPatch.SyncAllKnownAssets();
            _log.LogInfo("[VRInputManager] Initialized VR Input & Locomotion Manager.");
        }

        public static void Shutdown()
        {
            CurrentState = VRInputState.UI_Menu;
#if DEBUG
            s_DebugKbmEnabled = false;
#endif
            UI.VRBuildWheel.Shutdown();
            Patches.KbmInputBlockerPatch.RestoreAllInputAssets();
            if (_managerGo != null)
            {
                Destroy(_managerGo);
                _managerGo = null;
                _instance = null;
            }
        }

        public static bool TryOpenPauseMenuFromWrist()
        {
            if (!VRManager.IsInitialized || VRManager.IsShuttingDown || VRManager.IsQuitting)
                return false;

            if (UI.VRUIManager.IsIntroScene || VRGameContext.IsAnyWindowOrMenuOpen())
                return false;

            if (UI.VRBuildWheel.IsOpen)
            {
                _instance?.CloseBuildWheel();
            }

            if (VRConfig.HoldToMine != null && VRConfig.HoldToMine.Value)
            {
                TryStopHoldMining(rehover: false);
            }

            var dispatcher = VRGameContext.GetActiveDispatcher();
            if (dispatcher == null || s_OnEscape == null)
                return false;

            if (_instance != null)
            {
                _instance._suppressTriggerUntilRelease = true;
            }
            VRControllerManager.SuppressActiveLaserTriggerUntilRelease();
            s_OnEscape.Invoke(dispatcher);
            return true;
        }

        private static void CacheDelegates()
        {
            s_InputOnMove = CreateDelegate<Action<PlayerMovable, Vector2>>(typeof(PlayerMovable), "InputOnMove", typeof(Vector2));
            s_InputOnJump = CreateDelegate<Action<PlayerMovable, float>>(typeof(PlayerMovable), "InputOnJump", typeof(float));

            s_MovableRunActionRef = BindFieldRef<PlayerMovable, float>("_runActionValue");
            s_MovableRunRawRef = BindFieldRef<PlayerMovable, float>("_runRawValue");

            s_DispatcherMovableRef = BindFieldRef<PlayerInputDispatcher, PlayerMovable>("_playerMovable");
            s_DispatcherAudioRef = BindFieldRef<PlayerInputDispatcher, PlayerAudio>("_playerAudio");
            s_DispatcherShareStateRef = BindFieldRef<PlayerInputDispatcher, PlayerShareState>("_playerShareState");

            s_AudioInputOnMove = CreateDelegate<Action<PlayerAudio, Vector2>>(typeof(PlayerAudio), "InputOnMove", typeof(Vector2));
            s_AudioInputOnRun = CreateDelegate<Action<PlayerAudio, float>>(typeof(PlayerAudio), "InputOnRun", typeof(float));
            s_ShareStateInputOnJump = CreateDelegate<Action<PlayerShareState, float>>(typeof(PlayerShareState), "InputOnJump", typeof(float));

            s_OnAction = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnActionDispatcher");
            s_OnCancelAction = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnCancelActionDispatcher");
            s_OnOpenInventory = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnOpenInventoryDispatcher");
            s_OnOpenConstruction = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnOpenConstructionDispatcher");
            s_OnEscape = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnEscapeDispatcher");
            s_OnCloseUi = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnCloseUiDispatcher");
            s_OnToggleLight = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnToggleLightDispatcher");
            s_OnRotateObject = CreateDelegate<Action<PlayerInputDispatcher, Vector2>>(typeof(PlayerInputDispatcher), "OnRotateObjectDispatcher", typeof(Vector2));

            try
            {
                s_ActionMinableMiningRef = AccessTools.FieldRefAccess<ActionMinable, bool>("_mining");
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRInputManager] Failed to bind ActionMinable._mining: {ex.Message}");
            }
            s_ActionnableOnHover = CreateDelegate<Action<Actionnable>>(typeof(Actionnable), "OnHover");
        }

        private static T? CreateDelegate<T>(Type type, string methodName, params Type[] paramTypes) where T : Delegate
        {
            var mi = paramTypes.Length > 0
                ? AccessTools.Method(type, methodName, paramTypes)
                : AccessTools.Method(type, methodName, Type.EmptyTypes);

            if (mi == null)
            {
                _log?.LogWarning($"[VRInputManager] Method not found: {type.Name}.{methodName}");
                return null;
            }

            try
            {
                return (T)Delegate.CreateDelegate(typeof(T), mi);
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRInputManager] Failed to bind delegate for {type.Name}.{methodName}: {ex.Message}");
                return null;
            }
        }

        private static AccessTools.FieldRef<T, F>? BindFieldRef<T, F>(string fieldName)
        {
            try
            {
                return AccessTools.FieldRefAccess<T, F>(fieldName);
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRInputManager] Failed to bind {typeof(T).Name}.{fieldName}: {ex.Message}");
                return null;
            }
        }

        private void Update()
        {
#if DEBUG
            if (VRManager.IsInitialized && !VRManager.IsShuttingDown && !VRManager.IsQuitting)
            {
                var kb = UnityEngine.InputSystem.Keyboard.current;
                if (kb != null && kb.f10Key.wasPressedThisFrame)
                {
                    s_DebugKbmEnabled = !s_DebugKbmEnabled;
                    Patches.KbmInputBlockerPatch.SyncAllKnownAssets();
                    if (!s_DebugKbmEnabled)
                    {
                        ClearKbmResidualMotion();
                    }
                    _log?.LogInfo($"[VRInputManager] DEBUG KBM input {(s_DebugKbmEnabled ? "ENABLED" : "DISABLED")} (F10).");
                    UI.VRWristHud.ShowTaskToast(
                        "DEBUG KBM",
                        s_DebugKbmEnabled ? "Keyboard & Mouse ENABLED (F10)" : "Keyboard & Mouse DISABLED (F10)",
                        isComplete: !s_DebugKbmEnabled);
                }
            }

            if (Diagnostics.VROffsetCalibrator.IsActive)
                return;
#endif

            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            ActiveSmoothTurnRatio = 0f;

            // 1. Read OpenXR controller inputs via shared VRControllerInput
            InputDevice leftDev = VRControllerManager.LeftDevice;
            InputDevice rightDev = VRControllerManager.RightDevice;
            XRNode domNode = VRControllerManager.DominantNode;
            XRNode offNode = VRControllerManager.OffhandNode;
            InputDevice domDev = VRControllerManager.DominantDevice;
            InputDevice offDev = VRControllerManager.OffhandDevice;

            Vector2 leftStick = VRControllerInput.ReadStick(XRNode.LeftHand, leftDev);
            Vector2 rightStick = VRControllerInput.ReadStick(XRNode.RightHand, rightDev);

            bool leftStickClick = VRControllerInput.ReadStickClick(XRNode.LeftHand, leftDev);
            bool rightStickClick = VRControllerInput.ReadStickClick(XRNode.RightHand, rightDev);

            bool domTrigger = VRControllerInput.ReadTriggerPressed(domNode, domDev);
            bool domGrip = VRControllerInput.ReadGripPressed(domNode, domDev);

            bool offTrigger = VRControllerInput.ReadTriggerPressed(offNode, offDev);
            bool offGrip = VRControllerInput.ReadGripPressed(offNode, offDev);

            bool buttonA = VRControllerInput.ReadPrimaryButton(XRNode.RightHand, rightDev);
            bool buttonB = VRControllerInput.ReadSecondaryButton(XRNode.RightHand, rightDev);
            bool buttonX = VRControllerInput.ReadPrimaryButton(XRNode.LeftHand, leftDev);
            bool buttonY = VRControllerInput.ReadSecondaryButton(XRNode.LeftHand, leftDev);
            bool leftMenu = VRControllerInput.ReadMenuButton(XRNode.LeftHand, leftDev);

            // Clear bleed guards once controls are released
            if (!domTrigger && !offTrigger) _suppressTriggerUntilRelease = false;
            if (!domGrip) _suppressDomGripUntilRelease = false;
            if (!buttonB) _suppressButtonBUntilRelease = false;
            if (!buttonA) _suppressButtonAUntilRelease = false;
            if (!buttonX) _suppressButtonXUntilRelease = false;

            // 2. Update Input State Machine & Process state-specific controls
            if (VRGameContext.IsAnyWindowOrMenuOpen())
            {
                TransitionToState(VRInputState.UI_Menu, buttonA, buttonB, domGrip);
                ResetGameplayContinuousInputs();
                VRVehicleController.ClearDrivingInputs();
                HandleMenuButtons(buttonB, buttonX, leftMenu, rightStickClick);
            }
            else if (VRVehicleController.IsDriving)
            {
                TransitionToState(VRInputState.Driving_Vehicle, buttonA, buttonB, domGrip);
                ResetGameplayContinuousInputs(resetSnapTurn: false);
                HandleVehicleDriving(leftDev, rightDev, leftStick, rightStick, leftStickClick, rightStickClick, buttonA, buttonB, buttonX, buttonY, leftMenu);
            }
            else if (VREmoteController.IsActive)
            {
                VRVehicleController.ClearDrivingInputs();
                TransitionToState(VRInputState.Emote_ThirdPerson, buttonA, buttonB, domGrip);
                ResetGameplayContinuousInputs(resetSnapTurn: false);
                HandleEmoteThirdPerson(leftStick, rightStick, rightStickClick, domGrip, buttonA, buttonB, leftMenu);
            }
            else
            {
                VRVehicleController.ClearDrivingInputs();
                if (CurrentState == VRInputState.UI_Menu || CurrentState == VRInputState.Driving_Vehicle || CurrentState == VRInputState.Emote_ThirdPerson)
                {
                    TransitionToState(VRInputState.Gameplay, buttonA, buttonB, domGrip);
                }

                if (UI.VRBuildWheel.IsOpen)
                {
                    VRTeleportController.CancelAim();
                    VRInputState wheelState = IsGhostActive()
                        ? VRInputState.Building_Hologram
                        : VRInputState.Gameplay;
                    TransitionToState(wheelState, buttonA, buttonB, domGrip);

                    HandleGameplayLocomotion(leftStick, leftStickClick, buttonA);
                    HandleGameplayTurning(rightStick.x);
                    HandleBuildWheelInput(domTrigger, domGrip, buttonB, buttonX, leftMenu);
                }
                else
                {
                    HandleGameplayTeleport(leftStick, offGrip, offTrigger, domGrip);

                    bool isBuilding = IsGhostActive();
                    VRInputState postTeleportState = VRTeleportController.IsAiming
                        ? VRInputState.Teleport_Aiming
                        : (isBuilding ? VRInputState.Building_Hologram : VRInputState.Gameplay);
                    TransitionToState(postTeleportState, buttonA, buttonB, domGrip);

                    HandleGameplayLocomotion(leftStick, leftStickClick, buttonA);
                    HandleGameplayTurning(rightStick.x);
                    HandleGameplayActions(rightStick.y, rightStickClick, domTrigger, domGrip, offTrigger, buttonB, buttonX, buttonY, leftMenu);
                }
            }

            // 3. Update previous button states
            _prevLeftStickClick = leftStickClick;
            _prevRightStickClick = rightStickClick;
            _prevDomTrigger = domTrigger;
            _prevDomGrip = domGrip;
            _prevButtonA = buttonA;
            _prevButtonB = buttonB;
            _prevButtonX = buttonX;
            _prevButtonY = buttonY;
            _prevLeftMenu = leftMenu;
        }

        private void TransitionToState(VRInputState newState, bool buttonA, bool buttonB, bool rightGrip)
        {
            if (newState == CurrentState)
                return;

            VRInputState oldState = CurrentState;
            CurrentState = newState;

            if (oldState == VRInputState.UI_Menu && newState != VRInputState.UI_Menu)
            {
                // Prevent closing a menu with Trigger / A / B from firing tools or jumping on the same frame
                CancelPauseHoldTracking();
                _suppressTriggerUntilRelease = true;
                _suppressButtonBUntilRelease = true;
                _suppressButtonAUntilRelease = true;
                _suppressButtonXUntilRelease = true;
            }
            else if (oldState == VRInputState.Driving_Vehicle && newState != VRInputState.UI_Menu)
            {
                // Prevent exiting the rover with B or holding gas/jetpack from triggering gameplay actions
                CancelPauseHoldTracking();
                _suppressTriggerUntilRelease = true;
                _suppressButtonBUntilRelease = true;
                _suppressButtonAUntilRelease = true;
                _suppressButtonXUntilRelease = true;
            }
            else if (oldState == VRInputState.Emote_ThirdPerson && newState != VRInputState.UI_Menu)
            {
                // Prevent exiting an emote with B/A/Grip from firing tools or opening inventory on the same frame
                CancelPauseHoldTracking();
                _suppressTriggerUntilRelease = true;
                _suppressButtonBUntilRelease = true;
                _suppressButtonAUntilRelease = true;
                _suppressDomGripUntilRelease = true;
                _suppressButtonXUntilRelease = true;
            }
            else if (newState == VRInputState.UI_Menu)
            {
                if (VRConfig.HoldToMine.Value)
                {
                    TryStopHoldMining(rehover: false);
                }
                CancelPauseHoldTracking();
                if (buttonB) _suppressButtonBUntilRelease = true;
                ResetGameplayContinuousInputs();
                CloseBuildWheel();
            }
            else if (oldState == VRInputState.Teleport_Aiming && newState != VRInputState.UI_Menu)
            {
                if (buttonA)
                {
                    _suppressButtonAUntilRelease = true;
                }
                if (rightGrip)
                {
                    _suppressDomGripUntilRelease = true;
                }
            }

            if (newState == VRInputState.Driving_Vehicle)
            {
                if (VRConfig.HoldToMine.Value)
                {
                    TryStopHoldMining(rehover: false);
                }
                CancelPauseHoldTracking();
                _suppressThrottleUntilRelease = true;
                _suppressBrakeUntilRelease = true;
                if (buttonA) _suppressButtonAUntilRelease = true;
                if (buttonB) _suppressButtonBUntilRelease = true;
                CloseBuildWheel();
            }
            else if (newState == VRInputState.Emote_ThirdPerson)
            {
                if (VRConfig.HoldToMine.Value)
                {
                    TryStopHoldMining(rehover: false);
                }
                CancelPauseHoldTracking();
                _emoteStickCancelArmed = false;
                if (buttonA) _suppressButtonAUntilRelease = true;
                if (buttonB) _suppressButtonBUntilRelease = true;
                if (rightGrip) _suppressDomGripUntilRelease = true;
                CloseBuildWheel();
            }
        }

        private void ResetGameplayContinuousInputs(bool resetSnapTurn = true)
        {
            _currentMoveInput = Vector2.zero;
            _vrMoveActive = false;
            _sprintToggled = false;
            _jumpHeld = false;
            _vrJumpEdgePending = false;
            if (resetSnapTurn) _snapTurnReady = true;
            _rotateToolReady = true;
            VRTeleportController.CancelAim();
            _teleportCancelledUntilRelease = false;
        }

#if DEBUG
        private static void ClearKbmResidualMotion()
        {
            VRVehicleController.ClearDrivingInputs();

            var dispatcher = VRGameContext.GetActiveDispatcher();
            if (dispatcher == null)
                return;

            var movable = s_DispatcherMovableRef != null
                ? s_DispatcherMovableRef(dispatcher)
                : dispatcher.GetComponent<PlayerMovable>();
            if (movable == null)
                return;

            var audio = s_DispatcherAudioRef != null
                ? s_DispatcherAudioRef(dispatcher)
                : dispatcher.GetComponent<PlayerAudio>();

            var shareState = s_DispatcherShareStateRef != null
                ? s_DispatcherShareStateRef(dispatcher)
                : dispatcher.GetComponent<PlayerShareState>();

            s_InputOnMove?.Invoke(movable, Vector2.zero);
            if (audio != null) s_AudioInputOnMove?.Invoke(audio, Vector2.zero);

            if (s_MovableRunActionRef != null) s_MovableRunActionRef(movable) = 0f;
            if (s_MovableRunRawRef != null) s_MovableRunRawRef(movable) = 0f;
            if (audio != null) s_AudioInputOnRun?.Invoke(audio, 0f);

            s_InputOnJump?.Invoke(movable, 0f);
            if (shareState != null) s_ShareStateInputOnJump?.Invoke(shareState, 0f);
        }
#endif

        private void HandleMenuButtons(bool buttonB, bool buttonX, bool leftMenu, bool rightStickClick)
        {
            if (UI.VRGameVersionWarning.IsOpen)
            {
                return;
            }

            if (UI.VRUpdateChangelogPopup.IsOpen)
            {
                if (buttonB && !_prevButtonB && !_suppressButtonBUntilRelease)
                {
                    _suppressButtonBUntilRelease = true;
                    UI.VRUpdateChangelogPopup.Close();
                }
                return;
            }

            if (UI.VRSetupWizard.IsOpen)
            {
                if (!UI.VRUIManager.IsIntroScene)
                {
                    if (ProcessPauseHoldButton(
                        buttonB,
                        onShortTap: UI.VRSetupWizard.HandleBackButton,
                        onHold: () =>
                        {
                            VRHaptics.PulsePauseHoldConfirm();
                            UI.VRSetupWizard.HandleMenuButton();
                            return true;
                        }))
                    {
                        return;
                    }
                }
                else if (buttonB && !_prevButtonB && !_suppressButtonBUntilRelease)
                {
                    _suppressButtonBUntilRelease = true;
                    UI.VRSetupWizard.HandleBackButton();
                }

                if (leftMenu && !_prevLeftMenu)
                {
                    UI.VRSetupWizard.HandleMenuButton();
                }
                return;
            }

            if (UI.VRUIManager.IsIntroScene)
                return;

            if (rightStickClick && !_prevRightStickClick && Patches.ChatPatches.IsChatWindowOpen())
            {
                Patches.ChatPatches.ToggleChatFromVr();
                return;
            }

            var dispatcher = VRGameContext.GetActiveDispatcher();
            var wh = Managers.GetManager<WindowsHandler>();
            if (dispatcher == null && wh == null)
                return;

            if (ProcessPauseHoldButton(
                buttonB,
                onShortTap: () =>
                {
                    if (UI.VRVirtualKeyboard.IsVisible)
                    {
                        UI.VRVirtualKeyboard.Hide();
                    }
                    if (dispatcher != null && s_OnCloseUi != null)
                        s_OnCloseUi(dispatcher);
                    else if (dispatcher != null && s_OnEscape != null)
                        s_OnEscape(dispatcher);
                    else
                        wh?.CloseAllWindows();
                },
                onHold: () => TryToggleOrJumpToPauseFromMenu(dispatcher, wh)))
            {
                return;
            }
            else if (leftMenu && !_prevLeftMenu)
            {
                if (dispatcher != null && s_OnEscape != null)
                    s_OnEscape(dispatcher);
                else
                    wh?.ToggleUi(DataConfig.UiType.Pause);
            }
            else if (buttonX && !_prevButtonX && !_suppressButtonXUntilRelease)
            {
                if (wh != null && wh.GetOpenedUi() == DataConfig.UiType.Construction && dispatcher != null)
                {
                    _suppressButtonXUntilRelease = true;
                    s_OnCloseUi?.Invoke(dispatcher);
                }
            }
        }

        private void HandleGameplayLocomotion(Vector2 leftStick, bool leftStickClick, bool buttonA)
        {
            bool isTeleportAiming = CurrentState == VRInputState.Teleport_Aiming;
            if (isTeleportAiming || VRConfig.LocomotionType.Value == LocomotionMode.Teleport)
            {
                _vrMoveActive = false;
                _currentMoveInput = Vector2.zero;
                _sprintToggled = false;
                bool wantJump = !isTeleportAiming && buttonA && !_suppressButtonAUntilRelease;
                if (wantJump && !_jumpHeld) _vrJumpEdgePending = true;
                _jumpHeld = wantJump;
                return;
            }

            Vector2 move = VRControllerInput.ApplyRadialDeadzone(leftStick, VRControllerInput.GetStickDeadzone());
            _vrMoveActive = move.sqrMagnitude > 0.0001f;
            _currentMoveInput = _vrMoveActive ? move : Vector2.zero;

            if (!_vrMoveActive)
            {
                _sprintToggled = false;
            }
            else if (leftStickClick && !_prevLeftStickClick)
            {
                _sprintToggled = !_sprintToggled;
            }

            bool jumpNow = buttonA && !_suppressButtonAUntilRelease;
            if (jumpNow && !_jumpHeld)
            {
                _vrJumpEdgePending = true;
            }
            _jumpHeld = jumpNow;
        }

        private void HandleGameplayTeleport(Vector2 leftStick, bool leftGrip, bool leftTrigger, bool rightGrip)
        {
            var mode = VRConfig.LocomotionType.Value;
            if (mode == LocomotionMode.Smooth)
            {
                if (VRTeleportController.IsAiming) VRTeleportController.CancelAim();
                _teleportCancelledUntilRelease = false;
                return;
            }

            float snapRelease = VRControllerInput.GetSnapReleaseThreshold(VRControllerInput.GetStickDeadzone());
            bool wantAim = mode == LocomotionMode.Hybrid
                ? leftGrip
                : (VRTeleportController.IsAiming
                    ? leftStick.magnitude > snapRelease
                    : leftStick.y >= VRControllerInput.SnapEngageThreshold);

            if (!wantAim)
            {
                if (VRTeleportController.IsAiming && !_teleportCancelledUntilRelease)
                {
                    VRTeleportController.ExecuteAndEndAim();
                }
                else if (VRTeleportController.IsAiming)
                {
                    VRTeleportController.CancelAim();
                }
                _teleportCancelledUntilRelease = false;
                return;
            }

            if (_teleportCancelledUntilRelease)
                return;

            // Cancel teleport without moving if Left Trigger or Right Grip is pressed while aiming
            if (leftTrigger || rightGrip)
            {
                if (VRTeleportController.IsAiming && rightGrip)
                {
                    _suppressDomGripUntilRelease = true;
                }
                VRTeleportController.CancelAim();
                _teleportCancelledUntilRelease = true;
                return;
            }

            if (!VRTeleportController.IsAiming)
            {
                VRTeleportController.BeginAim();
            }
        }

        private void HandleVehicleDriving(
            InputDevice leftDev,
            InputDevice rightDev,
            Vector2 leftStick,
            Vector2 rightStick,
            bool leftStickClick,
            bool rightStickClick,
            bool buttonA,
            bool buttonB,
            bool buttonX,
            bool buttonY,
            bool leftMenu)
        {
            float deadzone = VRControllerInput.GetStickDeadzone();
            float steer = VRControllerInput.ApplyAxialDeadzone(leftStick.x, deadzone);

            float rawThrottle = VRControllerInput.ReadTriggerValue(XRNode.RightHand, rightDev);
            float rawBrake = VRControllerInput.ReadTriggerValue(XRNode.LeftHand, leftDev);

            if (rawThrottle <= 0.05f) _suppressThrottleUntilRelease = false;
            if (rawBrake <= 0.05f) _suppressBrakeUntilRelease = false;

            float throttle = (_suppressThrottleUntilRelease || UI.VRWristHud.IsInteractingWithWatch)
                ? 0f
                : rawThrottle;
            float brake = _suppressBrakeUntilRelease ? 0f : rawBrake;
            bool jetpack = buttonA && !_suppressButtonAUntilRelease;

            VRVehicleController.SetDrivingInputs(throttle, brake, steer, jetpack, leftStickClick);

            // Optional cockpit snap/smooth turn via Right Stick X
            float deltaYaw = ComputeTurnDeltaYaw(rightStick.x);
            if (Mathf.Abs(deltaYaw) > 0.0001f)
            {
                VRVehicleController.ApplyCockpitTurn(deltaYaw);
            }

            // B (Tap) -> Exit Nomad Rover | B (Hold) -> Pause Menu
            if (ProcessPauseHoldButton(buttonB, VRVehicleController.TriggerExitVehicle))
                return;

            // Y -> Rover Headlights
            if (buttonY && !_prevButtonY)
            {
                VRVehicleController.TriggerSwitchLights();
            }

            // X -> Unflip / Reset Rover
            if (buttonX && !_prevButtonX)
            {
                VRVehicleController.TriggerResetVehicle();
            }

            // Left Menu -> Pause Menu
            if (leftMenu && !_prevLeftMenu)
            {
                var dispatcher = VRGameContext.GetActiveDispatcher();
                if (dispatcher != null)
                {
                    s_OnEscape?.Invoke(dispatcher);
                }
            }
            else if (rightStickClick && !_prevRightStickClick)
            {
                Patches.ChatPatches.ToggleChatFromVr();
            }
        }

        private void HandleEmoteThirdPerson(
            Vector2 leftStick,
            Vector2 rightStick,
            bool rightStickClick,
            bool domGrip,
            bool buttonA,
            bool buttonB,
            bool leftMenu)
        {
            if (VREmoteController.IsCutsceneActive)
            {
                if (ProcessPauseHoldButton(buttonB, onShortTap: null))
                    return;

                if (leftMenu && !_prevLeftMenu)
                {
                    var dispatcher = VRGameContext.GetActiveDispatcher();
                    if (dispatcher != null)
                    {
                        s_OnEscape?.Invoke(dispatcher);
                    }
                }
                return;
            }

            // Right Stick X -> Orbit 3rd-person camera around the emoting character
            float deltaYaw = ComputeTurnDeltaYaw(rightStick.x);
            if (Mathf.Abs(deltaYaw) > 0.0001f)
            {
                VREmoteController.ApplyOrbitTurn(deltaYaw);
            }

            // Left Stick movement (once centered after entry) or A / Dominant Grip cancels the emote
            if (leftStick.magnitude < 0.35f)
            {
                _emoteStickCancelArmed = true;
            }

            bool stickCancel = _emoteStickCancelArmed && VREmoteController.CanCancelWithStick && leftStick.magnitude >= 0.65f;
            bool buttonCancel =
                (buttonA && !_prevButtonA && !_suppressButtonAUntilRelease) ||
                (domGrip && !_prevDomGrip && !_suppressDomGripUntilRelease);

            if (stickCancel || buttonCancel)
            {
                CancelPauseHoldTracking();
                VREmoteController.TriggerExitEmote();
                return;
            }

            // B (Tap) -> Exit Emote | B (Hold) -> Pause Menu
            if (ProcessPauseHoldButton(buttonB, VREmoteController.TriggerExitEmote))
                return;

            if (leftMenu && !_prevLeftMenu)
            {
                var dispatcher = VRGameContext.GetActiveDispatcher();
                if (dispatcher != null)
                {
                    s_OnEscape?.Invoke(dispatcher);
                }
            }
            else if (rightStickClick && !_prevRightStickClick)
            {
                Patches.ChatPatches.ToggleChatFromVr();
            }
        }

        private float ComputeTurnDeltaYaw(float stickX)
        {
            if (VRConfig.TurningMode.Value == TurnMode.Snap)
            {
                int dir = VRControllerInput.TryTriggerDetent(stickX, ref _snapTurnReady);
                return dir != 0 ? dir * VRConfig.SnapTurnAngle.Value : 0f;
            }

            float norm = VRControllerInput.ApplyAxialDeadzone(stickX, VRControllerInput.GetStickDeadzone());
            ActiveSmoothTurnRatio = Mathf.Abs(norm);
            return ActiveSmoothTurnRatio > 0f ? norm * VRConfig.SmoothTurnSpeed.Value * Time.deltaTime : 0f;
        }

        private void HandleGameplayTurning(float stickX)
        {
            float deltaYaw = ComputeTurnDeltaYaw(stickX);
            if (Mathf.Abs(deltaYaw) > 0.0001f)
            {
                ApplyPlayerYawTurn(deltaYaw);
            }
        }

        private static void ApplyPlayerYawTurn(float deltaYaw)
        {
            var player = VRGameContext.GetActivePlayer();
            if (player == null)
                return;

            Camera? cam = VRGameContext.GetActiveCamera();
            Transform playerTransform = player.transform;

            if (cam == null)
            {
                playerTransform.Rotate(Vector3.up, deltaYaw, Space.World);
                return;
            }

            // Pivot around HMD world XZ to avoid lateral camera jump when leaning off-center
            Vector3 hmdBefore = cam.transform.position;
            playerTransform.Rotate(Vector3.up, deltaYaw, Space.World);
            Vector3 hmdAfter = cam.transform.position;

            Vector3 drift = hmdBefore - hmdAfter;
            drift.y = 0f;

            if (drift.sqrMagnitude > 0.00001f)
            {
                if (player.TryGetComponent<CharacterController>(out var cc) && cc.enabled)
                {
                    cc.Move(drift);
                }
                else
                {
                    playerTransform.position += drift;
                }
            }
        }

        private static bool IsGhostActive()
        {
            var player = VRGameContext.GetActivePlayer();
            return player != null &&
                   player.TryGetComponent<PlayerBuilder>(out var builder) &&
                   builder.GetIsGhostExisting();
        }

        private void HandleGameplayActions(
            float rightStickY,
            bool rightStickClick,
            bool rightTrigger,
            bool rightGrip,
            bool offhandTrigger,
            bool buttonB,
            bool buttonX,
            bool buttonY,
            bool leftMenu)
        {
            var dispatcher = VRGameContext.GetActiveDispatcher();
            if (dispatcher == null)
                return;

            // Right Trigger -> Primary action (interact / mine / build)
            if (rightTrigger && !_prevDomTrigger && !_suppressTriggerUntilRelease)
            {
                if (!UI.VRWristHud.IsInteractingWithWatch)
                {
                    s_OnAction?.Invoke(dispatcher);
                }
            }
            else if (!rightTrigger && _prevDomTrigger && VRConfig.HoldToMine.Value)
            {
                TryStopHoldMining(rehover: true);
            }

            // Right Grip -> Cancel building / secondary (suppressed when canceling teleport)
            if (rightGrip && !_prevDomGrip && !_suppressDomGripUntilRelease && CurrentState != VRInputState.Teleport_Aiming)
            {
                s_OnCancelAction?.Invoke(dispatcher);
            }

            // B (Tap) -> Inventory | B (Hold) -> Pause Menu
            ProcessPauseHoldButton(buttonB, () => s_OnOpenInventory?.Invoke(dispatcher));

            // X -> Construction Menu / 2-level Build Wheel (configurable Hold vs Tap)
            HandleBuildButtonWhenClosed(dispatcher, buttonX);

            // Y -> Flashlight
            if (buttonY && !_prevButtonY)
            {
                s_OnToggleLight?.Invoke(dispatcher);
            }

            // Left Menu -> Pause
            if (leftMenu && !_prevLeftMenu)
            {
                s_OnEscape?.Invoke(dispatcher);
            }

            // Right Stick Click (R3) -> Open / Toggle Chat
            if (rightStickClick && !_prevRightStickClick && CurrentState != VRInputState.Teleport_Aiming)
            {
                Patches.ChatPatches.ToggleChatFromVr();
            }

            // Right Stick Up/Down:
            // - Building + Offhand Trigger held: smoothly push/pull hologram depth
            // - Building alone: rotate hologram (300 * 0.05 = 15 deg free, or 90 deg fixed)
            // - Normal gameplay: cycle multitool mode chip
            if (CurrentState == VRInputState.Building_Hologram && offhandTrigger)
            {
                float scaledY = VRControllerInput.ApplyAxialDeadzone(rightStickY, VRControllerInput.GetStickDeadzone());
                if (Mathf.Abs(scaledY) > 0f)
                {
                    Patches.ConstraintOnAimPatch.AdjustGhostDistance(scaledY * 6.0f * Time.deltaTime);
                }
                _rotateToolReady = true;
            }
            else if (!UI.VRWristHud.IsHoveringScrollableWing)
            {
                int rotateDir = VRControllerInput.TryTriggerDetent(rightStickY, ref _rotateToolReady);
                if (rotateDir != 0)
                {
                    float magnitude = CurrentState == VRInputState.Building_Hologram ? 300f : 1f;
                    s_OnRotateObject?.Invoke(dispatcher, new Vector2(0f, rotateDir * magnitude));
                }
            }
        }

        private void CancelPauseHoldTracking()
        {
            _pauseHoldBtnDown = false;
            _pauseHoldTriggered = false;
        }

        private bool ProcessPauseHoldButton(bool buttonB, Action? onShortTap, Func<bool>? onHold = null)
        {
            if (buttonB && !_prevButtonB && !_suppressButtonBUntilRelease)
            {
                _pauseHoldBtnDown = true;
                _pauseHoldBtnDownTime = Time.unscaledTime;
                _pauseHoldTriggered = false;
            }

            if (buttonB && _pauseHoldBtnDown && !_pauseHoldTriggered)
            {
                if (Time.unscaledTime - _pauseHoldBtnDownTime >= PauseMenuHoldThreshold)
                {
                    _pauseHoldTriggered = true;
                    _pauseHoldBtnDown = false;
                    _suppressButtonBUntilRelease = true;
                    return onHold != null ? onHold.Invoke() : TryTriggerPauseMenuFromHold();
                }
            }
            else if (!buttonB && _pauseHoldBtnDown)
            {
                _pauseHoldBtnDown = false;
                if (!_pauseHoldTriggered && onShortTap != null)
                {
                    onShortTap.Invoke();
                    return true;
                }
            }

            return false;
        }

        private bool TryTriggerPauseMenuFromHold()
        {
            var dispatcher = VRGameContext.GetActiveDispatcher();
            var wh = Managers.GetManager<WindowsHandler>();
            if ((dispatcher == null || s_OnEscape == null) && wh == null)
                return false;

            if (VRConfig.HoldToMine != null && VRConfig.HoldToMine.Value)
            {
                TryStopHoldMining(rehover: false);
            }
            VRTeleportController.CancelAim();
            VRControllerManager.SuppressActiveLaserTriggerUntilRelease();
            VRHaptics.PulsePauseHoldConfirm();

            if (dispatcher != null && s_OnEscape != null)
                s_OnEscape.Invoke(dispatcher);
            else
                wh!.ToggleUi(DataConfig.UiType.Pause);

            return true;
        }

        private bool TryToggleOrJumpToPauseFromMenu(PlayerInputDispatcher? dispatcher, WindowsHandler? wh)
        {
            if (wh == null && (dispatcher == null || s_OnEscape == null))
                return false;

            VRHaptics.PulsePauseHoldConfirm();
            VRControllerManager.SuppressActiveLaserTriggerUntilRelease();
            if (UI.VRVirtualKeyboard.IsVisible)
            {
                UI.VRVirtualKeyboard.Hide();
            }

            if (wh != null)
            {
                if (wh.GetOpenedUi() == DataConfig.UiType.Pause)
                {
                    wh.CloseAllWindows();
                }
                else
                {
                    UiWindow? opened = wh.OpenAndReturnUi(DataConfig.UiType.Pause);
                    if (opened == null && wh.GetHasUiOpen())
                    {
                        wh.CloseAllWindows();
                    }
                }
                return true;
            }

            s_OnEscape!.Invoke(dispatcher!);
            return true;
        }

        private void CancelBuildButtonTracking()
        {
            _buildBtnDown = false;
            _buildBtnHoldTriggered = false;
            _buildWheelOpenedByCurrentHold = false;
        }

        private void CloseBuildWheel()
        {
            CancelBuildButtonTracking();
            UI.VRBuildWheel.Close();
        }

        private void OnBuildWheelOpened()
        {
            CancelPauseHoldTracking();
            if (_prevButtonB) _suppressButtonBUntilRelease = true;
            if (VRConfig.HoldToMine.Value) TryStopHoldMining(rehover: false);
            VRTeleportController.CancelAim();
        }

        private void HandleBuildButtonWhenClosed(PlayerInputDispatcher dispatcher, bool buttonX)
        {
            if (buttonX && !_prevButtonX && !_suppressButtonXUntilRelease)
            {
                _buildBtnDown = true;
                _buildBtnDownTime = Time.unscaledTime;
                _buildBtnHoldTriggered = false;
                _buildWheelOpenedByCurrentHold = false;
            }

            if (buttonX && _buildBtnDown && !_buildBtnHoldTriggered)
            {
                if (Time.unscaledTime - _buildBtnDownTime >= BuildWheelHoldThreshold)
                {
                    _buildBtnHoldTriggered = true;
                    if (UI.VRControlBindingsRegistry.IsHoldForWheel)
                    {
                        if (UI.VRBuildWheel.TryOpen(openedByHold: true))
                        {
                            OnBuildWheelOpened();
                            _buildWheelOpenedByCurrentHold = true;
                        }
                        else
                        {
                            _buildBtnDown = false;
                            _suppressButtonXUntilRelease = true;
                        }
                    }
                    else
                    {
                        _buildBtnDown = false;
                        _suppressButtonXUntilRelease = true;
                        s_OnOpenConstruction?.Invoke(dispatcher);
                    }
                }
            }
            else if (!buttonX && _buildBtnDown)
            {
                _buildBtnDown = false;
                if (!_buildBtnHoldTriggered)
                {
                    if (UI.VRControlBindingsRegistry.IsHoldForWheel)
                    {
                        s_OnOpenConstruction?.Invoke(dispatcher);
                    }
                    else
                    {
                        if (UI.VRBuildWheel.TryOpen(openedByHold: false))
                        {
                            OnBuildWheelOpened();
                        }
                    }
                }
            }
        }

        private void HandleBuildWheelInput(bool domTrigger, bool domGrip, bool buttonB, bool buttonX, bool leftMenu)
        {
            var dispatcher = VRGameContext.GetActiveDispatcher();

            if (leftMenu && !_prevLeftMenu)
            {
                CloseBuildWheel();
                if (dispatcher != null) s_OnEscape?.Invoke(dispatcher);
                return;
            }

            if (ProcessPauseHoldButton(
                buttonB,
                onShortTap: () =>
                {
                    CloseBuildWheel();
                    if (buttonX) _suppressButtonXUntilRelease = true;
                },
                onHold: () =>
                {
                    CloseBuildWheel();
                    if (buttonX) _suppressButtonXUntilRelease = true;
                    return TryTriggerPauseMenuFromHold();
                }))
            {
                return;
            }

            if (domGrip && !_prevDomGrip && !_suppressDomGripUntilRelease)
            {
                CloseBuildWheel();
                _suppressDomGripUntilRelease = true;
                if (buttonX) _suppressButtonXUntilRelease = true;
                return;
            }

            // Hold-and-release mode (opened by holding X)
            if (_buildWheelOpenedByCurrentHold)
            {
                if (!buttonX)
                {
                    _buildBtnDown = false;
                    _buildWheelOpenedByCurrentHold = false;
                    if (UI.VRBuildWheel.HasHoveredBuilding)
                    {
                        UI.VRBuildWheel.TryConfirmHovered();
                        UI.VRBuildWheel.Close();
                    }
                    else
                    {
                        // Released in deadzone / outside / empty slot -> keep wheel sticky open
                        UI.VRBuildWheel.SetStickyMode();
                    }
                }
                return;
            }

            // Sticky open mode (re-tap X closes wheel; center hub opens full UI; Trigger confirms)
            if (buttonX && !_prevButtonX && !_suppressButtonXUntilRelease)
            {
                CloseBuildWheel();
                _suppressButtonXUntilRelease = true;
                return;
            }

            if (domTrigger && !_prevDomTrigger && !_suppressTriggerUntilRelease)
            {
                if (UI.VRBuildWheel.HoveredKind == UI.BuildWheelHoverKind.CenterMenu)
                {
                    CloseBuildWheel();
                    _suppressTriggerUntilRelease = true;
                    if (dispatcher != null) s_OnOpenConstruction?.Invoke(dispatcher);
                }
                else if (UI.VRBuildWheel.HasHoveredBuilding)
                {
                    if (UI.VRBuildWheel.TryConfirmHovered())
                    {
                        CloseBuildWheel();
                        _suppressTriggerUntilRelease = true;
                    }
                }
            }
        }

        /// <summary>
        /// Called from PlayerInputDispatcher.Update Postfix so KBM polling cannot zero out VR locomotion.
        /// Writes PlayerMovable._runActionValue directly (avoiding vanilla _autoRun toggle conflict)
        /// and forwards locomotion to PlayerAudio (footsteps/swimming) and PlayerShareState (co-op jump RPC).
        /// </summary>
        public static void ApplyContinuousLocomotion(PlayerInputDispatcher dispatcher)
        {
            var inst = _instance;
            if (inst == null || dispatcher == null || VRVehicleController.IsDriving)
                return;

            var movable = s_DispatcherMovableRef != null
                ? s_DispatcherMovableRef(dispatcher)
                : dispatcher.GetComponent<PlayerMovable>();
            if (movable == null)
                return;

            var audio = s_DispatcherAudioRef != null
                ? s_DispatcherAudioRef(dispatcher)
                : dispatcher.GetComponent<PlayerAudio>();

            var shareState = s_DispatcherShareStateRef != null
                ? s_DispatcherShareStateRef(dispatcher)
                : dispatcher.GetComponent<PlayerShareState>();

            // 1. Move (PlayerMovable + PlayerAudio footsteps/swimming)
            if (inst._vrMoveActive)
            {
                s_InputOnMove?.Invoke(movable, inst._currentMoveInput);
                if (audio != null) s_AudioInputOnMove?.Invoke(audio, inst._currentMoveInput);
                inst._vrWasMoving = true;
            }
            else if (inst._vrWasMoving)
            {
                s_InputOnMove?.Invoke(movable, Vector2.zero);
                if (audio != null) s_AudioInputOnMove?.Invoke(audio, Vector2.zero);
                inst._vrWasMoving = false;
            }

            // 2. Sprint (direct FieldRef write bypasses vanilla ControlOption.autoRun toggle conflict)
            bool wantRun = inst._sprintToggled && inst._vrMoveActive;
            if (wantRun)
            {
                if (s_MovableRunActionRef != null) s_MovableRunActionRef(movable) = 1f;
                if (s_MovableRunRawRef != null) s_MovableRunRawRef(movable) = 1f;
                if (audio != null) s_AudioInputOnRun?.Invoke(audio, 1f);
                inst._vrWasRunning = true;
            }
            else if (inst._vrWasRunning)
            {
                if (s_MovableRunActionRef != null) s_MovableRunActionRef(movable) = 0f;
                if (s_MovableRunRawRef != null) s_MovableRunRawRef(movable) = 0f;
                if (audio != null) s_AudioInputOnRun?.Invoke(audio, 0f);
                inst._vrWasRunning = false;
            }

            // 3. Jump / Jetpack (PlayerMovable + rising-edge PlayerShareState co-op jump RPC)
            if (inst._jumpHeld)
            {
                s_InputOnJump?.Invoke(movable, 1f);
                if (inst._vrJumpEdgePending && shareState != null)
                {
                    s_ShareStateInputOnJump?.Invoke(shareState, 1f);
                }
                inst._vrJumpEdgePending = false;
                inst._vrWasJumping = true;
            }
            else if (inst._vrWasJumping)
            {
                s_InputOnJump?.Invoke(movable, 0f);
                if (shareState != null) s_ShareStateInputOnJump?.Invoke(shareState, 0f);
                inst._vrJumpEdgePending = false;
                inst._vrWasJumping = false;
            }
        }

        private static void TryStopHoldMining(bool rehover)
        {
            if (s_ActionMinableMiningRef == null)
                return;

            var player = VRGameContext.GetActivePlayer();
            if (player == null)
                return;

            var aimController = player.GetComponent<PlayerAimController>()
                             ?? player.GetComponentInChildren<PlayerAimController>(true);
            if (aimController == null)
                return;

            var aimed = aimController.GetAimedActionnables();
            if (aimed == null)
                return;

            for (int i = 0; i < aimed.Count; i++)
            {
                if (aimed[i] is ActionMinable minable && s_ActionMinableMiningRef(minable))
                {
                    minable.OnHoverOut();
                    if (rehover)
                    {
                        s_ActionnableOnHover?.Invoke(minable);
                    }
                }
            }
        }
    }
}
