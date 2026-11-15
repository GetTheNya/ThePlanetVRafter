using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using BepInEx.Logging;
using SpaceCraft;

namespace ThePlanetVRafter
{
    /// <summary>
    /// Manages the 6DOF / 3DOF VR Camera Rig for the in-game player character.
    /// Wraps the player Camera in a parent VRCameraRig so the game's player controller
    /// (PlayerLookable, PlayerMovable) drives the rig's rotation/position without fighting
    /// or locking the HMD's head tracking on the child Camera.
    /// </summary>
    public class VRCameraController : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _controllerGo;
        private static VRCameraController? _instance;

        private PlayerLookable? _currentLookable;
        private Camera? _currentPlayerCam;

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
        }

        private void Update()
        {
            if (_currentLookable == null || _currentLookable.m_Camera == null || _currentLookable.m_Camera.name != "VRCameraRig")
            {
                CheckAndSetupPlayerCamera();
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

            SetupRig(lookable);
        }

        private void SetupRig(PlayerLookable lookable)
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

            // Let PlayerLookable drive VRCameraRig (pitch) instead of child Camera
            lookable.m_Camera = rigGo.transform;

            // Update private _camera on PlayerLookable to point to the real Camera component
            var camField = typeof(PlayerLookable).GetField("_camera", BindingFlags.NonPublic | BindingFlags.Instance);
            if (camField != null)
            {
                camField.SetValue(lookable, cam);
            }

            // Attach VRHeadTracker to the child Camera for HMD 6DOF tracking
            if (!cam.TryGetComponent<VRHeadTracker>(out var tracker))
            {
                tracker = cam.gameObject.AddComponent<VRHeadTracker>();
                tracker.Initialize(_log);
            }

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
    }
}