# The Planet VRafter - Development Roadmap & Technical Backlog

| Stage | Focus Area | Status |
| :--- | :--- | :--- |
| **1. Visual Foundation & Stability** | Shaders, multi-pass stereo, world effects, weather, render targets | ~75% Complete |
| **2. Full VR Input & Locomotion (MVP)** | Auto-recenter, smooth locomotion, teleportation, turning, action bindings | Not Started |
| **3. 6DOF Gameplay & Multitool** | Detached multitool, hand raycasting, 6DOF building, hand flashlight | Not Started |
| **4. VR UI & In-Game Settings** | Diegetic wrist HUD, native VR options tab, inventory ergonomics | Base UI Done |
| **5. Game-Specific Mechanics** | Rover vehicle, jetpack flight, swimming, ladders, multiplayer sync | Not Started |
| **6. Comfort, Haptics & Performance** | Room-scale anti-clip, seated/standing mode, vignette, haptics, SPI | Not Started |

---

## 🎯 Immediate Priority: Spawn Alignment & Zero-Drift Recenter
*(Carried over from initial mod intake)*

### [ ] VR Tracking Recenter & Spawn Alignment System
* **Problem**: When loading a save or starting a new game, any physical movement in the room or tracking origin drift during the Main Menu causes a spatial mismatch between the VR HMD tracking space and the player's `CharacterController` spawn position. The player's head can spawn meters away, clipping through escape pod walls, terrain, or rocks, with the viewpoint decoupled from the collision capsule.
* **Implementation**:
  - **Auto-Recenter on Scene Spawn**: Hook `PlayerController.Init()` / `PlayerLookable` to automatically reset horizontal tracking offset $(X, Z)$ and align forward Yaw to match the spawn orientation (facing the pod exit/console).
  - **Rig Offset Compensation**: Compensate for `XRNode.Head` / `XRNode.CenterEye` offset inside `VRCameraRig` or invoke `XRInputSubsystem.TryRecenter()` on the active OpenXR session.
  - **Height & Floor Normalization**: Support `TrackingOriginModeFlags.Floor` vs `Device` without clipping through the floor or spawning in the ceiling.
  - **Emergency Recenter Hotkey**: Long-press Right Thumbstick (R3) or dual-grip hold to instantly recenter position and horizon anytime.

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
  - [ ] Execute tracking origin auto-recenter upon player initialization so head is locked over the character capsule.
* **Smooth Locomotion (Left Thumbstick)**:
  - [ ] Wire Left Stick $(X, Y)$ into `PlayerMovable.SetMoveVector()`.
  - [ ] Configurable movement orientation: **HMD-Oriented** (direction follows head gaze) vs **Hand-Oriented** (direction follows Left Controller forward vector).
  - [ ] Sprint activation: L3 thumbstick click toggle or outer deadzone threshold (auto-sprint on full tilt).
* **VR Teleport Locomotion (Parabolic Arc & AssetBundle Prefabs)**:
  - [ ] **Locomotion Mode Selection**: Configurable in options (*Smooth Only*, *Teleport Only*, *Combined / Hybrid* via forward flick).
  - [ ] **Visuals from AssetBundle**: Load 3D teleport arc, ground target reticle, and boundary rings from `theplanetvrafter_controllers` AssetBundle.
  - [ ] **Physics & Trajectory Calculation**:
    - Parabolic raycasting taking gravity and obstacles into account.
    - Ground validation: Check terrain collision, base interior floors (`Floor` layer/tags), and slope angle limits.
    - Target facing direction: Allow rotating the thumbstick while aiming to choose arrival facing direction.
  - [ ] **Execution & Camera Relocation**:
    - Relocate `CharacterController` and `VRCameraRig` simultaneously while preserving player's relative room-scale offset.
    - Reset downward fall velocity upon teleport arrival to prevent false fall damage.
* **Turning Controls (Right Thumbstick)**:
  - [ ] **Snap Turn**: Configurable intervals (30°, 45°, 90°) with strict deadzone and anti-bounce filtering.
  - [ ] **Smooth Turn**: Continuous rotation with configurable angular velocity slider and comfort deadzone.
  - [ ] Apply rotation exclusively to player body yaw / `VRCameraRig` root, leaving child `Camera` tracking 1:1.
* **Action & Gameplay Bindings (`PlayerInputDispatcher` / OpenXR Actions)**:
  - [ ] **Right Trigger**: Primary action / Harvest resources / Build structure / Fire multitool.
  - [ ] **Right Grip**: Secondary action / Deconstruct tool mode / Cancel placement.
  - [ ] **A Button**: Jump / Jetpack thruster hold.
  - [ ] **B Button**: Toggle Inventory during gameplay; Close window / Back (`Escape`) when menu is open.
  - [ ] **X Button**: Open Construction / Crafting menu (`Q`).
  - [ ] **Y Button**: Toggle Flashlight (`F`) / Cycle multitool mode chip.
  - [ ] **Left Menu Button**: Open Pause Menu (`Escape`).
  - [ ] **Right Stick Up/Down (in UI)**: Smooth scrolling for inventory slots, crafting recipes, and save lists.
* **Contextual Input State Machine**:
  - [ ] Discrete operational states: `Gameplay`, `UI_Menu`, `Building_Hologram`, `Driving_Vehicle`, `Teleport_Aiming`.
  - [ ] Prevent input bleed (e.g. laser trigger clicks in menus must not fire mining lasers; teleport aiming must suppress jumps).
* **Virtual Text Input (`UiWindowTextInput`)**:
  - [ ] Integrate floating WorldSpace VR virtual keyboard (or OpenXR system keyboard overlay) for renaming storage lockers, beacon markers, habitat signs, and save files.

---

## Stage 3: 6DOF Gameplay & Multitool Interactions (Core VR Feel)

* **Detaching Multitool from Camera**:
  - [ ] Unparent first-person hand and multitool model from the camera view hierarchy.
  - [ ] Attach multitool to `_rightControllerTransform` (or left for southpaw) with calibrated grip offsets, recoil kick, and muzzle effect alignment.
* **Hand-Based Interaction Raycasting**:
  - [ ] Redirect interaction raycasts (`PlayerAim`, `ActionDeconstruct`, `ActionBuild`, object highlights) from `Camera.main` to the physical controller's `PointerOrigin`.
  - [ ] Render a subtle 3D laser dot at hit position for effortless precision aiming at small resource nodes (Cobalt, Silicon, Magnesium).
* **6DOF Base Building**:
  - [ ] Base structure ghost holograms project outward along the right controller's pointer ray instead of fixed camera view distance.
  - [ ] Hologram orientation: Rotate building via thumbstick deflection or wrist roll.
  - [ ] Placement distance: Adjust hologram depth dynamically with vertical stick input.
* **Flashlight Rigging**:
  - [ ] Configurable mounting: Left Hand, Multitool Barrel, or HMD Helmet Headlamp.
* **Dominant Hand (Lefty Mode)**:
  - [ ] Full ambidextrous mirroring for multitool, laser pointer, teleport arc, and controller stick/button assignments.
* **Optional Physicality (Bonus Immersion)**:
  - [ ] Render 6DOF astronaut suit glove models in gameplay.
  - [ ] Direct gesture consumable usage (bringing water, food, or oxygen canisters to helmet visor).

---

## Stage 4: VR UI, Diegetic Interface & In-Game Settings

* **Diegetic Wrist-Mounted HUD**:
  - [ ] Move flat gaze-locked gauges (Oxygen, Water, Health, Core Temp, Coordinates, Compass, Terraformation Index) to a smartwatch terminal on the left forearm.
  - [ ] Glance-activation: Display illuminates when the wrist is raised and rotated toward the player's face.
  - [ ] Peripheral micro-indicator: Subtle low-oxygen pulsing warning on visor edge when $O_2 < 15\%$.
* **Native "VR" Settings Tab in Options Window**:
  - [ ] Inject dedicated "VR" tab into `UiWindowOptions` beside Graphics and Gameplay settings.
  - [ ] Expose settings without editing `.cfg`:
    - Standing / Seated mode toggle
    - Height calibration & Recenter button
    - Locomotion mode (Smooth / Teleport / Hybrid)
    - Turn style (Snap / Smooth) and snap angle
    - Dominant hand (Right / Left)
    - UI screen distance and scale sliders
    - Vignette intensity slider
    - Wrist HUD toggle
* **Inventory Ergonomics & Tooltip Positioning**:
  - [ ] One-click quick-transfer shortcut (e.g. Grip + Trigger) replacing keyboard `Ctrl+Click` / `Shift+Click`.
  - [ ] Tooltip positioning (`UiToolTip`): Dynamically anchor tooltips next to laser pointer cursor without clipping outside screen bounds.
  - [ ] Direct laser pointer interaction with in-base 3D wall screens without forcing flat pop-ups.
* **VR Laser Pointer & Controller Hand-Off (`VRLaserPointer`)**:
  - [ ] **Seamless Active Controller Switching in Menus**:
    - Allow switching the active UI laser pointer between Left and Right controllers on the fly.
    - If the Right controller is active (laser emitting from it), pressing the trigger on the Left controller transfers the laser pointer to the Left hand on the first press.
    - First trigger press on the inactive controller acts strictly as a hand-off activation (no UI clicks executed).
    - Subsequent trigger presses on the newly active controller perform normal UI button clicks and interactions, preventing accidental activations during hand-off.
    - Automatically hide the laser beam and virtual cursor on the previous controller upon hand-off.

---

## Stage 5: Game-Specific Mechanics & Vehicles

* **Vehicles (Nomad Rover)**:
  - [ ] **Camera Horizon Stabilization**: Dampen vehicle chassis Roll/Pitch over bumpy terrain to prevent vestibular disorientation.
  - [ ] **Seated Driver Calibration**: Align player seat position cleanly to driver cabin based on VR height profile.
  - [ ] **Controls**: Triggers for throttle/brake, thumbstick for steering; optional 6DOF two-handed virtual steering wheel grab.
* **Jetpack Flight & Swimming**:
  - [ ] Directional vector selection: Flight direction follows HMD gaze or controller pointing direction.
  - [ ] Smooth vertical acceleration transitions and buoyancy dampening when entering/exiting water.
* **Ladders & Vertical Movement**:
  - [ ] Ensure vertical ladder climbing preserves 360° free head look without overriding camera rotation.
* **Co-Op Multiplayer Compatibility**:
  - [ ] Verify that `VRCameraRig` and `VisualsTogglerPatch` do not break avatar networking in co-op sessions (`PlayerController` RPCs and network synchronization).

---

## Stage 6: VR Comfort, Haptics & Performance Optimization

* **Height Calibration & Seated Play**:
  - [ ] Dynamic switching between `TrackingOriginMode.Floor` (standing) and `Device` (seated).
  - [ ] Seated artificial crouch toggle on thumbstick click (C3).
* **Room-Scale Collision & Anti-Clipping**:
  - [ ] Synchronize real-world room-scale walking with in-game `CharacterController` capsule.
  - [ ] **Geometry Occlusion Guard**: Fade screen smoothly to black with a "Push Back" boundary warning if the player's physical head penetrates base walls or terrain geometry.
* **Comfort Vignette (Dynamic FOV Reduction) & Blink Transitions**:
  - [ ] Soft peripheral darkening during fast sprint, sharp turns, jetpack flight, and rover driving.
  - [ ] Optional instantaneous micro-fade (Blink) on teleportation.
* **OpenXR Haptic Feedback**:
  - [ ] Haptic click on UI button hover, laser press, and teleport destination lock.
  - [ ] Continuous rumble during mineral mining and deconstruction cutting.
  - [ ] Heavy haptic jolt on nearby meteor strikes or health damage; heartbeat vibration when oxygen is critical.
* **High-FPS Performance Optimization**:
  - [ ] **Single-Pass Instanced (SPI) Stereo Evaluation**: Investigate transitioning from MultiPass to SPI to halve CPU draw calls in complex bases.
  - [ ] **Event-Driven UI Optimization**: Replace periodic 400+ canvas searches in `VRUIManager` with Harmony event hooks on `UiWindow` instantiation and destruction.
  - [ ] **Zero-GC Profiling**: Enforce zero-allocation loops in `onBeforeRender`, `Update`, and `LateUpdate`; pool teleport arc rendering meshes; provide VR-specific visual presets.
