# Architecture

## Principles

- Store static definitions and configuration in `ScriptableObject` assets under `Assets/_Project/Data`.
- Keep simulation state and rules in plain C# types, independent of scene objects and Unity lifecycle.
- Use `MonoBehaviour` only for scene presentation and Unity lifecycle hooks. Components may translate input or present simulation results, but should not own gameplay rules or authoritative state.
- Keep one serializable `GameState` as the authoritative root for runtime simulation state.
- Use a central `SimulationClock` for timed simulation updates, including economy and population, rather than per-actor update loops.
- Use C# events for communication between otherwise decoupled simulation and presentation systems.
- Make resource transactions all-or-nothing: validate the complete cost before changing any resource amounts.

## Home and wall construction

A Home may only be placed when its target hex is owned by the player. Reject placement before charging any resources when the target hex is not owned.

Walls are not placed manually by the player. Successfully placing a Home on owned land or purchasing a hex automatically builds perimeter segments along its exposed edges, without an additional resource charge beyond the Home or land purchase cost. Avoid duplicate segments, and remove shared interior walls as owned hexes join.

## Gameplay compatibility

Preserve existing gameplay behavior during refactoring unless this document explicitly specifies a change. The Home ownership restriction and automatic wall construction above replace unrestricted Home placement and manual wall placement.
