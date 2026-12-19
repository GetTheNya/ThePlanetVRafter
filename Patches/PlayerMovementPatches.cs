using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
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
    /// or throw NullReferenceException inside StopShaking(), converting the shake
    /// intensity into dual-hand seismic VR haptics instead.
    /// </summary>
    [HarmonyPatch(typeof(PlayerCameraShake))]
    public static class PlayerCameraShakePatch
    {
        [HarmonyPatch("SetShaking")]
        [HarmonyPrefix]
        public static bool SetShaking_Prefix(PlayerCameraShake __instance, float shakeValue, float decreaseValue)
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized)
            {
                var activePlayer = VRGameContext.GetActivePlayer();
                if (activePlayer != null && __instance != null && __instance.gameObject == activePlayer.gameObject)
                {
                    VRHaptics.NotifyCameraShake(shakeValue, decreaseValue);
                }
                return false;
            }
            return true;
        }

        [HarmonyPatch("StopShaking")]
        [HarmonyPrefix]
        public static bool StopShaking_Prefix(PlayerCameraShake __instance)
        {
            if (Plugin.IsVrEnabled && VRManager.IsInitialized)
            {
                var activePlayer = VRGameContext.GetActivePlayer();
                if (activePlayer != null && __instance != null && __instance.gameObject == activePlayer.gameObject)
                {
                    VRHaptics.StopCameraShake();
                }
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Stage 5: Replaces Camera.main.transform inside PlayerMovable.UpdatePlayerMovement() with a
    /// roll-free VR movement reference transform supporting:
    /// - Head vs LeftHand walking orientation
    /// - Head / LeftHand / RightHand 3D direction for Jetpack flight, swimming, and zero-gravity
    /// - Smooth vertical pitch transitions and gentle water-entry buoyancy dampening
    /// </summary>
    [HarmonyPatch(typeof(PlayerMovable), nameof(PlayerMovable.UpdatePlayerMovement))]
    public static class PlayerMovableDirectionPatch
    {
        private static readonly MethodInfo? s_CameraGetMain =
            AccessTools.PropertyGetter(typeof(Camera), nameof(Camera.main));
        private static readonly MethodInfo? s_ComponentGetTransform =
            AccessTools.PropertyGetter(typeof(Component), nameof(Component.transform));
        private static readonly MethodInfo s_GetMoveRefMethod =
            AccessTools.Method(typeof(PlayerMovableDirectionPatch), nameof(GetMovementReferenceTransform));

        private static readonly AccessTools.FieldRef<PlayerMovable, int>? s_JumpStatusRef;
        private static readonly AccessTools.FieldRef<PlayerMovable, float>? s_JumpActionRef;
        private static readonly AccessTools.FieldRef<PlayerMovable, float>? s_JetpackFactorRef;
        private static readonly AccessTools.FieldRef<PlayerMovable, bool>? s_NoFlyZoneRef;
        private static readonly AccessTools.FieldRef<PlayerMovable, bool>? s_NoGravityZoneRef;
        private static readonly AccessTools.FieldRef<PlayerMovable, float>? s_FallRef;
        private static readonly AccessTools.FieldRef<PlayerMovable, CharacterController>? s_ControllerRef;

        private static GameObject? s_MoveRefGo;
        private static Transform? s_MoveRefTransform;

        private static float s_SmoothedPitch;
        private static bool s_WasSwimming;
        private static float s_WaterEntryVelY;
        private static Vector3 s_PrefixPosition;
        private static bool s_PrefixPositionValid;
        public static float LastArtificialHorizSpeed { get; private set; }

        static PlayerMovableDirectionPatch()
        {
            s_JumpStatusRef = BindField<int>("_jumpStatusInAir");
            s_JumpActionRef = BindField<float>("_jumpActionValue");
            s_JetpackFactorRef = BindField<float>("_jetpackFactor");
            s_NoFlyZoneRef = BindField<bool>("_isInNoFlyZone");
            s_NoGravityZoneRef = BindField<bool>("_isInNoGravityZone");
            s_FallRef = BindField<float>("_fall");
            s_ControllerRef = BindField<CharacterController>("_controller");
        }

        private static AccessTools.FieldRef<PlayerMovable, F>? BindField<F>(string name)
        {
            try
            {
                return AccessTools.FieldRefAccess<PlayerMovable, F>(name);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"[PlayerMovableDirectionPatch] Failed to bind PlayerMovable.{name}: {ex.Message}");
                return null;
            }
        }

        public static void Shutdown()
        {
            if (s_MoveRefGo != null)
            {
                UnityEngine.Object.Destroy(s_MoveRefGo);
                s_MoveRefGo = null;
                s_MoveRefTransform = null;
            }
            s_SmoothedPitch = 0f;
            s_WasSwimming = false;
            s_WaterEntryVelY = 0f;
            s_PrefixPosition = Vector3.zero;
            s_PrefixPositionValid = false;
            LastArtificialHorizSpeed = 0f;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            bool patched = false;

            if (s_CameraGetMain != null && s_ComponentGetTransform != null && s_GetMoveRefMethod != null)
            {
                for (int i = 0; i < codes.Count - 1; i++)
                {
                    if (!codes[i].Calls(s_CameraGetMain))
                        continue;

                    int transformCallIndex = FindChainedTransformCall(codes, i);
                    if (transformCallIndex < 0)
                        continue;

                    codes[i].opcode = OpCodes.Ldarg_0;
                    codes[i].operand = null;
                    codes[i + 1].opcode = OpCodes.Call;
                    codes[i + 1].operand = s_GetMoveRefMethod;

                    for (int j = i + 2; j <= transformCallIndex; j++)
                    {
                        codes[j].opcode = OpCodes.Nop;
                        codes[j].operand = null;
                    }

                    patched = true;
                    break;
                }
            }

            if (patched)
            {
                Plugin.Logger.LogInfo("[PlayerMovableDirectionPatch] Patched PlayerMovable.UpdatePlayerMovement() with roll-free 3D VR movement reference.");
            }
            else
            {
                Plugin.Logger.LogWarning("[PlayerMovableDirectionPatch] Could not locate Camera.main.transform pattern in PlayerMovable.UpdatePlayerMovement().");
            }

            return codes;
        }

        private static int FindChainedTransformCall(List<CodeInstruction> codes, int cameraMainIndex)
        {
            int maxLookahead = Math.Min(codes.Count - 1, cameraMainIndex + 8);
            for (int j = cameraMainIndex + 1; j <= maxLookahead; j++)
            {
                if (codes[j].Calls(s_ComponentGetTransform))
                {
                    return j;
                }

                OpCode op = codes[j].opcode;
                if (op != OpCodes.Dup &&
                    op != OpCodes.Pop &&
                    op != OpCodes.Ldnull &&
                    op != OpCodes.Brtrue &&
                    op != OpCodes.Brtrue_S &&
                    op != OpCodes.Br &&
                    op != OpCodes.Br_S)
                {
                    break;
                }
            }

            return -1;
        }

        public static void Prefix(PlayerMovable __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            var activePlayer = VRGameContext.GetActivePlayer();
            if (activePlayer != null && __instance.gameObject != activePlayer.gameObject)
                return;

            LastArtificialHorizSpeed = 0f;
            s_PrefixPosition = __instance.transform.position;
            s_PrefixPositionValid = true;

            // Smooth buoyancy deceleration on water entry instead of an abrupt 1-frame hard stop
            bool swimming = __instance.isSwimming;
            if (swimming && !s_WasSwimming && s_FallRef != null)
            {
                float entryFall = s_FallRef(__instance);
                if (entryFall > 1.5f)
                {
                    s_WaterEntryVelY = -Mathf.Clamp(entryFall * 0.45f, 0f, 6.0f);
                }
            }
            else if (!swimming)
            {
                s_WaterEntryVelY = 0f;
            }
            s_WasSwimming = swimming;
        }

        public static void Postfix(PlayerMovable __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            var activePlayer = VRGameContext.GetActivePlayer();
            if (activePlayer != null && __instance.gameObject != activePlayer.gameObject)
                return;

            CharacterController? cc = s_ControllerRef != null ? s_ControllerRef(__instance) : null;
            if (cc != null && cc.enabled)
            {
                // UpdatePlayerMovement calls CharacterController.Move twice per frame: first for
                // locomotion, then for _externalForce (usually zero). CharacterController.velocity
                // only reflects the last Move call, so it reads as 0 during normal walking/sprinting.
                // Derive horizontal speed from the actual positional displacement across the frame.
                float frameDt = Time.deltaTime;
                if (s_PrefixPositionValid && frameDt > 1e-6f)
                {
                    Vector3 delta = __instance.transform.position - s_PrefixPosition;
                    LastArtificialHorizSpeed = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z) / frameDt;
                }
                else
                {
                    LastArtificialHorizSpeed = 0f;
                }

                if (__instance.isSwimming && Mathf.Abs(s_WaterEntryVelY) > 0.05f)
                {
                    float dt = frameDt > 1e-6f ? frameDt : Time.deltaTime;
                    cc.Move(new Vector3(0f, s_WaterEntryVelY * dt, 0f));
                    s_WaterEntryVelY = Mathf.Lerp(s_WaterEntryVelY, 0f, 1f - Mathf.Exp(-9.5f * dt));
                }
            }
            else
            {
                LastArtificialHorizSpeed = 0f;
                s_WaterEntryVelY = 0f;
            }
            s_PrefixPositionValid = false;
        }

        public static Transform GetMovementReferenceTransform(PlayerMovable movable)
        {
            Camera? cam = VRGameContext.GetActiveCamera();
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || cam == null)
            {
                return cam != null ? cam.transform : movable.transform;
            }

            if (s_MoveRefTransform == null)
            {
                s_MoveRefGo = new GameObject("VRMoveRefTransform");
                UnityEngine.Object.DontDestroyOnLoad(s_MoveRefGo);
                s_MoveRefTransform = s_MoveRefGo.transform;
            }

            bool isJetpacking =
                s_JumpStatusRef != null && s_JumpActionRef != null && s_JetpackFactorRef != null && s_NoFlyZoneRef != null &&
                s_JumpStatusRef(movable) == 2 &&
                s_JumpActionRef(movable) > 0f &&
                s_JetpackFactorRef(movable) > 0f &&
                !movable.isSwimming &&
                !s_NoFlyZoneRef(movable);

            bool isNoGravity = s_NoGravityZoneRef != null && s_NoGravityZoneRef(movable);
            bool is3DFlightOrSwim = movable.isSwimming || movable.flyMode || isNoGravity || isJetpacking;

            Transform source = cam.transform;
            if (is3DFlightOrSwim)
            {
                FlightDirectionMode dirMode = VRConfig.FlightDirection.Value;
                if (dirMode == FlightDirectionMode.Offhand && VRControllerManager.IsOffhandTracked && VRControllerManager.OffhandControllerTransform != null)
                {
                    source = VRControllerManager.OffhandControllerTransform;
                }
                else if (dirMode == FlightDirectionMode.DominantHand && VRControllerManager.IsDominantHandTracked && VRControllerManager.DominantControllerTransform != null)
                {
                    source = VRControllerManager.DominantControllerTransform;
                }
            }
            else if (VRConfig.MovementOrientation.Value == LocomotionOrientation.LeftHand &&
                     VRControllerManager.IsLeftHandTracked &&
                     VRControllerManager.LeftControllerTransform != null)
            {
                source = VRControllerManager.LeftControllerTransform;
            }

            Vector3 fwd = source.forward;
            Vector3 flatFwd = new Vector3(fwd.x, 0f, fwd.z);
            if (flatFwd.sqrMagnitude < 0.01f)
            {
                flatFwd = new Vector3(source.up.x, 0f, source.up.z);
            }
            if (flatFwd.sqrMagnitude < 0.01f)
            {
                flatFwd = new Vector3(cam.transform.forward.x, 0f, cam.transform.forward.z);
            }
            if (flatFwd.sqrMagnitude < 0.0001f)
            {
                flatFwd = Vector3.forward;
            }
            flatFwd.Normalize();

            float targetPitch = 0f;
            if (is3DFlightOrSwim)
            {
                float horizLen = Mathf.Sqrt(fwd.x * fwd.x + fwd.z * fwd.z);
                targetPitch = Mathf.Clamp(-Mathf.Atan2(fwd.y, horizLen) * Mathf.Rad2Deg, -80f, 80f);
            }

            // Smooth vertical pitch transitions so quick head/hand nods or flight start/stop feel comfortable
            float smoothT = 1f - Mathf.Exp(-12f * Time.deltaTime);
            s_SmoothedPitch = Mathf.Lerp(s_SmoothedPitch, targetPitch, smoothT);

            // Strictly zero Roll so tilting HMD/controller never introduces vertical strafing drift
            Quaternion yawRot = Quaternion.LookRotation(flatFwd, Vector3.up);
            s_MoveRefTransform.position = cam.transform.position;
            s_MoveRefTransform.rotation = is3DFlightOrSwim
                ? yawRot * Quaternion.Euler(s_SmoothedPitch, 0f, 0f)
                : yawRot;

            return s_MoveRefTransform;
        }
    }
}
