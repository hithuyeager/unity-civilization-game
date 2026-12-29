# Architecture

## Simulation and presentation

- Store static definitions and configuration in `ScriptableObject` assets under `Assets/_Project/Data`.
- Define inventory items with `ItemDefinition` assets and stable IDs; store item-ID stacks in `GameState`.
- Mark Berries and Healing Herb as `Consumable` items with configured restore effects and values.
- Keep simulation state and rules in plain C# types, independent of scene objects and Unity lifecycle.
- Use `MonoBehaviour` components for presentation, input translation, and Unity lifecycle integration; they must not own authoritative simulation state or gameplay rules.
- Keep one serializable `GameState` as the authoritative root for runtime simulation state.
- Use a central `SimulationClock` for timed simulation updates, including economy and population, rather than per-actor update loops.
- Use C# events to communicate changes between decoupled simulation and presentation systems.

## Resource transactions

- Validate the complete resource cost before changing any resource amounts.
- Treat each purchase or construction cost as an all-or-nothing transaction: failure changes neither resources nor gameplay state; success deducts the full cost and then commits the state change.
- Use `PlayerInventory.Spend` for multi-item costs so no resource is deducted unless the full cost is available.

## Health and Energy

- Store Health, Energy, and their configurable maximums (default `100`) in `GameState`; clamp changes to `0..maximum` and publish C# change events for HUD/presentation.
- Scale walking speed by `baseSpeed * (0.70 + 0.30 * Energy / maxEnergy)`. Sprinting multiplies that speed and drains `10` Energy per second only while the player actually moves; each grounded jump costs `10` Energy. Walking and jumping remain available at zero Energy.
- Dragon attacks reduce Health. Reaching zero triggers one respawn at the Home position, or the initial start position when no Home exists; restore full Health/Energy and remove `floor(25%)` of each carried raw resource. Consumables are not lost.
- Show Health and Energy bars with numeric values. In the Editor, `F1` damages Health, `F2` drains Energy, and `F3` refills both.

## Home teleport and restore

- Press `T` to begin a five-second Home teleport cast. No cast starts without an existing Home; the HUD shows the remaining time while casting.
- Taking damage, moving, jumping, or dying cancels the cast and hides its countdown. On completion, teleport to the same grounded, obstacle-clear position used for Home respawn, then save.
- Within `3.5` units of the Home, the HUD prompts the player to press `F`. This restores Health and Energy to their maximums and saves immediately.

## Food and medicine

- Gather nodes with `E` within range: Berry bushes spawn in grassland and forest biomes; Healing Herb plants spawn in forests.
- Press `1` to consume one Berries for `20` Energy, or `2` to consume one Healing Herb for `25` Health. Restore values are configured on each `ItemDefinition` and clamp to the target maximum.
- Do not consume an item when its count is zero or its target stat is already full. The HUD shows both consumable counts.
- Consumable stacks persist through the existing versioned inventory save; older saves without these item IDs load with counts of zero.

## Persistence

- Persist the authoritative `GameState` as versioned JSON in `Application.persistentDataPath`; keep its inventory and owned-hex collections in serializable lists for `JsonUtility`.
- Write to a temporary file in the save directory and replace the save atomically. Preserve corrupt or unsupported saves as adjacent backups before starting a new game.
- Restore inventory, owned hexes, Home and player positions, Health/Energy, and dragon-defeat state without charging resources or creating duplicate world objects. Older saves without Health/Energy load with both at their maximum.
- Save after Home placement, land purchases, dragon defeat, Home teleport completion, and Home restore; also save periodically during play and when the application quits.
- Keep save deletion as an Editor-only utility; do not add save controls to player-facing UI until requested.
- Older saves containing retired Dog raid fields remain valid; loaders ignore those fields.

## Territory and construction

- At most one Home may exist in the game.
- The first Home may be placed on any valid hex, including an unowned hex. Claim an unowned Home hex at no land-purchase cost, and charge the Home's normal Wood cost unless `freeBuildForTesting` is enabled.
- The `L` land-purchase input does nothing until a Home exists. Afterward, a purchase is valid only for an unowned hex adjacent to an owned hex; reject invalid purchases before charging resources.
- Do not place walls manually. Home placement and successful land purchases automatically rebuild perimeter walls: clear previous wall instances first, create walls only along exposed edges, and remove shared interior walls between owned hexes.
- Keep a gate in the outer perimeter. The player and friendly NPCs can pass through it; monsters cannot. Filter player/NPC collisions with the gate and prevent monsters from crossing perimeter colliders.
- Perimeter walls and the gate have configurable maximum HP; their current HP and damage stay keyed to the hex edge and persist in saves. Press `R` within repair range to repair the nearest damaged segment using the configured Wood cost.

## Clan levels and NPC houses

- The clan starts at level `1` and has a maximum level of `3`. Clan level is stored in `GameState`.
- Level `2` requires `2` owned hexes and `20` Wood. Level `3` requires `4` owned hexes and `40` Wood. These requirements are Inspector-editable on `BuildManager`.
- Press `U` to attempt a clan upgrade. All Wood costs use `PlayerInventory.Spend` and are skipped when `freeBuildForTesting` is enabled.
- The NPC house limit is equal to the current clan level. Press `N` to place an NPC house on owned land. Houses cost `15` Wood and use the all-or-nothing `Spend` transaction; the cost is skipped with `freeBuildForTesting`.
- Each house creates exactly one female gatherer and one male NPC. The male is idle. The female gathers Wood from the nearest available node, waits briefly, and repeats.
- Gatherers route through the territory gate and between the gate and Home rather than crossing perimeter walls. When gathering outside owned land, they travel from the gate to the node and return from the node through the gate.

## NPC save data

- The versioned JSON save stores `ClanLevel` and the serialized world positions of placed NPC houses.
- Loading rebuilds only the saved houses and spawns each house's two NPCs once. Existing house/NPC visuals are cleared before restoration to prevent duplicates.
- Older saves that do not contain these fields load as clan level `1` with zero NPC houses.

## Compatibility

Preserve existing gameplay behavior during refactoring except where the rules above explicitly define a change.

## HUD polish

- The existing HUD shows one objective line: Gather Wood, Place Home, Buy a second hex, Upgrade clan, Place an NPC house, Defeat the dragon, then Free play.
- Objective progress is derived from inventory, `GameState`, owned hexes, NPC houses, clan level, and dragon defeat state so loaded saves show the correct objective.
- Press `H` to toggle the on-screen help panel.
- The HUD briefly shows refused-action feedback for insufficient resources, non-adjacent land, and the NPC house limit.
- Defeating the dragon briefly shows a `VICTORY` message while leaving the game in free play.
