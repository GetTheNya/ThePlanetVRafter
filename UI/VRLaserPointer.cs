using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;
using BepInEx.Logging;
using ThePlanetVRafter.Config;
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
        private bool _wasTriggerPressed;
        private bool _isDragging;
        private GameObject? _currentPressedObject;
        private GameObject? _currentClickObject;
        private GameObject? _currentDragObject;
        private GameObject? _lastHoveredObject;
        private EventSystem? _cachedEventSystem;
        private EventSystem? _cachedProbeEventSystem;
        private PointerEventData? _cachedPointerData;
        private PointerEventData? _cachedProbePointerData;

        private Transform? _currentOrigin;
        private float _lastHitDistance = 2.5f;

        // Cached InputSystem controller controls
        private UnityEngine.InputSystem.XR.XRController? _cachedXrController;
        private UnityEngine.InputSystem.Controls.ButtonControl? _cachedTriggerControl;
        private UnityEngine.InputSystem.Controls.ButtonControl? _cachedPrimaryControl;
        private UnityEngine.InputSystem.Controls.StickControl? _cachedThumbstickControl;
        private const float DefaultStickDeadzone = 0.15f;
        private const float UiStickScrollSpeed = 12f;

        /// <summary>
        /// Optional specific tip or pointer origin transform to shoot the laser from.
        /// </summary>
        public Transform? RayOrigin { get; set; }

        private const float VrDragThresholdPixels = 35f;

        private static readonly List<RaycastResult> s_RaycastResults = new List<RaycastResult>(32);
        private static readonly List<RaycastResult> s_CanvasProbeResults = new List<RaycastResult>(8);
        private static readonly List<InputDevice> s_DeviceBuffer = new List<InputDevice>(4);
        private static readonly List<Selectable> s_SelectableBuffer = new List<Selectable>(32);
        private static float s_LastFallbackScanTime = float.NegativeInfinity;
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

        private void SetupLineRenderer()
        {
            if (_line == null)
            {
                _line = gameObject.GetComponent<LineRenderer>() ?? gameObject.AddComponent<LineRenderer>();
                _line.useWorldSpace = true;
                _line.positionCount = 2;
                _line.startWidth = 0.0035f;
                _line.endWidth = 0.001f;
                _line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _line.receiveShadows = false;
                _line.sortingLayerID = 0;
                // Render above TMP_Dropdown lists (30000) and VRVirtualCursor (31000)
                _line.sortingOrder = 32000;

                if (_laserMaterial == null)
                {
                    Shader? shader = Shader.Find("Universal Render Pipeline/Unlit")
                                  ?? Shader.Find("Sprites/Default")
                                  ?? Shader.Find("UI/Default")
                                  ?? Shader.Find("Hidden/Internal-Colored");

                    if (shader == null)
                    {
                        var allShaders = Resources.FindObjectsOfTypeAll<Shader>();
                        for (int i = 0; i < allShaders.Length; i++)
                        {
                            var s = allShaders[i];
                            if (s == null) continue;
                            if (s.name.IndexOf("Unlit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                s.name.IndexOf("Sprites/Default", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                shader = s;
                                break;
                            }
                        }
                    }

                    if (shader != null)
                    {
                        _laserMaterial = new Material(shader)
                        {
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        if (_laserMaterial.HasProperty(ColorID)) _laserMaterial.SetColor(ColorID, VRConfig.CursorColor.Value);
                        if (_laserMaterial.HasProperty(BaseColorID)) _laserMaterial.SetColor(BaseColorID, VRConfig.CursorColor.Value);
                        _laserMaterial.SetInt(UnityGuizTestModeID, (int)UnityEngine.Rendering.CompareFunction.Always);
                        _laserMaterial.renderQueue = 4200;
                    }
                }

                if (_laserMaterial != null)
                {
                    _line.material = _laserMaterial;
                }

                Color c = VRConfig.CursorColor.Value;
                _line.startColor = new Color(c.r, c.g, c.b, 0.95f);
                _line.endColor = new Color(c.r, c.g, c.b, 0.15f);
            }
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
            AcquireDevice();
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRender;
            ReleaseHoverAndPress();
            VRVirtualCursor.ClearTarget();
            if (_line != null)
            {
                _line.enabled = false;
            }
        }

        private void AcquireDevice()
        {
            _device = InputDevices.GetDeviceAtXRNode(_node);
            if (!_device.isValid)
            {
                var chars = (_node == XRNode.LeftHand)
                    ? (InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Controller)
                    : (InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller);
                s_DeviceBuffer.Clear();
                InputDevices.GetDevicesWithCharacteristics(chars, s_DeviceBuffer);
                if (s_DeviceBuffer.Count > 0)
                {
                    _device = s_DeviceBuffer[0];
                }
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

            // Show laser in Intro/Menus, or whenever a UI window/menu is open in gameplay
            bool isMenuOpen = VRCanvasHandler.IsAnyWindowOrMenuOpen();
            if (!isMenuOpen)
            {
                if (_line != null && _line.enabled)
                    _line.enabled = false;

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

                _currentOrigin = null;
                VRVirtualCursor.ClearTarget();
                ReleaseHoverAndPress();
                return;
            }

            Transform origin = (RayOrigin != null && RayOrigin.gameObject.activeInHierarchy)
                ? RayOrigin
                : transform;

            _currentOrigin = origin;

            if (!_device.isValid)
            {
                AcquireDevice();
            }

            if (_line == null)
            {
                SetupLineRenderer();
            }

            if (_line == null) return;
            _line.enabled = true;

            Ray ray = new Ray(origin.position, origin.forward);
            Vector3 startPos = origin.position;
            float hitDistance = 2.5f;

            Canvas? hitCanvas = null;
            float closestDist = float.MaxValue;
            Vector3 bestHitWorld = Vector3.zero;
            Vector2 bestHitLocal = Vector2.zero;

            Canvas? fallbackHitCanvas = null;
            float fallbackClosestDist = float.MaxValue;
            Vector3 fallbackHitWorld = Vector3.zero;
            Vector2 fallbackHitLocal = Vector2.zero;

            EventSystem? currentEs = EventSystem.current;
            PointerEventData? probePointerData = currentEs != null ? GetOrCreateProbePointerData(currentEs) : null;

            var handlers = VRUIManager.Handlers;
            if (handlers.Count > 0)
            {
                for (int i = 0; i < handlers.Count; i++)
                {
                    var handler = handlers[i];
                    if (handler == null) continue;
                    var canvas = handler.Canvas;
                    if (canvas == null || (handler.IsHud && !VRUIManager.IsIntroScene)) continue;

                    if (TryRaycastCanvas(ray, canvas, handler.RectTransform, out float enter, out Vector3 worldPt, out Vector2 localPt))
                    {
                        Camera? eventCam = canvas.worldCamera != null ? canvas.worldCamera : (VRUIManager.GetActiveCamera() ?? Camera.main);
                        bool hasElementUnderLaser = false;

                        if (eventCam != null && handler.Raycaster != null && probePointerData != null)
                        {
                            Vector3 screenPt3 = eventCam.WorldToScreenPoint(worldPt);
                            if (screenPt3.z > 0f)
                            {
                                probePointerData.position = (Vector2)screenPt3;
                                s_CanvasProbeResults.Clear();
                                handler.Raycaster.Raycast(probePointerData, s_CanvasProbeResults);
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
                                bestHitLocal = localPt;
                            }
                        }
                        else if (handler.HasActiveContent())
                        {
                            if (enter < fallbackClosestDist)
                            {
                                fallbackClosestDist = enter;
                                fallbackHitCanvas = canvas;
                                fallbackHitWorld = worldPt;
                                fallbackHitLocal = localPt;
                            }
                        }
                    }
                }
            }
            else if (Time.unscaledTime - s_LastFallbackScanTime > 1.0f)
            {
                s_LastFallbackScanTime = Time.unscaledTime;
                var allCanvases = FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                for (int i = 0; i < allCanvases.Length; i++)
                {
                    var canvas = allCanvases[i];
                    if (canvas == null || canvas.renderMode != RenderMode.WorldSpace) continue;
                    if (canvas.GetComponent<VRVirtualCursor>() != null) continue;
                    if (canvas.name.IndexOf("HUD", StringComparison.OrdinalIgnoreCase) >= 0 && !VRUIManager.IsIntroScene) continue;

                    if (TryRaycastCanvas(ray, canvas, null, out float enter, out Vector3 worldPt, out Vector2 localPt))
                    {
                        Camera? eventCam = canvas.worldCamera != null ? canvas.worldCamera : (VRUIManager.GetActiveCamera() ?? Camera.main);
                        bool hasElementUnderLaser = false;

                        if (eventCam != null && probePointerData != null && canvas.TryGetComponent<GraphicRaycaster>(out var raycaster))
                        {
                            Vector3 screenPt3 = eventCam.WorldToScreenPoint(worldPt);
                            if (screenPt3.z > 0f)
                            {
                                probePointerData.position = (Vector2)screenPt3;
                                s_CanvasProbeResults.Clear();
                                raycaster.Raycast(probePointerData, s_CanvasProbeResults);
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
                                bestHitLocal = localPt;
                            }
                        }
                        else if (VRCanvasHandler.CanvasHasActiveContent(canvas))
                        {
                            if (enter < fallbackClosestDist)
                            {
                                fallbackClosestDist = enter;
                                fallbackHitCanvas = canvas;
                                fallbackHitWorld = worldPt;
                                fallbackHitLocal = localPt;
                            }
                        }
                    }
                }
            }

            if (hitCanvas == null && fallbackHitCanvas != null)
            {
                hitCanvas = fallbackHitCanvas;
                closestDist = fallbackClosestDist;
                bestHitWorld = fallbackHitWorld;
                bestHitLocal = fallbackHitLocal;
            }

            if (hitCanvas != null)
            {
                hitDistance = closestDist;
                VRVirtualCursor.SetTarget(hitCanvas, bestHitWorld);

                Camera? eventCam = hitCanvas.worldCamera != null ? hitCanvas.worldCamera : Camera.main;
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
                VRVirtualCursor.ClearTarget();
                ReleaseHoverAndPress();
            }

            _lastHitDistance = hitDistance;
            _line.SetPosition(0, startPos);
            _line.SetPosition(1, startPos + origin.forward * hitDistance);
        }

        /// <summary>
        /// Synchronizes the line beam endpoints right before rendering after VRControllerManager pose update.
        /// Eliminates visible laser beam lag / disconnection from controller hand.
        /// </summary>
        private void OnBeforeRender()
        {
            if (_line == null || !_line.enabled || _currentOrigin == null)
                return;

            Vector3 startPos = _currentOrigin.position;
            Vector3 endPos = startPos + _currentOrigin.forward * _lastHitDistance;
            _line.SetPosition(0, startPos);
            _line.SetPosition(1, endPos);
        }

        private void ProcessUIEvents(Canvas hitCanvas, Vector3 bestHitWorld, Vector2 screenPos)
        {
            // Only check triggerButton / trigger > 0.5f and primaryButton (A/X)
            bool triggerPressed = false;
            if (_device.isValid)
            {
                if (_device.TryGetFeatureValue(CommonUsages.triggerButton, out bool tb)) triggerPressed |= tb;
                if (_device.TryGetFeatureValue(CommonUsages.trigger, out float tv)) triggerPressed |= (tv > 0.5f);
                if (_device.TryGetFeatureValue(CommonUsages.primaryButton, out bool pb)) triggerPressed |= pb;
            }

            if (!triggerPressed)
            {
                try
                {
                    if (_cachedXrController == null || !_cachedXrController.added)
                    {
                        _cachedTriggerControl = null;
                        _cachedPrimaryControl = null;
                        _cachedThumbstickControl = null;
                        _cachedXrController = (_node == XRNode.RightHand)
                            ? UnityEngine.InputSystem.XR.XRController.rightHand
                            : UnityEngine.InputSystem.XR.XRController.leftHand;

                        if (_cachedXrController != null)
                        {
                            _cachedTriggerControl = _cachedXrController.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("trigger")
                                                 ?? _cachedXrController.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("triggerButton");
                            _cachedPrimaryControl = _cachedXrController.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("primaryButton");
                            _cachedThumbstickControl = _cachedXrController.TryGetChildControl<UnityEngine.InputSystem.Controls.StickControl>("thumbstick");
                        }
                    }

                    if (_cachedTriggerControl != null && _cachedTriggerControl.isPressed)
                    {
                        triggerPressed = true;
                    }
                    else if (_cachedPrimaryControl != null && _cachedPrimaryControl.isPressed)
                    {
                        triggerPressed = true;
                    }
                }
                catch {}
            }

            // Raycast UI exclusively via EventSystem
            if (EventSystem.current != null)
            {
                var pointerData = GetOrCreatePointerData(EventSystem.current);

                pointerData.delta = screenPos - pointerData.position;
                pointerData.position = screenPos;
                pointerData.button = PointerEventData.InputButton.Left;

                s_RaycastResults.Clear();
                EventSystem.current.RaycastAll(pointerData, s_RaycastResults);
                pointerData.pointerCurrentRaycast = s_RaycastResults.Count > 0
                    ? s_RaycastResults[0]
                    : default;

                GameObject? currentHover = s_RaycastResults.Count > 0 ? s_RaycastResults[0].gameObject : null;

                // Fallback: If EventSystem raycast yielded nothing, check Selectable rects directly
                if (currentHover == null && hitCanvas != null)
                {
                    s_SelectableBuffer.Clear();
                    hitCanvas.GetComponentsInChildren(false, s_SelectableBuffer);
                    for (int s = 0; s < s_SelectableBuffer.Count; s++)
                    {
                        var sel = s_SelectableBuffer[s];
                        if (sel == null || !sel.interactable || !sel.gameObject.activeInHierarchy) continue;
                        var selRect = sel.GetComponent<RectTransform>();
                        if (selRect == null) continue;

                        Vector3 selLocal = selRect.InverseTransformPoint(bestHitWorld);
                        if (selRect.rect.Contains((Vector2)selLocal))
                        {
                            currentHover = sel.gameObject;
                            break;
                        }
                    }
                    s_SelectableBuffer.Clear();
                }

                // Handle Hover (Enter / Exit)
                GameObject? hoverHandler = currentHover != null ? ExecuteEvents.GetEventHandler<IPointerEnterHandler>(currentHover) ?? currentHover : null;
                if (hoverHandler != _lastHoveredObject)
                {
                    if (_lastHoveredObject != null)
                    {
                        ExecuteEvents.Execute(_lastHoveredObject, pointerData, ExecuteEvents.pointerExitHandler);
                    }
                    if (hoverHandler != null)
                    {
                        ExecuteEvents.Execute(hoverHandler, pointerData, ExecuteEvents.pointerEnterHandler);
                    }
                    _lastHoveredObject = hoverHandler;
                }

                // Smooth scroll hovered ScrollRects with thumbstick Y in UI
                float scrollY = 0f;
                if (_device.isValid && _device.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 axis))
                {
                    scrollY = axis.y;
                }
                else if (_cachedThumbstickControl != null)
                {
                    scrollY = _cachedThumbstickControl.ReadValue().y;
                }

                float scrollDeadzone = VRConfig.ThumbstickDeadzone != null
                    ? Mathf.Clamp(VRConfig.ThumbstickDeadzone.Value, 0f, 0.9f)
                    : DefaultStickDeadzone;

                if (Mathf.Abs(scrollY) > scrollDeadzone)
                {
                    float scaled = Mathf.Sign(scrollY) * ((Mathf.Abs(scrollY) - scrollDeadzone) / (1f - scrollDeadzone));
                    pointerData.scrollDelta = new Vector2(0f, scaled * UiStickScrollSpeed * Time.unscaledDeltaTime);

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

                        if (EventSystem.current != null)
                        {
                            EventSystem.current.SetSelectedGameObject(_currentPressedObject, pointerData);
                        }
                    }
                }
                else if (triggerPressed && _wasTriggerPressed)
                {
                    // Dragging for sliders and scrollbars with VrDragThreshold
                    if (_currentDragObject != null)
                    {
                        float threshold = VRConfig.VrDragThreshold != null ? VRConfig.VrDragThreshold.Value : VrDragThresholdPixels;
                        if (!_isDragging && (pointerData.position - pointerData.pressPosition).sqrMagnitude >= threshold * threshold)
                        {
                            ExecuteEvents.Execute(_currentDragObject, pointerData, ExecuteEvents.beginDragHandler);
                            _isDragging = true;
                            pointerData.dragging = true;
                        }

                        if (_isDragging)
                        {
                            ExecuteEvents.Execute(_currentDragObject, pointerData, ExecuteEvents.dragHandler);
                        }
                    }
                }
                else if (!triggerPressed && _wasTriggerPressed)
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

                        // Trigger click only if NOT dragged and clickHandler matches the pressed click object
                        if (!wasDragging && _currentClickObject != null)
                        {
                            var clickHandler = currentHover != null ? ExecuteEvents.GetEventHandler<IPointerClickHandler>(currentHover) : null;
                            if (clickHandler == _currentClickObject || (clickHandler != null && (clickHandler.transform.IsChildOf(_currentClickObject.transform) || _currentClickObject.transform.IsChildOf(clickHandler.transform))))
                            {
                                ExecuteEvents.Execute(_currentClickObject, pointerData, ExecuteEvents.pointerClickHandler);
                            }
                        }

                        _currentPressedObject = null;
                    }

                    _currentClickObject = null;
                    _currentDragObject = null;
                }
            }
        }

        private void ReleaseHoverAndPress()
        {
            if (_wasTriggerPressed)
            {
                _wasTriggerPressed = false;
                if (EventSystem.current != null)
                {
                    var pointerData = GetOrCreatePointerData(EventSystem.current);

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
                    }
                }
                _currentPressedObject = null;
                _currentClickObject = null;
                _currentDragObject = null;
            }

            if (_lastHoveredObject != null && EventSystem.current != null)
            {
                var pointerData = GetOrCreatePointerData(EventSystem.current);
                ExecuteEvents.Execute(_lastHoveredObject, pointerData, ExecuteEvents.pointerExitHandler);
                _lastHoveredObject = null;
            }
        }

        private static bool TryRaycastCanvas(Ray ray, Canvas canvas, RectTransform? rect, out float enter, out Vector3 worldPt, out Vector2 localPt)
        {
            enter = 0f;
            worldPt = Vector3.zero;
            localPt = Vector2.zero;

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
                    localPt = (Vector2)lPt;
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
    }
}
