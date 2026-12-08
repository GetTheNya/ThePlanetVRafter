using System.Collections.Generic;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ThePlanetVRafter.Core;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Adapts the vanilla DriveInputHints HUD canvas for the Nomad Rover in VR.
    /// Keeps vanilla Keyboard/Gamepad child containers intact (but inactive) so
    /// ActionTakeControl.OnAction() upgrade lookups never break, and renders a crisp
    /// bottom-right VR driving HUD block driven by VRControlBindingsRegistry.
    /// </summary>
    public class VRDriveHintsAdapter : MonoBehaviour
    {
        private const int MaxRows = 10;
        private const float PanelWidth = 470f;
        private const float HeaderHeight = 42f;
        private const float RowStep = 40f;
        private const float FooterPad = 12f;
        private const int PanelRenderQueue = 4020;
        private const int FontRenderQueue = 4025;

        private sealed class HintRowWidget
        {
            public GameObject Root = null!;
            public TextMeshProUGUI KeyText = null!;
            public TextMeshProUGUI ActionText = null!;
        }

        private GameObject? _vrPanelGo;
        private RectTransform? _vrPanelRt;
        private Material? _panelMaterial;
        private Material? _fontMaterial;
        private TMP_FontAsset? _appliedFont;
        private float _nextFontAttemptTime;
        private readonly HintRowWidget[] _rows = new HintRowWidget[MaxRows];
        private bool _built;

        public static void EnsureAndRefresh(bool hasLights, bool hasJetpack)
        {
            var hud = Managers.GetManager<BaseHudHandler>();
            GameObject? driveHints = hud != null ? hud.GetDriveInputHints() : null;
            if (driveHints == null)
                return;

            if (!driveHints.TryGetComponent<VRDriveHintsAdapter>(out var adapter))
            {
                adapter = driveHints.AddComponent<VRDriveHintsAdapter>();
                adapter.Build();
            }

            adapter.Refresh(hasLights, hasJetpack);
        }

        private void OnEnable()
        {
            if (!_built)
                return;

            EnsureVanillaBranchesHidden();
            TryApplyFont(force: false);
            VRCanvasHandler.ApplyOverlayShaderToHierarchy(gameObject);
        }

        private void LateUpdate()
        {
            if (!_built || _vrPanelGo == null || !_vrPanelGo.activeInHierarchy)
                return;

            if (_appliedFont == null && Time.unscaledTime >= _nextFontAttemptTime)
            {
                _nextFontAttemptTime = Time.unscaledTime + 0.25f;
                TryApplyFont(force: false);
            }
        }

        private void OnDestroy()
        {
            VRUiOverlayPrimitives.DestroyMaterial(ref _panelMaterial);
            VRUiOverlayPrimitives.DestroyMaterial(ref _fontMaterial);
            _appliedFont = null;
        }

        private void Build()
        {
            VRUiOverlayPrimitives.EnsureSharedSprites();
            _panelMaterial ??= VRUiOverlayPrimitives.CreatePanelMaterial(PanelRenderQueue);

            EnsureVanillaBranchesHidden();

            int uiLayer = VRUiOverlayPrimitives.UiLayer;

            _vrPanelGo = new GameObject("VR_DriveHints", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            _vrPanelGo.transform.SetParent(transform, false);
            _vrPanelGo.layer = uiLayer;

            _vrPanelRt = _vrPanelGo.GetComponent<RectTransform>();
            _vrPanelRt.anchorMin = new Vector2(1f, 0f);
            _vrPanelRt.anchorMax = new Vector2(1f, 0f);
            _vrPanelRt.pivot = new Vector2(1f, 0f);
            _vrPanelRt.anchoredPosition = new Vector2(-48f, 48f);
            _vrPanelRt.sizeDelta = new Vector2(PanelWidth, HeaderHeight + MaxRows * RowStep + FooterPad);

            var bg = _vrPanelGo.GetComponent<Image>();
            bg.sprite = VRUiOverlayPrimitives.PanelSprite;
            bg.type = Image.Type.Sliced;
            bg.color = VRUiOverlayPrimitives.ColBg;
            bg.raycastTarget = false;
            if (_panelMaterial != null) bg.material = _panelMaterial;

            var hdr = VRUiOverlayPrimitives.CreateText(
                _vrPanelGo.transform,
                "Header",
                "ROVER CONTROLS",
                19f,
                TextAlignmentOptions.Left,
                VRUiOverlayPrimitives.ColAccent);
            VRUiOverlayPrimitives.SetTopLeftBox(hdr.rectTransform, 16f, 8f, PanelWidth - 32f, 26f);

            var div = VRUiOverlayPrimitives.CreateImage(
                _vrPanelGo.transform,
                "Divider",
                VRUiOverlayPrimitives.WhiteSprite,
                new Color(VRUiOverlayPrimitives.ColAccent.r, VRUiOverlayPrimitives.ColAccent.g, VRUiOverlayPrimitives.ColAccent.b, 0.35f),
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(div.rectTransform, 16f, 36f, PanelWidth - 32f, 2f);

            const float keyW = 165f;
            float actionW = PanelWidth - keyW - 44f;

            for (int i = 0; i < MaxRows; i++)
            {
                var rowGo = new GameObject($"Row_{i}", typeof(RectTransform));
                rowGo.transform.SetParent(_vrPanelGo.transform, false);
                rowGo.layer = uiLayer;

                var rowRt = rowGo.GetComponent<RectTransform>();
                VRUiOverlayPrimitives.SetTopLeftBox(rowRt, 14f, HeaderHeight + 4f + i * RowStep, PanelWidth - 28f, RowStep - 4f);

                var pill = VRUiOverlayPrimitives.CreateImage(
                    rowGo.transform,
                    "KeyPill",
                    VRUiOverlayPrimitives.WhiteSprite,
                    new Color(0.12f, 0.27f, 0.40f, 0.90f),
                    _panelMaterial,
                    raycastTarget: false);
                VRUiOverlayPrimitives.SetTopLeftBox(pill.rectTransform, 0f, 2f, keyW, RowStep - 8f);

                var keyTxt = VRUiOverlayPrimitives.CreateText(
                    pill.transform,
                    "KeyLabel",
                    string.Empty,
                    18f,
                    TextAlignmentOptions.Center,
                    VRUiOverlayPrimitives.ColTextMain);
                VRUiOverlayPrimitives.StretchFill(keyTxt.rectTransform, 6f, 2f, 6f, 2f);
                keyTxt.enableAutoSizing = true;
                keyTxt.fontSizeMin = 13f;
                keyTxt.fontSizeMax = 18.5f;
                keyTxt.textWrappingMode = TextWrappingModes.NoWrap;

                var actionTxt = VRUiOverlayPrimitives.CreateText(
                    rowGo.transform,
                    "ActionLabel",
                    string.Empty,
                    18.5f,
                    TextAlignmentOptions.Left,
                    VRUiOverlayPrimitives.ColTextDim);
                VRUiOverlayPrimitives.SetTopLeftBox(actionTxt.rectTransform, keyW + 14f, 2f, actionW, RowStep - 8f);
                actionTxt.enableAutoSizing = true;
                actionTxt.fontSizeMin = 14f;
                actionTxt.fontSizeMax = 19f;
                actionTxt.textWrappingMode = TextWrappingModes.NoWrap;

                _rows[i] = new HintRowWidget
                {
                    Root = rowGo,
                    KeyText = keyTxt,
                    ActionText = actionTxt
                };
            }

            VRGameContext.SetLayerRecursively(_vrPanelGo, uiLayer);
            TryApplyFont(force: true);
            VRCanvasHandler.ApplyOverlayShaderToHierarchy(gameObject);

            _built = true;
            Plugin.Logger.LogInfo("[VRDriveHintsAdapter] Built VR Rover DriveInputHints HUD panel.");
        }

        private void EnsureVanillaBranchesHidden()
        {
            var hideScripts = GetComponents<HideForGamepad>();
            for (int i = 0; i < hideScripts.Length; i++)
            {
                if (hideScripts[i] != null)
                {
                    hideScripts[i].enabled = false;
                }
            }

            Transform? kb = transform.Find("Keyboard");
            if (kb != null && kb.gameObject.activeSelf)
            {
                kb.gameObject.SetActive(false);
            }

            Transform? gp = transform.Find("Gamepad");
            if (gp != null && gp.gameObject.activeSelf)
            {
                gp.gameObject.SetActive(false);
            }
        }

        private void Refresh(bool hasLights, bool hasJetpack)
        {
            if (!_built)
                return;

            EnsureVanillaBranchesHidden();

            List<VRBindingEntry> entries = VRControlBindingsRegistry.BuildLiveRoverHudEntries(hasLights, hasJetpack);
            int count = Mathf.Min(entries.Count, MaxRows);

            for (int i = 0; i < MaxRows; i++)
            {
                var row = _rows[i];
                if (row == null) continue;

                if (i < count)
                {
                    row.Root.SetActive(true);
                    row.KeyText.text = entries[i].InputLabel;
                    row.ActionText.text = entries[i].ActionLabel;
                }
                else
                {
                    row.Root.SetActive(false);
                }
            }

            if (_vrPanelRt != null)
            {
                float dynamicHeight = HeaderHeight + 4f + count * RowStep + FooterPad;
                _vrPanelRt.sizeDelta = new Vector2(PanelWidth, dynamicHeight);
            }

            TryApplyFont(force: false);
        }

        private void TryApplyFont(bool force)
        {
            if (_vrPanelGo == null)
                return;

            if (force)
            {
                _appliedFont = null;
            }

            VRUiOverlayPrimitives.ApplyGameFont(
                _vrPanelGo,
                ref _appliedFont,
                ref _fontMaterial,
                FontRenderQueue);
        }
    }
}
