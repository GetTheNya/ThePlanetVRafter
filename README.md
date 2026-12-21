<h1 align="center">
  <img src="https://raw.githubusercontent.com/GetTheNya/mods-media/main/the-planet-vrafter/logo.webp" width="230" alt=""><br>
  The Planet VRafter
</h1>

<p align="center">
  A full 6DOF VR mod for <strong>The Planet Crafter</strong>, built on OpenXR and BepInEx 5.
</p>

<p align="center">
  <a href="../../releases"><img src="https://img.shields.io/github/v/release/GetTheNya/ThePlanetVRafter?label=Release&color=00b4d8" alt="Latest Release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-d96b38.svg" alt="License: MIT"></a>
</p>

> [!NOTE]
> **v1.0.0 is live.** The full solo base game is playable in VR with 6DOF gameplay, astronaut gloves, VR UI, wrist HUD, comfort suite, rover driving, and haptics. Co-op and paid DLCs are untested, and minor bugs are still possible — see [Known Limitations](#known-limitations).

| Interactive Wrist Watch & Gloves | Nomad Rover VR Cockpit |
| :---: | :---: |
| <img src="https://raw.githubusercontent.com/GetTheNya/mods-media/main/the-planet-vrafter/wrist_watch.webp" alt="Wrist Watch" width="300"> | <img src="https://raw.githubusercontent.com/GetTheNya/mods-media/main/the-planet-vrafter/rover_cockpit.webp" alt="Nomad Rover" width="500"> |

| VR Menus | VR Keyboard |
| :---: | :---: |
| <img src="https://raw.githubusercontent.com/GetTheNya/mods-media/main/the-planet-vrafter/ui.webp" alt="UI" width="450"> | <img src="https://raw.githubusercontent.com/GetTheNya/mods-media/main/the-planet-vrafter/keyboard.webp" alt="Keyboard" width="350"> |

## Showcase

<p align="center">
  <a href="https://youtu.be/nhfi-zwFjk0"><img src="https://raw.githubusercontent.com/GetTheNya/mods-media/main/the-planet-vrafter/showcase.webp" alt="The Planet VRafter — Full 6DOF VR Mod for The Planet Crafter" width="480"></a><br>
  <em>Watch the full showcase on YouTube: <a href="https://youtu.be/nhfi-zwFjk0">The Planet VRafter — Full 6DOF VR Mod for The Planet Crafter</a></em>
</p>

---

## Features

- **Full 6DOF VR & Astronaut Gloves** — Play entirely in VR with tracked head, hands, and 6DOF astronaut suit gloves.
- **6DOF Multitool & Base Building** — Aim multitool, and place, rotate, and adjust base structure distance directly in 3D space.
- **Interactive Holographic Wrist Watch HUD** — Vital stats (oxygen, water, health, coordinates, compass, terraformation progress, objectives, and pinned recipes) live on a smartwatch on your offhand wrist. Raise your wrist and look at the dial to activate it.
- **VR Menu Pointer & Virtual Keyboard** — Navigate all game menus with a laser pointer (instantly hand off the laser to the other hand by pulling its trigger), scroll/nudge sliders with the thumbstick, and type names for lockers, beacons, signs, and saves using a floating VR keyboard.
- **VR Quick Setup Wizard** — A 4-step Sentinel Corp onboarding wizard launches on first start to configure dominant hand, Seated/Standing mode, height calibration, comfort preset (**Comfort** / **Balanced** / **VR Veteran**), and haptics test. Can be reopened anytime from **Options → VR**.
- **Comprehensive Comfort Suite** — Choose between **Seated** and **Standing** tracking origins with automatic height calibration and room-scale movement sync; smooth movement, parabolic teleportation (with optional **Teleport Blink**), or hybrid mode; snap or smooth turning; dynamic **Comfort Vignette** (0–100%) for sprinting, turning, jetpack flight, and driving; **Geometry Occlusion Guard** (`STEP BACK` fade when clipping into walls/terrain); and full left-handed support.
- **Configurable Flashlight** — Attach your flashlight to your offhand, your multitool barrel, or your helmet.
- **Nomad Rover VR Support** — Drive the Nomad Rover from a calibrated first-person driver seat with horizon stabilization over rough terrain, analog throttle/brake, and cockpit view turning.
- **OpenXR Haptic Feedback** — Tactile feedback for mining, deconstructing, jetpack thrust, rover driving, UI interactions, impacts, and low-oxygen warnings.
- **Desktop Monitor VR Mirror & Status Badge** — Clean left-eye VR mirror on your desktop monitor for OBS recording/streaming, plus a main menu status badge displaying mod version, active OpenXR headset/resolution/refresh rate, and GitHub release update alerts.
- **360° Main Menu Environment** — Immersive procedural Martian-to-space atmospheric dome, orbital relay station, and holographic console terminal behind the main menu.
- **Flatscreen Startup Diagnostics** — If VR fails to initialize (missing DLLs, missing `-vr` flag, or incomplete `boot.config`), an on-screen status overlay shows what went wrong and how to fix it.
- **In-Game VR Settings** — Tweak VR options live under **Options → VR** without manually editing config files.
- **Game Version Check** — A startup pop-up warns you if your game version doesn't match the version The Planet VRafter supports: either the mod needs an update for a newer game build, or the game needs to be updated to match the mod.

---

## Current Status

- **Mod version:** latest release — see [Releases](../../releases)
- **The Planet Crafter:** **2.210** (Steam, PC). GOG should work on the same build but is untested. If your game version doesn't match, the mod shows a warning at startup — check [Releases](../../releases) for a compatible mod update, or update the game if it is older than the mod build.
- **DLCs:** Tested on the base game (Prime & free moons). Paid DLCs (*Planet Humble*, *Toxicity*, *Magnetaris*) have not been tested by the author yet — feedback is welcome.
- **VR runtime:** OpenXR — tested with **Steam Link (OpenXR)** and **Virtual Desktop VDXR** (both wireless), and community-confirmed working with **Meta Quest 3 via Link cable**. Other OpenXR runtimes may work but are untested.
- **State:** feature-complete for the solo base game; maintained casually while there is interest.

## Requirements

- **The Planet Crafter** (PC)
- **BepInEx 5.x** (`win_x64`, `5.4.x`) installed in the game folder
- A PCVR headset with an active **OpenXR** runtime (tested with **Virtual Desktop VDXR** and **Steam Link**; other OpenXR runtimes may work)

---

## Installation

> [!IMPORTANT]
> **Manual installation only.** Do **not** use Vortex or other mod managers — they may place files in the wrong folder or skip updating `boot.config`.

1. **Install BepInEx 5**
   Download the latest `BepInEx_win_x64_5.4.x.zip` from the [BepInEx releases page](https://github.com/BepInEx/BepInEx/releases), extract it into your **The Planet Crafter** game folder (where `Planet Crafter.exe` is located), and launch the game once so BepInEx creates its folders.
2. **Download The Planet VRafter**
   Grab the latest `ThePlanetVRafter-vX.Y.Z.zip` from the [Releases](../../releases) page.
3. **Unpack into the game folder**
   Extract the zip directly into your **The Planet Crafter** game folder. Merge folders and choose **Replace / Overwrite** for existing files (such as `boot.config`) when prompted.
4. **Launch in VR**
   Run **`Run_PlanetCrafter_VR.bat`** in your game folder, or add `-vr` to the game's Steam Launch Options.
   - Launching the game normally without `-vr` starts standard flatscreen mode.
   - On first VR launch, the **VR Quick Setup Wizard** will guide you through handedness, play mode, height calibration, and comfort settings.
   - If the game starts on flatscreen with a mod status overlay, follow the on-screen hint — it detects missing `-vr` flags, missing DLLs, and `boot.config` issues.
   - Note: if Steam updates the game or verifies game files, `boot.config` may be reset. Simply re-extract the mod zip into the game folder to restore VR.

### Updating

The mod automatically checks GitHub once on startup for newer stable releases (you can disable this or run a manual check in **Options → VR**). To update, download the latest `ThePlanetVRafter-vX.Y.Z.zip` from the [Releases](../../releases) page and extract it directly into your **The Planet Crafter** game folder again, overwriting existing files when prompted.

### Uninstalling

Run **`Uninstall_ThePlanetVRafter.bat`** inside your game folder to remove the mod files and restore standard flatscreen settings.

---

## VR Controls

> [!NOTE]
> In **Left-Handed** mode, **Dominant** and **Offhand** bindings (triggers, grips, multitool, and wrist watch) automatically swap hands, while **Left/Right Sticks** and face buttons (**A / B / X / Y / Left Menu**) stay on their physical left and right controllers.

<details>
<summary><b>On Foot, Building & Wrist Watch</b></summary>

| Input | Action | Notes |
| :--- | :--- | :--- |
| **Left Stick** | Move / Strafe / Swim | Head- or Left-Hand-oriented. In **Teleport Only** mode, pushing forward aims the teleport arc. |
| **Left Stick Click (L3)** | Toggle Sprint | Active while moving; resets automatically when you stop. |
| **Right Stick (Left / Right)** | Turn Camera | **Snap Turn** (45° default) or **Smooth Turn** in Options → VR. |
| **Right Stick (Up / Down)** | Cycle Multitool Mode / Rotate Hologram | Cycles tool chips normally; rotates building ghost while placing. |
| **Right Stick Click (R3)** | Open **Chat** | — |
| **Dominant Trigger** | Primary Action (Mine / Interact / Place) | Supports **Hold to Mine** or vanilla click toggle. |
| **Dominant Grip** | Secondary Action / Deconstruct / Cancel Build | Also cancels active teleport aiming. |
| **Offhand Grip** | Aim Teleport *(Hybrid mode)* | Hold to aim parabolic arc, release to teleport. |
| **Offhand Trigger** | Cancel Teleport *(while aiming)* | — |
| **Offhand Trigger + Right Stick (Up / Down)** | Adjust Building Distance | Pushes/pulls building hologram (2.5–22 m). |
| **A** *(right lower)* | Jump / Hold for **Jetpack** / Swim Up | Flight/swim direction follows Head, Offhand, or Dominant Hand. |
| **B** *(right upper)* | Open **Inventory** | — |
| **X** *(left lower)* | Open **Construction Menu** | — |
| **Y** *(left upper)* | Toggle **Flashlight** | Mountable on multitool, offhand, or helmet. |
| **Left Menu** | Open **Pause Menu** | — |

**Wrist Watch Interaction:**
- **Raise your offhand wrist and look at the dial** to open the hologram (`Vitals` / `Terra` + side panel for objectives and pinned recipes).
- **Bring your dominant hand close (`≤ 28 cm`)** to auto-holster the multitool and project the touch reticle.
- **Tap tabs (`VITALS`, `TERRA`, `TASKS`)** with your index finger (or aim and pull **Dominant Trigger**), or **swipe horizontally** across the screen to switch between `VITALS` and `TERRA`.

</details>

<details>
<summary><b>Menus, Inventory & Virtual Keyboard</b></summary>

| Input | Action |
| :--- | :--- |
| **Active Trigger** *(or **A** when laser is on right hand)* | Click / drag sliders & scrollbars / type on virtual keyboard |
| **Inactive Trigger** *(opposite hand)* | Hand off laser pointer to the other hand (first press switches hands without clicking) |
| **Active Grip (click)** | Right-click (e.g., quick-consume food, water, or oxygen in inventory) |
| **Any Grip + Active Trigger** | Transfer full stack / matching items (`Shift/Ctrl+Click` in containers and crafters) |
| **Active Stick (Up / Down)** | Smoothly scroll lists (locked while pointing at a slider) |
| **Active Stick (Left / Right)** *(on a slider)* | Step-adjust slider values precisely |
| **B** | Close current window / Back (`Escape`) |
| **X** | Close Construction Menu |
| **Left Menu** | Toggle Pause Menu (`Escape`) |

</details>

<details>
<summary><b>Nomad Rover Driving</b></summary>

| Input | Action | Notes |
| :--- | :--- | :--- |
| **Right Trigger** *(analog)* | Accelerate / Brake while reversing | Blocked while interacting with the wrist watch to prevent accidental acceleration. |
| **Left Trigger** *(analog)* | Brake / Reverse | Rover brakes automatically when any menu is opened. |
| **Left Stick (Left / Right)** | Steer | — |
| **Right Stick (Left / Right)** | Cockpit View Turn | Uses your Snap or Smooth turn setting. |
| **A** | **Rover Jetpack** *(hold)* | — |
| **Left Stick Click (L3)** | Vertical Hover Control | Active while airborne with rover jetpack enabled and no throttle/steering input. |
| **B** | **Exit Rover** | — |
| **Y** | **Toggle Headlights** | — |
| **X** | **Unflip / Reset Rover** | — |
| **Left Menu** | Pause Menu | — |

</details>

---

## Known Limitations

- **OpenXR MultiPass Rendering:** The mod enforces OpenXR MultiPass rendering because the game's built-in shaders do not include Single-Pass Instanced stereo variants.
- **Base Game Focus (DLCs Untested):** The base game solo experience is the main tested target. Paid DLCs (*Planet Humble*, *Toxicity*, *Magnetaris*) have not been tested by the author yet — bug reports are welcome.
- **Visual Polish WIP:** Some complex stereo effects and edge-case UI or cutscene interactions are still being refined.
- **Co-op Multiplayer:** Solo gameplay is the primary target right now; co-op avatar synchronization still needs further testing.

---

## Support

- **Questions & setup help:** ask in [Discussions](https://github.com/GetTheNya/ThePlanetVRafter/discussions).
- **Bug reports:** open an [Issue](https://github.com/GetTheNya/ThePlanetVRafter/issues/new/choose) using the **Bug Report** template.
- **Feature ideas:** use the **Feature Request** template.

When reporting a problem, please include:

- Mod version (shown in-game, or the zip filename).
- Game store/platform and game build.
- Headset and VR runtime (e.g. Quest 3 + Virtual Desktop VDXR).
- Steps to reproduce.
- `BepInEx/LogOutput.log` — grab it **right after** the problem occurs, since it is overwritten on each launch.
- Any other mods or VR tools in use.

Please check [Troubleshooting](#troubleshooting) and [Known Limitations](#known-limitations) first. See [CONTRIBUTING.md](CONTRIBUTING.md) for full details.

---

## Troubleshooting

- **Game launches on flatscreen instead of VR:** Check the on-screen mod status hint first — it detects common setup issues such as a missing `-vr` flag, missing DLLs, or incomplete `boot.config` entries. Also make sure your OpenXR runtime is active and that you launch via `Run_PlanetCrafter_VR.bat` (or pass `-vr` / `--vr` / `/vr` in Steam Launch Options). You can change `RequireVrFlag` in the config file if you want VR to start automatically.
- **Wrong eye height or offset seated position:** Open **Options → VR** and press **Recenter View** or **Calibrate Height** (or switch between **Seated** and **Standing** mode).
- **Screen fades to black with `STEP BACK`:** That is the **Geometry Occlusion Guard** triggering when your physical head clips into a wall or terrain — step back or recenter your view.
- **Controllers, UI laser, multitool, rover, or position feels off:** Open **Options → VR** and press **Reset Offsets** to restore all calibration offsets to their defaults.
- **Advanced configuration:** All settings (including fine-tuning values like `VrDragThreshold`, `CursorColor`, `DisableDepthOfField`, and custom multitool offsets) are stored in `BepInEx/config/com.getthenya.theplanetvrafter.cfg`.

---

## Building from Source

### Prerequisites

- [.NET SDK](https://dotnet.microsoft.com/download) (8.0 or newer recommended)
- An installed copy of **The Planet Crafter**

### Build & Package

1. Clone the repository:
   ```bash
   git clone https://github.com/GetTheNya/ThePlanetVRafter.git
   cd ThePlanetVRafter
   ```

2. Build the mod (set `GameDir` if your game is not in `E:\SteamLibrary\steamapps\common\The Planet Crafter`):
   ```bash
   dotnet build -c Release -p:GameDir="C:\Path\To\The Planet Crafter"
   ```

   When testing a new game build, also update `ModSupportedGameVersion` in `ThePlanetVRafter.csproj` (or pass `-p:ModSupportedGameVersion=<tested-game-version>`) so the in-game compatibility warning matches the build you actually tested.

3. Or create a ready-to-install zip in `dist/`:
   - **Windows:**
     ```bat
     scripts\publish.bat
     ```
     Pass `both` to package both Release and Debug builds:
     ```bat
     scripts\publish.bat both
     ```
   - **Linux / macOS / Git Bash:**
     ```bash
     ./scripts/publish.sh
     ```
     Or for both Release and Debug:
     ```bash
     ./scripts/publish.sh both
     ```

---

## Credits

* Built for *The Planet Crafter* by Miju Games.
* Powered by [BepInEx](https://github.com/BepInEx/BepInEx) and OpenXR.

---

## License

This project is licensed under the **MIT License** — see [LICENSE](LICENSE) for details.
