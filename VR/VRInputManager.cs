using System;
using System.Reflection;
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
        Building_Hologram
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

        // Turning / tool cycle detent states
        private bool _snapTurnReady = true;
        private bool _rotateToolReady = true;

        // Edge-detection states
        private bool _prevLeftStickClick;
        private bool _prevDomTrigger;
        private bool _prevDomGrip;
        private bool _prevButtonA;
        private bool _prevButtonB;
        private bool _prevButtonX;
        private bool _prevButtonY;
        private bool _prevLeftMenu;

        // Input bleed guards across state transitions
        private bool _suppressTriggerUntilRelease;
        private bool _suppressDomGripUntilRelease;
        private bool _suppressButtonBUntilRelease;
        private bool _suppressButtonAUntilRelease;
        private bool _teleportCancelledUntilRelease;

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
            CurrentState = VRInputState.UI_Menu;
            if (_managerGo != null)
            {
                Destroy(_managerGo);
                _managerGo = null;
                _instance = null;
            }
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

        private void Update()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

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

            // 2. Update Input State Machine & Process state-specific controls
            if (VRGameContext.IsAnyWindowOrMenuOpen())
            {
                TransitionToState(VRInputState.UI_Menu, buttonA, domGrip);
                ResetGameplayContinuousInputs();
                HandleMenuButtons(buttonB, buttonX, leftMenu);
            }
            else
            {
                if (CurrentState == VRInputState.UI_Menu)
                {
                    TransitionToState(VRInputState.Gameplay, buttonA, domGrip);
                }

                HandleGameplayTeleport(leftStick, offGrip, offTrigger, domGrip);

                bool isBuilding = IsGhostActive();
                VRInputState postTeleportState = VRTeleportController.IsAiming
                    ? VRInputState.Teleport_Aiming
                    : (isBuilding ? VRInputState.Building_Hologram : VRInputState.Gameplay);
                TransitionToState(postTeleportState, buttonA, domGrip);

                HandleGameplayLocomotion(leftStick, leftStickClick, buttonA);
                HandleGameplayTurning(rightStick.x);
                HandleGameplayActions(rightStick.y, domTrigger, domGrip, offTrigger, buttonB, buttonX, buttonY, leftMenu);
            }

            // 3. Update previous button states
            _prevLeftStickClick = leftStickClick;
            _prevDomTrigger = domTrigger;
            _prevDomGrip = domGrip;
            _prevButtonA = buttonA;
            _prevButtonB = buttonB;
            _prevButtonX = buttonX;
            _prevButtonY = buttonY;
            _prevLeftMenu = leftMenu;
        }

        private void TransitionToState(VRInputState newState, bool buttonA, bool rightGrip)
        {
            if (newState == CurrentState)
                return;

            VRInputState oldState = CurrentState;
            CurrentState = newState;

            if (oldState == VRInputState.UI_Menu && newState != VRInputState.UI_Menu)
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
                    TryStopHoldMining(rehover: false);
                }
                ResetGameplayContinuousInputs();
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
            if (UI.VRUIManager.IsIntroScene)
                return;

            var dispatcher = VRGameContext.GetActiveDispatcher();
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
            bool isTeleportAiming = CurrentState == VRInputState.Teleport_Aiming;
            if (isTeleportAiming || VRConfig.LocomotionType.Value == LocomotionMode.Teleport)
            {
                _vrMoveActive = false;
                _currentMoveInput = Vector2.zero;
                _sprintToggled = false;
                _jumpHeld = !isTeleportAiming && buttonA && !_suppressButtonAUntilRelease;
                return;
            }

            Vector2 move = VRControllerInput.ApplyRadialDeadzone(leftStick, VRControllerInput.GetStickDeadzone());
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

        private static Vector2 ConvertHandStickToCameraStick(Vector2 rawStick)
        {
            Camera? cam = VRGameContext.GetActiveCamera();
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
            float deltaYaw = 0f;

            if (VRConfig.TurningMode.Value == TurnMode.Snap)
            {
                int dir = VRControllerInput.TryTriggerDetent(stickX, ref _snapTurnReady);
                if (dir != 0)
                {
                    deltaYaw = dir * VRConfig.SnapTurnAngle.Value;
                }
            }
            else
            {
                float norm = VRControllerInput.ApplyAxialDeadzone(stickX, VRControllerInput.GetStickDeadzone());
                if (Mathf.Abs(norm) > 0f)
                {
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
            else
            {
                int rotateDir = VRControllerInput.TryTriggerDetent(rightStickY, ref _rotateToolReady);
                if (rotateDir != 0)
                {
                    float magnitude = CurrentState == VRInputState.Building_Hologram ? 300f : 1f;
                    s_OnRotateObject?.Invoke(dispatcher, new Vector2(0f, rotateDir * magnitude));
                }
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
