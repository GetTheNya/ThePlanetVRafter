# The Planet VRafter

A full 6DOF VR mod for **The Planet Crafter**, built on OpenXR and BepInEx 5.

> [!NOTE]
> This mod is in active development. Core 6DOF gameplay, UI, wrist HUD, rover driving, and haptics are working, while some visual polish, co-op verification, and extra comfort options are still in progress (see [TODO.MD](TODO.MD)).

---

## Features

- **Full 6DOF VR & Motion Controls** — Play entirely in VR with tracked head and hands, no keyboard or mouse required.
- **6DOF Multitool & Base Building** — Aim your detached multitool freely with a precision laser dot, and place, rotate, and adjust base structures directly in 3D space.
- **Interactive Wrist Watch HUD** — Your vital stats (oxygen, water, health, coordinates, compass, terraformation progress, objectives, and pinned recipes) are displayed on a smartwatch on your offhand wrist. Raise your wrist to glance at it, or tap/swipe to browse pages.
- **VR Menu Pointer & Virtual Keyboard** — Navigate all game menus with a laser pointer (instantly switch hands by pulling the trigger on the other controller) and type names for lockers, beacons, signs, and saves using a floating VR keyboard.
- **Flexible Movement & Comfort** — Choose between smooth movement, parabolic teleportation, or hybrid mode; snap or smooth turning; head- or hand-oriented movement/flight; and full left-handed mode.
- **Configurable Flashlight** — Attach your flashlight to your offhand, your multitool barrel, or your helmet.
- **Nomad Rover VR Support** — Drive the Nomad Rover from a calibrated driver seat with horizon stabilization over rough terrain.
- **OpenXR Haptic Feedback** — Tactile feedback for mining, deconstructing, jetpack thrust, rover driving, UI interactions, impacts, and low-oxygen warnings.
- **In-Game VR Settings** — Tweak all VR options directly under **Options → VR** without manually editing config files.

---

## Requirements

- **The Planet Crafter** (PC)
- **BepInEx 5.x** (`win_x64`, `5.4.x`) installed in the game folder
- A PCVR headset with an active **OpenXR** runtime (Virtual Desktop VDXR, SteamVR, or Meta Quest Link)

---

## Installation

1. **Install BepInEx 5**
   Download the latest `BepInEx_win_x64_5.4.x.zip` from the [BepInEx releases page](https://github.com/BepInEx/BepInEx/releases), extract it into your **The Planet Crafter** game folder (where `Planet Crafter.exe` is located), and launch the game once so BepInEx creates its folders.
2. **Download The Planet VRafter**
   Grab the latest `ThePlanetVRafter-vX.Y.Z.zip` from the [Releases](../../releases) page.
3. **Unpack into the game folder**
   Extract the zip directly into your **The Planet Crafter** game folder. Merge folders and replace files (such as `boot.config`) if prompted.
4. **Launch in VR**
   Run **`Run_PlanetCrafter_VR.bat`** in your game folder, or add `-vr` to the game's Steam Launch Options.
   - Launching the game normally without `-vr` starts standard flatscreen mode.

### Updating

Download the latest `ThePlanetVRafter-vX.Y.Z.zip` from the [Releases](../../releases) page and extract it directly into your **The Planet Crafter** game folder again, overwriting existing files when prompted.

### Uninstalling

Run **`Uninstall_ThePlanetVRafter.bat`** inside your game folder to remove the mod files and restore standard flatscreen settings.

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
2. Build the mod (set `GameDir` if your game is not in `D:\Games\The Planet Crafter`):
   ```bash
   dotnet build -c Release -p:GameDir="C:\Path\To\The Planet Crafter"
   ```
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

## License

This project is licensed under the **MIT License** — see [LICENSE](LICENSE) for details.
