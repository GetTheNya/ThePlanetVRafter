using System;
using System.Collections.Generic;
using ThePlanetVRafter.Config;
using ThePlanetVRafter.VR;

namespace ThePlanetVRafter.UI
{
    public enum VRControlCategoryId
    {
        OnFootAndBuilding,
        MenusAndWatch,
        NomadRover,
        EmoteThirdPerson
    }

    public readonly struct VRBindingEntry
    {
        public readonly string InputMarkup;
        public readonly string InputLabel;
        public readonly string ActionLabel;
        public readonly string? Notes;

        public VRBindingEntry(string inputMarkup, string actionLabel, string? notes = null)
        {
            InputMarkup = inputMarkup;
            InputLabel = VRInputMarkup.Format(inputMarkup);
            ActionLabel = actionLabel;
            Notes = notes != null ? VRInputMarkup.Format(notes) : null;
        }

        public string FormatBadge() => VRInputMarkup.Badge(InputMarkup);
    }

    public sealed class VRControlCategory
    {
        public readonly VRControlCategoryId Id;
        public readonly string Title;
        public readonly string ShortTabTitle;
        public readonly List<VRBindingEntry> Entries;

        public VRControlCategory(VRControlCategoryId id, string title, string shortTabTitle, List<VRBindingEntry> entries)
        {
            Id = id;
            Title = title;
            ShortTabTitle = shortTabTitle;
            Entries = entries;
        }
    }

    /// <summary>
    /// Single source of truth (SSOT) for all VR controller bindings displayed across:
    /// - Options -> Controls (read-only categorized reference)
    /// - Pause Menu side wing (VRPauseWing)
    /// - In-world / inventory tooltip &amp; binding text translators
    /// </summary>
    public static class VRControlBindingsRegistry
    {
        public const string ActiveGripLabel = "Active Grip";

        private static bool IsLeftHanded => VRControllerManager.IsLeftHanded;

        public static string DominantHandName => IsLeftHanded ? "Left" : "Right";
        public static string OffhandName => IsLeftHanded ? "Right" : "Left";

        public static string DominantTriggerLabel => $"Dominant Trigger ({DominantHandName})";
        public static string DominantTriggerShort => IsLeftHanded ? "L-Trigger" : "R-Trigger";
        public static string DominantGripLabel => $"Dominant Grip ({DominantHandName})";
        public static string DominantGripShort => IsLeftHanded ? "L-Grip" : "R-Grip";
        public static string OffhandTriggerLabel => $"Offhand Trigger ({OffhandName})";
        public static string OffhandTriggerShort => IsLeftHanded ? "R-Trigger" : "L-Trigger";
        public static string OffhandGripLabel => $"Offhand Grip ({OffhandName})";
        public static string OffhandGripShort => IsLeftHanded ? "R-Grip" : "L-Grip";
        public static bool IsHoldForWheel => VRConfig.BuildWheelTrigger == null || VRConfig.BuildWheelTrigger.Value == BuildWheelTriggerMode.HoldForWheel;
        public static bool HidePhysicalMenuButton => VRManager.IsSteamVrRuntime;
        public static string ConstructionMenuHintShort => IsHoldForWheel ? "Tap X" : "Hold X";
        public static string BuildWheelHintShort => IsHoldForWheel ? "Hold X" : "Tap X";

        public static string GetWristWatchMenuOptionsNote()
        {
            return HidePhysicalMenuButton
                ? VRInputMarkup.Format("SteamVR detected: hold {vr:btn_b} anytime to open the Pause Menu, or tap the Menu icon (top-right) on your {vr:watch} Wrist Watch.")
                : VRInputMarkup.Format("Tip: You can also open the Pause Menu anytime by holding {vr:btn_b} or tapping the Menu icon (top-right) on your {vr:watch} Wrist Watch.");
        }

        public static string GetPauseWingWatchMenuHint()
        {
            return HidePhysicalMenuButton
                ? VRInputMarkup.Format("STEAMVR: Open Pause Menu by holding {vr:btn_b} or tapping the Menu icon on your {vr:watch} Watch")
                : VRInputMarkup.Format("TIP: Open Pause Menu anytime with Hold {vr:btn_b} or the Menu icon on your {vr:watch} Watch");
        }

        public static string GetHandSummaryLine()
        {
            LocomotionMode loco = VRConfig.LocomotionType != null ? VRConfig.LocomotionType.Value : LocomotionMode.Hybrid;
            TurnMode turn = VRConfig.TurningMode != null ? VRConfig.TurningMode.Value : TurnMode.Snap;
            string turnDesc = turn == TurnMode.Snap
                ? $"Snap {(VRConfig.SnapTurnAngle != null ? VRConfig.SnapTurnAngle.Value : 45f):0}°"
                : "Smooth";
            return $"Hands: {DominantHandName}-Handed  |  Move: {loco}  |  Turn: {turnDesc}";
        }

        public static string GetControlsNoteText()
        {
            if (HidePhysicalMenuButton)
            {
                return VRInputMarkup.Format(
                    $"In {DominantHandName}-Handed mode, Dominant ({DominantHandName}) and Offhand ({OffhandName}) " +
                    "{vr:dom_trigger} / {vr:dom_grip} / {vr:off_trigger} / {vr:off_grip} handle tools, teleport, and wrist watch, " +
                    "while {vr:l_stick} / {vr:r_stick} and {vr:btn_a} / {vr:btn_b} / {vr:btn_x} / {vr:btn_y} remain on their physical controllers. " +
                    "SteamVR detected: open the Pause Menu by holding {vr:btn_b} or tapping the Menu icon on your {vr:watch} Wrist Watch. Adjust VR options in the VR tab.");
            }

            return VRInputMarkup.Format(
                $"In {DominantHandName}-Handed mode, Dominant ({DominantHandName}) and Offhand ({OffhandName}) " +
                "{vr:dom_trigger} / {vr:dom_grip} / {vr:off_trigger} / {vr:off_grip} handle tools, teleport, and wrist watch, " +
                "while {vr:l_stick} / {vr:r_stick} and {vr:btn_a} / {vr:btn_b} / {vr:btn_x} / {vr:btn_y} / {vr:menu} remain on their physical controllers. " +
                "You can also open the Pause Menu anytime by holding {vr:btn_b} or tapping the Menu icon on your {vr:watch} Wrist Watch. Adjust VR options in the VR tab.");
        }

        public static List<VRControlCategory> BuildAllCategories()
        {
            return new List<VRControlCategory>(4)
            {
                BuildCategory(VRControlCategoryId.OnFootAndBuilding),
                BuildCategory(VRControlCategoryId.MenusAndWatch),
                BuildCategory(VRControlCategoryId.NomadRover),
                BuildCategory(VRControlCategoryId.EmoteThirdPerson)
            };
        }

        public static VRControlCategory BuildCategory(VRControlCategoryId id)
        {
            return id switch
            {
                VRControlCategoryId.OnFootAndBuilding => BuildOnFootCategory(),
                VRControlCategoryId.MenusAndWatch => BuildMenusAndWatchCategory(),
                VRControlCategoryId.NomadRover => BuildNomadRoverCategory(),
                VRControlCategoryId.EmoteThirdPerson => BuildEmoteCategory(),
                _ => BuildOnFootCategory()
            };
        }

        private static VRControlCategory BuildOnFootCategory()
        {
            LocomotionMode loco = VRConfig.LocomotionType != null ? VRConfig.LocomotionType.Value : LocomotionMode.Hybrid;
            TurnMode turn = VRConfig.TurningMode != null ? VRConfig.TurningMode.Value : TurnMode.Snap;
            float snapAngle = VRConfig.SnapTurnAngle != null ? VRConfig.SnapTurnAngle.Value : 45f;
            bool holdToMine = VRConfig.HoldToMine == null || VRConfig.HoldToMine.Value;

            string moveNote = loco == LocomotionMode.Teleport
                ? "Teleport Only active: push forward to aim teleport arc"
                : "Follows Head or Left Hand direction (Options -> VR)";

            string turnNote = turn == TurnMode.Snap
                ? $"Snap Turn ({snapAngle:0}° per flick) — configurable in Options -> VR"
                : "Smooth Turn — configurable in Options -> VR";

            string teleportInput = loco == LocomotionMode.Teleport ? "{vr:l_stick_up}" : "{vr:off_grip}";
            string teleportNote = loco == LocomotionMode.Hybrid
                ? "Hold to aim arc, release to teleport"
                : (loco == LocomotionMode.Teleport ? "Push forward to aim arc, release to teleport" : $"Current locomotion mode: {loco}");

            var entries = new List<VRBindingEntry>(16)
            {
                new VRBindingEntry("{vr:l_stick}", "Move / Strafe / Swim", moveNote),
                new VRBindingEntry("{vr:l_stick_click}", "Toggle Sprint", loco == LocomotionMode.Teleport ? "Available in Smooth / Hybrid locomotion" : "Active while moving; resets when you stop"),
                new VRBindingEntry("{vr:r_stick_lr}", "Turn Camera", turnNote),
                new VRBindingEntry("{vr:r_stick_ud}", "Cycle Multitool / Rotate Build", "Cycles tool chips normally; rotates hologram while placing"),
                new VRBindingEntry("{vr:r_stick_click}", "Open Chat", null),
                new VRBindingEntry("{vr:dom_trigger}", "Primary Action (Mine / Interact / Build)", holdToMine ? "Hold Trigger to Mine is ON" : "Vanilla single-press mine toggle"),
                new VRBindingEntry("{vr:dom_grip}", "Deconstruct / Cancel Build", "Also cancels active teleport aiming"),
                new VRBindingEntry(teleportInput, "Aim Teleport", teleportNote),
                new VRBindingEntry("{vr:off_trigger}", "Cancel Teleport (while aiming)", null),
                new VRBindingEntry("{vr:off_trigger} + {vr:r_stick_ud}", "Adjust Building Distance", "Pushes or pulls hologram (2.5–22 m)"),
                new VRBindingEntry("{vr:btn_a}", "Jump / Jetpack / Swim Up", "Hold for Jetpack; direction follows Options -> VR"),
                new VRBindingEntry("{vr:btn_b}  <size=82%>(Tap)</size>", "Open Inventory", "Hold {vr:btn_b} to open the Pause Menu"),
                new VRBindingEntry($"{{vr:btn_x}}  <size=82%>({(IsHoldForWheel ? "Tap" : "Hold")})</size>", "Open Construction Menu", "Mode configurable in Options -> VR"),
                new VRBindingEntry($"{{vr:btn_x}}  <size=82%>({(IsHoldForWheel ? "Hold" : "Tap")})</size>", "Build Wheel (Pinned / Recent)", "Inner: Pinned | Outer: Recent | {vr:dom_trigger} confirm"),
                new VRBindingEntry("{vr:btn_y}", "Toggle Flashlight", "Mountable on multitool, offhand, or helmet"),
                HidePhysicalMenuButton
                    ? new VRBindingEntry("{vr:btn_b} <size=80%>(Hold)</size> / {vr:watch}", "Open Pause Menu", "SteamVR: hold {vr:btn_b} or tap the Menu icon on your Wrist Watch")
                    : new VRBindingEntry("{vr:menu} / {vr:btn_b} <size=80%>(Hold)</size> / {vr:watch}", "Open Pause Menu", "Press Left Menu, hold {vr:btn_b}, or tap the Menu icon on your Wrist Watch")
            };

            return new VRControlCategory(
                VRControlCategoryId.OnFootAndBuilding,
                "On Foot & Base Building",
                "ON FOOT",
                entries);
        }

        private static VRControlCategory BuildMenusAndWatchCategory()
        {
            var entries = new List<VRBindingEntry>(14)
            {
                new VRBindingEntry("{vr:trigger_any}  /  {vr:btn_a}", "Click / Drag / Virtual Keyboard", "Selects UI buttons, drags sliders, types on VR keyboard"),
                new VRBindingEntry("{vr:trigger_any} <size=82%>(Other Hand)</size>", "Hand Off Laser Pointer", "First press transfers laser cleanly without clicking"),
                new VRBindingEntry("{vr:grip_any}", "Right-Click Action", "Quick-consume food/water/O2 or pin/unpin recipe"),
                new VRBindingEntry("{vr:grip_any} + {vr:trigger_any}", "Transfer Full Stack", "Transfers matching items in containers and crafters"),
                new VRBindingEntry("{vr:stick_any_ud}", "Scroll Lists", "Smoothly scrolls lists (locked while pointing at slider)"),
                new VRBindingEntry("{vr:stick_any_lr}", "Adjust Slider Value", "Precise step adjustment on hovered slider"),
                new VRBindingEntry("{vr:btn_b}  <size=82%>(Tap)</size>", "Close Window / Back", "Hold {vr:btn_b} to jump straight to Pause Menu (or close Pause)"),
                new VRBindingEntry("{vr:btn_x}", "Close Construction Menu", null),
                new VRBindingEntry("{vr:star}", "Pin / Unpin to Build Wheel", "Keeps up to 6 favorites on the inner wheel ring"),
                HidePhysicalMenuButton
                    ? new VRBindingEntry("{vr:btn_b} <size=80%>(Hold)</size> / {vr:watch}", "Open / Toggle Pause Menu", "SteamVR: hold {vr:btn_b} from gameplay or any menu, or tap the Watch Menu icon")
                    : new VRBindingEntry("{vr:menu} / {vr:btn_b} <size=80%>(Hold)</size> / {vr:watch}", "Open / Toggle Pause Menu", "Press Left Menu, hold {vr:btn_b} (even in menus), or tap the Watch Menu icon"),
                new VRBindingEntry("{vr:l_stick}", "Pan Overhead Map", "Active while Map window is open"),
                new VRBindingEntry("{vr:r_stick_ud}", "Zoom Map", "Active while Map window is open"),
                new VRBindingEntry("{vr:off_ctrl} {vr:watch}", $"Raise {OffhandName} Wrist Watch", "Shows Vitals, Terra, Tasks, Pins, Map & Pause Menu icon"),
                new VRBindingEntry("{vr:dom_ctrl} / {vr:dom_trigger}", "Tap Watch Tabs / Menu / Swipe", "Tap VITALS, TERRA, TASKS, MAP, Menu icon, or swipe pages")
            };

            return new VRControlCategory(
                VRControlCategoryId.MenusAndWatch,
                "Menus, Inventory, Map & Wrist Watch",
                "MENUS & WATCH",
                entries);
        }

        private static VRControlCategory BuildNomadRoverCategory()
        {
            var entries = new List<VRBindingEntry>(11)
            {
                new VRBindingEntry("{vr:r_trigger}", "Accelerate / Brake Reverse", "Blocked while interacting with wrist watch"),
                new VRBindingEntry("{vr:l_trigger}", "Brake / Reverse", "Rover auto-brakes when any menu opens"),
                new VRBindingEntry("{vr:l_stick_lr}", "Steer Rover", null),
                new VRBindingEntry("{vr:r_stick_lr}", "Cockpit View Turn", "Uses your Snap or Smooth turn setting"),
                new VRBindingEntry("{vr:btn_a}  <size=82%>(Hold)</size>", "Rover Jetpack", "Requires Vehicle Jetpack chip"),
                new VRBindingEntry("{vr:l_stick_click}", "Vertical Hover Control", "Airborne with jetpack and no throttle/steering input"),
                new VRBindingEntry("{vr:btn_b}  <size=82%>(Tap)</size>", "Exit Rover", "Hold {vr:btn_b} to open the Pause Menu"),
                new VRBindingEntry("{vr:btn_y}", "Toggle Headlights", "Requires Vehicle Lights chip"),
                new VRBindingEntry("{vr:btn_x}", "Unflip / Reset Rover", null),
                HidePhysicalMenuButton
                    ? new VRBindingEntry("{vr:btn_b} <size=80%>(Hold)</size> / {vr:watch}", "Open Pause Menu", "SteamVR: hold {vr:btn_b} or tap the Menu icon on your Wrist Watch")
                    : new VRBindingEntry("{vr:menu} / {vr:btn_b} <size=80%>(Hold)</size> / {vr:watch}", "Open Pause Menu", "Press Left Menu, hold {vr:btn_b}, or tap the Menu icon on your Wrist Watch"),
                new VRBindingEntry("{vr:r_stick_click}", "Open Chat", null)
            };

            return new VRControlCategory(
                VRControlCategoryId.NomadRover,
                "Nomad Rover Driving",
                "ROVER",
                entries);
        }

        private static VRControlCategory BuildEmoteCategory()
        {
            var entries = new List<VRBindingEntry>(4)
            {
                new VRBindingEntry("{vr:r_stick_lr}", "Orbit 3rd-Person Camera", "Rotates view around your astronaut"),
                new VRBindingEntry("{vr:l_stick} / {vr:btn_a} / {vr:btn_b} <size=80%>(Tap)</size> / {vr:dom_grip}", "Exit Emote / Stand Up", "Hold {vr:btn_b} to open the Pause Menu"),
                HidePhysicalMenuButton
                    ? new VRBindingEntry("{vr:btn_b} <size=80%>(Hold)</size> / {vr:watch}", "Open Pause Menu", "SteamVR: hold {vr:btn_b} (or exit emote and tap the Watch Menu icon)")
                    : new VRBindingEntry("{vr:menu} / {vr:btn_b} <size=80%>(Hold)</size>", "Open Pause Menu", "Or exit emote and tap the Menu icon on your Wrist Watch"),
                new VRBindingEntry("{vr:r_stick_click}", "Open Chat", null)
            };

            return new VRControlCategory(
                VRControlCategoryId.EmoteThirdPerson,
                "3rd-Person Emotes & Sitting",
                "EMOTE",
                entries);
        }

        /// <summary>
        /// Concise quick-reference bullets for the Main Menu right terminal wing.
        /// </summary>
        public static string BuildMainMenuQuickGuideText()
        {
            string pauseLine = HidePhysicalMenuButton
                ? "• Hold {vr:btn_b} / {vr:watch}: Pause   • Tap {vr:btn_b}: Backpack\n"
                : "• {vr:menu} / Hold {vr:btn_b} / {vr:watch}: Pause   • Tap {vr:btn_b}: Backpack\n";

            return VRInputMarkup.Format(
                "• {vr:dom_trigger}: Click UI / Use Tool / Mine\n" +
                "• {vr:grip_any}: Interact / Consume / Stack (+{vr:trigger_any})\n" +
                pauseLine +
                "• {vr:off_trigger} (in UI): Swap Menu Laser");
        }

        /// <summary>
        /// Two-column field manual content for VRSetupWizard Step 3, keeping hand labels dynamic.
        /// </summary>
        public static void BuildQuickFieldManualBodies(out string leftBody, out string rightBody)
        {
            string buildMenuVerb = IsHoldForWheel ? "Tap" : "Hold";
            string buildWheelVerb = IsHoldForWheel ? "Hold" : "Tap";

            string lastLeftLine = HidePhysicalMenuButton
                ? "{vr:btn_y}  —  Flashlight   |   Hold {vr:btn_b}  —  Pause"
                : "{vr:btn_y}  —  Flashlight   |   {vr:menu} / Hold {vr:btn_b}  —  Pause";

            string watchHintLine = "   (Tap tabs, Map, or Menu icon to Pause / swipe!)\n";

            leftBody = VRInputMarkup.Format(
                "{vr:l_stick}  —  Walk  ({vr:l_stick_click} = Sprint)\n" +
                "{vr:r_stick}  —  Turn / Cycle Tool / Rotate Build\n" +
                "{vr:dom_trigger}  —  Mine / Harvest / Build\n" +
                "{vr:dom_grip}  —  Deconstruct / Cancel Build\n" +
                "{vr:off_grip}  —  Teleport Arc (Hybrid mode)\n" +
                "{vr:btn_a}  —  Jump / Hold for Jetpack\n" +
                $"Tap {{vr:btn_b}}  —  Inventory / Back   |   {buildMenuVerb} {{vr:btn_x}}  —  Build Menu\n" +
                $"{buildWheelVerb} {{vr:btn_x}}  —  Build Wheel (Pinned & Recent)\n" +
                lastLeftLine);

            rightBody = VRInputMarkup.Format(
                $"Raise {{vr:off_ctrl}} {{vr:watch}}  —  Holographic Watch\n" +
                watchHintLine +
                "{vr:off_trigger} + {vr:r_stick_ud}  —  Build Distance\n" +
                "{vr:grip_any} + {vr:trigger_any} (UI)  —  Transfer Whole Stack\n" +
                "{vr:grip_any} Click (UI)  —  Consume / Right-Click\n" +
                "Nomad Rover:\n" +
                "   {vr:r_trigger} Gas  |  {vr:l_trigger} Brake & Reverse\n" +
                "   {vr:l_stick_lr} Steer  |  {vr:btn_a} Jetpack  |  {vr:btn_b} Exit  |  {vr:btn_y} Lights");
        }

        /// <summary>
        /// Rotated loading/welcome tips shown in VRMainMenuBadge.
        /// </summary>
        public static string[] BuildMainMenuTips()
        {
            string buildWheelVerb = IsHoldForWheel ? "Hold" : "Tap";

            return new[]
            {
                VRInputMarkup.Format("TIP: Pull {vr:off_trigger} (or {vr:trigger_any} on your other hand) in any menu to hand off the laser pointer."),
                VRInputMarkup.Format("TIP: Hold {vr:grip_any} + {vr:trigger_any} in inventory or storage to transfer an entire stack at once."),
                VRInputMarkup.Format("TIP: Click {vr:grip_any} on food, water, or oxygen in inventory to consume it."),
                VRInputMarkup.Format($"TIP: Raise your {{vr:off_ctrl}} wrist {{vr:watch}} to view oxygen, compass, Ti, objectives, and pinned recipes."),
                VRInputMarkup.Format($"TIP: Bring your {{vr:dom_ctrl}} hand near the wrist watch {{vr:watch}} to tap tabs, Map, the Pause Menu icon, or swipe Vitals / Terra."),
                HidePhysicalMenuButton
                    ? VRInputMarkup.Format("TIP: SteamVR detected — hold {vr:btn_b} anytime to open the Pause Menu, or tap the Menu icon on your {vr:off_ctrl} wrist watch {vr:watch}.")
                    : VRInputMarkup.Format("TIP: Hold {vr:btn_b} or tap the Menu icon on your {vr:off_ctrl} wrist watch {vr:watch} anytime to open the Pause Menu."),
                VRInputMarkup.Format("TIP: While building, hold {vr:off_trigger} + {vr:r_stick_ud} to adjust hologram distance."),
                VRInputMarkup.Format("TIP: In the Nomad Rover, press {vr:btn_y} for headlights, {vr:btn_x} to unflip, and {vr:btn_a} for Rover jetpack."),
                "TIP: Reopen Quick Setup or calibrate your height anytime from Options -> VR.",
                VRInputMarkup.Format($"TIP: {buildWheelVerb} {{vr:btn_x}} to open the 2-ring Build Wheel; tap {{vr:star}} on any build card to pin favorites."),
                "SENTINEL CORP: Reminder — falling meteors are not collectible resources.",
                "SENTINEL CORP: Please refrain from deconstructing your own habitat while standing inside it."
            };
        }

        /// <summary>
        /// Maps vanilla InputAction names (from UpdateInputBindingText and {binding:...} localization tags)
        /// to concise VR controller icon/label markup while KBM mode remains enforced under the hood.
        /// </summary>
        public static bool TryGetVrBindingText(string? actionName, int bindingIndex, out string vrLabel)
        {
            if (string.IsNullOrWhiteSpace(actionName))
            {
                vrLabel = string.Empty;
                return false;
            }

            switch (actionName)
            {
                case "Move":
                    vrLabel = VRInputMarkup.Format("{vr:l_stick}");
                    return true;
                case "LookDirection":
                case "ThirdPersonLookDirection":
                    vrLabel = VRInputMarkup.Format("{vr:r_stick}");
                    return true;
                case "Run":
                    vrLabel = VRInputMarkup.Format("{vr:l_stick_click}");
                    return true;
                case "Jump":
                    vrLabel = VRInputMarkup.Format("{vr:btn_a}");
                    return true;
                case "Action":
                    vrLabel = VRInputMarkup.Format("{vr:dom_trigger}");
                    return true;
                case "CancelAction":
                    vrLabel = VRInputMarkup.Format("{vr:dom_grip}");
                    return true;
                case "OpenInventory":
                    vrLabel = VRInputMarkup.Format("{vr:btn_b}");
                    return true;
                case "OpenConstruction":
                    vrLabel = VRInputMarkup.Format(IsHoldForWheel ? "{vr:btn_x} (Tap)" : "{vr:btn_x} (Hold)");
                    return true;
                case "ToggleLight":
                    vrLabel = VRInputMarkup.Format("{vr:btn_y}");
                    return true;
                case "RotateObject":
                case "RotateObjectKey":
                case "RotateObjectKey2":
                    vrLabel = VRInputMarkup.Format("{vr:r_stick_ud}");
                    return true;
                case "Escape":
                    vrLabel = VRInputMarkup.Format(HidePhysicalMenuButton ? "Hold {vr:btn_b} / {vr:watch}" : "{vr:menu} / Hold {vr:btn_b}");
                    return true;
                case "CloseUi":
                case "Cancel":
                    vrLabel = VRInputMarkup.Format("{vr:btn_b}");
                    return true;
                case "OpenChatWindow":
                    vrLabel = VRInputMarkup.Format("{vr:r_stick_click}");
                    return true;
                case "ShowMap":
                    vrLabel = VRInputMarkup.Format("{vr:watch} (MAP)");
                    return true;
                case "AccessibilityKey":
                    vrLabel = VRInputMarkup.Format("{vr:grip_any} + {vr:active_trigger}");
                    return true;
                case "RecipePin":
                    vrLabel = VRInputMarkup.Format("{vr:active_grip}");
                    return true;
                case "EquipItem":
                    vrLabel = VRInputMarkup.Format("{vr:active_trigger}");
                    return true;
                case "VehicleGamepadThrottle":
                    vrLabel = VRInputMarkup.Format("{vr:r_trigger}");
                    return true;
                case "VehicleGamepadBrake":
                    vrLabel = VRInputMarkup.Format("{vr:l_trigger}");
                    return true;
                case "VehicleJetpack":
                    vrLabel = VRInputMarkup.Format("{vr:btn_a}");
                    return true;
                case "Unstuck":
                    vrLabel = VRVehicleController.IsDriving
                        ? VRInputMarkup.Format("{vr:btn_x}")
                        : VRInputMarkup.Format(HidePhysicalMenuButton ? "Hold {vr:btn_b} / {vr:watch} -> Unstuck" : "{vr:menu} / Hold {vr:btn_b} -> Unstuck");
                    return true;
                case "ResetVehicle":
                    vrLabel = VRInputMarkup.Format("{vr:btn_x}");
                    return true;
                case "SwitchThirdPersonView":
                    vrLabel = "VR 1st-Person";
                    return true;
                case "Submit":
                    vrLabel = VRInputMarkup.Format("{vr:active_trigger} / {vr:btn_a}");
                    return true;
                case "Click":
                    vrLabel = VRInputMarkup.Format("{vr:active_trigger}");
                    return true;
                case "RightClick":
                    vrLabel = VRInputMarkup.Format("{vr:active_grip}");
                    return true;
                case "ScrollWheel":
                    vrLabel = VRInputMarkup.Format("{vr:stick_any_ud}");
                    return true;
                case "Navigate":
                    vrLabel = VRInputMarkup.Format("{vr:stick_any}");
                    return true;
                case "Point":
                    vrLabel = VRInputMarkup.Format("{vr:dom_ctrl}");
                    return true;
                default:
                    vrLabel = string.Empty;
                    return false;
            }
        }

        /// <summary>
        /// Safe non-KBM fallback label if a new game localization/HUD action isn't explicitly mapped yet.
        /// Never queries Unity InputAction keyboard/mouse display strings.
        /// </summary>
        public static string FormatUnmappedVrActionFallback(string? actionName)
        {
            if (string.IsNullOrWhiteSpace(actionName))
                return "VR";

            return $"VR ({actionName})";
        }
    }
}
