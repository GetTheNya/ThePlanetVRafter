using System.Collections.Generic;
using HarmonyLib;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ThePlanetVRafter.Core;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Replaces the vanilla Options -> Controls tab (both default KBM/gamepad settings and
    /// rebindable keyboard rows) with a clean, categorized, read-only VR controller bindings reference.
    /// </summary>
    public class VRControlsTabAdapter : MonoBehaviour
    {
        private sealed class BindingRowBinding
        {
            public readonly VRControlCategoryId CategoryId;
            public readonly int EntryIndex;
            public readonly GameObject RowGo;
            public readonly TMP_Text? ActionText;
            public readonly TMP_Text? BadgeText;

            public BindingRowBinding(
                VRControlCategoryId categoryId,
                int entryIndex,
                GameObject rowGo,
                TMP_Text? actionText,
                TMP_Text? badgeText)
            {
                CategoryId = categoryId;
                EntryIndex = entryIndex;
                RowGo = rowGo;
                ActionText = actionText;
                BadgeText = badgeText;
            }
        }

        private static readonly AccessTools.FieldRef<HideForGamepad, GameObject>? s_HideTargetRef;

        static VRControlsTabAdapter()
        {
            try
            {
                s_HideTargetRef = AccessTools.FieldRefAccess<HideForGamepad, GameObject>("_toHide");
            }
            catch (System.Exception ex)
            {
                Plugin.Logger.LogWarning($"[VRControlsTabAdapter] Failed to bind HideForGamepad._toHide: {ex.Message}");
            }
        }

        private ScrollRect? _scrollRect;
        private Transform? _content;
        private TMP_Text? _noteText;
        private readonly List<BindingRowBinding> _rows = new List<BindingRowBinding>(48);
        private readonly List<GameObject> _hiddenVanillaObjects = new List<GameObject>(16);
        private bool _built;

        private const float RowHeightCompact = 100f;
        private const float RowHeightWithNotes = 124f;
        private const float RowHeightWithLongNotes = 160f;
        private const float BadgeWidth = 490f;
        private const float BadgeHeight = 76f;

        public static void EnsureAdapted(OptionsPanel? panel)
        {
            if (panel == null || panel.tabsContent == null)
                return;

            GameObject? controlsTabGo = FindControlsTab(panel);
            if (controlsTabGo == null)
                return;

            if (controlsTabGo.TryGetComponent<VRControlsTabAdapter>(out var existing))
            {
                existing.Refresh();
                return;
            }

            var adapter = controlsTabGo.AddComponent<VRControlsTabAdapter>();
            adapter.Build(panel);
        }

        public static void RefreshIfPresent(OptionsPanel? panel)
        {
            if (panel == null || panel.tabsContent == null)
                return;

            GameObject? controlsTabGo = FindControlsTab(panel);
            if (controlsTabGo != null && controlsTabGo.TryGetComponent<VRControlsTabAdapter>(out var existing))
            {
                existing.Refresh();
            }
        }

        private static GameObject? FindControlsTab(OptionsPanel panel)
        {
            for (int i = 0; i < panel.tabsContent.Count; i++)
            {
                var go = panel.tabsContent[i];
                if (go != null && go.GetComponent<ControlsPanel>() != null)
                    return go;
            }
            return null;
        }

        private void OnEnable()
        {
            if (!_built)
                return;

            SuppressVanillaControls();
            Refresh();
            if (_content is RectTransform contentRect)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
            }
            if (_scrollRect != null)
            {
                VRUiOverlayPrimitives.ScheduleScrollReset(_scrollRect);
            }
            VRCanvasHandler.ApplyOverlayShaderToHierarchy(gameObject);
        }

        private void LateUpdate()
        {
            if (!_built)
                return;

            // Zero-GC guard: if any external vanilla component reactivates a hidden row, turn it back off immediately
            for (int i = 0; i < _hiddenVanillaObjects.Count; i++)
            {
                GameObject go = _hiddenVanillaObjects[i];
                if (go != null && go.activeSelf)
                {
                    go.SetActive(false);
                }
            }
        }

        private void OnDestroy()
        {
            VRInputMarkup.OnPresentationChanged -= Refresh;
        }

        private void Build(OptionsPanel panel)
        {
            _scrollRect = GetComponent<ScrollRect>();
            _content = VROptionsTab.FindContentTransform(transform);
            if (_content == null)
            {
                Plugin.Logger.LogWarning("[VRControlsTabAdapter] Could not find Viewport/Content in Scroll View Controls.");
                return;
            }

            // 1 & 2. Disable parent/child HideForGamepad & ForceEnableDisableGameObjects targeting Controls tab,
            // and hide EVERY existing vanilla child row/container (including Disable Gamepad, Sensitivity, KeysGrid, etc.)
            CollectAndSuppressVanillaObjects();

            if (TryGetComponent<ControlsPanel>(out var cp) && cp.RebindingOverlay != null)
            {
                cp.RebindingOverlay.SetActive(false);
            }

            // 3. Acquire clean native templates from the other OptionsPanel tabs
            VROptionsTab.FindTemplates(
                panel,
                out _,
                out GameObject? headerTemplate,
                out GameObject? toggleTemplate,
                out GameObject? sliderTemplate,
                out GameObject? dropdownTemplate);

            GameObject? rowTemplate = dropdownTemplate ?? sliderTemplate ?? toggleTemplate;
            GameObject? buttonTemplate = panel.tabsButtons != null && panel.tabsButtons.Count > 0
                ? panel.tabsButtons[0]
                : null;

            if (rowTemplate == null || buttonTemplate == null)
            {
                Plugin.Logger.LogWarning("[VRControlsTabAdapter] Missing native UI row/button templates.");
                return;
            }

            VROptionsTab.EnsureScrollContentAutoSize(_content);
            if (_content.TryGetComponent<VerticalLayoutGroup>(out var vlg))
            {
                vlg.childControlHeight = true;
                vlg.childForceExpandHeight = false;
                if (vlg.spacing < 12f)
                {
                    vlg.spacing = 12f;
                }
            }

            // 4. Add top note banner
            if (headerTemplate != null)
            {
                var noteRow = VROptionsTab.CloneRow(headerTemplate, _content, "VR_Ctrl_TopNote", 220f);
                ApplyRowHeight(noteRow, 220f);
                _noteText = noteRow.GetComponentInChildren<TMP_Text>(true);
                if (_noteText != null)
                {
                    StretchLabelVertically(noteRow.transform, _noteText.rectTransform, paddingY: 8f);
                    if (!Mathf.Approximately(_noteText.rectTransform.anchorMax.x, 1f) &&
                        _noteText.rectTransform.rect.width < 800f)
                    {
                        _noteText.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 1050f);
                    }
                    _noteText.fontSize = Mathf.Max(22f, _noteText.fontSize * 0.72f);
                    _noteText.lineSpacing = 12f;
                    _noteText.color = new Color(0.72f, 0.88f, 0.98f, 0.95f);
                    _noteText.alignment = TextAlignmentOptions.MidlineLeft;
                    _noteText.richText = true;
                    _noteText.textWrappingMode = TextWrappingModes.Normal;
                    _noteText.overflowMode = TextOverflowModes.Overflow;
                    _noteText.text = VRControlBindingsRegistry.GetControlsNoteText();
                }
            }

            // 5. Populate read-only VR binding categories
            var categories = VRControlBindingsRegistry.BuildAllCategories();
            _rows.Clear();

            for (int c = 0; c < categories.Count; c++)
            {
                var cat = categories[c];
                if (headerTemplate != null)
                {
                    var hdrRow = VROptionsTab.CloneRow(headerTemplate, _content, "VR_Ctrl_Header_" + cat.Id);
                    ApplyRowHeight(hdrRow, 84f);
                    var hdrTxt = hdrRow.GetComponentInChildren<TMP_Text>(true);
                    if (hdrTxt != null)
                    {
                        hdrTxt.text = cat.Title;
                    }
                }

                for (int e = 0; e < cat.Entries.Count; e++)
                {
                    AddReadOnlyBindingRow(_content, rowTemplate, buttonTemplate, cat.Id, e, cat.Entries[e]);
                }
            }

            // 6. Layer, overlay shader, and layout rebuild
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
            VRInputMarkup.OnPresentationChanged -= Refresh;
            VRInputMarkup.OnPresentationChanged += Refresh;
            SuppressVanillaControls();
            Plugin.Logger.LogInfo($"[VRControlsTabAdapter] Replaced Controls tab in '{panel.gameObject.name}' with {_rows.Count} read-only VR bindings across {categories.Count} categories (suppressed {_hiddenVanillaObjects.Count} vanilla objects).");
        }

        private void CollectAndSuppressVanillaObjects()
        {
            _hiddenVanillaObjects.Clear();

            if (_content != null)
            {
                for (int i = 0; i < _content.childCount; i++)
                {
                    GameObject child = _content.GetChild(i).gameObject;
                    if (child != null && !child.name.StartsWith("VR_Ctrl_", System.StringComparison.Ordinal))
                    {
                        AddUniqueHiddenObject(child);
                    }
                }
            }

            // Also catch any vanilla controls placed directly under Scroll View Controls outside Viewport/Content
            for (int i = 0; i < transform.childCount; i++)
            {
                GameObject child = transform.GetChild(i).gameObject;
                if (child == null)
                    continue;

                if (child.name == "Viewport" ||
                    child.name.StartsWith("Scrollbar", System.StringComparison.OrdinalIgnoreCase) ||
                    child.name.StartsWith("VR_Ctrl_", System.StringComparison.Ordinal))
                {
                    continue;
                }

                AddUniqueHiddenObject(child);
            }

            // Scan entire UI root so HideForGamepad components sitting on Game Options Panel / UiWindowOptions
            // targeting rows inside Scroll View Controls are disabled alongside child HideForGamepad scripts.
            Transform scanRoot = transform.root != null ? transform.root : transform;
            var hideScripts = scanRoot.GetComponentsInChildren<HideForGamepad>(true);
            for (int i = 0; i < hideScripts.Length; i++)
            {
                HideForGamepad? h = hideScripts[i];
                if (h == null)
                    continue;

                GameObject? target = s_HideTargetRef != null ? s_HideTargetRef(h) : null;
                bool targetsControlsTab = h.transform.IsChildOf(transform) ||
                                          (target != null && target.transform.IsChildOf(transform));
                if (!targetsControlsTab)
                    continue;

                h.enabled = false;
                if (target != null &&
                    target != gameObject &&
                    (_content == null || target != _content.gameObject) &&
                    target.name != "Viewport" &&
                    !target.name.StartsWith("VR_Ctrl_", System.StringComparison.Ordinal))
                {
                    AddUniqueHiddenObject(target);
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
                    if (target == null || target == gameObject || (_content != null && target == _content.gameObject))
                        continue;

                    if (target.transform.IsChildOf(transform) &&
                        target.name != "Viewport" &&
                        !target.name.StartsWith("Scrollbar", System.StringComparison.OrdinalIgnoreCase) &&
                        !target.name.StartsWith("VR_Ctrl_", System.StringComparison.Ordinal))
                    {
                        f.forceEnableGameObjects.RemoveAt(j);
                        AddUniqueHiddenObject(target);
                    }
                }
            }

            SuppressVanillaControls();
        }

        private void AddUniqueHiddenObject(GameObject go)
        {
            if (!_hiddenVanillaObjects.Contains(go))
            {
                _hiddenVanillaObjects.Add(go);
            }
        }

        private void SuppressVanillaControls()
        {
            if (_content != null)
            {
                for (int i = 0; i < _content.childCount; i++)
                {
                    GameObject child = _content.GetChild(i).gameObject;
                    if (child != null && !child.name.StartsWith("VR_Ctrl_", System.StringComparison.Ordinal))
                    {
                        if (child.activeSelf) child.SetActive(false);
                        AddUniqueHiddenObject(child);
                    }
                }
            }

            for (int i = 0; i < _hiddenVanillaObjects.Count; i++)
            {
                GameObject go = _hiddenVanillaObjects[i];
                if (go != null && go.activeSelf)
                {
                    go.SetActive(false);
                }
            }
        }

        private static float ComputeRowHeight(VRBindingEntry entry)
        {
            if (string.IsNullOrEmpty(entry.Notes))
                return entry.ActionLabel.Length > 36 ? 104f : RowHeightCompact;

            if (entry.Notes.Length > 48 || entry.ActionLabel.Length > 34)
                return RowHeightWithLongNotes;

            return RowHeightWithNotes;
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

        private void AddReadOnlyBindingRow(
            Transform content,
            GameObject rowTemplate,
            GameObject buttonTemplate,
            VRControlCategoryId categoryId,
            int entryIndex,
            VRBindingEntry entry)
        {
            float height = ComputeRowHeight(entry);

            var row = VROptionsTab.CloneRow(rowTemplate, content, $"VR_Ctrl_Row_{categoryId}_{entryIndex}", height);
            ApplyRowHeight(row, height);

            Selectable? oldControl = row.GetComponentInChildren<TMP_Dropdown>(true) as Selectable
                                  ?? row.GetComponentInChildren<Toggle>(true) as Selectable
                                  ?? row.GetComponentInChildren<Slider>(true) as Selectable;

            TMP_Text? actionLabel = VROptionsTab.FindRowLabel(row, oldControl != null ? oldControl.transform : null);
            if (actionLabel != null)
            {
                StretchLabelVertically(row.transform, actionLabel.rectTransform, paddingY: 8f);
                actionLabel.alignment = TextAlignmentOptions.MidlineLeft;
                actionLabel.lineSpacing = 10f;
                actionLabel.richText = true;
                actionLabel.textWrappingMode = TextWrappingModes.Normal;
                actionLabel.overflowMode = TextOverflowModes.Overflow;
                actionLabel.text = FormatActionWithNotes(entry);
            }

            Transform badgeParent = oldControl != null && oldControl.transform.parent != null
                ? oldControl.transform.parent
                : row.transform;

            var badgeGo = Instantiate(buttonTemplate, badgeParent, false);
            badgeGo.name = "VR_ReadOnlyKeyBadge";
            VROptionsTab.StripVanillaScripts(badgeGo);

            // Strip Selectable / EventHoverIncrease so read-only badges are non-interactive and stay bright
            var selectables = badgeGo.GetComponentsInChildren<Selectable>(true);
            for (int i = selectables.Length - 1; i >= 0; i--)
            {
                if (selectables[i] != null) DestroyImmediate(selectables[i]);
            }
            var hovers = badgeGo.GetComponentsInChildren<EventHoverIncrease>(true);
            for (int i = hovers.Length - 1; i >= 0; i--)
            {
                if (hovers[i] != null) DestroyImmediate(hovers[i]);
            }

            var graphics = badgeGo.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                if (graphics[i] != null) graphics[i].raycastTarget = false;
            }

            badgeGo.SetActive(true);

            if (oldControl != null &&
                oldControl.transform is RectTransform oldRect &&
                badgeGo.transform is RectTransform badgeRect)
            {
                badgeRect.SetSiblingIndex(oldControl.transform.GetSiblingIndex());
                badgeRect.anchorMin = new Vector2(oldRect.anchorMin.x, 0.5f);
                badgeRect.anchorMax = new Vector2(oldRect.anchorMax.x, 0.5f);
                badgeRect.pivot = new Vector2(oldRect.pivot.x, 0.5f);
                badgeRect.anchoredPosition = new Vector2(oldRect.anchoredPosition.x, 0f);

                bool stretchedX = !Mathf.Approximately(oldRect.anchorMin.x, oldRect.anchorMax.x);
                float width = stretchedX ? oldRect.sizeDelta.x : BadgeWidth;
                badgeRect.sizeDelta = new Vector2(width, BadgeHeight);

                if (!badgeGo.TryGetComponent<LayoutElement>(out var badgeLe))
                {
                    badgeLe = badgeGo.AddComponent<LayoutElement>();
                }
                badgeLe.minHeight = BadgeHeight;
                badgeLe.preferredHeight = BadgeHeight;
                badgeLe.flexibleHeight = 0f;

                if (actionLabel != null && actionLabel.rectTransform != null)
                {
                    RectTransform lblRt = actionLabel.rectTransform;
                    if (Mathf.Approximately(lblRt.anchorMax.x, 1f))
                    {
                        Vector2 offMax = lblRt.offsetMax;
                        lblRt.offsetMax = new Vector2(Mathf.Min(offMax.x, -(width + 64f)), offMax.y);
                    }
                    else if (lblRt.rect.width < 560f)
                    {
                        lblRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 640f);
                    }
                }

                DestroyImmediate(oldControl.gameObject);
            }

            if (VRControlIconAtlas.IsAvailable)
            {
                Image[] badgeImages = badgeGo.GetComponentsInChildren<Image>(true);
                for (int i = 0; i < badgeImages.Length; i++)
                {
                    badgeImages[i].enabled = false;
                }
            }
            else if (badgeGo.TryGetComponent<Image>(out var bgImg))
            {
                bgImg.color = new Color(0.11f, 0.22f, 0.34f, 0.90f);
            }

            TMP_Text? badgeTxt = badgeGo.GetComponentInChildren<TMP_Text>(true);
            if (badgeTxt != null)
            {
                VRUiOverlayPrimitives.StretchFill(badgeTxt.rectTransform, 6f, 0f, 6f, 0f);
                badgeTxt.margin = Vector4.zero;
                badgeTxt.color = new Color(0.86f, 0.96f, 1.00f, 1.0f);
                badgeTxt.richText = true;
                badgeTxt.enableAutoSizing = true;
                badgeTxt.fontSizeMin = 18f;
                badgeTxt.fontSizeMax = 36f;
                badgeTxt.textWrappingMode = TextWrappingModes.NoWrap;
                badgeTxt.overflowMode = TextOverflowModes.Overflow;
                badgeTxt.alignment = TextAlignmentOptions.Center;
                badgeTxt.text = entry.FormatBadge();
            }

            _rows.Add(new BindingRowBinding(categoryId, entryIndex, row, actionLabel, badgeTxt));
        }

        public void Refresh()
        {
            if (!_built)
                return;

            SuppressVanillaControls();

            if (_noteText != null)
            {
                _noteText.text = VRControlBindingsRegistry.GetControlsNoteText();
            }

            var categories = VRControlBindingsRegistry.BuildAllCategories();
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                VRControlCategory? cat = null;
                for (int c = 0; c < categories.Count; c++)
                {
                    if (categories[c].Id == row.CategoryId)
                    {
                        cat = categories[c];
                        break;
                    }
                }

                if (cat == null || row.EntryIndex < 0 || row.EntryIndex >= cat.Entries.Count)
                    continue;

                VRBindingEntry entry = cat.Entries[row.EntryIndex];
                if (row.RowGo != null)
                {
                    ApplyRowHeight(row.RowGo, ComputeRowHeight(entry));
                }
                if (row.ActionText != null)
                {
                    row.ActionText.text = FormatActionWithNotes(entry);
                }
                if (row.BadgeText != null)
                {
                    row.BadgeText.text = entry.FormatBadge();
                }
            }

            if (_content is RectTransform contentRect)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
            }
            VRUiOverlayPrimitives.ScheduleScrollReset(_scrollRect);
        }

        private static string FormatActionWithNotes(VRBindingEntry entry)
        {
            if (string.IsNullOrEmpty(entry.Notes))
                return entry.ActionLabel;

            return $"{entry.ActionLabel}\n<size=64%><color=#94BDD6>{entry.Notes}</color></size>";
        }
    }
}
