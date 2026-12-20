using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Converts MachineBeaconUpdater markers (player beacons, Nomad Rover, Return Portal,
    /// story WorldMarkers) from ScreenSpaceOverlay screen-pixel projections into true 3D
    /// WorldSpace VR billboards visible in stereo through terrain (renderQueue 3800).
    /// </summary>
    [HarmonyPatch(typeof(MachineBeaconUpdater), "LateUpdate")]
    public static class VRBeaconPatch
    {
        private const int BeaconRenderQueue = 3800; // Above 3D world, below Vignette (3920) & Backdrop (4100)
        private const float MaxStereoProjectionDistance = 25f;
        private const float BaseAngularScale = 0.00075f;
        private const float AnchorHeightOffset = 1.0f;

        private static readonly int UnityGuiZTestId = Shader.PropertyToID("unity_GUIZTestMode");
        private static readonly FieldInfo? CanvasField =
            AccessTools.Field(typeof(MachineBeaconUpdater), "canvas");

        private static readonly HashSet<int> ConfiguredCanvasIds = new HashSet<int>();
        private static readonly Dictionary<Material, Material> MaterialClones = new Dictionary<Material, Material>();

        public static void Shutdown()
        {
            ConfiguredCanvasIds.Clear();
            foreach (var kvp in MaterialClones)
            {
                if (kvp.Value != null)
                {
                    Object.Destroy(kvp.Value);
                }
            }
            MaterialClones.Clear();
        }

        private static void Postfix(MachineBeaconUpdater __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || VRManager.IsShuttingDown || __instance == null || CanvasField == null)
                return;

            // Vanilla MachineBeaconUpdater.LateUpdate skips markers without canvasPosition (e.g. WorldMarker in level2)
            if (__instance.canvasPosition == null)
                return;

            var uiGo = CanvasField.GetValue(__instance) as GameObject;
            if (uiGo == null)
                return;

            var nearestCanvas = uiGo.GetComponentInParent<Canvas>(true);
            if (nearestCanvas == null)
                return;
            var rootCanvas = nearestCanvas.rootCanvas != null ? nearestCanvas.rootCanvas : nearestCanvas;

            if (rootCanvas.TryGetComponent<UI.VRCanvasHandler>(out var strayHandler))
            {
                Object.Destroy(strayHandler);
            }

            var activeCam = VRGameContext.GetActiveCamera();
            if (activeCam == null)
                return;

            int canvasId = rootCanvas.GetInstanceID();
            if (!ConfiguredCanvasIds.Contains(canvasId))
            {
                ConfigureBeaconCanvasForVR(rootCanvas, __instance, activeCam);
                ConfiguredCanvasIds.Add(canvasId);
            }
            else if (rootCanvas.worldCamera != activeCam)
            {
                rootCanvas.worldCamera = activeCam;
            }

            // Hide markers during menus, loading, or solid 360-degree fades so they never overlap UI
            if (MachineBeaconUpdater.HideBeacons ||
                VRGameContext.IsAnyWindowOrMenuOpen() ||
                VRComfortOverlay.IsBackdropOpaque)
            {
                if (uiGo.activeSelf)
                    uiGo.SetActive(false);
                return;
            }

            Vector3 anchorPos = __instance.canvasPosition != null
                ? __instance.canvasPosition.transform.position
                : __instance.transform.position + Vector3.up * AnchorHeightOffset;

            // Preserve vanilla interior/exterior instance isolation (wrecks / procedural portals)
            if (ProceduralInstancesHandler.Instance != null)
            {
                var player = VRGameContext.GetActivePlayer();
                if (player != null)
                {
                    bool playerInside = ProceduralInstancesHandler.Instance.IsInsideAnInstance(player.transform.position);
                    bool beaconInside = ProceduralInstancesHandler.Instance.IsInsideAnInstance(anchorPos);
                    if (playerInside != beaconInside)
                    {
                        if (uiGo.activeSelf)
                            uiGo.SetActive(false);
                        return;
                    }
                }
            }

            Vector3 toBeacon = anchorPos - activeCam.transform.position;
            float realDist = toBeacon.magnitude;

            if (realDist < 0.05f)
            {
                if (uiGo.activeSelf)
                    uiGo.SetActive(false);
                return;
            }

            Vector3 dir = toBeacon / realDist;
            bool inFront = Vector3.Dot(activeCam.transform.forward, dir) > -0.15f;
            if (!inFront)
            {
                if (uiGo.activeSelf)
                    uiGo.SetActive(false);
                return;
            }

            if (!uiGo.activeSelf)
                uiGo.SetActive(true);

            // Reset vanilla screen-pixel position/rotation, but preserve prefab localScale (e.g., Beacon1/Canvas/UI uses scale 300)
            if (uiGo.transform != rootCanvas.transform)
            {
                uiGo.transform.localPosition = Vector3.zero;
                uiGo.transform.localRotation = Quaternion.identity;
            }

            // Project distant markers onto a comfortable 25m stereo sphere along exact 3D direction.
            // Keep billboard upright to world horizon (Vector3.up) so head roll / tilted yaw never spins markers.
            float displayDist = Mathf.Min(realDist, MaxStereoProjectionDistance);
            Transform canvasTr = rootCanvas.transform;
            canvasTr.position = activeCam.transform.position + dir * displayDist;
            Vector3 upAxis = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) < 0.985f ? Vector3.up : activeCam.transform.up;
            canvasTr.rotation = Quaternion.LookRotation(dir, upAxis);

            float distFalloff = Mathf.Lerp(1.0f, 0.72f, Mathf.InverseLerp(20f, 800f, realDist));
            float worldScale = Mathf.Max(displayDist, 2.0f) * BaseAngularScale * distFalloff;

            // Compensate for non-unit parent scales (e.g., Rover_Beacon or scaled prefabs)
            Vector3 parentScale = canvasTr.parent != null ? canvasTr.parent.lossyScale : Vector3.one;
            canvasTr.localScale = new Vector3(
                SafeDiv(worldScale, parentScale.x),
                SafeDiv(worldScale, parentScale.y),
                SafeDiv(worldScale, parentScale.z));
        }

        private static void ConfigureBeaconCanvasForVR(Canvas rootCanvas, MachineBeaconUpdater owner, Camera activeCam)
        {
            Transform? parent = rootCanvas.transform.parent;
            if (parent != null && IsNonUniformScale(parent.lossyScale))
            {
                rootCanvas.transform.SetParent(null, true);
                if (!rootCanvas.TryGetComponent<VRBeaconDetachedMarker>(out _))
                {
                    rootCanvas.gameObject.AddComponent<VRBeaconDetachedMarker>();
                }
                var link = owner.gameObject.AddComponent<VRBeaconOwner>();
                link.Initialize(rootCanvas.gameObject, rootCanvas.GetInstanceID());
            }

            if (rootCanvas.renderMode != RenderMode.WorldSpace)
                rootCanvas.renderMode = RenderMode.WorldSpace;

            rootCanvas.worldCamera = activeCam;
            rootCanvas.overrideSorting = true;
            rootCanvas.sortingOrder = 500;

            if (rootCanvas.transform is RectTransform rootRt)
            {
                rootRt.pivot = new Vector2(0.5f, 0.5f);
            }

            var scaler = rootCanvas.GetComponent<CanvasScaler>();
            if (scaler != null)
                scaler.enabled = false;

            // Ensure icons & labels render through terrain/walls without mutating shared assets
            var graphics = rootCanvas.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                var g = graphics[i];
                if (g == null) continue;

                g.raycastTarget = false;

                if (g is TMP_Text tmp)
                {
                    var tmpMat = tmp.fontSharedMaterial;
                    if (tmpMat != null)
                    {
                        tmp.fontSharedMaterial = GetOrCloneBeaconMaterial(tmpMat);
                        tmp.SetMaterialDirty();
                    }
                    continue;
                }

                var srcMat = g.materialForRendering;
                if (srcMat != null)
                {
                    g.material = GetOrCloneBeaconMaterial(srcMat);
                    g.SetMaterialDirty();
                }
            }
        }

        private static Material GetOrCloneBeaconMaterial(Material srcMat)
        {
            if (MaterialClones.TryGetValue(srcMat, out var cached) && cached != null)
                return cached;

            var instMat = new Material(srcMat)
            {
                hideFlags = HideFlags.HideAndDontSave,
                renderQueue = BeaconRenderQueue
            };
            instMat.SetInt(UnityGuiZTestId, (int)CompareFunction.Always);
            MaterialClones[srcMat] = instMat;
            return instMat;
        }

        private static float SafeDiv(float value, float denom)
        {
            float abs = Mathf.Abs(denom);
            return abs > 0.0001f ? value / abs : value;
        }

        private static bool IsNonUniformScale(Vector3 s)
        {
            float ax = Mathf.Abs(s.x);
            float ay = Mathf.Abs(s.y);
            float az = Mathf.Abs(s.z);
            return Mathf.Abs(ax - ay) > 0.01f ||
                    Mathf.Abs(ax - az) > 0.01f ||
                    Mathf.Abs(ay - az) > 0.01f;
        }

        internal static void RemoveConfiguredCanvasId(int canvasId)
        {
            ConfiguredCanvasIds.Remove(canvasId);
        }
    }

    internal sealed class VRBeaconDetachedMarker : MonoBehaviour
    {
    }

    internal sealed class VRBeaconOwner : MonoBehaviour
    {
        private GameObject? _detachedCanvas;
        private int _canvasId;

        public void Initialize(GameObject detachedCanvas, int canvasId)
        {
            _detachedCanvas = detachedCanvas;
            _canvasId = canvasId;
        }

        private void OnEnable()
        {
            if (_detachedCanvas != null && !_detachedCanvas.activeSelf)
            {
                _detachedCanvas.SetActive(true);
            }
        }

        private void OnDisable()
        {
            if (_detachedCanvas != null && _detachedCanvas.activeSelf)
            {
                _detachedCanvas.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            VRBeaconPatch.RemoveConfiguredCanvasId(_canvasId);
            if (_detachedCanvas != null)
            {
                Destroy(_detachedCanvas);
                _detachedCanvas = null;
            }
        }
    }
}
