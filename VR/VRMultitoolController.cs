using System.Collections.Generic;
using BepInEx.Logging;
using SpaceCraft;
using UnityEngine;
using UnityEngine.SceneManagement;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;

namespace ThePlanetVRafter.VR
{
    /// <summary>
    /// Stage 3: Detaches the native first-person MultiTool from the camera/FP armature
    /// onto a calibrated VRMultitoolPivot under the dominant VR controller, hides flat-screen FP arms,
    /// rigs the flashlight (Multitool / Offhand / Head), provides the 6DOF aim ray,
    /// and renders a subtle zero-GC 3D laser dot at the hit position.
    /// </summary>
    [DefaultExecutionOrder(0)]
    public class VRMultitoolController : MonoBehaviour
    {
        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRMultitoolController? _instance;

        private PlayerMainController? _boundPlayer;
        private PlayerMultitool? _boundPlayerMultitool;
        private PlayerAimController? _boundAimController;
        private Transform? _boundMultitool;
        private Transform? _fpBodyTransform;

        private Transform? _multitoolPivot;
        private Transform? _aimOrigin;
        private Transform? _flashlightPivot;
        private readonly List<Transform> _spotLights = new List<Transform>(4);

        private GameObject? _aimDotGo;
        private Renderer? _aimDotRenderer;
        private static Material? s_AimDotMaterial;
        private MaterialPropertyBlock? _aimDotMpb;

        private int _aimDotMask;
        private float _nextBindAttemptTime;

        private static readonly RaycastHit[] s_RaycastHits = new RaycastHit[16];
        private static readonly int BaseColorID = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorID = Shader.PropertyToID("_Color");

        private static readonly Color DotIdleColor = new Color(0.85f, 0.95f, 1f, 0.55f);
        private static readonly Color DotInteractColor = new Color(0.2f, 1f, 0.85f, 0.95f);
        private static readonly Color DotDeconstructColor = new Color(1f, 0.6f, 0.15f, 0.95f);

        private const float AimDotMaxDistance = 12f;
        private const float AimDotSurfaceOffset = 0.015f;

        private readonly struct SavedTransformState
        {
            public readonly Transform Target;
            public readonly Transform? OriginalParent;
            public readonly Vector3 LocalPosition;
            public readonly Quaternion LocalRotation;
            public readonly Vector3 LocalScale;

            public SavedTransformState(Transform target)
            {
                Target = target;
                OriginalParent = target.parent;
                LocalPosition = target.localPosition;
                LocalRotation = target.localRotation;
                LocalScale = target.localScale;
            }

            public void Restore()
            {
                if (Target == null)
                    return;

                if (OriginalParent != null)
                {
                    Target.SetParent(OriginalParent, false);
                    Target.localPosition = LocalPosition;
                    Target.localRotation = LocalRotation;
                    Target.localScale = LocalScale;
                }
                else
                {
                    Target.SetParent(null, true);
                }
            }
        }

        private SavedTransformState? _savedMultitoolState;
        private readonly List<SavedTransformState> _savedLightStates = new List<SavedTransformState>(4);
        private readonly List<SkinnedMeshRenderer> _disabledFpRenderers = new List<SkinnedMeshRenderer>(4);

        public static bool RequestHolster { get; set; }
        public static bool IsHolstered => _instance != null && _instance._holsterBlend > 0.35f;

        private float _holsterBlend;

        public static bool IsDetached =>
            _instance != null &&
            _instance._boundMultitool != null &&
            _instance._multitoolPivot != null &&
            _instance._aimOrigin != null;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRMultitoolController");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRMultitoolController>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRMultitoolController] Initialized 6DOF Multitool Controller.");
        }

        public static void Shutdown()
        {
            RequestHolster = false;
            Patches.ConstraintOnAimPatch.ResetGhostDistanceOffset();

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }

            if (s_AimDotMaterial != null)
            {
                Destroy(s_AimDotMaterial);
                s_AimDotMaterial = null;
            }
        }

        /// <summary>
        /// Zero-GC accessor called from PlayerAimController.Update Postfix.
        /// Returns false when not in gameplay or before detachment so vanilla camera aim acts as fallback.
        /// </summary>
        public static bool TryGetAimRay(out Ray ray)
        {
            var inst = _instance;
            if (inst == null ||
                inst._aimOrigin == null ||
                inst._boundMultitool == null ||
                VRInputManager.IsUiMode ||
                VRVehicleController.IsDriving)
            {
                ray = default;
                return false;
            }

            ray = new Ray(inst._aimOrigin.position, inst._aimOrigin.forward);
            return true;
        }

        private void InitInternal()
        {
            int exclude = 0;
            ExcludeLayer(ref exclude, "Ignore Raycast");
            ExcludeLayer(ref exclude, "UI");
            ExcludeLayer(ref exclude, "OnlyOnMap");
            ExcludeLayer(ref exclude, "PlayerAndRover");
            ExcludeLayer(ref exclude, "Water");
            _aimDotMask = ~exclude;

            _aimDotMpb = new MaterialPropertyBlock();
            CreateAimDot();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void ExcludeLayer(ref int mask, string layerName)
        {
            int idx = LayerMask.NameToLayer(layerName);
            if (idx >= 0) mask |= (1 << idx);
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            CleanupRuntimeObjects();
            if (_aimDotGo != null) Destroy(_aimDotGo);
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                ClearBinding();
                Patches.ConstraintOnAimPatch.ResetGhostDistanceOffset();
            }
        }

        private void ClearBinding()
        {
            // Restore native game objects BEFORE destroying our runtime pivots
            for (int i = 0; i < _savedLightStates.Count; i++)
            {
                _savedLightStates[i].Restore();
            }
            _savedLightStates.Clear();

            if (_savedMultitoolState.HasValue)
            {
                _savedMultitoolState.Value.Restore();
                _savedMultitoolState = null;
            }

            for (int i = 0; i < _disabledFpRenderers.Count; i++)
            {
                if (_disabledFpRenderers[i] != null)
                {
                    _disabledFpRenderers[i].enabled = true;
                }
            }
            _disabledFpRenderers.Clear();

            _boundPlayer = null;
            _boundPlayerMultitool = null;
            _boundAimController = null;
            _boundMultitool = null;
            _fpBodyTransform = null;
            RequestHolster = false;
            _holsterBlend = 0f;
            _spotLights.Clear();
            CleanupRuntimeObjects();
            HideAimDot();
        }

        private void CleanupRuntimeObjects()
        {
            if (_multitoolPivot != null)
            {
                Destroy(_multitoolPivot.gameObject);
                _multitoolPivot = null;
            }
            _aimOrigin = null;

            if (_flashlightPivot != null)
            {
                Destroy(_flashlightPivot.gameObject);
                _flashlightPivot = null;
            }
        }

        private void CreateAimDot()
        {
            _aimDotGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _aimDotGo.name = "VRAimReticleDot";
            DontDestroyOnLoad(_aimDotGo);

            VRGameContext.StripColliders(_aimDotGo);
            int ignoreLayer = LayerMask.NameToLayer("Ignore Raycast");
            if (ignoreLayer >= 0) _aimDotGo.layer = ignoreLayer;

            _aimDotRenderer = _aimDotGo.GetComponent<Renderer>();
            if (_aimDotRenderer != null)
            {
                _aimDotRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _aimDotRenderer.receiveShadows = false;
                _aimDotRenderer.sortingOrder = 100;

                if (s_AimDotMaterial == null)
                {
                    Shader? shader = VRShaderFixup.FindShader(
                        "Sprites/Default",
                        "UI/Default",
                        "Universal Render Pipeline/Unlit");

                    if (shader != null)
                    {
                        s_AimDotMaterial = new Material(shader)
                        {
                            hideFlags = HideFlags.HideAndDontSave,
                            renderQueue = 3200
                        };
                    }
                }

                if (s_AimDotMaterial != null)
                {
                    _aimDotRenderer.sharedMaterial = s_AimDotMaterial;
                }
            }

            _aimDotGo.SetActive(false);
        }

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            if (UI.VRUIManager.IsIntroScene)
            {
                if (_boundPlayer != null) ClearBinding();
                HideAimDot();
                return;
            }

            var activePlayer = VRGameContext.GetActivePlayer();
            if (activePlayer == null)
            {
                if (_boundPlayer != null) ClearBinding();
                HideAimDot();
                return;
            }

            if (_boundPlayer != activePlayer || _boundMultitool == null || _multitoolPivot == null)
            {
                if (Time.unscaledTime >= _nextBindAttemptTime)
                {
                    _nextBindAttemptTime = Time.unscaledTime + 0.25f;
                    TryBindToPlayer(activePlayer);
                }
                if (_boundMultitool == null || _multitoolPivot == null)
                {
                    HideAimDot();
                    return;
                }
            }

#if DEBUG
            bool calibrating = Diagnostics.VROffsetCalibrator.IsActive;
            if (calibrating && !Diagnostics.VROffsetCalibrator.ShowMultitool)
            {
                HideAimDot();
                return;
            }
#endif

            UpdatePivotAndVisibility();
            UpdateFlashlightMount();
            UpdateAimDot(activePlayer);
        }

        private void TryBindToPlayer(PlayerMainController player)
        {
            Transform? dominantHand = VRControllerManager.DominantControllerTransform;
            if (dominantHand == null)
                return;

            if (!player.TryGetComponent<PlayerMultitool>(out var playerMultitool))
                return;

            Transform? multitool = playerMultitool.GetMultiToolMine()?.transform
                                ?? playerMultitool.GetMultiToolLight()?.transform;
            if (multitool == null)
                return;

            ClearBinding();

            // 1. Find FP rig ancestor to disable flat-screen arms mesh without breaking Animator or TP co-op avatar
            Transform? fpRig = FindAncestorByName(multitool, "Rig_FP_Player_Character");
            if (fpRig != null)
            {
                _fpBodyTransform = fpRig.parent;
                var smrs = fpRig.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < smrs.Length; i++)
                {
                    if (smrs[i] != null && smrs[i].enabled)
                    {
                        smrs[i].enabled = false;
                        _disabledFpRenderers.Add(smrs[i]);
                    }
                }
                _log?.LogInfo($"[VRMultitoolController] Disabled {smrs.Length} FP arm SkinnedMeshRenderer(s) under '{fpRig.name}'.");
            }

            // 2. Create VRMultitoolPivot under dominant controller
            var pivotGo = new GameObject("VRMultitoolPivot");
            _multitoolPivot = pivotGo.transform;
            _multitoolPivot.SetParent(dominantHand, false);

            // 3. Reparent native MultiTool into VRMultitoolPivot
            _savedMultitoolState = new SavedTransformState(multitool);
            multitool.SetParent(_multitoolPivot, false);
            multitool.localPosition = Vector3.zero;
            multitool.localRotation = Quaternion.identity;
            multitool.localScale = Vector3.one * VRConfig.MultitoolScale.Value;

            // 4. Create AimOrigin at the barrel tip (+Z)
            var aimGo = new GameObject("VRMultitool_AimOrigin");
            _aimOrigin = aimGo.transform;
            _aimOrigin.SetParent(_multitoolPivot, false);
            _aimOrigin.localPosition = new Vector3(0f, 0.02f, 0.18f) * VRConfig.MultitoolScale.Value;
            _aimOrigin.localRotation = Quaternion.identity;

            // 5. Detach T1/T2/T3 Spot Lights into VRFlashlightPivot so mount mode can switch freely
            //    and the light stays active when opening inventory in dark wrecks
            var lightPivotGo = new GameObject("VRFlashlightPivot");
            _flashlightPivot = lightPivotGo.transform;
            _flashlightPivot.SetParent(dominantHand, false);

            var lights = multitool.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < lights.Length; i++)
            {
                var l = lights[i];
                if (l == null || l.type != LightType.Spot)
                    continue;

                Transform lt = l.transform;
                _savedLightStates.Add(new SavedTransformState(lt));
                lt.SetParent(_flashlightPivot, false);
                lt.localPosition = Vector3.zero;
                // Straighten vanilla -12.5 deg flat-screen Yaw offset so beam aligns with VR hand/head
                lt.localRotation = Quaternion.identity;
                _spotLights.Add(lt);
            }

            _boundPlayer = player;
            _boundPlayerMultitool = playerMultitool;
            _boundAimController = player.GetAimController();
            _boundMultitool = multitool;

            _log?.LogInfo($"[VRMultitoolController] Detached native MultiTool onto '{dominantHand.name}' (spotlights rigged: {_spotLights.Count}).");
        }

        private void UpdatePivotAndVisibility()
        {
            if (_multitoolPivot == null || _boundMultitool == null)
                return;

            Transform? dominantHand = VRControllerManager.DominantControllerTransform;
            if (dominantHand != null && _multitoolPivot.parent != dominantHand)
            {
                _multitoolPivot.SetParent(dominantHand, false);
            }

#if DEBUG
            bool calibrating = Diagnostics.VROffsetCalibrator.IsActive;
#else
            const bool calibrating = false;
#endif

            float scale = VRConfig.MultitoolScale.Value;
#if DEBUG
            if (Diagnostics.VROffsetCalibrator.TryGetMultitoolOverride(out Vector3 calPos, out Quaternion calRot, out float calScale))
            {
                if (!calibrating)
                {
                    _multitoolPivot.localPosition = calPos;
                    _multitoolPivot.localRotation = calRot;
                }
                scale = calScale;
            }
            else if (!calibrating)
#else
            if (!calibrating)
#endif
            {
                float sign = VRControllerManager.DominantHandSign;
                Vector3 posOff = VRConfig.MultitoolPositionOffset.Value;
                Vector3 rotOff = VRConfig.MultitoolRotationOffset.Value;

                VRGameContext.ApplyMirroredLocalOffset(_multitoolPivot, posOff, rotOff, sign);
            }

            if (!calibrating)
            {
                bool wantHolster = RequestHolster || UI.VRBuildWheel.IsOpen;
                float targetHolster = wantHolster ? 1f : 0f;
                _holsterBlend = Mathf.MoveTowards(_holsterBlend, targetHolster, Time.unscaledDeltaTime * 7.5f);
                float holsterEase = _holsterBlend * _holsterBlend * (3f - 2f * _holsterBlend);
                float effectiveScale = scale * Mathf.Lerp(1f, 0.001f, holsterEase);

                Vector3 targetScale = Vector3.one * effectiveScale;
                if ((_boundMultitool.localScale - targetScale).sqrMagnitude > 0.000001f)
                {
                    _boundMultitool.localScale = targetScale;
                }
            }

            if (_aimOrigin != null)
            {
#if DEBUG
                float aimScale = calibrating ? Diagnostics.VROffsetCalibrator.CalibratedMultitoolScale : scale;
#else
                float aimScale = scale;
#endif
                _aimOrigin.localPosition = new Vector3(0f, 0.02f, 0.18f) * aimScale;
            }

            // Respect UI menus, vanilla F2 VisualsToggler (_fpBodyTransform), and proximity auto-holster
            bool bodyVisible = _fpBodyTransform == null || _fpBodyTransform.gameObject.activeSelf;
            bool showMultitool = calibrating ||
                                 (bodyVisible &&
                                  !VRVehicleController.IsDriving &&
                                  !VREmoteController.IsActive &&
                                  !VRGameContext.IsAnyWindowOrMenuOpen() &&
                                  _holsterBlend < 0.96f);

            if (_multitoolPivot.gameObject.activeSelf != showMultitool)
            {
                _multitoolPivot.gameObject.SetActive(showMultitool);
            }
        }

        private void UpdateFlashlightMount()
        {
            if (_flashlightPivot == null || _spotLights.Count == 0)
                return;

            FlashlightMount mount = VRConfig.FlashlightPosition.Value;

            if (mount == FlashlightMount.Head)
            {
                Camera? cam = VRGameContext.GetActiveCamera();
                if (cam != null)
                {
                    if (_flashlightPivot.parent != cam.transform)
                    {
                        _flashlightPivot.SetParent(cam.transform, false);
                    }
                    _flashlightPivot.localPosition = new Vector3(0f, 0.08f, 0.05f);
                    _flashlightPivot.localRotation = Quaternion.identity;
                }
            }
            else if (mount == FlashlightMount.Offhand)
            {
                Transform? offhand = VRControllerManager.OffhandControllerTransform;
                if (offhand != null)
                {
                    if (_flashlightPivot.parent != offhand)
                    {
                        _flashlightPivot.SetParent(offhand, false);
                    }
                    float offSign = -VRControllerManager.DominantHandSign;
                    Vector3 rotOff = VRConfig.ControllerRotationOffset.Value;
                    VRGameContext.ApplyMirroredLocalOffset(_flashlightPivot, new Vector3(0f, 0.02f, 0.05f), rotOff, offSign);
                }
            }
            else // FlashlightMount.Multitool
            {
                Transform? dominant = VRControllerManager.DominantControllerTransform;
                if (dominant != null && _multitoolPivot != null)
                {
                    if (_flashlightPivot.parent != dominant)
                    {
                        _flashlightPivot.SetParent(dominant, false);
                    }
                    Quaternion rot = _multitoolPivot.localRotation;
                    float scale = VRConfig.MultitoolScale.Value;
#if DEBUG
                    if (Diagnostics.VROffsetCalibrator.TryGetMultitoolOverride(out _, out _, out float calScale))
                    {
                        scale = calScale;
                    }
#endif
                    _flashlightPivot.localPosition = _multitoolPivot.localPosition + rot * (new Vector3(0f, 0.04f, 0.16f) * scale);
                    _flashlightPivot.localRotation = rot;
                }
            }
        }

        private void UpdateAimDot(PlayerMainController player)
        {
            if (_aimDotGo == null || _aimDotRenderer == null || _aimDotMpb == null)
                return;

            bool shouldShow = VRConfig.ShowAimReticle.Value &&
                              !IsHolstered &&
                              !VRVehicleController.IsDriving &&
                              !VREmoteController.IsActive &&
                              !VRInputManager.IsUiMode &&
                              !UI.VRBuildWheel.IsOpen &&
                              VRInputManager.CurrentState != VRInputState.Teleport_Aiming &&
                              _aimOrigin != null &&
                              _multitoolPivot != null &&
                              _multitoolPivot.gameObject.activeInHierarchy;

            if (!shouldShow)
            {
                HideAimDot();
                return;
            }

            Vector3 origin = _aimOrigin!.position;
            Vector3 dir = _aimOrigin.forward;

            bool foundWorld = VRGameContext.TryRaycastClosestIgnoring(
                origin, dir, AimDotMaxDistance, _aimDotMask, player.transform, s_RaycastHits, out RaycastHit bestHit);

            float maxWatchDist = foundWorld ? bestHit.distance : AimDotMaxDistance;
            bool hitWatch = UI.VRWristHud.TryRaycastWatch(new Ray(origin, dir), maxWatchDist, out Vector3 watchPt, out Vector3 watchNorm);

            if (!hitWatch && !foundWorld)
            {
                HideAimDot();
                return;
            }

            if (!_aimDotGo.activeSelf)
            {
                _aimDotGo.SetActive(true);
            }

            Vector3 hitPos;
            Vector3 hitNorm;
            float minDist;
            if (hitWatch)
            {
                hitPos = watchPt;
                hitNorm = watchNorm;
                minDist = Vector3.Distance(origin, watchPt);
            }
            else
            {
                hitPos = bestHit.point;
                hitNorm = bestHit.normal;
                minDist = bestHit.distance;
            }

            _aimDotGo.transform.position = hitPos + hitNorm * (hitWatch ? 0.004f : AimDotSurfaceOffset);
            float dotScale = Mathf.Clamp(minDist * 0.01f, 0.007f, 0.055f);
            _aimDotGo.transform.localScale = new Vector3(dotScale, dotScale, dotScale);

            bool hasActionnable = !hitWatch &&
                                  _boundAimController != null &&
                                  _boundAimController.GetAimedActionnables().Count > 0;
            bool isDeconstruct = _boundPlayerMultitool != null &&
                                 _boundPlayerMultitool.GetState() == DataConfig.MultiToolState.Deconstruct;

            Color c = hasActionnable
                ? (isDeconstruct ? DotDeconstructColor : DotInteractColor)
                : DotIdleColor;

            _aimDotMpb.SetColor(BaseColorID, c);
            _aimDotMpb.SetColor(ColorID, c);
            _aimDotRenderer.SetPropertyBlock(_aimDotMpb);
        }

        private void HideAimDot()
        {
            if (_aimDotGo != null && _aimDotGo.activeSelf)
            {
                _aimDotGo.SetActive(false);
            }
        }

        private static Transform? FindAncestorByName(Transform start, string targetName)
        {
            Transform? cur = start.parent;
            while (cur != null)
            {
                if (cur.name == targetName)
                    return cur;
                cur = cur.parent;
            }
            return null;
        }
    }
}
