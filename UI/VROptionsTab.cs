using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BepInEx.Configuration;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Injects a native "VR" settings tab into SpaceCraft.OptionsPanel by cloning the game's
    /// own tab button, ScrollView, section headers, toggles, sliders, and dropdowns.
    /// Driven by VRConfig entries tagged with VRUiOption (SSOT).
    /// </summary>
    public class VROptionsTab : MonoBehaviour
    {
        private sealed class OptionDescriptor
        {
            public readonly ConfigEntryBase Entry;
            public readonly VRUiOption Meta;

            public OptionDescriptor(ConfigEntryBase entry, VRUiOption meta)
            {
                Entry = entry;
                Meta = meta;
            }
        }

        private OptionsPanel? _panel;
        private GameObject? _vrButtonGo;
        private GameObject? _vrScrollViewGo;
        private ScrollRect? _vrScrollRect;
        private int _vrTabIndex = -1;

        private readonly List<Action> _syncCallbacks = new List<Action>(24);
        private bool _hasUnsavedSliderChanges;
        private float _nextSaveTime;
        private TMP_Text? _updateStatusLabel;
        private TMP_Text? _updateBtnLabel;
        private TMP_Text? _githubBtnLabel;
        private TMP_Text? _resetCalibrationBtnLabel;
        private TMP_Text? _wristWatchMenuNoteText;
        private float _resetCalibrationConfirmUntil;

        private const float SliderSaveDebounceSeconds = 0.4f;
        private const float ResetCalibrationConfirmSeconds = 6f;
        private const float RowHeight = 96f;
#if DEBUG
        private const string BuildFlavorTag = " [DEBUG]";
#else
        private const string BuildFlavorTag = "";
#endif

        public static void EnsureInjected(OptionsPanel? panel)
        {
            if (panel == null)
                return;

            if (panel.TryGetComponent<VROptionsTab>(out var existing))
            {
                existing.SyncAllControlsFromConfig();
                return;
            }

            var tab = panel.gameObject.AddComponent<VROptionsTab>();
            tab.Build(panel);
        }

        private void Update()
        {
            if (_hasUnsavedSliderChanges && Time.unscaledTime >= _nextSaveTime)
            {
                FlushConfigSave();
            }

            if (_resetCalibrationConfirmUntil > 0f && Time.unscaledTime >= _resetCalibrationConfirmUntil)
            {
                CancelResetCalibrationConfirm();
            }
        }

        private void OnEnable()
        {
            VRUpdateChecker.OnStatusChanged += RefreshUpdateRow;
            VRInputMarkup.OnPresentationChanged += SyncAllControlsFromConfig;
            SyncAllControlsFromConfig();
            RefreshUpdateRow();
            if (_vrScrollRect != null && _vrScrollRect.gameObject.activeInHierarchy)
            {
                VRUiOverlayPrimitives.ScheduleScrollReset(_vrScrollRect);
            }
        }

        private void OnDisable()
        {
            VRUpdateChecker.OnStatusChanged -= RefreshUpdateRow;
            VRInputMarkup.OnPresentationChanged -= SyncAllControlsFromConfig;
            FlushConfigSave();
        }

        private void FlushConfigSave()
        {
            if (!_hasUnsavedSliderChanges)
                return;

            _hasUnsavedSliderChanges = false;
            try
            {
                VRConfig.File?.Save();
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"[VROptionsTab] Failed saving config: {ex.Message}");
            }
        }

        private void SyncAllControlsFromConfig()
        {
            for (int i = 0; i < _syncCallbacks.Count; i++)
            {
                _syncCallbacks[i].Invoke();
            }

            if (_wristWatchMenuNoteText != null)
            {
                _wristWatchMenuNoteText.text = VRControlBindingsRegistry.GetWristWatchMenuOptionsNote();
            }
        }

        private void Build(OptionsPanel panel)
        {
            _panel = panel;

            if (panel.tabsButtons == null || panel.tabsContent == null ||
                panel.tabsButtons.Count == 0 || panel.tabsContent.Count == 0)
            {
                Plugin.Logger.LogWarning("[VROptionsTab] OptionsPanel has empty tabsButtons/tabsContent; skipping VR tab injection.");
                return;
            }

            if (VRConfig.File == null)
            {
                Plugin.Logger.LogWarning("[VROptionsTab] VRConfig.File is null; skipping VR tab injection.");
                return;
            }

            // 1. Locate reusable native templates across existing tabs
            FindTemplates(
                panel,
                out GameObject? scrollTemplate,
                out GameObject? headerTemplate,
                out GameObject? toggleTemplate,
                out GameObject? sliderTemplate,
                out GameObject? dropdownTemplate);

            GameObject? buttonTemplate = panel.tabsButtons[panel.tabsButtons.Count - 1];

            if (scrollTemplate == null || buttonTemplate == null)
            {
                Plugin.Logger.LogWarning("[VROptionsTab] Missing tab button or scroll view template in OptionsPanel.");
                return;
            }

            _vrTabIndex = panel.tabsContent.Count;

            // 2. Clone and register the "VR" tab button in the top bar
            _vrButtonGo = CreateTabButton(buttonTemplate, panel, _vrTabIndex);
            if (_vrButtonGo == null)
                return;

            // 3. Clone ScrollView for VR content
            _vrScrollViewGo = Instantiate(scrollTemplate, scrollTemplate.transform.parent, false);
            _vrScrollViewGo.name = "Scroll View VR";
            _vrScrollViewGo.SetActive(false);

            Transform? content = FindContentTransform(_vrScrollViewGo.transform);
            if (content == null)
            {
                Plugin.Logger.LogWarning("[VROptionsTab] Could not find Viewport/Content in cloned ScrollView.");
                Destroy(_vrScrollViewGo);
                Destroy(_vrButtonGo);
                return;
            }

            ClearChildrenImmediate(content);
            EnsureScrollContentAutoSize(content);

            _vrScrollRect = _vrScrollViewGo.GetComponent<ScrollRect>();

            // 4. Populate VR options from VRConfig SSOT tags
            AddActionButtonRow(
                content,
                dropdownTemplate ?? sliderTemplate ?? toggleTemplate,
                buttonTemplate,
                "VR Quick Setup Wizard",
                "Launch",
                () => VRSetupWizard.Open(isFirstRun: false, onClosed: SyncAllControlsFromConfig));

            AddResetCalibrationRow(content, dropdownTemplate ?? sliderTemplate ?? toggleTemplate, buttonTemplate);

            var options = CollectTaggedOptions();
            string? currentCategory = null;
            bool recenterAdded = false;

            for (int i = 0; i < options.Count; i++)
            {
                var opt = options[i];
                if (!string.Equals(currentCategory, opt.Meta.Category, StringComparison.Ordinal))
                {
                    currentCategory = opt.Meta.Category;
                    AddSectionHeader(content, headerTemplate, currentCategory);

                    if (!recenterAdded && string.Equals(currentCategory, "VR UI & View", StringComparison.Ordinal))
                    {
                        AddActionButtonRow(
                            content,
                            dropdownTemplate ?? sliderTemplate ?? toggleTemplate,
                            buttonTemplate,
                            "Recenter View",
                            "Recenter",
                            () => VRCameraController.ScheduleRecenter(alignYaw: true, recenterUi: true, delayFrames: 1));
                        recenterAdded = true;
                    }
                }

                Type settingType = opt.Entry.SettingType;
                if (settingType == typeof(bool))
                {
                    AddToggleRow(content, toggleTemplate, opt);
                }
                else if (settingType.IsEnum)
                {
                    AddEnumDropdownRow(content, dropdownTemplate, opt);
                }
                else if (settingType == typeof(float))
                {
                    AddFloatSliderRow(content, sliderTemplate, opt);
                }

                if (opt.Entry == VRConfig.PlayerHeight)
                {
                    AddActionButtonRow(
                        content,
                        dropdownTemplate ?? sliderTemplate ?? toggleTemplate,
                        buttonTemplate,
                        "Calibrate Height",
                        "Calibrate",
                        () =>
                        {
                            VRCameraController.CalibratePlayerHeight(out _, out _);
                            SyncAllControlsFromConfig();
                        });
                }
                else if (opt.Entry == VRConfig.WristHudGlanceOnly)
                {
                    AddWristWatchMenuNote(content, headerTemplate);
                }
            }

            // 4.5. Version, Manual Update Check & GitHub link
            AddUpdateRows(content, dropdownTemplate ?? sliderTemplate ?? toggleTemplate, buttonTemplate);

            // 5. Footer note pointing power users to the .cfg file
            AddConfigFooterNote(content, headerTemplate);

            // 6. Register with OptionsPanel
            panel.tabsButtons.Add(_vrButtonGo);
            panel.tabsContent.Add(_vrScrollViewGo);

            if (_vrButtonGo.TryGetComponent<Selectable>(out var sel))
            {
                sel.interactable = true;
            }

            // 7. Apply VR UI layer & overlay shaders
            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0)
            {
                VRGameContext.SetLayerRecursively(_vrButtonGo, uiLayer);
                VRGameContext.SetLayerRecursively(_vrScrollViewGo, uiLayer);
            }

            VRCanvasHandler.ApplyOverlayShaderToHierarchy(_vrButtonGo);
            VRCanvasHandler.ApplyOverlayShaderToHierarchy(_vrScrollViewGo);

            if (content is RectTransform contentRect)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
            }

            Plugin.Logger.LogInfo($"[VROptionsTab] Injected native 'VR' tab into '{panel.gameObject.name}' ({options.Count} live options).");
        }

        private GameObject? CreateTabButton(GameObject template, OptionsPanel panel, int tabIndex)
        {
            Transform parent = template.transform.parent;
            if (parent is RectTransform barRect && barRect.sizeDelta.x < 2360f)
            {
                barRect.sizeDelta = new Vector2(2360f, barRect.sizeDelta.y);
            }

            var btnGo = Instantiate(template, parent, false);
            btnGo.name = "ButtonVR";
            btnGo.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
            btnGo.SetActive(true);

            StripVanillaScripts(btnGo);

            var label = btnGo.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = "VR";
            }

            if (btnGo.TryGetComponent<Button>(out var btn))
            {
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(() =>
                {
                    panel.OnClickTab(tabIndex);
                    SyncAllControlsFromConfig();
                    if (_vrScrollRect != null)
                    {
                        VRUiOverlayPrimitives.ScheduleScrollReset(_vrScrollRect);
                    }
                    if (_vrScrollViewGo != null)
                    {
                        VRCanvasHandler.ApplyOverlayShaderToHierarchy(_vrScrollViewGo);
                    }
                });
            }

            return btnGo;
        }

        private static List<OptionDescriptor> CollectTaggedOptions()
        {
            var result = new List<OptionDescriptor>(24);
            if (VRConfig.File == null)
                return result;

            foreach (var kvp in VRConfig.File)
            {
                ConfigEntryBase entry = kvp.Value;
                object[]? tags = entry.Description?.Tags;
                if (tags == null)
                    continue;

                for (int i = 0; i < tags.Length; i++)
                {
                    if (tags[i] is VRUiOption meta)
                    {
                        result.Add(new OptionDescriptor(entry, meta));
                        break;
                    }
                }
            }

            result.Sort((a, b) => a.Meta.Order.CompareTo(b.Meta.Order));
            return result;
        }

        private void AddSectionHeader(Transform content, GameObject? headerTemplate, string title)
        {
            if (headerTemplate == null)
                return;

            var row = CloneRow(headerTemplate, content, "VR_Header_" + title);

            var txt = row.GetComponentInChildren<TMP_Text>(true);
            if (txt != null)
            {
                txt.text = title;
            }
        }

        private void AddToggleRow(Transform content, GameObject? toggleTemplate, OptionDescriptor opt)
        {
            if (toggleTemplate == null)
                return;

            var row = CloneRow(toggleTemplate, content, "VR_Toggle_" + opt.Entry.Definition.Key);

            var toggle = row.GetComponentInChildren<Toggle>(true);
            if (toggle == null)
                return;

            var label = FindRowLabel(row, toggle.transform);
            if (label != null)
            {
                label.text = opt.Meta.Label;
            }

            toggle.onValueChanged = new Toggle.ToggleEvent();
            toggle.SetIsOnWithoutNotify(opt.Entry.BoxedValue is bool b && b);
            toggle.onValueChanged.AddListener(val =>
            {
                opt.Entry.BoxedValue = val;
                NotifyLiveEffects(opt.Entry);
            });

            _syncCallbacks.Add(() =>
            {
                if (toggle != null && opt.Entry.BoxedValue is bool current)
                {
                    toggle.SetIsOnWithoutNotify(current);
                }
            });
        }

        private void AddFloatSliderRow(Transform content, GameObject? sliderTemplate, OptionDescriptor opt)
        {
            if (sliderTemplate == null)
                return;

            var row = CloneRow(sliderTemplate, content, "VR_Slider_" + opt.Entry.Definition.Key);

            var slider = row.GetComponentInChildren<Slider>(true);
            if (slider == null)
                return;

            float min = 0f;
            float max = 1f;
            if (opt.Entry.Description?.AcceptableValues is AcceptableValueRange<float> range)
            {
                min = range.MinValue;
                max = range.MaxValue;
            }

            float step = opt.Meta.Step;

            var binding = slider.gameObject.AddComponent<VRSliderBinding>();
            binding.Step = step;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };

            var label = FindRowLabel(row, slider.transform);
            var valueText = FindControlValueText(row, label);

            if (valueText != null)
            {
                valueText.overflowMode = TextOverflowModes.Overflow;
                valueText.enableAutoSizing = true;
                valueText.fontSizeMin = 16f;
                valueText.fontSizeMax = Mathf.Max(16f, valueText.fontSize);
            }

            void UpdateDisplay(float v)
            {
                string formatted = string.Format(CultureInfo.InvariantCulture, opt.Meta.Format, v * opt.Meta.DisplayMultiplier);
                if (valueText != null)
                {
                    if (label != null) label.text = opt.Meta.Label;
                    valueText.text = formatted;
                }
                else if (label != null)
                {
                    label.text = $"{opt.Meta.Label}: {formatted}";
                }
            }

            slider.onValueChanged = new Slider.SliderEvent();
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = step >= 1f && Mathf.Approximately(step, Mathf.Round(step));

            float initial = opt.Entry.BoxedValue is float f ? Mathf.Clamp(f, min, max) : min;
            slider.SetValueWithoutNotify(initial);
            UpdateDisplay(initial);

            slider.onValueChanged.AddListener(rawVal =>
            {
                float snapped = step > 0f
                    ? Mathf.Clamp(Mathf.Round(rawVal / step) * step, min, max)
                    : Mathf.Clamp(rawVal, min, max);
                snapped = (float)Math.Round(snapped, 5);

                if (!Mathf.Approximately(snapped, rawVal))
                {
                    slider.SetValueWithoutNotify(snapped);
                }

                if (opt.Entry.BoxedValue is float prev && Mathf.Approximately(snapped, prev))
                    return;

                SetEntryWithoutImmediateDiskWrite(opt.Entry, snapped);
                UpdateDisplay(snapped);
                NotifyLiveEffects(opt.Entry);
            });

            _syncCallbacks.Add(() =>
            {
                if (slider != null && opt.Entry.BoxedValue is float current)
                {
                    float clamped = Mathf.Clamp(current, min, max);
                    slider.SetValueWithoutNotify(clamped);
                    UpdateDisplay(clamped);
                }
            });
        }

        private void AddEnumDropdownRow(Transform content, GameObject? dropdownTemplate, OptionDescriptor opt)
        {
            if (dropdownTemplate == null)
                return;

            var row = CloneRow(dropdownTemplate, content, "VR_Dropdown_" + opt.Entry.Definition.Key);

            var dropdown = row.GetComponentInChildren<TMP_Dropdown>(true);
            if (dropdown == null)
                return;

            var label = FindRowLabel(row, dropdown.transform);
            if (label != null)
            {
                label.text = opt.Meta.Label;
            }

            Array enumValues = Enum.GetValues(opt.Entry.SettingType);
            var names = new List<string>(enumValues.Length);
            for (int i = 0; i < enumValues.Length; i++)
            {
                names.Add(FormatEnumName(enumValues.GetValue(i)?.ToString() ?? string.Empty));
            }

            int GetCurrentIndex()
            {
                object current = opt.Entry.BoxedValue;
                for (int i = 0; i < enumValues.Length; i++)
                {
                    if (Equals(enumValues.GetValue(i), current))
                        return i;
                }
                return 0;
            }

            dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
            dropdown.ClearOptions();
            dropdown.AddOptions(names);
            dropdown.SetValueWithoutNotify(GetCurrentIndex());
            dropdown.RefreshShownValue();

            dropdown.onValueChanged.AddListener(idx =>
            {
                if (idx >= 0 && idx < enumValues.Length)
                {
                    opt.Entry.BoxedValue = enumValues.GetValue(idx);
                    NotifyLiveEffects(opt.Entry);
                }
            });

            _syncCallbacks.Add(() =>
            {
                if (dropdown != null)
                {
                    dropdown.SetValueWithoutNotify(GetCurrentIndex());
                    dropdown.RefreshShownValue();
                }
            });
        }

        private void AddActionButtonRow(
            Transform content,
            GameObject? rowTemplate,
            GameObject buttonTemplate,
            string rowLabel,
            string buttonText,
            Action onClick)
        {
            AddActionButtonRow(content, rowTemplate, buttonTemplate, rowLabel, buttonText, onClick, out _, out _);
        }

        private void AddActionButtonRow(
            Transform content,
            GameObject? rowTemplate,
            GameObject buttonTemplate,
            string rowLabel,
            string buttonText,
            Action onClick,
            out TMP_Text? labelOut,
            out TMP_Text? buttonTextOut)
        {
            labelOut = null;
            buttonTextOut = null;

            if (rowTemplate == null)
                return;

            var row = CloneRow(rowTemplate, content, "VR_Action_" + rowLabel);

            Selectable? oldControl = row.GetComponentInChildren<TMP_Dropdown>(true) as Selectable
                                  ?? row.GetComponentInChildren<Toggle>(true) as Selectable
                                  ?? row.GetComponentInChildren<Slider>(true) as Selectable;

            var label = FindRowLabel(row, oldControl != null ? oldControl.transform : null);
            if (label != null)
            {
                label.text = rowLabel;
            }
            labelOut = label;

            Transform buttonParent = oldControl != null && oldControl.transform.parent != null
                ? oldControl.transform.parent
                : row.transform;

            var actionBtnGo = Instantiate(buttonTemplate, buttonParent, false);
            actionBtnGo.name = "VR_ActionButton";
            StripVanillaScripts(actionBtnGo);
            actionBtnGo.SetActive(true);

            if (oldControl != null &&
                oldControl.transform is RectTransform oldRect &&
                actionBtnGo.transform is RectTransform btnRect)
            {
                btnRect.SetSiblingIndex(oldControl.transform.GetSiblingIndex());
                btnRect.anchorMin = new Vector2(oldRect.anchorMin.x, 0.5f);
                btnRect.anchorMax = new Vector2(oldRect.anchorMax.x, 0.5f);
                btnRect.pivot = new Vector2(oldRect.pivot.x, 0.5f);
                btnRect.anchoredPosition = new Vector2(oldRect.anchoredPosition.x, 0f);

                bool stretchedX = !Mathf.Approximately(oldRect.anchorMin.x, oldRect.anchorMax.x);
                float width = stretchedX
                    ? oldRect.sizeDelta.x
                    : (oldRect.sizeDelta.x > 100f ? oldRect.sizeDelta.x : 420f);
                btnRect.sizeDelta = new Vector2(width, 65f);

                if (!actionBtnGo.TryGetComponent<LayoutElement>(out var btnLe))
                {
                    btnLe = actionBtnGo.AddComponent<LayoutElement>();
                }
                btnLe.minHeight = 65f;
                btnLe.preferredHeight = 65f;
                btnLe.flexibleHeight = 0f;

                DestroyImmediate(oldControl.gameObject);
            }

            var btnTxt = actionBtnGo.GetComponentInChildren<TMP_Text>(true);
            if (btnTxt != null)
            {
                btnTxt.text = buttonText;
            }
            buttonTextOut = btnTxt;

            if (actionBtnGo.TryGetComponent<Button>(out var btn))
            {
                btn.interactable = true;
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(() => onClick());
            }
        }

        private void AddResetCalibrationRow(Transform content, GameObject? rowTemplate, GameObject buttonTemplate)
        {
            if (rowTemplate == null)
                return;

            AddActionButtonRow(
                content,
                rowTemplate,
                buttonTemplate,
                "Calibration Offsets",
                "Reset to Defaults",
                OnResetCalibrationClicked,
                out _,
                out _resetCalibrationBtnLabel);
        }

        private void OnResetCalibrationClicked()
        {
            // Two-step confirmation so a stray laser click can't wipe a hand-tuned setup.
            if (_resetCalibrationConfirmUntil <= 0f)
            {
                _resetCalibrationConfirmUntil = Time.unscaledTime + ResetCalibrationConfirmSeconds;
                if (_resetCalibrationBtnLabel != null)
                {
                    _resetCalibrationBtnLabel.text = "Confirm Reset";
                }
                return;
            }

            CancelResetCalibrationConfirm();
            VRConfig.ResetCalibrationOffsets();
            SyncAllControlsFromConfig();
            Plugin.Logger.LogInfo("[VROptionsTab] Calibration offsets reset to defaults (controllers, multitool, rover seat).");
        }

        private void CancelResetCalibrationConfirm()
        {
            _resetCalibrationConfirmUntil = 0f;
            if (_resetCalibrationBtnLabel != null)
            {
                _resetCalibrationBtnLabel.text = "Reset to Defaults";
            }
        }

        private void AddUpdateRows(Transform content, GameObject? rowTemplate, GameObject buttonTemplate)
        {
            if (rowTemplate == null)
                return;

            // Row 1: Current version + status + Check Now button
            AddActionButtonRow(
                content,
                rowTemplate,
                buttonTemplate,
                $"Version v{MyPluginInfo.PLUGIN_VERSION}",
                "Check Now",
                VRUpdateChecker.CheckNow,
                out _updateStatusLabel,
                out _updateBtnLabel);

            // Row 2: Open GitHub Releases page
            AddActionButtonRow(
                content,
                rowTemplate,
                buttonTemplate,
                "GitHub Releases",
                "Open Page",
                VRUpdateChecker.OpenReleasesPage,
                out _,
                out _githubBtnLabel);

            RefreshUpdateRow();
        }

        private void RefreshUpdateRow()
        {
            if (_updateStatusLabel != null)
            {
                _updateStatusLabel.text = $"Version v{MyPluginInfo.PLUGIN_VERSION}{BuildFlavorTag}  ({VRUpdateChecker.StatusSummary})";
            }

            if (_updateBtnLabel != null)
            {
                _updateBtnLabel.text = VRUpdateChecker.State == UpdateCheckState.Checking ? "Checking..." : "Check Now";
            }

            if (_githubBtnLabel != null)
            {
                _githubBtnLabel.text = VRUpdateChecker.State == UpdateCheckState.UpdateAvailable
                    ? $"Get v{VRUpdateChecker.LatestVersion}"
                    : "Open Page";
            }
        }

        private void AddWristWatchMenuNote(Transform content, GameObject? headerTemplate)
        {
            if (headerTemplate == null)
                return;

            const float noteHeight = 124f;
            var row = CloneRow(headerTemplate, content, "VR_Note_WristMenu", noteHeight);
            if (row.TryGetComponent<ContentSizeFitter>(out var rowFitter))
            {
                rowFitter.enabled = false;
            }
            if (row.TryGetComponent<LayoutElement>(out var le))
            {
                le.minHeight = noteHeight;
                le.preferredHeight = noteHeight;
                le.flexibleHeight = 0f;
            }
            if (row.transform is RectTransform rowRt)
            {
                rowRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, noteHeight);
            }

            var txt = row.GetComponentInChildren<TMP_Text>(true);
            if (txt != null)
            {
                StretchLabelVertically(row.transform, txt.rectTransform, paddingY: 8f);
                if (!Mathf.Approximately(txt.rectTransform.anchorMax.x, 1f) &&
                    txt.rectTransform.rect.width < 800f)
                {
                    txt.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 1050f);
                }

                txt.richText = true;
                txt.fontSize = Mathf.Max(20f, txt.fontSize * 0.68f);
                txt.lineSpacing = 10f;
                txt.alignment = TextAlignmentOptions.MidlineLeft;
                txt.textWrappingMode = TextWrappingModes.Normal;
                txt.overflowMode = TextOverflowModes.Overflow;
                txt.color = VRManager.IsSteamVrRuntime
                    ? new Color(1.00f, 0.80f, 0.36f, 0.96f)
                    : new Color(0.72f, 0.88f, 0.98f, 0.95f);
                txt.text = VRControlBindingsRegistry.GetWristWatchMenuOptionsNote();
                _wristWatchMenuNoteText = txt;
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

        private static void AddConfigFooterNote(Transform content, GameObject? headerTemplate)
        {
            if (headerTemplate == null)
                return;

            var row = CloneRow(headerTemplate, content, "VR_Footer_ConfigNote", 130f);

            var txt = row.GetComponentInChildren<TMP_Text>(true);
            if (txt != null)
            {
                txt.fontSize = Mathf.Max(20f, txt.fontSize * 0.68f);
                txt.color = new Color(0.72f, 0.86f, 0.96f, 0.9f);
                txt.text = $"Startup, controller/multitool offsets, and other advanced tweaks are available in: BepInEx/config/{MyPluginInfo.PLUGIN_GUID}.cfg";
            }
        }

        private void SetEntryWithoutImmediateDiskWrite(ConfigEntryBase entry, object value)
        {
            var file = VRConfig.File;
            if (file == null)
            {
                entry.BoxedValue = value;
                return;
            }

            bool prevAutoSave = file.SaveOnConfigSet;
            file.SaveOnConfigSet = false;
            try
            {
                entry.BoxedValue = value;
            }
            finally
            {
                file.SaveOnConfigSet = prevAutoSave;
            }

            _hasUnsavedSliderChanges = true;
            _nextSaveTime = Time.unscaledTime + SliderSaveDebounceSeconds;
        }

        private static void NotifyLiveEffects(ConfigEntryBase entry)
        {
            if (entry == VRConfig.EnableBeautify || entry == VRConfig.DisableGameVignette)
            {
                VRPostProcessFixup.ApplyLiveSettings();
            }
            else if (entry == VRConfig.PlayStyle)
            {
                VRManager.ApplyTrackingOriginMode(Plugin.Logger);
                VRCameraController.ScheduleRecenter(alignYaw: false, recenterUi: true, delayFrames: 2);
                VRMainMenuEnvironment.RefreshFloorHeight();
            }
            else if (entry == VRConfig.PlayerHeight)
            {
                VRCameraController.ApplyLivePlayerHeight();
                VRMainMenuEnvironment.RefreshFloorHeight();
            }
            else if (entry == VRConfig.ShowHandGloves)
            {
                VRHandGloves.ApplyLiveSetting();
            }
            else if (entry == VRConfig.DominantHand ||
                     entry == VRConfig.BuildWheelTrigger ||
                     entry == VRConfig.ControllerIcons ||
                     entry == VRConfig.LocomotionType ||
                     entry == VRConfig.TurningMode ||
                     entry == VRConfig.SnapTurnAngle)
            {
                VRInputMarkup.NotifyPresentationChanged();
            }
        }

        internal static void FindTemplates(
            OptionsPanel panel,
            out GameObject? scrollTemplate,
            out GameObject? headerTemplate,
            out GameObject? toggleTemplate,
            out GameObject? sliderTemplate,
            out GameObject? dropdownTemplate)
        {
            scrollTemplate = null;
            headerTemplate = null;
            toggleTemplate = null;
            sliderTemplate = null;
            dropdownTemplate = null;

            for (int t = 0; t < panel.tabsContent.Count; t++)
            {
                var tabGo = panel.tabsContent[t];
                if (tabGo == null || tabGo.GetComponent<ControlsPanel>() != null) continue;

                Transform? content = FindContentTransform(tabGo.transform);
                if (content == null) continue;

                if (scrollTemplate == null)
                {
                    scrollTemplate = tabGo;
                }

                for (int c = 0; c < content.childCount; c++)
                {
                    GameObject child = content.GetChild(c).gameObject;
                    if (child == null) continue;

                    bool hasDropdown = child.GetComponentInChildren<TMP_Dropdown>(true) != null;
                    bool hasToggle = child.GetComponentInChildren<Toggle>(true) != null;
                    bool hasSlider = child.GetComponentInChildren<Slider>(true) != null;
                    bool hasButton = child.GetComponentInChildren<Button>(true) != null;

                    // Check dropdown FIRST: dropdowns contain an inactive item Toggle inside their Template
                    if (dropdownTemplate == null && hasDropdown)
                        dropdownTemplate = child;
                    else if (toggleTemplate == null && hasToggle && !hasSlider && !hasDropdown)
                        toggleTemplate = child;
                    else if (sliderTemplate == null && hasSlider && !hasToggle && !hasDropdown)
                        sliderTemplate = child;
                    else if (headerTemplate == null && !hasToggle && !hasSlider && !hasDropdown && !hasButton &&
                             child.GetComponentInChildren<TMP_Text>(true) != null)
                        headerTemplate = child;
                }
            }

            if (scrollTemplate == null && panel.tabsContent.Count > 0)
            {
                scrollTemplate = panel.tabsContent[0];
            }
        }

        internal static Transform? FindContentTransform(Transform scrollView)
        {
            Transform? direct = scrollView.Find("Viewport/Content");
            if (direct != null)
                return direct;

            var vlg = scrollView.GetComponentInChildren<VerticalLayoutGroup>(true);
            return vlg != null ? vlg.transform : null;
        }

        private static void ClearChildrenImmediate(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                DestroyImmediate(parent.GetChild(i).gameObject);
            }
        }

        internal static void EnsureScrollContentAutoSize(Transform content)
        {
            if (!content.TryGetComponent<ContentSizeFitter>(out var fitter))
            {
                fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            }
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            VRUiOverlayPrimitives.EnsureVerticalScrollContentTopPivot(content as RectTransform);
        }

        internal static void EnsureRowLayout(GameObject row, float height)
        {
            if (!row.TryGetComponent<LayoutElement>(out var le))
            {
                le = row.AddComponent<LayoutElement>();
            }
            le.minHeight = height;
            le.preferredHeight = height;
        }

        internal static GameObject CloneRow(GameObject template, Transform content, string name, float height = RowHeight)
        {
            var row = Instantiate(template, content, false);
            row.name = name;
            StripVanillaScripts(row);
            row.SetActive(true);
            EnsureRowLayout(row, height);
            return row;
        }

        internal static void StripVanillaScripts(GameObject root)
        {
            var behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = behaviours.Length - 1; i >= 0; i--)
            {
                var mb = behaviours[i];
                if (mb == null)
                    continue;

                Type t = mb.GetType();
                string ns = t.Namespace ?? string.Empty;

                bool keep = ns.StartsWith("UnityEngine.UI", StringComparison.Ordinal) ||
                            ns.StartsWith("UnityEngine.EventSystems", StringComparison.Ordinal) ||
                            ns.StartsWith("TMPro", StringComparison.Ordinal) ||
                            t == typeof(EventHoverIncrease);

                if (!keep)
                {
                    DestroyImmediate(mb);
                }
            }
        }

        internal static TMP_Text? FindRowLabel(GameObject row, Transform? controlTransform)
        {
            var texts = row.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var txt = texts[i];
                if (txt == null) continue;
                if (controlTransform != null && txt.transform.IsChildOf(controlTransform))
                    continue;
                return txt;
            }
            return null;
        }

        private static TMP_Text? FindControlValueText(GameObject row, TMP_Text? rowLabel)
        {
            var texts = row.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var txt = texts[i];
                if (txt == null || txt == rowLabel)
                    continue;
                if (rowLabel != null && txt.transform.IsChildOf(rowLabel.transform))
                    continue;
                return txt;
            }
            return null;
        }

        private static string FormatEnumName(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return raw;

            var sb = new StringBuilder(raw.Length + 4);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (i > 0 && char.IsUpper(c) && !char.IsUpper(raw[i - 1]))
                {
                    sb.Append(' ');
                }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Stores the discrete step size on VR sliders for thumbstick X adjustments in VRLaserPointer.
    /// </summary>
    public sealed class VRSliderBinding : MonoBehaviour
    {
        public float Step;
    }
}
