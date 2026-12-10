using BepInEx.Logging;
using SpaceCraft;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Extracted centered 3D VR modal popup replacing SaveFileDisplayer's cramped inline
    /// delete confirmation card. Placed 4 cm in front of the Main Menu stand with
    /// isolated laser input so background save cards cannot be accidentally clicked.
    /// </summary>
    public class VRSaveDeleteModal : MonoBehaviour
    {
        private const float ModalWidth = 560f;
        private const float ModalHeight = 272f;
        private const float BasePhysicalScale = 0.00095f;
        private const float DepthPullCloserMeters = 0.040f;
        private const int ModalSortingOrder = 4050;
        private const int ModalPanelRenderQueue = 4048;
        private const int ModalFontRenderQueue = 4052;

        private static ManualLogSource? _log;
        private static VRSaveDeleteModal? _instance;

        private GameObject? _canvasGo;
        private Canvas? _canvas;
        private RectTransform? _rectTransform;
        private GraphicRaycaster? _raycaster;
        private Material? _panelMaterial;
        private Material? _fontMaterial;
        private TMP_FontAsset? _appliedFont;
        private float _nextFontAttemptTime;

        private TextMeshProUGUI? _saveNameText;
        private TextMeshProUGUI? _saveDetailsText;
        private SaveFileDisplayer? _targetDisplayer;
        private bool _isOpen;

        public static bool IsOpen => _instance != null && _instance._isOpen;
        public static Canvas? ActiveCanvas => IsOpen && _instance != null ? _instance._canvas : null;
        public static RectTransform? ActiveRectTransform => IsOpen && _instance != null ? _instance._rectTransform : null;
        public static GraphicRaycaster? ActiveRaycaster => IsOpen && _instance != null ? _instance._raycaster : null;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
        }

        public static void OpenFor(SaveFileDisplayer displayer)
        {
            if (displayer == null)
                return;

            EnsureInstance();
            _instance?.OpenInternal(displayer);
        }

        public static void Hide()
        {
            if (_instance != null)
            {
                _instance.CloseInternal(invokeCancelOnTarget: false);
            }
        }

        public static void OnSceneLoaded()
        {
            if (_instance != null)
            {
                _instance.CloseInternal(invokeCancelOnTarget: false);
                _instance._appliedFont = null;
                VRUiOverlayPrimitives.DestroyMaterial(ref _instance._fontMaterial);
            }
        }

        public static void Recenter()
        {
            if (_instance != null && _instance._isOpen)
            {
                _instance.UpdateAnchor();
            }
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.CloseInternal(invokeCancelOnTarget: false);
                _instance.DestroyVisuals();
                Destroy(_instance.gameObject);
                _instance = null;
            }
        }

        private static void EnsureInstance()
        {
            if (_instance != null)
                return;

            var go = new GameObject(
                "VRSaveDeleteModal_Canvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(GraphicRaycaster),
                typeof(VRSaveDeleteModal));
            DontDestroyOnLoad(go);
            _instance = go.GetComponent<VRSaveDeleteModal>();
            _instance.BuildModalCanvas();
        }

        private void BuildModalCanvas()
        {
            _canvasGo = gameObject;
            int uiLayer = VRUiOverlayPrimitives.UiLayer;
            _canvasGo.layer = uiLayer;

            VRUiOverlayPrimitives.EnsureSharedSprites();
            _panelMaterial ??= VRUiOverlayPrimitives.CreatePanelMaterial(ModalPanelRenderQueue);

            _canvas = GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.overrideSorting = true;
            _canvas.sortingLayerID = 0;
            _canvas.sortingOrder = ModalSortingOrder;

            _raycaster = GetComponent<GraphicRaycaster>();
            _raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            _rectTransform = GetComponent<RectTransform>();
            _rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _rectTransform.sizeDelta = new Vector2(ModalWidth, ModalHeight);
            _rectTransform.localScale = Vector3.one * BasePhysicalScale;

            var bg = VRUiOverlayPrimitives.CreateImage(
                transform,
                "ModalBG",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColBg,
                _panelMaterial,
                raycastTarget: true);
            VRUiOverlayPrimitives.StretchFill(bg.rectTransform);

            var headerBg = VRUiOverlayPrimitives.CreateImage(
                transform,
                "HeaderStrip",
                VRUiOverlayPrimitives.WhiteSprite,
                new Color(0.32f, 0.10f, 0.12f, 0.72f),
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(headerBg.rectTransform, 14f, 14f, ModalWidth - 28f, 46f);

            var title = VRUiOverlayPrimitives.CreateText(
                headerBg.transform,
                "Title",
                "DELETE SAVE FILE?",
                25f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColWarn);
            VRUiOverlayPrimitives.StretchFill(title.rectTransform, 12f, 4f, 12f, 4f);

            var infoCard = VRUiOverlayPrimitives.CreateImage(
                transform,
                "InfoCard",
                VRUiOverlayPrimitives.PanelSprite,
                VRUiOverlayPrimitives.ColCard,
                _panelMaterial,
                raycastTarget: false);
            VRUiOverlayPrimitives.SetTopLeftBox(infoCard.rectTransform, 22f, 74f, ModalWidth - 44f, 110f);

            _saveNameText = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "SaveName",
                string.Empty,
                24f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColTextMain);
            VRUiOverlayPrimitives.SetTopLeftBox(_saveNameText.rectTransform, 14f, 12f, ModalWidth - 72f, 34f);

            _saveDetailsText = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "SaveDetails",
                string.Empty,
                18f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColTextDim);
            VRUiOverlayPrimitives.SetTopLeftBox(_saveDetailsText.rectTransform, 14f, 48f, ModalWidth - 72f, 26f);

            var warnSub = VRUiOverlayPrimitives.CreateText(
                infoCard.transform,
                "WarnSub",
                "This save will be permanently removed.",
                17f,
                TextAlignmentOptions.Center,
                VRUiOverlayPrimitives.ColError);
            VRUiOverlayPrimitives.SetTopLeftBox(warnSub.rectTransform, 14f, 78f, ModalWidth - 72f, 24f);

            const float btnGap = 18f;
            float btnW = (ModalWidth - 44f - btnGap) * 0.5f;

            var btnCancel = VRUiOverlayPrimitives.CreateButton(
                transform,
                "BtnCancel",
                "CANCEL",
                22f,
                OnCancelClicked,
                _panelMaterial,
                VRUiOverlayPrimitives.ColBtnBase,
                VRUiOverlayPrimitives.ColBtnHover,
                VRUiOverlayPrimitives.ColBtnPress,
                out _);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)btnCancel.transform, 22f, 200f, btnW, 52f);

            var btnDelete = VRUiOverlayPrimitives.CreateButton(
                transform,
                "BtnDelete",
                "DELETE SAVE",
                22f,
                OnConfirmClicked,
                _panelMaterial,
                VRUiOverlayPrimitives.ColDangerBase,
                VRUiOverlayPrimitives.ColDangerHover,
                VRUiOverlayPrimitives.ColDangerPress,
                out _);
            VRUiOverlayPrimitives.SetTopLeftBox((RectTransform)btnDelete.transform, 22f + btnW + btnGap, 200f, btnW, 52f);

            VRGameContext.SetLayerRecursively(_canvasGo, uiLayer);
            _canvasGo.SetActive(false);
        }

        private void OpenInternal(SaveFileDisplayer displayer)
        {
            _targetDisplayer = displayer;
            _isOpen = true;

            if (_saveNameText != null)
            {
                string saveName = displayer.nameText != null ? displayer.nameText.text : string.Empty;
                _saveNameText.text = string.IsNullOrEmpty(saveName) ? "Selected Save" : saveName;
            }

            if (_saveDetailsText != null)
            {
                string mode = displayer.gameModeText != null ? displayer.gameModeText.text : string.Empty;
                string info = displayer.informationsText != null ? displayer.informationsText.text : string.Empty;
                if (!string.IsNullOrEmpty(mode) && !string.IsNullOrEmpty(info))
                    _saveDetailsText.text = $"{mode}  •  {info}";
                else
                    _saveDetailsText.text = !string.IsNullOrEmpty(mode) ? mode : info;
            }

            UpdateAnchor();

            if (_canvasGo != null && !_canvasGo.activeSelf)
            {
                _canvasGo.SetActive(true);
            }

            VRUiOverlayPrimitives.ApplyGameFont(
                gameObject,
                ref _appliedFont,
                ref _fontMaterial,
                ModalFontRenderQueue);

            _log?.LogInfo($"[VRSaveDeleteModal] Opened 3D confirmation popup for '{_saveNameText?.text}'.");
        }

        private void CloseInternal(bool invokeCancelOnTarget)
        {
            SaveFileDisplayer? target = _targetDisplayer;
            _targetDisplayer = null;
            _isOpen = false;

            if (_canvasGo != null && _canvasGo.activeSelf)
            {
                _canvasGo.SetActive(false);
            }

            if (invokeCancelOnTarget && target != null && target.gameObject != null)
            {
                target.CancelDelete();
            }
        }

        private void LateUpdate()
        {
            if (!_isOpen)
                return;

            if (VRManager.IsShuttingDown ||
                VRManager.IsQuitting ||
                !VRUIManager.IsIntroScene ||
                VRGameVersionWarning.IsOpen ||
                VRSetupWizard.IsOpen ||
                VRCanvasHandler.IsVideoPlaying ||
                _targetDisplayer == null ||
                !_targetDisplayer.gameObject.activeInHierarchy)
            {
                CloseInternal(invokeCancelOnTarget: false);
                return;
            }

            Camera? cam = VRGameContext.GetActiveCamera();
            if (_canvas != null && cam != null && _canvas.worldCamera != cam)
            {
                _canvas.worldCamera = cam;
            }

            if (_appliedFont == null && Time.unscaledTime >= _nextFontAttemptTime)
            {
                _nextFontAttemptTime = Time.unscaledTime + 0.25f;
                VRUiOverlayPrimitives.ApplyGameFont(
                    gameObject,
                    ref _appliedFont,
                    ref _fontMaterial,
                    ModalFontRenderQueue);
            }
        }

        private void UpdateAnchor()
        {
            Camera? cam = VRGameContext.GetActiveCamera();
            if (_canvas != null && cam != null)
            {
                _canvas.worldCamera = cam;
            }

            Vector3 origin;
            Vector3 fwd;
            Quaternion rot;

            if (VRMenuAnchorManager.TryGetStandAnchor(out origin, out fwd, out rot))
            {
                // Aligned to locked Main Menu stand
            }
            else if (cam != null)
            {
                origin = cam.transform.position;
                fwd = VRMenuAnchorManager.ComputeHorizonForward(cam);
                rot = Quaternion.LookRotation(fwd, Vector3.up);
            }
            else
            {
                return;
            }

            float menuDist = VRConfig.MenuDistance.Value;
            Vector3 pos = VRMenuAnchorManager.ComputeAnchoredPosition(origin, fwd, menuDist, DepthPullCloserMeters);
            float scaleFactor = Mathf.Clamp(menuDist / 1.85f, 0.72f, 1.25f);

            transform.SetPositionAndRotation(pos, rot);
            transform.localScale = Vector3.one * (BasePhysicalScale * scaleFactor);
        }

        private void OnCancelClicked()
        {
            CloseInternal(invokeCancelOnTarget: true);
        }

        private void OnConfirmClicked()
        {
            SaveFileDisplayer? target = _targetDisplayer;
            CloseInternal(invokeCancelOnTarget: false);

            if (target != null && target.gameObject != null)
            {
                _log?.LogInfo($"[VRSaveDeleteModal] Confirmed save deletion on '{target.name}'.");
                target.ConfirmDelete();
            }
        }

        private void OnDestroy()
        {
            DestroyVisuals();
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void DestroyVisuals()
        {
            _isOpen = false;
            _targetDisplayer = null;
            _canvas = null;
            _rectTransform = null;
            _raycaster = null;
            VRUiOverlayPrimitives.DestroyMaterial(ref _panelMaterial);
            VRUiOverlayPrimitives.DestroyMaterial(ref _fontMaterial);
            _appliedFont = null;
        }
    }
}
