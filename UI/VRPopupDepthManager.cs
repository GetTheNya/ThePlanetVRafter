using System.Collections.Generic;
using BepInEx.Logging;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Marker component placed on nested UI popup/modal RectTransforms promoted forward in 3D space.
    /// Keeps VRCanvasHandler.SanitizeUiHierarchy from flattening their deliberate Z depth back to 0.
    /// </summary>
    public class VRPopupDepthMarker : MonoBehaviour
    {
        public bool IsActive;
        public float TargetLocalZ;
        public float DepthMeters;
        public int BaseSortingOrder;
        public bool BaseOverrideSorting;
        public bool AddedCanvas;
        public bool AddedRaycaster;
    }

    /// <summary>
    /// Manages 3D stereoscopic depth layering for nested UI popups, confirmation overlays,
    /// dropdown lists, notifications, and first-time info modals.
    /// Zero-GC during steady-state updates.
    /// </summary>
    public static class VRPopupDepthManager
    {
        public readonly struct PopupEntry
        {
            public readonly Canvas Canvas;
            public readonly RectTransform Rect;
            public readonly GraphicRaycaster Raycaster;

            public PopupEntry(Canvas canvas, RectTransform rect, GraphicRaycaster raycaster)
            {
                Canvas = canvas;
                Rect = rect;
                Raycaster = raycaster;
            }
        }

        private static readonly List<PopupEntry> s_ActivePopups = new List<PopupEntry>(16);
        private static readonly List<Canvas> s_CanvasScanBuffer = new List<Canvas>(8);
        private static ManualLogSource? _log;

        public static IReadOnlyList<PopupEntry> ActivePopups
        {
            get
            {
                PruneInactive();
                return s_ActivePopups;
            }
        }

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            s_ActivePopups.Clear();
        }

        public static void OnSceneLoaded()
        {
            s_ActivePopups.Clear();
        }

        public static void Shutdown()
        {
            for (int i = s_ActivePopups.Count - 1; i >= 0; i--)
            {
                var entry = s_ActivePopups[i];
                if (entry.Canvas != null)
                {
                    DemoteContainer(entry.Canvas.gameObject);
                }
            }
            s_ActivePopups.Clear();
            s_CanvasScanBuffer.Clear();
        }

        public static void RefreshActivePopups()
        {
            PruneInactive();
            for (int i = 0; i < s_ActivePopups.Count; i++)
            {
                var entry = s_ActivePopups[i];
                if (entry.Canvas != null && entry.Rect != null &&
                    entry.Rect.TryGetComponent<VRPopupDepthMarker>(out var marker) &&
                    marker.IsActive)
                {
                    ApplyLocalDepth(entry.Rect, marker);
                }
            }
        }

        public static void PromoteContainer(GameObject? target, float depthMeters, int sortingOrder)
        {
            if (target == null)
                return;

            Canvas? rootCanvas = target.GetComponentInParent<Canvas>(true)?.rootCanvas;
            if (rootCanvas == null || rootCanvas.renderMode != RenderMode.WorldSpace)
                return;

            // If target is already the root canvas itself, elevate via sortingOrder (handled by VRCanvasHandler)
            if (target == rootCanvas.gameObject)
            {
                if (rootCanvas.sortingOrder < sortingOrder)
                {
                    rootCanvas.sortingOrder = sortingOrder;
                }
                if (rootCanvas.TryGetComponent<VRCanvasHandler>(out var handler))
                {
                    handler.Recenter();
                }
                return;
            }

            if (!(target.transform is RectTransform rt))
                return;

            VRPopupDepthMarker marker;
            if (!target.TryGetComponent<VRPopupDepthMarker>(out marker))
            {
                marker = target.AddComponent<VRPopupDepthMarker>();
            }

            Canvas? subCanvas = target.GetComponent<Canvas>();
            if (subCanvas == null)
            {
                subCanvas = target.AddComponent<Canvas>();
                marker.AddedCanvas = true;
                marker.BaseOverrideSorting = false;
                marker.BaseSortingOrder = 0;
            }
            else if (!marker.IsActive)
            {
                marker.BaseOverrideSorting = subCanvas.overrideSorting;
                marker.BaseSortingOrder = subCanvas.sortingOrder;
            }

            subCanvas.overrideSorting = true;
            if (subCanvas.sortingOrder < sortingOrder)
            {
                subCanvas.sortingOrder = sortingOrder;
            }

            GraphicRaycaster? raycaster = target.GetComponent<GraphicRaycaster>();
            if (raycaster == null)
            {
                raycaster = target.AddComponent<GraphicRaycaster>();
                marker.AddedRaycaster = true;
            }
            raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            marker.DepthMeters = depthMeters;
            marker.IsActive = true;
            ApplyLocalDepth(rt, marker);

            RegisterActivePopup(subCanvas, rt, raycaster);
            VRCanvasHandler.ApplyOverlayShaderToHierarchy(target);
        }

        public static void DemoteContainer(GameObject? target)
        {
            if (target == null)
                return;

            if (target.TryGetComponent<VRPopupDepthMarker>(out var marker))
            {
                marker.IsActive = false;
                marker.TargetLocalZ = 0f;

                if (target.transform is RectTransform rt)
                {
                    Vector3 lp = rt.localPosition;
                    rt.localPosition = new Vector3(lp.x, lp.y, 0f);
                }

                if (target.TryGetComponent<Canvas>(out var subCanvas) && !subCanvas.isRootCanvas)
                {
                    if (marker.AddedCanvas)
                    {
                        subCanvas.overrideSorting = false;
                    }
                    else
                    {
                        subCanvas.overrideSorting = marker.BaseOverrideSorting;
                        subCanvas.sortingOrder = marker.BaseSortingOrder;
                    }
                }
            }

            if (target.TryGetComponent<Canvas>(out var c))
            {
                UnregisterActivePopup(c);
            }
        }

        public static void ElevateDropdown(TMP_Dropdown? dropdown)
        {
            if (dropdown == null)
                return;

            s_CanvasScanBuffer.Clear();
            dropdown.GetComponentsInChildren(false, s_CanvasScanBuffer);
            for (int i = 0; i < s_CanvasScanBuffer.Count; i++)
            {
                var c = s_CanvasScanBuffer[i];
                if (c == null || c.isRootCanvas)
                    continue;

                if (c.gameObject.name.IndexOf("Dropdown", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    PromoteContainer(c.gameObject, depthMeters: 0.032f, sortingOrder: 30000);
                }
            }
            s_CanvasScanBuffer.Clear();
        }

        public static void ElevateTooltip(UiTooltip? tooltip)
        {
            if (tooltip == null)
                return;

            Canvas? rootCanvas = tooltip.GetComponentInParent<Canvas>(true)?.rootCanvas;
            if (rootCanvas == null || VRCanvasHandler.CheckIsTooltipCanvas(rootCanvas))
                return;

            PromoteContainer(tooltip.gameObject, depthMeters: 0.028f, sortingOrder: 2600);
        }

        private static void ApplyLocalDepth(RectTransform rt, VRPopupDepthMarker marker)
        {
            Transform? parent = rt.parent;
            float parentScaleZ = parent != null ? Mathf.Abs(parent.lossyScale.z) : 0.001f;
            if (parentScaleZ < 0.00005f)
            {
                parentScaleZ = 0.001f;
            }

            float targetLocalZ = -marker.DepthMeters / parentScaleZ;
            marker.TargetLocalZ = targetLocalZ;

            Vector3 lp = rt.localPosition;
            if (Mathf.Abs(lp.z - targetLocalZ) > 0.01f)
            {
                rt.localPosition = new Vector3(lp.x, lp.y, targetLocalZ);
            }
        }

        private static void RegisterActivePopup(Canvas canvas, RectTransform rect, GraphicRaycaster raycaster)
        {
            for (int i = 0; i < s_ActivePopups.Count; i++)
            {
                if (s_ActivePopups[i].Canvas == canvas)
                    return;
            }
            s_ActivePopups.Add(new PopupEntry(canvas, rect, raycaster));
            _log?.LogDebug($"[VRPopupDepthManager] Promoted popup '{canvas.gameObject.name}' ({rect.GetComponent<VRPopupDepthMarker>()?.DepthMeters:F3}m forward).");
        }

        private static void UnregisterActivePopup(Canvas canvas)
        {
            for (int i = s_ActivePopups.Count - 1; i >= 0; i--)
            {
                if (s_ActivePopups[i].Canvas == canvas)
                {
                    s_ActivePopups.RemoveAt(i);
                }
            }
        }

        private static void PruneInactive()
        {
            for (int i = s_ActivePopups.Count - 1; i >= 0; i--)
            {
                var entry = s_ActivePopups[i];
                if (entry.Canvas == null || entry.Rect == null || !entry.Canvas.gameObject.activeInHierarchy)
                {
                    s_ActivePopups.RemoveAt(i);
                }
            }
        }
    }
}
