# Radian Tower Stacker (Unity)

Unity 6.3 LTS (6000.3.31f1) version of the browser Tower Stacker, for Windows.

**Controls:** Space / click / tap / gamepad A drops the load. Esc pauses, M mutes, F11 toggles fullscreen, F10 changes the graphics level.

![A run in progress](Docs/play.jpg)

**Play it:** download the zip from [Releases](../../releases/latest), unzip it and run `RadianTowerStacker.exe`. Windows may warn that the app is unsigned.

## Working on it

- Open this folder from Unity Hub, open `Assets/Scenes/Main.unity`, press Play.
- **Radian > Build Windows game** writes `Build/RadianTowerStacker.exe`.
- **Radian > Rebuild scene and settings** regenerates the scene, materials and render settings. It overwrites edits made to them by hand.
- Tests: Window > General > Test Runner > EditMode.
- Self-check of a built game: `RadianTowerStacker.exe -autocheck C:\some\folder` has a bot play two runs, saves screenshots, and exits non-zero if errors were logged.

## Layout

| Path | What it holds |
|---|---|
| `Assets/Scripts/Sim` | All game rules in plain C#. Tuning lives in `GameRules.cs` and `TowerSim.cs`. |
| `Assets/Scripts/Game` | Everything visible or audible: models, world, camera, effects, sound, UI. |
| `Assets/Editor` | Scene/settings generator and build command. |
| `Assets/Tests` | Rules and difficulty tests. |

Weather is chosen at random as the tower climbs (`Weather.cs`). It is only visual: the rules decide the wind.

Models, surfaces and dust textures come from the Blender/Python scripts in `Art/scripts`; sounds are generated in code. The sky photographs are from Poly Haven (CC0). High scores are stored per Windows user in Unity's persistent data folder.
Fonts are Black Ops One and Saira Condensed (SIL Open Font License, included).
