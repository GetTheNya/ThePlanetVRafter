using System;
using System.Collections.Generic;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    /// <summary>
    /// Persistent WorldSpace English virtual keyboard for all TMP_InputField instances in VR.
    /// Anchors below the active window, renders cleanly between regular UI (4000) and VRVirtualCursor (4100),
    /// and preserves TMP_InputField selection while typing with either hand via VRLaserPointer.
    /// </summary>
    [DefaultExecutionOrder(20)]
    public class VRVirtualKeyboard : MonoBehaviour
    {
        private enum KeyKind
        {
            Char,
            Backspace,
            Space,
            Shift,
            Caps,
            Clear,
            Enter,
            Done,
            Close,
            Left,
            Right
        }

        private readonly struct KeyDef
        {
            public readonly KeyKind Kind;
            public readonly string Normal;
            public readonly string Shifted;
            public readonly float WidthUnits;

            public KeyDef(string normal, string shifted, float widthUnits = 1f)
            {
                Kind = KeyKind.Char;
                Normal = normal;
                Shifted = shifted;
                WidthUnits = widthUnits;
            }

            public KeyDef(KeyKind kind, string label, float widthUnits)
            {
                Kind = kind;
                Normal = label;
                Shifted = label;
                WidthUnits = widthUnits;
            }
        }

        private sealed class KeyVisual
        {
            public readonly KeyDef Def;
            public readonly VRKeyboardKey KeyComponent;
            public readonly TMP_Text Label;

            public KeyVisual(KeyDef def, VRKeyboardKey keyComponent, TMP_Text label)
            {
                Def = def;
                KeyComponent = keyComponent;
                Label = label;
            }
        }

        private static ManualLogSource? _log;
        private static GameObject? _go;
        private static VRVirtualKeyboard? _instance;

        public static bool IsVisible => _instance != null && _instance._isVisible;
        public static Canvas? ActiveCanvas => _instance != null && _instance._isVisible ? _instance._canvas : null;
        public static RectTransform? ActiveRectTransform => _instance != null && _instance._isVisible ? _instance._rectTransform : null;
        public static GraphicRaycaster? ActiveRaycaster => _instance != null && _instance._isVisible ? _instance._raycaster : null;

        // Shared procedural sprites & materials
        private static Sprite? s_PanelSprite;
        private static Sprite? s_WhiteSprite;
        private static Material? s_KeyUiMaterial;
        private static readonly int UnityGuizTestModeID = Shader.PropertyToID("unity_GUIZTestMode");
        private static readonly Vector3[] s_FieldCorners = new Vector3[4];

        // Palette
        private static readonly Color ColFrameBg = new Color(0.03f, 0.08f, 0.14f, 0.94f);
        private static readonly Color ColPreviewBg = new Color(0.02f, 0.05f, 0.10f, 0.96f);
        private static readonly Color ColKeyNormal = new Color(0.10f, 0.18f, 0.27f, 0.94f);
        private static readonly Color ColKeyFunc = new Color(0.12f, 0.24f, 0.36f, 0.94f);
        private static readonly Color ColKeyDone = new Color(0.10f, 0.44f, 0.28f, 0.95f);
        private static readonly Color ColKeyClose = new Color(0.46f, 0.14f, 0.14f, 0.95f);
        private static readonly Color ColKeyActive = new Color(0.18f, 0.56f, 0.78f, 0.98f);
        private static readonly Color ColKeyHover = new Color(0.24f, 0.68f, 0.90f, 0.98f);
        private static readonly Color ColKeyPress = new Color(0.36f, 0.85f, 1.0f, 1.0f);
        private static readonly Color ColTextMain = new Color(0.94f, 0.98f, 1.0f, 1f);
        private static readonly Color ColTextPlaceholder = new Color(0.55f, 0.70f, 0.80f, 0.75f);

        private const int KeyboardSortingOrder = 2500;
        private const float CanvasWidth = 1120f;
        private const float CanvasHeight = 470f;
        private const float BasePhysicalScale = 0.00072f;

        private static readonly KeyDef[][] s_Rows =
        {
            // Row 0 (14u)
            new[]
            {
                new KeyDef("1", "!"), new KeyDef("2", "@"), new KeyDef("3", "#"), new KeyDef("4", "$"),
                new KeyDef("5", "%"), new KeyDef("6", "^"), new KeyDef("7", "&"), new KeyDef("8", "*"),
                new KeyDef("9", "("), new KeyDef("0", ")"), new KeyDef("-", "+"), new KeyDef("_", "="),
                new KeyDef(KeyKind.Backspace, "BKSP", 2f)
            },
            // Row 1 (14u)
            new[]
            {
                new KeyDef("q", "Q"), new KeyDef("w", "W"), new KeyDef("e", "E"), new KeyDef("r", "R"),
                new KeyDef("t", "T"), new KeyDef("y", "Y"), new KeyDef("u", "U"), new KeyDef("i", "I"),
                new KeyDef("o", "O"), new KeyDef("p", "P"), new KeyDef("[", "{"), new KeyDef("]", "}"),
                new KeyDef(KeyKind.Clear, "CLR", 2f)
            },
            // Row 2 (14u)
            new[]
            {
                new KeyDef("a", "A"), new KeyDef("s", "S"), new KeyDef("d", "D"), new KeyDef("f", "F"),
                new KeyDef("g", "G"), new KeyDef("h", "H"), new KeyDef("j", "J"), new KeyDef("k", "K"),
                new KeyDef("l", "L"), new KeyDef(":", ";"), new KeyDef("'", "\""),
                new KeyDef(KeyKind.Enter, "ENTER", 3f)
            },
            // Row 3 (14u)
            new[]
            {
                new KeyDef(KeyKind.Shift, "SHIFT", 2f),
                new KeyDef("z", "Z"), new KeyDef("x", "X"), new KeyDef("c", "C"), new KeyDef("v", "V"),
                new KeyDef("b", "B"), new KeyDef("n", "N"), new KeyDef("m", "M"),
                new KeyDef(",", "<"), new KeyDef(".", ">"), new KeyDef("/", "?"),
                new KeyDef(KeyKind.Caps, "CAPS", 2f)
            },
            // Row 4 (14u)
            new[]
            {
                new KeyDef(KeyKind.Left, "<", 1.5f),
                new KeyDef(KeyKind.Right, ">", 1.5f),
                new KeyDef(KeyKind.Space, "SPACE", 7f),
                new KeyDef(KeyKind.Done, "DONE", 4f)
            }
        };

        private GameObject? _canvasGo;
        private Canvas? _canvas;
        private RectTransform? _rectTransform;
        private GraphicRaycaster? _raycaster;
        private TMP_Text? _previewText;

        private readonly List<KeyVisual> _keys = new List<KeyVisual>(64);
        private VRKeyboardKey? _shiftKey;
        private VRKeyboardKey? _capsKey;

        private TMP_FontAsset? _appliedFont;
        private Material? _keyFontMaterial;

        private bool _isVisible;
        private TMP_InputField? _targetField;
        private Canvas? _hostCanvas;
        private Vector3 _lastHostPos;
        private Quaternion _lastHostRot;
        private bool _hasAnchor;

        private GameObject? _lastSelectedGo;
        private bool _shiftActive;
        private bool _capsActive;
        private int _caretPos;
        private string? _lastPreviewSource;
        private int _lastPreviewCaret = -1;

        public static void Initialize(ManualLogSource log)
        {
            _log = log;
            if (_go == null)
            {
                _go = new GameObject("VRVirtualKeyboard");
                DontDestroyOnLoad(_go);
                _instance = _go.AddComponent<VRVirtualKeyboard>();
                _instance.InitInternal();
            }
            _log.LogInfo("[VRVirtualKeyboard] Initialized WorldSpace VR Virtual Keyboard.");
        }

        public static void Shutdown()
        {
            if (_instance != null)
            {
                _instance.Close(deactivateField: false);
                _instance.DestroyVisuals();
            }

            if (_go != null)
            {
                Destroy(_go);
                _go = null;
                _instance = null;
            }

            DestroyStaticAssets();
        }

        public static void OpenFor(TMP_InputField? field)
        {
            if (_instance == null || field == null)
                return;

            _instance.OpenInternal(field);
        }

        public static void Hide()
        {
            _instance?.Close(deactivateField: true);
        }

        public static void Recenter()
        {
            if (_instance != null && _instance._isVisible)
            {
                _instance.AnchorToHostOrCamera(VRGameContext.GetActiveCamera());
            }
        }

        public static void SyncRigPose()
        {
            if (_instance != null && _instance._isVisible)
            {
                _instance.AnchorToHostOrCamera(VRGameContext.GetActiveCamera());
            }
        }

        private void InitInternal()
        {
            EnsureStaticAssets();
            BuildKeyboardCanvas();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            DestroyVisuals();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                Close(deactivateField: false);
                _lastSelectedGo = null;
                _appliedFont = null;
                DestroyMat(ref _keyFontMaterial);
            }
        }

        private void DestroyVisuals()
        {
            if (_canvasGo != null)
            {
                Destroy(_canvasGo);
                _canvasGo = null;
            }
            _canvas = null;
            _rectTransform = null;
            _raycaster = null;
            _previewText = null;
            _keys.Clear();
            DestroyMat(ref _keyFontMaterial);
            _appliedFont = null;
        }

        private static void DestroyStaticAssets()
        {
            DestroySpriteWithTexture(ref s_PanelSprite);
            DestroySpriteWithTexture(ref s_WhiteSprite);
            DestroyMat(ref s_KeyUiMaterial);
        }

        private static void DestroySpriteWithTexture(ref Sprite? sprite)
        {
            if (sprite == null) return;
            var tex = sprite.texture;
            Destroy(sprite);
            sprite = null;
            if (tex != null) Destroy(tex);
        }

        private static void DestroyMat(ref Material? mat)
        {
            if (mat == null) return;
            Destroy(mat);
            mat = null;
        }

        // =====================================================================
        // LIFECYCLE & TRACKING
        // =====================================================================

        private void LateUpdate()
        {
            if (VRManager.IsShuttingDown || VRManager.IsQuitting || !VRManager.IsInitialized)
                return;

            // Detect user clicking any TMP_InputField via EventSystem selection changes (Zero-GC ref compare)
            EventSystem? es = EventSystem.current;
            GameObject? selected = es != null ? es.currentSelectedGameObject : null;
            if (selected != _lastSelectedGo)
            {
                _lastSelectedGo = selected;
                if (selected != null && selected.activeInHierarchy &&
                    selected.TryGetComponent<TMP_InputField>(out var field) &&
                    !field.readOnly && field.interactable)
                {
                    OpenInternal(field);
                }
            }

            if (!_isVisible)
                return;

            // Hide automatically if target field vanished, disabled, or all windows closed
            if (_targetField == null ||
                !_targetField.gameObject.activeInHierarchy ||
                !_targetField.enabled ||
                !VRGameContext.IsAnyWindowOrMenuOpen())
            {
                Close(deactivateField: false);
                return;
            }

            Camera? cam = VRGameContext.GetActiveCamera();
            if (_canvas != null && cam != null && _canvas.worldCamera != cam)
            {
                _canvas.worldCamera = cam;
            }

            // Re-anchor smoothly if host canvas moved (e.g. Recenter or MenuDistance slider)
            if (_hostCanvas != null && _hostCanvas.gameObject.activeInHierarchy)
            {
                Transform ht = _hostCanvas.transform;
                if (!_hasAnchor ||
                    (ht.position - _lastHostPos).sqrMagnitude > 0.0004f ||
                    Quaternion.Angle(ht.rotation, _lastHostRot) > 0.5f)
                {
                    AnchorToHostOrCamera(cam);
                }
            }
            else if (!_hasAnchor)
            {
                AnchorToHostOrCamera(cam);
            }

            RefreshPreviewIfDirty();
        }

        private void OpenInternal(TMP_InputField field)
        {
            if (_canvasGo == null)
                return;

            bool sameField = _isVisible && _targetField == field;
            _targetField = field;

            Canvas? parentCanvas = field.GetComponentInParent<Canvas>();
            _hostCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;

            TryApplyFontFromField(field);

            if (!sameField)
            {
                _shiftActive = false;
                _capsActive = false;
                string current = field.text ?? string.Empty;
                _caretPos = current.Length;
                SyncCaretToField(field, _caretPos);
                RefreshKeyLabels();
                _hasAnchor = false;
                _lastPreviewSource = null;
                _lastPreviewCaret = -1;
            }

            _isVisible = true;
            if (!_canvasGo.activeSelf)
            {
                _canvasGo.SetActive(true);
            }

            Camera? cam = VRGameContext.GetActiveCamera();
            if (_canvas != null && cam != null)
            {
                _canvas.worldCamera = cam;
            }

            AnchorToHostOrCamera(cam);
            RefreshPreviewIfDirty();
        }

        private void Close(bool deactivateField)
        {
            TMP_InputField? prevField = _targetField;

            _isVisible = false;
            _targetField = null;
            _hostCanvas = null;
            _hasAnchor = false;
            _shiftActive = false;
            _capsActive = false;

            if (_canvasGo != null && _canvasGo.activeSelf)
            {
                _canvasGo.SetActive(false);
            }

            if (deactivateField && prevField != null)
            {
                try
                {
                    bool wasFocused = prevField.isFocused;
                    prevField.DeactivateInputField();
                    if (!wasFocused)
                    {
                        prevField.onEndEdit?.Invoke(prevField.text ?? string.Empty);
                    }
                }
                catch { }

                EventSystem? es = EventSystem.current;
                if (es != null && es.currentSelectedGameObject == prevField.gameObject)
                {
                    es.SetSelectedGameObject(null);
                    _lastSelectedGo = null;
                }
            }
        }

        private void AnchorToHostOrCamera(Camera? cam)
        {
            if (_canvasGo == null)
                return;

            Transform kt = _canvasGo.transform;
            float dist;

            if (_hostCanvas != null && _hostCanvas.gameObject.activeInHierarchy)
            {
                Transform ht = _hostCanvas.transform;
                _lastHostPos = ht.position;
                _lastHostRot = ht.rotation;

                float downOffset = 0.36f;
                if (Patches.ChatPatches.IsChatInputField(_targetField))
                {
                    downOffset = 0.62f;
                    if (_targetField != null && _targetField.TryGetComponent<RectTransform>(out var fieldRt))
                    {
                        fieldRt.GetWorldCorners(s_FieldCorners);
                        float maxFieldDown = 0f;
                        for (int i = 0; i < 4; i++)
                        {
                            float down = Vector3.Dot(ht.position - s_FieldCorners[i], ht.up);
                            if (down > maxFieldDown)
                            {
                                maxFieldDown = down;
                            }
                        }
                        downOffset = Mathf.Max(downOffset, maxFieldDown + 0.26f);
                    }
                }

                // Place comfortably below and slightly closer than the host window, tilted upward
                Vector3 kbPos = ht.position - ht.up * downOffset - ht.forward * 0.22f;
                Quaternion kbRot = ht.rotation * Quaternion.Euler(20f, 0f, 0f);

                kt.SetPositionAndRotation(kbPos, kbRot);
                dist = cam != null ? Vector3.Distance(cam.transform.position, kbPos) : 1.55f;
            }
            else if (cam != null)
            {
                Vector3 origin = cam.transform.position;
                Vector3 fwd;
                Quaternion yawRot;

                if (VRMenuAnchorManager.TryGetActiveAnchorForCanvas(
                    out Vector3 mgrOrigin,
                    out Vector3 mgrFwd,
                    out Quaternion mgrRot,
                    out _))
                {
                    origin = mgrOrigin;
                    fwd = mgrFwd;
                    yawRot = mgrRot;
                }
                else
                {
                    fwd = VRMenuAnchorManager.ComputeHorizonForward(cam);
                    yawRot = Quaternion.LookRotation(fwd, Vector3.up);
                }

                float downOffset = Patches.ChatPatches.IsChatInputField(_targetField) ? 0.62f : 0.34f;
                dist = Mathf.Clamp(VRConfig.MenuDistance.Value - 0.22f, 0.7f, 2.4f);
                Vector3 kbPos = origin + fwd * dist - Vector3.up * downOffset;
                Quaternion kbRot = yawRot * Quaternion.Euler(20f, 0f, 0f);

                kt.SetPositionAndRotation(kbPos, kbRot);
            }
            else
            {
                return;
            }

            float scaleFactor = Mathf.Clamp(dist / 1.55f, 0.65f, 1.35f);
            kt.localScale = Vector3.one * (BasePhysicalScale * scaleFactor);
            _hasAnchor = true;
        }

        // =====================================================================
        // KEY DISPATCH & TEXT EDITING
        // =====================================================================

        private void HandleKeyPress(KeyDef def)
        {
            if (!_isVisible || _targetField == null)
                return;

            VRHaptics.PulseKeyboardKey(VRControllerManager.ActiveUiLaserNode);

            if (def.Kind == KeyKind.Close)
            {
                Close(deactivateField: true);
                return;
            }

            if (def.Kind == KeyKind.Done)
            {
                SubmitAndClose(closeOnlyOnChat: true);
                return;
            }

            if (def.Kind == KeyKind.Enter)
            {
                if (_targetField.multiLine && !Patches.ChatPatches.IsChatInputField(_targetField))
                {
                    InsertText("\n");
                }
                else
                {
                    SubmitAndClose(closeOnlyOnChat: false);
                }
                return;
            }

            if (def.Kind == KeyKind.Shift)
            {
                _shiftActive = !_shiftActive;
                RefreshKeyLabels();
                return;
            }

            if (def.Kind == KeyKind.Caps)
            {
                _capsActive = !_capsActive;
                _shiftActive = false;
                RefreshKeyLabels();
                return;
            }

            if (def.Kind == KeyKind.Clear)
            {
                _targetField.text = string.Empty;
                _caretPos = 0;
                SyncCaretToField(_targetField, 0);
                RefreshPreviewIfDirty();
                return;
            }

            if (def.Kind == KeyKind.Left)
            {
                string cur = _targetField.text ?? string.Empty;
                _caretPos = Mathf.Clamp(_caretPos - 1, 0, cur.Length);
                SyncCaretToField(_targetField, _caretPos);
                RefreshPreviewIfDirty();
                return;
            }

            if (def.Kind == KeyKind.Right)
            {
                string cur = _targetField.text ?? string.Empty;
                _caretPos = Mathf.Clamp(_caretPos + 1, 0, cur.Length);
                SyncCaretToField(_targetField, _caretPos);
                RefreshPreviewIfDirty();
                return;
            }

            if (def.Kind == KeyKind.Backspace)
            {
                ApplyBackspace();
                return;
            }

            if (def.Kind == KeyKind.Space)
            {
                InsertText(" ");
                return;
            }

            if (def.Kind == KeyKind.Char)
            {
                string ch = GetActiveChar(def);
                InsertText(ch);

                if (_shiftActive)
                {
                    _shiftActive = false;
                    RefreshKeyLabels();
                }
            }
        }

        private string GetActiveChar(KeyDef def)
        {
            if (_shiftActive)
                return def.Shifted;

            if (_capsActive && def.Normal.Length == 1 && char.IsLetter(def.Normal[0]))
                return def.Shifted;

            return def.Normal;
        }

        private void InsertText(string toInsert)
        {
            if (_targetField == null || string.IsNullOrEmpty(toInsert))
                return;

            char c = toInsert[0];
            if (!IsCharAllowed(_targetField, c))
                return;

            string cur = _targetField.text ?? string.Empty;
            GetSelectionBounds(_targetField, cur.Length, out int start, out int end);

            int newLength = cur.Length - (end - start) + toInsert.Length;
            if (_targetField.characterLimit > 0 && newLength > _targetField.characterLimit)
                return;

            string updated = cur.Substring(0, start) + toInsert + cur.Substring(end);
            _caretPos = start + toInsert.Length;
            _targetField.text = updated;
            SyncCaretToField(_targetField, _caretPos);
            RefreshPreviewIfDirty();
        }

        private void ApplyBackspace()
        {
            if (_targetField == null)
                return;

            string cur = _targetField.text ?? string.Empty;
            if (cur.Length == 0)
                return;

            GetSelectionBounds(_targetField, cur.Length, out int start, out int end);
            string updated;
            if (end > start)
            {
                updated = cur.Substring(0, start) + cur.Substring(end);
                _caretPos = start;
            }
            else if (start > 0)
            {
                updated = cur.Substring(0, start - 1) + cur.Substring(start);
                _caretPos = start - 1;
            }
            else
            {
                return;
            }

            _targetField.text = updated;
            SyncCaretToField(_targetField, _caretPos);
            RefreshPreviewIfDirty();
        }

        private void SubmitAndClose(bool closeOnlyOnChat = false)
        {
            TMP_InputField? field = _targetField;
            if (field != null && Patches.ChatPatches.TrySubmitFromVirtualKeyboard(field, closeKeyboardOnly: closeOnlyOnChat))
            {
                if (!closeOnlyOnChat && _isVisible && _targetField == field && field.gameObject.activeInHierarchy)
                {
                    // Chat stayed open after sending a message: reset caret and preview for the next message
                    _caretPos = (field.text ?? string.Empty).Length;
                    SyncCaretToField(field, _caretPos);
                    _lastPreviewSource = null;
                    _lastPreviewCaret = -1;
                    RefreshPreviewIfDirty();
                    return;
                }

                Close(deactivateField: true);
                return;
            }

            if (field != null)
            {
                try
                {
                    field.onSubmit?.Invoke(field.text ?? string.Empty);
                }
                catch { }
            }

            Close(deactivateField: true);
        }

        private void GetSelectionBounds(TMP_InputField field, int textLength, out int start, out int end)
        {
            int anchor = Mathf.Clamp(field.selectionAnchorPosition, 0, textLength);
            int focus = Mathf.Clamp(field.selectionFocusPosition, 0, textLength);
            if (anchor != focus)
            {
                start = Math.Min(anchor, focus);
                end = Math.Max(anchor, focus);
            }
            else
            {
                int clamped = Mathf.Clamp(_caretPos, 0, textLength);
                start = clamped;
                end = clamped;
            }
        }

        private static void SyncCaretToField(TMP_InputField field, int pos)
        {
            int clamped = Mathf.Clamp(pos, 0, (field.text ?? string.Empty).Length);
            field.caretPosition = clamped;
            field.selectionAnchorPosition = clamped;
            field.selectionFocusPosition = clamped;
            field.ForceLabelUpdate();
        }

        private static bool IsCharAllowed(TMP_InputField field, char c)
        {
            switch (field.contentType)
            {
                case TMP_InputField.ContentType.IntegerNumber:
                    return char.IsDigit(c) || c == '-';
                case TMP_InputField.ContentType.DecimalNumber:
                    return char.IsDigit(c) || c == '-' || c == '.';
                case TMP_InputField.ContentType.Alphanumeric:
                    return char.IsLetterOrDigit(c);
                default:
                    return true;
            }
        }

        private void RefreshKeyLabels()
        {
            for (int i = 0; i < _keys.Count; i++)
            {
                var kv = _keys[i];
                if (kv.Def.Kind == KeyKind.Char)
                {
                    kv.Label.text = GetActiveChar(kv.Def);
                }
            }

            _shiftKey?.SetToggled(_shiftActive);
            _capsKey?.SetToggled(_capsActive);
        }

        private void RefreshPreviewIfDirty()
        {
            if (_previewText == null || _targetField == null)
                return;

            string raw = _targetField.text ?? string.Empty;
            int clampedCaret = Mathf.Clamp(_caretPos, 0, raw.Length);

            if (string.Equals(raw, _lastPreviewSource, StringComparison.Ordinal) && clampedCaret == _lastPreviewCaret)
                return;

            _lastPreviewSource = raw;
            _lastPreviewCaret = clampedCaret;

            if (raw.Length == 0)
            {
                string placeholder = "Type here...";
                if (_targetField.placeholder is TMP_Text ph && !string.IsNullOrWhiteSpace(ph.text))
                {
                    placeholder = ph.text;
                }
                _previewText.color = ColTextPlaceholder;
                _previewText.text = placeholder;
                return;
            }

            string display = _targetField.contentType == TMP_InputField.ContentType.Password
                ? new string('*', raw.Length)
                : raw;

            _previewText.color = ColTextMain;
            _previewText.text = display.Insert(clampedCaret, "|");
        }

        // =====================================================================
        // FONT & PROCEDURAL KEYBOARD CONSTRUCTION
        // =====================================================================

        private void TryApplyFontFromField(TMP_InputField field)
        {
            TMP_FontAsset? targetFont = field.textComponent != null ? field.textComponent.font : null;
            if (targetFont == null)
            {
                targetFont = TMP_Settings.defaultFontAsset;
            }
            if (targetFont == null || (_appliedFont == targetFont && _keyFontMaterial != null))
                return;

            _appliedFont = targetFont;

            if (targetFont.material != null)
            {
                DestroyMat(ref _keyFontMaterial);
                _keyFontMaterial = new Material(targetFont.material) { hideFlags = HideFlags.HideAndDontSave };
                _keyFontMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                // Strictly above key panels (4040) and strictly below VRVirtualCursor (4100)
                _keyFontMaterial.renderQueue = 4050;
            }

            if (_canvasGo != null)
            {
                var texts = _canvasGo.GetComponentsInChildren<TMP_Text>(true);
                for (int i = 0; i < texts.Length; i++)
                {
                    var t = texts[i];
                    if (t == null) continue;
                    t.font = targetFont;
                    if (_keyFontMaterial != null)
                    {
                        t.fontSharedMaterial = _keyFontMaterial;
                    }
                }
            }
        }

        private void BuildKeyboardCanvas()
        {
            _canvasGo = new GameObject(
                "VRVirtualKeyboard_Canvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(GraphicRaycaster));
            DontDestroyOnLoad(_canvasGo);

            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0) _canvasGo.layer = uiLayer;

            _canvas = _canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.overrideSorting = true;
            _canvas.sortingLayerID = 0;
            _canvas.sortingOrder = KeyboardSortingOrder;

            _raycaster = _canvasGo.GetComponent<GraphicRaycaster>();
            _raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

            _rectTransform = _canvasGo.GetComponent<RectTransform>();
            _rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _rectTransform.sizeDelta = new Vector2(CanvasWidth, CanvasHeight);
            _rectTransform.localScale = Vector3.one * BasePhysicalScale;

            // Main background panel (raycastTarget = true so laser doesn't bleed through gaps between keys)
            var frameImg = CreateImage(_canvasGo.transform, "FrameBG", s_PanelSprite, ColFrameBg, raycastTarget: true);
            StretchFill(frameImg.rectTransform);

            // Top Preview Bar + Close button
            const float pad = 16f;
            const float previewH = 62f;
            const float closeW = 68f;
            const float gap = 8f;

            var previewBg = CreateImage(_canvasGo.transform, "PreviewBG", s_WhiteSprite, ColPreviewBg, raycastTarget: false);
            SetTopLeftBox(previewBg.rectTransform, pad, pad, CanvasWidth - pad * 2f - closeW - gap, previewH);

            _previewText = CreateText(previewBg.transform, "PreviewText", string.Empty, 30f, TextAlignmentOptions.Left, ColTextMain);
            StretchFill(_previewText.rectTransform, 14f, 4f, 14f, 4f);
            _previewText.textWrappingMode = TextWrappingModes.NoWrap;
            _previewText.overflowMode = TextOverflowModes.Ellipsis;

            // Close ('X') button at top-right
            CreateKeyButton(
                _canvasGo.transform,
                new KeyDef(KeyKind.Close, "X", 1f),
                CanvasWidth - pad - closeW,
                pad,
                closeW,
                previewH,
                ColKeyClose,
                repeatable: false);

            // 5 Key Rows
            float keysTop = pad + previewH + 14f;
            float availWidth = CanvasWidth - pad * 2f;
            float availHeight = CanvasHeight - keysTop - pad;
            float rowHeight = (availHeight - gap * (s_Rows.Length - 1)) / s_Rows.Length;

            for (int r = 0; r < s_Rows.Length; r++)
            {
                KeyDef[] row = s_Rows[r];
                float totalUnits = 0f;
                for (int i = 0; i < row.Length; i++) totalUnits += row[i].WidthUnits;

                float unitW = (availWidth - gap * (row.Length - 1)) / totalUnits;
                float cursorX = pad;
                float rowY = keysTop + r * (rowHeight + gap);

                for (int i = 0; i < row.Length; i++)
                {
                    KeyDef def = row[i];
                    float keyW = unitW * def.WidthUnits;
                    Color baseCol = def.Kind switch
                    {
                        KeyKind.Char => ColKeyNormal,
                        KeyKind.Done => ColKeyDone,
                        KeyKind.Close => ColKeyClose,
                        _ => ColKeyFunc
                    };

                    bool repeatable = def.Kind == KeyKind.Backspace || def.Kind == KeyKind.Left || def.Kind == KeyKind.Right;
                    var kv = CreateKeyButton(_canvasGo.transform, def, cursorX, rowY, keyW, rowHeight, baseCol, repeatable);
                    _keys.Add(kv);

                    if (def.Kind == KeyKind.Shift) _shiftKey = kv.KeyComponent;
                    else if (def.Kind == KeyKind.Caps) _capsKey = kv.KeyComponent;

                    cursorX += keyW + gap;
                }
            }

            if (uiLayer >= 0)
            {
                VRGameContext.SetLayerRecursively(_canvasGo, uiLayer);
            }

            _canvasGo.SetActive(false);
        }

        private KeyVisual CreateKeyButton(
            Transform parent,
            KeyDef def,
            float left,
            float top,
            float width,
            float height,
            Color baseColor,
            bool repeatable)
        {
            var img = CreateImage(parent, "Key_" + def.Normal, s_WhiteSprite, baseColor, raycastTarget: true);
            SetTopLeftBox(img.rectTransform, left, top, width, height);

            float fontSize = def.Kind == KeyKind.Char ? 30f : 23f;
            var label = CreateText(img.transform, "Label", def.Normal, fontSize, TextAlignmentOptions.Center, ColTextMain);
            StretchFill(label.rectTransform, 2f, 2f, 2f, 2f);

            var keyComp = img.gameObject.AddComponent<VRKeyboardKey>();
            keyComp.Initialize(
                img,
                baseColor,
                ColKeyHover,
                ColKeyPress,
                ColKeyActive,
                repeatable,
                () => HandleKeyPress(def));

            return new KeyVisual(def, keyComp, label);
        }

        private static Image CreateImage(Transform parent, string name, Sprite? sprite, Color color, bool raycastTarget)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = raycastTarget;
            if (s_KeyUiMaterial != null) img.material = s_KeyUiMaterial;
            return img;
        }

        private static TMP_Text CreateText(Transform parent, string name, string text, float size, TextAlignmentOptions align, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = size;
            tmp.alignment = align;
            tmp.color = color;
            tmp.raycastTarget = false;
            tmp.richText = false;
            return tmp;
        }

        private static void StretchFill(RectTransform rt, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private static void SetTopLeftBox(RectTransform rt, float left, float top, float width, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(left, -top);
            rt.sizeDelta = new Vector2(width, height);
        }

        private static void EnsureStaticAssets()
        {
            if (s_WhiteSprite == null)
            {
                var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                var px = new Color[16];
                for (int i = 0; i < 16; i++) px[i] = Color.white;
                tex.SetPixels(px);
                tex.Apply(false, false);
                s_WhiteSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
                s_WhiteSprite.hideFlags = HideFlags.HideAndDontSave;
            }

            if (s_PanelSprite == null)
            {
                const int sz = 64;
                var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                for (int y = 0; y < sz; y++)
                {
                    for (int x = 0; x < sz; x++)
                    {
                        bool border = x < 2 || x >= sz - 2 || y < 2 || y >= sz - 2;
                        tex.SetPixel(x, y, border ? new Color(0.32f, 0.85f, 1f, 1f) : Color.white);
                    }
                }
                tex.Apply(false, false);
                s_PanelSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(4, 4, 4, 4));
                s_PanelSprite.hideFlags = HideFlags.HideAndDontSave;
            }

            if (s_KeyUiMaterial == null)
            {
                Shader? uiShader = VRShaderFixup.FindShader("UI/Default", "Sprites/Default");
                if (uiShader != null)
                {
                    s_KeyUiMaterial = new Material(uiShader)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        renderQueue = 4040
                    };
                    s_KeyUiMaterial.SetInt(UnityGuizTestModeID, (int)CompareFunction.Always);
                }
            }
        }
    }

    /// <summary>
    /// Individual VR keyboard key with crisp hover/press feedback and hold-to-repeat support
    /// for Backspace and caret arrow keys, firing immediately on pointer down.
    /// </summary>
    public sealed class VRKeyboardKey : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerDownHandler,
        IPointerUpHandler
    {
        private Image? _image;
        private Color _baseColor;
        private Color _hoverColor;
        private Color _pressColor;
        private Color _toggledColor;
        private bool _repeatable;
        private Action? _onPress;

        private bool _isHovered;
        private bool _isPressed;
        private bool _isToggled;
        private float _repeatTimer;

        public void Initialize(
            Image image,
            Color baseColor,
            Color hoverColor,
            Color pressColor,
            Color toggledColor,
            bool repeatable,
            Action onPress)
        {
            _image = image;
            _baseColor = baseColor;
            _hoverColor = hoverColor;
            _pressColor = pressColor;
            _toggledColor = toggledColor;
            _repeatable = repeatable;
            _onPress = onPress;
            UpdateColor();
        }

        public void SetToggled(bool toggled)
        {
            if (_isToggled == toggled)
                return;
            _isToggled = toggled;
            UpdateColor();
        }

        private void OnDisable()
        {
            _isHovered = false;
            _isPressed = false;
            UpdateColor();
        }

        private void Update()
        {
            if (!_isPressed || !_repeatable)
                return;

            _repeatTimer -= Time.unscaledDeltaTime;
            if (_repeatTimer <= 0f)
            {
                _repeatTimer = 0.08f;
                _onPress?.Invoke();
            }
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _isHovered = true;
            UpdateColor();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _isHovered = false;
            _isPressed = false;
            UpdateColor();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            _isPressed = true;
            _repeatTimer = 0.42f;
            UpdateColor();
            _onPress?.Invoke();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _isPressed = false;
            UpdateColor();
        }

        private void UpdateColor()
        {
            if (_image == null)
                return;

            if (_isPressed) _image.color = _pressColor;
            else if (_isHovered) _image.color = _hoverColor;
            else if (_isToggled) _image.color = _toggledColor;
            else _image.color = _baseColor;
        }
    }
}