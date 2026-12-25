using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;
using BepInEx.Logging;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Renders a visible 3D laser pointer beam from the VR controller and allows pointing,
    /// dragging (sliders/scrollbars) and clicking at WorldSpace UI elements.
    /// Uses EventSystem + ExecuteEvents exclusively for rock-solid UI input without double clicks.
    /// </summary>
    [DefaultExecutionOrder(0)]
    public class VRLaserPointer : MonoBehaviour
    {
        private ManualLogSource? _log;
        private LineRenderer? _line;
        private static Material? _laserMaterial;
        private XRNode _node = XRNode.RightHand;
        private InputDevice _device;
        private float _nextDeviceAcquireTime;
        private bool _wasTriggerPressed;
        private bool _isDragging;
        private GameObject? _currentPressedObject;
        private GameObject? _currentClickObject;
        private GameObject? _currentDragObject;
        private Slider? _activeStickSlider;
        private bool _sliderStickHeld;
        private float _sliderRepeatTimer;
        private EventSystem? _cachedEventSystem;
        private EventSystem? _cachedProbeEventSystem;
        private PointerEventData? _cachedPointerData;
        private PointerEventData? _cachedProbePointerData;

        private float _lastHitDistance = 2.5f;

        private const float UiStickScrollSpeed = 12f;
        private const float VrDragThresholdPixels = 35f;

        public const float BeamStartWidth = 0.0035f;
        public const float BeamEndWidth = 0.001f;

        /// <summary>
        /// Optional specific tip or pointer origin transform to shoot the laser from.
        /// </summary>
        public Transform? RayOrigin { get; set; }

        public static Canvas? LastHitCanvas { get; private set; }
        public static Vector3 LastHitWorldPoint { get; private set; }
        public static bool HasValidHit { get; private set; }
        public static bool IsQuickTransferModifierHeld { get; private set; }
        public static bool IsDispatchingRaycast { get; private set; }

        private bool _suppressTriggerUntilRelease;
        private bool _wasGripPressed;
        private bool _gripUsedAsModifier;
        private GameObject? _gripPressedHover;
        private GameObject? _lastHapticHoverTarget;
        private float _lastSliderHapticValue;

        public void SuppressTriggerUntilRelease()
        {
            _suppressTriggerUntilRelease = true;
        }

        private static readonly List<RaycastResult> s_RaycastResults = new List<RaycastResult>(32);
        private static readonly List<RaycastResult> s_CanvasProbeResults = new List<RaycastResult>(8);
        private static readonly int ColorID = Shader.PropertyToID("_Color");
        private static readonly int BaseColorID = Shader.PropertyToID("_BaseColor");
        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");

        public void Initialize(XRNode node, ManualLogSource? log)
        {
            _node = node;
            _log = log;

            SetupLineRenderer();
            _log?.LogInfo($"[VRLaserPointer] Initialized laser pointer for {_node}");
        }

        public static void Shutdown()
        {
            if (_laserMaterial != null)
            {
                Destroy(_laserMaterial);
                _laserMaterial = null;
            }
            s_RaycastResults.Clear();
            s_CanvasProbeResults.Clear();
            ClearLastHitState();
            IsQuickTransferModifierHeld = false;
        }

        public static Material? GetOrCreateLaserMaterial()
        {
            if (_laserMaterial == null)
            {
                Shader? shader = VRShaderFixup.FindShader(
                    "Universal Render Pipeline/Unlit",
                    "Sprites/Default",
                    "UI/Default");

                if (shader != null)
                {
                    _laserMaterial = new Material(shader)
                    {
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    _laserMaterial.SetInt(UnityGuizTestModeID, (int)UnityEngine.Rendering.CompareFunction.Always);
                    _laserMaterial.renderQueue = 4220;
                }
            }

            if (_laserMaterial != null)
            {
                Color c = VRConfig.CursorColor.Value;
                if (_laserMaterial.HasProperty(ColorID)) _laserMaterial.SetColor(ColorID, c);
                if (_laserMaterial.HasProperty(BaseColorID)) _laserMaterial.SetColor(BaseColorID, c);
            }

            return _laserMaterial;
        }   

        public static void ApplyLaserStyle(LineRenderer? line)
        {
            if (line == null)
                return;

            Material? mat = GetOrCreateLaserMaterial();
            if (mat != null)
            {
                line.sharedMaterial = mat;
            }

            Color c = VRConfig.CursorColor.Value;
            line.startWidth = BeamStartWidth;
            line.endWidth = BeamEndWidth;
            line.startColor = new Color(c.r, c.g, c.b, 0.95f);
            line.endColor = new Color(c.r, c.g, c.b, 0.15f);
        }

        public static LineRenderer ConfigureLaserLineRenderer(GameObject target, int sortingOrder)
        {
            var line = target.GetComponent<LineRenderer>() ?? target.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.sortingLayerID = 0;
            line.sortingOrder = sortingOrder;
            ApplyLaserStyle(line);
            return line;
        }

        private void SetupLineRenderer()
        {
            if (_line != null)
                return;

            // Render above TMP_Dropdown lists (30000) and VRVirtualCursor (31000)
            _line = ConfigureLaserLineRenderer(gameObject, 32000);
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
            VRControllerInput.AcquireDevice(_node, ref _device);
            _nextDeviceAcquireTime = Time.unscaledTime + 0.5f;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRender;
            ReleaseHoverAndPress();
            VRVirtualCursor.ClearTarget();
            ClearLastHitState();
            if (_line != null)
            {
                _line.enabled = false;
            }
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
            {
                if (_line != null && _line.enabled)
                    _line.enabled = false;
                return;
            }

            if (!VRGameContext.IsAnyWindowOrMenuOpen())
            {
                if (_line != null && _line.enabled)
                    _line.enabled = false;

                ClearLastHitState();
                VRVirtualCursor.ClearTarget();
                ReleaseHoverAndPress();
                return;
            }

            bool isTracked = (_node == XRNode.RightHand)
                ? VRControllerManager.IsRightHandTracked
                : VRControllerManager.IsLeftHandTracked;

            // If the controller is asleep or not tracked — hide the ray and cursor
            if (!isTracked)
            {
                if (_line != null && _line.enabled)
                    _line.enabled = false;

                ClearLastHitState();
                VRVirtualCursor.ClearTarget();
                ReleaseHoverAndPress();
                return;
            }

            if (!_device.isValid && Time.unscaledTime >= _nextDeviceAcquireTime)
            {
                _nextDeviceAcquireTime = Time.unscaledTime + 0.5f;
                VRControllerInput.AcquireDevice(_node, ref _device);
            }

            if (_line == null)
            {
                SetupLineRenderer();
            }

            if (_line == null)
                return;

            _line.enabled = true;

            if (!VRControllerManager.TryGetPointerRay(_node, out Vector3 startPos, out Vector3 rayDir, RayOrigin))
            {
                _line.enabled = false;
                return;
            }
            Ray ray = new Ray(startPos, rayDir);
            float hitDistance = 2.5f;

            Canvas? hitCanvas = null;
            float closestDist = float.MaxValue;
            Vector3 bestHitWorld = Vector3.zero;

            Canvas? fallbackHitCanvas = null;
            float fallbackClosestDist = float.MaxValue;
            Vector3 fallbackHitWorld = Vector3.zero;

            EventSystem? currentEs = EventSystem.current;
            PointerEventData? probePointerData = currentEs != null ? GetOrCreateProbePointerData(currentEs) : null;

            if (VRUpdateChangelogPopup.IsOpen && VRUpdateChangelogPopup.ActiveCanvas != null)
            {
                EvaluateCanvasHit(
                    ray,
                    VRUpdateChangelogPopup.ActiveCanvas,
                    VRUpdateChangelogPopup.ActiveRectTransform,
                    VRUpdateChangelogPopup.ActiveRaycaster,
                    probePointerData,
                    hasActiveContent: true,
                    ref hitCanvas,
                    ref closestDist,
                    ref bestHitWorld,
                    ref fallbackHitCanvas,
                    ref fallbackClosestDist,
                    ref fallbackHitWorld);
            }
            else if (VRGameVersionWarning.IsOpen && VRGameVersionWarning.ActiveCanvas != null)
            {
                EvaluateCanvasHit(
                    ray,
                    VRGameVersionWarning.ActiveCanvas,
                    VRGameVersionWarning.ActiveRectTransform,
                    VRGameVersionWarning.ActiveRaycaster,
                    probePointerData,
                    hasActiveContent: true,
                    ref hitCanvas,
                    ref closestDist,
                    ref bestHitWorld,
                    ref fallbackHitCanvas,
                    ref fallbackClosestDist,
                    ref fallbackHitWorld);
            }
            else if (VRSetupWizard.IsOpen && VRSetupWizard.ActiveCanvas != null)
            {
                EvaluateCanvasHit(
                    ray,
                    VRSetupWizard.ActiveCanvas,
                    VRSetupWizard.ActiveRectTransform,
                    VRSetupWizard.ActiveRaycaster,
                    probePointerData,
                    hasActiveContent: true,
                    ref hitCanvas,
                    ref closestDist,
                    ref bestHitWorld,
                    ref fallbackHitCanvas,
                    ref fallbackClosestDist,
                    ref fallbackHitWorld);
            }
            else if (VRSaveDeleteModal.IsOpen && VRSaveDeleteModal.ActiveCanvas != null)
            {
                EvaluateCanvasHit(
                    ray,
                    VRSaveDeleteModal.ActiveCanvas,
                    VRSaveDeleteModal.ActiveRectTransform,
                    VRSaveDeleteModal.ActiveRaycaster,
                    probePointerData,
                    hasActiveContent: true,
                    ref hitCanvas,
                    ref closestDist,
                    ref bestHitWorld,
                    ref fallbackHitCanvas,
                    ref fallbackClosestDist,
                    ref fallbackHitWorld);
            }
            else
            {
                var popups = VRPopupDepthManager.ActivePopups;
                for (int i = 0; i < popups.Count; i++)
                {
                    var popup = popups[i];
                    if (popup.Canvas == null || popup.Rect == null) continue;

                    EvaluateCanvasHit(
                        ray,
                        popup.Canvas,
                        popup.Rect,
                        popup.Raycaster,
                        probePointerData,
                        hasActiveContent: true,
                        ref hitCanvas,
                        ref closestDist,
                        ref bestHitWorld,
                        ref fallbackHitCanvas,
                        ref fallbackClosestDist,
                        ref fallbackHitWorld);
                }

                var handlers = VRUIManager.Handlers;
                if (handlers.Count > 0)
                {
                    for (int i = 0; i < handlers.Count; i++)
                    {
                        var handler = handlers[i];
                        if (handler == null) continue;
                        var canvas = handler.Canvas;
                        if (canvas == null || handler.IsTooltipCanvas || (handler.IsHud && !VRUIManager.IsIntroScene)) continue;

                        EvaluateCanvasHit(
                            ray,
                            canvas,
                            handler.RectTransform,
                            handler.Raycaster,
                            probePointerData,
                            handler.HasActiveContent(),
                            ref hitCanvas,
                            ref closestDist,
                            ref bestHitWorld,
                            ref fallbackHitCanvas,
                            ref fallbackClosestDist,
                            ref fallbackHitWorld);
                    }
                }

                if (VRVirtualKeyboard.IsVisible && VRVirtualKeyboard.ActiveCanvas != null)
                {
                    EvaluateCanvasHit(
                        ray,
                        VRVirtualKeyboard.ActiveCanvas,
                        VRVirtualKeyboard.ActiveRectTransform,
                        VRVirtualKeyboard.ActiveRaycaster,
                        probePointerData,
                        hasActiveContent: true,
                        ref hitCanvas,
                        ref closestDist,
                        ref bestHitWorld,
                        ref fallbackHitCanvas,
                        ref fallbackClosestDist,
                        ref fallbackHitWorld);
                }

                if (VRMainMenuBadge.IsVisible && VRMainMenuBadge.ActiveCanvas != null)
                {
                    EvaluateCanvasHit(
                        ray,
                        VRMainMenuBadge.ActiveCanvas,
                        VRMainMenuBadge.ActiveRectTransform,
                        VRMainMenuBadge.ActiveRaycaster,
                        probePointerData,
                        hasActiveContent: true,
                        ref hitCanvas,
                        ref closestDist,
                        ref bestHitWorld,
                        ref fallbackHitCanvas,
                        ref fallbackClosestDist,
                        ref fallbackHitWorld);
                }

                if (VRMainMenuWing.IsVisible && VRMainMenuWing.ActiveCanvas != null)
                {
                    EvaluateCanvasHit(
                        ray,
                        VRMainMenuWing.ActiveCanvas,
                        VRMainMenuWing.ActiveRectTransform,
                        VRMainMenuWing.ActiveRaycaster,
                        probePointerData,
                        hasActiveContent: true,
                        ref hitCanvas,
                        ref closestDist,
                        ref bestHitWorld,
                        ref fallbackHitCanvas,
                        ref fallbackClosestDist,
                        ref fallbackHitWorld);
                }

                if (VRPauseWing.IsVisible && VRPauseWing.ActiveCanvas != null)
                {
                    EvaluateCanvasHit(
                        ray,
                        VRPauseWing.ActiveCanvas,
                        VRPauseWing.ActiveRectTransform,
                        VRPauseWing.ActiveRaycaster,
                        probePointerData,
                        hasActiveContent: true,
                        ref hitCanvas,
                        ref closestDist,
                        ref bestHitWorld,
                        ref fallbackHitCanvas,
                        ref fallbackClosestDist,
                        ref fallbackHitWorld);
                }

                if (VRMenuAnchorManager.ActivePromptCanvas != null)
                {
                    EvaluateCanvasHit(
                        ray,
                        VRMenuAnchorManager.ActivePromptCanvas,
                        VRMenuAnchorManager.ActivePromptRectTransform,
                        VRMenuAnchorManager.ActivePromptRaycaster,
                        probePointerData,
                        hasActiveContent: true,
                        ref hitCanvas,
                        ref closestDist,
                        ref bestHitWorld,
                        ref fallbackHitCanvas,
                        ref fallbackClosestDist,
                        ref fallbackHitWorld);
                }
            }

            if (hitCanvas == null && fallbackHitCanvas != null)
            {
                hitCanvas = fallbackHitCanvas;
                closestDist = fallbackClosestDist;
                bestHitWorld = fallbackHitWorld;
            }

            if (hitCanvas != null)
            {
                hitDistance = closestDist;
                LastHitCanvas = hitCanvas;
                LastHitWorldPoint = bestHitWorld;
                HasValidHit = true;
                VRVirtualCursor.SetTarget(hitCanvas, bestHitWorld);

                Camera? eventCam = hitCanvas.worldCamera != null ? hitCanvas.worldCamera : VRGameContext.GetActiveCamera();
                if (eventCam != null)
                {
                    Vector3 screenPt3 = eventCam.WorldToScreenPoint(bestHitWorld);
                    if (screenPt3.z > 0f)
                    {
                        ProcessUIEvents(hitCanvas, bestHitWorld, (Vector2)screenPt3);
                    }
                    else
                    {
                        ReleaseHoverAndPress();
                    }
                }
            }
            else
            {
                ClearLastHitState();
                VRVirtualCursor.ClearTarget();
                ReleaseHoverAndPress();
            }

            _lastHitDistance = hitDistance;
            _line.SetPosition(0, startPos);
            _line.SetPosition(1, startPos + rayDir * hitDistance);
        }

        private static void EvaluateCanvasHit(
            Ray ray,
            Canvas canvas,
            RectTransform? rect,
            GraphicRaycaster? raycaster,
            PointerEventData? probePointerData,
            bool hasActiveContent,
            ref Canvas? hitCanvas,
            ref float closestDist,
            ref Vector3 bestHitWorld,
            ref Canvas? fallbackHitCanvas,
            ref float fallbackClosestDist,
            ref Vector3 fallbackHitWorld)
        {
            if (!TryRaycastCanvas(ray, canvas, rect, out float enter, out Vector3 worldPt))
                return;

            Camera? eventCam = canvas.worldCamera != null ? canvas.worldCamera : VRGameContext.GetActiveCamera();
            bool hasElementUnderLaser = false;

            if (eventCam != null && raycaster != null && probePointerData != null)
            {
                Vector3 screenPt3 = eventCam.WorldToScreenPoint(worldPt);
                if (screenPt3.z > 0f)
                {
                    probePointerData.position = (Vector2)screenPt3;
                    s_CanvasProbeResults.Clear();
                    try
                    {
                        IsDispatchingRaycast = true;
                        raycaster.Raycast(probePointerData, s_CanvasProbeResults);
                    }
                    finally
                    {
                        IsDispatchingRaycast = false;
                    }
                    if (s_CanvasProbeResults.Count > 0)
                    {
                        hasElementUnderLaser = true;
                    }
                }
            }

            if (hasElementUnderLaser)
            {
                if (enter < closestDist)
                {
                    closestDist = enter;
                    hitCanvas = canvas;
                    bestHitWorld = worldPt;
                }
            }
            else if (hasActiveContent && enter < fallbackClosestDist)
            {
                fallbackClosestDist = enter;
                fallbackHitCanvas = canvas;
                fallbackHitWorld = worldPt;
            }
        }

        /// <summary>
        /// Synchronizes the line beam endpoints right before rendering after VRControllerManager pose update.
        /// Eliminates visible laser beam lag / disconnection from controller hand.
        /// </summary>
        private void OnBeforeRender()
        {
            if (_line == null || !_line.enabled)
                return;

            if (!VRControllerManager.TryGetPointerRay(_node, out Vector3 startPos, out Vector3 rayDir, RayOrigin))
                return;

            Vector3 endPos = startPos + rayDir * _lastHitDistance;
            _line.SetPosition(0, startPos);
            _line.SetPosition(1, endPos);
        }

        private void ProcessUIEvents(Canvas hitCanvas, Vector3 bestHitWorld, Vector2 screenPos)
        {
            bool rawTrigger = VRControllerInput.ReadTriggerPressed(_node, _device)
                           || (_node == XRNode.RightHand && VRControllerInput.ReadPrimaryButton(_node, _device));
            if (!rawTrigger)
            {
                _suppressTriggerUntilRelease = false;
            }
            bool triggerPressed = rawTrigger && !_suppressTriggerUntilRelease;

            bool activeGrip = VRControllerInput.ReadGripPressed(_node, _device);
            XRNode otherNode = _node == XRNode.RightHand ? XRNode.LeftHand : XRNode.RightHand;
            InputDevice otherDevice = otherNode == XRNode.RightHand ? VRControllerManager.RightDevice : VRControllerManager.LeftDevice;
            bool otherGrip = VRControllerInput.ReadGripPressed(otherNode, otherDevice);

            IsQuickTransferModifierHeld = activeGrip || otherGrip;
            if (activeGrip && triggerPressed)
            {
                _gripUsedAsModifier = true;
            }

            EventSystem? currentEs = EventSystem.current;
            if (currentEs == null)
                return;

            var pointerData = GetOrCreatePointerData(currentEs);

            pointerData.delta = screenPos - pointerData.position;
            pointerData.position = screenPos;
            pointerData.button = PointerEventData.InputButton.Left;

            s_RaycastResults.Clear();
            try
            {
                IsDispatchingRaycast = true;
                currentEs.RaycastAll(pointerData, s_RaycastResults);
            }
            finally
            {
                IsDispatchingRaycast = false;
            }
            pointerData.pointerCurrentRaycast = s_RaycastResults.Count > 0
                ? s_RaycastResults[0]
                : default;

            GameObject? currentHover = s_RaycastResults.Count > 0 ? s_RaycastResults[0].gameObject : null;

            // Handle Hover (Enter / Exit) across ancestor hierarchy (matches Unity PointerInputModule)
            HandlePointerExitAndEnter(pointerData, currentHover);

            GameObject? interactiveHover = ResolveInteractiveHoverTarget(currentHover);
            if (interactiveHover != _lastHapticHoverTarget)
            {
                _lastHapticHoverTarget = interactiveHover;
                if (interactiveHover != null)
                {
                    VRHaptics.PulseUiHover(_node);
                }
            }

            // Thumbstick controls in UI:
            // - Stick X on hovered Slider: adjust slider value without hand-dragging
            // - Stick Y: smooth scroll ScrollRect (locked while hovering a Slider to prevent accidental scroll)
            Vector2 stick = VRControllerInput.ReadStick(_node, _device);
            Slider? hoveredSlider = null;
            float sliderStep = 0f;

            if (currentHover != null)
            {
                var directSlider = currentHover.GetComponentInParent<Slider>();
                if (directSlider != null && directSlider.interactable)
                {
                    hoveredSlider = directSlider;
                    if (directSlider.TryGetComponent<VRSliderBinding>(out var vrBinding))
                    {
                        sliderStep = vrBinding.Step;
                    }
                }
            }

            HandleThumbstickSlider(hoveredSlider, sliderStep, stick);

            float scaledScroll = VRControllerInput.ApplyAxialDeadzone(stick.y, VRControllerInput.GetStickDeadzone());
            if (hoveredSlider == null && Mathf.Abs(scaledScroll) > 0f)
            {
                VRUiOverlayPrimitives.NotifyUserScrolled();
                pointerData.scrollDelta = new Vector2(0f, scaledScroll * UiStickScrollSpeed * Time.unscaledDeltaTime);

                GameObject? scrollTarget = currentHover ?? (hitCanvas != null ? hitCanvas.gameObject : null);
                if (scrollTarget != null)
                {
                    ExecuteEvents.ExecuteHierarchy(scrollTarget, pointerData, ExecuteEvents.scrollHandler);
                }
                pointerData.scrollDelta = Vector2.zero;
            }

            // Handle Trigger Down / Drag / Up
            if (triggerPressed && !_wasTriggerPressed)
            {
                _wasTriggerPressed = true;
                if (currentHover != null)
                {
                    if (interactiveHover != null && hitCanvas != VRVirtualKeyboard.ActiveCanvas)
                    {
                        VRHaptics.PulseUiClick(_node);
                    }

                    _currentPressedObject = ExecuteEvents.GetEventHandler<IPointerDownHandler>(currentHover)
                                         ?? ExecuteEvents.GetEventHandler<IPointerClickHandler>(currentHover)
                                         ?? currentHover;

                    _currentClickObject = ExecuteEvents.GetEventHandler<IPointerClickHandler>(currentHover);
                    _currentDragObject = ExecuteEvents.GetEventHandler<IDragHandler>(currentHover);

                    pointerData.pointerPressRaycast = pointerData.pointerCurrentRaycast;
                    pointerData.pressPosition = pointerData.position;
                    pointerData.rawPointerPress = currentHover;
                    pointerData.pointerPress = _currentPressedObject;
                    pointerData.pointerDrag = _currentDragObject;
                    pointerData.clickCount = 1;

                    ExecuteEvents.Execute(_currentPressedObject, pointerData, ExecuteEvents.pointerDownHandler);
                    if (_currentDragObject != null)
                    {
                        ExecuteEvents.Execute(_currentDragObject, pointerData, ExecuteEvents.initializePotentialDrag);
                    }
                    _isDragging = false;

                    if (hitCanvas != VRVirtualKeyboard.ActiveCanvas)
                    {
                        currentEs.SetSelectedGameObject(_currentPressedObject, pointerData);
                    }
                }
            }
            else if (triggerPressed && _wasTriggerPressed)
            {
                if (_currentDragObject != null)
                {
                    float threshold = VRConfig.VrDragThreshold != null ? VRConfig.VrDragThreshold.Value : VrDragThresholdPixels;
                    if (!_isDragging && (pointerData.position - pointerData.pressPosition).sqrMagnitude >= threshold * threshold)
                    {
                        VRUiOverlayPrimitives.NotifyUserScrolled();
                        ExecuteEvents.Execute(_currentDragObject, pointerData, ExecuteEvents.beginDragHandler);
                        _isDragging = true;
                        pointerData.dragging = true;
                    }

                    if (_isDragging)
                    {
                        ExecuteEvents.Execute(_currentDragObject, pointerData, ExecuteEvents.dragHandler);
                        if (_currentDragObject.TryGetComponent<Slider>(out var dragSlider))
                        {
                            EmitSliderHapticIfStepped(dragSlider);
                        }
                    }
                }
            }
            else if (!triggerPressed && _wasTriggerPressed)
            {
                EndPressAndDrag(pointerData, allowClick: true, currentHover);
            }

            // Clean Active Grip click (without Trigger modifier) -> Right-Click (Consume item in inventory, Pin/Unpin recipe)
            if (activeGrip && !_wasGripPressed)
            {
                _wasGripPressed = true;
                _gripUsedAsModifier = triggerPressed;
                _gripPressedHover = currentHover;
            }
            else if (!activeGrip && _wasGripPressed)
            {
                _wasGripPressed = false;
                if (!_gripUsedAsModifier && currentHover != null && _gripPressedHover != null)
                {
                    var clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(currentHover);
                    var startHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(_gripPressedHover);
                    bool sameHandler = clickHandler != null && startHandler != null &&
                        (clickHandler == startHandler ||
                         clickHandler.transform.IsChildOf(startHandler.transform) ||
                         startHandler.transform.IsChildOf(clickHandler.transform));
                    if (sameHandler)
                    {
                        pointerData.button = PointerEventData.InputButton.Right;
                        pointerData.pointerPressRaycast = pointerData.pointerCurrentRaycast;
                        pointerData.pressPosition = pointerData.position;
                        pointerData.clickCount = 1;
                        ExecuteEvents.Execute(clickHandler, pointerData, ExecuteEvents.pointerClickHandler);
                        VRHaptics.PulseUiRightClick(_node);
                        pointerData.button = PointerEventData.InputButton.Left;
                    }
                }
                _gripUsedAsModifier = false;
                _gripPressedHover = null;
            }
        }

        private void HandleThumbstickSlider(Slider? hoveredSlider, float configuredStep, Vector2 stick)
        {
            if (hoveredSlider != _activeStickSlider)
            {
                _activeStickSlider = hoveredSlider;
                _sliderStickHeld = false;
                _sliderRepeatTimer = 0f;
                _lastSliderHapticValue = hoveredSlider != null ? hoveredSlider.value : 0f;
            }

            if (hoveredSlider == null)
                return;

            float scaledX = VRControllerInput.ApplyAxialDeadzone(stick.x, VRControllerInput.GetStickDeadzone());
            float absX = Mathf.Abs(scaledX);
            if (absX <= 0f || Mathf.Abs(stick.x) <= Mathf.Abs(stick.y))
            {
                _sliderStickHeld = false;
                _sliderRepeatTimer = 0f;
                return;
            }

            float range = hoveredSlider.maxValue - hoveredSlider.minValue;
            if (range <= 0f)
                return;

            float step = configuredStep > 0f
                ? configuredStep
                : (hoveredSlider.wholeNumbers ? 1f : 0f);

            if (step > 0f)
            {
                float dir = Mathf.Sign(scaledX);
                if (!_sliderStickHeld)
                {
                    hoveredSlider.value = Mathf.Clamp(hoveredSlider.value + dir * step, hoveredSlider.minValue, hoveredSlider.maxValue);
                    _sliderStickHeld = true;
                    _sliderRepeatTimer = 0.38f;
                }
                else
                {
                    _sliderRepeatTimer -= Time.unscaledDeltaTime;
                    if (_sliderRepeatTimer <= 0f)
                    {
                        hoveredSlider.value = Mathf.Clamp(hoveredSlider.value + dir * step, hoveredSlider.minValue, hoveredSlider.maxValue);
                        float totalSteps = range / step;
                        _sliderRepeatTimer = totalSteps <= 25f
                            ? Mathf.Lerp(0.26f, 0.16f, absX)
                            : Mathf.Lerp(0.18f, 0.085f, absX);
                    }
                }
            }
            else
            {
                float delta = scaledX * range * 0.22f * Time.unscaledDeltaTime;
                hoveredSlider.value = Mathf.Clamp(hoveredSlider.value + delta, hoveredSlider.minValue, hoveredSlider.maxValue);
            }

            EmitSliderHapticIfStepped(hoveredSlider);
        }

        private void ReleaseHoverAndPress()
        {
            _lastHapticHoverTarget = null;
            _wasGripPressed = false;
            _gripUsedAsModifier = false;
            _gripPressedHover = null;
            IsQuickTransferModifierHeld = false;

            _activeStickSlider = null;
            _sliderStickHeld = false;
            _sliderRepeatTimer = 0f;

            EventSystem? currentEs = EventSystem.current;
            if (_wasTriggerPressed)
            {
                if (currentEs != null)
                {
                    EndPressAndDrag(GetOrCreatePointerData(currentEs), allowClick: false, currentHover: null);
                }
                else
                {
                    _wasTriggerPressed = false;
                    _isDragging = false;
                    _currentPressedObject = null;
                    _currentClickObject = null;
                    _currentDragObject = null;
                }
            }

            if (currentEs != null)
            {
                HandlePointerExitAndEnter(GetOrCreatePointerData(currentEs), null);
            }
            else if (_cachedPointerData != null)
            {
                _cachedPointerData.hovered.Clear();
                _cachedPointerData.pointerEnter = null;
            }
        }

        private static void HandlePointerExitAndEnter(PointerEventData pointerData, GameObject? newEnterTarget)
        {
            if (newEnterTarget == null || pointerData.pointerEnter == null)
            {
                for (int i = 0; i < pointerData.hovered.Count; i++)
                {
                    var hovered = pointerData.hovered[i];
                    if (hovered != null)
                    {
                        ExecuteEvents.Execute(hovered, pointerData, ExecuteEvents.pointerExitHandler);
                    }
                }

                pointerData.hovered.Clear();

                if (newEnterTarget == null)
                {
                    pointerData.pointerEnter = null;
                    return;
                }
            }

            if (pointerData.pointerEnter == newEnterTarget && newEnterTarget != null)
                return;

            GameObject? commonRoot = FindCommonRoot(pointerData.pointerEnter, newEnterTarget);

            if (pointerData.pointerEnter != null)
            {
                Transform? t = pointerData.pointerEnter.transform;
                while (t != null)
                {
                    if (commonRoot != null && commonRoot.transform == t)
                        break;

                    ExecuteEvents.Execute(t.gameObject, pointerData, ExecuteEvents.pointerExitHandler);
                    pointerData.hovered.Remove(t.gameObject);
                    t = t.parent;
                }
            }

            pointerData.pointerEnter = newEnterTarget;
            if (newEnterTarget != null)
            {
                Transform? t = newEnterTarget.transform;
                while (t != null && t.gameObject != commonRoot)
                {
                    ExecuteEvents.Execute(t.gameObject, pointerData, ExecuteEvents.pointerEnterHandler);
                    pointerData.hovered.Add(t.gameObject);
                    t = t.parent;
                }
            }
        }

        private static GameObject? FindCommonRoot(GameObject? g1, GameObject? g2)
        {
            if (g1 == null || g2 == null)
                return null;

            Transform? t1 = g1.transform;
            while (t1 != null)
            {
                Transform? t2 = g2.transform;
                while (t2 != null)
                {
                    if (t1 == t2)
                        return t1.gameObject;
                    t2 = t2.parent;
                }
                t1 = t1.parent;
            }

            return null;
        }

        private void EndPressAndDrag(PointerEventData pointerData, bool allowClick, GameObject? currentHover)
        {
            _wasTriggerPressed = false;
            bool wasDragging = _isDragging;

            if (_isDragging)
            {
                if (_currentDragObject != null)
                {
                    ExecuteEvents.Execute(_currentDragObject, pointerData, ExecuteEvents.endDragHandler);
                }
                _isDragging = false;
                pointerData.dragging = false;
            }

            if (_currentPressedObject != null)
            {
                ExecuteEvents.Execute(_currentPressedObject, pointerData, ExecuteEvents.pointerUpHandler);

                if (allowClick && !wasDragging && _currentClickObject != null && currentHover != null)
                {
                    var clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(currentHover);
                    if (clickHandler == _currentClickObject ||
                        (clickHandler != null && (clickHandler.transform.IsChildOf(_currentClickObject.transform) || _currentClickObject.transform.IsChildOf(clickHandler.transform))))
                    {
                        ExecuteEvents.Execute(_currentClickObject, pointerData, ExecuteEvents.pointerClickHandler);
                    }
                }

                _currentPressedObject = null;
            }

            _currentClickObject = null;
            _currentDragObject = null;
        }

        private static bool TryRaycastCanvas(Ray ray, Canvas canvas, RectTransform? rect, out float enter, out Vector3 worldPt)
        {
            enter = 0f;
            worldPt = Vector3.zero;

            if (canvas == null || !canvas.gameObject.activeInHierarchy || !canvas.enabled)
                return false;

            if (rect == null)
                rect = canvas.GetComponent<RectTransform>();

            if (rect == null)
                return false;

            Plane plane = new Plane(rect.forward, rect.position);
            bool hit = plane.Raycast(ray, out enter);
            if (!hit)
            {
                plane = new Plane(-rect.forward, rect.position);
                hit = plane.Raycast(ray, out enter);
            }

            if (hit && enter > 0.05f)
            {
                worldPt = ray.GetPoint(enter);
                Vector3 lPt = rect.InverseTransformPoint(worldPt);
                if (rect.rect.Contains((Vector2)lPt))
                {
                    return true;
                }
            }

            return false;
        }

        private PointerEventData GetOrCreatePointerData(EventSystem es)
        {
            if (_cachedPointerData == null || _cachedEventSystem != es)
            {
                _cachedEventSystem = es;
                _cachedPointerData = new PointerEventData(es);
            }
            return _cachedPointerData;
        }

        private PointerEventData GetOrCreateProbePointerData(EventSystem es)
        {
            if (_cachedProbePointerData == null || _cachedProbeEventSystem != es)
            {
                _cachedProbeEventSystem = es;
                _cachedProbePointerData = new PointerEventData(es);
            }
            return _cachedProbePointerData;
        }

        private static void ClearLastHitState()
        {
            HasValidHit = false;
            LastHitCanvas = null;
        }

        private static GameObject? ResolveInteractiveHoverTarget(GameObject? rawHover)
        {
            if (rawHover == null)
                return null;

            GameObject? target = ExecuteEvents.GetEventHandler<IPointerClickHandler>(rawHover)
                              ?? ExecuteEvents.GetEventHandler<IPointerDownHandler>(rawHover);

            if (target == null)
                return null;

            if (target.TryGetComponent<Selectable>(out var sel) && !sel.IsInteractable())
                return null;

            return target;
        }

        private void EmitSliderHapticIfStepped(Slider slider)
        {
            float range = slider.maxValue - slider.minValue;
            if (range <= 0f)
                return;

            float threshold = slider.wholeNumbers ? 0.5f : Mathf.Max(range * 0.035f, 0.0001f);
            if (Mathf.Abs(slider.value - _lastSliderHapticValue) >= threshold)
            {
                _lastSliderHapticValue = slider.value;
                VRHaptics.PulseUiSliderTick(_node);
            }
        }
    }
}
