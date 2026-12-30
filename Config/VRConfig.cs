using BepInEx.Configuration;
using UnityEngine;

namespace ThePlanetVRafter.Config {
    public enum LocomotionOrientation {
        Head,
        LeftHand
    }

    public enum TurnMode {
        Snap,
        Smooth
    }

    public enum LocomotionMode {
        Smooth,
        Teleport,
        Hybrid
    }

    public enum Handedness {
        Right,
        Left
    }

    public enum FlashlightMount {
        Multitool,
        Offhand,
        Head
    }

    public enum FlightDirectionMode {
        Head,
        Offhand,
        DominantHand
    }

    public enum VehicleHorizonMode {
        Full,
        Soft,
        Off
    }

    public enum PlayMode {
        Seated,
        Standing
    }

    public enum BuildWheelTriggerMode {
        HoldForWheel,
        TapForWheel
    }

    public enum ControllerIconProfile {
        Auto,
        MetaQuest,
        PSVR2,
        ValveIndex
    }
    
    /// <summary>
    /// SSOT tag placed in BepInEx ConfigDescription.Tags to expose an entry
    /// in the in-game Options -> VR tab.
    /// </summary>
    public sealed class VRUiOption {
        public string Category { get; }
        public string Label { get; }
        public int Order { get; }
        public float Step { get; }
        public string Format { get; }
        public float DisplayMultiplier { get; }

        public VRUiOption(
            string category,
            string label,
            int order,
            float step = 0f,
            string format = "{0:0.##}",
            float displayMultiplier = 1f) {
            Category = category;
            Label = label;
            Order = order;
            Step = step;
            Format = format;
            DisplayMultiplier = displayMultiplier;
        }
    }

    /// <summary>
    /// Centralized configuration manager for The Planet VRafter mod.
    /// Exposes settings via BepInEx ConfigFile (auto-saved to BepInEx/config/com.getthenya.theplanetvrafter.cfg).
    /// </summary>
    public static class VRConfig {
        public static ConfigFile? File { get; private set; }

        // --- General & Initialization ---
        public static ConfigEntry<bool> RequireVrFlag { get; private set; } = null!;
        public static ConfigEntry<float> StartupDelay { get; private set; } = null!;
        public static ConfigEntry<int> CompletedSetupVersion { get; private set; } = null!;
        public static ConfigEntry<bool> CheckForUpdates { get; private set; } = null!;

        // --- Menus & Windows UI ---
        public static ConfigEntry<float> MenuDistance { get; private set; } = null!;
        public static ConfigEntry<float> MenuScale { get; private set; } = null!;
        public static ConfigEntry<ControllerIconProfile> ControllerIcons { get; private set; } = null!;
        public static ConfigEntry<PlayMode> PlayStyle { get; private set; } = null!;
        public static ConfigEntry<float> PlayerHeight { get; private set; } = null!;
        public static ConfigEntry<bool> ShowHandGloves { get; private set; } = null!;

        // --- In-Game HUD ---
        public static ConfigEntry<bool> EnableWristHud { get; private set; } = null!;
        public static ConfigEntry<bool> WristHudGlanceOnly { get; private set; } = null!;
        public static ConfigEntry<float> HudDistance { get; private set; } = null!;
        public static ConfigEntry<float> HudScale { get; private set; } = null!;
        public static ConfigEntry<float> HudFollowSpeed { get; private set; } = null!;
        public static ConfigEntry<bool> PreventTerrainClipping { get; private set; } = null!;

        // --- In-VR Virtual Cursor ---
        public static ConfigEntry<bool> EnableVirtualCursor { get; private set; } = null!;
        public static ConfigEntry<float> CursorSize { get; private set; } = null!;
        public static ConfigEntry<Color> CursorColor { get; private set; } = null!;
        public static ConfigEntry<float> VrDragThreshold { get; private set; } = null!;

        // --- Controllers ---
        public static ConfigEntry<Vector3> ControllerPositionOffset { get; private set; } = null!;
        public static ConfigEntry<Vector3> ControllerRotationOffset { get; private set; } = null!;
        
        // --- Graphics & Post-Processing ---
        public static ConfigEntry<bool> EnablePostProcessing { get; private set; } = null!;
        public static ConfigEntry<bool> EnableBeautify { get; private set; } = null!;
        public static ConfigEntry<bool> DisableDepthOfField { get; private set; } = null!;
        public static ConfigEntry<bool> DisableChromaticAberration { get; private set; } = null!;
        public static ConfigEntry<bool> DisableGameVignette { get; private set; } = null!;

        // --- Locomotion & Turning ---
        public static ConfigEntry<LocomotionMode> LocomotionType { get; private set; } = null!;
        public static ConfigEntry<LocomotionOrientation> MovementOrientation { get; private set; } = null!;
        public static ConfigEntry<TurnMode> TurningMode { get; private set; } = null!;
        public static ConfigEntry<float> SnapTurnAngle { get; private set; } = null!;
        public static ConfigEntry<float> SmoothTurnSpeed { get; private set; } = null!;
        public static ConfigEntry<float> ThumbstickDeadzone { get; private set; } = null!;
        public static ConfigEntry<FlightDirectionMode> FlightDirection { get; private set; } = null!;

        // --- Vehicles ---
        public static ConfigEntry<VehicleHorizonMode> VehicleHorizonStabilization { get; private set; } = null!;
        public static ConfigEntry<bool> EnableRoverWindshieldHud { get; private set; } = null!;
        public static ConfigEntry<float> VehicleSeatHeightOffset { get; private set; } = null!;
        public static ConfigEntry<float> VehicleSeatForwardOffset { get; private set; } = null!;

        // --- Haptics ---
        public static ConfigEntry<bool> EnableHaptics { get; private set; } = null!;
        public static ConfigEntry<float> HapticsIntensity { get; private set; } = null!;
        public static ConfigEntry<bool> EnableUiHaptics { get; private set; } = null!;

        // --- Comfort ---
        public static ConfigEntry<float> ComfortVignetteIntensity { get; private set; } = null!;
        public static ConfigEntry<bool> TeleportBlink { get; private set; } = null!;

        // --- Gameplay & Controls ---
        public static ConfigEntry<bool> HoldToMine { get; private set; } = null!;
        public static ConfigEntry<BuildWheelTriggerMode> BuildWheelTrigger { get; private set; } = null!;
        public static ConfigEntry<string> BuildWheelPinnedIds { get; private set; } = null!;
        public static ConfigEntry<string> BuildWheelRecentIds { get; private set; } = null!;
        public static ConfigEntry<Handedness> DominantHand { get; private set; } = null!;
        public static ConfigEntry<FlashlightMount> FlashlightPosition { get; private set; } = null!;
        public static ConfigEntry<bool> ShowAimReticle { get; private set; } = null!;
        public static ConfigEntry<Vector3> MultitoolPositionOffset { get; private set; } = null!;
        public static ConfigEntry<Vector3> MultitoolRotationOffset { get; private set; } = null!;
        public static ConfigEntry<float> MultitoolScale { get; private set; } = null!;

        public static void Initialize(ConfigFile config) {
            File = config;

            // 1. General
            RequireVrFlag = config.Bind(
                "General",
                "RequireVrFlag",
                true,
                new ConfigDescription("When true, the mod only initializes VR if the '-vr' command line argument is present. Allows running the game in standard flat mode when launched normally.")
            );

            StartupDelay = config.Bind(
                "General",
                "StartupDelay",
                1.5f,
                new ConfigDescription("Seconds to wait on game launch for graphics device to settle before initializing VR.",
                    new AcceptableValueRange<float>(0.5f, 5.0f))
            );

            CompletedSetupVersion = config.Bind(
                "General",
                "CompletedSetupVersion",
                0,
                new ConfigDescription("Internal version of the completed first-time VR Quick Setup wizard. Set to 0 to show it again on next launch.")
            );

            CheckForUpdates = config.Bind(
                "General",
                "CheckForUpdates",
                true,
                new ConfigDescription("Checks GitHub once on game startup for newer stable releases of The Planet VRafter.",
                    null,
                    new VRUiOption("VR Mod & Updates", "Check for Updates on Startup", 400))
            );

            // 2. Menus & Windows UI
            MenuDistance = config.Bind(
                "UI - Menus & Windows",
                "MenuDistance",
                1.8f,
                new ConfigDescription("Distance in meters from player head to floating menus, inventory, and crafting screens.",
                    new AcceptableValueRange<float>(0.8f, 3.0f),
                    new VRUiOption("VR UI & View", "Menu Distance", 210, step: 0.05f, format: "{0:0.00} m"))
            );

            MenuScale = config.Bind(
                "UI - Menus & Windows",
                "MenuScale",
                0.001f,
                new ConfigDescription("Scale factor for 3D menus and windows (0.001 = ~1.92m wide for 1080p).",
                    new AcceptableValueRange<float>(0.0006f, 0.002f),
                    new VRUiOption("VR UI & View", "Menu Scale", 220, step: 0.00005f, format: "{0:0.00}x", displayMultiplier: 1000f))
            );

            ControllerIcons = config.Bind(
                "UI - Menus & Windows",
                "ControllerIcons",
                ControllerIconProfile.Auto,
                new ConfigDescription("Button icon style used across menus, hints, and overlays (Auto detects your connected headset/controllers).",
                    null,
                    new VRUiOption("VR UI & View", "Controller Icons", 225))
            );

            PlayStyle = config.Bind(
                "Comfort",
                "PlayMode",
                PlayMode.Seated,
                new ConfigDescription("VR tracking origin mode: Seated (Device eye-level origin) or Standing (Floor origin with 1:1 real-world height).",
                    null,
                    new VRUiOption("VR UI & View", "Play Mode", 201))
            );

            PlayerHeight = config.Bind(
                "Comfort",
                "PlayerHeight",
                1.75f,
                new ConfigDescription("Your height in meters. Used to calibrate floor height in Standing mode and virtual eye height in Seated mode. Press Calibrate while standing straight to measure automatically.",
                    new AcceptableValueRange<float>(1.00f, 2.20f),
                    new VRUiOption("VR UI & View", "Player Height", 202, step: 0.01f, format: "{0:0.00} m"))
            );

            ShowHandGloves = config.Bind(
                "Comfort",
                "ShowHandGloves",
                true,
                new ConfigDescription("Shows the astronaut's 3D gloves on your hands while in-game (hides Touch controller models during in-game menus and teleport).",
                    null,
                    new VRUiOption("VR UI & View", "Show Astronaut Gloves", 205))
            );

            // 3. In-Game HUD
            EnableWristHud = config.Bind(
                "UI - In-Game HUD",
                "EnableWristHud",
                true,
                new ConfigDescription("Moves oxygen, water, health, compass, Ti, tasks, pinned recipes, Map, and a Pause Menu shortcut icon to a diegetic holographic watch on your offhand wrist.",
                    null,
                    new VRUiOption("VR UI & View", "Holographic Wrist Watch", 205))
            );

            WristHudGlanceOnly = config.Bind(
                "UI - In-Game HUD",
                "WristHudGlanceOnly",
                true,
                new ConfigDescription("Illuminates the wrist hologram only when you raise and look at your wrist. Disable to keep it always visible.",
                    null,
                    new VRUiOption("VR UI & View", "Watch Glance Activation", 208))
            );

            HudDistance = config.Bind(
                "UI - In-Game HUD",
                "HudDistance",
                1.25f,
                new ConfigDescription("Distance in meters from player head to in-game HUD gauges, oxygen, and compass.",
                    new AcceptableValueRange<float>(0.5f, 3.0f))
            );

            HudScale = config.Bind(
                "UI - In-Game HUD",
                "HudScale",
                0.00075f,
                new ConfigDescription("Scale factor for in-game HUD gauges and indicators.",
                    new AcceptableValueRange<float>(0.0001f, 0.003f))
            );

            HudFollowSpeed = config.Bind(
                "UI - In-Game HUD",
                "HudFollowSpeed",
                12.0f,
                new ConfigDescription("Smoothing speed for HUD following gaze rotation. Higher values follow faster.",
                    new AcceptableValueRange<float>(1.0f, 30.0f))
            );

            PreventTerrainClipping = config.Bind(
                "UI - In-Game HUD",
                "PreventTerrainClipping",
                true,
                new ConfigDescription("Forces UI shaders to render through terrain and rocks, preventing geometry clipping.")
            );

            // 4. In-VR Virtual Cursor
            EnableVirtualCursor = config.Bind(
                "UI - Virtual Cursor",
                "EnableVirtualCursor",
                true,
                new ConfigDescription("Renders a glowing in-headset mouse reticle on 3D UI screens when mouse is unlocked.")
            );

            CursorSize = config.Bind(
                "UI - Virtual Cursor",
                "CursorSize",
                28.0f,
                new ConfigDescription("Diameter in UI pixels of the virtual mouse pointer.",
                    new AcceptableValueRange<float>(8.0f, 64.0f))
            );

            CursorColor = config.Bind(
                "UI - Virtual Cursor",
                "CursorColor",
                new Color(0.2f, 0.85f, 1f, 0.95f),
                new ConfigDescription("RGBA color of the in-headset virtual cursor reticle.")
            );

            VrDragThreshold = config.Bind(
                "UI - Virtual Cursor",
                "VrDragThreshold",
                35.0f,
                new ConfigDescription("Minimum UI pixel movement before a pointer press is treated as a drag instead of a click. Helps prevent hand tremor from turning clicks into drags in VR.",
                    new AcceptableValueRange<float>(10.0f, 100.0f))
            );

            // 5. Controllers
            ControllerPositionOffset = config.Bind(
                "Controllers",
                "PositionOffset",
                new Vector3(0f, 0f, 0.05f),
                new ConfigDescription("Local position offset for right controller model (X is mirrored for left).")
            );

            ControllerRotationOffset = config.Bind(
                "Controllers",
                "RotationOffset",
                new Vector3(50.0f, 0f, 0f),
                new ConfigDescription("Local Euler rotation offset for right controller model (Y and Z are mirrored for left).")
            );
            
            // 6. Graphics & Post-Processing
            EnablePostProcessing = config.Bind(
                "Graphics - Post-Processing",
                "EnablePostProcessing",
                true,
                new ConfigDescription("Enables URP post-processing (ACES Tonemapping, Color Grading, Bloom) in VR using XR-compiled shaders from theplanetvrafter_shaders.",
                    null,
                    new VRUiOption("VR Graphics", "VR Post-Processing", 310))
            );

            EnableBeautify = config.Bind(
                "Graphics - Post-Processing",
                "EnableBeautify",
                true,
                new ConfigDescription("Keeps the game's BeautifyRendererFeature (sharpening, edge AA, lens dirt) enabled in VR. Disable if you notice stereo artifacts or want extra GPU headroom.",
                    null,
                    new VRUiOption("VR Graphics", "Beautify Sharpening", 320))
            );

            DisableDepthOfField = config.Bind(
                "Graphics - Post-Processing",
                "DisableDepthOfField",
                true,
                new ConfigDescription("Disables Depth of Field blur in VR for visual comfort and GPU performance.")
            );

            DisableChromaticAberration = config.Bind(
                "Graphics - Post-Processing",
                "DisableChromaticAberration",
                true,
                new ConfigDescription("Disables Chromatic Aberration in VR to avoid compounding headset lens dispersion.")
            );

            DisableGameVignette = config.Bind(
                "Graphics - Post-Processing",
                "DisableGameVignette",
                false,
                new ConfigDescription("Disables the game's static screen-edge vignette (0.25 intensity in Global Volume).",
                    null,
                    new VRUiOption("VR Graphics", "Disable Game Vignette", 330))
            );

            // 7. Locomotion & Turning
            LocomotionType = config.Bind(
                "Locomotion",
                "LocomotionType",
                LocomotionMode.Hybrid,
                new ConfigDescription("Locomotion mode: Smooth (left stick walk), Teleport (left stick forward to aim & release), or Hybrid (left stick walk + hold Left Grip to teleport).",
                    null,
                    new VRUiOption("Locomotion & Turning", "Locomotion Mode", 10))
            );

            MovementOrientation = config.Bind(
                "Locomotion",
                "MovementOrientation",
                LocomotionOrientation.Head,
                new ConfigDescription("Forward direction reference for Left Thumbstick movement: Head (HMD gaze) or LeftHand (left controller direction).",
                    null,
                    new VRUiOption("Locomotion & Turning", "Move Direction", 20))
            );

            FlightDirection = config.Bind(
                "Locomotion",
                "FlightDirection",
                FlightDirectionMode.Head,
                new ConfigDescription("3D direction reference for Jetpack flight, swimming, and zero-gravity movement: Head, Offhand, or DominantHand.",
                    null,
                    new VRUiOption("Locomotion & Turning", "Jetpack & Swim Direction", 25))
            );

            TurningMode = config.Bind(
                "Locomotion",
                "TurningMode",
                TurnMode.Snap,
                new ConfigDescription("Right Thumbstick horizontal turning style: Snap or Smooth.",
                    null,
                    new VRUiOption("Locomotion & Turning", "Turn Mode", 30))
            );

            SnapTurnAngle = config.Bind(
                "Locomotion",
                "SnapTurnAngle",
                45f,
                new ConfigDescription("Degrees rotated per Snap Turn flick.",
                    new AcceptableValueRange<float>(15f, 90f),
                    new VRUiOption("Locomotion & Turning", "Snap Turn Angle", 40, step: 5f, format: "{0:0}°"))
            );

            SmoothTurnSpeed = config.Bind(
                "Locomotion",
                "SmoothTurnSpeed",
                120f,
                new ConfigDescription("Degrees per second for Smooth Turn at full stick deflection.",
                    new AcceptableValueRange<float>(30f, 240f),
                    new VRUiOption("Locomotion & Turning", "Smooth Turn Speed", 50, step: 5f, format: "{0:0}°/s"))
            );

            ThumbstickDeadzone = config.Bind(
                "Locomotion",
                "ThumbstickDeadzone",
                0.15f,
                new ConfigDescription("Inner radial/axial deadzone for controller thumbsticks (applies to movement, smooth turning, and UI scrolling).",
                    new AcceptableValueRange<float>(0.0f, 0.5f),
                    new VRUiOption("Locomotion & Turning", "Thumbstick Deadzone", 60, step: 0.01f, format: "{0:0.00}"))
            );

            // 8. Gameplay & Controls
            HoldToMine = config.Bind(
                "Gameplay",
                "HoldToMine",
                true,
                new ConfigDescription("Mining trigger behavior. True = VR style (hold Right Trigger to mine, release to stop). False = Vanilla style (single press to start mining until complete or looking away).",
                    null,
                    new VRUiOption("Gameplay & Hands", "Hold Trigger to Mine", 120))
            );

            BuildWheelTrigger = config.Bind(
                "Gameplay",
                "BuildWheelTrigger",
                BuildWheelTriggerMode.HoldForWheel,
                new ConfigDescription("Behavior for the X construction button: HoldForWheel (Hold X = Build Wheel, Tap X = full Build Menu) or TapForWheel (Tap X = Build Wheel, Hold X = full Build Menu).",
                    null,
                    new VRUiOption("Gameplay & Hands", "Build Wheel Trigger", 125))
            );

            BuildWheelPinnedIds = config.Bind(
                "Gameplay",
                "BuildWheelPinnedIds",
                string.Empty,
                new ConfigDescription("Internal comma-separated list of pinned constructible IDs shown on the inner Build Wheel ring (max 6).")
            );

            BuildWheelRecentIds = config.Bind(
                "Gameplay",
                "BuildWheelRecentIds",
                string.Empty,
                new ConfigDescription("Internal comma-separated MRU list of recently built constructible IDs shown on the outer Build Wheel ring.")
            );

            DominantHand = config.Bind(
                "Gameplay",
                "DominantHand",
                Handedness.Right,
                new ConfigDescription("Dominant hand for multitool, aiming ray, UI laser, and primary trigger/grip actions (Right or Left).",
                    null,
                    new VRUiOption("Gameplay & Hands", "Dominant Hand", 110))
            );

            FlashlightPosition = config.Bind(
                "Gameplay",
                "FlashlightPosition",
                FlashlightMount.Multitool,
                new ConfigDescription("Mounting point for the player flashlight: Multitool (barrel), Offhand (free hand), or Head (helmet headlamp).",
                    null,
                    new VRUiOption("Gameplay & Hands", "Flashlight Mount", 130))
            );

            ShowAimReticle = config.Bind(
                "Gameplay",
                "ShowAimReticle",
                true,
                new ConfigDescription("Shows a subtle 3D laser dot at the multitool aim hit position for precise targeting.",
                    null,
                    new VRUiOption("Gameplay & Hands", "3D Aim Dot", 140))
            );

            MultitoolPositionOffset = config.Bind(
                "Controllers",
                "MultitoolPositionOffset",
                new Vector3(0.0095f, -0.0325f, 0.0345f),
                new ConfigDescription("Local position offset for the detached multitool on the dominant controller (X is mirrored for Left hand).")
            );

            MultitoolRotationOffset = config.Bind(
                "Controllers",
                "MultitoolRotationOffset",
                new Vector3(70.65f, 34.35f, 23.58f),
                new ConfigDescription("Local Euler rotation offset for the detached multitool (Y and Z are mirrored for Left hand).")
            );

            MultitoolScale = config.Bind(
                "Controllers",
                "MultitoolScale",
                0.830f,
                new ConfigDescription("Uniform scale of the detached 6DOF multitool in VR.",
                    new AcceptableValueRange<float>(0.4f, 1.4f))
            );

            // 9. Vehicles
            VehicleHorizonStabilization = config.Bind(
                "Vehicles",
                "HorizonStabilization",
                VehicleHorizonMode.Full,
                new ConfigDescription("Stabilizes Rover cockpit horizon over bumpy terrain: Full (level horizon), Soft (gentle damped tilt), or Off (chassis-locked).",
                    null,
                    new VRUiOption("Vehicles", "Rover Horizon Stabilization", 160))
            );

            EnableRoverWindshieldHud = config.Bind(
                "Vehicles",
                "EnableWindshieldHud",
                true,
                new ConfigDescription("Projects a diegetic holographic HUD (speed arc, compass strip, trunk slots, oxygen, and headlights status) onto the Nomad Rover windshield.",
                    null,
                    new VRUiOption("Vehicles", "Rover Windshield Hologram", 165))
            );

            VehicleSeatHeightOffset = config.Bind(
                "Vehicles",
                "SeatHeightOffset",
                0.0f,
                new ConfigDescription("Vertical eye-height calibration inside the Nomad Rover cabin (meters).",
                    new AcceptableValueRange<float>(-0.4f, 0.4f),
                    new VRUiOption("Vehicles", "Rover Seat Height", 170, step: 0.02f, format: "{0:+0.00;-0.00;0.00} m"))
            );

            VehicleSeatForwardOffset = config.Bind(
                "Vehicles",
                "SeatForwardOffset",
                0.0f,
                new ConfigDescription("Forward/back seating offset inside the Nomad Rover cabin (meters).",
                    new AcceptableValueRange<float>(-0.4f, 0.4f),
                    new VRUiOption("Vehicles", "Rover Seat Forward", 175, step: 0.02f, format: "{0:+0.00;-0.00;0.00} m"))
            );

            // 10. Haptics
            EnableHaptics = config.Bind(
                "Haptics",
                "EnableHaptics",
                true,
                new ConfigDescription("Master toggle for OpenXR controller haptic feedback.",
                    null,
                    new VRUiOption("VR Haptics", "Enable Haptics", 250))
            );

            HapticsIntensity = config.Bind(
                "Haptics",
                "HapticsIntensity",
                1.0f,
                new ConfigDescription("Global haptic feedback strength multiplier.",
                    new AcceptableValueRange<float>(0.1f, 1.5f),
                    new VRUiOption("VR Haptics", "Haptics Intensity", 260, step: 0.05f, format: "{0:0}%", displayMultiplier: 100f))
            );

            EnableUiHaptics = config.Bind(
                "Haptics",
                "EnableUiHaptics",
                true,
                new ConfigDescription("Enables crisp micro-clicks when hovering and clicking UI buttons, inventory slots, sliders, and virtual keyboard keys.",
                    null,
                    new VRUiOption("VR Haptics", "UI Hover & Click Haptics", 270))
            );

            // 11. Comfort
            ComfortVignetteIntensity = config.Bind(
                "Comfort",
                "VignetteIntensity",
                0.35f,
                new ConfigDescription("Dynamic peripheral darkening during fast movement, smooth turning, jetpack flight, and rover driving (0% disables it).",
                    new AcceptableValueRange<float>(0.0f, 1.0f),
                    new VRUiOption("VR Comfort", "Comfort Vignette", 230, step: 0.05f, format: "{0:0}%", displayMultiplier: 100f))
            );

            TeleportBlink = config.Bind(
                "Comfort",
                "TeleportBlink",
                true,
                new ConfigDescription("Applies a brief blink fade during teleportation for visual comfort.",
                    null,
                    new VRUiOption("VR Comfort", "Teleport Blink Fade", 235))
            );
        }

        /// <summary>
        /// Restores every calibration offset (controller model, detached multitool, rover seat)
        /// to the default value it was bound with, then writes the config once.
        /// All of these entries are read every frame, so the new values apply immediately.
        /// </summary>
        public static void ResetCalibrationOffsets() {
            ConfigFile? file = File;
            bool prevAutoSave = file != null && file.SaveOnConfigSet;
            if (file != null) {
                file.SaveOnConfigSet = false;
            }

            try {
                ControllerPositionOffset.Value = GetDefault(ControllerPositionOffset);
                ControllerRotationOffset.Value = GetDefault(ControllerRotationOffset);
                MultitoolPositionOffset.Value = GetDefault(MultitoolPositionOffset);
                MultitoolRotationOffset.Value = GetDefault(MultitoolRotationOffset);
                MultitoolScale.Value = GetDefault(MultitoolScale);
                VehicleSeatHeightOffset.Value = GetDefault(VehicleSeatHeightOffset);
                VehicleSeatForwardOffset.Value = GetDefault(VehicleSeatForwardOffset);
            }
            finally {
                if (file != null) {
                    file.SaveOnConfigSet = prevAutoSave;
                }
            }

#if DEBUG
            // Drop live calibration overrides from the debug calibrator so the defaults win.
            Diagnostics.VROffsetCalibrator.ClearSessionOverrides();
#endif

            try {
                file?.Save();
            }
            catch (System.Exception ex) {
                Plugin.Logger.LogWarning($"[VRConfig] Failed saving config after calibration reset: {ex.Message}");
            }
        }

        private static T GetDefault<T>(ConfigEntry<T> entry) {
            return entry.DefaultValue is T value ? value : entry.Value;
        }
    }
}
