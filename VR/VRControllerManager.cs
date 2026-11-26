using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Manages loading and rendering VR controllers (Generic_L and Generic_R)
    /// with sub-frame Application.onBeforeRender low-latency pose tracking.
    /// In gameplay, controllers are visible only when interacting with menus/windows.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class VRControllerManager : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _managerGo;
        private static VRControllerManager? _instance;
        private static AssetBundle? _controllerBundle;
        private static Material? s_FallbackSharedMaterial;

        public static Transform? LeftControllerTransform => _instance?._leftControllerTransform;
        public static Transform? RightControllerTransform => _instance?._rightControllerTransform;
        public static InputDevice LeftDevice => _instance != null ? _instance._leftDevice : default;
        public static InputDevice RightDevice => _instance != null ? _instance._rightDevice : default;

        // Tracking targets (driven by OpenXR poses)
        private Transform? _leftControllerTransform;
        private Transform? _rightControllerTransform;

        // Cached InputDevices
        private InputDevice _leftDevice;
        private InputDevice _rightDevice;

        // Visual instances (loaded from AssetBundle)
        private GameObject? _leftVisualInstance;
        private GameObject? _rightVisualInstance;

        // Pointer origins for UI raycasting
        public Transform? LeftPointerOrigin { get; private set; }
        public Transform? RightPointerOrigin { get; private set; }
        public static Transform? LeftPointerOriginTransform => _instance?.LeftPointerOrigin;

        public static bool IsLeftHandTracked { get; private set; }
        public static bool IsRightHandTracked { get; private set; }

        private bool _hasLoggedSpawn;
        private bool _hasLoggedLeftTracking;
        private bool _hasLoggedRightTracking;
        private bool _hasLoggedDevices;

        public static readonly Vector3 LeftRestPosition = new Vector3(-0.2f, -0.15f, 0.45f);
        public static readonly Vector3 RightRestPosition = new Vector3(0.2f, -0.15f, 0.45f);
        public static readonly Quaternion RestRotation = Quaternion.Euler(15f, 0f, 0f);

        private static readonly List<InputDevice> s_DeviceBuffer = new List<InputDevice>(4);
        private static readonly List<XRNodeState> s_NodeStateBuffer = new List<XRNodeState>(8);

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            _log.LogInfo("[VRControllerManager] Initializing VR Controller Manager...");

            if (_managerGo == null)
            {
                _managerGo = new GameObject("VRControllerManager");
                DontDestroyOnLoad(_managerGo);
                var manager = _managerGo.AddComponent<VRControllerManager>();
                _instance = manager;
                manager.InitInternal();
            }

            _log.LogInfo("[VRControllerManager] VR Controller Manager initialized!");
        }

        public static void Shutdown()
        {
            _instance = null;
            if (_managerGo != null)
            {
                Destroy(_managerGo);
                _managerGo = null;
            }

            if (_controllerBundle != null)
            {
                _controllerBundle.Unload(true);
                _controllerBundle = null;
            }

            if (s_FallbackSharedMaterial != null)
            {
                Destroy(s_FallbackSharedMaterial);
                s_FallbackSharedMaterial = null;
            }
        }

        private void InitInternal()
        {
            LoadAssetBundle();

            SceneManager.sceneLoaded += OnSceneLoaded;
            InputDevices.deviceConnected += OnDeviceConnected;
            InputDevices.deviceDisconnected += OnDeviceDisconnected;
            VRCameraController.OnRigChanged += OnRigChanged;

            AcquireDevices();
            SetupTrackingHierarchy();
            SpawnControllers();
            StartCoroutine(DelayedDeviceDiagnostics());
        }

        private void OnRigChanged(Transform newRig)
        {
            if (_leftControllerTransform != null && newRig != null)
            {
                _leftControllerTransform.SetParent(newRig, false);
            }
            if (_rightControllerTransform != null && newRig != null)
            {
                _rightControllerTransform.SetParent(newRig, false);
            }

            UpdateRigLight(newRig);
        }

        private void UpdateRigLight(Transform? rig)
        {
            if (rig == null) return;

            var rigLight = rig.Find("VR_RigLight")?.gameObject;
            if (rigLight == null && VRUIManager.IsIntroScene)
            {
                var lightGo = new GameObject("VR_RigLight");
                lightGo.transform.SetParent(rig, false);
                lightGo.transform.localPosition = new Vector3(0f, 0.25f, -0.1f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.range = 5.0f;
                light.intensity = 1.5f;
                light.color = new Color(0.95f, 0.95f, 1.0f);
                light.shadows = LightShadows.None;
                light.cullingMask = ~0;
                rigLight = lightGo;
                _log?.LogInfo("[VRControllerManager] Added VR_RigLight point light to illuminate controllers in dark menus.");
            }

            if (rigLight != null)
            {
                rigLight.SetActive(VRUIManager.IsIntroScene);
            }
        }

        private IEnumerator DelayedDeviceDiagnostics()
        {
            yield return new WaitForSeconds(2.0f);
            LogAllDevices();
        }

        private void LogAllDevices()
        {
            if (_hasLoggedDevices) return;
            _hasLoggedDevices = true;

            var devices = new List<InputDevice>();
            InputDevices.GetDevices(devices);
            _log?.LogDebug($"[VRControllerManager] Discovered {devices.Count} InputDevices via UnityEngine.XR.InputDevices:");
            for (int i = 0; i < devices.Count; i++)
            {
                var d = devices[i];
                _log?.LogDebug($"  [{i}] '{d.name}' | Role: {d.characteristics} | Valid: {d.isValid} | Manufacturer: '{d.manufacturer}' | Serial: '{d.serialNumber}'");
            }

            var nodeStates = new List<XRNodeState>();
            InputTracking.GetNodeStates(nodeStates);
            _log?.LogDebug($"[VRControllerManager] Discovered {nodeStates.Count} XRNodeStates via InputTracking:");
            for (int i = 0; i < nodeStates.Count; i++)
            {
                var ns = nodeStates[i];
                _log?.LogDebug($"  [{i}] Node: {ns.nodeType} | Tracked: {ns.tracked}");
            }

            try
            {
                var isDevices = UnityEngine.InputSystem.InputSystem.devices;
                _log?.LogDebug($"[VRControllerManager] Discovered {isDevices.Count} InputSystem devices:");
                for (int i = 0; i < isDevices.Count; i++)
                {
                    var d = isDevices[i];
                    _log?.LogDebug($"  [{i}] Device: '{d.name}' | Layout: '{d.layout}' | Id: {d.deviceId} | Enabled: {d.enabled}");
                }
            }
            catch (Exception ex)
            {
                _log?.LogDebug($"[VRControllerManager] Could not enumerate InputSystem devices: {ex.Message}");
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            InputDevices.deviceConnected -= OnDeviceConnected;
            InputDevices.deviceDisconnected -= OnDeviceDisconnected;
            VRCameraController.OnRigChanged -= OnRigChanged;
            if (_instance == this) _instance = null;
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRenderPoses;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRenderPoses;
        }

        private void LoadAssetBundle()
        {
            if (_controllerBundle != null)
                return;

            string pluginDir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location) ?? string.Empty;
            string bundlePath = Path.Combine(pluginDir, "theplanetvrafter_controllers");

            if (!File.Exists(bundlePath))
            {
                string subPath = Path.Combine(pluginDir, "Assets", "theplanetvrafter_controllers");
                if (File.Exists(subPath))
                {
                    bundlePath = subPath;
                }
            }

            if (File.Exists(bundlePath))
            {
                try
                {
                    _controllerBundle = AssetBundle.LoadFromFile(bundlePath);
                    if (_controllerBundle != null)
                    {
                        _log?.LogInfo($"[VRControllerManager] Loaded controller AssetBundle successfully from: {bundlePath}");
                        string[] assetNames = _controllerBundle.GetAllAssetNames();
                        _log?.LogInfo($"[VRControllerManager] AssetBundle contains {assetNames.Length} assets: [{string.Join(", ", assetNames)}]");
                    }
                    else
                    {
                        _log?.LogError($"[VRControllerManager] AssetBundle.LoadFromFile returned null for: {bundlePath}");
                    }
                }
                catch (Exception ex)
                {
                    _log?.LogError($"[VRControllerManager] Failed loading AssetBundle: {ex.Message}\n{ex.StackTrace}");
                }
            }
            else
            {
                _log?.LogWarning($"[VRControllerManager] AssetBundle not found at '{bundlePath}'. Procedural fallback will be used.");
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _log?.LogInfo($"[VRControllerManager] Scene loaded: '{scene.name}'");

            SetupTrackingHierarchy();
            UpdateRigLight(VRCameraController.ActiveRig);
        }

        private void SetupTrackingHierarchy()
        {
            Transform? rigTransform = VRCameraController.ActiveRig;

            // Create Left Hand tracking target with natural resting position
            if (_leftControllerTransform == null)
            {
                var leftGo = new GameObject("VR_LeftController_Target");
                _leftControllerTransform = leftGo.transform;
                _leftControllerTransform.localPosition = LeftRestPosition;
                _leftControllerTransform.localRotation = RestRotation;
            }
            if (rigTransform != null && _leftControllerTransform.parent != rigTransform)
            {
                _leftControllerTransform.SetParent(rigTransform, false);
            }

            // Create Right Hand tracking target with natural resting position
            if (_rightControllerTransform == null)
            {
                var rightGo = new GameObject("VR_RightController_Target");
                _rightControllerTransform = rightGo.transform;
                _rightControllerTransform.localPosition = RightRestPosition;
                _rightControllerTransform.localRotation = RestRotation;
            }
            if (rigTransform != null && _rightControllerTransform.parent != rigTransform)
            {
                _rightControllerTransform.SetParent(rigTransform, false);
            }

            // Attach VRLaserPointer to Right Controller tracking target (initialize only on first add)
            if (!_rightControllerTransform.TryGetComponent<VRLaserPointer>(out var laser))
            {
                laser = _rightControllerTransform.gameObject.AddComponent<VRLaserPointer>();
                laser.Initialize(XRNode.RightHand, _log);
            }

            if (RightPointerOrigin != null)
            {
                laser.RayOrigin = RightPointerOrigin;
            }

            UpdateRigLight(rigTransform);
        }

        private void SpawnControllers()
        {
            if (_leftVisualInstance == null && _leftControllerTransform != null)
            {
                _leftVisualInstance = InstantiateControllerModel("Generic_L", _leftControllerTransform, true);
            }

            if (_rightVisualInstance == null && _rightControllerTransform != null)
            {
                _rightVisualInstance = InstantiateControllerModel("Generic_R", _rightControllerTransform, false);
            }

            if (!_hasLoggedSpawn && _leftVisualInstance != null && _rightVisualInstance != null)
            {
                _hasLoggedSpawn = true;
                _log?.LogInfo("[VRControllerManager] Successfully spawned Generic_L and Generic_R controller models.");
            }
        }

        private GameObject InstantiateControllerModel(string prefabName, Transform parent, bool isLeft)
        {
            GameObject? prefab = null;

            if (_controllerBundle != null)
            {
                // Try direct name match first
                prefab = _controllerBundle.LoadAsset<GameObject>(prefabName);

                // If null, search through all asset names in bundle
                if (prefab == null)
                {
                    string[] assetNames = _controllerBundle.GetAllAssetNames();
                    for (int i = 0; i < assetNames.Length; i++)
                    {
                        string asset = assetNames[i];
                        if (asset.IndexOf(prefabName, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            prefab = _controllerBundle.LoadAsset<GameObject>(asset);
                            if (prefab != null) break;
                        }
                    }
                }
            }

            GameObject instance;
            if (prefab != null)
            {
                instance = Instantiate(prefab, parent, false);
                instance.name = prefabName;
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;

                // Bind native URP shader and guarantee visibility
                VRShaderFixup.FixupMaterials(instance);

                // Cache or create PointerOrigin
                Transform? pointer = instance.transform.Find("PointerOrigin");
                if (pointer == null)
                {
                    foreach (var t in instance.GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name.Equals("PointerOrigin", StringComparison.OrdinalIgnoreCase))
                        {
                            pointer = t;
                            break;
                        }
                    }
                }

                if (pointer == null)
                {
                    var pGo = new GameObject("PointerOrigin");
                    pGo.transform.SetParent(instance.transform, false);
                    pGo.transform.localPosition = new Vector3(0f, -0.005f, 0.03f);
                    pGo.transform.localRotation = Quaternion.Euler(15f, 0f, 0f);
                    pointer = pGo.transform;
                }

                if (isLeft)
                {
                    LeftPointerOrigin = pointer;
                }
                else
                {
                    RightPointerOrigin = pointer;
                    if (_rightControllerTransform != null)
                    {
                        var laser = _rightControllerTransform.GetComponent<VRLaserPointer>();
                        if (laser != null) laser.RayOrigin = RightPointerOrigin;
                    }
                }

                _log?.LogInfo($"[VRControllerManager] Instantiated '{prefabName}' from AssetBundle. PointerOrigin: {(pointer != null ? "Found/Created" : "None")}");
            }
            else
            {
                // Fallback procedural handle
                instance = CreateProceduralFallback(prefabName, parent, isLeft);
                _log?.LogInfo($"[VRControllerManager] Created procedural fallback for '{prefabName}'.");
            }

            return instance;
        }

        private GameObject CreateProceduralFallback(string name, Transform parent, bool isLeft)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);

            var handle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            handle.transform.SetParent(root.transform, false);
            handle.transform.localScale = new Vector3(0.035f, 0.08f, 0.035f);
            handle.transform.localRotation = Quaternion.Euler(75f, 0f, 0f);
            handle.transform.localPosition = new Vector3(0f, -0.02f, 0.05f);

            var ring = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ring.transform.SetParent(root.transform, false);
            ring.transform.localScale = new Vector3(0.09f, 0.04f, 0.09f);
            ring.transform.localPosition = new Vector3(0f, 0.02f, 0.08f);

            // Remove colliders so they don't interfere with physics or raycasts
            foreach (var col in root.GetComponentsInChildren<Collider>(true))
            {
                Destroy(col);
            }

            // Share one cached material without leaking new Material allocations
            if (s_FallbackSharedMaterial == null)
            {
                var shader = VRShaderFixup.GetNativeUrpShader() ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (shader != null)
                {
                    s_FallbackSharedMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                }
            }

            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (s_FallbackSharedMaterial != null)
                {
                    r.sharedMaterial = s_FallbackSharedMaterial;
                }
            }

            VRShaderFixup.FixupMaterials(root);

            // Create PointerOrigin on fallback
            var pointerGo = new GameObject("PointerOrigin");
            pointerGo.transform.SetParent(root.transform, false);
            pointerGo.transform.localPosition = new Vector3(0f, 0.02f, 0.12f);
            pointerGo.transform.localRotation = Quaternion.Euler(17.5f, 0f, 0f);

            if (isLeft)
            {
                LeftPointerOrigin = pointerGo.transform;
            }
            else
            {
                RightPointerOrigin = pointerGo.transform;
                if (_rightControllerTransform != null)
                {
                    var laser = _rightControllerTransform.GetComponent<VRLaserPointer>();
                    if (laser != null) laser.RayOrigin = RightPointerOrigin;
                }
            }

            return root;
        }

        private void OnDeviceConnected(InputDevice device)
        {
            if ((device.characteristics & InputDeviceCharacteristics.Controller) != 0)
            {
                _log?.LogInfo($"[VRControllerManager] Controller device connected: '{device.name}' (characteristics: {device.characteristics})");
                AcquireDevices();
            }
        }

        private void OnDeviceDisconnected(InputDevice device)
        {
            if ((device.characteristics & InputDeviceCharacteristics.Controller) != 0)
            {
                _log?.LogInfo($"[VRControllerManager] Controller device disconnected: '{device.name}'");
                if (device == _leftDevice) _leftDevice = default;
                if (device == _rightDevice) _rightDevice = default;
            }
        }

        private void AcquireDevices()
        {
            if (!_leftDevice.isValid)
            {
                _leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                if (!_leftDevice.isValid)
                {
                    s_DeviceBuffer.Clear();
                    InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Controller, s_DeviceBuffer);
                    if (s_DeviceBuffer.Count > 0) _leftDevice = s_DeviceBuffer[0];
                }
            }

            if (!_rightDevice.isValid)
            {
                _rightDevice = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                if (!_rightDevice.isValid)
                {
                    s_DeviceBuffer.Clear();
                    InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller, s_DeviceBuffer);
                    if (s_DeviceBuffer.Count > 0) _rightDevice = s_DeviceBuffer[0];
                }
            }
        }

        private void Update()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
                return;

            Transform? rig = VRCameraController.ActiveRig;

            if (_leftControllerTransform == null || _rightControllerTransform == null ||
                (rig != null && _leftControllerTransform.parent != rig))
            {
                SetupTrackingHierarchy();
            }

            if (_leftVisualInstance == null || _rightVisualInstance == null)
            {
                SpawnControllers();
            }
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
                return;

            AcquireDevices();

            // Evaluate tracking poses
            bool leftTracked = TryReadNodePose(XRNode.LeftHand, _leftDevice, out Vector3 leftPos, out Quaternion leftRot, out bool lGotPos, out bool lGotRot);
            bool rightTracked = TryReadNodePose(XRNode.RightHand, _rightDevice, out Vector3 rightPos, out Quaternion rightRot, out bool rGotPos, out bool rGotRot);

            IsLeftHandTracked = leftTracked;
            IsRightHandTracked = rightTracked;

            if (_leftControllerTransform != null)
            {
                _leftControllerTransform.localPosition = lGotPos ? leftPos : LeftRestPosition;
                _leftControllerTransform.localRotation = lGotRot ? leftRot : RestRotation;
            }
            if (_rightControllerTransform != null)
            {
                _rightControllerTransform.localPosition = rGotPos ? rightPos : RightRestPosition;
                _rightControllerTransform.localRotation = rGotRot ? rightRot : RestRotation;
            }

            // Visible in intro menus, open inventory/crafting windows, or left hand while aiming teleport
            bool menuOpen = VRCanvasHandler.IsAnyWindowOrMenuOpen();
            bool showLeft = menuOpen || VRTeleportController.IsAiming;
            bool showRight = menuOpen;

            if (_leftVisualInstance != null && _leftVisualInstance.activeSelf != showLeft)
            {
                _leftVisualInstance.SetActive(showLeft);
            }
            if (_rightVisualInstance != null && _rightVisualInstance.activeSelf != showRight)
            {
                _rightVisualInstance.SetActive(showRight);
            }

            Vector3 posOff = VRConfig.ControllerPositionOffset.Value;
            Vector3 rotOff = VRConfig.ControllerRotationOffset.Value;

            if (_rightVisualInstance != null)
            {
                _rightVisualInstance.transform.localPosition = posOff;
                _rightVisualInstance.transform.localRotation = Quaternion.Euler(rotOff);
            }
            if (_leftVisualInstance != null)
            {
                _leftVisualInstance.transform.localPosition = new Vector3(-posOff.x, posOff.y, posOff.z);
                _leftVisualInstance.transform.localRotation = Quaternion.Euler(rotOff.x, -rotOff.y, -rotOff.z);
            }

            if (leftTracked && !_hasLoggedLeftTracking)
            {
                _hasLoggedLeftTracking = true;
                _log?.LogInfo($"[VRControllerManager] Active tracking established for Left Hand (pos: {leftPos}, rot: {leftRot.eulerAngles})");
            }

            if (rightTracked && !_hasLoggedRightTracking)
            {
                _hasLoggedRightTracking = true;
                _log?.LogInfo($"[VRControllerManager] Active tracking established for Right Hand (pos: {rightPos}, rot: {rightRot.eulerAngles})");
            }
        }

        /// <summary>
        /// Pure transform pose application executed right before GPU render for sub-frame latency.
        /// Zero allocations, zero SetActive calls, zero log operations.
        /// </summary>
        private void OnBeforeRenderPoses()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
                return;

            if (_leftControllerTransform != null)
            {
                if (TryReadNodePose(XRNode.LeftHand, _leftDevice, out Vector3 lPos, out Quaternion lRot, out bool lGotPos, out bool lGotRot))
                {
                    if (lGotPos) _leftControllerTransform.localPosition = lPos;
                    if (lGotRot) _leftControllerTransform.localRotation = lRot;
                }
            }

            if (_rightControllerTransform != null)
            {
                if (TryReadNodePose(XRNode.RightHand, _rightDevice, out Vector3 rPos, out Quaternion rRot, out bool rGotPos, out bool rGotRot))
                {
                    if (rGotPos) _rightControllerTransform.localPosition = rPos;
                    if (rGotRot) _rightControllerTransform.localRotation = rRot;
                }
            }
        }

        public static GameObject? LoadBundlePrefab(string prefabName)
        {
            if (_controllerBundle == null)
                return null;

            GameObject? prefab = _controllerBundle.LoadAsset<GameObject>(prefabName);
            if (prefab != null)
                return prefab;

            string[] assetNames = _controllerBundle.GetAllAssetNames();
            for (int i = 0; i < assetNames.Length; i++)
            {
                if (assetNames[i].IndexOf(prefabName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    prefab = _controllerBundle.LoadAsset<GameObject>(assetNames[i]);
                    if (prefab != null)
                        return prefab;
                }
            }

            return null;
        }

        public static bool TryReadNodePose(XRNode node, InputDevice device, out Vector3 pos, out Quaternion rot, out bool gotPos, out bool gotRot)
        {
            pos = Vector3.zero;
            rot = Quaternion.identity;
            gotPos = false;
            gotRot = false;

            // Tier 1: Cached InputDevice
            if (device.isValid)
            {
                bool isTracked = true;
                if (device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked))
                {
                    isTracked = tracked;
                }

                if (isTracked)
                {
                    if (device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 dp))
                    {
                        pos = dp;
                        gotPos = true;
                    }
                    if (device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion dr))
                    {
                        rot = dr;
                        gotRot = true;
                    }
                }
            }

            // Tier 2: XRController
            if (!gotPos || !gotRot)
            {
                var isCtrl = (node == XRNode.LeftHand)
                    ? UnityEngine.InputSystem.XR.XRController.leftHand
                    : UnityEngine.InputSystem.XR.XRController.rightHand;

                if (isCtrl != null)
                {
                    if (!gotPos && isCtrl.devicePosition != null)
                    {
                        var pVal = isCtrl.devicePosition.ReadValue();
                        if (pVal != Vector3.zero) { pos = pVal; gotPos = true; }
                    }
                    if (!gotRot && isCtrl.deviceRotation != null)
                    {
                        var rVal = isCtrl.deviceRotation.ReadValue();
                        if (rVal != Quaternion.identity) { rot = rVal; gotRot = true; }
                    }
                }
            }

            // Tier 3: Lazy native InputTracking.GetNodeStates
            if (!gotPos || !gotRot)
            {
                s_NodeStateBuffer.Clear();
                InputTracking.GetNodeStates(s_NodeStateBuffer);
                for (int i = 0; i < s_NodeStateBuffer.Count; i++)
                {
                    var state = s_NodeStateBuffer[i];
                    if (state.nodeType == node)
                    {
                        if (!gotPos && state.TryGetPosition(out Vector3 p))
                        {
                            pos = p;
                            gotPos = true;
                        }
                        if (!gotRot && state.TryGetRotation(out Quaternion r))
                        {
                            rot = r;
                            gotRot = true;
                        }
                        if (gotPos && gotRot) break;
                    }
                }
            }

            return gotPos || gotRot;
        }
    }
}
