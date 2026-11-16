using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.SpatialTracking;
using UnityEngine.XR;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Manages loading and rendering VR controllers (Generic_L and Generic_R)
    /// in the game menus with sub-frame Application.onBeforeRender low-latency pose tracking.
    /// In gameplay, controllers are hidden so the in-game multitool can take over.
    /// </summary>
    public class VRControllerManager : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _managerGo;
        private static VRControllerManager? _instance;
        private static AssetBundle? _controllerBundle;

        // Tracking targets (driven by OpenXR poses)
        private Transform? _leftControllerTransform;
        private Transform? _rightControllerTransform;

        // Visual instances (loaded from AssetBundle)
        private GameObject? _leftVisualInstance;
        private GameObject? _rightVisualInstance;

        // Optional pointer origins for future UI raycasting
        public Transform? LeftPointerOrigin { get; private set; }
        public Transform? RightPointerOrigin { get; private set; }

        public static bool IsLeftHandTracked { get; private set; }
        public static bool IsRightHandTracked { get; private set; }

        private bool _isInMenu = true;
        private bool _hasLoggedSpawn;
        private bool _hasLoggedLeftTracking;
        private bool _hasLoggedRightTracking;
        private bool _hasLoggedDevices;

        public static readonly Vector3 LeftRestPosition = new Vector3(-0.2f, -0.15f, 0.45f);
        public static readonly Vector3 RightRestPosition = new Vector3(0.2f, -0.15f, 0.45f);
        public static readonly Quaternion RestRotation = Quaternion.Euler(15f, 0f, 0f);

        private static readonly System.Collections.Generic.List<InputDevice> s_DeviceBuffer = new System.Collections.Generic.List<InputDevice>(4);
        private static readonly System.Collections.Generic.List<XRNodeState> s_NodeStateBuffer = new System.Collections.Generic.List<XRNodeState>(8);

        public static void Initialize(MonoBehaviour host, ManualLogSource log)
        {
            _log = log;
            _log.LogInfo("[VRControllerManager] Initializing VR Controller Manager...");

            if (_managerGo == null)
            {
                _managerGo = new GameObject("VRControllerManager");
                DontDestroyOnLoad(_managerGo);
                _instance = _managerGo.AddComponent<VRControllerManager>();
                _instance.InitInternal();
            }

            _log.LogInfo("[VRControllerManager] VR Controller Manager initialized!");
        }

        public static void Shutdown()
        {
            if (_managerGo != null)
            {
                Destroy(_managerGo);
                _managerGo = null;
                _instance = null;
            }

            if (_controllerBundle != null)
            {
                _controllerBundle.Unload(true);
                _controllerBundle = null;
            }
        }

        private void InitInternal()
        {
            LoadAssetBundle();

            SceneManager.sceneLoaded += OnSceneLoaded;
            InputDevices.deviceConnected += OnDeviceConnected;
            InputDevices.deviceDisconnected += OnDeviceDisconnected;

            _isInMenu = VRUIManager.IsIntroScene;
            SetupTrackingHierarchy();
            SpawnControllers();
            StartCoroutine(DelayedDeviceDiagnostics());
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
            _log?.LogInfo($"[VRControllerManager] Discovered {devices.Count} InputDevices via UnityEngine.XR.InputDevices:");
            for (int i = 0; i < devices.Count; i++)
            {
                var d = devices[i];
                _log?.LogInfo($"  [{i}] '{d.name}' | Role: {d.characteristics} | Valid: {d.isValid} | Manufacturer: '{d.manufacturer}' | Serial: '{d.serialNumber}'");
            }

            var nodeStates = new List<XRNodeState>();
            InputTracking.GetNodeStates(nodeStates);
            _log?.LogInfo($"[VRControllerManager] Discovered {nodeStates.Count} XRNodeStates via InputTracking:");
            for (int i = 0; i < nodeStates.Count; i++)
            {
                var ns = nodeStates[i];
                _log?.LogInfo($"  [{i}] Node: {ns.nodeType} | Tracked: {ns.tracked}");
            }

            try
            {
                var isDevices = UnityEngine.InputSystem.InputSystem.devices;
                _log?.LogInfo($"[VRControllerManager] Discovered {isDevices.Count} InputSystem devices:");
                for (int i = 0; i < isDevices.Count; i++)
                {
                    var d = isDevices[i];
                    _log?.LogInfo($"  [{i}] Device: '{d.name}' | Layout: '{d.layout}' | Id: {d.deviceId} | Enabled: {d.enabled}");
                }
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"[VRControllerManager] Could not enumerate InputSystem devices: {ex.Message}");
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            InputDevices.deviceConnected -= OnDeviceConnected;
            InputDevices.deviceDisconnected -= OnDeviceDisconnected;
        }

        private void OnEnable()
        {
            Application.onBeforeRender += UpdateHandPoses;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= UpdateHandPoses;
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
            _isInMenu = VRUIManager.IsIntroScene;
            _log?.LogInfo($"[VRControllerManager] Scene loaded: '{scene.name}' (IsMenu: {_isInMenu})");

            if (_isInMenu)
            {
                SetupTrackingHierarchy();
                SetVisualsActive(true);
            }
            else
            {
                // In gameplay, hide menu controllers so multitool takes over
                SetVisualsActive(false);
            }
        }

        private void SetupTrackingHierarchy()
        {
            Camera? cam = VRUIManager.GetActiveCamera() ?? Camera.main;
            if (cam == null)
                return;

            // Ensure camera has a tracking origin parent (VRMenuRig or VRCameraRig)
            Transform? rigTransform = cam.transform.parent;
            if (rigTransform == null || (rigTransform.name != "VRMenuRig" && rigTransform.name != "VRCameraRig"))
            {
                var menuRig = new GameObject("VRMenuRig");
                menuRig.transform.position = cam.transform.position;
                menuRig.transform.rotation = cam.transform.rotation;
                cam.transform.SetParent(menuRig.transform, false);
                cam.transform.localPosition = Vector3.zero;
                cam.transform.localRotation = Quaternion.identity;
                rigTransform = menuRig.transform;
                _log?.LogInfo($"[VRControllerManager] Wrapped menu camera '{cam.name}' in VRMenuRig tracking origin at {menuRig.transform.position}");
            }

            if (!cam.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker = cam.gameObject.AddComponent<VRHeadTracker>();
                tracker.Initialize(_log);
            }

            // Ensure rig has a soft illumination light so controllers and hands are visible in dark space
            var rigLight = rigTransform.Find("VR_RigLight")?.gameObject;
            if (rigLight == null)
            {
                var lightGo = new GameObject("VR_RigLight");
                lightGo.transform.SetParent(rigTransform, false);
                lightGo.transform.localPosition = new Vector3(0f, 0.25f, -0.1f);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.range = 5.0f;
                light.intensity = 1.5f;
                light.color = new Color(0.95f, 0.95f, 1.0f);
                light.shadows = LightShadows.None;
                light.cullingMask = ~0;
                _log?.LogInfo("[VRControllerManager] Added VR_RigLight point light to illuminate controllers in dark environments.");
            }

            // Create Left Hand tracking target with TrackedPoseDriver and natural resting position
            if (_leftControllerTransform == null)
            {
                var leftGo = new GameObject("VR_LeftController_Target");
                _leftControllerTransform = leftGo.transform;
                _leftControllerTransform.localPosition = LeftRestPosition;
                _leftControllerTransform.localRotation = RestRotation;

                var leftDriver = leftGo.AddComponent<TrackedPoseDriver>();
                leftDriver.SetPoseSource(TrackedPoseDriver.DeviceType.GenericXRController, TrackedPoseDriver.TrackedPose.LeftPose);
                leftDriver.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
                leftDriver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
            }
            if (_leftControllerTransform.parent != rigTransform)
            {
                _leftControllerTransform.SetParent(rigTransform, false);
            }

            // Create Right Hand tracking target with TrackedPoseDriver and natural resting position
            if (_rightControllerTransform == null)
            {
                var rightGo = new GameObject("VR_RightController_Target");
                _rightControllerTransform = rightGo.transform;
                _rightControllerTransform.localPosition = RightRestPosition;
                _rightControllerTransform.localRotation = RestRotation;

                var rightDriver = rightGo.AddComponent<TrackedPoseDriver>();
                rightDriver.SetPoseSource(TrackedPoseDriver.DeviceType.GenericXRController, TrackedPoseDriver.TrackedPose.RightPose);
                rightDriver.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
                rightDriver.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
            }
            if (_rightControllerTransform.parent != rigTransform)
            {
                _rightControllerTransform.SetParent(rigTransform, false);
            }

            // Attach VRLaserPointer to Right Controller tracking target
            var laser = _rightControllerTransform.GetComponent<VRLaserPointer>()
                     ?? _rightControllerTransform.gameObject.AddComponent<VRLaserPointer>();
            laser.Initialize(XRNode.RightHand, _log);
            if (RightPointerOrigin != null)
            {
                laser.RayOrigin = RightPointerOrigin;
            }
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
                    pGo.transform.localPosition = new Vector3(0f, 0.02f, 0.12f);
                    pGo.transform.localRotation = Quaternion.Euler(17.5f, 0f, 0f);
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
            }
        }

        private void OnDeviceDisconnected(InputDevice device)
        {
            if ((device.characteristics & InputDeviceCharacteristics.Controller) != 0)
            {
                _log?.LogInfo($"[VRControllerManager] Controller device disconnected: '{device.name}'");
            }
        }

        private void Update()
        {
            Camera? cam = VRUIManager.GetActiveCamera() ?? Camera.main;
            Transform? rig = cam != null ? cam.transform.parent : null;

            // Ensure hierarchy and controllers are ready and parented to the active camera rig
            if (_leftControllerTransform == null || _rightControllerTransform == null ||
                _leftControllerTransform.parent == null || (rig != null && _leftControllerTransform.parent != rig))
            {
                SetupTrackingHierarchy();
            }

            if (_leftVisualInstance == null || _rightVisualInstance == null)
            {
                SpawnControllers();
            }

            UpdateHandPoses();
        }

        private void LateUpdate()
        {
            UpdateHandPoses();
        }

        private void UpdateHandPoses()
        {
            UpdateNodePose(XRNode.LeftHand, _leftControllerTransform, _leftVisualInstance);
            UpdateNodePose(XRNode.RightHand, _rightControllerTransform, _rightVisualInstance);
        }

        private void UpdateNodePose(XRNode node, Transform? target, GameObject? visualInstance)
        {
            if (target == null)
                return;

            bool gotPos = false;
            bool gotRot = false;
            Vector3 pos = Vector3.zero;
            Quaternion rot = Quaternion.identity;

            // Check if TrackedPoseDriver has actively updated the target transform away from default rest pose
            Vector3 restPos = (node == XRNode.LeftHand) ? LeftRestPosition : RightRestPosition;
            if (target.localPosition != restPos && target.localPosition != Vector3.zero)
            {
                gotPos = true;
                pos = target.localPosition;
            }
            if (target.localRotation != RestRotation && target.localRotation != Quaternion.identity)
            {
                gotRot = true;
                rot = target.localRotation;
            }

            // Tier 1: Query InputDevice at node
            var device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid)
            {
                // Tier 2: Query by characteristics
                var chars = (node == XRNode.LeftHand)
                    ? (InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Controller)
                    : (InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller);
                s_DeviceBuffer.Clear();
                InputDevices.GetDevicesWithCharacteristics(chars, s_DeviceBuffer);
                if (s_DeviceBuffer.Count > 0)
                {
                    device = s_DeviceBuffer[0];
                }
            }

            if (device.isValid)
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

            // Tier 0: Check UnityEngine.InputSystem.XR.XRController
            if (!gotPos || !gotRot)
            {
                var inputSystemCtrl = (node == XRNode.LeftHand)
                    ? UnityEngine.InputSystem.XR.XRController.leftHand
                    : UnityEngine.InputSystem.XR.XRController.rightHand;

                if (inputSystemCtrl != null)
                {
                    if (!gotPos && inputSystemCtrl.devicePosition != null)
                    {
                        var pVal = inputSystemCtrl.devicePosition.ReadValue();
                        if (pVal != Vector3.zero) { pos = pVal; gotPos = true; }
                    }
                    if (!gotRot && inputSystemCtrl.deviceRotation != null)
                    {
                        var rVal = inputSystemCtrl.deviceRotation.ReadValue();
                        if (rVal != Quaternion.identity) { rot = rVal; gotRot = true; }
                    }
                }
            }

            // Tier 3: Direct native XR subsystem query via InputTracking.GetNodeStates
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

            // Tier 4: Direct local pose query fallback
#pragma warning disable CS0618
            if (!gotPos)
            {
                Vector3 p = InputTracking.GetLocalPosition(node);
                if (p != Vector3.zero)
                {
                    pos = p;
                    gotPos = true;
                }
            }
            if (!gotRot)
            {
                Quaternion r = InputTracking.GetLocalRotation(node);
                if (r != Quaternion.identity)
                {
                    rot = r;
                    gotRot = true;
                }
            }
#pragma warning restore CS0618

            if (gotPos)
            {
                target.localPosition = pos;
            }

            if (gotRot)
            {
                target.localRotation = rot;
            }

            if (gotPos || gotRot)
            {
                if (node == XRNode.LeftHand) IsLeftHandTracked = true;
                if (node == XRNode.RightHand) IsRightHandTracked = true;
            }

            if (visualInstance != null)
            {
                // In menu, controllers should always be visible so the user can see them!
                // In gameplay, hide menu controllers so the in-game multitool can take over.
                bool shouldBeVisible = _isInMenu;
                if (visualInstance.activeSelf != shouldBeVisible)
                {
                    visualInstance.SetActive(shouldBeVisible);
                }
            }

            // Log once when active tracking is confirmed
            if (gotPos || gotRot)
            {
                if (node == XRNode.LeftHand && !_hasLoggedLeftTracking)
                {
                    _hasLoggedLeftTracking = true;
                    _log?.LogInfo($"[VRControllerManager] Active tracking established for Left Hand (pos: {gotPos} {pos}, rot: {gotRot} {rot.eulerAngles})");
                }
                else if (node == XRNode.RightHand && !_hasLoggedRightTracking)
                {
                    _hasLoggedRightTracking = true;
                    _log?.LogInfo($"[VRControllerManager] Active tracking established for Right Hand (pos: {gotPos} {pos}, rot: {gotRot} {rot.eulerAngles})");
                }
            }
        }

        private void SetVisualsActive(bool active)
        {
            if (_leftVisualInstance != null)
                _leftVisualInstance.SetActive(active);

            if (_rightVisualInstance != null)
                _rightVisualInstance.SetActive(active);
        }
    }
}
