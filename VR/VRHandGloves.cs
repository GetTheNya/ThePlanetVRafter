using System;
using System.Collections.Generic;
using BepInEx.Logging;
using SpaceCraft;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Renders the astronaut's left and right gloves directly from the game's FPCharacter_Model
    /// by cloning only the 16 hand+finger Mixamo bones per side and collapsing all non-hand bones
    /// to a zero-scale wrist pivot. Zero-GC per frame, zero Animators, live suit-skin syncing.
    /// </summary>
    [DefaultExecutionOrder(15)]
    public class VRHandGloves : MonoBehaviour
    {
        private const string SourceSmrName = "FPCharacter_Model";
        private const string LeftHandBoneName = "mixamorig:LeftHand";
        private const string RightHandBoneName = "mixamorig:RightHand";

        // Calibrated right-hand glove placement on VR_RightController_Target (mirrored for Left)
        private static readonly Vector3 GripLocalPos = new Vector3(0.0215f, 0.0479f, -0.0641f);
        private static readonly Vector3 GripLocalEuler = new Vector3(42.15f, 13.13f, 0.28f);
        private const float GloveScaleMultiplier = 1.0f;

        // Calibrated right-hand index-tip laser & watch-tap point (mirrored for Left).
        // StraightPointerLocalEuler matches the forearm/wrist pitch with 0° yaw so the ray goes straight ahead.
        public static readonly Vector3 StraightPointerLocalEuler = new Vector3(42.15f, 0f, 0f);
        private const float DistalTipForwardPadding = 0.006f;

        // Fallback controller-local pointer pose used only when glove rigs are not built yet.
        public static readonly Vector3 LaserLocalPos = new Vector3(0.0412f, -0.0403f, 0.0832f);
        public static readonly Vector3 LaserLocalEuler = StraightPointerLocalEuler;

        private const float FingerLerpSpeed = 18f;

        // Max curl angles (degrees) per phalanx: [Proximal, Intermediate, Distal]
        private static readonly float[] FingerMaxCurl = { 64f, 76f, 44f };
        private static readonly float[] ThumbMaxCurl = { 20f, 28f, 22f };

        // Pulls the vanilla index finger slightly outward so it rests ON the trigger instead of clipping inside
        private static readonly float[] IndexVanillaRestOffset = { -18f, -14f, -6f };
        private static readonly float[] TriggerPressDelta = { 5f, 7f, 4f };

        private static readonly int SmoothnessID = Shader.PropertyToID("_Smoothness");
        private static readonly int EnvironmentReflectionsID = Shader.PropertyToID("_EnvironmentReflections");

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRHandGloves? _instance;

        private PlayerMainController? _boundPlayer;
        private SkinnedMeshRenderer? _sourceSmr;
        private GameObject? _fpBodyGo;
        private Material? _syncedMaterial;
        private float _nextBindAttemptTime;

        private GloveRig? _leftGlove;
        private GloveRig? _rightGlove;

        public static bool IsActiveForNode(XRNode node)
        {
            if (_instance == null || (VRConfig.ShowHandGloves != null && !VRConfig.ShowHandGloves.Value))
                return false;

            if (node == XRNode.LeftHand)
                return _instance._leftGlove != null && _instance._leftGlove.IsVisible;
            if (node == XRNode.RightHand)
                return _instance._rightGlove != null && _instance._rightGlove.IsVisible;

            return false;
        }

        /// <summary>
        /// Returns calibrated index-finger world ray for UI laser / Teleport when astronaut gloves are active.
        /// Returns false when Touch Plus controller models are used (main menu or gloves disabled).
        /// </summary>
        public static bool TryGetPointerRay(Transform? controllerTransform, XRNode node, out Vector3 origin, out Vector3 forward)
        {
            if (controllerTransform == null)
            {
                origin = default;
                forward = Vector3.forward;
                return false;
            }

            float handSign = node == XRNode.LeftHand ? -1f : 1f;
#if DEBUG
            if (Diagnostics.VROffsetCalibrator.TryGetLaserWorldRay(controllerTransform, handSign, out origin, out forward))
                return true;
#endif
            if (!IsActiveForNode(node))
            {
                origin = default;
                forward = Vector3.forward;
                return false;
            }

            GloveRig? glove = node == XRNode.LeftHand ? _instance!._leftGlove : _instance!._rightGlove;
            if (glove != null && glove.TryGetStraightPointerRay(controllerTransform, out origin, out forward))
                return true;

            Vector3 localPos = new Vector3(handSign * LaserLocalPos.x, LaserLocalPos.y, LaserLocalPos.z);
            Quaternion localRot = Quaternion.Euler(LaserLocalEuler.x, handSign * LaserLocalEuler.y, handSign * LaserLocalEuler.z);

            origin = controllerTransform.TransformPoint(localPos);
            forward = (controllerTransform.rotation * localRot) * Vector3.forward;
            return true;
        }

        /// <summary>
        /// Returns the default controller-local pointer pose derived from the straightened index finger.
        /// Falls back to static constants when glove rigs are not built yet.
        /// </summary>
        public static void GetDefaultPointerLocalPose(XRNode node, out Vector3 localPos, out Quaternion localRot)
        {
            GloveRig? glove = _instance == null
                ? null
                : (node == XRNode.LeftHand ? _instance._leftGlove : _instance._rightGlove);
            if (glove != null)
            {
                glove.GetControllerLocalPointerPose(out localPos, out localRot);
                return;
            }

            float handSign = node == XRNode.LeftHand ? -1f : 1f;
            localPos = new Vector3(handSign * LaserLocalPos.x, LaserLocalPos.y, LaserLocalPos.z);
            localRot = Quaternion.Euler(StraightPointerLocalEuler.x, handSign * StraightPointerLocalEuler.y, handSign * StraightPointerLocalEuler.z);
        }

        /// <summary>
        /// Returns the calibrated index fingertip position in world space (same origin as UI laser).
        /// </summary>
        public static bool TryGetFingerTipWorldPos(Transform? controllerTransform, XRNode node, out Vector3 tipWorldPos)
        {
            return TryGetPointerRay(controllerTransform, node, out tipWorldPos, out _);
        }

#if DEBUG
        /// <summary>0 = Auto, 1 = Multitool Grip, 2 = Index Point</summary>
        public static int DebugPoseOverride { get; set; }
        public static Transform? LeftGloveRoot => _instance?._leftGlove?.RootTransform;
        public static Transform? RightGloveRoot => _instance?._rightGlove?.RootTransform;
#endif

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRHandGloves");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRHandGloves>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRHandGloves] Initialized Astronaut Hand Gloves.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.DestroyGloves();
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        public static void ApplyLiveSetting()
        {
            if (_instance == null)
                return;

            bool enabled = VRConfig.ShowHandGloves == null || VRConfig.ShowHandGloves.Value;
            if (!enabled)
            {
                _instance.SetGlovesVisible(false);
            }
            else if (_instance._leftGlove == null || _instance._rightGlove == null)
            {
                _instance._nextBindAttemptTime = 0f;
            }
        }

        private void InitInternal()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            DestroyGloves();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                DestroyGloves();
                _boundPlayer = null;
                _sourceSmr = null;
                _fpBodyGo = null;
                _syncedMaterial = null;
                _nextBindAttemptTime = Time.unscaledTime + 0.5f;
            }
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            bool enabled = VRConfig.ShowHandGloves == null || VRConfig.ShowHandGloves.Value;
            if (!enabled)
            {
                SetGlovesVisible(false);
                return;
            }

            var player = VRGameContext.GetActivePlayer();
            if (player == null)
            {
                if (_leftGlove != null || _rightGlove != null)
                {
                    DestroyGloves();
                }
                _boundPlayer = null;
                _sourceSmr = null;
                _fpBodyGo = null;
                return;
            }

            if (player != _boundPlayer || _sourceSmr == null || _leftGlove == null || _rightGlove == null)
            {
                if (Time.unscaledTime >= _nextBindAttemptTime)
                {
                    _nextBindAttemptTime = Time.unscaledTime + 0.5f;
                    TryBuildGlovesForPlayer(player);
                }
                return;
            }

            // Re-parent cleanly if VR rig changed or DominantHand switched
            GetPhysicalControllerTargets(out Transform? leftTarget, out Transform? rightTarget);
            if (leftTarget == null || rightTarget == null)
            {
                SetGlovesVisible(false);
                return;
            }

            _leftGlove.EnsureParent(leftTarget);
            _rightGlove.EnsureParent(rightTarget);

            if (VREmoteController.IsActive && !VRGameContext.IsAnyWindowOrMenuOpen())
            {
                SetGlovesVisible(false);
                return;
            }

            // Live sync suit skin material (zero-GC reference check)
            Material? currentMat = _sourceSmr.sharedMaterial;
            if (currentMat != null && !ReferenceEquals(currentMat, _syncedMaterial))
            {
                _syncedMaterial = currentMat;
                _leftGlove.SetMaterial(currentMat);
                _rightGlove.SetMaterial(currentMat);
            }

            SetGlovesVisible(true);
            UpdateFingerPoses();
        }

        private static void GetPhysicalControllerTargets(out Transform? leftTarget, out Transform? rightTarget)
        {
            if (VRControllerManager.IsLeftHanded)
            {
                leftTarget = VRControllerManager.DominantControllerTransform;
                rightTarget = VRControllerManager.OffhandControllerTransform;
            }
            else
            {
                leftTarget = VRControllerManager.OffhandControllerTransform;
                rightTarget = VRControllerManager.DominantControllerTransform;
            }
        }

        private void SetGlovesVisible(bool visible)
        {
            _leftGlove?.SetVisible(visible);
            _rightGlove?.SetVisible(visible);
        }

        private void DestroyGloves()
        {
            _leftGlove?.Destroy();
            _rightGlove?.Destroy();
            _leftGlove = null;
            _rightGlove = null;
        }

        // =====================================================================
        // GLOVE CONSTRUCTION FROM FPCharacter_Model
        // =====================================================================

        private void TryBuildGlovesForPlayer(PlayerMainController player)
        {
            GetPhysicalControllerTargets(out Transform? leftTarget, out Transform? rightTarget);
            if (leftTarget == null || rightTarget == null)
                return;

            SkinnedMeshRenderer? fpSmr = null;
            var smrs = player.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int i = 0; i < smrs.Length; i++)
            {
                if (smrs[i] != null && smrs[i].name == SourceSmrName)
                {
                    fpSmr = smrs[i];
                    break;
                }
            }

            if (fpSmr == null || fpSmr.sharedMesh == null || fpSmr.bones == null || fpSmr.bones.Length == 0)
                return;

            DestroyGloves();

            _boundPlayer = player;
            _sourceSmr = fpSmr;
            _syncedMaterial = fpSmr.sharedMaterial;

            Transform? fpRig = fpSmr.transform.parent;
            _fpBodyGo = (fpRig != null && fpRig.parent != null) ? fpRig.parent.gameObject : null;

            _leftGlove = GloveRig.Create(fpSmr, LeftHandBoneName, handSign: -1f, leftTarget, _log);
            _rightGlove = GloveRig.Create(fpSmr, RightHandBoneName, handSign: +1f, rightTarget, _log);

            if (_leftGlove == null || _rightGlove == null)
            {
                _log?.LogWarning("[VRHandGloves] Failed to build one or both hand glove rigs.");
                DestroyGloves();
                return;
            }

            _log?.LogInfo($"[VRHandGloves] Built left & right astronaut gloves from '{fpSmr.name}' (mat='{_syncedMaterial?.name}').");
        }

        // =====================================================================
        // PROCEDURAL FINGER POSES (ZERO-GC)
        // =====================================================================

        private void UpdateFingerPoses()
        {
            InputDevice leftDev = VRControllerManager.LeftDevice;
            InputDevice rightDev = VRControllerManager.RightDevice;
            float leftTrig = VRControllerInput.ReadTriggerValue(XRNode.LeftHand, leftDev);
            float leftGrip = VRControllerInput.ReadGripValue(XRNode.LeftHand, leftDev);
            float rightTrig = VRControllerInput.ReadTriggerValue(XRNode.RightHand, rightDev);
            float rightGrip = VRControllerInput.ReadGripValue(XRNode.RightHand, rightDev);

            bool menuOpen = VRGameContext.IsAnyWindowOrMenuOpen();
            bool isLeftDom = VRControllerManager.IsLeftHanded;
            XRNode activeUiLaserNode = VRControllerManager.ActiveUiLaserNode;

            // Follow VRWristHud's authoritative proximity state (covers both WatchCanvas and WingCanvas)
            bool nearWatch = !menuOpen && UI.VRWristHud.IsInteractingWithWatch;
            bool buildWheelOpen = !menuOpen && UI.VRBuildWheel.IsOpen;

            // FP Body is inactive inside Rover / 3rd-person emote -> no multitool held
            bool bodyActive = _fpBodyGo == null || _fpBodyGo.activeInHierarchy;
            if (bodyActive)
            {
                _rightGlove!.TryCaptureVanillaGrip();
                if (_rightGlove.HasVanillaGrip && !_leftGlove!.HasVanillaGrip)
                {
                    _leftGlove.CopyMirroredVanillaGripFrom(_rightGlove);
                }
            }

            bool holdingMultitool = !menuOpen && bodyActive && !nearWatch && !buildWheelOpen;
            bool teleportAiming = !menuOpen && VRTeleportController.IsAiming;

            float dt = Time.unscaledDeltaTime;

            UpdateSingleHandPose(
                _leftGlove!,
                isDominant: isLeftDom,
                allowVanillaGrip: true,
                isLaserHand: (menuOpen && activeUiLaserNode == XRNode.LeftHand) || (buildWheelOpen && isLeftDom),
                holdingMultitool: isLeftDom && holdingMultitool,
                nearWatchPoint: isLeftDom && !menuOpen && nearWatch,
                teleportPoint: !isLeftDom && teleportAiming,
                trigger: leftTrig,
                grip: leftGrip,
                dt: dt);

            UpdateSingleHandPose(
                _rightGlove!,
                isDominant: !isLeftDom,
                allowVanillaGrip: true,
                isLaserHand: (menuOpen && activeUiLaserNode == XRNode.RightHand) || (buildWheelOpen && !isLeftDom),
                holdingMultitool: !isLeftDom && holdingMultitool,
                nearWatchPoint: !isLeftDom && !menuOpen && nearWatch,
                teleportPoint: isLeftDom && teleportAiming,
                trigger: rightTrig,
                grip: rightGrip,
                dt: dt);
        }

        private static void UpdateSingleHandPose(
            GloveRig glove,
            bool isDominant,
            bool allowVanillaGrip,
            bool isLaserHand,
            bool holdingMultitool,
            bool nearWatchPoint,
            bool teleportPoint,
            float trigger,
            float grip,
            float dt)
        {
#if DEBUG
            if (DebugPoseOverride == 1 && isDominant)
            {
                holdingMultitool = true;
                isLaserHand = false;
                nearWatchPoint = false;
                teleportPoint = false;
            }
            else if (DebugPoseOverride == 2 && isDominant)
            {
                isLaserHand = true;
                holdingMultitool = false;
                nearWatchPoint = false;
            }
#endif
            bool useVanillaGrip = allowVanillaGrip && holdingMultitool && isDominant && glove.HasVanillaGrip;
            bool isPointing = isLaserHand || nearWatchPoint || teleportPoint;

            float tThumb, tIndex, tMiddle, tRing, tPinky;
            if (isPointing)
            {
                // Keep index finger completely straight along the laser ray even when pulling trigger
                tThumb = 0.50f;
                tIndex = 0f;
                tMiddle = 0.84f;
                tRing = 0.88f;
                tPinky = 0.90f;
            }
            else if (holdingMultitool && isDominant)
            {
                // Fallback thick-grip curve (used for LeftHanded mode)
                tThumb = 0.38f;
                tIndex = Mathf.Lerp(0.18f, 0.36f, trigger);
                tMiddle = 0.62f;
                tRing = 0.66f;
                tPinky = 0.70f;
            }
            else
            {
                tIndex = Mathf.Lerp(0.12f, 0.88f, trigger);
                float curl = Mathf.Lerp(0.16f, 0.92f, grip);
                tMiddle = curl;
                tRing = curl;
                tPinky = curl;
                tThumb = Mathf.Lerp(0.12f, 0.62f, Mathf.Max(grip, trigger * 0.65f));
            }

            glove.ApplyPose(tThumb, tIndex, tMiddle, tRing, tPinky, straightenIndex: isPointing, useVanillaGrip, trigger, dt);
        }

        // =====================================================================
        // SINGLE HAND GLOVE RIG
        // =====================================================================

        private sealed class GloveRig
        {
            private struct Phalanx
            {
                public readonly Transform Bone;
                public readonly Transform OrigBone;
                public readonly Quaternion RestRot;
                public Quaternion StraightRot;
                public Quaternion VanillaGripRot;
                public readonly Vector3 CurlAxis;
                public readonly float MaxAngle;

                public Phalanx(Transform bone, Transform origBone, Quaternion restRot, Vector3 curlAxis, float maxAngle)
                {
                    Bone = bone;
                    OrigBone = origBone;
                    RestRot = restRot;
                    StraightRot = restRot;
                    VanillaGripRot = origBone != null ? origBone.localRotation : restRot;
                    CurlAxis = curlAxis;
                    MaxAngle = maxAngle;
                }
            }

            private readonly GameObject _rootGo;
            private readonly SkinnedMeshRenderer _smr;
            private readonly float _handSign;
            private readonly Quaternion _alignRot;
            private readonly Phalanx[][] _fingers; // 0=Thumb, 1=Index, 2=Middle, 3=Ring, 4=Pinky
            private readonly float[] _curls = new float[5];
            private readonly Vector3 _straightTipInRoot;
            private readonly Vector3 _straightDirInRoot;
            private float _indexStraightBlend;
            private float _vanillaGripBlend;
            private bool _capturedVanillaGrip;
            private Material? _sourceMaterial;
            private Material? _overlayMaterial;

            public bool IsVisible => _rootGo != null && _rootGo.activeSelf;
            public bool HasVanillaGrip => _capturedVanillaGrip;
            public Transform RootTransform => _rootGo.transform;

            private GloveRig(
                GameObject rootGo,
                SkinnedMeshRenderer smr,
                float handSign,
                Quaternion alignRot,
                Phalanx[][] fingers,
                Vector3 straightTipInRoot,
                Vector3 straightDirInRoot)
            {
                _rootGo = rootGo;
                _smr = smr;
                _handSign = handSign;
                _alignRot = alignRot;
                _fingers = fingers;
                _straightTipInRoot = straightTipInRoot;
                _straightDirInRoot = straightDirInRoot;
            }

            public static GloveRig? Create(
                SkinnedMeshRenderer origSmr,
                string handBoneName,
                float handSign,
                Transform parentTarget,
                ManualLogSource? log)
            {
                Transform[] origBones = origSmr.bones;
                var origIndexByTransform = new Dictionary<Transform, int>(origBones.Length);
                Transform? origHand = null;
                int origHandIdx = -1;

                for (int i = 0; i < origBones.Length; i++)
                {
                    var b = origBones[i];
                    if (b == null) continue;
                    origIndexByTransform[b] = i;
                    if (b.name == handBoneName)
                    {
                        origHand = b;
                        origHandIdx = i;
                    }
                }

                if (origHand == null || origHandIdx < 0)
                    return null;

                Matrix4x4[] bindposes = origSmr.sharedMesh.bindposes;
                bool hasBindposes = bindposes != null && bindposes.Length == origBones.Length;

                // Root mounted on VR_*Controller_Target starting at canonical grip offset so bindpose
                // curl axes and straight-index math are deterministic even during debug calibration
                var rootGo = new GameObject(handSign < 0f ? "VRHandGlove_Left" : "VRHandGlove_Right");
                rootGo.transform.SetParent(parentTarget, false);
                ApplyCanonicalRootOffset(rootGo.transform, handSign);

                // Alignment pivot rotated so fingers point +Z and Index->Pinky points +Y (pistol grip)
                var alignGo = new GameObject("HandAlignPivot");
                alignGo.transform.SetParent(rootGo.transform, false);
                alignGo.transform.localPosition = Vector3.zero;
                alignGo.transform.localRotation = Quaternion.identity;

                // Clone Hand + its finger descendants using clean bindpose rest transforms
                var map = new Dictionary<Transform, Transform>(20);
                var reverseMap = new Dictionary<Transform, Transform>(20);
                Transform cloneHand = CloneSubtree(
                    origHand,
                    alignGo.transform,
                    isRootHand: true,
                    origIndexByTransform,
                    bindposes,
                    hasBindposes,
                    map,
                    reverseMap);

                // Auto-compute wrist alignment from rigid metacarpal positions (Middle1, Index1, Pinky1)
                string sidePrefix = handSign < 0f ? "LeftHand" : "RightHand";
                Transform? index1 = FindChildContaining(cloneHand, sidePrefix + "Index1");
                Transform? middle1 = FindChildContaining(cloneHand, sidePrefix + "Middle1");
                Transform? pinky1 = FindChildContaining(cloneHand, sidePrefix + "Pinky1");

                Quaternion alignRot = Quaternion.identity;
                if (index1 != null && middle1 != null && pinky1 != null)
                {
                    Vector3 localFwd = middle1.localPosition.normalized;
                    Vector3 localUp = (index1.localPosition - pinky1.localPosition).normalized;
                    if (localFwd.sqrMagnitude > 0.001f && localUp.sqrMagnitude > 0.001f)
                    {
                        alignRot = Quaternion.Inverse(Quaternion.LookRotation(localFwd, localUp));
                    }
                }
                alignGo.transform.localRotation = alignRot;

                // Collapse all 41 non-hand bones into a zero-scale point at wrist center
                var collapsed = new GameObject("CollapsedBody").transform;
                collapsed.SetParent(cloneHand, false);
                collapsed.localPosition = Vector3.zero;
                collapsed.localRotation = Quaternion.identity;
                collapsed.localScale = Vector3.zero;

                var newBones = new Transform[origBones.Length];
                for (int i = 0; i < origBones.Length; i++)
                {
                    if (origBones[i] != null && map.TryGetValue(origBones[i], out var cloned))
                        newBones[i] = cloned;
                    else
                        newBones[i] = collapsed;
                }

                // Compute curl axes for all 5 fingers in their rest poses
                // In aligned root space: +Z = fingers forward, +Y = thumb/index up, -handSign*X = inward palm
                Vector3 palmDirInRoot = new Vector3(-handSign, 0f, 0f);
                Vector3 thumbCurlDirInRoot = new Vector3(-handSign * 0.72f, -0.58f, 0.38f).normalized;

                var fingers = new Phalanx[5][];
                fingers[0] = BuildFingerChain(cloneHand, sidePrefix + "Thumb", rootGo.transform, thumbCurlDirInRoot, ThumbMaxCurl, reverseMap);
                fingers[1] = BuildFingerChain(cloneHand, sidePrefix + "Index", rootGo.transform, palmDirInRoot, FingerMaxCurl, reverseMap);
                fingers[2] = BuildFingerChain(cloneHand, sidePrefix + "Middle", rootGo.transform, palmDirInRoot, FingerMaxCurl, reverseMap);
                fingers[3] = BuildFingerChain(cloneHand, sidePrefix + "Ring", rootGo.transform, palmDirInRoot, FingerMaxCurl, reverseMap);
                fingers[4] = BuildFingerChain(cloneHand, sidePrefix + "Pinky", rootGo.transform, palmDirInRoot, FingerMaxCurl, reverseMap);

                var meshGo = new GameObject("GloveMesh");
                meshGo.transform.SetParent(rootGo.transform, false);
                var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = origSmr.sharedMesh;
                smr.sharedMaterial = origSmr.sharedMaterial;
                smr.bones = newBones;
                smr.rootBone = rootGo.transform;
                smr.localBounds = new Bounds(new Vector3(0f, 0f, 0.06f), new Vector3(0.40f, 0.40f, 0.40f));
                smr.updateWhenOffscreen = false;
                smr.shadowCastingMode = ShadowCastingMode.Off;
                smr.receiveShadows = false;

                // Compute straight index finger pose & fingertip pointer ray in canonical glove root space
                Quaternion canonicalGripRot = Quaternion.Euler(GripLocalEuler.x, handSign * GripLocalEuler.y, handSign * GripLocalEuler.z);
                Quaternion straightPointerRot = Quaternion.Euler(StraightPointerLocalEuler.x, handSign * StraightPointerLocalEuler.y, handSign * StraightPointerLocalEuler.z);
                Vector3 straightDirInRoot = (Quaternion.Inverse(canonicalGripRot) * (straightPointerRot * Vector3.forward)).normalized;

                ComputeStraightIndexPose(
                    rootGo.transform,
                    fingers[1],
                    sidePrefix + "Index4",
                    straightDirInRoot,
                    out Vector3 straightTipInRoot,
                    out bool hasIndexTipBone,
                    out float[] bindposeBends);

                // Apply any live DEBUG calibrator override only after canonical straight-index computation
                ApplyRootOffset(rootGo.transform, handSign);

                var rig = new GloveRig(rootGo, smr, handSign, alignRot, fingers, straightTipInRoot, straightDirInRoot);
                rig.SetMaterial(origSmr.sharedMaterial);

                rig.GetControllerLocalPointerPose(out Vector3 ctrlTipPos, out Quaternion ctrlTipRot);
                float bend0 = bindposeBends.Length > 0 ? bindposeBends[0] : 0f;
                float bend1 = bindposeBends.Length > 1 ? bindposeBends[1] : 0f;
                float bend2 = bindposeBends.Length > 2 ? bindposeBends[2] : 0f;
                log?.LogInfo(
                    $"[VRHandGloves] Created {rootGo.name}: bindposes={hasBindposes} | alignEuler={alignRot.eulerAngles} | scale={cloneHand.localScale} | " +
                    $"hasIndexTipBone={hasIndexTipBone} | indexBindposeBend=({bend0:F1}°, {bend1:F1}°, {bend2:F1}°) | " +
                    $"straightTipLocal=({ctrlTipPos.x:F4}, {ctrlTipPos.y:F4}, {ctrlTipPos.z:F4}) | straightEuler={ctrlTipRot.eulerAngles}");

                return rig;
            }

            private static void ApplyCanonicalRootOffset(Transform root, float handSign)
            {
                root.localPosition = new Vector3(handSign * GripLocalPos.x, GripLocalPos.y, GripLocalPos.z);
                root.localRotation = Quaternion.Euler(GripLocalEuler.x, handSign * GripLocalEuler.y, handSign * GripLocalEuler.z);
                root.localScale = Vector3.one;
            }

            private static void ApplyRootOffset(Transform root, float handSign)
            {
#if DEBUG
                if (Diagnostics.VROffsetCalibrator.TryGetGlovesOverride(handSign, out Vector3 calPos, out Quaternion calRot, out float calScale))
                {
                    root.localPosition = calPos;
                    root.localRotation = calRot;
                    root.localScale = Vector3.one * calScale;
                    return;
                }
#endif
                ApplyCanonicalRootOffset(root, handSign);
            }

            private static void ComputeStraightIndexPose(
                Transform rootTransform,
                Phalanx[] indexChain,
                string tipBoneToken,
                Vector3 straightDirInRoot,
                out Vector3 straightTipInRoot,
                out bool hasIndexTipBone,
                out float[] bindposeBends)
            {
                if (indexChain.Length == 0)
                {
                    straightTipInRoot = new Vector3(0f, 0.035f, 0.165f);
                    hasIndexTipBone = false;
                    bindposeBends = Array.Empty<float>();
                    return;
                }

                for (int i = 0; i < indexChain.Length; i++)
                {
                    indexChain[i].Bone.localRotation = indexChain[i].RestRot;
                }

                Transform pLast = indexChain[indexChain.Length - 1].Bone;
                Transform? tipChild = FindChildContaining(pLast, tipBoneToken);
                if (tipChild == null)
                {
                    for (int c = 0; c < pLast.childCount; c++)
                    {
                        Transform candidate = pLast.GetChild(c);
                        if (candidate.localPosition.sqrMagnitude > 1e-8f)
                        {
                            tipChild = candidate;
                            break;
                        }
                    }
                }
                hasIndexTipBone = tipChild != null;

                var boneDirLocal = new Vector3[indexChain.Length];
                for (int i = 0; i < indexChain.Length; i++)
                {
                    if (i + 1 < indexChain.Length && indexChain[i + 1].Bone.localPosition.sqrMagnitude > 1e-8f)
                    {
                        boneDirLocal[i] = indexChain[i + 1].Bone.localPosition.normalized;
                    }
                    else if (tipChild != null && tipChild.localPosition.sqrMagnitude > 1e-8f)
                    {
                        boneDirLocal[i] = tipChild.localPosition.normalized;
                    }
                    else if (i > 0)
                    {
                        boneDirLocal[i] = boneDirLocal[i - 1];
                    }
                    else
                    {
                        boneDirLocal[i] = Vector3.up;
                    }
                }

                float fallbackDistalLenWorld = 0.028f;
                if (tipChild == null)
                {
                    float prevSegLenWorld = indexChain.Length >= 2
                        ? Vector3.Distance(indexChain[indexChain.Length - 2].Bone.position, pLast.position)
                        : 0f;
                    fallbackDistalLenWorld = prevSegLenWorld > 0.005f ? prevSegLenWorld * 1.05f : 0.028f;
                }

                Vector3 targetDirWorld = rootTransform.TransformDirection(straightDirInRoot).normalized;
                bindposeBends = new float[indexChain.Length];

                // Straighten parent-to-child so each phalanx measures its direction after its parent has aligned
                for (int i = 0; i < indexChain.Length; i++)
                {
                    ref var p = ref indexChain[i];
                    Transform bone = p.Bone;

                    Vector3 curDirWorld;
                    if (i + 1 < indexChain.Length)
                    {
                        Vector3 diff = indexChain[i + 1].Bone.position - bone.position;
                        curDirWorld = diff.sqrMagnitude > 1e-8f
                            ? diff.normalized
                            : bone.TransformDirection(boneDirLocal[i]).normalized;
                    }
                    else if (tipChild != null)
                    {
                        Vector3 diff = tipChild.position - bone.position;
                        curDirWorld = diff.sqrMagnitude > 1e-8f
                            ? diff.normalized
                            : bone.TransformDirection(boneDirLocal[i]).normalized;
                    }
                    else
                    {
                        curDirWorld = bone.TransformDirection(boneDirLocal[i]).normalized;
                    }

                    bindposeBends[i] = Vector3.Angle(curDirWorld, targetDirWorld);
                    Quaternion deltaWorld = Quaternion.FromToRotation(curDirWorld, targetDirWorld);
                    bone.rotation = deltaWorld * bone.rotation;
                    p.StraightRot = bone.localRotation;
                }

                Vector3 tipWorld = tipChild != null
                    ? tipChild.position + targetDirWorld * DistalTipForwardPadding
                    : pLast.position + targetDirWorld * fallbackDistalLenWorld;
                straightTipInRoot = rootTransform.InverseTransformPoint(tipWorld);

                for (int i = 0; i < indexChain.Length; i++)
                {
                    indexChain[i].Bone.localRotation = indexChain[i].RestRot;
                }
            }

            private static Transform CloneSubtree(
                Transform src,
                Transform parent,
                bool isRootHand,
                Dictionary<Transform, int> origIndexByTransform,
                Matrix4x4[] bindposes,
                bool hasBindposes,
                Dictionary<Transform, Transform> map,
                Dictionary<Transform, Transform> reverseMap)
            {
                var go = new GameObject(src.name);
                var t = go.transform;
                t.SetParent(parent, false);

                if (isRootHand)
                {
                    t.localPosition = Vector3.zero;
                    t.localRotation = Quaternion.identity;
                    t.localScale = src.lossyScale * GloveScaleMultiplier;
                }
                else if (hasBindposes &&
                         src.parent != null &&
                         origIndexByTransform.TryGetValue(src, out int childIdx) &&
                         origIndexByTransform.TryGetValue(src.parent, out int parentIdx))
                {
                    // Exact local rest transform from mesh bindposes: L = B_parent * B_child^-1
                    Matrix4x4 localMat = bindposes[parentIdx] * bindposes[childIdx].inverse;
                    t.localPosition = (Vector3)localMat.GetColumn(3);

                    Vector3 c0 = localMat.GetColumn(0);
                    Vector3 c1 = localMat.GetColumn(1);
                    Vector3 c2 = localMat.GetColumn(2);
                    if (c1.sqrMagnitude > 1e-8f && c2.sqrMagnitude > 1e-8f)
                    {
                        t.localRotation = Quaternion.LookRotation(c2.normalized, c1.normalized);
                    }
                    else
                    {
                        t.localRotation = src.localRotation;
                    }
                    t.localScale = new Vector3(c0.magnitude, c1.magnitude, c2.magnitude);
                }
                else
                {
                    t.localPosition = src.localPosition;
                    t.localRotation = src.localRotation;
                    t.localScale = src.localScale;
                }

                map[src] = t;
                reverseMap[t] = src;

                for (int i = 0; i < src.childCount; i++)
                {
                    CloneSubtree(src.GetChild(i), t, isRootHand: false, origIndexByTransform, bindposes, hasBindposes, map, reverseMap);
                }

                return t;
            }

            private static Phalanx[] BuildFingerChain(
                Transform handRoot,
                string baseName,
                Transform alignedRoot,
                Vector3 curlTargetDirInRoot,
                float[] maxAngles,
                Dictionary<Transform, Transform> reverseMap)
            {
                var list = new List<Phalanx>(3);
                Transform? p1 = FindChildContaining(handRoot, baseName + "1");
                Transform? p2 = p1 != null ? FindChildContaining(p1, baseName + "2") : null;
                Transform? p3 = p2 != null ? FindChildContaining(p2, baseName + "3") : null;

                Transform?[] chain = { p1, p2, p3 };
                for (int i = 0; i < chain.Length; i++)
                {
                    var bone = chain[i];
                    if (bone == null) break;

                    // Determine bone forward direction along the finger
                    Vector3 boneDirLocal;
                    if (i + 1 < chain.Length && chain[i + 1] != null && chain[i + 1]!.localPosition.sqrMagnitude > 1e-8f)
                    {
                        boneDirLocal = chain[i + 1]!.localPosition.normalized;
                    }
                    else if (bone.childCount > 0 && bone.GetChild(0).localPosition.sqrMagnitude > 1e-8f)
                    {
                        boneDirLocal = bone.GetChild(0).localPosition.normalized;
                    }
                    else if (bone.localPosition.sqrMagnitude > 1e-8f)
                    {
                        boneDirLocal = bone.localPosition.normalized;
                    }
                    else
                    {
                        boneDirLocal = Vector3.up;
                    }

                    // Convert root palm curl direction into this phalanx's local space
                    Vector3 curlWorld = alignedRoot.TransformDirection(curlTargetDirInRoot);
                    Vector3 curlLocal = bone.InverseTransformDirection(curlWorld).normalized;

                    // Unity left-handed rule: AngleAxis(+angle, Cross(A, B)) rotates A toward B
                    Vector3 axis = Vector3.Cross(boneDirLocal, curlLocal);
                    if (axis.sqrMagnitude < 1e-6f)
                        axis = Vector3.right;
                    else
                        axis.Normalize();

                    reverseMap.TryGetValue(bone, out var origBone);
                    list.Add(new Phalanx(bone, origBone!, bone.localRotation, axis, maxAngles[i]));
                }

                return list.ToArray();
            }

            private static Transform? FindChildContaining(Transform parent, string token)
            {
                for (int i = 0; i < parent.childCount; i++)
                {
                    var c = parent.GetChild(i);
                    if (c.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                        return c;
                }
                return null;
            }

            public void EnsureParent(Transform target)
            {
                if (_rootGo != null && _rootGo.transform.parent != target)
                {
                    _rootGo.transform.SetParent(target, false);
                    ApplyRootOffset(_rootGo.transform, _handSign);
                }
            }

            public void SetMaterial(Material mat)
            {
                if (_smr == null || mat == null)
                    return;

                if (ReferenceEquals(_sourceMaterial, mat))
                {
                    RefreshMaterial();
                    return;
                }

                _sourceMaterial = mat;
                if (_overlayMaterial != null)
                {
                    UnityEngine.Object.Destroy(_overlayMaterial);
                    _overlayMaterial = null;
                }
                RefreshMaterial();
            }

            private void RefreshMaterial()
            {
                if (_smr == null || _sourceMaterial == null)
                    return;

                // Clone the suit skin material so both gloves render above general WorldSpace UI
                // without mutating the shared FPCharacter_Model material, while staying below the
                // wrist clock canvas in queue 4240/4245 so either hand passes through the watch HUD.
                if (_overlayMaterial == null || _overlayMaterial.renderQueue != VRShaderFixup.GloveOverlayRenderQueue)
                {
                    if (_overlayMaterial != null)
                    {
                        UnityEngine.Object.Destroy(_overlayMaterial);
                    }

                    _overlayMaterial = VRShaderFixup.CreateOverlayWorldMaterialClone(
                        _sourceMaterial,
                        VRShaderFixup.GloveOverlayRenderQueue,
                        disableReceiveShadows: true);

                    if (_overlayMaterial != null)
                    {
                        if (_overlayMaterial.HasProperty(SmoothnessID))
                        {
                            float cur = _overlayMaterial.GetFloat(SmoothnessID);
                            _overlayMaterial.SetFloat(SmoothnessID, Mathf.Min(cur, 0.25f));
                        }
                    }
                }

                _smr.sharedMaterial = _overlayMaterial != null ? _overlayMaterial : _sourceMaterial;
                _smr.sortingLayerID = 0;
                _smr.sortingOrder = _overlayMaterial != null ? VRShaderFixup.GloveOverlaySortingOrder : 0;
            }

            public void SetVisible(bool visible)
            {
                if (_rootGo != null && _rootGo.activeSelf != visible)
                {
                    _rootGo.SetActive(visible);
                }
            }

            public void TryCaptureVanillaGrip()
            {
                if (_capturedVanillaGrip)
                    return;

                // Wait until the game's Animator has actually posed the fingers away from T-pose
                float totalDelta = 0f;
                for (int f = 0; f < _fingers.Length; f++)
                {
                    var chain = _fingers[f];
                    for (int i = 0; i < chain.Length; i++)
                    {
                        var orig = chain[i].OrigBone;
                        if (orig != null)
                        {
                            totalDelta += Quaternion.Angle(chain[i].RestRot, orig.localRotation);
                        }
                    }
                }

                if (totalDelta < 15f)
                    return;

                for (int f = 0; f < _fingers.Length; f++)
                {
                    var chain = _fingers[f];
                    for (int i = 0; i < chain.Length; i++)
                    {
                        ref var p = ref chain[i];
                        if (p.OrigBone != null)
                        {
                            p.VanillaGripRot = p.OrigBone.localRotation;
                        }
                    }
                }

                _capturedVanillaGrip = true;
            }

            public void CopyMirroredVanillaGripFrom(GloveRig source)
            {
                if (_capturedVanillaGrip || !source._capturedVanillaGrip)
                    return;

                int fingerCount = Mathf.Min(_fingers.Length, source._fingers.Length);
                for (int f = 0; f < fingerCount; f++)
                {
                    var srcChain = source._fingers[f];
                    var dstChain = _fingers[f];
                    int phalanxCount = Mathf.Min(srcChain.Length, dstChain.Length);

                    Quaternion srcParentRest = source._alignRot;
                    Quaternion srcParentGrip = source._alignRot;
                    Quaternion dstParentRest = _alignRot;
                    Quaternion dstParentGrip = _alignRot;

                    for (int i = 0; i < phalanxCount; i++)
                    {
                        ref readonly var s = ref srcChain[i];
                        ref var d = ref dstChain[i];

                        Quaternion srcRestInRoot = srcParentRest * s.RestRot;
                        Quaternion srcGripInRoot = srcParentGrip * s.VanillaGripRot;
                        Quaternion srcDeltaInRoot = srcGripInRoot * Quaternion.Inverse(srcRestInRoot);

                        // Exact YZ-plane mirror (x -> -x) in alignedRoot space; independent of bone local-axis conventions
                        Quaternion dstDeltaInRoot = new Quaternion(
                            srcDeltaInRoot.x,
                            -srcDeltaInRoot.y,
                            -srcDeltaInRoot.z,
                            srcDeltaInRoot.w);

                        Quaternion dstRestInRoot = dstParentRest * d.RestRot;
                        Quaternion dstGripInRoot = dstDeltaInRoot * dstRestInRoot;

                        d.VanillaGripRot = Quaternion.Inverse(dstParentGrip) * dstGripInRoot;

                        srcParentRest = srcRestInRoot;
                        srcParentGrip = srcGripInRoot;
                        dstParentRest = dstRestInRoot;
                        dstParentGrip = dstGripInRoot;
                    }
                }

                _capturedVanillaGrip = true;
            }

            public bool TryGetStraightPointerRay(Transform controllerTransform, out Vector3 origin, out Vector3 forward)
            {
                if (_rootGo == null)
                {
                    origin = default;
                    forward = Vector3.forward;
                    return false;
                }

                Transform root = _rootGo.transform;
                if (root.parent == controllerTransform)
                {
                    origin = root.TransformPoint(_straightTipInRoot);
                    forward = root.TransformDirection(_straightDirInRoot).normalized;
                    return true;
                }

                GetControllerLocalPointerPose(out Vector3 localPos, out Quaternion localRot);
                origin = controllerTransform.TransformPoint(localPos);
                forward = (controllerTransform.rotation * localRot) * Vector3.forward;
                return true;
            }

            public void GetControllerLocalPointerPose(out Vector3 localPos, out Quaternion localRot)
            {
                Transform root = _rootGo.transform;
                localPos = root.localPosition + root.localRotation * Vector3.Scale(root.localScale, _straightTipInRoot);
                Vector3 localDir = (root.localRotation * _straightDirInRoot).normalized;
                Vector3 upRef = Mathf.Abs(localDir.y) > 0.99f ? (root.localRotation * Vector3.up) : Vector3.up;
                localRot = Quaternion.LookRotation(localDir, upRef);
            }

            public void ApplyPose(
                float thumb,
                float index,
                float middle,
                float ring,
                float pinky,
                bool straightenIndex,
                bool useVanillaGrip,
                float trigger,
                float dt)
            {
                float step = 1f - Mathf.Exp(-FingerLerpSpeed * dt);
                _indexStraightBlend = Mathf.Lerp(_indexStraightBlend, straightenIndex ? 1f : 0f, step);
                _vanillaGripBlend = Mathf.Lerp(_vanillaGripBlend, useVanillaGrip ? 1f : 0f, step);

                ApplyFinger(0, thumb, trigger, step);
                ApplyFinger(1, index, trigger, step);
                ApplyFinger(2, middle, trigger, step);
                ApplyFinger(3, ring, trigger, step);
                ApplyFinger(4, pinky, trigger, step);
            }

            private void ApplyFinger(int fingerIdx, float targetCurl, float trigger, float step)
            {
                _curls[fingerIdx] = Mathf.Lerp(_curls[fingerIdx], targetCurl, step);
                float cur = _curls[fingerIdx];
                var chain = _fingers[fingerIdx];

                for (int i = 0; i < chain.Length; i++)
                {
                    ref readonly var p = ref chain[i];
                    Quaternion procRot = p.RestRot * Quaternion.AngleAxis(p.MaxAngle * cur, p.CurlAxis);

                    if (fingerIdx == 1 && _indexStraightBlend > 0.001f)
                    {
                        procRot = _indexStraightBlend >= 0.999f
                            ? p.StraightRot
                            : Quaternion.Slerp(procRot, p.StraightRot, _indexStraightBlend);
                    }

                    if (_vanillaGripBlend > 0.001f)
                    {
                        float indexAngle = IndexVanillaRestOffset[i] + TriggerPressDelta[i] * trigger;
                        Quaternion gripRot = fingerIdx == 1
                            ? p.VanillaGripRot * Quaternion.AngleAxis(indexAngle, p.CurlAxis)
                            : p.VanillaGripRot;

                        p.Bone.localRotation = _vanillaGripBlend >= 0.999f
                            ? gripRot
                            : Quaternion.Slerp(procRot, gripRot, _vanillaGripBlend);
                    }
                    else
                    {
                        p.Bone.localRotation = procRot;
                    }
                }
            }

            public void Destroy()
            {
                DestroyOverlayMaterial();
                if (_rootGo != null)
                {
                    UnityEngine.Object.Destroy(_rootGo);
                }
            }

            private void DestroyOverlayMaterial()
            {
                if (_overlayMaterial != null)
                {
                    UnityEngine.Object.Destroy(_overlayMaterial);
                }
                _overlayMaterial = null;
                _sourceMaterial = null;
            }
        }
    }
}