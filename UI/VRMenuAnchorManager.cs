using System;
using BepInEx.Logging;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Owns the unified horizon-locked VR menu anchors:
    /// 1) Main Menu Stand Anchor: waits for stable HMD pose on Intro load, locks once,
    ///    persists across submenu changes, moves only on explicit recenter or the
    ///    lazy 95-degree+ "Bring Menu Here" action.
    /// 2) Gameplay Session Anchor: locks once when the first pause/UI window opens,
    ///    holds steady across Esc -> Options -> VR -> Back transitions (and moves with
    ///    the Nomad Rover rig when driving), and resets only once all menus close.
    /// </summary>
    public static class VRMenuAnchorManager
    {
        private const float IntroFallbackWaitSeconds = 2.5f;
        private const float OffAngleShowDegrees = 95f;
        private const float OffAngleHideDegrees = 72f;
        private const float OffAngleHoldSeconds = 0.45f;

        private const float PromptWidth = 380f;
        private const float PromptHeight = 112f;
        private const float PromptScale = 0.00085f;
        private const int PromptSortingOrder = 4038;
        private const int PromptPanelRenderQueue = 4037;
        private const int PromptFontRenderQueue = 4039;

        private static ManualLogSource? _log;
        private static bool _initialized;

        // --- Main Menu Stand Anchor ---
        private static bool _hasStandAnchor;
        private static float _introWaitElapsed;
        private static Vector3 _standOrigin;
        private static Vector3 _standForward = Vector3.forward;
        private static Quaternion _standRotation = Quaternion.identity;

        // --- Gameplay Session Anchor ---
        private static bool _hasSessionAnchor;
        private static Vector3 _sessionOrigin;
        private static Vector3 _sessionForward = Vector3.forward;
        private static Quaternion _sessionRotation = Quaternion.identity;
        private static Transform? _sessionAttachedRig;
        private static Vector3 _sessionRigLocalOrigin;
        private static Vector3 _sessionRigLocalForward = Vector3.forward;

        // --- Gameplay HUD / Hint Horizon Anchor ---
        private const float HudHeadDeadzoneDegrees = 72f;
        private const float HudOutOfDeadzoneHoldSeconds = 0.45f;
        private static bool _hasHudAnchor;
        private static bool _wasGameplayMenuOpen;
        private static Vector3 _hudOrigin;
        private static Vector3 _hudForward = Vector3.forward;
        private static Quaternion _hudRotation = Quaternion.identity;
        private static float _lastHudBodyYaw;
        private static Transform? _lastHudBodyRef;
        private static bool _hasHudBodyYaw;
        private static float _hudOutOfDeadzoneTimer;

        // --- Lazy Off-Angle Prompt ("BRING MENU HERE") ---
        private static GameObject? _promptGo;
        private static Canvas? _promptCanvas;
        private static RectTransform? _promptRectTransform;
        private static GraphicRaycaster? _promptRaycaster;
        private static Material? _promptPanelMaterial;
        private static Material? _promptFontMaterial;
        private static TMP_FontAsset? _promptAppliedFont;
        private static float _offAngleTimer;
        private static bool _promptVisible;
        private static Vector3 _promptSmoothedPos;
        private static Vector3 _promptSmoothedFwd = Vector3.forward;
        private static bool _promptHasPose;

        public static bool HasStandAnchor => _hasStandAnchor;
        public static bool HasSessionAnchor => _hasSessionAnchor;
        public static Canvas? ActivePromptCanvas => _promptVisible ? _promptCanvas : null;
        public static RectTransform? ActivePromptRectTransform => _promptVisible ? _promptRectTransform : null;
        public static GraphicRaycaster? ActivePromptRaycaster => _promptVisible ? _promptRaycaster : null;

        /// <summary>
        /// Invoked whenever the Main Menu stand anchor locks or moves (explicit recenter
        /// or "Bring Menu Here"), so the 360 deck/console pedestal and side wings stay aligned.
        /// </summary>
        public static event Action? OnStandAnchorChanged;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            _initialized = true;
            ResetAllState();
        }

        public static void Shutdown()
        {
            _initialized = false;
            ResetAllState();

            if (_promptGo != null)
            {
                UnityEngine.Object.Destroy(_promptGo);
                _promptGo = null;
            }
            _promptCanvas = null;
            _promptRectTransform = null;
            _promptRaycaster = null;
            _promptAppliedFont = null;
            VRUiOverlayPrimitives.DestroyMaterial(ref _promptPanelMaterial);
            VRUiOverlayPrimitives.DestroyMaterial(ref _promptFontMaterial);
            OnStandAnchorChanged = null;
        }

        public static void OnSceneLoaded()
        {
            ResetAllState();
            _promptAppliedFont = null;
            VRUiOverlayPrimitives.DestroyMaterial(ref _promptFontMaterial);
        }

        private static void ResetAllState()
        {
            _hasStandAnchor = false;
            _introWaitElapsed = 0f;
            _standOrigin = Vector3.zero;
            _standForward = Vector3.forward;
            _standRotation = Quaternion.identity;

            ClearSessionAnchor();
            ClearHudAnchor();
            HidePrompt();
        }

        private static void ClearSessionAnchor()
        {
            _hasSessionAnchor = false;
            _sessionOrigin = Vector3.zero;
            _sessionForward = Vector3.forward;
            _sessionRotation = Quaternion.identity;
            _sessionAttachedRig = null;
        }

        private static void ClearHudAnchor()
        {
            _hasHudAnchor = false;
            _wasGameplayMenuOpen = false;
            _hudOrigin = Vector3.zero;
            _hudForward = Vector3.forward;
            _hudRotation = Quaternion.identity;
            _lastHudBodyYaw = 0f;
            _lastHudBodyRef = null;
            _hasHudBodyYaw = false;
            _hudOutOfDeadzoneTimer = 0f;
        }

        public static void Tick()
        {
            if (!_initialized || VRManager.IsShuttingDown || VRManager.IsQuitting)
                return;

            Camera? cam = VRGameContext.GetActiveCamera();

            if (VRUIManager.IsIntroScene)
            {
                if (_hasSessionAnchor)
                {
                    ClearSessionAnchor();
                }

                if (!_hasStandAnchor)
                {
                    if (cam != null &&
                        VRCameraController.ActiveRig != null &&
                        !VRCanvasHandler.IsVideoPlaying &&
                        !VRCameraController.IsWaitingForMenuRigStability)
                    {
                        _introWaitElapsed += Time.unscaledDeltaTime;
                        if (VRHeadTracker.IsAnyPoseStable || _introWaitElapsed >= IntroFallbackWaitSeconds)
                        {
                            CaptureStandAnchor(cam, VRHeadTracker.IsAnyPoseStable ? "stable HMD tracking" : "stability fallback timeout");
                        }
                    }
                }
            }
            else
            {
                if (_hasStandAnchor)
                {
                    _hasStandAnchor = false;
                }

                bool anyOpen = VRGameContext.IsAnyWindowOrMenuOpen();
                if (anyOpen)
                {
                    _wasGameplayMenuOpen = true;
                    if (!_hasSessionAnchor && cam != null)
                    {
                        CaptureSessionAnchor(cam);
                    }
                    else if (_sessionAttachedRig != null)
                    {
                        if (!VRVehicleController.IsDriving)
                        {
                            _sessionAttachedRig = null;
                        }
                        else
                        {
                            UpdateRigAnchoredSession(_sessionAttachedRig);
                        }
                    }
                }
                else
                {
                    if (_hasSessionAnchor)
                    {
                        ClearSessionAnchor();
                    }

                    if (cam != null)
                    {
                        UpdateGameplayHudAnchor(cam);
                    }
                }
            }

            UpdateLazyPrompt(cam);
        }

        public static void RecenterGameplayHud()
        {
            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam != null)
            {
                CaptureHudAnchor(cam);
            }
            else
            {
                ClearHudAnchor();
            }
        }

        public static bool TryGetGameplayHudAnchor(
            Camera cam,
            out Vector3 origin,
            out Vector3 forward,
            out Quaternion rotation)
        {
            if (!_hasHudAnchor)
            {
                CaptureHudAnchor(cam);
            }

            origin = _hudOrigin;
            forward = _hudForward;
            rotation = _hudRotation;
            return _hasHudAnchor;
        }

        public static void SyncDrivingHudAnchor(Camera? cam)
        {
            if (cam == null)
                return;

            _hudOrigin = cam.transform.position;
            _hudForward = ComputeHorizonForward(cam);
            _hudRotation = Quaternion.LookRotation(_hudForward, Vector3.up);
            _hasHudAnchor = true;
            _wasGameplayMenuOpen = false;
            _hudOutOfDeadzoneTimer = 0f;
            _hasHudBodyYaw = TryGetGameplayBodyYaw(out _lastHudBodyYaw, out _lastHudBodyRef);
        }

        private static void CaptureHudAnchor(Camera cam)
        {
            _hudOrigin = cam.transform.position;
            _hudForward = ComputeHorizonForward(cam);
            _hudRotation = Quaternion.LookRotation(_hudForward, Vector3.up);
            _hasHudAnchor = true;
            _hudOutOfDeadzoneTimer = 0f;
            _hasHudBodyYaw = TryGetGameplayBodyYaw(out _lastHudBodyYaw, out _lastHudBodyRef);
        }

        private static void UpdateGameplayHudAnchor(Camera cam)
        {
            if (VRVehicleController.IsDriving)
            {
                SyncDrivingHudAnchor(cam);
                return;
            }

            if (!_hasHudAnchor || _wasGameplayMenuOpen)
            {
                _wasGameplayMenuOpen = false;
                CaptureHudAnchor(cam);
                return;
            }

            float dt = Time.unscaledDeltaTime;
            Vector3 camPos = cam.transform.position;
            _hudOrigin.x = camPos.x;
            _hudOrigin.z = camPos.z;
            if (Mathf.Abs(camPos.y - _hudOrigin.y) > 1.2f)
            {
                _hudOrigin.y = camPos.y;
            }
            else
            {
                float yLerp = 1f - Mathf.Exp(-6f * dt);
                _hudOrigin.y = Mathf.Lerp(_hudOrigin.y, camPos.y, yLerp);
            }

            // Sync immediately with artificial body / Rover turns (Snap Turn, Smooth Turn, steering)
            if (TryGetGameplayBodyYaw(out float bodyYaw, out Transform? bodyRef))
            {
                if (_hasHudBodyYaw && _lastHudBodyRef == bodyRef)
                {
                    float deltaYaw = Mathf.DeltaAngle(_lastHudBodyYaw, bodyYaw);
                    if (Mathf.Abs(deltaYaw) > 0.001f)
                    {
                        Vector3 rotated = Quaternion.Euler(0f, deltaYaw, 0f) * _hudForward;
                        rotated.y = 0f;
                        if (rotated.sqrMagnitude > 0.0001f)
                        {
                            _hudForward = rotated.normalized;
                        }
                    }
                }
                _lastHudBodyYaw = bodyYaw;
                _lastHudBodyRef = bodyRef;
                _hasHudBodyYaw = true;
            }
            else
            {
                _hasHudBodyYaw = false;
                _lastHudBodyRef = null;
            }

            // Hold horizon steady across +/- 72 deg physical head glances, pitch, and head roll.
            // Catch up smoothly only when the user genuinely reorients in the room (> 72 deg held).
            Vector3 curHorizonFwd = ComputeHorizonForward(cam);
            float angleDeg = Vector3.Angle(_hudForward, curHorizonFwd);
            if (angleDeg >= HudHeadDeadzoneDegrees)
            {
                _hudOutOfDeadzoneTimer += dt;
                if (_hudOutOfDeadzoneTimer >= HudOutOfDeadzoneHoldSeconds)
                {
                    float speed = VRConfig.HudFollowSpeed != null
                        ? Mathf.Clamp(VRConfig.HudFollowSpeed.Value * 0.45f, 1.5f, 6.0f)
                        : 4.0f;
                    float t = 1f - Mathf.Exp(-speed * dt);
                    Vector3 blended = Vector3.Slerp(_hudForward, curHorizonFwd, t);
                    blended.y = 0f;
                    if (blended.sqrMagnitude > 0.0001f)
                    {
                        _hudForward = blended.normalized;
                    }
                }
            }
            else
            {
                _hudOutOfDeadzoneTimer = 0f;
            }

            _hudRotation = Quaternion.LookRotation(_hudForward, Vector3.up);
        }

        private static bool TryGetGameplayBodyYaw(out float yaw, out Transform? refTransform)
        {
            refTransform = (VRVehicleController.IsDriving || VREmoteController.IsActive)
                ? VRCameraController.ActiveRig
                : VRGameContext.GetActivePlayer()?.transform;

            if (refTransform != null)
            {
                yaw = refTransform.eulerAngles.y;
                return true;
            }

            yaw = 0f;
            return false;
        }

        /// <summary>
        /// Immediately captures (or recaptures) the current anchor for the active scene.
        /// Used on explicit recenter, system tracking origin reset, and "Bring Menu Here".
        /// </summary>
        public static void RecenterActiveAnchor()
        {
            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam == null)
                return;

            HidePrompt();

            if (VRUIManager.IsIntroScene)
            {
                CaptureStandAnchor(cam, "explicit recenter");
            }
            else if (VRGameContext.IsAnyWindowOrMenuOpen())
            {
                CaptureSessionAnchor(cam);
            }
        }

        /// <summary>
        /// Ensures a Main Menu stand anchor exists right away (e.g., if user triggers a UI action
        /// before the automatic stabilization wait elapses).
        /// </summary>
        public static bool EnsureStandAnchor(Camera cam)
        {
            if (!_hasStandAnchor)
            {
                CaptureStandAnchor(cam, "on-demand request");
            }
            return _hasStandAnchor;
        }

        public static bool TryGetStandAnchor(out Vector3 origin, out Vector3 forward, out Quaternion rotation)
        {
            if (!_hasStandAnchor)
            {
                origin = Vector3.zero;
                forward = Vector3.forward;
                rotation = Quaternion.identity;
                return false;
            }

            origin = _standOrigin;
            forward = _standForward;
            rotation = _standRotation;
            return true;
        }

        public static bool TryGetActiveAnchorForCanvas(
            out Vector3 origin,
            out Vector3 forward,
            out Quaternion rotation,
            out Transform? attachedRig)
        {
            if (VRUIManager.IsIntroScene)
            {
                attachedRig = null;
                return TryGetStandAnchor(out origin, out forward, out rotation);
            }

            if (_hasSessionAnchor)
            {
                if (_sessionAttachedRig != null)
                {
                    if (!VRVehicleController.IsDriving)
                    {
                        _sessionAttachedRig = null;
                    }
                    else
                    {
                        UpdateRigAnchoredSession(_sessionAttachedRig);
                    }
                }

                origin = _sessionOrigin;
                forward = _sessionForward;
                rotation = _sessionRotation;
                attachedRig = _sessionAttachedRig;
                return true;
            }

            Camera? cam = VRGameContext.GetActiveCamera();
            if (cam != null && VRGameContext.IsAnyWindowOrMenuOpen())
            {
                CaptureSessionAnchor(cam);
                origin = _sessionOrigin;
                forward = _sessionForward;
                rotation = _sessionRotation;
                attachedRig = _sessionAttachedRig;
                return _hasSessionAnchor;
            }

            origin = Vector3.zero;
            forward = Vector3.forward;
            rotation = Quaternion.identity;
            attachedRig = null;
            return false;
        }

        public static bool TryGetSessionRigLocalAnchor(
            Transform? rig,
            out Vector3 localOrigin,
            out Vector3 localForward)
        {
            if (!VRUIManager.IsIntroScene &&
                _hasSessionAnchor &&
                rig != null &&
                _sessionAttachedRig == rig &&
                VRVehicleController.IsDriving)
            {
                localOrigin = _sessionRigLocalOrigin;
                localForward = _sessionRigLocalForward;
                return true;
            }

            localOrigin = Vector3.zero;
            localForward = Vector3.forward;
            return false;
        }

        public static void SyncRigPose(Transform? rig)
        {
            if (rig == null || !_hasSessionAnchor || _sessionAttachedRig != rig)
                return;

            if (!VRVehicleController.IsDriving)
            {
                _sessionAttachedRig = null;
                return;
            }

            UpdateRigAnchoredSession(rig);
            if (_promptVisible)
            {
                UpdateLazyPrompt(VRGameContext.GetActiveCamera());
            }
        }

        public static Vector3 ComputeHorizonForward(Camera cam)
        {
            Vector3 fwd = cam.transform.forward;
            Vector3 planar = new Vector3(fwd.x, 0f, fwd.z);
            if (planar.sqrMagnitude < 0.04f)
            {
                Vector3 alt = fwd.y >= 0f ? -cam.transform.up : cam.transform.up;
                planar = new Vector3(alt.x, 0f, alt.z);
                if (planar.sqrMagnitude < 0.01f && cam.transform.parent != null)
                {
                    Vector3 parentFwd = cam.transform.parent.forward;
                    planar = new Vector3(parentFwd.x, 0f, parentFwd.z);
                }
                if (planar.sqrMagnitude < 0.01f)
                {
                    planar = Vector3.forward;
                }
            }

            return planar.normalized;
        }

        public static Vector3 ComputeAnchoredPosition(Vector3 origin, Vector3 forward, float distance, float depthPullCloserMeters)
        {
            float clampedDist = Mathf.Max(0.25f, distance - depthPullCloserMeters);
            return origin + forward * clampedDist;
        }

        /// <summary>
        /// Places a static terminal side wing (sideSign = -1 left, +1 right) cleanly
        /// along the stand arc outside the 1920px center menu frame without overlap.
        /// </summary>
        public static void ComputeSideWingTransform(
            Vector3 standOrigin,
            Vector3 standForward,
            float wingCanvasWidth,
            float wingPhysicalScale,
            int sideSign,
            out Vector3 position,
            out Quaternion rotation,
            out float finalScale)
        {
            float dist = Mathf.Max(0.75f, VRConfig.MenuDistance.Value);
            float menuScale = VRConfig.MenuScale.Value;
            float distScale = Mathf.Clamp(dist / 1.85f, 0.72f, 1.25f);
            float userMenuScaleRatio = Mathf.Clamp(menuScale / 0.001f, 0.75f, 1.35f);
            finalScale = wingPhysicalScale * distScale * Mathf.Clamp(userMenuScaleRatio, 0.85f, 1.15f);

            float centerHalfWidth = 0.96f * (menuScale / 0.001f);
            float wingHalfWidth = (wingCanvasWidth * 0.5f) * finalScale;
            float centerHalfAngleDeg = Mathf.Atan2(centerHalfWidth, dist) * Mathf.Rad2Deg;
            float wingHalfAngleDeg = Mathf.Atan2(wingHalfWidth, dist) * Mathf.Rad2Deg;
            float wingYawDeg = Mathf.Clamp(centerHalfAngleDeg + wingHalfAngleDeg + 4.5f, 28f, 60f);

            Vector3 wingDir = Quaternion.Euler(0f, sideSign * wingYawDeg, 0f) * standForward;
            position = standOrigin + wingDir * Mathf.Max(0.55f, dist - 0.03f) - Vector3.up * 0.02f;
            rotation = Quaternion.LookRotation(wingDir, Vector3.up);
        }

        private static void CaptureStandAnchor(Camera cam, string reason)
        {
            _standOrigin = cam.transform.position;
            _standForward = ComputeHorizonForward(cam);
            _standRotation = Quaternion.LookRotation(_standForward, Vector3.up);
            _hasStandAnchor = true;

            _log?.LogInfo($"[VRMenuAnchorManager] Main Menu stand anchor locked ({reason}) at {_standOrigin} fwd={_standForward}");
            OnStandAnchorChanged?.Invoke();
        }

        private static void CaptureSessionAnchor(Camera cam)
        {
            _sessionOrigin = cam.transform.position;
            _sessionForward = ComputeHorizonForward(cam);
            _sessionRotation = Quaternion.LookRotation(_sessionForward, Vector3.up);
            _hasSessionAnchor = true;

            Transform? drivingRig = VRVehicleController.IsDriving ? VRCameraController.ActiveRig : null;
            if (drivingRig != null)
            {
                _sessionAttachedRig = drivingRig;
                _sessionRigLocalOrigin = cam.transform.parent == drivingRig
                    ? cam.transform.localPosition
                    : drivingRig.InverseTransformPoint(_sessionOrigin);
                _sessionRigLocalForward = drivingRig.InverseTransformDirection(_sessionForward);
            }
            else
            {
                _sessionAttachedRig = null;
            }

            _log?.LogInfo($"[VRMenuAnchorManager] Gameplay session anchor locked at {_sessionOrigin} fwd={_sessionForward} (drivingRig={_sessionAttachedRig != null})");
        }

        private static void UpdateRigAnchoredSession(Transform rig)
        {
            _sessionOrigin = rig.TransformPoint(_sessionRigLocalOrigin);

            Vector3 worldFwd = rig.TransformDirection(_sessionRigLocalForward);
            Vector3 planarFwd = new Vector3(worldFwd.x, 0f, worldFwd.z);
            if (planarFwd.sqrMagnitude > 0.0001f)
            {
                _sessionForward = planarFwd.normalized;
            }

            _sessionRotation = Quaternion.LookRotation(_sessionForward, Vector3.up);
        }

        private static void UpdateLazyPrompt(Camera? cam)
        {
            bool hasAnchor = VRUIManager.IsIntroScene ? _hasStandAnchor : _hasSessionAnchor;
            if (cam == null)
            {
                HidePrompt();
                return;
            }

            if (!hasAnchor ||
                VRCanvasHandler.IsVideoPlaying ||
                VRGameVersionWarning.IsOpen ||
                VRUpdateChangelogPopup.IsOpen ||
                VRSetupWizard.IsOpen ||
                VRVirtualKeyboard.IsVisible ||
                VRSaveDeleteModal.IsOpen)
            {
                HidePrompt();
                return;
            }

            Vector3 anchorFwd = VRUIManager.IsIntroScene ? _standForward : _sessionForward;
            Vector3 curHorizonFwd = ComputeHorizonForward(cam);
            float angleDeg = Vector3.Angle(curHorizonFwd, anchorFwd);

            if (_promptVisible)
            {
                if (angleDeg < OffAngleHideDegrees)
                {
                    HidePrompt();
                    return;
                }
            }
            else
            {
                if (angleDeg < OffAngleShowDegrees)
                {
                    _offAngleTimer = 0f;
                    return;
                }

                _offAngleTimer += Time.unscaledDeltaTime;
                if (_offAngleTimer < OffAngleHoldSeconds)
                    return;

                ShowPrompt();
            }

            if (_promptGo == null || _promptCanvas == null)
                return;

            float dist = Mathf.Clamp(VRConfig.MenuDistance.Value - 0.35f, 0.90f, 1.45f);
            Vector3 targetPos = cam.transform.position + curHorizonFwd * dist - Vector3.up * 0.22f;

            if (!_promptHasPose || VRVehicleController.IsDriving)
            {
                _promptSmoothedPos = targetPos;
                _promptSmoothedFwd = curHorizonFwd;
                _promptHasPose = true;
            }
            else
            {
                float t = 1f - Mathf.Exp(-7f * Time.unscaledDeltaTime);
                _promptSmoothedPos = Vector3.Lerp(_promptSmoothedPos, targetPos, t);
                _promptSmoothedFwd = Vector3.Slerp(_promptSmoothedFwd, curHorizonFwd, t).normalized;
            }

            Quaternion yawRot = Quaternion.LookRotation(_promptSmoothedFwd, Vector3.up);
            _promptGo.transform.position = _promptSmoothedPos;
            _promptGo.transform.rotation = yawRot * Quaternion.Euler(10f, 0f, 0f);
            _promptGo.transform.localScale = Vector3.one * PromptScale;

            if (_promptAppliedFont == null)
            {
                VRUiOverlayPrimitives.ApplyGameFont(
                    _promptGo,
                    ref _promptAppliedFont,
                    ref _promptFontMaterial,
                    PromptFontRenderQueue);
            }
        }

        private static void ShowPrompt()
        {
            if (_promptGo == null)
            {
                BuildPromptCanvas();
            }

            if (_promptGo == null)
                return;

            _promptHasPose = false;
            _promptVisible = true;
            _promptGo.SetActive(true);
            VRUiOverlayPrimitives.ApplyGameFont(
                _promptGo,
                ref _promptAppliedFont,
                ref _promptFontMaterial,
                PromptFontRenderQueue);
        }

        private static void HidePrompt()
        {
            _offAngleTimer = 0f;
            _promptVisible = false;
            _promptHasPose = false;
            if (_promptGo != null && _promptGo.activeSelf)
            {
                _promptGo.SetActive(false);
            }
        }

        private static void BuildPromptCanvas()
        {
            VRUiOverlayPrimitives.EnsureSharedSprites();
            _promptPanelMaterial ??= VRUiOverlayPrimitives.CreatePanelMaterial(PromptPanelRenderQueue);

            _promptGo = new GameObject(
                "VRMenuPrompt_Canvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(GraphicRaycaster));
            UnityEngine.Object.DontDestroyOnLoad(_promptGo);
            _promptGo.layer = VRUiOverlayPrimitives.UiLayer;

            _promptCanvas = _promptGo.GetComponent<Canvas>();
            _promptCanvas.renderMode = RenderMode.WorldSpace;
            _promptCanvas.overrideSorting = true;
            _promptCanvas.sortingLayerID = 0;
            _promptCanvas.sortingOrder = PromptSortingOrder;

            _promptRaycaster = _promptGo.GetComponent<GraphicRaycaster>();
            _promptRaycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            _promptRectTransform = _promptGo.GetComponent<RectTransform>();
            _promptRectTransform.pivot = new Vector2(0.5f, 0.5f);
            _promptRectTransform.sizeDelta = new Vector2(PromptWidth, PromptHeight);
            _promptRectTransform.localScale = Vector3.one * PromptScale;

            var bg = VRUiOverlayPrimitives.CreateImage(
                _promptGo.transform,
                "BG",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColBg,
                _promptPanelMaterial,
                raycastTarget: true);
            VRUiOverlayPrimitives.StretchFill(bg.rectTransform);

            var subtitle = VRUiOverlayPrimitives.CreateText(
                _promptGo.transform,
                "Hint",
                "MENU IS BEHIND YOU",
                17f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(subtitle.rectTransform, 14f, 10f, PromptWidth - 28f, 24f);

            var btn = VRUiOverlayPrimitives.CreateButton(
                _promptGo.transform,
                "BringMenuHereBtn",
                "BRING MENU HERE",
                22f,
                OnBringMenuHereClicked,
                _promptPanelMaterial,
                VRUiOverlayPrimitives.ColBtnSelected,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)btn.transform, 18f, 40f, PromptWidth - 36f, 56f);

            _promptGo.SetActive(false);
        }

        private static void OnBringMenuHereClicked()
        {
            _log?.LogInfo("[VRMenuAnchorManager] Lazy off-angle prompt clicked: bringing menu stand to gaze.");
            VRUIManager.RecenterAll();
        }
    }
}
