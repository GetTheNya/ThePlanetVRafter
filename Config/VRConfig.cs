using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.XR.OpenXR;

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

    /// <summary>
    /// Centralized configuration manager for The Planet VRafter mod.
    /// Exposes settings via BepInEx ConfigFile (auto-saved to BepInEx/config/com.getthenya.theplanetvrafter.cfg).
    /// </summary>
    public static class VRConfig {
        // --- General & Initialization ---
        public static ConfigEntry<bool> RequireVrFlag { get; private set; } = null!;
        public static ConfigEntry<float> StartupDelay { get; private set; } = null!;
        public static ConfigEntry<OpenXRSettings.RenderMode> RenderMode { get; private set; } = null!;

        // --- Menus & Windows UI ---
        public static ConfigEntry<float> MenuDistance { get; private set; } = null!;
        public static ConfigEntry<float> MenuScale { get; private set; } = null!;

        // --- In-Game HUD ---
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

        // --- Gameplay & Controls ---
        public static ConfigEntry<bool> HoldToMine { get; private set; } = null!;
        public static ConfigEntry<Handedness> DominantHand { get; private set; } = null!;
        public static ConfigEntry<FlashlightMount> FlashlightPosition { get; private set; } = null!;
        public static ConfigEntry<bool> ShowAimReticle { get; private set; } = null!;
        public static ConfigEntry<Vector3> MultitoolPositionOffset { get; private set; } = null!;
        public static ConfigEntry<Vector3> MultitoolRotationOffset { get; private set; } = null!;
        public static ConfigEntry<float> MultitoolScale { get; private set; } = null!;

        public static void Initialize(ConfigFile config) {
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

            RenderMode = config.Bind(
                "General",
                "RenderMode",
                OpenXRSettings.RenderMode.MultiPass,
                new ConfigDescription("Stereoscopic OpenXR rendering mode. MultiPass (required for flat game URP injection) or SinglePassInstanced.")
            );

            // 2. Menus & Windows UI
            MenuDistance = config.Bind(
                "UI - Menus & Windows",
                "MenuDistance",
                1.8f,
                new ConfigDescription("Distance in meters from player head to floating menus, inventory, and crafting screens.",
                    new AcceptableValueRange<float>(0.5f, 5.0f))
            );

            MenuScale = config.Bind(
                "UI - Menus & Windows",
                "MenuScale",
                0.001f,
                new ConfigDescription("Scale factor for 3D menus and windows (0.001 = ~1.92m wide for 1080p).",
                    new AcceptableValueRange<float>(0.0002f, 0.005f))
            );

            // 3. In-Game HUD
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
                new ConfigDescription("Enables URP post-processing (ACES Tonemapping, Color Grading, Bloom) in VR using XR-compiled shaders from theplanetvrafter_shaders.")
            );

            EnableBeautify = config.Bind(
                "Graphics - Post-Processing",
                "EnableBeautify",
                true,
                new ConfigDescription("Keeps the game's BeautifyRendererFeature (sharpening, edge AA, lens dirt) enabled in VR. Disable if you notice stereo artifacts or want extra GPU headroom.")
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
                new ConfigDescription("Disables the game's static screen-edge vignette (0.25 intensity in Global Volume).")
            );

            // 7. Locomotion & Turning
            LocomotionType = config.Bind(
                "Locomotion",
                "LocomotionType",
                LocomotionMode.Hybrid,
                new ConfigDescription("Locomotion mode: Smooth (left stick walk), Teleport (left stick forward to aim & release), or Hybrid (left stick walk + hold Left Grip to teleport).")
            );

            MovementOrientation = config.Bind(
                "Locomotion",
                "MovementOrientation",
                LocomotionOrientation.Head,
                new ConfigDescription("Forward direction reference for Left Thumbstick movement: Head (HMD gaze) or LeftHand (left controller direction).")
            );

            TurningMode = config.Bind(
                "Locomotion",
                "TurningMode",
                TurnMode.Snap,
                new ConfigDescription("Right Thumbstick horizontal turning style: Snap or Smooth.")
            );

            SnapTurnAngle = config.Bind(
                "Locomotion",
                "SnapTurnAngle",
                45f,
                new ConfigDescription("Degrees rotated per Snap Turn flick.",
                    new AcceptableValueRange<float>(15f, 90f))
            );

            SmoothTurnSpeed = config.Bind(
                "Locomotion",
                "SmoothTurnSpeed",
                120f,
                new ConfigDescription("Degrees per second for Smooth Turn at full stick deflection.",
                    new AcceptableValueRange<float>(30f, 240f))
            );

            ThumbstickDeadzone = config.Bind(
                "Locomotion",
                "ThumbstickDeadzone",
                0.15f,
                new ConfigDescription("Inner radial/axial deadzone for controller thumbsticks (applies to movement, smooth turning, and UI scrolling).",
                    new AcceptableValueRange<float>(0.0f, 0.5f))
            );

            // 8. Gameplay & Controls
            HoldToMine = config.Bind(
                "Gameplay",
                "HoldToMine",
                true,
                new ConfigDescription("Mining trigger behavior. True = VR style (hold Right Trigger to mine, release to stop). False = Vanilla style (single press to start mining until complete or looking away).")
            );

            DominantHand = config.Bind(
                "Gameplay",
                "DominantHand",
                Handedness.Right,
                new ConfigDescription("Dominant hand for multitool, aiming ray, UI laser, and primary trigger/grip actions (Right or Left).")
            );

            FlashlightPosition = config.Bind(
                "Gameplay",
                "FlashlightPosition",
                FlashlightMount.Multitool,
                new ConfigDescription("Mounting point for the player flashlight: Multitool (barrel), Offhand (free hand), or Head (helmet headlamp).")
            );

            ShowAimReticle = config.Bind(
                "Gameplay",
                "ShowAimReticle",
                true,
                new ConfigDescription("Shows a subtle 3D laser dot at the multitool aim hit position for precise targeting.")
            );

            MultitoolPositionOffset = config.Bind(
                "Controllers",
                "MultitoolPositionOffset",
                new Vector3(0f, 0.02f, 0.06f),
                new ConfigDescription("Local position offset for the detached multitool on the dominant controller (X is mirrored for Left hand).")
            );

            MultitoolRotationOffset = config.Bind(
                "Controllers",
                "MultitoolRotationOffset",
                new Vector3(45f, 0f, 0f),
                new ConfigDescription("Local Euler rotation offset for the detached multitool (Y and Z are mirrored for Left hand).")
            );

            MultitoolScale = config.Bind(
                "Controllers",
                "MultitoolScale",
                0.8f,
                new ConfigDescription("Uniform scale of the detached 6DOF multitool in VR.",
                    new AcceptableValueRange<float>(0.4f, 1.4f))
            );
        }
    }
}
