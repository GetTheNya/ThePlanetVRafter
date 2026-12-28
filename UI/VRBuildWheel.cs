using System;
using System.Collections.Generic;
using SpaceCraft;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    public enum BuildWheelHoverKind
    {
        None,
        CenterMenu,
        Pinned,
        Recent
    }

    /// <summary>
    /// Diegetic 2-level WorldSpace radial Build Wheel with curved SDF petals:
    /// - Inner ring (Level 1): 6 gold pinned favorite petals (star watermark + corner pip)
    /// - Outer ring (Level 2): 6 cyan recently built MRU petals
    /// - Center hub: full vanilla Construction UI shortcut / neutral deadzone
    /// Reuses VRControllerManager.TryGetPointerRay, VRLaserPointer material, and VRVirtualCursor.
    /// </summary>
    [DefaultExecutionOrder(20)]
    public class VRBuildWheel : MonoBehaviour
    {
        private sealed class SlotView
        {
            public RectTransform Root = null!;
            public CanvasGroup CanvasGroup = null!;
            public Image BgImg = null!;
            public Image BorderImg = null!;
            public Image? StarBgImg;
            public Image? StarPipImg;
            public Image IconImg = null!;
            public GroupConstructible? Group;
            public bool CanCraft;
            public string DisplayName = string.Empty;
            public float HoverScale = 1f;
            public float AppliedScale = -1f;
            public float AppliedAlpha = -1f;
            public bool AppliedHover;
        }

        private sealed class IngredientChip
        {
            public GameObject Root = null!;
            public RectTransform Rect = null!;
            public Image BgImg = null!;
            public Image IconImg = null!;
            public TextMeshProUGUI CountText = null!;
        }

        private sealed class PetalGeometry
        {
            public Sprite FillSprite = null!;
            public Sprite BorderSprite = null!;
            public Vector2 Size;
            public float PivotY;
            public float MidRadius;
        }

        private const float CanvasSize = 840f;
        private const float CanvasScale = 0.00115f; 

       private const float DefaultWheelDistance = 1.05f;
        private const float FollowStartDeadzoneDeg = 24f;
        private const float FollowStopEpsilonDeg = 2f;
        private const float FollowYawSpeed = 8.0f;

        private const float CenterRadius = 58f;
        private const float InnerPetalRIn = 74f;
        private const float InnerPetalROut = 166f;
        private const float InnerPetalHalfAngDeg = 26.8f;
        private const float OuterPetalRIn = 178f;
        private const float OuterPetalROut = 276f;
        private const float OuterPetalHalfAngDeg = 28.0f;
        private const float RingSplitRadius = 172f;
        private const float OuterLimitRadius = 286f;
        private const float PetalCornerR = 11f;
        private const float PetalBorderPx = 3.2f;
        private const float PetalPadPx = 4f;
        private const float InnerTrackMidRadius = 64f;
        private const float InnerTrackStrokePx = 3.6f;
        private const float OuterTrackMidRadius = RingSplitRadius;
        private const float OuterTrackStrokePx = 4.0f;
        private const float DiscSpriteOuterNormR = 0.96f;

        private const float OpenAnimDuration = 0.30f;
        private const float RingSweepSpan = 0.72f;
        private const float OuterRingDelay = 0.06f;
        private const float SlotPopSpan = 0.28f;

        private const int WheelRenderQueue = 4210;
        private const int WheelFontRenderQueue = 4215;
        private const int WheelSortingOrder = 29500;
        private const int WheelRaySortingOrder = 29600;
        private const int MaxIngredientChips = 8;

        private static readonly Color ColGold = new Color(1.00f, 0.78f, 0.22f, 1.00f);
        private static readonly Color ColGoldDim = new Color(0.85f, 0.66f, 0.22f, 0.34f);
        private static readonly Color ColGoldBg = new Color(0.18f, 0.14f, 0.06f, 0.88f);
        private static readonly Color ColCyan = VRUiOverlayPrimitives.ColAccent;
        private static readonly Color ColCyanDim = new Color(0.24f, 0.78f, 0.98f, 0.30f);
        private static readonly Color ColCardBg = new Color(0.06f, 0.10f, 0.16f, 0.90f);
        private static readonly Color ColSlotHover = new Color(0.16f, 0.34f, 0.50f, 0.98f);
        private static readonly Color ColSlotHoverGold = new Color(0.36f, 0.26f, 0.08f, 0.98f);
        private static readonly Color ColEmptyBg = new Color(0.04f, 0.065f, 0.105f, 0.52f);
        private static readonly Color ColMissing = new Color(0.96f, 0.36f, 0.32f, 0.96f);
        private static readonly Color ColMissingBg = new Color(0.30f, 0.09f, 0.10f, 0.92f);
        private static readonly Color ColOkBg = new Color(0.08f, 0.20f, 0.16f, 0.90f);
        private static readonly Color ColReady = new Color(0.38f, 0.95f, 0.66f, 1.00f);

        private static VRBuildWheel? s_Instance;
        private static GameObject? s_RootGo;

        private static Sprite? s_CircleSprite;
        private static Sprite? s_RingSprite;
        private static Sprite? s_InnerTrackSprite;
        private static Sprite? s_OuterTrackSprite;
        private static Sprite? s_StarFilledSprite;
        private static Sprite? s_StarOutlineSprite;
        private static Sprite? s_GridIconSprite;
        private static PetalGeometry? s_InnerPetal;
        private static PetalGeometry? s_OuterPetal;

        public static bool IsOpen => s_Instance != null && s_Instance._isOpen;
        public static BuildWheelHoverKind HoveredKind => s_Instance != null ? s_Instance._hoverKind : BuildWheelHoverKind.None;
        public static bool HasHoveredBuilding =>
            s_Instance != null &&
            (s_Instance._hoverKind == BuildWheelHoverKind.Pinned || s_Instance._hoverKind == BuildWheelHoverKind.Recent) &&
            s_Instance._hoveredGroup != null;

        public static Sprite? StarFilledSprite =>
            s_StarFilledSprite ??= CreateStarSprite(128, filled: true);

        public static Sprite? StarOutlineSprite =>
            s_StarOutlineSprite ??= CreateStarSprite(128, filled: false);

        public static Sprite? CircleSprite =>
            s_CircleSprite ??= VRUiOverlayPrimitives.CreateDiscSprite(128, filled: true, thickness: 0f, outerNormR: DiscSpriteOuterNormR);

        private Canvas? _canvas;
        private RectTransform? _contentRoot;
        private LineRenderer? _rayLine;
        private Material? _panelMat;
        private Material? _fontMat;
        private TMP_FontAsset? _appliedFont;

        private Image _innerTrackImg = null!;
        private Image _outerTrackImg = null!;

        private RectTransform _centerRoot = null!;
        private Image _centerBg = null!;
        private Image _centerBorder = null!;
        private TextMeshProUGUI _centerLabel = null!;
        private float _centerHoverScale = 1f;

        private RectTransform _headerPillRt = null!;
        private TextMeshProUGUI _headerTitle = null!;
        private TextMeshProUGUI _headerStatus = null!;
        private GameObject _ingredientsRowGo = null!;
        private readonly IngredientChip[] _ingredientChips = new IngredientChip[MaxIngredientChips];

        private readonly SlotView[] _pinnedSlots = new SlotView[VRBuildWheelStore.MaxPinnedSlots];
        private readonly SlotView[] _recentSlots = new SlotView[VRBuildWheelStore.MaxMruSlots];
        private readonly List<GroupConstructible> _pinnedBuffer = new List<GroupConstructible>(VRBuildWheelStore.MaxPinnedSlots);
        private readonly List<GroupConstructible> _recentBuffer = new List<GroupConstructible>(VRBuildWheelStore.MaxMruSlots);
        private readonly List<IngredientCount> _ingredientBuffer = new List<IngredientCount>(MaxIngredientChips);
        private readonly Dictionary<Group, int> _ownedCountsBuffer = new Dictionary<Group, int>(32);

        private bool _isOpen;
        private bool _openedByHold;
        private bool _freeCraft;
        private float _openAnimTimer;
        private float _appliedCenterScale = -1f;
        private bool _appliedCenterHover;
        private bool _animSettled;
        private bool _colorsDirty = true;

        // Smooth HMD yaw anchor + instant body turn follow
        private float _anchorYaw;
        private float _wheelVerticalOffset = -0.05f;
        private float _lastPlayerYaw;
        private bool _isFollowingYaw;

        private float _lastRayDist = DefaultWheelDistance;
        private bool _hasValidRay;

        private BuildWheelHoverKind _hoverKind = BuildWheelHoverKind.None;
        private int _hoverIndex = -1;
        private GroupConstructible? _hoveredGroup;
        private bool _infoDirty = true;

        private static VRBuildWheel EnsureInstance()
        {
            if (s_Instance != null)
                return s_Instance;

            s_RootGo = new GameObject("VR_BuildWheel_Canvas", typeof(RectTransform), typeof(Canvas));
            DontDestroyOnLoad(s_RootGo);
            s_Instance = s_RootGo.AddComponent<VRBuildWheel>();
            s_Instance.BuildUi();
            s_RootGo.SetActive(false);
            SceneManager.sceneLoaded += s_Instance.OnSceneLoaded;
            return s_Instance;
        }

        public static bool TryOpen(bool openedByHold)
        {
            var player = VRGameContext.GetActivePlayer();
            if (player == null)
                return false;

            if (!VRBuildWheelStore.HasBuildChipOrFreeCraft(player, out bool freeCraft))
            {
                Managers.GetManager<BaseHudHandler>()?.DisplayCursorText("UI_warn_no_constr_chip", 2f, "", "", false);
                return false;
            }

            var inst = EnsureInstance();
            inst.OpenInternal(player, openedByHold, freeCraft);
            return true;
        }

        public static void SetStickyMode()
        {
            if (s_Instance != null && s_Instance._isOpen && s_Instance._openedByHold)
            {
                s_Instance._openedByHold = false;
                s_Instance._infoDirty = true;
                s_Instance._colorsDirty = true;
            }
        }

        public static bool TryConfirmHovered()
        {
            var inst = s_Instance;
            if (inst == null || !inst._isOpen || inst._hoveredGroup == null)
                return false;

            XRNode domNode = VRControllerManager.DominantNode;
            if (VRBuildWheelStore.TryStartBuilding(inst._hoveredGroup))
            {
                VRHaptics.PulseUiClick(domNode);
                return true;
            }

            VRHaptics.PulseUiRightClick(domNode);
            string label = VRBuildWheelStore.GetDisplayName(inst._hoveredGroup);
            VRWristHud.ShowTaskToast("MISSING RESOURCES", label, isComplete: false);
            return false;
        }

        public static void Close()
        {
            var inst = s_Instance;
            if (inst == null || !inst._isOpen)
                return;

            inst._isOpen = false;
            inst._openedByHold = false;
            inst._isFollowingYaw = false;
            inst._hoverKind = BuildWheelHoverKind.None;
            inst._hoverIndex = -1;
            inst._hoveredGroup = null;
            if (inst._rayLine != null) inst._rayLine.enabled = false;
            VRVirtualCursor.ClearTarget();
            if (s_RootGo != null) s_RootGo.SetActive(false);
        }

        public static void Shutdown()
        {
            if (s_Instance != null)
            {
                SceneManager.sceneLoaded -= s_Instance.OnSceneLoaded;
                Close();
                VRUiOverlayPrimitives.DestroyMaterial(ref s_Instance._panelMat);
                VRUiOverlayPrimitives.DestroyMaterial(ref s_Instance._fontMat);
                s_Instance = null;
            }

            if (s_RootGo != null)
            {
                Destroy(s_RootGo);
                s_RootGo = null;
            }

            DestroyPetal(ref s_InnerPetal);
            DestroyPetal(ref s_OuterPetal);
            VRUiOverlayPrimitives.DestroySprite(ref s_CircleSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_RingSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_InnerTrackSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_OuterTrackSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_StarFilledSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_StarOutlineSprite);
            VRUiOverlayPrimitives.DestroySprite(ref s_GridIconSprite);
        }

        private static void DestroyPetal(ref PetalGeometry? petal)
        {
            if (petal == null)
                return;

            VRUiOverlayPrimitives.DestroySprite(ref petal.FillSprite!);
            VRUiOverlayPrimitives.DestroySprite(ref petal.BorderSprite!);
            petal = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                Close();
                _appliedFont = null;
                VRUiOverlayPrimitives.DestroyMaterial(ref _fontMat);
            }
        }

        private void OnEnable()
        {
            Application.onBeforeRender += OnBeforeRender;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= OnBeforeRender;
        }

        private void OpenInternal(PlayerMainController player, bool openedByHold, bool freeCraft)
        {
            _isOpen = true;
            _openedByHold = openedByHold;
            _freeCraft = freeCraft;
            _openAnimTimer = 0f;
            _centerHoverScale = 1f;
            _appliedCenterScale = 0f;
            _appliedCenterHover = false;
            _animSettled = false;
            _colorsDirty = true;
            _isFollowingYaw = false;
            _hoverKind = BuildWheelHoverKind.None;
            _hoverIndex = -1;
            _hoveredGroup = null;
            _infoDirty = true;

            Camera? cam = VRGameContext.GetActiveCamera();
            if (_canvas != null && cam != null)
            {
                _canvas.worldCamera = cam;
            }

            VRUiOverlayPrimitives.ApplyGameFont(gameObject, ref _appliedFont, ref _fontMat, WheelFontRenderQueue);
            VRLaserPointer.ApplyLaserStyle(_rayLine);

            VRBuildWheelStore.SnapshotInventoryCounts(player, _ownedCountsBuffer);
            VRBuildWheelStore.FillVisiblePinned(_pinnedBuffer);
            VRBuildWheelStore.FillVisibleRecent(_recentBuffer);
            ApplySlots(_pinnedSlots, _pinnedBuffer, isPinnedRing: true);
            ApplySlots(_recentSlots, _recentBuffer, isPinnedRing: false);

            _innerTrackImg.fillAmount = 0f;
            _outerTrackImg.fillAmount = 0f;
            _centerRoot.localScale = Vector3.zero;
            if (_contentRoot != null) _contentRoot.localScale = Vector3.one;

            // Anchor directly in front of player gaze so opening feels centered & ergonomic
            Vector3 headPos = cam != null ? cam.transform.position : player.transform.position + Vector3.up * 1.6f;
            float verticalOffset = -0.05f;
            if (VRControllerManager.TryGetPointerRay(VRControllerManager.DominantNode, out Vector3 rayOrig, out Vector3 rayDir))
            {
                verticalOffset = Mathf.Clamp(rayOrig.y + rayDir.y * 0.25f - headPos.y, -0.22f, 0.08f);
            }

            _wheelVerticalOffset = verticalOffset;
            _lastPlayerYaw = player.transform.eulerAngles.y;

            UpdateAnchorTransform(cam, player, dt: 0f, instant: true, advanceFollow: true);

            gameObject.SetActive(true);
            if (_rayLine != null) _rayLine.enabled = true;

            VRHaptics.PulseUiHover(VRControllerManager.DominantNode);
        }

        private void ApplySlots(SlotView[] views, List<GroupConstructible> groups, bool isPinnedRing)
        {
            for (int i = 0; i < views.Length; i++)
            {
                SlotView v = views[i];
                v.HoverScale = 1f;
                v.AppliedScale = 0f;
                v.AppliedAlpha = 0f;
                v.AppliedHover = false;
                v.Root.localScale = Vector3.zero;
                v.CanvasGroup.alpha = 0f;

                if (i < groups.Count)
                {
                    GroupConstructible gc = groups[i];
                    v.Group = gc;
                    v.CanCraft = VRBuildWheelStore.CanConstructFromSnapshot(gc, _freeCraft, _ownedCountsBuffer);
                    v.DisplayName = VRBuildWheelStore.GetDisplayName(gc);

                    v.IconImg.enabled = true;
                    v.IconImg.sprite = gc.GetImage();
                    v.IconImg.color = v.CanCraft ? Color.white : new Color(1f, 0.55f, 0.55f, 0.48f);

                    v.BgImg.color = isPinnedRing ? ColGoldBg : ColCardBg;
                    v.BorderImg.color = v.CanCraft
                        ? (isPinnedRing ? ColGold : ColCyan)
                        : ColMissing;

                    if (v.StarBgImg != null)
                        v.StarBgImg.color = new Color(1f, 0.80f, 0.24f, 0.22f);
                    if (v.StarPipImg != null)
                        v.StarPipImg.enabled = true;
                }
                else
                {
                    v.Group = null;
                    v.CanCraft = false;
                    v.DisplayName = string.Empty;

                    v.IconImg.enabled = false;
                    v.IconImg.sprite = null;

                    v.BgImg.color = ColEmptyBg;
                    v.BorderImg.color = isPinnedRing ? ColGoldDim : ColCyanDim;

                    if (v.StarBgImg != null)
                        v.StarBgImg.color = new Color(1f, 0.78f, 0.22f, 0.28f);
                    if (v.StarPipImg != null)
                        v.StarPipImg.enabled = false;
                }
            }
        }

        private void UpdateAnchorTransform(Camera? cam, PlayerMainController? player, float dt, bool instant, bool advanceFollow)
        {
            if (cam == null)
                return;

            Vector3 headPos = cam.transform.position;
            Vector3 headFwd = cam.transform.forward;
            float headYaw = Mathf.Atan2(headFwd.x, headFwd.z) * Mathf.Rad2Deg;

            if (advanceFollow)
            {
                // Snap/Smooth Turn rotates the wheel instantaneously with the player body (zero lag)
                if (player != null)
                {
                    float curPlayerYaw = player.transform.eulerAngles.y;
                    float playerYawDelta = Mathf.DeltaAngle(_lastPlayerYaw, curPlayerYaw);
                    _lastPlayerYaw = curPlayerYaw;
                    if (!instant && Mathf.Abs(playerYawDelta) > 0.001f)
                    {
                        _anchorYaw += playerYawDelta;
                    }
                }

                if (instant)
                {
                    _anchorYaw = headYaw;
                    _isFollowingYaw = false;
                }
                else
                {
                    float yawDiff = Mathf.DeltaAngle(_anchorYaw, headYaw);
                    if (Mathf.Abs(yawDiff) > FollowStartDeadzoneDeg)
                    {
                        _isFollowingYaw = true;
                    }

                    if (_isFollowingYaw)
                    {
                        float t = 1f - Mathf.Exp(-FollowYawSpeed * dt);
                        _anchorYaw = Mathf.LerpAngle(_anchorYaw, headYaw, t);
                        if (Mathf.Abs(Mathf.DeltaAngle(_anchorYaw, headYaw)) <= FollowStopEpsilonDeg)
                        {
                            _anchorYaw = headYaw;
                            _isFollowingYaw = false;
                        }
                    }
                }
            }

            Vector3 fwdFlat = Quaternion.Euler(0f, _anchorYaw, 0f) * Vector3.forward;
            Vector3 worldPos = headPos + fwdFlat * DefaultWheelDistance + Vector3.up * _wheelVerticalOffset;

            Vector3 lookDir = worldPos - headPos;
            if (lookDir.sqrMagnitude < 0.0001f) lookDir = fwdFlat;
            Quaternion worldRot = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
            transform.SetPositionAndRotation(worldPos, worldRot);
        }

        private void LateUpdate()
        {
            if (!_isOpen)
                return;

            if (VRManager.IsShuttingDown || VRManager.IsQuitting)
            {
                Close();
                return;
            }

            float dt = Time.unscaledDeltaTime;
            var cam = VRGameContext.GetActiveCamera();
            var player = VRGameContext.GetActivePlayer();

            if (_canvas != null && cam != null && _canvas.worldCamera != cam)
            {
                _canvas.worldCamera = cam;
            }

            UpdateAnchorTransform(cam, player, dt, instant: false, advanceFollow: true);

            if (_openAnimTimer < 1f)
            {
                _openAnimTimer = Mathf.Min(1f, _openAnimTimer + dt / OpenAnimDuration);
            }

            _hasValidRay = VRControllerManager.TryGetPointerRay(VRControllerManager.DominantNode, out Vector3 rayOrig, out Vector3 rayDir);
            Vector2 hitLocalPt = Vector2.zero;
            Vector3 hitWorldPt = Vector3.zero;
            bool hitPlane = false;

            if (_hasValidRay)
            {
                Plane plane = new Plane(-transform.forward, transform.position);
                Ray ray = new Ray(rayOrig, rayDir);
                if (plane.Raycast(ray, out float enter) && enter > 0.02f)
                {
                    hitWorldPt = ray.GetPoint(enter);
                    hitLocalPt = (Vector2)transform.InverseTransformPoint(hitWorldPt);
                    _lastRayDist = Mathf.Min(enter, 1.5f);
                    hitPlane = true;
                }
                else
                {
                    _lastRayDist = DefaultWheelDistance;
                }

                if (_rayLine != null)
                {
                    _rayLine.enabled = true;
                    _rayLine.SetPosition(0, rayOrig);
                    _rayLine.SetPosition(1, rayOrig + rayDir * _lastRayDist);
                }
            }
            else if (_rayLine != null)
            {
                _rayLine.enabled = false;
            }

            // Reuse native VRVirtualCursor reticle so pointing matches the rest of the mod
            bool showCursor = hitPlane && _canvas != null &&
                              hitLocalPt.sqrMagnitude <= (OuterLimitRadius + 45f) * (OuterLimitRadius + 45f);
            if (showCursor)
            {
                VRVirtualCursor.SetTarget(_canvas!, hitWorldPt);
            }
            else
            {
                VRVirtualCursor.ClearTarget();
            }

            EvaluateHover(hitPlane, hitLocalPt);
            UpdateVisuals(dt);
        }

        private void OnBeforeRender()
        {
            if (!_isOpen)
                return;

            // Keep position & beam locked to the latest pre-render HMD/hand pose (zero swim/lag)
            UpdateAnchorTransform(VRGameContext.GetActiveCamera(), null, 0f, instant: false, advanceFollow: false);

            if (_rayLine != null && _rayLine.enabled && _hasValidRay &&
                VRControllerManager.TryGetPointerRay(VRControllerManager.DominantNode, out Vector3 rayOrig, out Vector3 rayDir))
            {
                _rayLine.SetPosition(0, rayOrig);
                _rayLine.SetPosition(1, rayOrig + rayDir * _lastRayDist);
            }
        }

        private void EvaluateHover(bool hitPlane, Vector2 localPt)
        {
            BuildWheelHoverKind newKind = BuildWheelHoverKind.None;
            int newIdx = -1;
            GroupConstructible? newGroup = null;

            if (hitPlane)
            {
                float r = localPt.magnitude;
                if (r <= CenterRadius)
                {
                    newKind = BuildWheelHoverKind.CenterMenu;
                }
                else if (r <= OuterLimitRadius)
                {
                    float angleDeg = Mathf.Atan2(localPt.y, localPt.x) * Mathf.Rad2Deg;
                    float cwFromTop = Mathf.Repeat(90f - angleDeg, 360f);
                    int sector = Mathf.FloorToInt((cwFromTop + 30f) / 60f) % 6;

                    if (r <= RingSplitRadius)
                    {
                        var candidate = _pinnedSlots[sector].Group;
                        if (candidate != null)
                        {
                            newKind = BuildWheelHoverKind.Pinned;
                            newIdx = sector;
                            newGroup = candidate;
                        }
                    }
                    else
                    {
                        var candidate = _recentSlots[sector].Group;
                        if (candidate != null)
                        {
                            newKind = BuildWheelHoverKind.Recent;
                            newIdx = sector;
                            newGroup = candidate;
                        }
                    }
                }
            }

            if (newKind != _hoverKind || newIdx != _hoverIndex)
            {
                _hoverKind = newKind;
                _hoverIndex = newIdx;
                _hoveredGroup = newGroup;
                _infoDirty = true;
                _colorsDirty = true;

                if (newKind != BuildWheelHoverKind.None &&
                    !(newKind == BuildWheelHoverKind.CenterMenu && _openedByHold))
                {
                    VRHaptics.PulseUiHover(VRControllerManager.DominantNode);
                }
            }
        }

        private void UpdateVisuals(float dt)
        {
            float lerpFactor = Mathf.Clamp01(dt * 18f);

            if (!_animSettled)
            {
                _innerTrackImg.fillAmount = Mathf.Clamp01(_openAnimTimer / RingSweepSpan);
                _outerTrackImg.fillAmount = Mathf.Clamp01((_openAnimTimer - OuterRingDelay) / RingSweepSpan);
            }

            UpdateSlotGroupVisuals(_pinnedSlots, BuildWheelHoverKind.Pinned, isPinnedRing: true, ringDelay: 0f, lerpFactor);
            UpdateSlotGroupVisuals(_recentSlots, BuildWheelHoverKind.Recent, isPinnedRing: false, ringDelay: OuterRingDelay, lerpFactor);

            bool centerHover = _hoverKind == BuildWheelHoverKind.CenterMenu && !_openedByHold;
            float targetCenterScale = centerHover ? 1.10f : 1.0f;
            _centerHoverScale = Mathf.Lerp(_centerHoverScale, targetCenterScale, lerpFactor);
            if (Mathf.Abs(_centerHoverScale - targetCenterScale) < 0.0005f)
            {
                _centerHoverScale = targetCenterScale;
            }

            float centerReveal = _animSettled ? 1f : EaseOutBack(Mathf.Clamp01(_openAnimTimer / 0.35f));
            float finalCenterScale = _centerHoverScale * centerReveal;
            if (Mathf.Abs(_appliedCenterScale - finalCenterScale) > 0.0005f)
            {
                _appliedCenterScale = finalCenterScale;
                _centerRoot.localScale = Vector3.one * finalCenterScale;
            }

            if (_colorsDirty || _appliedCenterHover != centerHover)
            {
                _appliedCenterHover = centerHover;
                _centerBg.color = centerHover ? ColSlotHover : ColCardBg;
                _centerBorder.color = centerHover ? Color.white : (_openedByHold ? ColCyanDim : ColCyan);
            }

            if (_infoDirty)
            {
                _infoDirty = false;
                RefreshHeaderAndIngredients();
            }

            _colorsDirty = false;
            if (!_animSettled && _openAnimTimer >= 1f)
            {
                _animSettled = true;
            }
        }

        private void UpdateSlotGroupVisuals(SlotView[] views, BuildWheelHoverKind ringKind, bool isPinnedRing, float ringDelay, float lerpFactor)
        {
            int count = views.Length;
            for (int i = 0; i < count; i++)
            {
                SlotView v = views[i];
                bool isHovered = _hoverKind == ringKind && _hoverIndex == i && v.Group != null;
                float targetHoverScale = isHovered ? 1.055f : 1.0f;
                v.HoverScale = Mathf.Lerp(v.HoverScale, targetHoverScale, lerpFactor);
                if (Mathf.Abs(v.HoverScale - targetHoverScale) < 0.0005f)
                {
                    v.HoverScale = targetHoverScale;
                }

                float revealScale;
                float targetAlpha;
                if (_animSettled)
                {
                    revealScale = 1f;
                    targetAlpha = 1f;
                }
                else
                {
                    float slotStart = ringDelay + ((float)i / count) * RingSweepSpan;
                    float slotT = Mathf.Clamp01((_openAnimTimer - slotStart) / SlotPopSpan);
                    revealScale = slotT <= 0f ? 0f : EaseOutBack(slotT);
                    targetAlpha = Mathf.Clamp01(slotT * 1.4f);
                }

                if (Mathf.Abs(v.AppliedAlpha - targetAlpha) > 0.0005f)
                {
                    v.AppliedAlpha = targetAlpha;
                    v.CanvasGroup.alpha = targetAlpha;
                }

                float finalScale = v.HoverScale * revealScale;
                if (Mathf.Abs(v.AppliedScale - finalScale) > 0.0005f)
                {
                    v.AppliedScale = finalScale;
                    v.Root.localScale = Vector3.one * finalScale;
                }

                if (v.Group == null || (!_colorsDirty && v.AppliedHover == isHovered))
                    continue;

                v.AppliedHover = isHovered;
                if (isHovered)
                {
                    v.BgImg.color = isPinnedRing ? ColSlotHoverGold : ColSlotHover;
                    v.BorderImg.color = v.CanCraft ? Color.white : ColMissing;
                }
                else
                {
                    v.BgImg.color = isPinnedRing ? ColGoldBg : ColCardBg;
                    v.BorderImg.color = v.CanCraft ? (isPinnedRing ? ColGold : ColCyan) : ColMissing;
                }
            }
        }

        private static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1f;
            float u = t - 1f;
            return 1f + c3 * u * u * u + c1 * u * u;
        }

        private void RefreshHeaderAndIngredients()
        {
            _centerLabel.text = _openedByHold ? "HOLD\nOPEN" : "FULL\nMENU";

            if ((_hoverKind == BuildWheelHoverKind.Pinned || _hoverKind == BuildWheelHoverKind.Recent) && _hoverIndex >= 0)
            {
                SlotView v = _hoverKind == BuildWheelHoverKind.Pinned ? _pinnedSlots[_hoverIndex] : _recentSlots[_hoverIndex];
                string tag = _hoverKind == BuildWheelHoverKind.Pinned ? "PINNED" : "RECENT";
                _headerTitle.text = v.DisplayName;

                if (!v.CanCraft)
                {
                    _headerStatus.text = $"{tag}  •  MISSING RESOURCES";
                    _headerStatus.color = ColMissing;
                }
                else
                {
                    string actionHint = _openedByHold
                        ? VRInputMarkup.Format("RELEASE {vr:btn_x} TO BUILD")
                        : VRInputMarkup.Format("{vr:dom_trigger} TO BUILD");
                    _headerStatus.text = _freeCraft
                        ? $"{tag}  •  FREE CRAFT  •  {actionHint}"
                        : $"{tag}  •  {actionHint}";
                    _headerStatus.color = _hoverKind == BuildWheelHoverKind.Pinned ? ColGold : ColReady;
                }

                PopulateIngredientChips(v.Group);
            }
            else if (_hoverKind == BuildWheelHoverKind.CenterMenu)
            {
                HideIngredientChips();
                if (_openedByHold)
                {
                    _headerTitle.text = "BUILD WHEEL";
                    _headerStatus.text = VRInputMarkup.Format("RELEASE {vr:btn_x} TO KEEP OPEN");
                    _headerStatus.color = VRUiOverlayPrimitives.ColTextDim;
                }
                else
                {
                    _headerTitle.text = "FULL BUILD MENU";
                    _headerStatus.text = VRInputMarkup.Format("{vr:dom_trigger} TO OPEN");
                    _headerStatus.color = ColCyan;
                }
            }
            else
            {
                HideIngredientChips();
                _headerTitle.text = "BUILD WHEEL";
                _headerStatus.text = _openedByHold
                    ? VRInputMarkup.Format("POINT AT PETAL & RELEASE {vr:btn_x}  •  CENTER KEEPS OPEN")
                    : VRInputMarkup.Format("{vr:dom_trigger}: BUILD  •  {vr:dom_grip} / {vr:btn_b} / {vr:btn_x}: CLOSE");
                _headerStatus.color = VRUiOverlayPrimitives.ColTextDim;
            }
        }

        private void PopulateIngredientChips(GroupConstructible? group)
        {
            VRBuildWheelStore.FillIngredientCounts(group, _ownedCountsBuffer, _ingredientBuffer);
            bool freeCraft = _freeCraft;
            int total = _ingredientBuffer.Count;
            if (total == 0)
            {
                HideIngredientChips();
                return;
            }

            _ingredientsRowGo.SetActive(true);
            _headerPillRt.sizeDelta = new Vector2(540f, 118f);
            _headerTitle.rectTransform.anchoredPosition = new Vector2(0f, 38f);
            _headerStatus.rectTransform.anchoredPosition = new Vector2(0f, 9f);

            int displayCount = Mathf.Min(total, MaxIngredientChips);
            bool hasOverflow = total > MaxIngredientChips;

            const float chipW = 56f;
            const float chipGap = 4f;
            float totalW = displayCount * chipW + (displayCount - 1) * chipGap;
            float startX = -totalW * 0.5f + chipW * 0.5f;

            for (int i = 0; i < MaxIngredientChips; i++)
            {
                IngredientChip chip = _ingredientChips[i];
                if (i >= displayCount)
                {
                    chip.Root.SetActive(false);
                    continue;
                }

                chip.Root.SetActive(true);
                chip.Rect.anchoredPosition = new Vector2(startX + i * (chipW + chipGap), 0f);

                if (hasOverflow && i == MaxIngredientChips - 1)
                {
                    chip.IconImg.enabled = false;
                    chip.BgImg.color = ColCardBg;
                    chip.CountText.rectTransform.anchoredPosition = Vector2.zero;
                    chip.CountText.rectTransform.sizeDelta = new Vector2(50f, 26f);
                    chip.CountText.color = VRUiOverlayPrimitives.ColTextDim;
                    chip.CountText.text = $"+{total - (MaxIngredientChips - 1)}";
                    continue;
                }

                IngredientCount entry = _ingredientBuffer[i];
                bool ok = freeCraft || entry.IsSatisfied;

                chip.IconImg.enabled = true;
                chip.IconImg.sprite = entry.Group.GetImage();
                chip.IconImg.color = ok ? Color.white : new Color(1f, 0.72f, 0.72f, 0.90f);

                chip.BgImg.color = ok ? ColOkBg : ColMissingBg;
                chip.CountText.rectTransform.anchoredPosition = new Vector2(12f, 0f);
                chip.CountText.rectTransform.sizeDelta = new Vector2(30f, 26f);
                chip.CountText.color = ok ? ColReady : ColMissing;
                chip.CountText.text = freeCraft ? $"{entry.Required}" : $"{entry.Owned}/{entry.Required}";
            }
        }

        private void HideIngredientChips()
        {
            _ingredientsRowGo.SetActive(false);
            _headerPillRt.sizeDelta = new Vector2(540f, 76f);
            _headerTitle.rectTransform.anchoredPosition = new Vector2(0f, 16f);
            _headerStatus.rectTransform.anchoredPosition = new Vector2(0f, -16f);
        }

        private void BuildUi()
        {
            EnsureWheelSprites();

            _panelMat = VRUiOverlayPrimitives.CreatePanelMaterial(WheelRenderQueue);

            _canvas = GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.sortingLayerID = 0;
            _canvas.sortingOrder = WheelSortingOrder;
            gameObject.layer = VRUiOverlayPrimitives.UiLayer;

            var rt = GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(CanvasSize, CanvasSize);
            rt.localScale = Vector3.one * CanvasScale;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(transform, false);
            contentGo.layer = VRUiOverlayPrimitives.UiLayer;
            _contentRoot = contentGo.GetComponent<RectTransform>();
            VRUiOverlayPrimitives.StretchFill(_contentRoot);

            // Radial sweep accent rings underneath petals (0 -> 360 clockwise reveal)
            _innerTrackImg = CreateRingBackdrop("InnerTrackRing", s_InnerTrackSprite, ComputeTrackDiameter(InnerTrackMidRadius, InnerTrackStrokePx), new Color(1f, 0.78f, 0.22f, 0.26f));
            _outerTrackImg = CreateRingBackdrop("OuterTrackRing", s_OuterTrackSprite, ComputeTrackDiameter(OuterTrackMidRadius, OuterTrackStrokePx), new Color(0.24f, 0.78f, 0.98f, 0.22f));

            // 6 Inner Petals (Level 1 — Pinned with gold star watermark)
            for (int i = 0; i < _pinnedSlots.Length; i++)
            {
                _pinnedSlots[i] = CreatePetalSlot($"Pinned_{i}", s_InnerPetal!, 48f, i, isPinnedRing: true);
            }

            // 6 Outer Petals (Level 2 — Recent MRU)
            for (int i = 0; i < _recentSlots.Length; i++)
            {
                _recentSlots[i] = CreatePetalSlot($"Recent_{i}", s_OuterPetal!, 56f, i, isPinnedRing: false);
            }

            // Small ring labels seated neatly at bottom-edge clearance of hub / top ring
            var pinnedLabel = VRUiOverlayPrimitives.CreateText(
                _contentRoot, "PinnedTag", "PINNED", 11f, TextAlignmentOptions.Center, ColGold);
            pinnedLabel.rectTransform.anchoredPosition = new Vector2(0f, 64f);
            pinnedLabel.rectTransform.sizeDelta = new Vector2(84f, 18f);

            var recentLabel = VRUiOverlayPrimitives.CreateText(
                _contentRoot, "RecentTag", "RECENT", 11f, TextAlignmentOptions.Center, ColCyan);
            recentLabel.rectTransform.anchoredPosition = new Vector2(0f, RingSplitRadius);
            recentLabel.rectTransform.sizeDelta = new Vector2(84f, 18f);

            // Center Hub (Full Construction Menu button / neutral deadzone)
            _centerBg = VRUiOverlayPrimitives.CreateImage(_contentRoot, "CenterHub", s_CircleSprite, ColCardBg, _panelMat, raycastTarget: false);
            _centerRoot = _centerBg.rectTransform;
            _centerRoot.sizeDelta = new Vector2(104f, 104f);

            _centerBorder = VRUiOverlayPrimitives.CreateImage(_centerRoot, "Border", s_RingSprite, ColCyan, _panelMat, raycastTarget: false);
            _centerBorder.rectTransform.sizeDelta = new Vector2(106f, 106f);

            var gridImg = VRUiOverlayPrimitives.CreateImage(_centerRoot, "GridIcon", s_GridIconSprite, ColCyan, _panelMat, raycastTarget: false);
            gridImg.rectTransform.anchoredPosition = new Vector2(0f, 14f);
            gridImg.rectTransform.sizeDelta = new Vector2(28f, 28f);

            _centerLabel = VRUiOverlayPrimitives.CreateText(
                _centerRoot, "Label", "FULL\nMENU", 12.5f, TextAlignmentOptions.Center, VRUiOverlayPrimitives.ColTextMain);
            _centerLabel.rectTransform.anchoredPosition = new Vector2(0f, -18f);
            _centerLabel.rectTransform.sizeDelta = new Vector2(90f, 34f);
            _centerLabel.lineSpacing = -10f;

            // Top floating info pill (name + status + live recipe ingredient icons)
            var headerBg = VRUiOverlayPrimitives.CreateImage(
                _contentRoot, "HeaderPill", VRUiOverlayPrimitives.PanelSprite, new Color(0.055f, 0.085f, 0.135f, 0.94f), _panelMat, raycastTarget: false);
            _headerPillRt = headerBg.rectTransform;
            _headerPillRt.anchoredPosition = new Vector2(0f, 352f);
            _headerPillRt.sizeDelta = new Vector2(540f, 76f);

            _headerTitle = VRUiOverlayPrimitives.CreateText(
                headerBg.transform, "Title", "BUILD WHEEL", 21f, TextAlignmentOptions.Center, VRUiOverlayPrimitives.ColTextMain);
            _headerTitle.rectTransform.anchoredPosition = new Vector2(0f, 16f);
            _headerTitle.rectTransform.sizeDelta = new Vector2(512f, 28f);
            _headerTitle.overflowMode = TextOverflowModes.Ellipsis;
            _headerTitle.textWrappingMode = TextWrappingModes.NoWrap;

            _headerStatus = VRUiOverlayPrimitives.CreateText(
                headerBg.transform, "Status", string.Empty, 16.5f, TextAlignmentOptions.Center, VRUiOverlayPrimitives.ColTextDim);
            _headerStatus.rectTransform.anchoredPosition = new Vector2(0f, -16f);
            _headerStatus.rectTransform.sizeDelta = new Vector2(512f, 28f);
            _headerStatus.enableAutoSizing = true;
            _headerStatus.fontSizeMin = 13f;
            _headerStatus.fontSizeMax = 16.5f;
            _headerStatus.overflowMode = TextOverflowModes.Ellipsis;
            _headerStatus.textWrappingMode = TextWrappingModes.NoWrap;

            _ingredientsRowGo = new GameObject("IngredientsRow", typeof(RectTransform));
            _ingredientsRowGo.transform.SetParent(headerBg.transform, false);
            _ingredientsRowGo.layer = VRUiOverlayPrimitives.UiLayer;
            var ingRowRt = _ingredientsRowGo.GetComponent<RectTransform>();
            ingRowRt.anchoredPosition = new Vector2(0f, -30f);
            ingRowRt.sizeDelta = new Vector2(480f, 38f);

            for (int i = 0; i < MaxIngredientChips; i++)
            {
                _ingredientChips[i] = CreateIngredientChip(_ingredientsRowGo.transform, $"Ing_{i}");
            }
            _ingredientsRowGo.SetActive(false);

            // Pointer ray reusing VRLaserPointer's shared configuration, material & widths
            _rayLine = VRLaserPointer.ConfigureLaserLineRenderer(gameObject, WheelRaySortingOrder);
            _rayLine.enabled = false;
        }

        private Image CreateRingBackdrop(string name, Sprite? sprite, float diameter, Color color)
        {
            var img = VRUiOverlayPrimitives.CreateImage(_contentRoot!, name, sprite, color, _panelMat, raycastTarget: false);
            img.rectTransform.sizeDelta = new Vector2(diameter, diameter);
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Radial360;
            img.fillOrigin = (int)Image.Origin360.Top;
            img.fillClockwise = true;
            img.fillAmount = 1f;
            return img;
        }

        private IngredientChip CreateIngredientChip(Transform parent, string name)
        {
            var bg = VRUiOverlayPrimitives.CreateImage(parent, name, VRUiOverlayPrimitives.PanelSprite, ColOkBg, _panelMat, raycastTarget: false);
            bg.rectTransform.sizeDelta = new Vector2(56f, 34f);

            var icon = VRUiOverlayPrimitives.CreateImage(bg.transform, "Icon", null, Color.white, _panelMat, raycastTarget: false);
            icon.rectTransform.anchoredPosition = new Vector2(-13f, 0f);
            icon.rectTransform.sizeDelta = new Vector2(24f, 24f);
            icon.preserveAspect = true;

            var txt = VRUiOverlayPrimitives.CreateText(bg.transform, "Count", string.Empty, 12f, TextAlignmentOptions.Center, ColReady);
            txt.rectTransform.anchoredPosition = new Vector2(12f, 0f);
            txt.rectTransform.sizeDelta = new Vector2(30f, 26f);
            txt.enableAutoSizing = true;
            txt.fontSizeMin = 9f;
            txt.fontSizeMax = 12.5f;
            txt.textWrappingMode = TextWrappingModes.NoWrap;

            bg.gameObject.SetActive(false);
            return new IngredientChip
            {
                Root = bg.gameObject,
                Rect = bg.rectTransform,
                BgImg = bg,
                IconImg = icon,
                CountText = txt
            };
        }

        private SlotView CreatePetalSlot(string name, PetalGeometry geom, float iconSize, int index, bool isPinnedRing)
        {
            float rotDeg = -index * 60f;

            var rootGo = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            rootGo.transform.SetParent(_contentRoot, false);
            rootGo.layer = VRUiOverlayPrimitives.UiLayer;

            var rootRt = rootGo.GetComponent<RectTransform>();
            rootRt.anchoredPosition = Vector2.zero;
            rootRt.sizeDelta = Vector2.zero;
            rootRt.localRotation = Quaternion.Euler(0f, 0f, rotDeg);

            var canvasGroup = rootGo.GetComponent<CanvasGroup>();
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;

            var bg = VRUiOverlayPrimitives.CreateImage(rootRt, "Fill", geom.FillSprite, ColEmptyBg, _panelMat, raycastTarget: false);
            bg.rectTransform.pivot = new Vector2(0.5f, geom.PivotY);
            bg.rectTransform.anchoredPosition = Vector2.zero;
            bg.rectTransform.sizeDelta = geom.Size;

            var border = VRUiOverlayPrimitives.CreateImage(rootRt, "Border", geom.BorderSprite, isPinnedRing ? ColGoldDim : ColCyanDim, _panelMat, raycastTarget: false);
            border.rectTransform.pivot = new Vector2(0.5f, geom.PivotY);
            border.rectTransform.anchoredPosition = Vector2.zero;
            border.rectTransform.sizeDelta = geom.Size;

            // Counter-rotate icon anchor so every building sprite & star stays perfectly upright
            var anchorGo = new GameObject("IconAnchor", typeof(RectTransform));
            anchorGo.transform.SetParent(rootRt, false);
            anchorGo.layer = VRUiOverlayPrimitives.UiLayer;
            var anchorRt = anchorGo.GetComponent<RectTransform>();
            anchorRt.anchoredPosition = new Vector2(0f, geom.MidRadius);
            anchorRt.sizeDelta = new Vector2(iconSize, iconSize);
            anchorRt.localRotation = Quaternion.Euler(0f, 0f, -rotDeg);

            Image? starBg = null;
            Image? starPip = null;
            if (isPinnedRing)
            {
                starBg = VRUiOverlayPrimitives.CreateImage(anchorRt, "StarBg", s_StarFilledSprite, new Color(1f, 0.78f, 0.22f, 0.28f), _panelMat, raycastTarget: false);
                starBg.rectTransform.sizeDelta = new Vector2(iconSize * 1.18f, iconSize * 1.18f);
            }

            var icon = VRUiOverlayPrimitives.CreateImage(anchorRt, "Icon", null, Color.white, _panelMat, raycastTarget: false);
            icon.rectTransform.sizeDelta = new Vector2(iconSize, iconSize);
            icon.preserveAspect = true;
            icon.enabled = false;

            if (isPinnedRing)
            {
                starPip = VRUiOverlayPrimitives.CreateImage(anchorRt, "StarPip", s_StarFilledSprite, ColGold, _panelMat, raycastTarget: false);
                starPip.rectTransform.anchoredPosition = new Vector2(iconSize * 0.44f, iconSize * 0.38f);
                starPip.rectTransform.sizeDelta = new Vector2(18f, 18f);
                starPip.enabled = false;
            }

            return new SlotView
            {
                Root = rootRt,
                CanvasGroup = canvasGroup,
                BgImg = bg,
                BorderImg = border,
                StarBgImg = starBg,
                StarPipImg = starPip,
                IconImg = icon
            };
        }

        private static float ComputeTrackDiameter(float midRadius, float strokePx) =>
            ((midRadius + strokePx * 0.5f) / DiscSpriteOuterNormR) * 2f;

        private static float ComputeTrackThickness(float midRadius, float strokePx) =>
            strokePx / ComputeTrackDiameter(midRadius, strokePx);

        private static void EnsureWheelSprites()
        {
            _ = CircleSprite;
            _ = StarFilledSprite;
            s_RingSprite ??= VRUiOverlayPrimitives.CreateDiscSprite(128, filled: false, thickness: 0.08f, outerNormR: DiscSpriteOuterNormR);
            s_InnerTrackSprite ??= VRUiOverlayPrimitives.CreateDiscSprite(256, filled: false, thickness: ComputeTrackThickness(InnerTrackMidRadius, InnerTrackStrokePx), outerNormR: DiscSpriteOuterNormR);
            s_OuterTrackSprite ??= VRUiOverlayPrimitives.CreateDiscSprite(384, filled: false, thickness: ComputeTrackThickness(OuterTrackMidRadius, OuterTrackStrokePx), outerNormR: DiscSpriteOuterNormR);
            s_GridIconSprite ??= CreateGridIconSprite(64);
            s_InnerPetal ??= CreatePetalGeometry(InnerPetalRIn, InnerPetalROut, InnerPetalHalfAngDeg, PetalCornerR, PetalBorderPx, PetalPadPx);
            s_OuterPetal ??= CreatePetalGeometry(OuterPetalRIn, OuterPetalROut, OuterPetalHalfAngDeg, PetalCornerR, PetalBorderPx, PetalPadPx);
        }

        private static PetalGeometry CreatePetalGeometry(float rIn, float rOut, float halfAngDeg, float cornerR, float borderPx, float pad)
        {
            float halfRad = halfAngDeg * Mathf.Deg2Rad;
            float sinA = Mathf.Sin(halfRad);
            float cosA = Mathf.Cos(halfRad);

            float minY = rIn * cosA - pad;
            float maxY = rOut + pad;
            float maxX = rOut * sinA + pad;
            float boxW = maxX * 2f;
            float boxH = maxY - minY;

            // Supersample for razor-sharp curved edges on headsets
            const int maxDim = 320;
            float scale = maxDim / Mathf.Max(boxW, boxH);
            int texW = Mathf.Max(32, Mathf.RoundToInt(boxW * scale));
            int texH = Mathf.Max(32, Mathf.RoundToInt(boxH * scale));
            float aa = 1.6f / scale;

            var fillTex = new Texture2D(texW, texH, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var borderTex = new Texture2D(texW, texH, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            var fillPixels = new Color32[texW * texH];
            var borderPixels = new Color32[texW * texH];

            float rInS = rIn + cornerR;
            float rOutS = rOut - cornerR;
            float halfBorder = borderPx * 0.5f;
            int halfW = (texW + 1) / 2;

            for (int y = 0; y < texH; y++)
            {
                float py = minY + ((y + 0.5f) / texH) * boxH;
                int row = y * texW;
                for (int x = 0; x < halfW; x++)
                {
                    float px = Mathf.Abs(-maxX + ((x + 0.5f) / texW) * boxW);
                    float r = Mathf.Sqrt(px * px + py * py);

                    float dRadial = Mathf.Max(rInS - r, r - rOutS);
                    float dAngle = (px * cosA - py * sinA) + cornerR;

                    float ox = Mathf.Max(dRadial, 0f);
                    float oy = Mathf.Max(dAngle, 0f);
                    float sd = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(dRadial, dAngle), 0f) - cornerR;

                    byte fillA = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - sd / aa) * 255f);
                    float borderSd = Mathf.Abs(sd + halfBorder) - halfBorder;
                    byte borderA = (byte)Mathf.RoundToInt(Mathf.Clamp01(0.5f - borderSd / aa) * 255f);

                    int mx = texW - 1 - x;
                    if (fillA > 0)
                    {
                        var fc = new Color32(255, 255, 255, fillA);
                        fillPixels[row + x] = fc;
                        fillPixels[row + mx] = fc;
                    }
                    if (borderA > 0)
                    {
                        var bc = new Color32(255, 255, 255, borderA);
                        borderPixels[row + x] = bc;
                        borderPixels[row + mx] = bc;
                    }
                }
            }

            fillTex.SetPixels32(fillPixels);
            fillTex.Apply(false, makeNoLongerReadable: true);
            borderTex.SetPixels32(borderPixels);
            borderTex.Apply(false, makeNoLongerReadable: true);

            var fillSprite = Sprite.Create(fillTex, new Rect(0, 0, texW, texH), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            fillSprite.hideFlags = HideFlags.HideAndDontSave;

            var borderSprite = Sprite.Create(borderTex, new Rect(0, 0, texW, texH), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            borderSprite.hideFlags = HideFlags.HideAndDontSave;

            return new PetalGeometry
            {
                FillSprite = fillSprite,
                BorderSprite = borderSprite,
                Size = new Vector2(boxW, boxH),
                PivotY = -minY / boxH,
                MidRadius = (rIn + rOut) * 0.5f
            };
        }

        private static Sprite CreateStarSprite(int size, bool filled)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            Vector2[] verts = new Vector2[10];
            const float outerR = 0.88f;
            const float innerR = 0.37f;
            for (int i = 0; i < 10; i++)
            {
                float ang = (90f + i * 36f) * Mathf.Deg2Rad;
                float r = (i % 2 == 0) ? outerR : innerR;
                verts[i] = new Vector2(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r);
            }

            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float aa = 2.5f / size;
            const float halfStroke = 0.068f;
            int halfCount = (size + 1) / 2;

            for (int y = 0; y < size; y++)
            {
                float py = (y - half) / half;
                int row = y * size;
                for (int x = 0; x < halfCount; x++)
                {
                    float px = (x - half) / half;
                    Vector2 p = new Vector2(px, py);

                    float minDistSq = float.MaxValue;
                    bool inside = false;
                    for (int i = 0, j = 9; i < 10; j = i++)
                    {
                        Vector2 a = verts[j];
                        Vector2 b = verts[i];

                        if (((a.y > py) != (b.y > py)) &&
                            (px < (b.x - a.x) * (py - a.y) / (b.y - a.y + 1e-6f) + a.x))
                        {
                            inside = !inside;
                        }

                        Vector2 ab = b - a;
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
                        Vector2 diff = p - (a + ab * t);
                        float dSq = diff.sqrMagnitude;
                        if (dSq < minDistSq) minDistSq = dSq;
                    }

                    float sd = (inside ? -1f : 1f) * Mathf.Sqrt(minDistSq);
                    float alpha = filled
                        ? Mathf.Clamp01(0.5f - sd / aa)
                        : Mathf.Clamp01(0.5f - (Mathf.Abs(sd) - halfStroke) / aa);

                    byte aByte = (byte)Mathf.RoundToInt(alpha * 255f);
                    if (aByte == 0)
                        continue;

                    var c = new Color32(255, 255, 255, aByte);
                    int mx = size - 1 - x;
                    pixels[row + x] = c;
                    pixels[row + mx] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, makeNoLongerReadable: true);
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }

        private static Sprite CreateGridIconSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            var pixels = new Color32[size * size];
            var white = new Color32(255, 255, 255, 255);
            int cell = size / 3;
            for (int y = 0; y < size; y++)
            {
                int gy = (y * 3) / size;
                int ly = y - (gy * size) / 3;
                if (ly < 3 || ly >= cell - 3)
                    continue;

                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    int gx = (x * 3) / size;
                    int lx = x - (gx * size) / 3;
                    if (lx >= 3 && lx < cell - 3)
                    {
                        pixels[row + x] = white;
                    }
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, makeNoLongerReadable: true);
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            sp.hideFlags = HideFlags.HideAndDontSave;
            return sp;
        }
    }
}