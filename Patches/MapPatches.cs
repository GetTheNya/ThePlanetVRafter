using HarmonyLib;
using SpaceCraft;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Adapts UiWindowMap to VR WorldSpace rendering without blanking Camera.main,
    /// strips fog only while CameraMap renders to MapRenderTexture, disables XR/PP
    /// on CameraMap, hides non-VR gamepad prompts, fixes M-key closing via CloseAll,
    /// and maps Left/Right thumbsticks for map pan and zoom (leaving R3 untouched).
    /// </summary>
    [HarmonyPatch(typeof(UiWindowMap))]
    public static class MapPatches
    {
        private const float SatellitePollInterval = 0.25f;

        private static bool _fogHooksRegistered;
        private static bool _fogOverriddenForMap;
        private static bool _savedFogState;
        private static bool _zoomStickReady = true;

        private static int _cachedUiLayer = -2;
        private static UiWindowMap? _cachedMapWindow;
        private static bool _cachedHasSatellite;
        private static float _nextSatelliteCheckTime;

        public static Camera? ActiveMapCamera { get; private set; }

        public static bool IsMapCamera(Camera? cam)
        {
            return cam != null && cam == ActiveMapCamera;
        }

        public static bool IsMapWindowOpen()
        {
            var wh = Managers.GetManager<WindowsHandler>();
            return wh != null && wh.GetOpenedUi() == DataConfig.UiType.Map;
        }

        public static bool HasLaunchedMapSatellite()
        {
            float now = Time.unscaledTime;
            if (now < _nextSatelliteCheckTime)
                return _cachedHasSatellite;

            _nextSatelliteCheckTime = now + SatellitePollInterval;

            var woh = WorldObjectsHandler.Instance;
            if (woh == null)
            {
                _cachedHasSatellite = false;
                return false;
            }

            if (_cachedMapWindow == null)
            {
                var wh = Managers.GetManager<WindowsHandler>();
                if (wh != null)
                {
                    _cachedMapWindow = wh.GetComponentInChildren<UiWindowMap>(true);
                }
            }

            if (_cachedMapWindow == null)
            {
                _cachedHasSatellite = false;
                return false;
            }

            _cachedHasSatellite =
                HasGroupObject(woh, _cachedMapWindow.groupRocketMapT1) ||
                HasGroupObject(woh, _cachedMapWindow.groupRocketMapT2) ||
                HasGroupObject(woh, _cachedMapWindow.groupRocketMapT3) ||
                HasGroupObject(woh, _cachedMapWindow.groupRocketMapT4) ||
                Application.isEditor;

            return _cachedHasSatellite;
        }

        public static void TryOpenMapFromWrist()
        {
            if (PlayerBuilder.IsDuringConstruction)
                return;

            var wh = Managers.GetManager<WindowsHandler>();
            if (wh == null)
                return;

            var player = VRGameContext.GetActivePlayer();
            bool insideInstance = player != null &&
                                  ProceduralInstancesHandler.Instance != null &&
                                  ProceduralInstancesHandler.Instance.IsInsideAnInstance(player.transform.position);

            wh.ToggleUi(insideInstance ? DataConfig.UiType.PortalGenerator : DataConfig.UiType.Map);
        }

        public static void Shutdown()
        {
            EnsureFogHooks(false);
            RestoreFogIfOverridden();
            ActiveMapCamera = null;
            _cachedMapWindow = null;
            _cachedHasSatellite = false;
            _nextSatelliteCheckTime = 0f;
            _zoomStickReady = true;
        }

        private static bool HasGroupObject(WorldObjectsHandler woh, GroupData? group)
        {
            return group != null && woh.HasObjectInWorldObjects(group);
        }

        private static void EnsureFogHooks(bool subscribe)
        {
            if (subscribe == _fogHooksRegistered)
                return;

            if (subscribe)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
                RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            }
            else
            {
                RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
                RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            }

            _fogHooksRegistered = subscribe;
        }

        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (!Plugin.IsVrEnabled || VRManager.IsShuttingDown || !VRManager.IsInitialized)
                return;

            if (ActiveMapCamera != null && cam == ActiveMapCamera)
            {
                _savedFogState = RenderSettings.fog;
                RenderSettings.fog = false;
                _fogOverriddenForMap = true;
            }
        }

        private static void OnEndCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (_fogOverriddenForMap && (ActiveMapCamera == null || cam == ActiveMapCamera))
            {
                RestoreFogIfOverridden();
            }
        }

        private static void RestoreFogIfOverridden()
        {
            if (_fogOverriddenForMap)
            {
                RenderSettings.fog = _savedFogState;
                _fogOverriddenForMap = false;
            }
        }

        private static void SanitizeMapCamera(Camera cam)
        {
            cam.stereoTargetEye = StereoTargetEyeMask.None;

            if (_cachedUiLayer == -2)
            {
                _cachedUiLayer = LayerMask.NameToLayer("UI");
            }
            if (_cachedUiLayer >= 0)
            {
                cam.cullingMask &= ~(1 << _cachedUiLayer);
            }

            if (cam.TryGetComponent<UniversalAdditionalCameraData>(out var urpData))
            {
                urpData.allowXRRendering = false;
                urpData.renderPostProcessing = false;
            }
        }

        [HarmonyPatch("ShowCameraMap")]
        [HarmonyPrefix]
        private static bool ShowCameraMapPrefix(UiWindowMap __instance, bool show)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return true;

            EnsureFogHooks(true);

            Camera? cameraMap = __instance.cameraMap;
            if (cameraMap != null)
            {
                if (show)
                {
                    SanitizeMapCamera(cameraMap);
                    ActiveMapCamera = cameraMap;
                }
                else
                {
                    RestoreFogIfOverridden();
                    if (ActiveMapCamera == cameraMap)
                    {
                        ActiveMapCamera = null;
                    }
                }

                cameraMap.gameObject.SetActive(show);
                cameraMap.enabled = show;
            }

            return false;
        }

        [HarmonyPatch("OnOpen")]
        [HarmonyPostfix]
        private static void OnOpenPostfix(UiWindowMap __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            _cachedMapWindow = __instance;
            _zoomStickReady = true;

            GameObject? gamepadButtonZoom = __instance.gamepadButtonZoom;
            if (gamepadButtonZoom != null && gamepadButtonZoom.activeSelf)
            {
                gamepadButtonZoom.SetActive(false);
            }

            if (__instance.TryGetComponent<Canvas>(out var canvas))
            {
                canvas.overrideSorting = true;
            }
        }

        [HarmonyPatch("OnClose")]
        [HarmonyPostfix]
        private static void OnClosePostfix()
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return;

            RestoreFogIfOverridden();
            ActiveMapCamera = null;
            _zoomStickReady = true;
        }

        [HarmonyPatch("OnCloseInput")]
        [HarmonyPrefix]
        private static bool OnCloseInputPrefix(UiWindowMap __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return true;

            __instance.CloseAll();
            return false;
        }

        [HarmonyPatch("OnDestroy")]
        [HarmonyPrefix]
        private static bool OnDestroyPrefix(UiWindowMap __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized)
                return true;

            RestoreFogIfOverridden();
            if (_cachedMapWindow == __instance)
            {
                _cachedMapWindow = null;
            }
            if (ActiveMapCamera != null && ActiveMapCamera == __instance.cameraMap)
            {
                ActiveMapCamera = null;
            }
            return false;
        }

        [HarmonyPatch("Update")]
        [HarmonyPostfix]
        private static void UpdatePostfix(UiWindowMap __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || VRSetupWizard.IsOpen || VRGameVersionWarning.IsOpen)
                return;

            GameObject? cameraView = __instance.cameraView;
            Camera? cameraMap = __instance.cameraMap;

            if (!__instance.isActiveAndEnabled ||
                cameraView == null ||
                !cameraView.activeInHierarchy ||
                cameraMap == null)
            {
                _zoomStickReady = true;
                return;
            }

            float deadzone = VRControllerInput.GetStickDeadzone();

            // Left Stick -> Pan overhead map camera smoothly
            Vector2 leftStick = VRControllerInput.ReadStick(XRNode.LeftHand, VRControllerManager.LeftDevice);
            Vector2 pan = VRControllerInput.ApplyRadialDeadzone(leftStick, deadzone);
            if (pan.sqrMagnitude > 0.0001f)
            {
                float panSpeed = Mathf.Max(220f, cameraMap.orthographicSize * 0.75f);
                __instance.OnChangeDelta(pan * (panSpeed * Time.unscaledDeltaTime));
            }

            // Right Stick Y -> Step zoom in/out (R3 click is intentionally untouched)
            Vector2 rightStick = VRControllerInput.ReadStick(XRNode.RightHand, VRControllerManager.RightDevice);
            int zoomDir = VRControllerInput.TryTriggerDetent(rightStick.y, ref _zoomStickReady);
            if (zoomDir != 0)
            {
                __instance.OnChangeZoom(zoomDir > 0);
            }
        }
    }
}
