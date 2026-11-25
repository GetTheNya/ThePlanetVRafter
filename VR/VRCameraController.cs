using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using BepInEx.Logging;
using SpaceCraft;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.UI;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Manages the 6DOF / 3DOF VR Camera Rig across all scenes (Intro/Menus and Gameplay).
    /// In gameplay: wraps player Camera in VRCameraRig so player body controller rotates
    /// Yaw without fighting or locking HMD head tracking on the child Camera.
    /// In menus: wraps menu Camera in VRMenuRig with VRHeadTracker for 1:1 room head look.
    /// Single owner of the active rig transform.
    /// </summary>
    public class VRCameraController : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _controllerGo;
        private static bool _isQuitting;
        private bool _subsystemsRunning;

        public static Transform? ActiveRig { get; private set; }
        public static event Action<Transform>? OnRigChanged;

        private PlayerLookable? _currentLookable;
        private Camera? _currentMenuCam;
        private float _lastLookableSearchTime = float.NegativeInfinity;

        private int _uiLayerMask;
        private bool _inCinemaMode;
        private Camera? _cinemaCamera;
        private CameraClearFlags _savedClearFlags;
        private Color _savedBgColor;
        private int _savedCullingMask;

        private static readonly FieldInfo? s_PitchField = typeof(PlayerLookable).GetField("_pitch", BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo? s_CamField = typeof(PlayerLookable).GetField("_camera", BindingFlags.NonPublic | BindingFlags.Instance);

        private static void SetActiveRig(Transform? rig)
        {
            if (ActiveRig == rig) return;
            ActiveRig = rig;
            if (rig != null)
            {
                OnRigChanged?.Invoke(rig);
            }
        }

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            _isQuitting = false;
            _log.LogInfo("Initializing VR Camera Controller...");

            if (_controllerGo == null)
            {
                _controllerGo = new GameObject("VRCameraController");
                DontDestroyOnLoad(_controllerGo);
                _controllerGo.AddComponent<VRCameraController>();
            }

            _log.LogInfo("VR Camera Controller initialized!");
        }

        public static void Shutdown()
        {
            _isQuitting = true;
            SetActiveRig(null);
            if (_controllerGo != null)
            {
                Destroy(_controllerGo);
                _controllerGo = null;
            }
        }

        private void Awake()
        {
            _isQuitting = false;
            int uiLayer = LayerMask.NameToLayer("UI");
            _uiLayerMask = uiLayer >= 0 ? (1 << uiLayer) : 0;
            SceneManager.sceneLoaded += OnSceneLoaded;
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        }

        private void OnBeginCameraRendering(UnityEngine.Rendering.ScriptableRenderContext context, Camera cam)
        {
            if (_isQuitting || VRManager.IsShuttingDown || !VRManager.IsInitialized)
                return;
         
            // 1. Disable the secondary black UI camera (depth=10), which renders the helmet over Camera.main
            if (cam != Camera.main &&
                cam.targetTexture == null &&
                cam.depth > 0f &&
                cam.clearFlags == CameraClearFlags.SolidColor &&
                _uiLayerMask != 0 &&
                cam.cullingMask == _uiLayerMask)
            {
                cam.stereoTargetEye = StereoTargetEyeMask.None;
                if (cam.TryGetComponent<UniversalAdditionalCameraData>(out var secondaryUrp))
                {
                    secondaryUrp.allowXRRendering = false;
                    secondaryUrp.renderPostProcessing = false;
                }
                cam.enabled = false;
                return;
            }

            // 2. VR Cinema mode during video playback: solid black background + UI layer only + sufficient farClipPlane
            if (cam == Camera.main && _uiLayerMask != 0)
            {
                if (VRCanvasHandler.IsVideoPlaying)
                {
                    if (!_inCinemaMode || _cinemaCamera != cam)
                    {
                        _savedClearFlags = cam.clearFlags;
                        _savedBgColor = cam.backgroundColor;
                        _savedCullingMask = cam.cullingMask;
                        _cinemaCamera = cam;
                        _inCinemaMode = true;
                    }

                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = Color.black;
                    cam.cullingMask = _uiLayerMask;

                    float minFar = VRConfig.MenuDistance.Value + 2f;
                    if (cam.farClipPlane < minFar)
                    {
                        cam.farClipPlane = minFar;
                    }
                }
                else if (_inCinemaMode && _cinemaCamera == cam)
                {
                    cam.clearFlags = _savedClearFlags;
                    cam.backgroundColor = _savedBgColor;
                    cam.cullingMask = _savedCullingMask | _uiLayerMask;
                    _inCinemaMode = false;
                    _cinemaCamera = null;
                }
            }

            if (cam.TryGetComponent<UniversalAdditionalCameraData>(out var urpData))
            {
                bool allowPost = !_inCinemaMode &&
                                 VRConfig.EnablePostProcessing.Value &&
                                 VRPostProcessFixup.IsPostProcessReady;

                if (allowPost)
                {
                    VRPostProcessFixup.EnsureRendererPatched(urpData.scriptableRenderer);
                    if (!urpData.renderPostProcessing)
                    {
                        urpData.renderPostProcessing = true;
                    }
                }
                else if (urpData.renderPostProcessing)
                {
                    urpData.renderPostProcessing = false;
                }
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single)
                return;

            _inCinemaMode = false;
            _cinemaCamera = null;

            _currentLookable = null;
            _currentMenuCam = null;
            _lastLookableSearchTime = float.NegativeInfinity;
            SetActiveRig(null);
        }

        private void Update()
        {
            if (_isQuitting || VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            EnsureSubsystemsRunning();

            // 1. In Gameplay: Rig player camera if PlayerLookable exists (skip full-scene searches in Intro/Menu)
            if (!VRUIManager.IsIntroScene && (_currentLookable == null || _currentLookable.m_Camera == null || _currentLookable.m_Camera.name != "VRCameraRig"))
            {
                CheckAndSetupPlayerCamera();
            }

            // 2. In Menus/Intro: If no gameplay player exists, ensure active menu camera has VR tracking
            if (_currentLookable == null)
            {
                CheckAndSetupMenuCamera();
            }
        }

        private void EnsureSubsystemsRunning()
        {
            if (_subsystemsRunning || _isQuitting || VRManager.IsShuttingDown || !VRManager.IsInitialized)
                return;

            try
            {
                var display = VRManager.DisplaySubsystem;
                if (display != null && !display.running)
                {
                    display.Start();
                }

                var input = VRManager.InputSubsystem;
                if (input != null && !input.running)
                {
                    input.Start();
                }

                if ((display == null || display.running) && (input == null || input.running))
                {
                    _subsystemsRunning = true;
                }
            }
            catch (Exception ex)
            {
                // Subsystems may be shutting down or in transition natively; swallow to prevent exit crash
                _log?.LogDebug($"[VRCameraController] Subsystem check skipped: {ex.Message}");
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

            // 2. Fallback to finding PlayerLookable in scene with 0.25s throttling
            if (lookable == null)
            {
                if (Time.unscaledTime - _lastLookableSearchTime >= 0.25f)
                {
                    _lastLookableSearchTime = Time.unscaledTime;
                    lookable = FindAnyObjectByType<PlayerLookable>();
                }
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
                SetActiveRig(camTransform.parent);
                EnsureHeadTracker(cam);
                return;
            }

            _log?.LogInfo($"[VRCameraController] Wrapping player camera '{cam.name}' in VRCameraRig...");

            Transform? originalParent = camTransform.parent;
            Vector3 originalLocalPos = camTransform.localPosition;

            // Create VRCameraRig GameObject as new parent for the Camera
            // Level horizon: Player body already controls Yaw, so rig localRotation is Quaternion.identity
            GameObject rigGo = new GameObject("VRCameraRig");
            rigGo.transform.SetParent(originalParent, false);
            rigGo.transform.localPosition = originalLocalPos;
            rigGo.transform.localRotation = Quaternion.identity;
            rigGo.transform.localScale = Vector3.one;

            // Reparent player camera under VRCameraRig with zeroed local offsets
            camTransform.SetParent(rigGo.transform, false);
            camTransform.localPosition = Vector3.zero;
            camTransform.localRotation = Quaternion.identity;

            // Let PlayerLookable drive VRCameraRig (Yaw/Pitch) instead of child Camera
            lookable.m_Camera = rigGo.transform;

            // Disable vertical mouse pitch on player body in VR (HMD drives vertical pitch directly)
            lookable.PitchSpeed = 0f;
            s_PitchField?.SetValue(lookable, 0f);

            // Update private _camera on PlayerLookable to point to the real Camera component
            s_CamField?.SetValue(lookable, cam);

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
            SetActiveRig(rigGo.transform);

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

            if (cam.GetComponentInParent<PlayerLookable>() != null)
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
                SetActiveRig(parent);
                return;
            }

            _log?.LogInfo($"[VRCameraController] Wrapping menu camera '{cam.name}' in VRMenuRig...");

            Vector3 worldPos = camTransform.position;
            Quaternion worldRot = camTransform.rotation;

            // Level horizon: keep only Yaw so roll/pitch do not tilt the menu horizon
            GameObject menuRig = new GameObject("VRMenuRig");
            menuRig.transform.SetParent(parent, false);
            menuRig.transform.position = worldPos;
            menuRig.transform.rotation = Quaternion.Euler(0f, worldRot.eulerAngles.y, 0f);
            menuRig.transform.localScale = Vector3.one;

            camTransform.SetParent(menuRig.transform, false);
            camTransform.localPosition = Vector3.zero;
            camTransform.localRotation = Quaternion.identity;

            EnsureHeadTracker(cam);
            _currentMenuCam = cam;
            SetActiveRig(menuRig.transform);

            _log?.LogInfo($"[VRCameraController] Menu camera '{cam.name}' wrapped in VRMenuRig with active VRHeadTracker.");
        }

        private void EnsureHeadTracker(Camera cam)
        {
            cam.stereoTargetEye = StereoTargetEyeMask.Both;
            cam.nearClipPlane = 0.02f;
            cam.backgroundColor = Color.black;

            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0)
            {
                cam.cullingMask |= (1 << uiLayer);
            }
            
            var additionalData = cam.GetComponent<UniversalAdditionalCameraData>();
            if (additionalData != null)
            {
                additionalData.allowXRRendering = true;
                // Flat URP builds strip XR passes from post-processing shaders (UberPost/FinalPost pass 1),
                // which causes RenderingCommandBuffer invalid pass index crashes. Disabling post-processing
                // on the VR camera eliminates this crash and provides maximum clarity and performance.
                bool allowPost = VRConfig.EnablePostProcessing.Value && VRPostProcessFixup.IsPostProcessReady;
                if (allowPost)
                {
                    VRPostProcessFixup.EnsureRendererPatched(additionalData.scriptableRenderer);
                }
                additionalData.renderPostProcessing = allowPost;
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
