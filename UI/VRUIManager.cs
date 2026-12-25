using System.Collections;
using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Master UI manager for VR mode.
    /// Discovers game Canvases and converts ScreenSpaceOverlay to WorldSpace.
    /// </summary>
    public static class VRUIManager
    {
        private static ManualLogSource? _log;
        private static GameObject? _controllerGo;
        private static VRUIController? _controller;

        public static bool IsIntroScene { get; private set; } = true;

        public static IReadOnlyList<VRCanvasHandler> Handlers => _controller != null ? _controller.Handlers : System.Array.Empty<VRCanvasHandler>();

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            _log.LogInfo("Initializing VR UI Manager...");

            if (_controllerGo == null)
            {
                _controllerGo = new GameObject("VRUIController");
                Object.DontDestroyOnLoad(_controllerGo);
                _controller = _controllerGo.AddComponent<VRUIController>();
                _controller.Initialize(log);
                VRMenuAnchorManager.Initialize(log);
                VRVirtualCursor.Initialize(_controllerGo.transform);
            }

            _log.LogInfo("VR UI Manager initialized!");
        }

        public static void Shutdown()
        {
            VRVirtualCursor.Shutdown();
            VRMenuAnchorManager.Shutdown();
            VRPopupDepthManager.Shutdown();
            VRSaveDeleteModal.Shutdown();
            if (_controllerGo != null)
            {
                Object.Destroy(_controllerGo);
                _controllerGo = null;
                _controller = null;
            }
            VRCanvasHandler.ShutdownStaticResources();
            VRUiOverlayPrimitives.Shutdown();
        }

        public static void SetCurrentScene(string sceneName)
        {
            IsIntroScene = sceneName.IndexOf("intro", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                           sceneName.IndexOf("boot", System.StringComparison.OrdinalIgnoreCase) >= 0;
            _log?.LogInfo($"VR UI Scene changed: {sceneName} (IsIntro: {IsIntroScene})");
        }

        public static void RecenterAll()
        {
            _controller?.RecenterAll();
        }

        public static void EnqueueCanvasCandidate(Canvas? canvas)
        {
            if (_controller != null)
            {
                _controller.EnqueueCanvasCandidate(canvas);
            }
        }

        public static void RegisterCanvasFromObject(GameObject? go)
        {
            if (_controller == null || go == null)
                return;

            var parentCanvas = go.GetComponentInParent<Canvas>(true);
            if (parentCanvas != null)
            {
                _controller.TryRegisterCanvas(parentCanvas.rootCanvas);
            }
        }

        internal static void UnregisterHandler(VRCanvasHandler handler)
        {
            if (_controller != null)
            {
                _controller.UnregisterHandler(handler);
            }
        }

        internal static bool IsExternalToolCanvas(Canvas? canvas)
        {
            if (canvas == null)
                return false;

            if ((canvas.gameObject.hideFlags & HideFlags.HideInHierarchy) != 0)
                return true;

            return IsExternalToolName(canvas.gameObject.name);
        }

        internal static bool IsExternalToolObject(GameObject? go)
        {
            if (go == null)
                return false;

            if ((go.hideFlags & HideFlags.HideInHierarchy) != 0)
                return true;

            Canvas? parentCanvas = go.GetComponentInParent<Canvas>(true);
            if (parentCanvas != null && IsExternalToolCanvas(parentCanvas.rootCanvas))
                return true;

            Transform root = go.transform.root;
            if (root != null && ((root.gameObject.hideFlags & HideFlags.HideInHierarchy) != 0 || IsExternalToolName(root.gameObject.name)))
                return true;

            return IsExternalToolName(go.name);
        }

        private static bool IsExternalToolName(string? name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            return name.IndexOf("UniverseLib", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("UnityExplorer", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("Sinai", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                   name.IndexOf("BepInEx", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>
    /// Persistent MonoBehaviour coordinating event-driven Canvas discovery and recentering.
    /// Scans once on scene load (+1 post-load catch-up) and registers dynamically created
    /// ScreenSpace canvases via Harmony hooks without periodic full-scene searches.
    /// </summary>
    [DefaultExecutionOrder(-10)]
    public class VRUIController : MonoBehaviour
    {
        private static readonly WaitForSecondsRealtime s_PostLoadDelay = new WaitForSecondsRealtime(1.0f);

        private ManualLogSource? _log;
        private readonly List<VRCanvasHandler> _handlers = new List<VRCanvasHandler>(32);
        private readonly List<Canvas> _pendingCandidates = new List<Canvas>(16);
        private Coroutine? _postLoadScanRoutine;

        public List<VRCanvasHandler> Handlers => _handlers;

        public void Initialize(ManualLogSource log)
        {
            _log = log;
            SceneManager.sceneLoaded += OnSceneLoaded;

            string activeScene = SceneManager.GetActiveScene().name;
            VRUIManager.SetCurrentScene(activeScene);

            ScanCanvases();
            SchedulePostLoadScan();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (_postLoadScanRoutine != null)
            {
                StopCoroutine(_postLoadScanRoutine);
                _postLoadScanRoutine = null;
            }
            _pendingCandidates.Clear();
            _handlers.Clear();
            VRUiOverlayPrimitives.ClearScheduledScrollResets();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                VRUIManager.SetCurrentScene(scene.name);
                VRMenuAnchorManager.OnSceneLoaded();
                VRPopupDepthManager.OnSceneLoaded();
                VRSaveDeleteModal.OnSceneLoaded();
                VRUpdateChangelogPopup.OnSceneLoaded();
                VRUiOverlayPrimitives.ClearScheduledScrollResets();
                _pendingCandidates.Clear();
            }
            else
            {
                VRUIManager.SetCurrentScene(SceneManager.GetActiveScene().name);
            }

            PruneDestroyedHandlers();
            VRCanvasHandler.CleanupDestroyedMaterials();
            ScanCanvases();
            SchedulePostLoadScan();
        }

        private void SchedulePostLoadScan()
        {
            if (_postLoadScanRoutine != null)
            {
                StopCoroutine(_postLoadScanRoutine);
            }
            _postLoadScanRoutine = StartCoroutine(PostLoadCatchupScan());
        }

        private IEnumerator PostLoadCatchupScan()
        {
            yield return s_PostLoadDelay;
            _postLoadScanRoutine = null;
            if (!VRManager.IsShuttingDown && !VRManager.IsQuitting)
            {
                ScanCanvases();
            }
        }

        public void EnqueueCanvasCandidate(Canvas? canvas)
        {
            if (canvas == null)
                return;

            // Deferred to LateUpdate so newly constructed mod WorldSpace canvases finish setting renderMode first
            for (int i = 0; i < _pendingCandidates.Count; i++)
            {
                if (_pendingCandidates[i] == canvas)
                    return;
            }
            _pendingCandidates.Add(canvas);
        }

        public void UnregisterHandler(VRCanvasHandler handler)
        {
            _handlers.Remove(handler);
        }

        private void PruneDestroyedHandlers()
        {
            for (int i = _handlers.Count - 1; i >= 0; i--)
            {
                if (_handlers[i] == null)
                {
                    _handlers.RemoveAt(i);
                }
            }
        }

#if DEBUG
        private void Update()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
                return;

            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null)
            {
                if (kb.f7Key.wasPressedThisFrame)
                {
                    VRCameraController.ScheduleRecenter(alignYaw: true, recenterUi: true, delayFrames: 1);
                }

                if (kb.f9Key.wasPressedThisFrame && _log != null)
                {
                    Diagnostics.SceneDiagnostics.DumpScene(SceneManager.GetActiveScene(), _log);
                }
            }
        }
#endif

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
            {
                _pendingCandidates.Clear();
                return;
            }

            VRMenuAnchorManager.Tick();
            VRUiOverlayPrimitives.TickScheduledScrollResets();

            if (_pendingCandidates.Count == 0)
                return;

            for (int i = 0; i < _pendingCandidates.Count; i++)
            {
                var c = _pendingCandidates[i];
                if (c != null)
                {
                    TryRegisterCanvas(c.rootCanvas);
                }
            }
            _pendingCandidates.Clear();
        }

        public bool TryRegisterCanvas(Canvas? canvas)
        {
            if (canvas == null || !canvas.isRootCanvas)
                return false;

            if (VRUIManager.IsExternalToolCanvas(canvas))
                return false;

            if (canvas.TryGetComponent<Patches.VRBeaconDetachedMarker>(out _))
                return false;

            // Handled as 3D VR billboards by VRBeaconPatch (component may sit on parent, child, or sibling of Canvas)
            if (canvas.GetComponentInParent<SpaceCraft.MachineBeaconUpdater>(true) != null ||
                canvas.GetComponentInChildren<SpaceCraft.MachineBeaconUpdater>(true) != null ||
                (canvas.transform.parent != null && canvas.transform.parent.GetComponent<SpaceCraft.MachineBeaconUpdater>() != null))
                return false;

            // Handled as 360-degree VR loading room, dying overlay, or intro wake-up fade by VRScreenFadeController
            if (canvas.TryGetComponent<SpaceCraft.CanvasLoading>(out _) ||
                canvas.gameObject.name.IndexOf("CanvasLoading", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            if (canvas.gameObject.name.Equals("CanvasPlayerView", System.StringComparison.OrdinalIgnoreCase))
                return false;

            if (VRUIManager.IsIntroScene &&
                canvas.gameObject.name.Equals("CanvasBlackBackground", System.StringComparison.OrdinalIgnoreCase))
                return false;

            if (canvas.gameObject.name == "CanvasBlack" &&
                canvas.transform.parent != null &&
                canvas.transform.parent.name == "IntroVideo")
                return false;

            if (canvas.renderMode == RenderMode.ScreenSpaceCamera &&
                 canvas.worldCamera != null &&
                 canvas.worldCamera.stereoTargetEye == StereoTargetEyeMask.None)
            {
                return false;
            }

            if (canvas.TryGetComponent<VRCanvasHandler>(out _))
                return false;

            if (canvas.renderMode == RenderMode.WorldSpace)
                return false;

            // Skip canvases drawing to textures (diegetic 3D monitors in base)
            if (canvas.worldCamera != null && canvas.worldCamera.targetTexture != null)
                return false;

            _log?.LogInfo($"Converting Canvas to VR WorldSpace: '{canvas.gameObject.name}'");
            var handler = canvas.gameObject.AddComponent<VRCanvasHandler>();
            handler.Initialize(canvas);
            _handlers.Add(handler);
            return true;
        }

        public void ScanCanvases()
        {
            var canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < canvases.Length; i++)
            {
                TryRegisterCanvas(canvases[i]);
            }

            PruneDestroyedHandlers();
        }

        public void RecenterAll()
        {
            _log?.LogInfo("Recentering all VR UI canvases...");
            VRMenuAnchorManager.RecenterActiveAnchor();
            VRMenuAnchorManager.RecenterGameplayHud();

            for (int i = 0; i < _handlers.Count; i++)
            {
                var handler = _handlers[i];
                if (handler != null)
                {
                    handler.Recenter();
                }
            }

            VRSetupWizard.Recenter();
            VRMainMenuBadge.Recenter();
            VRMainMenuWing.Recenter();
            VRPauseWing.Recenter();
            VRVirtualKeyboard.Recenter();
            VRSaveDeleteModal.Recenter();
            VRUpdateChangelogPopup.Recenter();
            VRPopupDepthManager.RefreshActivePopups();
        }
    }
}
