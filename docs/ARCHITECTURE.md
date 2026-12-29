# Architecture

## Simulation and presentation

- Store static definitions and configuration in `ScriptableObject` assets under `Assets/_Project/Data`.
- Define inventory items with `ItemDefinition` assets and stable IDs; store item-ID stacks in `GameState`.
- Keep simulation state and rules in plain C# types, independent of scene objects and Unity lifecycle.
- Use `MonoBehaviour` components for presentation, input translation, and Unity lifecycle integration; they must not own authoritative simulation state or gameplay rules.
- Keep one serializable `GameState` as the authoritative root for runtime simulation state.
- Use a central `SimulationClock` for timed simulation updates, including economy and population, rather than per-actor update loops.
- Use C# events to communicate changes between decoupled simulation and presentation systems.

## Resource transactions

- Validate the complete resource cost before changing any resource amounts.
- Treat each purchase or construction cost as an all-or-nothing transaction: failure changes neither resources nor gameplay state; success deducts the full cost and then commits the state change.
- Use `PlayerInventory.Spend` for multi-item costs so no resource is deducted unless the full cost is available.

## Persistence

- Persist the authoritative `GameState` as versioned JSON in `Application.persistentDataPath`; keep its inventory and owned-hex collections in serializable lists for `JsonUtility`.
- Write to a temporary file in the save directory and replace the save atomically. Preserve corrupt or unsupported saves as adjacent backups before starting a new game.
- Restore inventory, owned hexes, Home and player positions, and dragon-defeat state without charging resources or creating duplicate world objects.
- Save after Home placement, land purchases, and dragon defeat, periodically during play, and when the application quits.
- Keep save deletion as an Editor-only utility; do not add save controls to player-facing UI until requested.

## Territory and construction

- At most one Home may exist in the game.
- The first Home may be placed on any valid hex, including an unowned hex. Claim an unowned Home hex at no land-purchase cost, and charge the Home's normal Wood cost unless `freeBuildForTesting` is enabled.
- The `L` land-purchase input does nothing until a Home exists. Afterward, a purchase is valid only for an unowned hex adjacent to an owned hex; reject invalid purchases before charging resources.
- Do not place walls manually. Home placement and successful land purchases automatically rebuild perimeter walls: clear previous wall instances first, create walls only along exposed edges, and remove shared interior walls between owned hexes.
- Keep a gate in the outer perimeter. The player and friendly NPCs can pass through it; monsters cannot. Filter player/NPC collisions with the gate and prevent monsters from crossing perimeter colliders.

## Compatibility

Preserve existing gameplay behavior during refactoring except where the rules above explicitly define a change.
