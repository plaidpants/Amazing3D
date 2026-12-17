# Amazing3D

A VR remake of **Amazing**, Steve Capps's 1984 Macintosh maze game, for Meta Quest and Windows.
You walk through the maze in first person, drawn in the original Mac's 1-bit checkerboard style.
Bridges and underpasses use non-Euclidean space: two paths cross in the same square without
either one passing over the other.

I made a 2D web version first, with help from AI:
https://plaidpants.github.io/amazing/amazing_1984_macintosh_port.html

<img width="2092" height="1084" alt="Amazing3D screenshot" src="https://github.com/user-attachments/assets/63d8f4bd-0511-42cc-b228-143736206ece" />

Play the original here
https://archive.org/details/amazing-mac-game

## Features

- **24 levels.** They start with a small, flat maze and slowly add covered tunnels,
  non-Euclidean crossings, upper walkways and ramps. All levels are open from the start,
  and each one keeps its own best time.
- **Wrist map.** A tiny Macintosh screen on your wrist shows the maze, your trail, the solution,
  stats, a level stepper and settings pages.
- **Custom mazes and Replay.** Choose your own maze size and features, or replay the maze you
  just solved.
- **Curved space (experimental).** Bend the whole maze onto a cylinder, a sphere or a torus.
- **Wall styles.** Choose flat Mac walls or rounded, whitewashed Cycladic walls.
- **Local multiplayer.** Every Quest or PC on the same Wi-Fi joins the same game on its own,
  with no setup. Everyone gets the same maze, and the first player to reach the goal cube wins.
  A trophy board shows the top three times.
- **Shadows** that stay correct through the non-Euclidean crossings.

## Install

Download the files from the [Releases](../../releases) page.

- **Meta Quest:** sideload `Amazing.apk` with [SideQuest](https://sidequestvr.com/) or
  `adb install Amazing.apk`. The game shows up under *Unknown Sources* in your library.
- **Windows:** unzip the Windows build and run `Amazing.exe`. It uses a connected PC VR headset
  (OpenXR) if one is found. Otherwise, or if you start it with `Amazing.exe -novr`, you play on
  the desktop with keyboard and mouse.

## Controls

### VR (Quest controllers)

| Action | Control |
| --- | --- |
| Move | Left thumbstick |
| Turn | Right thumbstick |
| Toggle walk / run | Click a thumbstick, or press A / X |
| Press wrist map buttons | Point with the right hand and pull the trigger |

### Desktop

| Action | Key |
| --- | --- |
| Move | WASD or arrow keys |
| Look | Mouse (click the 3D view to capture it; Esc releases it) |
| Run | Caps Lock (stays on); Shift toggles |
| New maze | N |
| Next level (after a solve) | Enter |
| Previous / next level | [ and ] |
| Show solution | H |
| Replay (after a solve) | R |
| Next wall style | Tab |
| Curved space: mode / axis / bend down | C / X / B |
| Curved space: amount | - and = |
| Multiplayer on / off | M |

## Building from source

- Unity **2022.3.62f3** with Android Build Support (for Quest) and Windows Build Support.
- The repository uses Git LFS for images, fonts and DLLs. Run `git lfs install` before cloning.
- Open `Assets/Scenes/AmazingScene.unity`, then build for Android (Quest) or Windows.

## Credits

- **Amazing** (1984) by Steve Capps. This is an unofficial fan remake, not affiliated with or
  endorsed by Steve Capps or Apple.
- [Dither3D](https://github.com/runevision/Dither3D) by Rune Skovbo Johansen (MPL-2.0) for the
  dithered shading.
- [Chicago Kare](https://github.com/KingDuane/Chicago-Kare) font by Duane King (MIT), a
  reproduction of Susan Kare's 1984 Chicago.
- [Mirror](https://github.com/MirrorNetworking/Mirror) networking (MIT).
- Unity XR Interaction Toolkit samples (Unity Companion License).

Full third-party license details are in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## License

MIT. See [LICENSE](LICENSE). Third-party components keep their own licenses.
