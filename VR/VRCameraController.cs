using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using BepInEx.Logging;
using SpaceCraft;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Manages the 6DOF / 3DOF VR Camera Rig across all scenes (Intro/Menus and Gameplay).
    /// In gameplay: wraps player Camera in VRCameraRig so player body controller rotates
    /// Yaw without fighting or locking HMD head tracking on the child Camera.
    /// In menus: wraps menu Camera in VRMenuRig with VRHeadTracker for 1:1 room head look.
    /// </summary>
    public class VRCameraController : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _controllerGo;
        private static VRCameraController? _instance;

        private PlayerLookable? _currentLookable;
        private Camera? _currentPlayerCam;
        private Camera? _currentMenuCam;

        public static void Initialize(MonoBehaviour host, ManualLogSource log)
        {
            _log = log;
            _log.LogInfo("Initializing VR Camera Controller...");

            if (_controllerGo == null)
            {
                _controllerGo = new GameObject("VRCameraController");
                DontDestroyOnLoad(_controllerGo);
                _instance = _controllerGo.AddComponent<VRCameraController>();
            }

            _log.LogInfo("VR Camera Controller initialized!");
        }

        public static void Shutdown()
        {
            if (_controllerGo != null)
            {
                Destroy(_controllerGo);
                _controllerGo = null;
                _instance = null;
            }
        }

        private void Awake()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _currentLookable = null;
            _currentPlayerCam = null;
            _currentMenuCam = null;
        }

        private void Update()
        {
            // Keep subsystems running if they were delayed in starting
            if (VRManager.DisplaySubsystem != null && !VRManager.DisplaySubsystem.running)
            {
                VRManager.DisplaySubsystem.Start();
            }
            if (VRManager.InputSubsystem != null && !VRManager.InputSubsystem.running)
            {
                VRManager.InputSubsystem.Start();
            }

            // 1. In Gameplay: Rig player camera if PlayerLookable exists
            if (_currentLookable == null || _currentLookable.m_Camera == null || _currentLookable.m_Camera.name != "VRCameraRig")
            {
                CheckAndSetupPlayerCamera();
            }

            // 2. In Menus/Intro: If no gameplay player exists, ensure active menu camera has VR tracking
            if (_currentLookable == null)
            {
                CheckAndSetupMenuCamera();
            }
        }

        private void CheckAndSetupPlayerCamera()
        {
            PlayerLookable? lookable = null;

            // 1. Try to get active player from PlayersManager
            var playersManager = Managers.GetManager<PlayersManager>();
            if (playersManager != null)
            {
                var activePlayer = playersManager.GetActivePlayerController();
                if (activePlayer != null)
                {
                    lookable = activePlayer.GetPlayerLookable();
                }
            }

            // 2. Fallback to finding PlayerLookable in scene
            if (lookable == null)
            {
                lookable = FindAnyObjectByType<PlayerLookable>();
            }

            if (lookable == null)
                return;

            // If already rigged to this lookable, nothing to do
            if (lookable == _currentLookable && lookable.m_Camera != null && lookable.m_Camera.name == "VRCameraRig")
                return;

            SetupPlayerRig(lookable);
        }

        private void SetupPlayerRig(PlayerLookable lookable)
        {
            Camera? cam = null;
            if (lookable.m_Camera != null)
            {
                cam = lookable.m_Camera.GetComponent<Camera>();
            }
            if (cam == null)
            {
                cam = lookable.GetComponentInChildren<Camera>();
            }

            if (cam == null)
                return;

            Transform camTransform = cam.transform;

            // If already child of VRCameraRig, ensure m_Camera points to it
            if (camTransform.parent != null && camTransform.parent.name == "VRCameraRig")
            {
                lookable.m_Camera = camTransform.parent;
                _currentLookable = lookable;
                _currentPlayerCam = cam;
                EnsureHeadTracker(cam);
                return;
            }

            _log?.LogInfo($"[VRCameraController] Wrapping player camera '{cam.name}' in VRCameraRig...");

            Transform? originalParent = camTransform.parent;
            Vector3 originalLocalPos = camTransform.localPosition;
            Quaternion originalLocalRot = camTransform.localRotation;

            // Create VRCameraRig GameObject as new parent for the Camera
            GameObject rigGo = new GameObject("VRCameraRig");
            rigGo.transform.SetParent(originalParent, false);
            rigGo.transform.localPosition = originalLocalPos;
            rigGo.transform.localRotation = originalLocalRot;
            rigGo.transform.localScale = Vector3.one;

            // Reparent player camera under VRCameraRig with zeroed local offsets
            camTransform.SetParent(rigGo.transform, false);
            camTransform.localPosition = Vector3.zero;
            camTransform.localRotation = Quaternion.identity;

            // Let PlayerLookable drive VRCameraRig (Yaw/Pitch) instead of child Camera
            lookable.m_Camera = rigGo.transform;

            // Disable vertical mouse pitch on player body in VR (HMD drives vertical pitch directly)
            lookable.PitchSpeed = 0f;
            var pitchField = typeof(PlayerLookable).GetField("_pitch", BindingFlags.NonPublic | BindingFlags.Instance);
            if (pitchField != null)
            {
                pitchField.SetValue(lookable, 0f);
            }

            // Update private _camera on PlayerLookable to point to the real Camera component
            var camField = typeof(PlayerLookable).GetField("_camera", BindingFlags.NonPublic | BindingFlags.Instance);
            if (camField != null)
            {
                camField.SetValue(lookable, cam);
            }

            // Attach VRHeadTracker to the child Camera for HMD 6DOF tracking
            EnsureHeadTracker(cam);

            // Mitigate artificial camera shake from meteor impacts for VR vestibular comfort
            var shake = lookable.GetComponent<PlayerCameraShake>();
            if (shake != null)
            {
                shake.SetShakeSensitivity(0f);
                _log?.LogInfo("[VRCameraController] Calibrated PlayerCameraShake for VR comfort.");
            }

            _currentLookable = lookable;
            _currentPlayerCam = cam;

            _log?.LogInfo("[VRCameraController] VRCameraRig successfully created! Player controller now drives rig, child Camera drives 6DOF HMD pose.");
        }

        private void CheckAndSetupMenuCamera()
        {
            Camera? cam = UI.VRUIManager.GetActiveCamera() ?? Camera.main;
            if (cam == null)
                return;

            if (cam == _currentMenuCam && cam.GetComponent<VRHeadTracker>() != null)
                return;

            // Don't rig temporary or UI cameras
            if (cam.name.Contains("UI") || cam.name.Contains("Preview"))
                return;

            SetupMenuRig(cam);
        }

        private void SetupMenuRig(Camera cam)
        {
            Transform camTransform = cam.transform;
            Transform? parent = camTransform.parent;

            // If already child of VRMenuRig or VRCameraRig, just ensure tracker
            if (parent != null && (parent.name == "VRMenuRig" || parent.name == "VRCameraRig"))
            {
                EnsureHeadTracker(cam);
                _currentMenuCam = cam;
                return;
            }

            _log?.LogInfo($"[VRCameraController] Wrapping menu camera '{cam.name}' in VRMenuRig...");

            Vector3 worldPos = camTransform.position;
            Quaternion worldRot = camTransform.rotation;

            GameObject menuRig = new GameObject("VRMenuRig");
            menuRig.transform.SetParent(parent, false);
            menuRig.transform.position = worldPos;
            menuRig.transform.rotation = worldRot;
            menuRig.transform.localScale = Vector3.one;

            camTransform.SetParent(menuRig.transform, false);
            camTransform.localPosition = Vector3.zero;
            camTransform.localRotation = Quaternion.identity;

            EnsureHeadTracker(cam);
            _currentMenuCam = cam;

            _log?.LogInfo($"[VRCameraController] Menu camera '{cam.name}' wrapped in VRMenuRig with active VRHeadTracker.");
        }

        private void EnsureHeadTracker(Camera cam)
        {
            cam.stereoTargetEye = StereoTargetEyeMask.Both;

            var additionalData = cam.GetComponent<UniversalAdditionalCameraData>();
            if (additionalData != null)
            {
                additionalData.allowXRRendering = true;
                // Flat URP builds strip XR passes from post-processing shaders (UberPost/FinalPost pass 1),
                // which causes RenderingCommandBuffer invalid pass index crashes. Disabling post-processing
                // on the VR camera eliminates this crash and provides maximum clarity and performance.
                additionalData.renderPostProcessing = false;
            }

            if (!cam.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker = cam.gameObject.AddComponent<VRHeadTracker>();
                tracker.Initialize(_log);
                _log?.LogInfo($"[VRCameraController] Attached VRHeadTracker to '{cam.name}'");
            }
        }
    }
}
