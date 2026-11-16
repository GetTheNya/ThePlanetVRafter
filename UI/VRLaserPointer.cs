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
    /// Renders a visible 3D laser pointer beam from the VR controller and allows pointing
    /// and clicking at WorldSpace UI elements (menus, buttons, save slots, inventory)
    /// without needing a physical mouse.
    /// </summary>
    public class VRLaserPointer : MonoBehaviour
    {
        private ManualLogSource? _log;
        private LineRenderer? _line;
        private static Material? _laserMaterial;
        private XRNode _node = XRNode.RightHand;
        private InputDevice _device;
        private bool _wasTriggerPressed;
        private GameObject? _currentPressedObject;
        private GameObject? _lastHoveredObject;

        /// <summary>
        /// Optional specific tip or pointer origin transform to shoot the laser from.
        /// </summary>
        public Transform? RayOrigin { get; set; }

        private static readonly List<RaycastResult> s_RaycastResults = new List<RaycastResult>(32);
        private static readonly List<InputDevice> s_DeviceBuffer = new List<InputDevice>(4);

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
                        _laserMaterial = new Material(shader);
                        _laserMaterial.hideFlags = HideFlags.DontSave;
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
            // Show laser in Intro/Menus, or whenever a UI window/menu is open in gameplay
            bool isMenuOpen = VRUIManager.IsIntroScene || VRCanvasHandler.IsAnyWindowOrMenuOpen();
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
                // Fallback: If controller tracking is not active yet, shoot laser from headset/camera forward
                Camera? cam = VRUIManager.GetActiveCamera() ?? Camera.main;
                if (cam != null)
                {
                    origin = cam.transform;
                }
            }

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
            Vector3 endPos = startPos + origin.forward * 2.5f;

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
                    if (canvas == null || !canvas.gameObject.activeInHierarchy || !canvas.enabled) continue;
                    if (handler.IsHud && !VRUIManager.IsIntroScene) continue;

                    var rect = canvas.GetComponent<RectTransform>();
                    if (rect == null) continue;

                    // Two-sided plane raycast so normal direction never misses a hit
                    Plane plane = new Plane(rect.forward, rect.position);
                    float enter;
                    bool hitPlane = plane.Raycast(ray, out enter);
                    if (!hitPlane)
                    {
                        plane = new Plane(-rect.forward, rect.position);
                        hitPlane = plane.Raycast(ray, out enter);
                    }

                    if (hitPlane && enter > 0.05f && enter < closestDist)
                    {
                        Vector3 worldPt = ray.GetPoint(enter);
                        Vector3 localPt = rect.InverseTransformPoint(worldPt);
                        if (rect.rect.Contains((Vector2)localPt))
                        {
                            closestDist = enter;
                            hitCanvas = canvas;
                            bestHitWorld = worldPt;
                            bestHitLocal = (Vector2)localPt;
                        }
                    }
                }
            }
            else
            {
                var allCanvases = FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                for (int i = 0; i < allCanvases.Length; i++)
                {
                    var canvas = allCanvases[i];
                    if (canvas == null || !canvas.gameObject.activeInHierarchy || !canvas.enabled) continue;
                    if (canvas.renderMode != RenderMode.WorldSpace) continue;
                    if (canvas.name.Contains("HUD") && !VRUIManager.IsIntroScene) continue;

                    var rect = canvas.GetComponent<RectTransform>();
                    if (rect == null) continue;

                    Plane plane = new Plane(rect.forward, rect.position);
                    float enter;
                    bool hitPlane = plane.Raycast(ray, out enter);
                    if (!hitPlane)
                    {
                        plane = new Plane(-rect.forward, rect.position);
                        hitPlane = plane.Raycast(ray, out enter);
                    }

                    if (hitPlane && enter > 0.05f && enter < closestDist)
                    {
                        Vector3 worldPt = ray.GetPoint(enter);
                        Vector3 localPt = rect.InverseTransformPoint(worldPt);
                        if (rect.rect.Contains((Vector2)localPt))
                        {
                            closestDist = enter;
                            hitCanvas = canvas;
                            bestHitWorld = worldPt;
                            bestHitLocal = (Vector2)localPt;
                        }
                    }
                }
            }

            if (hitCanvas != null)
            {
                endPos = bestHitWorld;
                VRVirtualCursor.LaserTargetCanvas = hitCanvas;
                VRVirtualCursor.LaserLocalPositionOverride = bestHitLocal;

                Camera? eventCam = hitCanvas.worldCamera != null ? hitCanvas.worldCamera : Camera.main;
                Vector2 screenPos = eventCam != null ? (Vector2)eventCam.WorldToScreenPoint(bestHitWorld) : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

                ProcessUIEvents(hitCanvas, bestHitWorld, screenPos);
            }
            else
            {
                VRVirtualCursor.LaserTargetCanvas = null;
                VRVirtualCursor.LaserLocalPositionOverride = null;
                ReleaseHoverAndPress();
            }

            _line.SetPosition(0, startPos);
            _line.SetPosition(1, endPos);
        }

        private void ProcessUIEvents(Canvas hitCanvas, Vector3 bestHitWorld, Vector2 screenPos)
        {
            // Sync virtual mouse position for any script reading Mouse.current
            try
            {
                if (UnityEngine.InputSystem.Mouse.current != null)
                {
                    UnityEngine.InputSystem.Mouse.current.WarpCursorPosition(screenPos);
                    UnityEngine.InputSystem.LowLevel.InputState.Change(UnityEngine.InputSystem.Mouse.current.position, screenPos);
                }
            }
            catch {}

            // Check trigger or primary/secondary buttons on controller (InputDevice + InputSystem + Keyboard/Mouse fallback)
            bool triggerPressed = false;
            if (_device.isValid)
            {
                if (_device.TryGetFeatureValue(CommonUsages.triggerButton, out bool tb)) triggerPressed |= tb;
                if (_device.TryGetFeatureValue(CommonUsages.trigger, out float tv)) triggerPressed |= (tv > 0.5f);
                if (_device.TryGetFeatureValue(CommonUsages.primaryButton, out bool pb)) triggerPressed |= pb;
                if (_device.TryGetFeatureValue(CommonUsages.secondaryButton, out bool sb)) triggerPressed |= sb;
                if (_device.TryGetFeatureValue(CommonUsages.gripButton, out bool gb)) triggerPressed |= gb;
                if (_device.TryGetFeatureValue(CommonUsages.grip, out float gv)) triggerPressed |= (gv > 0.5f);
            }

            if (!triggerPressed)
            {
                try
                {
                    var isCtrl = (_node == XRNode.RightHand)
                        ? UnityEngine.InputSystem.XR.XRController.rightHand
                        : UnityEngine.InputSystem.XR.XRController.leftHand;
                    if (isCtrl != null)
                    {
                        var trigCtrl = isCtrl.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("trigger")
                                    ?? isCtrl.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("triggerButton");
                        if (trigCtrl != null && trigCtrl.isPressed) triggerPressed = true;

                        var primCtrl = isCtrl.TryGetChildControl<UnityEngine.InputSystem.Controls.ButtonControl>("primaryButton");
                        if (primCtrl != null && primCtrl.isPressed) triggerPressed = true;
                    }
                }
                catch {}
            }

            if (!triggerPressed)
            {
                if (UnityEngine.Input.GetMouseButton(0) ||
                    UnityEngine.Input.GetKey(KeyCode.Space) ||
                    UnityEngine.Input.GetKey(KeyCode.Return) ||
                    UnityEngine.Input.GetKey(KeyCode.KeypadEnter))
                {
                    triggerPressed = true;
                }
            }

            // Raycast UI via EventSystem
            if (EventSystem.current != null)
            {
                var pointerData = new PointerEventData(EventSystem.current)
                {
                    position = screenPos,
                    button = PointerEventData.InputButton.Left
                };

                s_RaycastResults.Clear();
                EventSystem.current.RaycastAll(pointerData, s_RaycastResults);
                GameObject? currentHover = s_RaycastResults.Count > 0 ? s_RaycastResults[0].gameObject : null;

                // Fallback: If EventSystem raycast yielded nothing (e.g. camera mismatch), check Selectable rects directly
                if (currentHover == null && hitCanvas != null)
                {
                    var selectables = hitCanvas.GetComponentsInChildren<Selectable>(false);
                    for (int s = 0; s < selectables.Length; s++)
                    {
                        var sel = selectables[s];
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
                }

                // Handle Hover (target handler for enter/exit to trigger button highlight animation)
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

                // Handle Trigger Down / Press
                if (triggerPressed && !_wasTriggerPressed)
                {
                    _wasTriggerPressed = true;
                    try
                    {
                        if (UnityEngine.InputSystem.Mouse.current != null)
                        {
                            UnityEngine.InputSystem.LowLevel.InputState.Change(UnityEngine.InputSystem.Mouse.current.leftButton, 1f);
                        }
                    }
                    catch {}

                    if (currentHover != null)
                    {
                        _currentPressedObject = ExecuteEvents.GetEventHandler<IPointerClickHandler>(currentHover)
                                             ?? ExecuteEvents.GetEventHandler<IPointerDownHandler>(currentHover)
                                             ?? currentHover;

                        ExecuteEvents.Execute(_currentPressedObject, pointerData, ExecuteEvents.pointerDownHandler);
                        if (EventSystem.current != null)
                        {
                            EventSystem.current.SetSelectedGameObject(_currentPressedObject, pointerData);
                        }
                    }
                }
                // Handle Trigger Up / Click
                else if (!triggerPressed && _wasTriggerPressed)
                {
                    _wasTriggerPressed = false;
                    try
                    {
                        if (UnityEngine.InputSystem.Mouse.current != null)
                        {
                            UnityEngine.InputSystem.LowLevel.InputState.Change(UnityEngine.InputSystem.Mouse.current.leftButton, 0f);
                        }
                    }
                    catch {}

                    if (_currentPressedObject != null)
                    {
                        ExecuteEvents.Execute(_currentPressedObject, pointerData, ExecuteEvents.pointerUpHandler);
                        ExecuteEvents.Execute(_currentPressedObject, pointerData, ExecuteEvents.pointerClickHandler);
                        ExecuteEvents.Execute(_currentPressedObject, pointerData, ExecuteEvents.submitHandler);
                        _currentPressedObject = null;
                    }
                }
            }
        }

        private void ReleaseHoverAndPress()
        {
            if (_wasTriggerPressed)
            {
                _wasTriggerPressed = false;
                try
                {
                    if (UnityEngine.InputSystem.Mouse.current != null)
                    {
                        UnityEngine.InputSystem.LowLevel.InputState.Change(UnityEngine.InputSystem.Mouse.current.leftButton, 0f);
                    }
                }
                catch {}

                if (EventSystem.current != null && _currentPressedObject != null)
                {
                    var pointerData = new PointerEventData(EventSystem.current);
                    ExecuteEvents.Execute(_currentPressedObject, pointerData, ExecuteEvents.pointerUpHandler);
                    _currentPressedObject = null;
                }
            }

            if (_lastHoveredObject != null && EventSystem.current != null)
            {
                var pointerData = new PointerEventData(EventSystem.current);
                ExecuteEvents.Execute(_lastHoveredObject, pointerData, ExecuteEvents.pointerExitHandler);
                _lastHoveredObject = null;
            }
        }

        private void OnDisable()
        {
            ReleaseHoverAndPress();
            if (_line != null)
                _line.enabled = false;
        }
    }
}
