using System.Collections;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Master UI manager for VR mode.
    /// Discovers game Canvases, converts ScreenSpaceOverlay to WorldSpace,
    /// and tracks active VR camera.
    /// </summary>
    public static class VRUIManager
    {
        private static ManualLogSource? _log;
        private static GameObject? _controllerGo;
        private static VRUIController? _controller;

        public static bool IsIntroScene { get; private set; } = true;

        public static IReadOnlyList<VRCanvasHandler> Handlers => _controller != null ? _controller.Handlers : System.Array.Empty<VRCanvasHandler>();

        public static void Initialize(MonoBehaviour host, ManualLogSource log)
        {
            _log = log;
            _log.LogInfo("Initializing VR UI Manager...");

            if (_controllerGo == null)
            {
                _controllerGo = new GameObject("VRUIController");
                Object.DontDestroyOnLoad(_controllerGo);
                _controller = _controllerGo.AddComponent<VRUIController>();
                _controller.Initialize(log);
            }

            _log.LogInfo("VR UI Manager initialized!");
        }

        public static void Shutdown()
        {
            if (_controllerGo != null)
            {
                Object.Destroy(_controllerGo);
                _controllerGo = null;
                _controller = null;
            }
        }

        public static Camera? GetActiveCamera()
        {
            if (VRUIController.ActiveCamera != null && VRUIController.ActiveCamera.enabled)
                return VRUIController.ActiveCamera;

            return VRUIController.UpdateActiveCamera();
        }

        public static void SetCurrentScene(string sceneName)
        {
            IsIntroScene = sceneName.ToLower().Contains("intro") || sceneName.ToLower().Contains("boot");
            _log?.LogInfo($"VR UI Scene changed: {sceneName} (IsIntro: {IsIntroScene})");
        }

        public static void RecenterAll()
        {
            _controller?.RecenterAll();
        }
    }

    /// <summary>
    /// Persistent MonoBehaviour coordinating Canvas discovery and recentering.
    /// </summary>
    public class VRUIController : MonoBehaviour
    {
        private ManualLogSource? _log;
        private readonly List<VRCanvasHandler> _handlers = new List<VRCanvasHandler>();

        public List<VRCanvasHandler> Handlers => _handlers;

        public void Initialize(ManualLogSource log)
        {
            _log = log;
            SceneManager.sceneLoaded += OnSceneLoaded;

            string activeScene = SceneManager.GetActiveScene().name;
            VRUIManager.SetCurrentScene(activeScene);

            StartCoroutine(ScanCanvasesRoutine());
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            VRUIManager.SetCurrentScene(scene.name);
            _handlers.RemoveAll(h => h == null);
            ScanCanvases();
        }

        private IEnumerator ScanCanvasesRoutine()
        {
            var wait = new WaitForSeconds(1.0f);
            while (true)
            {
                ScanCanvases();
                yield return wait;
            }
        }

        public static Camera? ActiveCamera { get; private set; }
        private static readonly Camera[] _cameraBuffer = new Camera[16];

        private void Update()
        {
            UpdateActiveCamera();
        }

        public static Camera? UpdateActiveCamera()
        {
            if (Camera.main != null && Camera.main.enabled)
            {
                ActiveCamera = Camera.main;
                return ActiveCamera;
            }

            int count = Camera.GetAllCameras(_cameraBuffer);
            for (int i = 0; i < count; i++)
            {
                var cam = _cameraBuffer[i];
                if (cam != null && cam.enabled && cam.targetTexture == null)
                {
                    ActiveCamera = cam;
                    return ActiveCamera;
                }
            }

            ActiveCamera = null;
            return null;
        }

        public void ScanCanvases()
        {
            var canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var canvas in canvases)
            {
                if (canvas == null || !canvas.isRootCanvas)
                    continue;

                // Ignore already processed canvases and diegetic 3D monitors inside player bases
                if (canvas.TryGetComponent<VRCanvasHandler>(out _))
                    continue;

                if (canvas.renderMode == RenderMode.WorldSpace)
                    continue;

                _log?.LogInfo($"Converting Canvas to VR WorldSpace: '{canvas.gameObject.name}'");
                var handler = canvas.gameObject.AddComponent<VRCanvasHandler>();
                handler.Initialize(canvas);
                _handlers.Add(handler);
            }

            _handlers.RemoveAll(h => h == null);
        }

        public void RecenterAll()
        {
            _log?.LogInfo("Recentering all VR UI canvases...");
            foreach (var handler in _handlers)
            {
                if (handler != null)
                {
                    handler.Recenter();
                }
            }
        }
    }
}
