# Architecture

## Principles

- Store static definitions and configuration in `ScriptableObject` assets under `Assets/_Project/Data`.
- Keep simulation state and rules in plain C# types, independent of scene objects and Unity lifecycle.
- Use `MonoBehaviour` only for scene presentation and Unity lifecycle hooks. Components may translate input or present simulation results, but should not own gameplay rules or authoritative state.
- Keep one serializable `GameState` as the authoritative root for runtime simulation state.
- Use a central `SimulationClock` for timed simulation updates, including economy and population, rather than per-actor update loops.
- Use C# events for communication between otherwise decoupled simulation and presentation systems.
- Make resource transactions all-or-nothing: validate the complete cost before changing any resource amounts.

## Wall construction

Walls are not placed manually by the player. A successful land purchase automatically builds wall segments along the purchased hex's exposed edges. Do not charge additional resources for those walls beyond the land purchase cost. Avoid duplicate segments, and remove or omit shared interior edges as owned hexes join.

## Gameplay compatibility

Preserve existing gameplay behavior during refactoring unless this document explicitly specifies a change. The automatic construction and shared-edge behavior above replace manual wall placement.
