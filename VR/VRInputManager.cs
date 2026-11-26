using System;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using UnityEngine.XR;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.VR
{
    public enum VRInputState
    {
        UI_Menu,
        Gameplay
    }

    /// <summary>
    /// Stage 2 VR Input State Machine, Smooth Locomotion, Snap/Smooth Turn, and Gameplay Action Bindings.
    /// Keeps keyboard &amp; mouse functional when VR controls are idle.
    /// </summary>
    [DefaultExecutionOrder(-30)]
    public class VRInputManager : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _managerGo;
        private static VRInputManager? _instance;

        public static VRInputState CurrentState { get; private set; } = VRInputState.UI_Menu;
        public static bool IsUiMode => CurrentState == VRInputState.UI_Menu;

        // Cached zero-GC delegates for game methods (works for both public and private methods)
        private static Action<PlayerMovable, Vector2>? s_InputOnMove;
        private static Action<PlayerMovable, float>? s_InputOnRun;
        private static Action<PlayerMovable, float>? s_InputOnJump;
        private static FieldInfo? s_DispatcherMovableField;

        private static Action<PlayerInputDispatcher>? s_OnAction;
        private static Action<PlayerInputDispatcher>? s_OnCancelAction;
        private static Action<PlayerInputDispatcher>? s_OnOpenInventory;
        private static Action<PlayerInputDispatcher>? s_OnOpenConstruction;
        private static Action<PlayerInputDispatcher>? s_OnEscape;
        private static Action<PlayerInputDispatcher>? s_OnCloseUi;
        private static Action<PlayerInputDispatcher>? s_OnToggleLight;
        private static Action<PlayerInputDispatcher, Vector2>? s_OnRotateObject;

        private static FieldInfo? s_ActionMinableMiningField;
        private static Action<Actionnable>? s_ActionnableOnHover;

        // Continuous locomotion outputs (consumed by PlayerInputDispatcherUpdatePatch)
        private Vector2 _currentMoveInput;
        private bool _vrMoveActive;
        private bool _vrWasMoving;

        private bool _sprintToggled;
        private bool _vrWasRunning;

        private bool _jumpHeld;
        private bool _vrWasJumping;

        // Turning state
        private bool _snapTurnReady = true;
        private bool _rotateToolReady = true;

        // Edge-detection states
        private bool _prevLeftStickClick;
        private bool _prevRightTrigger;
        private bool _prevRightGrip;
        private bool _prevButtonA;
        private bool _prevButtonB;
        private bool _prevButtonX;
        private bool _prevButtonY;
        private bool _prevLeftMenu;

        // Input bleed guard when leaving UI_Menu -> Gameplay
        private bool _suppressTriggerUntilRelease;
        private bool _suppressButtonBUntilRelease;
        private bool _suppressButtonAUntilRelease;
        private bool _teleportCancelledUntilRelease;

        private const float DefaultStickDeadzone = 0.15f;
        private const float SnapEngageThreshold = 0.65f;
        private const float SnapReleaseThreshold = 0.25f;
        private const float TriggerPressThreshold = 0.55f;
        private const float GripPressThreshold = 0.55f;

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

            _log.LogInfo("[VRInputManager] Initialized VR Input & Locomotion Manager.");
        }

        public static void Shutdown()
        {
            if (_managerGo != null)
            {
                Destroy(_managerGo);
                _managerGo = null;
                _instance = null;
            }
        }

        private static float GetStickDeadzone()
        {
            return VRConfig.ThumbstickDeadzone != null
                ? Mathf.Clamp(VRConfig.ThumbstickDeadzone.Value, 0f, 0.9f)
                : DefaultStickDeadzone;
        }

        private static void CacheDelegates()
        {
            s_InputOnMove = CreateDelegate<Action<PlayerMovable, Vector2>>(typeof(PlayerMovable), "InputOnMove", typeof(Vector2));
            s_InputOnRun = CreateDelegate<Action<PlayerMovable, float>>(typeof(PlayerMovable), "InputOnRun", typeof(float));
            s_InputOnJump = CreateDelegate<Action<PlayerMovable, float>>(typeof(PlayerMovable), "InputOnJump", typeof(float));
            s_DispatcherMovableField = AccessTools.Field(typeof(PlayerInputDispatcher), "_playerMovable");

            s_OnAction = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnActionDispatcher");
            s_OnCancelAction = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnCancelActionDispatcher");
            s_OnOpenInventory = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnOpenInventoryDispatcher");
            s_OnOpenConstruction = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnOpenConstructionDispatcher");
            s_OnEscape = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnEscapeDispatcher");
            s_OnCloseUi = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnCloseUiDispatcher");
            s_OnToggleLight = CreateDelegate<Action<PlayerInputDispatcher>>(typeof(PlayerInputDispatcher), "OnToggleLightDispatcher");
            s_OnRotateObject = CreateDelegate<Action<PlayerInputDispatcher, Vector2>>(typeof(PlayerInputDispatcher), "OnRotateObjectDispatcher", typeof(Vector2));

            s_ActionMinableMiningField = AccessTools.Field(typeof(ActionMinable), "_mining");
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

        private void Update()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            // 1. Update Input State Machine
            VRInputState newState = VRCanvasHandler.IsAnyWindowOrMenuOpen()
                ? VRInputState.UI_Menu
                : VRInputState.Gameplay;

            if (newState != CurrentState)
            {
                OnStateChanged(CurrentState, newState);
                CurrentState = newState;
            }

            // 2. Read OpenXR controller inputs
            InputDevice leftDev = VRControllerManager.LeftDevice;
            InputDevice rightDev = VRControllerManager.RightDevice;

            Vector2 leftStick = ReadStick(leftDev, isLeft: true);
            Vector2 rightStick = ReadStick(rightDev, isLeft: false);

            bool leftStickClick = ReadBool(leftDev, CommonUsages.primary2DAxisClick);

            bool rightTrigger = ReadBool(rightDev, CommonUsages.triggerButton) || ReadFloat(rightDev, CommonUsages.trigger) > TriggerPressThreshold;
            bool rightGrip = ReadBool(rightDev, CommonUsages.gripButton) || ReadFloat(rightDev, CommonUsages.grip) > GripPressThreshold;

            bool leftTrigger = ReadBool(leftDev, CommonUsages.triggerButton) || ReadFloat(leftDev, CommonUsages.trigger) > TriggerPressThreshold;
            bool leftGrip = ReadBool(leftDev, CommonUsages.gripButton) || ReadFloat(leftDev, CommonUsages.grip) > GripPressThreshold;

            bool buttonA = ReadBool(rightDev, CommonUsages.primaryButton);
            bool buttonB = ReadBool(rightDev, CommonUsages.secondaryButton);
            bool buttonX = ReadBool(leftDev, CommonUsages.primaryButton);
            bool buttonY = ReadBool(leftDev, CommonUsages.secondaryButton);
            bool leftMenu = ReadBool(leftDev, CommonUsages.menuButton);

            // Clear bleed guards once buttons are released
            if (!rightTrigger && !leftTrigger) _suppressTriggerUntilRelease = false;
            if (!buttonB) _suppressButtonBUntilRelease = false;
            if (!buttonA) _suppressButtonAUntilRelease = false;

            // 3. Process state-specific controls
            if (CurrentState == VRInputState.UI_Menu)
            {
                ResetGameplayContinuousInputs();
                HandleMenuButtons(buttonB, buttonX, leftMenu);
            }
            else
            {
                HandleGameplayTeleport(leftStick, leftGrip, leftTrigger, rightGrip);
                HandleGameplayLocomotion(leftStick, leftStickClick, buttonA);
                HandleGameplayTurning(rightStick.x);
                HandleGameplayActions(rightStick.y, rightTrigger, rightGrip, buttonB, buttonX, buttonY, leftMenu);
            }

            // 4. Update previous button states
            _prevLeftStickClick = leftStickClick;
            _prevRightTrigger = rightTrigger;
            _prevRightGrip = rightGrip;
            _prevButtonA = buttonA;
            _prevButtonB = buttonB;
            _prevButtonX = buttonX;
            _prevButtonY = buttonY;
            _prevLeftMenu = leftMenu;
        }

        private void OnStateChanged(VRInputState oldState, VRInputState newState)
        {
            if (oldState == VRInputState.UI_Menu && newState == VRInputState.Gameplay)
            {
                // Prevent closing a menu with Trigger / A / B from firing tools or jumping on the same frame
                _suppressTriggerUntilRelease = true;
                _suppressButtonBUntilRelease = true;
                _suppressButtonAUntilRelease = true;
            }
            else if (newState == VRInputState.UI_Menu)
            {
                if (VRConfig.HoldToMine.Value)
                {
                    TryStopHoldMining();
                }
                ResetGameplayContinuousInputs();
            }
        }

        private void ResetGameplayContinuousInputs()
        {
            _currentMoveInput = Vector2.zero;
            _vrMoveActive = false;
            _sprintToggled = false;
            _jumpHeld = false;
            _snapTurnReady = true;
            _rotateToolReady = true;
            VRTeleportController.CancelAim();
            _teleportCancelledUntilRelease = false;
        }

        private void HandleMenuButtons(bool buttonB, bool buttonX, bool leftMenu)
        {
            if (VRUIManager.IsIntroScene)
                return;

            var dispatcher = GetActiveDispatcher();
            if (dispatcher == null)
                return;

            if (buttonB && !_prevButtonB)
            {
                if (s_OnCloseUi != null)
                    s_OnCloseUi(dispatcher);
                else
                    s_OnEscape?.Invoke(dispatcher);
            }
            else if (leftMenu && !_prevLeftMenu)
            {
                s_OnEscape?.Invoke(dispatcher);
            }
            else if (buttonX && !_prevButtonX)
            {
                var wh = Managers.GetManager<WindowsHandler>();
                if (wh != null && wh.GetOpenedUi() == DataConfig.UiType.Construction)
                {
                    s_OnCloseUi?.Invoke(dispatcher);
                }
            }
        }

        private void HandleGameplayLocomotion(Vector2 leftStick, bool leftStickClick, bool buttonA)
        {
            if (VRConfig.LocomotionType.Value == LocomotionMode.Teleport)
            {
                _vrMoveActive = false;
                _currentMoveInput = Vector2.zero;
                _sprintToggled = false;
                _jumpHeld = buttonA && !_suppressButtonAUntilRelease;
                return;
            }

            Vector2 move = ApplyDeadzone(leftStick, GetStickDeadzone());
            _vrMoveActive = move.sqrMagnitude > 0.0001f;

            if (_vrMoveActive)
            {
                if (VRConfig.MovementOrientation.Value == LocomotionOrientation.LeftHand)
                {
                    move = ConvertHandStickToCameraStick(move);
                }
                _currentMoveInput = move;
            }
            else
            {
                _currentMoveInput = Vector2.zero;
                _sprintToggled = false;
            }

            if (leftStickClick && !_prevLeftStickClick)
            {
                _sprintToggled = !_sprintToggled;
            }

            _jumpHeld = buttonA && !_suppressButtonAUntilRelease;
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

            float snapRelease = Mathf.Min(SnapEngageThreshold - 0.1f, Mathf.Max(SnapReleaseThreshold, GetStickDeadzone()));
            bool wantAim = mode == LocomotionMode.Hybrid
                ? leftGrip
                : (VRTeleportController.IsAiming ? leftStick.magnitude > snapRelease : leftStick.y >= SnapEngageThreshold);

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
                VRTeleportController.CancelAim();
                _teleportCancelledUntilRelease = true;
                return;
            }

            if (!VRTeleportController.IsAiming)
            {
                VRTeleportController.BeginAim();
            }
        }

        private static Vector2 ConvertHandStickToCameraStick(Vector2 rawStick)
        {
            Camera? cam = VRUIManager.GetActiveCamera() ?? Camera.main;
            Transform? hand = VRControllerManager.LeftControllerTransform;
            if (cam == null || hand == null)
                return rawStick;

            Vector3 handFwd = hand.forward;
            handFwd.y = 0f;
            if (handFwd.sqrMagnitude < 0.001f)
            {
                handFwd = hand.up;
                handFwd.y = 0f;
            }
            if (handFwd.sqrMagnitude < 0.001f)
                return rawStick;

            handFwd.Normalize();
            Vector3 handRight = Vector3.Cross(Vector3.up, handFwd).normalized;

            Vector3 desiredWorld = handFwd * rawStick.y + handRight * rawStick.x;

            Quaternion camYawRot = Quaternion.Euler(0f, cam.transform.eulerAngles.y, 0f);
            Vector3 camFwd = camYawRot * Vector3.forward;
            Vector3 camRight = camYawRot * Vector3.right;

            return new Vector2(
                Vector3.Dot(desiredWorld, camRight),
                Vector3.Dot(desiredWorld, camFwd)
            );
        }

        private void HandleGameplayTurning(float stickX)
        {
            float deadzone = GetStickDeadzone();
            float deltaYaw = 0f;

            if (VRConfig.TurningMode.Value == TurnMode.Snap)
            {
                float absX = Mathf.Abs(stickX);
                float snapRelease = Mathf.Min(SnapEngageThreshold - 0.1f, Mathf.Max(SnapReleaseThreshold, deadzone));
                if (_snapTurnReady && absX >= SnapEngageThreshold)
                {
                    deltaYaw = Mathf.Sign(stickX) * VRConfig.SnapTurnAngle.Value;
                    _snapTurnReady = false;
                }
                else if (!_snapTurnReady && absX <= snapRelease)
                {
                    _snapTurnReady = true;
                }
            }
            else
            {
                float absX = Mathf.Abs(stickX);
                if (absX > deadzone)
                {
                    float norm = Mathf.Sign(stickX) * ((absX - deadzone) / (1f - deadzone));
                    deltaYaw = norm * VRConfig.SmoothTurnSpeed.Value * Time.deltaTime;
                }
            }

            if (Mathf.Abs(deltaYaw) > 0.0001f)
            {
                ApplyPlayerYawTurn(deltaYaw);
            }
        }

        private static void ApplyPlayerYawTurn(float deltaYaw)
        {
            var pm = Managers.GetManager<PlayersManager>();
            var player = pm != null ? pm.GetActivePlayerController() : null;
            if (player == null)
                return;

            Camera? cam = VRUIManager.GetActiveCamera() ?? Camera.main;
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

        private void HandleGameplayActions(
            float rightStickY,
            bool rightTrigger,
            bool rightGrip,
            bool buttonB,
            bool buttonX,
            bool buttonY,
            bool leftMenu)
        {
            var dispatcher = GetActiveDispatcher();
            if (dispatcher == null)
                return;

            // Right Trigger -> Primary action (interact / mine / build)
            if (rightTrigger && !_prevRightTrigger && !_suppressTriggerUntilRelease)
            {
                s_OnAction?.Invoke(dispatcher);
            }
            else if (!rightTrigger && _prevRightTrigger && VRConfig.HoldToMine.Value)
            {
                TryStopHoldMining();
            }

            // Right Grip -> Cancel building / secondary
            if (rightGrip && !_prevRightGrip)
            {
                s_OnCancelAction?.Invoke(dispatcher);
            }

            // B -> Inventory
            if (buttonB && !_prevButtonB && !_suppressButtonBUntilRelease)
            {
                s_OnOpenInventory?.Invoke(dispatcher);
            }

            // X -> Construction Menu
            if (buttonX && !_prevButtonX)
            {
                s_OnOpenConstruction?.Invoke(dispatcher);
            }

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

            // Right Stick Up/Down -> Rotate hologram / cycle multitool chip
            float absY = Mathf.Abs(rightStickY);
            float snapRelease = Mathf.Min(SnapEngageThreshold - 0.1f, Mathf.Max(SnapReleaseThreshold, GetStickDeadzone()));
            if (_rotateToolReady && absY >= SnapEngageThreshold)
            {
                s_OnRotateObject?.Invoke(dispatcher, new Vector2(0f, Mathf.Sign(rightStickY)));
                _rotateToolReady = false;
            }
            else if (!_rotateToolReady && absY <= snapRelease)
            {
                _rotateToolReady = true;
            }
        }

        /// <summary>
        /// Called from PlayerInputDispatcher.Update Postfix so KBM polling cannot zero out VR locomotion.
        /// Only sends zero on transition to idle so keyboard WASD/Shift/Space stay usable for testing.
        /// </summary>
        public static void ApplyContinuousLocomotion(PlayerInputDispatcher dispatcher)
        {
            var inst = _instance;
            if (inst == null || dispatcher == null)
                return;

            var movable = s_DispatcherMovableField?.GetValue(dispatcher) as PlayerMovable
                       ?? dispatcher.GetComponent<PlayerMovable>();
            if (movable == null)
                return;

            // 1. Move
            if (inst._vrMoveActive)
            {
                s_InputOnMove?.Invoke(movable, inst._currentMoveInput);
                inst._vrWasMoving = true;
            }
            else if (inst._vrWasMoving)
            {
                s_InputOnMove?.Invoke(movable, Vector2.zero);
                inst._vrWasMoving = false;
            }

            // 2. Sprint
            bool wantRun = inst._sprintToggled && inst._vrMoveActive;
            if (wantRun)
            {
                s_InputOnRun?.Invoke(movable, 1f);
                inst._vrWasRunning = true;
            }
            else if (inst._vrWasRunning)
            {
                s_InputOnRun?.Invoke(movable, 0f);
                inst._vrWasRunning = false;
            }

            // 3. Jump / Jetpack
            if (inst._jumpHeld)
            {
                s_InputOnJump?.Invoke(movable, 1f);
                inst._vrWasJumping = true;
            }
            else if (inst._vrWasJumping)
            {
                s_InputOnJump?.Invoke(movable, 0f);
                inst._vrWasJumping = false;
            }
        }

        private static PlayerInputDispatcher? GetActiveDispatcher()
        {
            var pm = Managers.GetManager<PlayersManager>();
            var player = pm != null ? pm.GetActivePlayerController() : null;
            return player != null ? player.GetComponent<PlayerInputDispatcher>() : null;
        }

        private static void TryStopHoldMining()
        {
            if (s_ActionMinableMiningField == null)
                return;

            var pm = Managers.GetManager<PlayersManager>();
            var player = pm != null ? pm.GetActivePlayerController() : null;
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
                if (aimed[i] is ActionMinable minable &&
                    s_ActionMinableMiningField.GetValue(minable) is bool isMining &&
                    isMining)
                {
                    minable.OnHoverOut();
                    s_ActionnableOnHover?.Invoke(minable);
                }
            }
        }

        private static Vector2 ApplyDeadzone(Vector2 input, float deadzone)
        {
            float mag = input.magnitude;
            if (mag <= deadzone)
                return Vector2.zero;

            float rescaled = Mathf.Clamp01((mag - deadzone) / (1f - deadzone));
            return (input / mag) * rescaled;
        }

        private static Vector2 ReadStick(InputDevice device, bool isLeft)
        {
            if (device.isValid && device.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 val))
                return val;

            try
            {
                var ctrl = isLeft
                    ? UnityEngine.InputSystem.XR.XRController.leftHand
                    : UnityEngine.InputSystem.XR.XRController.rightHand;
                var stick = ctrl?.TryGetChildControl<UnityEngine.InputSystem.Controls.StickControl>("thumbstick");
                if (stick != null)
                    return stick.ReadValue();
            }
            catch { }

            return Vector2.zero;
        }

        private static bool ReadBool(InputDevice device, InputFeatureUsage<bool> usage)
        {
            return device.isValid && device.TryGetFeatureValue(usage, out bool v) && v;
        }

        private static float ReadFloat(InputDevice device, InputFeatureUsage<float> usage)
        {
            return device.isValid && device.TryGetFeatureValue(usage, out float v) ? v : 0f;
        }
    }
}
