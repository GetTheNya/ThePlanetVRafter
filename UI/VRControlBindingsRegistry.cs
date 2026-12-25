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
        public readonly string InputLabel;
        public readonly string ActionLabel;
        public readonly string? Notes;

        public VRBindingEntry(string inputLabel, string actionLabel, string? notes = null)
        {
            InputLabel = inputLabel;
            ActionLabel = actionLabel;
            Notes = notes;
        }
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
    /// - Rover driving HUD (DriveInputHints)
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
        public static string ConstructionMenuHintShort => IsHoldForWheel ? "Tap X" : "Hold X";
        public static string BuildWheelHintShort => IsHoldForWheel ? "Hold X" : "Tap X";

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
            return $"In {DominantHandName}-Handed mode, Dominant ({DominantHandName}) and Offhand ({OffhandName}) triggers/grips handle tools, teleport, and wrist watch, " +
                   "while Left/Right Sticks and A / B / X / Y / Left Menu remain on their physical controllers. Adjust VR options in the VR tab.";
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

            var entries = new List<VRBindingEntry>(16)
            {
                new VRBindingEntry("Left Stick", "Move / Strafe / Swim", moveNote),
                new VRBindingEntry("Left Stick Click (L3)", "Toggle Sprint", loco == LocomotionMode.Teleport ? "Available in Smooth / Hybrid locomotion" : "Active while moving; resets when you stop"),
                new VRBindingEntry("Right Stick (Left / Right)", "Turn Camera", turnNote),
                new VRBindingEntry("Right Stick (Up / Down)", "Cycle Multitool / Rotate Build", "Cycles tool chips normally; rotates hologram while placing"),
                new VRBindingEntry("Right Stick Click (R3)", "Open Chat", null),
                new VRBindingEntry(DominantTriggerLabel, "Primary Action (Mine / Interact / Build)", holdToMine ? "Hold Trigger to Mine is ON" : "Vanilla single-press mine toggle"),
                new VRBindingEntry(DominantGripLabel, "Deconstruct / Cancel Build", "Also cancels active teleport aiming"),
                new VRBindingEntry(OffhandGripLabel, "Aim Teleport (Hybrid mode)", loco == LocomotionMode.Hybrid ? "Hold to aim arc, release to teleport" : $"Current locomotion mode: {loco}"),
                new VRBindingEntry(OffhandTriggerLabel, "Cancel Teleport (while aiming)", null),
                new VRBindingEntry($"{OffhandTriggerShort} + Right Stick (U/D)", "Adjust Building Distance", "Pushes or pulls hologram (2.5–22 m)"),
                new VRBindingEntry("A  (Right Lower)", "Jump / Jetpack / Swim Up", "Hold for Jetpack; direction follows Options -> VR"),
                new VRBindingEntry("B  (Right Upper)", "Open Inventory", null),
                new VRBindingEntry($"X  (Left Lower — {(IsHoldForWheel ? "Tap" : "Hold")})", "Open Construction Menu", "Mode configurable in Options -> VR"),
                new VRBindingEntry($"X  (Left Lower — {(IsHoldForWheel ? "Hold" : "Tap")})", "Build Wheel (Pinned / Recent)", $"Inner: Pinned | Outer: Recent | {DominantTriggerShort} confirm"),
                new VRBindingEntry("Y  (Left Upper)", "Toggle Flashlight", "Mountable on multitool, offhand, or helmet"),
                new VRBindingEntry("Left Menu", "Open Pause Menu", null)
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
                new VRBindingEntry("Active Trigger  (or A on Right)", "Click / Drag / Virtual Keyboard", "Selects UI buttons, drags sliders, types on VR keyboard"),
                new VRBindingEntry("Inactive Trigger  (Other Hand)", "Hand Off Laser Pointer", "First press transfers laser cleanly without clicking"),
                new VRBindingEntry($"{ActiveGripLabel}  (Click)", "Right-Click Action", "Quick-consume food/water/O2 or pin/unpin recipe"),
                new VRBindingEntry("Any Grip + Active Trigger", "Transfer Full Stack", "Transfers matching items in containers and crafters"),
                new VRBindingEntry("Active Stick (Up / Down)", "Scroll Lists", "Smoothly scrolls lists (locked while pointing at slider)"),
                new VRBindingEntry("Active Stick (Left / Right)", "Adjust Slider Value", "Precise step adjustment on hovered slider"),
                new VRBindingEntry("B  (Right Upper)", "Close Window / Back", null),
                new VRBindingEntry("X  (Left Lower)", "Close Construction Menu", null),
                new VRBindingEntry("Star Icon (Build Card)", "Pin / Unpin to Build Wheel", "Keeps up to 6 favorites on the inner wheel ring"),
                new VRBindingEntry("Left Menu", "Toggle Pause Menu", null),
                new VRBindingEntry("Left Stick  (in Map)", "Pan Overhead Map", null),
                new VRBindingEntry("Right Stick (U/D in Map)", "Zoom Map", null),
                new VRBindingEntry($"Raise {OffhandName} Wrist", "Open Holographic Wrist Watch", "Shows Vitals, Terra, Tasks, Pinned Recipes & Map shortcut"),
                new VRBindingEntry($"{DominantHandName} Index / Trigger", "Tap Watch Tabs / Swipe", "Tap VITALS, TERRA, TASKS, MAP or swipe horizontally")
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
                new VRBindingEntry("Right Trigger  (Analog)", "Accelerate / Brake Reverse", "Blocked while interacting with wrist watch"),
                new VRBindingEntry("Left Trigger  (Analog)", "Brake / Reverse", "Rover auto-brakes when any menu opens"),
                new VRBindingEntry("Left Stick (Left / Right)", "Steer Rover", null),
                new VRBindingEntry("Right Stick (Left / Right)", "Cockpit View Turn", "Uses your Snap or Smooth turn setting"),
                new VRBindingEntry("A  (Right Lower)", "Rover Jetpack (Hold)", "Requires Vehicle Jetpack chip"),
                new VRBindingEntry("Left Stick Click (L3)", "Vertical Hover Control", "Airborne with jetpack and no throttle/steering input"),
                new VRBindingEntry("B  (Right Upper)", "Exit Rover", null),
                new VRBindingEntry("Y  (Left Upper)", "Toggle Headlights", "Requires Vehicle Lights chip"),
                new VRBindingEntry("X  (Left Lower)", "Unflip / Reset Rover", null),
                new VRBindingEntry("Left Menu", "Open Pause Menu", null),
                new VRBindingEntry("Right Stick Click (R3)", "Open Chat", null)
            };

            return new VRControlCategory(
                VRControlCategoryId.NomadRover,
                "Nomad Rover Driving",
                "ROVER",
                entries);
        }

        private static VRControlCategory BuildEmoteCategory()
        {
            var entries = new List<VRBindingEntry>(5)
            {
                new VRBindingEntry("Right Stick (Left / Right)", "Orbit 3rd-Person Camera", "Rotates view around your astronaut"),
                new VRBindingEntry($"Left Stick / A / B / {DominantGripShort}", "Exit Emote / Stand Up", null),
                new VRBindingEntry("Left Menu", "Open Pause Menu", null),
                new VRBindingEntry("Right Stick Click (R3)", "Open Chat", null)
            };

            return new VRControlCategory(
                VRControlCategoryId.EmoteThirdPerson,
                "3rd-Person Emotes & Sitting",
                "EMOTE",
                entries);
        }

        public static List<VRBindingEntry> BuildLiveRoverHudEntries(bool hasLights, bool hasJetpack)
        {
            var entries = new List<VRBindingEntry>(9)
            {
                new VRBindingEntry("R-Trigger", "Accelerate"),
                new VRBindingEntry("L-Trigger", "Brake / Reverse"),
                new VRBindingEntry("L-Stick", "Steer"),
                new VRBindingEntry("R-Stick", "Look Turn"),
            };

            if (hasJetpack)
            {
                entries.Add(new VRBindingEntry("A", "Jetpack"));
                entries.Add(new VRBindingEntry("L3", "Hover"));
            }

            if (hasLights)
            {
                entries.Add(new VRBindingEntry("Y", "Headlights"));
            }

            entries.Add(new VRBindingEntry("X", "Unflip / Reset"));
            entries.Add(new VRBindingEntry("B", "Exit Rover"));
            return entries;
        }

        /// <summary>
        /// Concise quick-reference bullets for the Main Menu right terminal wing.
        /// </summary>
        public static string BuildMainMenuQuickGuideText()
        {
            return $"• {DominantTriggerShort}: Click UI / Use Tool / Mine\n" +
                   $"• {ActiveGripLabel}: Interact / Consume / Stack (+Trigger)\n" +
                   "• Left Menu: Pause   • B: Backpack\n" +
                   $"• {OffhandTriggerShort} (in UI): Swap Menu Laser";
        }

        /// <summary>
        /// Two-column field manual content for VRSetupWizard Step 3, keeping hand labels dynamic.
        /// </summary>
        public static void BuildQuickFieldManualBodies(out string leftBody, out string rightBody)
        {
            leftBody =
                "Left Stick  —  Walk  (Click L3 = Sprint)\n" +
                "Right Stick  —  Turn / Cycle Tool / Rotate Build\n" +
                $"{DominantTriggerLabel}  —  Mine / Harvest / Build\n" +
                $"{DominantGripLabel}  —  Deconstruct / Cancel Build\n" +
                $"{OffhandGripLabel}  —  Teleport Arc (Hybrid mode)\n" +
                "A  —  Jump / Hold for Jetpack\n" +
                $"B  —  Inventory / Back   |   {ConstructionMenuHintShort}  —  Build Menu\n" +
                $"{BuildWheelHintShort}  —  Build Wheel (Pinned & Recent)\n" +
                "Y  —  Flashlight   |   Left Menu  —  Pause";

            rightBody =
                $"Raise {OffhandName} Wrist  —  Holographic Watch\n" +
                "   (Tap/swipe tabs with your other hand!)\n" +
                $"{OffhandTriggerShort} + R-Stick (U/D)  —  Build Distance\n" +
                "Any Grip + Trigger (UI)  —  Transfer Whole Stack\n" +
                $"{ActiveGripLabel} Click (UI)  —  Consume / Right-Click\n" +
                "Nomad Rover:\n" +
                "   R-Trigger Gas  |  L-Trigger Brake & Reverse\n" +
                "   L-Stick Steer  |  A Jetpack  |  B Exit  |  Y Lights";
        }

        /// <summary>
        /// Rotated loading/welcome tips shown in VRMainMenuBadge.
        /// </summary>
        public static string[] BuildMainMenuTips()
        {
            return new[]
            {
                $"TIP: Pull {OffhandTriggerShort} (or Trigger on your other hand) in any menu to hand off the laser pointer.",
                "TIP: Hold Any Grip + Active Trigger in inventory or storage to transfer an entire stack at once.",
                $"TIP: Click {ActiveGripLabel} on food, water, or oxygen in inventory to consume it.",
                $"TIP: Raise your {OffhandName} wrist to view oxygen, compass, Ti, objectives, and pinned recipes.",
                $"TIP: Bring your {DominantHandName} hand near the wrist watch to tap tabs or swipe Vitals / Terra.",
                $"TIP: While building, hold {OffhandTriggerShort} + Right Stick Up/Down to adjust hologram distance.",
                "TIP: In the Nomad Rover, press Y for headlights, X to unflip, and A for Rover jetpack.",
                "TIP: Reopen Quick Setup or calibrate your height anytime from Options -> VR.",
                $"TIP: {BuildWheelHintShort} to open the 2-ring Build Wheel; tap the star on any build card to pin favorites.",
                "SENTINEL CORP: Reminder — falling meteors are not collectible resources.",
                "SENTINEL CORP: Please refrain from deconstructing your own habitat while standing inside it."
            };
        }

        /// <summary>
        /// Maps vanilla InputAction names (from UpdateInputBindingText and {binding:...} localization tags)
        /// to concise VR controller labels while KBM mode remains enforced under the hood.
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
                    vrLabel = "L-Stick";
                    return true;
                case "LookDirection":
                case "ThirdPersonLookDirection":
                    vrLabel = "R-Stick";
                    return true;
                case "Run":
                    vrLabel = "L3";
                    return true;
                case "Jump":
                    vrLabel = "A";
                    return true;
                case "Action":
                    vrLabel = DominantTriggerShort;
                    return true;
                case "CancelAction":
                    vrLabel = DominantGripShort;
                    return true;
                case "OpenInventory":
                    vrLabel = "B";
                    return true;
                case "OpenConstruction":
                    vrLabel = ConstructionMenuHintShort;
                    return true;
                case "ToggleLight":
                    vrLabel = "Y";
                    return true;
                case "RotateObject":
                case "RotateObjectKey":
                case "RotateObjectKey2":
                    vrLabel = "R-Stick U/D";
                    return true;
                case "Escape":
                    vrLabel = "Left Menu";
                    return true;
                case "CloseUi":
                case "Cancel":
                    vrLabel = "B";
                    return true;
                case "OpenChatWindow":
                    vrLabel = "R3";
                    return true;
                case "ShowMap":
                    vrLabel = "Watch (MAP)";
                    return true;
                case "AccessibilityKey":
                    vrLabel = "Any Grip + Trigger";
                    return true;
                case "RecipePin":
                    vrLabel = ActiveGripLabel;
                    return true;
                case "EquipItem":
                    vrLabel = "Active Trigger";
                    return true;
                case "VehicleGamepadThrottle":
                    vrLabel = "R-Trigger";
                    return true;
                case "VehicleGamepadBrake":
                    vrLabel = "L-Trigger";
                    return true;
                case "VehicleJetpack":
                    vrLabel = "A";
                    return true;
                case "Unstuck":
                    vrLabel = VRVehicleController.IsDriving ? "X" : "Pause -> Unstuck";
                    return true;
                case "ResetVehicle":
                    vrLabel = "X";
                    return true;
                case "SwitchThirdPersonView":
                    vrLabel = "VR 1st-Person";
                    return true;
                case "Submit":
                    vrLabel = "Trigger / A";
                    return true;
                case "Click":
                    vrLabel = "Active Trigger";
                    return true;
                case "RightClick":
                    vrLabel = ActiveGripLabel;
                    return true;
                case "ScrollWheel":
                    vrLabel = "Active Stick";
                    return true;
                case "Navigate":
                    vrLabel = "Active Stick";
                    return true;
                case "Point":
                    vrLabel = "VR Laser";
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
