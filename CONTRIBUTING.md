# Contributing to The Planet VRafter

Thanks for wanting to help — and don't worry if this is your first time. A clear bug report is already a big help; you don't need to understand the code to contribute. Everything is read.

This is a small project maintained in spare time, so replies can take a while and not every idea will be added.

Before opening anything, please:

1. Read the [README](README.md) — especially **Requirements**, **Current Status**,
   **Troubleshooting**, and **Known Limitations**.
2. Search existing issues and discussions so we don't get duplicates.
3. Make sure you're on the latest release.

## Reporting a bug

Open an [issue](https://github.com/GetTheNya/ThePlanetVRafter/issues/new/choose)
with the **Bug Report** template. The more of this you can include, the faster it can be fixed:

- **Mod version** (shown in-game, or the downloaded zip filename).
- **Game store/platform** (Steam, GOG, Game Pass).
- **Headset** and **VR runtime** (e.g. Quest 3 + Virtual Desktop VDXR).
- **Steps to reproduce** — what you did, what happened, what you expected.
- **`BepInEx/LogOutput.log`** — copy it **immediately after** the problem occurs; it is overwritten every time the game launches.
- Any **other mods or VR tools** you have installed.

Screenshots or a short clip help a lot for visual issues.

## Suggesting a feature

Use the [**Feature Request**](https://github.com/GetTheNya/ThePlanetVRafter/issues/new/choose) template. Explain *what* you want and *why*. If you can, mention a VR game that already does it well. Ideas that fit the mod's direction are most likely to land — but feel free to ask.

## Asking a question

For setup help, control tips, or general feedback, please use
[GitHub Discussions](https://github.com/GetTheNya/ThePlanetVRafter/discussions)
instead of opening an issue.

## Submitting a pull request

- **Open an issue first** for anything non-trivial so we can agree on the
  approach before you write code. (If you're new to pull requests, this is the easiest way to start.)
- Match the existing code style and structure.
- Keep PRs **focused** — one change per PR, no unrelated reformatting.
- **Test in VR**, not just that it compiles.
- Reference the related issue in the PR description.

Build instructions are in the README under
[Building from Source](README.md#building-from-source).

## Support expectations

- Replies are **best-effort** and in **English**.

## Scope

To keep the project maintainable, some things generally won't be accepted:

- Selling or bundling the mod into paid products.
- Changes that require assets or code the project can't legally redistribute.
- Large refactors that aren't tied to a concrete fix or feature.
