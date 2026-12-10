#if DEBUG
using System;
using System.Globalization;
using System.Text;
using BepInEx.Logging;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Diagnostics
{
    /// <summary>
    /// Interactive in-VR 6DOF offset calibrator (DEBUG builds only).
    /// Toggle via F8 or (Both Grips + Y). Supports Freeze-and-Snap (helper Trigger),
    /// direct 6DOF grab (helper Grip), thumbstick fine-tuning, and clipboard C# export (A).
    /// </summary>
    [DefaultExecutionOrder(500)]
    public class VROffsetCalibrator : MonoBehaviour
    {
        private enum TargetKind
        {
            Gloves = 0,
            Multitool = 1,
            WristWatch = 2,
            Laser = 3
        }

        private sealed class TargetState
        {
            public bool Initialized;
            public Vector3 InitPos;
            public Quaternion InitRot = Quaternion.identity;
            public float InitScale = 1f;
            public Vector3 LocalPos;
            public Quaternion LocalRot = Quaternion.identity;
            public float Scale = 1f;
        }

        private const float StickDeadzone = 0.15f;
        private const float PosNudgeSpeed = 0.10f; // m/s
        private const float RotNudgeSpeed = 45f;   // deg/s
        private const float ScaleNudgeSpeed = 0.40f; // units/s

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VROffsetCalibrator? _instance;

        public static bool IsActive => _instance != null && _instance._active;
        public static bool HasSessionOverrides => _instance != null && _instance._hasSessionOverrides;

        /// <summary>
        /// Drops the in-memory calibration overrides so the offsets from the config file apply again.
        /// Used by the "Reset Calibration Offsets" button in the VR options tab.
        /// </summary>
        public static void ClearSessionOverrides()
        {
            if (_instance == null)
                return;

            if (_instance._active)
            {
                _instance.SetActive(false);
            }

            _instance._hasSessionOverrides = false;
            for (int i = 0; i < _instance._states.Length; i++)
            {
                _instance._states[i].Initialized = false;
            }

            _log?.LogInfo("[VROffsetCalibrator] Session overrides cleared.");
        }

        public static bool ForceShowControllers => _instance != null && _instance._active && _instance._showControllers;
        public static bool ShowMultitool => !IsActive || _instance!._selected == TargetKind.Multitool;
        public static bool ShowWristWatch => !IsActive || _instance!._selected == TargetKind.WristWatch;
        public static float CalibratedMultitoolScale =>
            _instance != null && _instance._states[(int)TargetKind.Multitool].Initialized
                ? _instance._states[(int)TargetKind.Multitool].Scale
                : (VRConfig.MultitoolScale != null ? VRConfig.MultitoolScale.Value : 0.8f);

        public static bool TryGetGlovesOverride(float handSign, out Vector3 localPos, out Quaternion localRot, out float scale)
        {
            if (_instance != null && _instance._hasSessionOverrides && _instance._states[(int)TargetKind.Gloves].Initialized)
            {
                var st = _instance._states[(int)TargetKind.Gloves];
                if (handSign >= 0f)
                {
                    localPos = st.LocalPos;
                    localRot = st.LocalRot;
                }
                else
                {
                    Vector3 e = NormalizeEuler(st.LocalRot.eulerAngles);
                    localPos = new Vector3(-st.LocalPos.x, st.LocalPos.y, st.LocalPos.z);
                    localRot = Quaternion.Euler(e.x, -e.y, -e.z);
                }
                scale = st.Scale;
                return true;
            }
            localPos = default;
            localRot = Quaternion.identity;
            scale = 1f;
            return false;
        }

        public static bool TryGetMultitoolOverride(out Vector3 localPos, out Quaternion localRot, out float scale)
        {
            if (_instance != null && _instance._hasSessionOverrides && _instance._states[(int)TargetKind.Multitool].Initialized)
            {
                var st = _instance._states[(int)TargetKind.Multitool];
                localPos = st.LocalPos;
                localRot = st.LocalRot;
                scale = st.Scale;
                return true;
            }
            localPos = default;
            localRot = Quaternion.identity;
            scale = 1f;
            return false;
        }

        public static bool TryGetWatchOverride(out Vector3 localPos, out Quaternion localRot, out float scale)
        {
            if (_instance != null && _instance._hasSessionOverrides && _instance._states[(int)TargetKind.WristWatch].Initialized)
            {
                var st = _instance._states[(int)TargetKind.WristWatch];
                localPos = st.LocalPos;
                localRot = st.LocalRot;
                scale = st.Scale;
                return true;
            }
            localPos = default;
            localRot = Quaternion.identity;
            scale = 1f;
            return false;
        }

        /// <summary>
        /// Returns calibrated world ray for UI laser or Teleport arc, mirrored automatically for left/right hand.
        /// handSign: -1f for LeftHand, +1f for RightHand.
        /// </summary>
        public static bool TryGetLaserWorldRay(Transform controllerTransform, float handSign, out Vector3 origin, out Vector3 forward)
        {
            if (_instance != null &&
                _instance._hasSessionOverrides &&
                controllerTransform != null &&
                _instance._states[(int)TargetKind.Laser].Initialized)
            {
                var st = _instance._states[(int)TargetKind.Laser];
                float calSign = VRControllerManager.DominantHandSign;
                Vector3 pos;
                Quaternion rot;
                if (Mathf.Sign(handSign) == Mathf.Sign(calSign))
                {
                    pos = st.LocalPos;
                    rot = st.LocalRot;
                }
                else
                {
                    Vector3 e = NormalizeEuler(st.LocalRot.eulerAngles);
                    pos = new Vector3(-st.LocalPos.x, st.LocalPos.y, st.LocalPos.z);
                    rot = Quaternion.Euler(e.x, -e.y, -e.z);
                }

                origin = controllerTransform.TransformPoint(pos);
                forward = (controllerTransform.rotation * rot) * Vector3.forward;
                return true;
            }
            origin = default;
            forward = Vector3.forward;
            return false;
        }

        private readonly TargetState[] _states =
        {
            new TargetState(),
            new TargetState(),
            new TargetState(),
            new TargetState()
        };

        private bool _active;
        private bool _hasSessionOverrides;
        private TargetKind _selected = TargetKind.Multitool;
        private bool _isFrozen;
        private Vector3 _frozenWorldPos;
        private Quaternion _frozenWorldRot = Quaternion.identity;

        private bool _isGrabbing;
        private Vector3 _grabLocalPos;
        private Quaternion _grabLocalRot = Quaternion.identity;

        // Edge-trigger button latches
        private bool _showControllers;
        private bool _prevBtnY;
        private bool _prevBtnA;
        private bool _prevBtnB;
        private bool _prevBtnX;
        private bool _prevHelperTrigger;

        // Cached scene targets
        private Transform? _multitoolPivot;
        private Transform? _watchRoot;
        private GameObject? _laserPivotGo;
        private LineRenderer? _laserLine;
        private GameObject? _laserOriginDot;
        private LineRenderer? _watchNormalLine;
        private Material? _debugLineMat;

        // Floating VR HUD panel
        private GameObject? _hudGo;
        private TMP_Text? _hudText;
        private TMP_FontAsset? _appliedFont;
        private string _statusMessage = string.Empty;
        private float _statusExpireTime;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VROffsetCalibrator");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VROffsetCalibrator>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VROffsetCalibrator] Ready (DEBUG). Press F8 or Both Grips + Y in a save to calibrate.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.CleanupVisuals();
                _instance._active = false;
                VRHandGloves.DebugPoseOverride = 0;
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }
        }

        private void InitInternal()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            CleanupVisuals();
            VRHandGloves.DebugPoseOverride = 0;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                SetActive(false);
                _multitoolPivot = null;
                _watchRoot = null;
                _appliedFont = null;
                if (!_hasSessionOverrides)
                {
                    for (int i = 0; i < _states.Length; i++)
                        _states[i].Initialized = false;
                }
            }
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            // Toggle calibrator: F8 or (Both Grips + Y); standalone Y toggles Touch Plus controllers
            bool f8Pressed = Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame;
            bool leftGripHeld = ReadAxis(XRNode.LeftHand, CommonUsages.grip) > 0.7f;
            bool rightGripHeld = ReadAxis(XRNode.RightHand, CommonUsages.grip) > 0.7f;
            bool btnY = ReadBool(XRNode.LeftHand, CommonUsages.secondaryButton);
            bool yPressed = btnY && !_prevBtnY;
            _prevBtnY = btnY;

            bool bothGrips = leftGripHeld && rightGripHeld;
            if (f8Pressed || (yPressed && bothGrips))
            {
                if (VRGameContext.GetActivePlayer() != null)
                {
                    SetActive(!_active);
                }
                return;
            }

            if (!_active)
                return;

            if (yPressed)
            {
                _showControllers = !_showControllers;
                SetStatus($"Touch Plus controllers: {(_showControllers ? "ON" : "OFF")}");
            }

            if (VRGameContext.GetActivePlayer() == null)
            {
                SetActive(false);
                return;
            }

            ResolveTargets();
            UpdatePoseOverride();
            HandleControls();
            ApplyAllActiveTransforms();
            UpdateDebugVisuals();
            UpdateHud();
        }

        private void SetActive(bool enabled)
        {
            if (_active == enabled)
                return;

            _active = enabled;
            _isFrozen = false;
            _isGrabbing = false;

            if (_active)
            {
                _hasSessionOverrides = true;
                ResolveTargets();
                EnsureVisuals();
                SnapshotAllTargets();
                PositionHudInFrontOfHead();
                _hudGo?.SetActive(true);
                SetStatus("Calibration ON — align with Helper Trigger/Grip or sticks");
                _log?.LogInfo("[VROffsetCalibrator] Activated.");
            }
            else
            {
                VRHandGloves.DebugPoseOverride = 0;
                if (_hudGo != null) _hudGo.SetActive(false);
                if (_laserPivotGo != null) _laserPivotGo.SetActive(false);
                if (_watchNormalLine != null) _watchNormalLine.gameObject.SetActive(false);
                if (_multitoolPivot != null)
                {
                    _multitoolPivot.gameObject.SetActive(true);
                    var mSt = _states[(int)TargetKind.Multitool];
                    if (mSt.Initialized)
                    {
                        _multitoolPivot.localPosition = mSt.LocalPos;
                        _multitoolPivot.localRotation = mSt.LocalRot;
                    }
                }
                if (_watchRoot != null)
                {
                    _watchRoot.gameObject.SetActive(true);
                    var wSt = _states[(int)TargetKind.WristWatch];
                    if (wSt.Initialized)
                    {
                        _watchRoot.localPosition = wSt.LocalPos;
                        _watchRoot.localRotation = wSt.LocalRot;
                        _watchRoot.localScale = Vector3.one * wSt.Scale;
                    }
                    var holo = _watchRoot.Find("HologramRoot");
                    if (holo != null) holo.gameObject.SetActive(true);
                }
                ExportOffsetsToLogAndClipboard(showStatus: false);
                _log?.LogInfo("[VROffsetCalibrator] Deactivated (offsets kept live & logged).");
            }
        }

        private void ResolveTargets()
        {
            Transform? dom = VRControllerManager.DominantControllerTransform;
            Transform? off = VRControllerManager.OffhandControllerTransform;

            if (_multitoolPivot == null && dom != null)
                _multitoolPivot = dom.Find("VRMultitoolPivot");

            if (_watchRoot == null && off != null)
                _watchRoot = off.Find("VRWristWatch_Root");

            if (_laserPivotGo != null && dom != null && _laserPivotGo.transform.parent != dom)
            {
                _laserPivotGo.transform.SetParent(dom, false);
            }
        }

        private void SnapshotAllTargets()
        {
            SnapshotOne(TargetKind.Gloves, VRHandGloves.RightGloveRoot);
            SnapshotOne(TargetKind.Multitool, _multitoolPivot);
            SnapshotOne(TargetKind.WristWatch, _watchRoot);

            var laserState = _states[(int)TargetKind.Laser];
            if (!laserState.Initialized)
            {
                float domSign = VRControllerManager.DominantHandSign;
                laserState.Initialized = true;
                laserState.InitPos = new Vector3(
                    domSign * VRHandGloves.LaserLocalPos.x,
                    VRHandGloves.LaserLocalPos.y,
                    VRHandGloves.LaserLocalPos.z);
                laserState.InitRot = Quaternion.Euler(
                    VRHandGloves.LaserLocalEuler.x,
                    domSign * VRHandGloves.LaserLocalEuler.y,
                    domSign * VRHandGloves.LaserLocalEuler.z);
                laserState.InitScale = 1f;
                laserState.LocalPos = laserState.InitPos;
                laserState.LocalRot = laserState.InitRot;
                laserState.Scale = 1f;
            }
        }

        private void SnapshotOne(TargetKind kind, Transform? t)
        {
            var st = _states[(int)kind];
            if (t == null || st.Initialized)
                return;

            st.Initialized = true;
            st.InitPos = t.localPosition;
            st.InitRot = t.localRotation;
            st.LocalPos = t.localPosition;
            st.LocalRot = t.localRotation;
            float initScale = kind == TargetKind.Multitool
                ? (VRConfig.MultitoolScale != null ? VRConfig.MultitoolScale.Value : 0.8f)
                : 1f;
            st.InitScale = initScale;
            st.Scale = initScale;
        }

        private void UpdatePoseOverride()
        {
            VRHandGloves.DebugPoseOverride = _selected switch
            {
                TargetKind.Multitool => 1, // Multitool grip
                TargetKind.Laser => 2,     // Index finger point
                _ => 0                     // Auto
            };
        }

        private void GetHandRoles(
            TargetKind kind,
            out Transform? parentTransform,
            out XRNode targetNode,
            out Transform? helperTransform,
            out XRNode helperNode)
        {
            bool leftDom = VRControllerManager.IsLeftHanded;
            Transform? leftCtrl = leftDom ? VRControllerManager.DominantControllerTransform : VRControllerManager.OffhandControllerTransform;
            Transform? rightCtrl = leftDom ? VRControllerManager.OffhandControllerTransform : VRControllerManager.DominantControllerTransform;

            if (kind == TargetKind.Gloves)
            {
                // Always calibrate physical Right glove directly and mirror to Left
                parentTransform = rightCtrl;
                targetNode = XRNode.RightHand;
                helperTransform = leftCtrl;
                helperNode = XRNode.LeftHand;
            }
            else if (kind == TargetKind.WristWatch)
            {
                parentTransform = VRControllerManager.OffhandControllerTransform;
                targetNode = leftDom ? XRNode.RightHand : XRNode.LeftHand;
                helperTransform = VRControllerManager.DominantControllerTransform;
                helperNode = leftDom ? XRNode.LeftHand : XRNode.RightHand;
            }
            else
            {
                // Multitool & Laser live on Dominant controller
                parentTransform = VRControllerManager.DominantControllerTransform;
                targetNode = leftDom ? XRNode.LeftHand : XRNode.RightHand;
                helperTransform = VRControllerManager.OffhandControllerTransform;
                helperNode = leftDom ? XRNode.RightHand : XRNode.LeftHand;
            }
        }

        private void HandleControls()
        {
            bool btnA = ReadBool(XRNode.RightHand, CommonUsages.primaryButton);
            bool btnB = ReadBool(XRNode.RightHand, CommonUsages.secondaryButton);
            bool btnX = ReadBool(XRNode.LeftHand, CommonUsages.primaryButton);

            bool aPressed = btnA && !_prevBtnA;
            bool bPressed = btnB && !_prevBtnB;
            bool xPressed = btnX && !_prevBtnX;
            _prevBtnA = btnA;
            _prevBtnB = btnB;
            _prevBtnX = btnX;

            if (bPressed)
            {
                _isFrozen = false;
                _isGrabbing = false;
                _selected = (TargetKind)(((int)_selected + 1) % 4);
                SetStatus($"Selected: {_selected}");
            }

            var st = _states[(int)_selected];
            if (xPressed && st.Initialized)
            {
                _isFrozen = false;
                _isGrabbing = false;
                st.LocalPos = st.InitPos;
                st.LocalRot = st.InitRot;
                st.Scale = st.InitScale;
                SetStatus($"Reset {_selected} to initial pose");
            }

            if (aPressed)
            {
                ExportOffsetsToLogAndClipboard(showStatus: true);
            }

            GetHandRoles(_selected, out Transform? parentT, out XRNode targetNode, out Transform? helperT, out XRNode helperNode);
            if (parentT == null || !st.Initialized)
                return;

            // Current world pose of the selected target
            Vector3 worldPos = _isFrozen ? _frozenWorldPos : parentT.TransformPoint(st.LocalPos);
            Quaternion worldRot = _isFrozen ? _frozenWorldRot : parentT.rotation * st.LocalRot;

            // 1. Direct 6DOF Grab with Helper Hand Grip
            bool helperGrip = helperT != null && ReadAxis(helperNode, CommonUsages.grip) > 0.65f;
            if (helperGrip && helperT != null)
            {
                if (!_isGrabbing)
                {
                    _isGrabbing = true;
                    _grabLocalPos = helperT.InverseTransformPoint(worldPos);
                    _grabLocalRot = Quaternion.Inverse(helperT.rotation) * worldRot;
                }

                worldPos = helperT.TransformPoint(_grabLocalPos);
                worldRot = helperT.rotation * _grabLocalRot;

                if (_isFrozen)
                {
                    _frozenWorldPos = worldPos;
                    _frozenWorldRot = worldRot;
                }
                else
                {
                    st.LocalPos = parentT.InverseTransformPoint(worldPos);
                    st.LocalRot = Quaternion.Inverse(parentT.rotation) * worldRot;
                }
            }
            else
            {
                _isGrabbing = false;
            }

            // 2. Freeze in Air <-> Snap to TargetHand with Helper Hand Trigger
            bool helperTrig = ReadAxis(helperNode, CommonUsages.trigger) > 0.65f;
            bool helperTrigPressed = helperTrig && !_prevHelperTrigger;
            _prevHelperTrigger = helperTrig;

            if (helperTrigPressed && !_isGrabbing)
            {
                if (!_isFrozen)
                {
                    _isFrozen = true;
                    _frozenWorldPos = worldPos;
                    _frozenWorldRot = worldRot;
                    SetStatus($"{_selected} FROZEN — align your hand, then click Helper Trigger to SNAP");
                }
                else
                {
                    st.LocalPos = parentT.InverseTransformPoint(_frozenWorldPos);
                    st.LocalRot = Quaternion.Inverse(parentT.rotation) * _frozenWorldRot;
                    _isFrozen = false;
                    SetStatus($"{_selected} SNAPPED to hand!");
                }
            }

            // 3. Thumbstick fine-tuning (Left Stick = Move, Right Stick = Rotate; hold Target Grip for Y / Roll)
            if (!_isGrabbing)
            {
                Vector2 ls = ApplyDeadzone(ReadAxis2D(XRNode.LeftHand, CommonUsages.primary2DAxis));
                Vector2 rs = ApplyDeadzone(ReadAxis2D(XRNode.RightHand, CommonUsages.primary2DAxis));
                bool altMode = ReadAxis(targetNode, CommonUsages.grip) > 0.55f;
                float dt = Time.unscaledDeltaTime;

                if (ls.sqrMagnitude > 0f)
                {
                    Vector3 deltaPos = altMode
                        ? new Vector3(ls.x, ls.y, 0f) * (PosNudgeSpeed * dt)
                        : new Vector3(ls.x, 0f, ls.y) * (PosNudgeSpeed * dt);

                    if (_isFrozen)
                        _frozenWorldPos += parentT.TransformVector(deltaPos);
                    else
                        st.LocalPos += deltaPos;
                }

                if (rs.sqrMagnitude > 0f)
                {
                    if (altMode && Mathf.Abs(rs.y) > Mathf.Abs(rs.x))
                    {
                        st.Scale = Mathf.Clamp(st.Scale + rs.y * ScaleNudgeSpeed * dt, 0.25f, 2.0f);
                    }
                    else
                    {
                        Vector3 deltaEuler = altMode
                            ? new Vector3(0f, 0f, -rs.x) * (RotNudgeSpeed * dt)
                            : new Vector3(-rs.y, rs.x, 0f) * (RotNudgeSpeed * dt);
                        Quaternion dq = Quaternion.Euler(deltaEuler);

                        if (_isFrozen)
                            _frozenWorldRot = _frozenWorldRot * dq;
                        else
                            st.LocalRot = st.LocalRot * dq;
                    }
                }
            }
        }

        private void ApplyAllActiveTransforms()
        {
            // 1. Gloves (Right calibrated directly, Left mirrored symmetrically)
            var gSt = _states[(int)TargetKind.Gloves];
            if (gSt.Initialized)
            {
                var rightGlove = VRHandGloves.RightGloveRoot;
                var leftGlove = VRHandGloves.LeftGloveRoot;
                if (rightGlove != null)
                {
                    if (_selected == TargetKind.Gloves && _isFrozen)
                    {
                        rightGlove.position = _frozenWorldPos;
                        rightGlove.rotation = _frozenWorldRot;
                    }
                    else
                    {
                        rightGlove.localPosition = gSt.LocalPos;
                        rightGlove.localRotation = gSt.LocalRot;
                    }
                    rightGlove.localScale = Vector3.one * gSt.Scale;
                }

                if (leftGlove != null)
                {
                    Vector3 e = NormalizeEuler(gSt.LocalRot.eulerAngles);
                    leftGlove.localPosition = new Vector3(-gSt.LocalPos.x, gSt.LocalPos.y, gSt.LocalPos.z);
                    leftGlove.localRotation = Quaternion.Euler(e.x, -e.y, -e.z);
                    leftGlove.localScale = Vector3.one * gSt.Scale;
                }
            }

            // 2. Multitool (shown ONLY while calibrating Multitool)
            if (_multitoolPivot != null)
            {
                bool showMt = _selected == TargetKind.Multitool;
                if (_multitoolPivot.gameObject.activeSelf != showMt)
                    _multitoolPivot.gameObject.SetActive(showMt);

                var mSt = _states[(int)TargetKind.Multitool];
                if (showMt && mSt.Initialized)
                {
                    if (_isFrozen)
                    {
                        _multitoolPivot.position = _frozenWorldPos;
                        _multitoolPivot.rotation = _frozenWorldRot;
                    }
                    else
                    {
                        _multitoolPivot.localPosition = mSt.LocalPos;
                        _multitoolPivot.localRotation = mSt.LocalRot;
                    }

                    for (int i = 0; i < _multitoolPivot.childCount; i++)
                    {
                        var child = _multitoolPivot.GetChild(i);
                        if (child.name == "VRMultitool_AimOrigin")
                        {
                            child.localPosition = new Vector3(0f, 0.02f, 0.18f) * mSt.Scale;
                        }
                        else
                        {
                            child.localScale = Vector3.one * mSt.Scale;
                        }
                    }
                }
            }

            // 3. Wrist Watch (shown ONLY while calibrating WristWatch; hologram stays hidden)
            if (_watchRoot != null)
            {
                bool showWatch = _selected == TargetKind.WristWatch;
                if (_watchRoot.gameObject.activeSelf != showWatch)
                    _watchRoot.gameObject.SetActive(showWatch);

                var holo = _watchRoot.Find("HologramRoot");
                if (holo != null && holo.gameObject.activeSelf)
                    holo.gameObject.SetActive(false);

                var wSt = _states[(int)TargetKind.WristWatch];
                if (showWatch && wSt.Initialized)
                {
                    if (_isFrozen)
                    {
                        _watchRoot.position = _frozenWorldPos;
                        _watchRoot.rotation = _frozenWorldRot;
                    }
                    else
                    {
                        _watchRoot.localPosition = wSt.LocalPos;
                        _watchRoot.localRotation = wSt.LocalRot;
                    }
                    _watchRoot.localScale = Vector3.one * wSt.Scale;
                }
            }

            // 4. Debug Laser
            var lSt = _states[(int)TargetKind.Laser];
            if (lSt.Initialized && _laserPivotGo != null)
            {
                if (_selected == TargetKind.Laser && _isFrozen)
                {
                    _laserPivotGo.transform.position = _frozenWorldPos;
                    _laserPivotGo.transform.rotation = _frozenWorldRot;
                }
                else
                {
                    _laserPivotGo.transform.localPosition = lSt.LocalPos;
                    _laserPivotGo.transform.localRotation = lSt.LocalRot;
                }
            }
        }

        private void UpdateDebugVisuals()
        {
            // Laser preview ray
            bool showLaser = _selected == TargetKind.Laser;
            if (_laserPivotGo != null)
            {
                if (_laserPivotGo.activeSelf != showLaser)
                    _laserPivotGo.SetActive(showLaser);

                if (showLaser && _laserLine != null)
                {
                    Vector3 start = _laserPivotGo.transform.position;
                    Vector3 end = start + _laserPivotGo.transform.forward * 1.5f;
                    _laserLine.SetPosition(0, start);
                    _laserLine.SetPosition(1, end);
                }
            }

            // Green normal ray sticking out of Watch EmitterBezel (+Y of VRWristWatch_Root)
            bool showWatchRay = _selected == TargetKind.WristWatch && _watchRoot != null;
            if (_watchNormalLine != null)
            {
                if (_watchNormalLine.gameObject.activeSelf != showWatchRay)
                    _watchNormalLine.gameObject.SetActive(showWatchRay);

                if (showWatchRay && _watchRoot != null)
                {
                    Vector3 start = _watchRoot.TransformPoint(new Vector3(0f, 0.028f, 0f));
                    Vector3 end = start + _watchRoot.up * 0.22f;
                    _watchNormalLine.SetPosition(0, start);
                    _watchNormalLine.SetPosition(1, end);
                }
            }
        }

        private void ExportOffsetsToLogAndClipboard(bool showStatus)
        {
            var sb = new StringBuilder(512);
            sb.AppendLine($"=== VR OFFSET CALIBRATION (LeftHanded={VRControllerManager.IsLeftHanded}) ===");
            AppendTarget(sb, "Gloves (RightHand local)", _states[(int)TargetKind.Gloves]);
            AppendTarget(sb, "Multitool (Dominant local)", _states[(int)TargetKind.Multitool]);
            AppendTarget(sb, "WristWatch (Offhand local)", _states[(int)TargetKind.WristWatch]);
            AppendTarget(sb, "Laser (Dominant local)", _states[(int)TargetKind.Laser]);
            sb.AppendLine("============================================================");

            string dump = sb.ToString();
            _log?.LogInfo("\n" + dump);
            TryCopyToClipboard(dump);

            if (showStatus)
            {
                SetStatus("COPIED TO CLIPBOARD & LOGGED!");
            }
        }

        private static void TryCopyToClipboard(string text)
        {
            try
            {
                var guiUtilType = Type.GetType("UnityEngine.GUIUtility, UnityEngine.IMGUIModule")
                                  ?? Type.GetType("UnityEngine.GUIUtility, UnityEngine.CoreModule");
                var prop = guiUtilType?.GetProperty("systemCopyBuffer", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                prop?.SetValue(null, text);
            }
            catch
            {
                // Best-effort clipboard copy in DEBUG builds
            }
        }

        private static void AppendTarget(StringBuilder sb, string label, TargetState st)
        {
            if (!st.Initialized)
            {
                sb.AppendLine($"{label}: <not found>");
                return;
            }

            Vector3 p = st.LocalPos;
            Vector3 e = NormalizeEuler(st.LocalRot.eulerAngles);
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "{0}: Pos=({1:F4}f, {2:F4}f, {3:F4}f) | Euler=({4:F2}f, {5:F2}f, {6:F2}f) | Scale={7:F3}f",
                label, p.x, p.y, p.z, e.x, e.y, e.z, st.Scale));
        }

        private static Vector3 NormalizeEuler(Vector3 e)
        {
            return new Vector3(WrapAngle(e.x), WrapAngle(e.y), WrapAngle(e.z));
        }

        private static float WrapAngle(float a)
        {
            a %= 360f;
            if (a > 180f) a -= 360f;
            if (a < -180f) a += 360f;
            return a;
        }

        // =====================================================================
        // VISUALS & FLOATING VR HUD
        // =====================================================================

        private void EnsureVisuals()
        {
            if (_debugLineMat == null)
            {
                Shader? sh = VRShaderFixup.FindShader("Sprites/Default", "UI/Default");
                if (sh != null)
                {
                    _debugLineMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                }
            }

            if (_laserPivotGo == null)
            {
                _laserPivotGo = new GameObject("VRDebug_LaserPivot");
                DontDestroyOnLoad(_laserPivotGo);
                Transform? dom = VRControllerManager.DominantControllerTransform;
                if (dom != null) _laserPivotGo.transform.SetParent(dom, false);

                _laserLine = _laserPivotGo.AddComponent<LineRenderer>();
                _laserLine.useWorldSpace = true;
                _laserLine.positionCount = 2;
                _laserLine.startWidth = 0.004f;
                _laserLine.endWidth = 0.002f;
                _laserLine.shadowCastingMode = ShadowCastingMode.Off;
                _laserLine.receiveShadows = false;
                _laserLine.startColor = new Color(0.2f, 0.9f, 1f, 1f);
                _laserLine.endColor = new Color(0.2f, 0.9f, 1f, 0.25f);
                if (_debugLineMat != null) _laserLine.material = _debugLineMat;

                _laserOriginDot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                _laserOriginDot.name = "LaserOriginDot";
                Destroy(_laserOriginDot.GetComponent<Collider>());
                _laserOriginDot.transform.SetParent(_laserPivotGo.transform, false);
                _laserOriginDot.transform.localScale = Vector3.one * 0.012f;
                var dotRend = _laserOriginDot.GetComponent<Renderer>();
                if (dotRend != null && _debugLineMat != null)
                {
                    var dotMat = new Material(_debugLineMat) { color = Color.red, hideFlags = HideFlags.HideAndDontSave };
                    dotRend.sharedMaterial = dotMat;
                    dotRend.shadowCastingMode = ShadowCastingMode.Off;
                }

                _laserPivotGo.SetActive(false);
            }

            if (_watchNormalLine == null)
            {
                var rayGo = new GameObject("VRDebug_WatchNormalRay");
                DontDestroyOnLoad(rayGo);
                _watchNormalLine = rayGo.AddComponent<LineRenderer>();
                _watchNormalLine.useWorldSpace = true;
                _watchNormalLine.positionCount = 2;
                _watchNormalLine.startWidth = 0.006f;
                _watchNormalLine.endWidth = 0.001f;
                _watchNormalLine.shadowCastingMode = ShadowCastingMode.Off;
                _watchNormalLine.receiveShadows = false;
                _watchNormalLine.startColor = new Color(0.2f, 1f, 0.35f, 1f);
                _watchNormalLine.endColor = new Color(0.2f, 1f, 0.35f, 0.3f);
                if (_debugLineMat != null) _watchNormalLine.material = _debugLineMat;
                rayGo.SetActive(false);
            }

            if (_hudGo == null)
            {
                _hudGo = new GameObject("VROffsetCalibrator_HUD", typeof(RectTransform), typeof(Canvas));
                DontDestroyOnLoad(_hudGo);

                var canvas = _hudGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                var rt = _hudGo.GetComponent<RectTransform>();
                rt.sizeDelta = new Vector2(780f, 340f);
                _hudGo.transform.localScale = Vector3.one * 0.001f;

                var bgGo = new GameObject("Bg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                bgGo.transform.SetParent(_hudGo.transform, false);
                var bgRt = bgGo.GetComponent<RectTransform>();
                bgRt.anchorMin = Vector2.zero;
                bgRt.anchorMax = Vector2.one;
                bgRt.offsetMin = Vector2.zero;
                bgRt.offsetMax = Vector2.zero;
                var bgImg = bgGo.GetComponent<Image>();
                bgImg.color = new Color(0.03f, 0.07f, 0.12f, 0.90f);
                bgImg.raycastTarget = false;

                var txtGo = new GameObject("Info", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                txtGo.transform.SetParent(_hudGo.transform, false);
                var txtRt = txtGo.GetComponent<RectTransform>();
                txtRt.anchorMin = Vector2.zero;
                txtRt.anchorMax = Vector2.one;
                txtRt.offsetMin = new Vector2(24f, 18f);
                txtRt.offsetMax = new Vector2(-24f, -18f);

                _hudText = txtGo.GetComponent<TextMeshProUGUI>();
                _hudText.fontSize = 23f;
                _hudText.alignment = TextAlignmentOptions.TopLeft;
                _hudText.color = new Color(0.92f, 0.98f, 1f, 1f);
                _hudText.richText = false;
                _hudText.raycastTarget = false;
                _hudText.textWrappingMode = TextWrappingModes.Normal;

                _hudGo.SetActive(false);
            }
        }

        private void PositionHudInFrontOfHead()
        {
            if (_hudGo == null)
                return;

            var cam = VRGameContext.GetActiveCamera();
            if (cam == null)
                return;

            Vector3 fwd = cam.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();

            _hudGo.transform.position = cam.transform.position + fwd * 1.15f + Vector3.up * 0.15f;
            _hudGo.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        }

        private void UpdateHud()
        {
            if (_hudText == null)
                return;

            TryApplyFont();

            var st = _states[(int)_selected];
            Vector3 p = st.LocalPos;
            Vector3 e = NormalizeEuler(st.LocalRot.eulerAngles);
            string stateTag = _isGrabbing ? "[GRABBING]" : (_isFrozen ? "[FROZEN IN AIR]" : "[ATTACHED]");
            string helperName = _selected == TargetKind.WristWatch
                ? (VRControllerManager.IsLeftHanded ? "LEFT" : "RIGHT")
                : (VRControllerManager.IsLeftHanded && _selected != TargetKind.Gloves ? "RIGHT" : "LEFT");

            string statusLine = Time.unscaledTime < _statusExpireTime ? $"\n>> {_statusMessage}" : string.Empty;

            _hudText.text =
                $"VR OFFSET CALIBRATOR   |   Target: {_selected}   {stateTag}\n" +
                $"Pos:   ({p.x:F4}, {p.y:F4}, {p.z:F4})\n" +
                $"Euler: ({e.x:F1}, {e.y:F1}, {e.z:F1})\n" +
                $"Scale: {st.Scale:F3}\n\n" +
                $"[B] Next Target   |   [Y] Controllers: {(_showControllers ? "ON" : "OFF")}   |   [A] Copy + Log   |   [X] Reset\n" +
                $"[F8 / Both Grips + Y] Exit\n" +
                $"[{helperName} Trigger] Freeze in air / Snap to hand\n" +
                $"[{helperName} Grip] Direct 6DOF Grab & Move\n" +
                $"[L-Stick] Move X/Z (+Target Grip = Y)   |   [R-Stick] Rotate (+Target Grip: L/R=Roll, U/D=Scale)" +
                statusLine;
        }

        private void TryApplyFont()
        {
            if (_hudText == null || _appliedFont != null)
                return;

            TMP_FontAsset? font = TMP_Settings.defaultFontAsset;
            if (font == null)
            {
                var hud = Managers.GetManager<BaseHudHandler>();
                if (hud != null && hud.textPositionDecoration != null)
                    font = hud.textPositionDecoration.font;
            }

            if (font != null)
            {
                _appliedFont = font;
                _hudText.font = font;
                if (font.material != null) _hudText.fontSharedMaterial = font.material;
            }
        }

        private void SetStatus(string msg)
        {
            _statusMessage = msg;
            _statusExpireTime = Time.unscaledTime + 3.5f;
        }

        private void CleanupVisuals()
        {
            if (_hudGo != null) { Destroy(_hudGo); _hudGo = null; }
            if (_laserPivotGo != null) { Destroy(_laserPivotGo); _laserPivotGo = null; }
            if (_watchNormalLine != null) { Destroy(_watchNormalLine.gameObject); _watchNormalLine = null; }
            if (_debugLineMat != null) { Destroy(_debugLineMat); _debugLineMat = null; }
            _hudText = null;
            _laserLine = null;
            _laserOriginDot = null;
        }

        private static float ReadAxis(XRNode node, InputFeatureUsage<float> usage)
        {
            var dev = InputDevices.GetDeviceAtXRNode(node);
            return dev.isValid && dev.TryGetFeatureValue(usage, out float val) ? val : 0f;
        }

        private static Vector2 ReadAxis2D(XRNode node, InputFeatureUsage<Vector2> usage)
        {
            var dev = InputDevices.GetDeviceAtXRNode(node);
            return dev.isValid && dev.TryGetFeatureValue(usage, out Vector2 val) ? val : Vector2.zero;
        }

        private static bool ReadBool(XRNode node, InputFeatureUsage<bool> usage)
        {
            var dev = InputDevices.GetDeviceAtXRNode(node);
            return dev.isValid && dev.TryGetFeatureValue(usage, out bool val) && val;
        }

        private static Vector2 ApplyDeadzone(Vector2 v)
        {
            return v.magnitude < StickDeadzone ? Vector2.zero : v;
        }
    }
}
#endif
