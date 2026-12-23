# Changelog

All notable changes to **Planet VRafter** are documented in this file.

## [1.0.1]

Bug-fix update for **The Planet Crafter** focused on wrist HUD visibility, low-vital warnings, and left-handed hand poses.

### Added
- Low water and low food warnings now appear on the visor alongside the low-oxygen warning, and pulse more strongly when a vital becomes critical.

### Fixed
- Tasks and pinned items panels no longer appear in the sky.
- Low oxygen warnings now update properly and stay in sync with your actual oxygen level.
- Left-handed mode now mirrors the hand pose position correctly.

### Changed
- The oxygen warning now displays the exact amount as a number instead of a percentage.

## [1.0.0]

### Post-release Update
- Added the official **`ThePlanetVRafter-Installer-v1.0.0.exe`** (automatic install/update, Release/Debug switcher, changelog & rollback backups, diagnostics export, and self-update). The mod files themselves are unchanged.

First stable release of **The Planet VRafter**, updated for **The Planet Crafter 2.210**. Almost everything in the base game has now been tested in VR and works, so the mod is ready for normal play. This release also adds startup troubleshooting for flatscreen launches and fixes a batch of comfort, UI, marker, glove, and cutscene issues.

### Added
- **VR startup status badge and diagnostics** — if the game starts in flatscreen instead of VR, the main menu now shows a small status badge. Open its status log to see which startup step failed and how to fix it, such as a missing `-vr` flag, missing mod DLLs or asset bundles, a reset `boot.config`, missing OpenXR game files, or no active OpenXR runtime. It also lists the checks that passed and shows your game and mod versions.
- **Copy report** — the status log has a **COPY REPORT** button that copies a complete plain-text summary for bug reports.

### Fixed
- The comfort vignette now works again while walking and sprinting, not just during other movement.
- In-game windows have their dark background back, making menus and text easier to read.
- VR hand gloves now draw in front of VR menus and UI, while the wrist watch still stays on top of the gloves.
- VR tooltips now stay visible above menus and other VR UI instead of being hidden behind them.
- Beacon markers no longer get distorted or mis-sized when their parent object has uneven scaling.
- The astronaut gloves no longer get darkened by shadows or ambient occlusion.
- Scripted third-person cutscenes, such as the departure platform sequence, now work properly in VR. The camera follows the game's intended view without getting pulled away by wall collision, and emote controls no longer interfere or cancel the sequence. The left menu button still opens the pause menu during a cutscene.

### Changed
- Updated for game version 2.210.
- Refreshed the README with a clearer layout, current feature list, manual-install notes, and DLC status.

## [0.4.1]

Compatibility update for **The Planet Crafter 2.208**. The game's 2.208 patch only changed DLC-related content, so no mod code changes were required — The Planet VRafter builds and runs normally on 2.208, and all existing VR features should work just as before.

### Changed
- Updated for game version 2.208. This is a compatibility-only release; gameplay, controls, and VR features are unchanged.

## [0.4.0]

Updated for **The Planet Crafter 2.206**. This release keeps The Planet VRafter working after the game's latest patch, adds a quick way to reset your calibration offsets, and warns you when your game version doesn't match the one the mod was built for.

### Added
- **In-headset changelog** — when a newer version is available, the main-menu badge now shows a **CHANGELOG** button next to **NEW VERSION**.
- **Reset Offsets** option in **Options → VR** — resets all offset calibrations (controllers, multitool, and rover seat placement) back to their defaults in one click. Only the offsets are reset — the rest of your VR settings are left untouched.
- **Game version warning** — a pop-up now appears on startup if your game version doesn't match the version The Planet VRafter supports. If the game has updated, it lets you know the mod may need an update; if the game is older than the mod build, it asks you to update the game.
- The game version is now shown in the log and on the main-menu badge, so it's easy to check and include in a bug report.

### Fixed
- Environmental damage now appears correctly on the wrist HUD. The game replaced its old toxic gauge with a new damage gauge, and The Planet VRafter now reads the new one.
- Fixed camera and movement glitches that could appear after the 2.206 update.
- Recalibrated the default multitool alignment for the updated game.

### Changed
- Updated for game version 2.206.

## [0.3.0]

A big immersion and usability update: real astronaut hands, a rebuilt 360° main
menu, clearer VR controls, and VR support for the map, chat, pause menu, and
third-person emotes.

### Added

#### Astronaut Hands & Wrist Display
- Your in-game hands now wear astronaut gloves.
- Pointing and teleporting now aim from your fingertips, so targets line up
  right where you point.
- The wrist display sits properly on your arm, wakes when you look at it, and
  gives a touch cursor with a tap hint.
- The wrist menu is now scrollable, shows your current tasks and pinned recipes
  as icons, and works with either hand.

#### A New 360° Main Menu
- The main menu is now a full 360° scene — a deck, holo console, moon, station,
  and drifting comets — instead of a flat black background.
- Menus stay level and steady as you look around, with side panels and a
  re-center prompt if you turn too far.
- Pop-up windows now sit at a comfortable depth, and the "delete save"
  confirmation is its own proper VR screen.
- In-world text and beacon markers always stand upright so they're easy to read.

#### More VR-Ready Screens
- The Map and Chat windows now work in VR, including typing on the in-game
  keyboard.
- Beacon markers now appear as 3D markers you can see in the world.
- Loading, death, and intro fades now surround you instead of appearing on a
  flat screen.

#### Third-Person Emotes
- Emotes now switch you to a proper third-person view and return you to first
  person when finished.
- Look around with your head, orbit the camera with the right stick, and cancel
  at any time.
- The camera avoids clipping into walls.

#### Clearer Controls & Options
- Your VR controls now read the same everywhere: the Options menu, pause menu,
  rover HUD, tooltips, tips, and setup wizard.
- Options → Controls is now a clean, organized list of VR controls instead of
  keyboard/mouse binding screens.
- Graphics and General options are tidied for VR, with settings that don't affect
  VR hidden.
- A new pause-menu side panel shows the controls for whatever you're doing —
  on foot, driving, or emoting.
- The keyboard and mouse no longer cause phantom clicks or camera drift in VR.

### Fixed
- Fixed the desktop monitor's VR mirror showing the wrong image.

### Changed
- Rewrote the README with screenshots, the full VR control list, comfort
  options, and update instructions.

## [0.2.0]

### Added
- New comfort options: choose standing or seated play, adjust your height, and
  get a gentle vignette and blink fade while moving and teleporting.
- A first-time Quick Setup wizard (reopenable from Options → VR) that helps you
  choose comfort settings and test your controller vibration.
- A heads-up when an update is available, plus a VR badge on the main menu.

### Changed
- Smoother performance and fewer stutters, especially in menus and the wrist
  display.
- Removed an experimental rendering option to improve compatibility, since the
  game's visuals don't support that mode.

## [0.1.1]

First public VR release.

### Added
- Play The Planet Crafter in VR with full head tracking and hand controllers.
- Point at menus with a laser pointer and click in the world with a virtual
  cursor.
- Aim and use the multitool — including building — and move around with
  teleport.
- A VR settings menu you can use in-game.
- A holographic wrist watch showing vitals, objectives, and alerts.
- An in-game VR keyboard for typing.
- Drive the Nomad Rover in VR, plus 3D flight and swimming.
- Controller vibration (haptics) for feedback.
- An easy installer, launcher, and uninstaller.

### Fixed
- Various early VR issues: menus stealing focus, jittery tracking, objects
  floating or clipping, teleporting through walls, and visual glitches.
