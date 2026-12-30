# Radian Tower Stacker (Unity)

Unity 6.3 LTS (6000.3.31f1) version of the browser Tower Stacker, for Windows.

**Controls:** Space / click / tap / gamepad A drops the load. Esc pauses, M mutes, F11 toggles fullscreen, F10 changes the graphics level. **Quit** is on the title and in the pause menu.

![A run in progress](Docs/play.jpg)

**Play it:** download the zip from [Releases](../../releases/latest), unzip it and run `RadianTowerStacker.exe`. Windows may warn that the app is unsigned.

## Working on it

- Open this folder from Unity Hub, open `Assets/Scenes/Main.unity`, press Play.
- **Radian > Build Windows game** writes `Build/RadianTowerStacker.exe`.
- **Radian > Rebuild scene and settings** regenerates the scene, materials and render settings. It overwrites edits made to them by hand.
- Tests: Window > General > Test Runner > EditMode.
- Self-check of a built game: `RadianTowerStacker.exe -autocheck C:\some\folder` has a bot play two runs, saves screenshots, and exits non-zero if errors were logged. Add `-flow` for the screens around a run, `-life` for the crew, sky, camera moves and replay, or `-levels` for a climb to space.

## Layout

| Path | What it holds |
|---|---|
| `Assets/Scripts/Sim` | All game rules in plain C#. Tuning lives in `GameRules.cs` and `TowerSim.cs`. |
| `Assets/Scripts/Game` | Everything visible or audible: models, world, camera, effects, sound, UI. |
| `Assets/Editor` | Scene/settings generator and build command. |
| `Assets/Tests` | Rules and difficulty tests. |

## The climb

| Level | From floor | What changes |
|---|---|---|
| The Yard | 0 | Calm, with oil rigs and ships out at sea |
| High Winds | 6 | Gusts push the load |
| Storm Front | 12 | Stronger gusts, more often |
| Ice Line | 17 | Loads slide after they touch down; the white marker shows where they will stop |
| Space | 24 | No wind and low gravity |

Two of the crew ride a platform up beside the tower and hold a sign with its height in metres.

Chaos and Condemned get there in fewer floors. The numbers are in `GameRules.Levels`; the sky and weather follow them.

The music is written in code (`MusicScore.cs`) as six layers that play in step and join in with height and combo. A tower of six floors or more gets a short slow-motion replay when it falls; any press skips it.

## At a conference

Run `Start Booth.cmd`, which sits beside the exe. It opens the game full screen, starts it again if it ever stops, keeps the display awake, and hides the quit and graphics controls. Staff exit: **Ctrl+Shift+Q**.

- After 20 seconds without a press, any screen goes back to the title for the next visitor, with difficulty and sound reset.
- Scores are saved with three initials, by tapping, typing, arrow keys or gamepad.
- The layout follows the display: landscape or portrait.
- Prize scores are in `GameRules.cs`, set so about one average player in ten gets there.

Models, surfaces and dust textures come from the Blender/Python scripts in `Art/scripts`; sounds are generated in code. The sky photographs are from Poly Haven (CC0). High scores are stored per Windows user in Unity's persistent data folder.
Fonts are Black Ops One and Saira Condensed (SIL Open Font License, included).
