using System;
using System.Collections.Generic;
using HarmonyLib;
using SpaceCraft;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ThePlanetVRafter.Core;
using ThePlanetVRafter.UI;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.Patches
{
    /// <summary>
    /// Hooks:
    /// 1. PlayerBuilder.OnConstructed -> records newly built constructibles into the MRU ring.
    /// 2. UiWindowConstruction.CreateGrid -> injects a corner ★ pin toggle on each build card.
    /// </summary>
    [HarmonyPatch]
    public static class BuildWheelPatches
    {
        private const string PinButtonName = "VR_BuildWheelPinBtn";

        private static readonly AccessTools.FieldRef<PlayerBuilder, Group>? s_GhostGroupRef;
        private static readonly AccessTools.FieldRef<PlayerBuilder, WorldObject>? s_SourceWorldObjectRef;
        private static readonly AccessTools.FieldRef<UiWindowConstruction, List<GroupListGridDisplayer>>? s_DisplayersRef;

        static BuildWheelPatches()
        {
            try
            {
                s_GhostGroupRef = AccessTools.FieldRefAccess<PlayerBuilder, Group>("_ghostGroupConstructible");
                s_SourceWorldObjectRef = AccessTools.FieldRefAccess<PlayerBuilder, WorldObject>("_sourceWorldObject");
                s_DisplayersRef = AccessTools.FieldRefAccess<UiWindowConstruction, List<GroupListGridDisplayer>>("_groupListDisplayers");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogWarning($"[BuildWheelPatches] Failed to bind field refs: {ex.Message}");
            }
        }

        [HarmonyPatch(typeof(PlayerBuilder), "OnConstructed")]
        [HarmonyPostfix]
        private static void PlayerBuilder_OnConstructed_Postfix(PlayerBuilder __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null)
                return;

            var player = VRGameContext.GetActivePlayer();
            if (player == null || player.GetPlayerBuilder() != __instance)
                return;

            // Only track constructed recipes (skip placing pre-built WorldObjects from inventory)
            if (s_SourceWorldObjectRef != null && s_SourceWorldObjectRef(__instance) != null)
                return;

            if (s_GhostGroupRef != null && s_GhostGroupRef(__instance) is GroupConstructible gc)
            {
                VRBuildWheelStore.RecordBuilt(gc.id);
            }
        }

        [HarmonyPatch(typeof(UiWindowConstruction), "CreateGrid")]
        [HarmonyPostfix]
        private static void UiWindowConstruction_CreateGrid_Postfix(UiWindowConstruction __instance)
        {
            if (!Plugin.IsVrEnabled || !VRManager.IsInitialized || __instance == null || s_DisplayersRef == null)
                return;

            var displayers = s_DisplayersRef(__instance);
            if (displayers == null)
                return;

            for (int d = 0; d < displayers.Count; d++)
            {
                var displayer = displayers[d];
                if (displayer == null) continue;

                Transform gridTransform = displayer.transform;
                for (int c = 0; c < gridTransform.childCount; c++)
                {
                    Transform card = gridTransform.GetChild(c);
                    if (card == null || card.Find(PinButtonName) != null)
                        continue;

                    if (!card.TryGetComponent<EventHoverShowGroup>(out _))
                        continue;

                    if (GroupsHandler.GetGroupViaId(card.name) is GroupConstructible gc)
                    {
                        AttachPinButton(card, gc.id);
                    }
                }
            }

            VRUiOverlayPrimitives.ScheduleScrollResetsInHierarchy(__instance.gameObject);
        }

        private static void AttachPinButton(Transform card, string groupId)
        {
            // Inherit the card icon's material so ScrollRect stencil masks & VR overlay shaders match natively
            Material? inheritedMat = null;
            if (card.childCount > 0 && card.GetChild(0).TryGetComponent<Image>(out var iconImg))
            {
                inheritedMat = iconImg.material;
            }

            var btnGo = new GameObject(PinButtonName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
            btnGo.transform.SetParent(card, false);
            btnGo.transform.SetAsLastSibling();
            btnGo.layer = card.gameObject.layer;

            var rt = btnGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.64f, 0.64f);
            rt.anchorMax = new Vector2(0.98f, 0.98f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            var le = btnGo.GetComponent<LayoutElement>();
            le.ignoreLayout = true;

            var badgeImg = btnGo.GetComponent<Image>();
            badgeImg.sprite = VRBuildWheel.CircleSprite;
            badgeImg.raycastTarget = true;
            if (inheritedMat != null) badgeImg.material = inheritedMat;

            var starGo = new GameObject("Star", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            starGo.transform.SetParent(btnGo.transform, false);
            starGo.layer = card.gameObject.layer;

            var starRt = starGo.GetComponent<RectTransform>();
            VRUiOverlayPrimitives.StretchFill(starRt, 3f, 3f, 3f, 3f);

            var starImg = starGo.GetComponent<Image>();
            starImg.raycastTarget = false;
            starImg.preserveAspect = true;
            if (inheritedMat != null) starImg.material = inheritedMat;

            var pinBtn = btnGo.AddComponent<VRBuildWheelPinButton>();
            pinBtn.Initialize(groupId, badgeImg, starImg);
        }
    }

    /// <summary>
    /// Intercepts pointer down &amp; left-click on the card's corner star so toggling a pin
    /// never triggers UiWindowConstruction.OnImageClicked (building / closing the menu).
    /// </summary>
    internal sealed class VRBuildWheelPinButton : MonoBehaviour, IPointerClickHandler, IPointerDownHandler, IPointerEnterHandler, IPointerExitHandler
    {
        private static readonly Color ColPinnedBg = new Color(0.18f, 0.13f, 0.03f, 0.90f);
        private static readonly Color ColIdleBg = new Color(0.05f, 0.08f, 0.13f, 0.56f);
        private static readonly Color ColHoverBg = new Color(0.16f, 0.28f, 0.42f, 0.92f);
        private static readonly Color ColPinnedStar = new Color(1.00f, 0.80f, 0.20f, 1.00f);
        private static readonly Color ColIdleStar = new Color(0.90f, 0.95f, 1.00f, 0.62f);
        private static readonly Color ColHoverStar = new Color(1.00f, 0.88f, 0.45f, 1.00f);

        private string _groupId = string.Empty;
        private Image? _badgeImg;
        private Image? _starImg;
        private bool _hovered;

        public void Initialize(string groupId, Image badgeImg, Image starImg)
        {
            _groupId = groupId;
            _badgeImg = badgeImg;
            _starImg = starImg;
            RefreshVisual();
        }

        private void OnEnable()
        {
            RefreshVisual();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            // Swallow down so the parent Button doesn't play its press highlight or steal focus
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            bool changed = VRBuildWheelStore.TryTogglePin(_groupId, out _, out bool isFull);
            if (changed)
            {
                VRHaptics.PulseUiClick(VRControllerManager.ActiveUiLaserNode);
            }
            else if (isFull)
            {
                VRHaptics.PulseUiRightClick(VRControllerManager.ActiveUiLaserNode);
                VRWristHud.ShowTaskToast("BUILD WHEEL FULL", "6/6 pinned slots used — unpin one first", isComplete: false);
            }

            RefreshVisual();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            RefreshVisual();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _hovered = false;
            RefreshVisual();
        }

        private void RefreshVisual()
        {
            if (_badgeImg == null || _starImg == null)
                return;

            bool pinned = VRBuildWheelStore.IsPinned(_groupId);
            _starImg.sprite = pinned ? VRBuildWheel.StarFilledSprite : VRBuildWheel.StarOutlineSprite;

            if (pinned)
            {
                _badgeImg.color = _hovered ? new Color(0.28f, 0.20f, 0.05f, 0.96f) : ColPinnedBg;
                _starImg.color = ColPinnedStar;
            }
            else
            {
                _badgeImg.color = _hovered ? ColHoverBg : ColIdleBg;
                _starImg.color = _hovered ? ColHoverStar : ColIdleStar;
            }
        }
    }
}