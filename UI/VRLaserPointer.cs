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
        private GameObject? _currentDragObject;
        private GameObject? _lastHoveredObject;
        private EventSystem? _cachedEventSystem;
        private PointerEventData? _cachedPointerData;

        private Transform? _currentOrigin;
        private float _lastHitDistance = 2.5f;

        // Cached InputSystem controller controls
        private UnityEngine.InputSystem.XR.XRController? _cachedXrController;
        private UnityEngine.InputSystem.Controls.ButtonControl? _cachedTriggerControl;
        private UnityEngine.InputSystem.Controls.ButtonControl? _cachedPrimaryControl;

        /// <summary>
        /// Optional specific tip or pointer origin transform to shoot the laser from.
        /// </summary>
        public Transform? RayOrigin { get; set; }

        private static readonly List<RaycastResult> s_RaycastResults = new List<RaycastResult>(32);
        private static readonly List<InputDevice> s_DeviceBuffer = new List<InputDevice>(4);
        private static readonly List<Selectable> s_SelectableBuffer = new List<Selectable>(32);
        private static float s_LastFallbackScanTime = float.NegativeInfinity;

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
                        if (_laserMaterial.HasProperty("_Color")) _laserMaterial.SetColor("_Color", VRConfig.CursorColor.Value);
                        if (_laserMaterial.HasProperty("_BaseColor")) _laserMaterial.SetColor("_BaseColor", VRConfig.CursorColor.Value);
                        _laserMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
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
            VRVirtualCursor.LaserTargetCanvas = null;
            VRVirtualCursor.LaserLocalPositionOverride = null;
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

                VRVirtualCursor.LaserTargetCanvas = null;
                VRVirtualCursor.LaserLocalPositionOverride = null;
                ReleaseHoverAndPress();
                return;
            }

            // Determine origin for the laser:
            // 1. If right hand controller is tracked, use RayOrigin / transform
            // 2. Fallback to Camera if controller tracking is not active yet (gaze laser)
            bool isTracked = (_node == XRNode.RightHand) ? VRControllerManager.IsRightHandTracked : VRControllerManager.IsLeftHandTracked;

            Transform origin = transform;
            if (isTracked && RayOrigin != null && RayOrigin.gameObject.activeInHierarchy)
            {
                origin = RayOrigin;
            }
            else if (!isTracked)
            {
                Camera? cam = VRUIManager.GetActiveCamera() ?? Camera.main;
                if (cam != null)
                {
                    origin = cam.transform;
                }
            }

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
                        if (enter < closestDist)
                        {
                            closestDist = enter;
                            hitCanvas = canvas;
                            bestHitWorld = worldPt;
                            bestHitLocal = localPt;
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
                    if (canvas.name.IndexOf("HUD", StringComparison.OrdinalIgnoreCase) >= 0 && !VRUIManager.IsIntroScene) continue;

                    if (TryRaycastCanvas(ray, canvas, null, out float enter, out Vector3 worldPt, out Vector2 localPt))
                    {
                        if (enter < closestDist)
                        {
                            closestDist = enter;
                            hitCanvas = canvas;
                            bestHitWorld = worldPt;
                            bestHitLocal = localPt;
                        }
                    }
                }
            }

            if (hitCanvas != null)
            {
                hitDistance = closestDist;
                VRVirtualCursor.LaserTargetCanvas = hitCanvas;
                VRVirtualCursor.LaserLocalPositionOverride = bestHitLocal;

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
                VRVirtualCursor.LaserTargetCanvas = null;
                VRVirtualCursor.LaserLocalPositionOverride = null;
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
                        _cachedXrController = (_node == XRNode.RightHand)
                            ? UnityEngine.InputSystem.XR.XRController.rightHand
                            : UnityEngine.InputSystem.XR.XRController.leftHand;

                        if (_cachedXrController != null)
                        {
                            _cachedTriggerControl = _cachedXrController.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("trigger")
                                                 ?? _cachedXrController.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("triggerButton");
                            _cachedPrimaryControl = _cachedXrController.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("primaryButton");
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

                // Handle Trigger Down / Drag / Up
                if (triggerPressed && !_wasTriggerPressed)
                {
                    _wasTriggerPressed = true;
                    if (currentHover != null)
                    {
                        _currentPressedObject = ExecuteEvents.GetEventHandler<IPointerDownHandler>(currentHover)
                                             ?? ExecuteEvents.GetEventHandler<IPointerClickHandler>(currentHover)
                                             ?? currentHover;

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
                    // Dragging for sliders and scrollbars with pixelDragThreshold
                    if (_currentDragObject != null)
                    {
                        float threshold = EventSystem.current != null ? EventSystem.current.pixelDragThreshold : 5f;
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

                        // Trigger click only if NOT dragged and cursor is still hovering the pressed element or its child/parent
                        if (!wasDragging && currentHover != null)
                        {
                            var clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(currentHover);
                            if (clickHandler != null && (_currentPressedObject == clickHandler || clickHandler.transform.IsChildOf(_currentPressedObject.transform) || _currentPressedObject.transform.IsChildOf(clickHandler.transform)))
                            {
                                ExecuteEvents.Execute(clickHandler, pointerData, ExecuteEvents.pointerClickHandler);
                            }
                        }

                        _currentPressedObject = null;
                    }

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
    }
}
