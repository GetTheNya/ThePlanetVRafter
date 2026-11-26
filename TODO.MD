# The Planet VRafter - Development Roadmap & Technical Backlog

| Stage | Focus Area | Status |
| :--- | :--- | :--- |
| **1. Visual Foundation & Stability** | Shaders, multi-pass stereo, world effects, weather, render targets | ~75% Complete |
| **2. Full VR Input & Locomotion (MVP)** | Auto-recenter, smooth locomotion, teleportation, turning, action bindings | ~90% Complete |
| **3. 6DOF Gameplay & Multitool** | Detached multitool, hand raycasting, 6DOF building, hand flashlight | Not Started |
| **4. VR UI & In-Game Settings** | Diegetic wrist HUD, native VR options tab, inventory ergonomics | Base UI Done |
| **5. Game-Specific Mechanics** | Rover vehicle, jetpack flight, swimming, ladders, multiplayer sync | Not Started |
| **6. Comfort, Haptics & Performance** | Room-scale anti-clip, seated/standing mode, vignette, haptics, SPI | Not Started |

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
  - [x] Implemented operational states: `Gameplay`, `UI_Menu`, `Teleport_Aiming`.
  - [ ] Future operational states: `Building_Hologram` (Stage 3), `Driving_Vehicle` (Stage 5).
  - [x] Prevent input bleed (laser trigger clicks in menus do not fire tools; `Teleport_Aiming` suppresses jumps, hybrid walking, and same-frame Right Grip cancel).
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
