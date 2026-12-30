using System;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Manages VR controller tracking transforms, visuals (Generic_L and Generic_R),
    /// and sub-frame Application.onBeforeRender low-latency pose tracking.
    /// In gameplay, controllers are visible only when interacting with menus/windows or teleport aiming.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class VRControllerManager : MonoBehaviour
    {
        private sealed class ControllerHand
        {
            public readonly XRNode Node;
            public readonly string PrefabName;
            public readonly string TargetName;
            public readonly Vector3 RestPosition;
            public readonly float MirrorSign;

            public InputDevice Device;
            public Transform? Target;
            public GameObject? Visual;
            public Transform? PointerOrigin;
            public bool IsTracked;
            public bool HasLoggedTracking;

            public ControllerHand(XRNode node, string prefabName, string targetName, Vector3 restPosition, float mirrorSign)
            {
                Node = node;
                PrefabName = prefabName;
                TargetName = targetName;
                RestPosition = restPosition;
                MirrorSign = mirrorSign;
            }
        }

        private static ManualLogSource? _log;
        private static GameObject? _managerGo;
        private static VRControllerManager? _instance;
        private static Material? s_FallbackSharedMaterial;

        public static Transform? LeftControllerTransform => _instance?._leftHand.Target;
        public static Transform? RightControllerTransform => _instance?._rightHand.Target;
        public static InputDevice LeftDevice => _instance != null ? _instance._leftHand.Device : default;
        public static InputDevice RightDevice => _instance != null ? _instance._rightHand.Device : default;

        public Transform? LeftPointerOrigin => _leftHand.PointerOrigin;
        public Transform? RightPointerOrigin => _rightHand.PointerOrigin;
        public static Transform? LeftPointerOriginTransform => _instance?._leftHand.PointerOrigin;

        public static bool IsLeftHandTracked { get; private set; }
        public static bool IsRightHandTracked { get; private set; }

        public static bool IsLeftHanded => VRConfig.DominantHand != null && VRConfig.DominantHand.Value == Handedness.Left;
        public static XRNode DominantNode => IsLeftHanded ? XRNode.LeftHand : XRNode.RightHand;
        public static XRNode OffhandNode => IsLeftHanded ? XRNode.RightHand : XRNode.LeftHand;
        public static float DominantHandSign => IsLeftHanded ? -1f : 1f;

        public static Transform? DominantControllerTransform => IsLeftHanded ? LeftControllerTransform : RightControllerTransform;
        public static Transform? OffhandControllerTransform => IsLeftHanded ? RightControllerTransform : LeftControllerTransform;
        public static Transform? DominantPointerOriginTransform => IsLeftHanded ? _instance?._leftHand.PointerOrigin : _instance?._rightHand.PointerOrigin;
        public static Transform? OffhandPointerOriginTransform => IsLeftHanded ? _instance?._rightHand.PointerOrigin : _instance?._leftHand.PointerOrigin;
        public static InputDevice DominantDevice => IsLeftHanded ? LeftDevice : RightDevice;
        public static InputDevice OffhandDevice => IsLeftHanded ? RightDevice : LeftDevice;
        public static bool IsDominantHandTracked => IsLeftHanded ? IsLeftHandTracked : IsRightHandTracked;
        public static bool IsOffhandTracked => IsLeftHanded ? IsRightHandTracked : IsLeftHandTracked;

        public static readonly Vector3 LeftRestPosition = new Vector3(-0.2f, -0.15f, 0.45f);
        public static readonly Vector3 RightRestPosition = new Vector3(0.2f, -0.15f, 0.45f);
        public static readonly Quaternion RestRotation = Quaternion.Euler(15f, 0f, 0f);

        private readonly ControllerHand _leftHand = new ControllerHand(
            XRNode.LeftHand, "Generic_L", "VR_LeftController_Target", LeftRestPosition, -1f);

        private readonly ControllerHand _rightHand = new ControllerHand(
            XRNode.RightHand, "Generic_R", "VR_RightController_Target", RightRestPosition, 1f);

        private ControllerHand[] _hands = Array.Empty<ControllerHand>();
        private bool _hasLoggedSpawn;

        private XRNode _activeUiLaserNode = XRNode.RightHand;
        private Handedness _lastDominantHand = Handedness.Right;
        private bool _prevInactiveTrigger;
        private float _nextDeviceAcquireTime;

        public static XRNode ActiveUiLaserNode => _instance != null ? _instance._activeUiLaserNode : DominantNode;

        public static void SuppressActiveLaserTriggerUntilRelease()
        {
            if (_instance == null)
                return;

            for (int i = 0; i < _instance._hands.Length; i++)
            {
                Transform? target = _instance._hands[i].Target;
                if (target != null && target.TryGetComponent<VRLaserPointer>(out var laser))
                {
                    laser.SuppressTriggerUntilRelease();
                }
            }
        }

        /// <summary>
        /// Returns the calibrated astronaut index-finger pointer ray when gloves are active,
        /// falling back to the controller's PointerOrigin or controller transform.
        /// </summary>
        public static bool TryGetPointerRay(XRNode node, out Vector3 origin, out Vector3 direction, Transform? preferredOrigin = null)
        {
            Transform? controller = node == XRNode.LeftHand ? LeftControllerTransform : RightControllerTransform;
            if (VRHandGloves.TryGetPointerRay(controller, node, out origin, out direction))
            {
                return true;
            }

            Transform? ptr = preferredOrigin ?? (node == XRNode.LeftHand ? _instance?._leftHand.PointerOrigin : _instance?._rightHand.PointerOrigin);
            Transform? fallback = (ptr != null && ptr.gameObject.activeInHierarchy)
                ? ptr
                : (ptr ?? controller);
            if (fallback != null)
            {
                origin = fallback.position;
                direction = fallback.forward;
                return true;
            }

            origin = Vector3.zero;
            direction = Vector3.forward;
            return false;
        }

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
            IsLeftHandTracked = false;
            IsRightHandTracked = false;
            _instance = null;

            if (_managerGo != null)
            {
                Destroy(_managerGo);
                _managerGo = null;
            }

            if (s_FallbackSharedMaterial != null)
            {
                Destroy(s_FallbackSharedMaterial);
                s_FallbackSharedMaterial = null;
            }

            VRControllerInput.ResetCaches();
        }

        private void InitInternal()
        {
            _hands = new[] { _leftHand, _rightHand };
            _lastDominantHand = VRConfig.DominantHand != null ? VRConfig.DominantHand.Value : Handedness.Right;
            _activeUiLaserNode = DominantNode;
            VRAssetBundles.LoadBundle(VRAssetBundles.ControllersBundle, unloadObjectsOnShutdown: true);

            SceneManager.sceneLoaded += OnSceneLoaded;
            InputDevices.deviceConnected += OnDeviceConnected;
            InputDevices.deviceDisconnected += OnDeviceDisconnected;
            VRCameraController.OnRigChanged += OnRigChanged;

            AcquireAllDevices(force: true);
            SetupTrackingHierarchy();
            SpawnControllers();

#if DEBUG
            StartCoroutine(Diagnostics.VRDeviceDiagnostics.LogAfterDelay(_log));
#endif
        }

        private void OnRigChanged(Transform newRig)
        {
            if (newRig == null)
                return;

            for (int i = 0; i < _hands.Length; i++)
            {
                var target = _hands[i].Target;
                if (target != null)
                {
                    target.SetParent(newRig, false);
                }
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

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _log?.LogInfo($"[VRControllerManager] Scene loaded: '{scene.name}'");
            SetupTrackingHierarchy();
        }

        private void SetupTrackingHierarchy()
        {
            Transform? rigTransform = VRCameraController.ActiveRig;

            for (int i = 0; i < _hands.Length; i++)
            {
                var hand = _hands[i];
                if (hand.Target == null)
                {
                    var go = new GameObject(hand.TargetName);
                    hand.Target = go.transform;
                    hand.Target.localPosition = hand.RestPosition;
                    hand.Target.localRotation = RestRotation;
                }

                if (rigTransform != null && hand.Target.parent != rigTransform)
                {
                    hand.Target.SetParent(rigTransform, false);
                }

                if (!hand.Target.TryGetComponent<VRLaserPointer>(out var laser))
                {
                    laser = hand.Target.gameObject.AddComponent<VRLaserPointer>();
                    laser.Initialize(hand.Node, _log);
                }
            }

            SyncLaserOrigins();
            UpdateActiveLaserHand();
        }

        private void SyncLaserOrigins()
        {
            for (int i = 0; i < _hands.Length; i++)
            {
                var hand = _hands[i];
                if (hand.Target != null && hand.PointerOrigin != null &&
                    hand.Target.TryGetComponent<VRLaserPointer>(out var laser))
                {
                    laser.RayOrigin = hand.PointerOrigin;
                }
            }
        }

        private void UpdateActiveLaserHand()
        {
            for (int i = 0; i < _hands.Length; i++)
            {
                var hand = _hands[i];
                if (hand.Target != null && hand.Target.TryGetComponent<VRLaserPointer>(out var laser))
                {
                    bool shouldEnable = hand.Node == _activeUiLaserNode;
                    if (laser.enabled != shouldEnable)
                    {
                        laser.enabled = shouldEnable;
                    }
                }
            }
        }

        private void UpdateUiLaserHandOff(bool menuOpen)
        {
            Handedness currentDom = VRConfig.DominantHand != null ? VRConfig.DominantHand.Value : Handedness.Right;
            if (currentDom != _lastDominantHand)
            {
                _lastDominantHand = currentDom;
                _activeUiLaserNode = DominantNode;
                _prevInactiveTrigger = true;
            }

            if (!menuOpen)
            {
                _prevInactiveTrigger = false;
                return;
            }

            ControllerHand inactiveHand = _activeUiLaserNode == XRNode.RightHand ? _leftHand : _rightHand;
            bool inactiveTrigger = inactiveHand.IsTracked &&
                                   VRControllerInput.ReadTriggerPressed(inactiveHand.Node, inactiveHand.Device);

            if (inactiveTrigger && !_prevInactiveTrigger)
            {
                _activeUiLaserNode = inactiveHand.Node;
                VRHaptics.PulseUiHandOff(_activeUiLaserNode);

                if (inactiveHand.Target != null && inactiveHand.Target.TryGetComponent<VRLaserPointer>(out var newLaser))
                {
                    newLaser.SuppressTriggerUntilRelease();
                }

                // Seed edge detector from the newly inactive hand so holding both triggers cannot bounce back
                ControllerHand newlyInactive = _activeUiLaserNode == XRNode.RightHand ? _leftHand : _rightHand;
                _prevInactiveTrigger = VRControllerInput.ReadTriggerPressed(newlyInactive.Node, newlyInactive.Device);
                return;
            }

            _prevInactiveTrigger = inactiveTrigger;
        }

        private void SpawnControllers()
        {
            for (int i = 0; i < _hands.Length; i++)
            {
                var hand = _hands[i];
                if (hand.Visual == null && hand.Target != null)
                {
                    hand.Visual = InstantiateControllerModel(hand);
                }
            }

            if (!_hasLoggedSpawn && _leftHand.Visual != null && _rightHand.Visual != null)
            {
                _hasLoggedSpawn = true;
                _log?.LogInfo("[VRControllerManager] Successfully spawned Generic_L and Generic_R controller models.");
            }
        }

        private GameObject InstantiateControllerModel(ControllerHand hand)
        {
            GameObject? prefab = VRAssetBundles.LoadPrefab(VRAssetBundles.ControllersBundle, hand.PrefabName, unloadObjectsOnShutdown: true);
            GameObject instance;

            if (prefab != null)
            {
                instance = Instantiate(prefab, hand.Target, false);
                instance.name = hand.PrefabName;
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;

                VRShaderFixup.FixupControllerMaterials(instance);
                AttachPointerOrigin(hand, instance, new Vector3(0f, -0.005f, 0.03f), new Vector3(15f, 0f, 0f));
                _log?.LogInfo($"[VRControllerManager] Instantiated '{hand.PrefabName}' from AssetBundle. PointerOrigin: {(hand.PointerOrigin != null ? "Found/Created" : "None")}");
            }
            else
            {
                instance = CreateProceduralFallback(hand);
                _log?.LogInfo($"[VRControllerManager] Created procedural fallback for '{hand.PrefabName}'.");
            }

            return instance;
        }

        private GameObject CreateProceduralFallback(ControllerHand hand)
        {
            var root = new GameObject(hand.PrefabName);
            root.transform.SetParent(hand.Target, false);

            var handle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            handle.transform.SetParent(root.transform, false);
            handle.transform.localScale = new Vector3(0.035f, 0.08f, 0.035f);
            handle.transform.localRotation = Quaternion.Euler(75f, 0f, 0f);
            handle.transform.localPosition = new Vector3(0f, -0.02f, 0.05f);

            var ring = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ring.transform.SetParent(root.transform, false);
            ring.transform.localScale = new Vector3(0.09f, 0.04f, 0.09f);
            ring.transform.localPosition = new Vector3(0f, 0.02f, 0.08f);

            VRGameContext.StripColliders(root);

            if (s_FallbackSharedMaterial == null)
            {
                var shader = VRShaderFixup.GetNativeUrpShader();
                if (shader != null)
                {
                    s_FallbackSharedMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                }
            }

            if (s_FallbackSharedMaterial != null)
            {
                handle.GetComponent<Renderer>().sharedMaterial = s_FallbackSharedMaterial;
                ring.GetComponent<Renderer>().sharedMaterial = s_FallbackSharedMaterial;
            }

            VRShaderFixup.FixupControllerMaterials(root);
            AttachPointerOrigin(hand, root, new Vector3(0f, 0.02f, 0.12f), new Vector3(17.5f, 0f, 0f));

            return root;
        }

        private void AttachPointerOrigin(ControllerHand hand, GameObject instance, Vector3 defaultLocalPos, Vector3 defaultLocalEuler)
        {
            Transform? pointer = FindChildByNameRecursive(instance.transform, "PointerOrigin");
            if (pointer == null)
            {
                var pGo = new GameObject("PointerOrigin");
                pGo.transform.SetParent(instance.transform, false);
                pGo.transform.localPosition = defaultLocalPos;
                pGo.transform.localRotation = Quaternion.Euler(defaultLocalEuler);
                pointer = pGo.transform;
            }

            hand.PointerOrigin = pointer;
            SyncLaserOrigins();
        }

        private static Transform? FindChildByNameRecursive(Transform parent, string childName)
        {
            int count = parent.childCount;
            for (int i = 0; i < count; i++)
            {
                var child = parent.GetChild(i);
                if (child.name.Equals(childName, StringComparison.OrdinalIgnoreCase))
                    return child;

                var nested = FindChildByNameRecursive(child, childName);
                if (nested != null)
                    return nested;
            }
            return null;
        }

        private void OnDeviceConnected(InputDevice device)
        {
            if ((device.characteristics & InputDeviceCharacteristics.Controller) != 0)
            {
                _log?.LogInfo($"[VRControllerManager] Controller device connected: '{device.name}' (characteristics: {device.characteristics})");
                AcquireAllDevices(force: true);
                VRControlIconAtlas.RefreshAutoDetectedProfile(notify: true);
            }
        }

        private void OnDeviceDisconnected(InputDevice device)
        {
            if ((device.characteristics & InputDeviceCharacteristics.Controller) != 0)
            {
                _log?.LogInfo($"[VRControllerManager] Controller device disconnected: '{device.name}'");
                for (int i = 0; i < _hands.Length; i++)
                {
                    if (device == _hands[i].Device)
                    {
                        _hands[i].Device = default;
                    }
                }
            }
        }

        private void AcquireAllDevices(bool force = false)
        {
            bool anyMissing = false;
            for (int i = 0; i < _hands.Length; i++)
            {
                if (!_hands[i].Device.isValid)
                {
                    anyMissing = true;
                    break;
                }
            }

            if (!anyMissing)
                return;

            if (!force && Time.unscaledTime < _nextDeviceAcquireTime)
                return;

            bool acquiredNew = false;
            _nextDeviceAcquireTime = Time.unscaledTime + 0.5f;
            for (int i = 0; i < _hands.Length; i++)
            {
                bool wasValid = _hands[i].Device.isValid;
                VRControllerInput.AcquireDevice(_hands[i].Node, ref _hands[i].Device);
                if (!wasValid && _hands[i].Device.isValid)
                {
                    acquiredNew = true;
                }
            }

            if (acquiredNew)
            {
                VRControlIconAtlas.RefreshAutoDetectedProfile(notify: true);
            }
        }

        private void Update()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
                return;

            Transform? rig = VRCameraController.ActiveRig;

            if (_leftHand.Target == null || _rightHand.Target == null ||
                (rig != null && _leftHand.Target.parent != rig))
            {
                SetupTrackingHierarchy();
            }

            if (_leftHand.Visual == null || _rightHand.Visual == null)
            {
                SpawnControllers();
            }
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
                return;

            AcquireAllDevices();

            bool menuOpen = VRGameContext.IsAnyWindowOrMenuOpen();
            Vector3 posOff = VRConfig.ControllerPositionOffset.Value;
            Vector3 rotOff = VRConfig.ControllerRotationOffset.Value;

            XRNode offhand = OffhandNode;

            for (int i = 0; i < _hands.Length; i++)
            {
                var hand = _hands[i];
                bool tracked = VRControllerInput.TryReadNodePose(
                    hand.Node, hand.Device, out Vector3 pos, out Quaternion rot, out bool gotPos, out bool gotRot);
                hand.IsTracked = tracked;

                if (hand.Target != null)
                {
                    hand.Target.localPosition = gotPos ? pos : hand.RestPosition;
                    hand.Target.localRotation = gotRot ? rot : RestRotation;
                }

                bool showVisual = !VRHandGloves.IsActiveForNode(hand.Node) &&
                    (hand.Node == offhand
                        ? (menuOpen || VRTeleportController.IsAiming)
                        : (menuOpen || UI.VRBuildWheel.IsOpen));

#if DEBUG
                if (Diagnostics.VROffsetCalibrator.ForceShowControllers)
                {
                    showVisual = true;
                }
#endif

                if (hand.Visual != null)
                {
                    if (hand.Visual.activeSelf != showVisual)
                    {
                        hand.Visual.SetActive(showVisual);
                    }

                    VRGameContext.ApplyMirroredLocalOffset(hand.Visual.transform, posOff, rotOff, hand.MirrorSign);
                }

                if (tracked && !hand.HasLoggedTracking)
                {
                    hand.HasLoggedTracking = true;
                    _log?.LogInfo($"[VRControllerManager] Active tracking established for {hand.Node} (pos: {pos}, rot: {rot.eulerAngles})");
                }
            }

            IsLeftHandTracked = _leftHand.IsTracked;
            IsRightHandTracked = _rightHand.IsTracked;

            UpdateUiLaserHandOff(menuOpen);
            UpdateActiveLaserHand();
        }

        /// <summary>
        /// Pure transform pose application executed right before GPU render for sub-frame latency.
        /// Zero allocations, zero SetActive calls, zero log operations.
        /// </summary>
        private void OnBeforeRenderPoses()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
                return;

            for (int i = 0; i < _hands.Length; i++)
            {
                var hand = _hands[i];
                if (hand.Target == null)
                    continue;

                if (VRControllerInput.TryReadNodePose(hand.Node, hand.Device, out Vector3 pos, out Quaternion rot, out bool gotPos, out bool gotRot))
                {
                    if (gotPos) hand.Target.localPosition = pos;
                    if (gotRot) hand.Target.localRotation = rot;
                }
            }
        }
    }
}
