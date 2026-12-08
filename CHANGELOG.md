# Changelog

All notable changes to **Planet VRafter** are documented in this file.

## [0.3.0]

A big immersion and usability update: real astronaut hands, a rebuilt 360° main
menu, clearer VR controls, and VR support for the map, chat, pause menu, and
third-person emotes.

### Added

#### Astronaut Hands & Wrist Display
- Your in-game hands now wear detailed astronaut gloves with individually
  animated fingers that grip the multitool naturally.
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
