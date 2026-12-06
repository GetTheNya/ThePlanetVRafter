# The Planet VRafter - Development Roadmap & Technical Backlog

| Stage | Focus Area | Status |
| :--- | :--- | :--- |
| **1. Visual Foundation & Stability** | Shaders, multi-pass stereo, world effects, weather, render targets | ~75% Complete |
| **2. Full VR Input & Locomotion (MVP)** | Auto-recenter, smooth locomotion, teleportation, turning, action bindings | Complete |
| **3. 6DOF Gameplay & Multitool** | Detached multitool, hand raycasting, 6DOF building, hand flashlight | Core Complete (Consumable Gestures Optional) |
| **4. VR UI & In-Game Settings** | Diegetic wrist HUD, native VR options tab, inventory ergonomics | Wrist HUD, Options, Ergonomics & Hand-Off Done |
| **5. Game-Specific Mechanics** | Rover vehicle, jetpack flight, swimming, ladders, multiplayer sync | Rover, Jetpack Flight & Swimming Done |
| **6. Comfort, Haptics & Performance** | Room-scale anti-clip, seated/standing mode, vignette, haptics, SPI | Comfort & OpenXR Haptics Done (Perf Pending) |

---

## Stage 1: Visual Foundation, Shaders & Render Pipeline Stability (~75% Complete)

* **Multi-Pass Stereo Parity & World Shaders**:
  - [x] Fix inverted reversed-Z planet surface and atmosphere materials drawing behind skybox (`PlanetChangerPatch.cs` queue 3000).
  - [x] Eliminate URP post-processing pass index command buffer crashes (`UniversalAdditionalCameraData.renderPostProcessing = false`).
  - [x] Fix UI WorldSpace sorting and TMP font Z-fighting (`VRCanvasHandler.cs`).
  - [ ] **Complex Stereo Effects Validation**:
    - Audit water surface shaders and underwater caustics for left/right eye stereoscopic parity.
    - Validate habitat glass and airlock refractive shaders to avoid single-eye depth anomalies.
    - Inspect weather particle systems (rain, sandstorms, meteor showers) ensuring billboard orientation does not rotate with head tilt (Roll).
    - Fix biome volumetric fog clipping in stereo.
  - [ ] **RenderTexture & In-World Terminals**:
    - Verify diegetic screen cameras (Planet Map screen, Teleporter portal preview, DNA Sequencer/Synthesizer) render cleanly in VR without blacking out or duplicating passes.

---

## Stage 2: Full VR Input System & Locomotion (MVP - Playable Without KBM)

* **Player Spawn & Recenter (Seamless Transition)**:
  - [x] Execute tracking origin auto-recenter upon player initialization so head is locked over the character capsule.
* **Smooth Locomotion (Left Thumbstick)**:
  - [x] Wire Left Stick $(X, Y)$ into `PlayerMovable.SetMoveVector()`.
  - [x] Configurable movement orientation: **HMD-Oriented** (direction follows head gaze) vs **Hand-Oriented** (direction follows Left Controller forward vector).
  - [x] Sprint activation: L3 thumbstick click toggle or outer deadzone threshold.
* **VR Teleport Locomotion (Parabolic Arc & AssetBundle Prefabs)**:
  - [x] **Locomotion Mode Selection**: Configurable in options (*Smooth Only*, *Teleport Only*, *Combined / Hybrid* via Left Grip).
  - [x] **Visuals from AssetBundle**: Load 3D teleport arc, ground target reticle, and boundary rings from `theplanetvrafter_controllers` AssetBundle.
  - [x] **Physics & Trajectory Calculation**:
    - Parabolic raycasting taking gravity and obstacles into account.
    - Ground validation: Check terrain collision, base interior floors (`Floor` layer/tags), and slope angle limits.
  - [x] **Execution & Camera Relocation**:
    - [x] Relocate `CharacterController` and `VRCameraRig` simultaneously while preserving player's relative room-scale offset.
    - [x] Reset downward fall velocity upon teleport arrival to prevent false fall damage (`PlayerMovable._fall` + `PlayerFallDamage.ResetLastGroundPlace()`).
* **Turning Controls (Right Thumbstick)**:
  - [x] **Snap Turn**: Configurable intervals (30°, 45°, 90°) with strict deadzone and anti-bounce filtering.
  - [x] **Smooth Turn**: Continuous rotation with configurable angular velocity slider and comfort deadzone.
  - [x] Apply rotation exclusively to player body yaw / `VRCameraRig` root, leaving child `Camera` tracking 1:1.
* **Action & Gameplay Bindings (`PlayerInputDispatcher` / OpenXR Actions)**:
  - [x] **Right Trigger**: Primary action / Harvest resources / Build structure / Fire multitool.
  - [x] **Right Grip**: Secondary action / Deconstruct tool mode / Cancel placement.
  - [x] **A Button**: Jump / Jetpack thruster hold.
  - [x] **B Button**: Toggle Inventory during gameplay; Close window / Back (`Escape`) when menu is open.
  - [x] **X Button**: Open Construction / Crafting menu (`Q`).
  - [x] **Y Button**: Toggle Flashlight (`F`).
  - [x] **Left Menu Button**: Open Pause Menu (`Escape`).
  - [x] **Right Stick Up/Down**: Rotate building hologram / cycle multitool mode chip in gameplay; smooth scrolling for lists in UI.
* **Contextual Input State Machine**:
  - [x] Implemented operational states: `Gameplay`, `UI_Menu`, `Teleport_Aiming`, `Building_Hologram`, `Driving_Vehicle`.
  - [x] Prevent input bleed (laser trigger clicks in menus do not fire tools; `Teleport_Aiming` suppresses jumps, hybrid walking, and same-frame Right Grip cancel; `Driving_Vehicle` suppresses throttle/brake triggers until released and auto-brakes in UI).
* **Virtual Text Input (`UiWindowTextInput` & `TMP_InputField`)**:
  - [x] Integrate floating WorldSpace VR virtual keyboard (`VRVirtualKeyboard`, `VirtualKeyboardPatch`, and `VRLaserPointer` keyboard raycast/focus preservation) for renaming storage lockers, beacon markers, habitat signs, save files, chat, and multiplayer join codes.

---

## Stage 3: 6DOF Gameplay & Multitool Interactions (Core VR Feel)

* **Detaching Multitool from Camera**:
  - [x] Unparent first-person hand and multitool model from the camera view hierarchy.
  - [x] Attach multitool to dominant controller (`VRMultitoolPivot`) with calibrated grip offsets.
* **Hand-Based Interaction Raycasting**:
  - [x] Redirect interaction raycasts (`PlayerAimController._aimingRay`) from `Camera.main` to the detached multitool `VRMultitool_AimOrigin`.
  - [x] Render a subtle 3D laser dot at hit position for effortless precision aiming at small resource nodes (Cobalt, Silicon, Magnesium).
* **6DOF Base Building**:
  - [x] Base structure ghost holograms project outward along the dominant controller's aim ray instead of fixed camera view distance.
  - [x] Hologram orientation: Rotate building via thumbstick deflection.
  - [x] Placement distance: Adjust hologram depth dynamically with vertical stick input (Offhand Trigger + Right Stick Y).
* **Flashlight Rigging**:
  - [x] Configurable mounting: Offhand, Multitool Barrel, or HMD Helmet Headlamp.
* **Dominant Hand (Lefty Mode)**:
  - [x] Full ambidextrous mirroring for multitool, laser pointer, wrist watch, and controller stick/button assignments.
* **Optional Physicality (Bonus Immersion)**:
  - [x] Render 6DOF astronaut suit glove models in gameplay (`VRHandGloves`, `ShowHandGloves`, vanilla multitool grip + procedural finger poses, finger-origin laser/teleport, and `VROffsetCalibrator` in DEBUG).
  - [ ] Direct gesture consumable usage (bringing water, food, or oxygen canisters to helmet visor).

---

## Stage 4: VR UI, Diegetic Interface & In-Game Settings

* **Diegetic Wrist-Mounted HUD**:
  - [x] Move flat gaze-locked gauges (Oxygen, Water, Health, Toxic, Coordinates, Compass, Terraformation Index/Stages/Units, Objectives, Pinned Recipes) to a diegetic holographic smartwatch terminal on the offhand wrist (`VRWristHud`, `VRCanvasHandler`).
  - [x] Glance-activation: Display illuminates when the wrist is raised and dial faces the player's eyes (`WristHudGlanceOnly`), with proximity multitool auto-holster, projected touch reticle, and fingertip tap/swipe controls.
  - [x] Peripheral micro-indicator: Subtle low-oxygen pulsing warning on visor edge when $O_2 < 15\%$, plus 5.5s objective update toasts (`WristHudPatches`).
* **Native "VR" Settings Tab in Options Window**:
  - [x] Inject dedicated "VR" tab into `OptionsPanel` (`VROptionsTab` + `OptionsPanelPatch`) beside Graphics and Gameplay settings.
  - [x] Expose core VR settings without editing `.cfg` (Recenter button, Locomotion mode, Turn style & snap/smooth speed, Dominant hand, Flashlight mount, UI distance & scale, Wrist HUD & Glance toggles, VR Post-Processing / Beautify / Vignette toggles).
  - [x] Comfort & View settings: Standing / Seated mode toggle, Player Height slider + auto-calibration button, dynamic comfort vignette intensity slider, and teleport blink toggle.
* **Inventory Ergonomics & Tooltip Positioning**:
  - [x] One-click quick-transfer shortcut (Grip + Trigger via `PlayerInputDispatcher.IsPressingAccessibilityKey`) replacing keyboard `Ctrl+Click` / `Shift+Click`, plus clean Grip click for Right-Click item consumption.
  - [x] Tooltip positioning (`CanvasGroupInfosDisplayer`, `CanvasPlanetInfosDisplayer`): Dynamically anchor tooltips next to laser pointer cursor in the active window's plane without clipping outside screen bounds (`UIErgonomicsPatches`, `VRCanvasHandler.AlignTooltipToCanvas`).
  - [ ] Direct laser pointer interaction with in-base 3D wall screens without forcing flat pop-ups.
* **VR Laser Pointer & Controller Hand-Off (`VRLaserPointer`)**:
  - [x] **Seamless Active Controller Switching in Menus**:
    - Allow switching the active UI laser pointer between Left and Right controllers on the fly (`VRControllerManager.UpdateUiLaserHandOff`).
    - If the Right controller is active (laser emitting from it), pressing the trigger on the Left controller transfers the laser pointer to the Left hand on the first press.
    - First trigger press on the inactive controller acts strictly as a hand-off activation (no UI clicks executed via `SuppressTriggerUntilRelease`).
    - Subsequent trigger presses on the newly active controller perform normal UI button clicks and interactions, preventing accidental activations during hand-off.
    - Automatically hide the laser beam and virtual cursor on the previous controller upon hand-off.
* **360° Main Menu Terminal, Anchoring & Popup Depth**:
  - [x] **360° Main Menu Environment (`VRMainMenuEnvironment`)**: Procedural Martian-to-space atmospheric dome, 360° starfield, distant crescent moon, Sentinel orbital relay station, radial horizon dust skirt, drifting crossed-quad dust clouds, floor-synced sci-fi deck platform, and stand-synced holographic console pedestal behind vanilla `SpacePlanetView`.
  - [x] **Unified Horizon Stand & Gameplay Session Anchors (`VRMenuAnchorManager`, `VRHeadTracker`)**: Wait for stable HMD tracking before locking initial Main Menu stand, lock gameplay menu session across window transitions (with Nomad Rover rig attachment), add lazy 95°+ "BRING MENU HERE" prompt, and move status badge + quick controls onto angled terminal wings (`VRMainMenuBadge`, `VRMainMenuWing`).
  - [x] **Stereo Popup Depth Separation (`VRPopupDepthManager`, `VRSaveDeleteModal`, `MenuPopupPatches`)**: Elevate nested rebind/reset confirmations, `TMP_Dropdown`, tooltips, and notifications forward by ~2.8–3.5 cm, and extract `SaveFileDisplayer.TryToDeleteSaveFile` into a centered 3D VR modal popup (+4.0 cm).

---

## Stage 5: Game-Specific Mechanics & Vehicles

* **Vehicles (Nomad Rover)**:
  - [x] **Camera Horizon Stabilization**: Configurable `Full` / `Soft` / `Off` horizon stabilization over bumpy terrain (`VRVehicleController`, `VehiclePatches`), plus rig-anchored menu sync while driving (`VRCanvasHandler.SyncRigAttachedCanvases`).
  - [x] **Seated Driver Calibration**: Align player seat position and yaw to the driver cabin (`VehicleSeatHeightOffset`, `VehicleSeatForwardOffset`, `RecenterDriver`), hide local 3rd-person avatar renderers, and hide multitool/reticle.
  - [x] **Controls**: Analog triggers for throttle/brake, thumbstick steering, cockpit snap/smooth turn, rover jetpack (`A`), headlights (`Y`), reset (`X`), and exit (`B`).
  - [ ] Optional: 6DOF two-handed virtual steering wheel grab.
* **Jetpack Flight & Swimming**:
  - [x] Directional vector selection: 3D flight/swimming direction follows `Head`, `Offhand`, or `DominantHand` (`FlightDirection`, `PlayerMovableDirectionPatch`) with zero Roll.
  - [x] Smooth vertical pitch transitions and water-entry buoyancy dampening (`PlayerMovableDirectionPatch`).
* **Co-Op Multiplayer Compatibility**:
  - [ ] Verify that `VRCameraRig` and `VisualsTogglerPatch` do not break avatar networking in co-op sessions (`PlayerController` RPCs and network synchronization).

---

## Stage 6: VR Comfort, Haptics & Performance Optimization

* **Height Calibration & Seated Play**:
  - [x] Dynamic switching between `TrackingOriginModeFlags.Floor` (standing) and `Device` (seated), plus live `PlayerHeight` calibration and auto-measurement (`VRManager`, `VRCameraController`, `VROptionsTab`).
* **Room-Scale Collision & Anti-Clipping**:
  - [x] Synchronize real-world room-scale walking with in-game `CharacterController` capsule (`VRCameraController.UpdateRoomScaleCapsuleSync`).
  - [x] **Geometry Occlusion Guard**: Fade screen smoothly to black with a "STEP BACK" boundary warning if the player's physical head penetrates base walls or terrain geometry (`VRComfortOverlay`).
* **Comfort Vignette (Dynamic FOV Reduction) & Blink Transitions**:
  - [x] Soft peripheral darkening during fast sprint, smooth turns, jetpack flight, and rover driving (`VRComfortOverlay`, `PlayerMovableDirectionPatch.LastArtificialHorizSpeed`).
  - [x] Optional instantaneous micro-fade (Blink) on teleportation (`VRComfortOverlay`, `VRTeleportController`).
* **OpenXR Haptic Feedback**:
  - [x] Haptic click on UI button hover, laser press, virtual keyboard keys, wrist watch glance/tap, laser hand-off, and teleport destination lock/execute (`VRHaptics`, `VRLaserPointer`, `VRVirtualKeyboard`, `VRWristHud`, `VRControllerManager`, `VRTeleportController`).
  - [x] Continuous textured rumble during mineral mining, deconstruction cutting, jetpack thrust, and Nomad Rover driving/suspension impacts (`VRHaptics`, `HapticsPatches`, `VRVehicleController`).
  - [x] Heavy haptic jolt on nearby meteor/camera shake, health damage, fall impact, and death; physiological lub-dub heartbeat vibration when oxygen is critical, plus VR Haptics settings (`PlayerCameraShakePatch`, `HapticsPatches`, `VRConfig`).
* **High-FPS Performance Optimization**:
  - [x] **Event-Driven UI Optimization**: Replace periodic 400+ canvas searches in `VRUIManager` with Harmony event hooks on `UiWindow` instantiation and destruction.
  - [ ] **Zero-GC Profiling**: Enforce zero-allocation loops in `onBeforeRender`, `Update`, and `LateUpdate`; pool teleport arc rendering meshes; provide VR-specific visual presets.
