# Civilization

A stylized 3D settlement-management and monster-ecosystem strategy game built with Unity 6 and Universal Render Pipeline (URP).

## Engine and packages

- **Unity:** `6000.7.1f1` (Unity 6.7 LTS)
- **Render pipeline:** URP `17.7.0` (settings and profiles in `Assets/Settings/`)
- **Input:** Unity Input System `6.7.0` (keyboard and mouse)

## Scene setup

- Open `Assets/Scenes/MainScene.unity` and press **Play**. It is the only enabled scene in Build Settings.
- The scene contains the camera rig, player (`ThirdPersonLandMover`, `PlayerGatherer`, `BuildManager`, `PlayerCombat`, `PlayerMonsterInteractor`, `GateAssignmentManager`, `DragonFlightController`, `PlayerVitalsHud`, and `GameSaveManager`), the `WorldManager` (`HexGridManager`, `ResourceSpawner`, `NpcManager`, `LandPurchaseManager`, `BossSpawner`), the day/night cycle and lighting, boundary walls, and the global volume.
- ScriptableObject data lives under `Assets/_Project/Data/` (items, bosses, buildings, monsters, NPCs, and raids). Runtime scripts live under `Assets/_Project/Scripts/`.
- Runtime saves are written to `Application.persistentDataPath/civilization-save.json`. In the Editor, use **Civilization > Save > Delete Save File** to remove the save.

## Controls

| Action | Input |
| --- | --- |
| Move | `W` `A` `S` `D` or arrow keys |
| Rotate camera | Hold right mouse button and move mouse |
| Jump | `Space` |
| Sprint / dodge | `Left Shift` / `Q` |
| Melee attack | `J` (outside the Dragon) |
| Gather nearby resource | `E` |
| Eat Berries / use Healing Herb | `1` / `2` |
| Capture monster, horse, or boss | `C` |
| Place Home | `B` |
| Buy adjacent land | `L` |
| Repair nearest damaged wall/gate | `R` |
| Upgrade clan | `U` |
| Place NPC house / cycle nearby house gatherer resource | `N` / `K` |
| Place stable / mount or dismount horse | `G` / `V` |
| Start Home teleport cast (5 s) | `T` |
| Restore Health and Energy at Home | `F` |
| Open/close gate assignment panel | `P` (near the gate) |
| Toggle help / inventory | `H` / `I` |
| Dragon: call or dismiss / mount or dismount | `X` / `Z` |
| Dragon: take off or ascend / descend | `Space` / `Left Ctrl` |
| Dragon: fire while mounted | `J` |
| Editor debug: damage Health / drain Energy / refill both | `F1` / `F2` / `F3` |
| Editor debug: spawn a Dog near the player | `F4` |

## Code layout and assemblies

- `Project.Core` (`Assets/_Project/Scripts/Core/Project.Core.asmdef`): core data types (`ItemDefinition`, `ResourceType`, item IDs).
- `Project.Gameplay` (`Assets/_Project/Scripts/Project.Gameplay.asmdef`): all remaining runtime scripts under `Assets/_Project/Scripts/`, referencing `Project.Core` and `Unity.InputSystem`.
- `Project.Tests.Editor` (`Assets/_Project/Tests/Editor/Project.Tests.Editor.asmdef`): NUnit EditMode tests.
- `Project.Tests.PlayMode` (`Assets/_Project/Tests/PlayMode/Project.Tests.PlayMode.asmdef`): PlayMode tests.

## Running tests

In the Unity Editor, open **Window > General > Test Runner**, then run the **EditMode** and **PlayMode** suites.

From the command line (adjust the Unity path as needed):

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe" -batchmode -projectPath . -runTests -testPlatform EditMode -testResults TestResults/editmode.xml -quit
& "C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe" -batchmode -projectPath . -runTests -testPlatform PlayMode -testResults TestResults/playmode.xml -quit
```

The test assemblies require `UNITY_INCLUDE_TESTS` (enabled automatically by the Unity Test Framework).
