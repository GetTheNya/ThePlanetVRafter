using System;
using System.Collections.Generic;
using System.Reflection;
using GameOptionsUtility;
using HarmonyLib;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ThePlanetVRafter.Core;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Adapts vanilla Options -> Graphics and Options -> General tabs for VR:
    /// - Graphics: keeps Window Mode &amp; Resolution for the flat desktop mirror window and preserves
    ///   all real graphics settings (Quality, GPU Resident Drawer, GPU Occlusion, Adaptive LOD),
    ///   adds a mirror-only notice above them, and hides VR-irrelevant display settings
    ///   (Refresh Rate, VSync, Target Framerate).
    /// - General: hides Camera Screen Shake (replaced by VR controller haptics) with an explanatory note.
    /// Leaves Options -> Controls untouched (handled by VRControlsTabAdapter).
    /// </summary>
    public class VRVanillaOptionsAdapter : MonoBehaviour
    {
        private enum TabKind
        {
            Graphics,
            General
        }

        private const float GraphicsNoteHeight = 136f;
        private const float GeneralNoteHeight = 96f;

        private const string GraphicsMirrorNoteText =
            "Flat Desktop Mirror Only: Window Mode and Resolution control only the flat monitor mirror window " +
            "(VR headset resolution and UI scale are unaffected).\n" +
            "Refresh Rate, VSync, and Target FPS have no effect in VR and are hidden.";

        private const string GeneralScreenShakeNoteText =
            "Screen Shake is disabled in VR and replaced by controller haptics (configure Haptics in the VR tab).";

        private static readonly Type? s_DropDownResolutionType = ResolveGameOptionsType("GameOptionsUtility.DropDownResolution");
        private static readonly Type? s_DropDownRefreshRateType = ResolveGameOptionsType("GameOptionsUtility.DropDownRefreshRate");
        private static readonly Type? s_ToggleVSyncType = ResolveGameOptionsType("GameOptionsUtility.ToggleVSync");
        private static readonly Type? s_SliderTargetFramerateType = ResolveGameOptionsType("GameOptionsUtility.SliderTargetFramerate");
        private static readonly Type? s_ToggleResidentDrawerType = ResolveGameOptionsType("GameOptionsUtility.ToggleResidentDrawer");
        private static readonly Type? s_ToggleGpuOcclusionType = ResolveGameOptionsType("GameOptionsUtility.ToggleGPUOcclusionCulling");
        private static readonly Type? s_ToggleAdaptiveLodType = ResolveGameOptionsType("GameOptionsUtility.ToggleAdaptiveLODBias");
        private static readonly Type? s_ButtonApplyOptionsType = ResolveGameOptionsType("GameOptionsUtility.ButtonApplyOptions");

        private static readonly FieldInfo? s_ResolutionRefreshField =
            s_DropDownResolutionType?.GetField("dropDownRefreshRate", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        private static readonly FieldInfo? s_VSyncFramerateField =
            s_ToggleVSyncType?.GetField("targetFrameRateDropdown", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        private static readonly AccessTools.FieldRef<HideForGamepad, GameObject>? s_HideTargetRef;

        static VRVanillaOptionsAdapter()
        {
            try
            {
                s_HideTargetRef = AccessTools.FieldRefAccess<HideForGamepad, GameObject>("_toHide");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"[VRVanillaOptionsAdapter] Failed to bind HideForGamepad._toHide: {ex.Message}");
            }
        }

        private TabKind _kind;
        private ScrollRect? _scrollRect;
        private Transform? _content;
        private GameObject? _noteRowGo;
        private readonly List<GameObject> _hiddenVanillaObjects = new List<GameObject>(8);
        private bool _built;

        private static Type? ResolveGameOptionsType(string fullName)
        {
            return Type.GetType($"{fullName}, GameOptions") ?? AccessTools.TypeByName(fullName);
        }

        public static void EnsureAdapted(OptionsPanel? panel)
        {
            if (panel == null || panel.tabsContent == null)
                return;

            EnsureTabAdapted(panel, TabKind.Graphics);
            EnsureTabAdapted(panel, TabKind.General);
        }

        public static void RefreshIfPresent(OptionsPanel? panel)
        {
            if (panel == null || panel.tabsContent == null)
                return;

            for (int i = 0; i < panel.tabsContent.Count; i++)
            {
                GameObject? go = panel.tabsContent[i];
                if (go != null && go.TryGetComponent<VRVanillaOptionsAdapter>(out var adapter))
                {
                    adapter.Refresh();
                }
            }
        }

        private static void EnsureTabAdapted(OptionsPanel panel, TabKind kind)
        {
            GameObject? tabGo = FindTab(panel, kind);
            if (tabGo == null)
                return;

            if (tabGo.TryGetComponent<VRVanillaOptionsAdapter>(out var existing))
            {
                existing.Refresh();
                return;
            }

            var adapter = tabGo.AddComponent<VRVanillaOptionsAdapter>();
            adapter.Build(panel, kind);
        }

        private static GameObject? FindTab(OptionsPanel panel, TabKind kind)
        {
            for (int i = 0; i < panel.tabsContent.Count; i++)
            {
                GameObject? go = panel.tabsContent[i];
                if (go == null || go.GetComponent<ControlsPanel>() != null || go.name == "Scroll View VR")
                    continue;

                if (kind == TabKind.Graphics)
                {
                    if (go.GetComponentInChildren<DropDownFullScreenMode>(true) != null ||
                        go.GetComponentInChildren<DropDownQuality>(true) != null ||
                        (s_DropDownResolutionType != null && go.GetComponentInChildren(s_DropDownResolutionType, true) != null))
                    {
                        return go;
                    }
                }
                else if (kind == TabKind.General)
                {
                    if (go.GetComponentInChildren<SliderScreenShake>(true) != null ||
                        go.GetComponentInChildren<DropDownLanguage>(true) != null)
                    {
                        return go;
                    }
                }
            }

            return null;
        }

        private void OnEnable()
        {
            if (!_built)
                return;

            Refresh();
            VRUiOverlayPrimitives.ScheduleScrollReset(_scrollRect);
        }

        private void LateUpdate()
        {
            if (!_built)
                return;

            for (int i = 0; i < _hiddenVanillaObjects.Count; i++)
            {
                GameObject go = _hiddenVanillaObjects[i];
                if (go != null && go.activeSelf)
                {
                    go.SetActive(false);
                }
            }
        }

        private void Build(OptionsPanel panel, TabKind kind)
        {
            _kind = kind;
            _scrollRect = GetComponent<ScrollRect>();
            _content = VROptionsTab.FindContentTransform(transform);
            if (_content == null)
            {
                Plugin.Logger.LogWarning($"[VRVanillaOptionsAdapter] Could not find Viewport/Content in '{gameObject.name}' ({kind}).");
                return;
            }

            VROptionsTab.FindTemplates(
                panel,
                out _,
                out GameObject? headerTemplate,
                out _,
                out _,
                out _);

            VROptionsTab.EnsureScrollContentAutoSize(_content);

            if (kind == TabKind.Graphics)
            {
                BuildGraphicsTab(_content, headerTemplate);
            }
            else
            {
                BuildGeneralTab(_content, headerTemplate);
            }

            SuppressExternalActivators();
            SuppressHiddenObjects();

            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0)
            {
                VRGameContext.SetLayerRecursively(gameObject, uiLayer);
            }

            VRCanvasHandler.ApplyOverlayShaderToHierarchy(gameObject);

            if (_content is RectTransform contentRect)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
            }
            VRUiOverlayPrimitives.ScheduleScrollReset(_scrollRect);

            _built = true;
            Plugin.Logger.LogInfo(
                $"[VRVanillaOptionsAdapter] Adapted {kind} tab '{gameObject.name}' " +
                $"(hidden {_hiddenVanillaObjects.Count} flat-only row(s), note={_noteRowGo != null}).");
        }

        private void BuildGraphicsTab(Transform content, GameObject? headerTemplate)
        {
            int earliestDisplayIndex = int.MaxValue;

            // 1. Keep Window Mode & Resolution for desktop mirroring, detaching stale RefreshRate links.
            var fullScreenComps = content.GetComponentsInChildren<DropDownFullScreenMode>(true);
            for (int i = 0; i < fullScreenComps.Length; i++)
            {
                DropDownFullScreenMode comp = fullScreenComps[i];
                if (comp == null) continue;

                comp.refreshRateDropdown = null;
                TrackDisplayRowIndex(content, comp, ref earliestDisplayIndex);
            }

            if (s_DropDownResolutionType != null)
            {
                var resComps = content.GetComponentsInChildren(s_DropDownResolutionType, true);
                for (int i = 0; i < resComps.Length; i++)
                {
                    Component comp = resComps[i];
                    if (comp == null) continue;

                    s_ResolutionRefreshField?.SetValue(comp, null);
                    TrackDisplayRowIndex(content, comp, ref earliestDisplayIndex);
                }
            }

            // 2. Hide VR-irrelevant display settings (Refresh Rate, VSync, Target Framerate).
            HideRowsByType(content, s_DropDownRefreshRateType, ContainsKeptGraphicsControl, ref earliestDisplayIndex);

            if (s_ToggleVSyncType != null)
            {
                var vsyncComps = content.GetComponentsInChildren(s_ToggleVSyncType, true);
                for (int i = 0; i < vsyncComps.Length; i++)
                {
                    if (vsyncComps[i] != null)
                    {
                        s_VSyncFramerateField?.SetValue(vsyncComps[i], null);
                    }
                }
                HideRowsByType(content, s_ToggleVSyncType, ContainsKeptGraphicsControl, ref earliestDisplayIndex);
            }

            HideRowsByType(content, typeof(DropDownTargetFramerate), ContainsKeptGraphicsControl, ref earliestDisplayIndex);
            HideRowsByType(content, s_SliderTargetFramerateType, ContainsKeptGraphicsControl, ref earliestDisplayIndex);

            // 3. Insert mirror-only note right above Window Mode / Resolution.
            if (headerTemplate != null && earliestDisplayIndex != int.MaxValue)
            {
                _noteRowGo = CreateNoteRow(
                    headerTemplate,
                    content,
                    "VR_Gfx_MirrorNote",
                    GraphicsMirrorNoteText,
                    GraphicsNoteHeight,
                    earliestDisplayIndex);
            }
            else if (headerTemplate == null)
            {
                Plugin.Logger.LogWarning("[VRVanillaOptionsAdapter] Missing headerTemplate; skipping Graphics mirror note.");
            }
        }

        private void BuildGeneralTab(Transform content, GameObject? headerTemplate)
        {
            int insertIndex = int.MaxValue;
            HideRowsByType(content, typeof(SliderScreenShake), ContainsKeptGeneralControl, ref insertIndex);

            if (headerTemplate != null && insertIndex != int.MaxValue)
            {
                _noteRowGo = CreateNoteRow(
                    headerTemplate,
                    content,
                    "VR_Gen_ScreenShakeNote",
                    GeneralScreenShakeNoteText,
                    GeneralNoteHeight,
                    insertIndex);
            }
            else if (headerTemplate == null && _hiddenVanillaObjects.Count > 0)
            {
                Plugin.Logger.LogWarning("[VRVanillaOptionsAdapter] Missing headerTemplate; skipping General screen-shake note.");
            }
        }

        public void Refresh()
        {
            if (!_built)
                return;

            SuppressHiddenObjects();

            if (_noteRowGo != null && !_noteRowGo.activeSelf)
            {
                _noteRowGo.SetActive(true);
            }

            if (_content is RectTransform contentRect)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
            }
            VRUiOverlayPrimitives.ScheduleScrollReset(_scrollRect);

            VRCanvasHandler.ApplyOverlayShaderToHierarchy(gameObject);
        }

        private static GameObject CreateNoteRow(
            GameObject headerTemplate,
            Transform content,
            string rowName,
            string message,
            float height,
            int siblingIndex)
        {
            GameObject noteRow = VROptionsTab.CloneRow(headerTemplate, content, rowName, height);
            if (noteRow.TryGetComponent<ContentSizeFitter>(out var rowFitter))
            {
                rowFitter.enabled = false;
            }
            ApplyRowHeight(noteRow, height);

            int clampedIndex = Mathf.Clamp(siblingIndex, 0, Mathf.Max(0, content.childCount - 1));
            noteRow.transform.SetSiblingIndex(clampedIndex);

            TMP_Text? txt = noteRow.GetComponentInChildren<TMP_Text>(true);
            if (txt != null)
            {
                StretchLabelVertically(noteRow.transform, txt.rectTransform, paddingY: 8f);
                if (!Mathf.Approximately(txt.rectTransform.anchorMax.x, 1f) &&
                    txt.rectTransform.rect.width < 800f)
                {
                    txt.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 1050f);
                }

                txt.fontSize = Mathf.Max(20f, txt.fontSize * 0.68f);
                txt.color = new Color(0.72f, 0.88f, 0.98f, 0.95f);
                txt.alignment = TextAlignmentOptions.MidlineLeft;
                txt.textWrappingMode = TextWrappingModes.Normal;
                txt.overflowMode = TextOverflowModes.Overflow;
                txt.text = message;
            }

            return noteRow;
        }

        private void HideRowsByType(
            Transform content,
            Type? componentType,
            Func<GameObject, bool> containsKeptControl,
            ref int earliestSiblingIndex)
        {
            if (componentType == null)
                return;

            Component[] comps = content.GetComponentsInChildren(componentType, true);
            for (int i = 0; i < comps.Length; i++)
            {
                Component comp = comps[i];
                if (comp == null)
                    continue;

                GameObject? row = FindDirectChildRow(content, comp);
                if (row == null)
                    continue;

                int idx = row.transform.GetSiblingIndex();
                if (idx < earliestSiblingIndex)
                {
                    earliestSiblingIndex = idx;
                }

                if (containsKeptControl(row))
                {
                    Plugin.Logger.LogWarning(
                        $"[VRVanillaOptionsAdapter] Refusing to hide row '{row.name}' for '{componentType.Name}' because it shares a row with a kept setting.");
                    continue;
                }

                AddUniqueHiddenObject(row);
            }
        }

        private static void TrackDisplayRowIndex(Transform content, Component comp, ref int earliestIndex)
        {
            GameObject? row = FindDirectChildRow(content, comp);
            if (row == null)
                return;

            int idx = row.transform.GetSiblingIndex();
            if (idx < earliestIndex)
            {
                earliestIndex = idx;
            }
        }

        private static GameObject? FindDirectChildRow(Transform content, Component comp)
        {
            Transform? cur = comp.transform;
            while (cur != null && cur.parent != content)
            {
                cur = cur.parent;
            }
            return cur != null ? cur.gameObject : null;
        }

        private static bool ContainsKeptGraphicsControl(GameObject row)
        {
            return row.GetComponentInChildren<DropDownFullScreenMode>(true) != null ||
                   row.GetComponentInChildren<DropDownQuality>(true) != null ||
                   (s_DropDownResolutionType != null && row.GetComponentInChildren(s_DropDownResolutionType, true) != null) ||
                   (s_ToggleResidentDrawerType != null && row.GetComponentInChildren(s_ToggleResidentDrawerType, true) != null) ||
                   (s_ToggleGpuOcclusionType != null && row.GetComponentInChildren(s_ToggleGpuOcclusionType, true) != null) ||
                   (s_ToggleAdaptiveLodType != null && row.GetComponentInChildren(s_ToggleAdaptiveLodType, true) != null) ||
                   (s_ButtonApplyOptionsType != null && row.GetComponentInChildren(s_ButtonApplyOptionsType, true) != null);
        }

        private static bool ContainsKeptGeneralControl(GameObject row)
        {
            return row.GetComponentInChildren<DropDownLanguage>(true) != null ||
                   row.GetComponentInChildren<SliderBrightness>(true) != null ||
                   row.GetComponentInChildren<SliderAutoSave>(true) != null ||
                   row.GetComponentInChildren<TogglePlayerIdle>(true) != null ||
                   row.GetComponentInChildren<ToggleTerraTokenAlert>(true) != null;
        }

        private void AddUniqueHiddenObject(GameObject go)
        {
            if (!_hiddenVanillaObjects.Contains(go))
            {
                _hiddenVanillaObjects.Add(go);
            }
        }

        private void SuppressHiddenObjects()
        {
            for (int i = 0; i < _hiddenVanillaObjects.Count; i++)
            {
                GameObject go = _hiddenVanillaObjects[i];
                if (go != null && go.activeSelf)
                {
                    go.SetActive(false);
                }
            }
        }

        private void SuppressExternalActivators()
        {
            if (_hiddenVanillaObjects.Count == 0)
                return;

            Transform scanRoot = transform.root != null ? transform.root : transform;

            var hideScripts = scanRoot.GetComponentsInChildren<HideForGamepad>(true);
            for (int i = 0; i < hideScripts.Length; i++)
            {
                HideForGamepad? h = hideScripts[i];
                if (h == null)
                    continue;

                GameObject? target = s_HideTargetRef != null ? s_HideTargetRef(h) : null;
                if (target != null && IsInsideHiddenObject(target.transform))
                {
                    h.enabled = false;
                }
            }

            var forceScripts = scanRoot.GetComponentsInChildren<ForceEnableDisableGameObjects>(true);
            for (int i = 0; i < forceScripts.Length; i++)
            {
                ForceEnableDisableGameObjects? f = forceScripts[i];
                if (f == null || f.forceEnableGameObjects == null)
                    continue;

                for (int j = f.forceEnableGameObjects.Count - 1; j >= 0; j--)
                {
                    GameObject? target = f.forceEnableGameObjects[j];
                    if (target != null && IsInsideHiddenObject(target.transform))
                    {
                        f.forceEnableGameObjects.RemoveAt(j);
                    }
                }
            }
        }

        private bool IsInsideHiddenObject(Transform target)
        {
            for (int i = 0; i < _hiddenVanillaObjects.Count; i++)
            {
                GameObject hidden = _hiddenVanillaObjects[i];
                if (hidden != null && (target == hidden.transform || target.IsChildOf(hidden.transform)))
                {
                    return true;
                }
            }
            return false;
        }

        private static void ApplyRowHeight(GameObject row, float height)
        {
            VROptionsTab.EnsureRowLayout(row, height);
            if (row.TryGetComponent<LayoutElement>(out var le))
            {
                le.flexibleHeight = 0f;
            }
            if (row.transform is RectTransform rowRt)
            {
                rowRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            }
        }

        private static void StretchLabelVertically(Transform rowRoot, RectTransform labelRt, float paddingY)
        {
            Transform? cur = labelRt.parent;
            while (cur != null && cur != rowRoot)
            {
                if (cur is RectTransform parentRt)
                {
                    parentRt.anchorMin = new Vector2(parentRt.anchorMin.x, 0f);
                    parentRt.anchorMax = new Vector2(parentRt.anchorMax.x, 1f);
                    parentRt.offsetMin = new Vector2(parentRt.offsetMin.x, 0f);
                    parentRt.offsetMax = new Vector2(parentRt.offsetMax.x, 0f);
                }
                cur = cur.parent;
            }

            labelRt.anchorMin = new Vector2(labelRt.anchorMin.x, 0f);
            labelRt.anchorMax = new Vector2(labelRt.anchorMax.x, 1f);
            labelRt.offsetMin = new Vector2(labelRt.offsetMin.x, paddingY);
            labelRt.offsetMax = new Vector2(labelRt.offsetMax.x, -paddingY);
        }
    }
}
