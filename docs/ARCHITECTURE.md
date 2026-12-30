# Architecture

## Simulation and presentation

- Store static definitions and configuration in `ScriptableObject` assets under `Assets/_Project/Data`.
- Building, monster, NPC, and raid definitions (`BuildingDefinition`, `MonsterDefinition`, `NpcDefinition`, `RaidDefinition`) live under `Assets/_Project/Data/Buildings`, `Monsters`, `NPCs`, and `Raids`. Managers resolve matching definitions first and fall back to their legacy serialized defaults when an array or entry is unassigned. Runtime state classes (`BuildingData`, `MonsterData`, `NpcData`) remain plain serializable types.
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
- Boss attacks reduce Health. Reaching zero triggers one respawn at the Home position, or the initial start position when no Home exists; restore full Health/Energy and remove `floor(25%)` of each carried raw resource. Consumables are not lost.
- Show Health and Energy bars with numeric values. In the Editor, `F1` damages Health, `F2` drains Energy, and `F3` refills both.
- Living Dogs show a non-colliding, camera-facing world-space health bar above the head only after taking damage. It uses the existing HP, hides on death or capture, and marks the existing `35%` capture threshold without changing capture rules.
- Assigned guards and the assigned gate boss show matching non-colliding, camera-facing duty-HP bars above them that follow their movement, including the flying boss. Their bars read current and maximum HP from a shared runtime defense session. Guard duty HP is base `100` and gate-boss duty HP is base `500`, each increased by `20%` per clan level above `1` (Inspector-editable). Maximum HP recalculates only when clan level changes and preserves the current HP percentage. These duty-HP values are not saved, and wild-boss HP and behaviour remain unchanged.
- Dogs attack the player as before for `10` damage. A Dog damaged by an assigned guard or gate boss retaliates for `5` damage at least every `1.5` seconds (Inspector-editable). The attacker becomes a candidate only if it is a valid target at that moment: conscious, assigned, within reach and not separated by a perimeter wall. A Dog keeps a valid current defender target instead of switching whenever another defender hits it; when that target is invalid it chooses the nearest remaining candidate. If none remain it returns to its existing player behaviour, or roams when the player is not eligible. Weakened Dogs below the capture threshold still flee instead of retaliating. Retaliation uses horizontal distance, including against the flying boss. Dogs never target the gate, walls, or unassigned NPCs.
- Assigned defenders heal `5%` of maximum HP per second after `10` seconds without taking damage. At `0` HP a guard is knocked out for `60` seconds and the gate boss rests for `300` seconds, then each returns at full HP. A knocked-out defender cannot attack or be targeted, is shown with different health-bar colours, and stays or returns to its post. Its timer is keyed to its stable identity, so unassigning and reassigning cannot reset or skip it. Timers and healing continue while unassigned. When all guards are down the boss defends alone; when every assigned defender is down, Dogs return to their normal player-or-roaming behaviour. All of this is runtime-only: no duty HP, recovery, or knockout timer is saved, so loading or starting a new game resets it.

## Home teleport and restore

- Press `T` to begin a five-second Home teleport cast. No cast starts without an existing Home; the HUD shows the remaining time while casting.
- Taking damage, moving, jumping, or dying cancels the cast and hides its countdown. On completion, teleport to the same grounded, obstacle-clear position used for Home respawn, then save.
- Within `3.5` units of the Home, the HUD prompts the player to press `F`. This restores Health and Energy to their maximums and saves immediately.

## Food and medicine

- Gather nodes with `E` within range: Berry bushes spawn in grassland and forest biomes; Healing Herb plants spawn in forests.
- Press `1` to consume one Berries for `20` Energy, or `2` to consume one Healing Herb for `25` Health. Restore values are configured on each `ItemDefinition` and clamp to the target maximum.
- Do not consume an item when its count is zero or its target stat is already full. The HUD shows both consumable counts.
- Consumable stacks persist through the existing versioned inventory save; older saves without these item IDs load with counts of zero.

## World regions and resources

- Use a fixed, deterministic region layout that is identical every launch: Grassland in the centre, Forest in the outer east, Mountain in the outer north/northwest, and River/Lake in the outer south/southwest, with slightly irregular borders.
- Render each region with a distinct simple ground colour using generated, non-colliding visual meshes that sit above the base ground plane and remain clear of wall footprints and resource nodes.
- Spawn resources only inside their matching region: Grassland gets Berries; Forest gets Wood, Berries, and Healing Herb; Mountain gets Coal and Gold; River/Lake gets Water.
- Each hex has an Inspector-editable density chance to be populated. Populated hexes spawn `1-3` scattered nodes of that region's resources, mixing resource types where the region has more than one, while some hexes remain empty.
- Each resource type has an Inspector-editable amount per node: Berries `25`, Wood `30`, Water `30`, Coal `15`, Gold `5`, and Healing Herb `25`.
- Gold is rare in Mountain: using the fixed seed, only about one-third of populated Mountain hexes contain at most one Gold node, spread across the region; the other Mountain nodes are Coal.
- Use a fixed seed and deterministic coordinates for node placement so positions are identical every launch. Keep nodes clear of hex edges so none sit inside walls, and keep a few Wood and Berry nodes in the inner hexes around the centre within their correct regions.
- Depleted resource nodes disappear visually and stop colliding, but their GameObjects stay active so refill timers continue. Depletion disables only renderers and colliders; refill restores the full starting amount and re-enables them after the Inspector-editable refill delay (default `300` seconds, or 5 minutes).
- Empty nodes cannot be gathered or targeted and show no interaction prompt. If an NPC gatherer's target empties before she arrives, she immediately selects another available node of her house's chosen resource.

## Wild horses and stables

- Wild horses spawn and roam only in Forest regions, choosing random positions across the whole Forest and wandering randomly within it. They never attack; pressing `J` damages them, and damage makes them flee while remaining catchable on foot. They stay inside Forest and cannot cross walls, including while fleeing, and avoid getting stuck at region borders. If the Forest is fully enclosed or no open Forest position is available, spawning is deferred and retried later.
- Horse capture with `C` requires `0 < CurrentHp / MaxHp < 0.35` (strictly below 35%, editable), a stable, and room under the horse limit. Capture has an editable `70%` success chance and consumes no item. A failed attempt kills the wild horse; an ineligible attempt does not roll or kill.
- The horse limit is the number of male NPCs plus `1` for the player's own horse. Without a stable or when at the limit, capture is refused before rolling and the HUD explains why. This limit does not apply to other monsters, whose existing capture rule is unchanged.
- Press `G` to place one stable per clan on owned land, requiring a Home and an editable Wood cost (default `20`, all-or-nothing via `PlayerInventory.Spend`, skipped only by `freeBuildForTesting`).
- Captured horses are stored only in `GameState.OwnedHorses` with unique IDs and appear as passive visuals at the stable. They cannot be attacked, captured, or transformed, and are not added to `MonsterBag`.
- Near the Stable (within an Inspector-editable horizontal range of the barn or corral, default `3.5`) with at least one owned horse, the HUD shows `V to ride`. Press `V` to mount the first owned horse; press `V` again to dismount anywhere and return the horse to the Stable.
- While mounted, movement speed is `12` and jump height is `2.8`, both Inspector-editable. Mounted movement ignores Energy speed scaling, costs no Energy to jump, and disables sprinting and its Energy drain.
- While mounted, attack (`J`), dodge (`Q`), and capture (`C`) are disabled.
- Death, Home teleport completion, and loading or resetting the game dismount the player. Mounted state is runtime-only and not saved, so loading starts on foot. Mounting never changes horse ownership data, walls, or the CharacterController size.
- While mounted, a simple non-colliding horse cube is shown under the player and the ridden horse's stable visual is hidden. Rebuilding stable horse visuals while mounted keeps the ridden horse hidden.
- Each lost wild horse (killed or failed capture) respawns in Forest after the editable delay (default `60` seconds). Successful captures do not respawn.

## Bosses

- Define bosses with `BossDefinition` assets under `Assets/_Project/Data/Bosses`: stable unique ID, display name, maximum HP, attack damage, capture threshold, and respawn delay. `BossSpawner` binds each definition to a visual prefab, so adding a boss requires only data and visuals.
- The Dragon is the `dragon` boss definition with `200` HP, `15` damage, a `0.35` capture threshold, and a `600`-second respawn delay. Boss attacks keep the existing range and interval, and player melee deals `25` damage to bosses.
- Press `C` near a living boss to capture it when `0 < CurrentHp / MaxHp` is strictly below its configured capture threshold. Boss captures always succeed and consume no item. Target selection prefers the nearest target that can actually be captured, so an ineligible boss never blocks a wild-monster or horse capture.
- Capturing a boss records one entry per boss ID in `GameState.CapturedBossIds`; captured bosses never respawn. Defeating a boss without capturing it removes it temporarily and shows `"<Boss name> defeated, it will return"`. It respawns after its configured play-time delay; remaining delays persist per boss ID in `GameState.BossRespawns` and only count down while playing.
- Capturing a boss shows victory using the boss's display name from its definition. Bosses are not added to `MonsterBag`, and no boss abilities or fusion are included yet.

## Gate assignments

- Within interaction range of the territory gate, the HUD prompts the player to press `P`. `P` opens or closes a small assignment panel, and walking away from the gate closes it automatically.
- While the panel is open, the cursor is visible and unlocked and mouse-look camera rotation is disabled. Closing the panel, including through player death, teleport, disabling, or destruction, restores the cursor and camera input state that existed before opening.
- Up to two existing male NPCs may be assigned as guards. Each assigned guard uses its existing visual, becomes non-blocking, stands outside and beside the gate on its own side, and faces outward. Removing a guard returns it to its original house position and collider state.
- At most one captured boss may be assigned. It is shown facing outward, just inside the wall beside the gate, scaled to fit, and fights Dogs within its configured range. Stationed bosses have no colliders, cannot be captured by the player, are not registered as wild bosses, and do not change capture or respawn state or count as wild respawns. Their duty HP is separate from wild-boss HP and can be reduced only by Dog retaliation.
- Guards flank the clear opening and stationed guards and bosses have no active colliders, so they do not block the gate or the gatherer's route.
- Boss placement preserves the gate passage and avoids perimeter walls, buildings, and resource nodes. If the preferred placement overlaps one, the display shifts inward or sideways and, when needed, shrinks while staying inside the gate's owned hex. If no valid placement exists, the display is hidden until one becomes available.
- Station positions follow the gate's stored edge geometry. Buying land that relocates the gate moves assigned guards and the boss with it. A destroyed gate keeps its edge position, so assignments remain there. Destroying the gate object does not destroy station visuals.
- Assignments are saved immediately and restored after land, houses/NPCs, and wild bosses. Unassigned guards remain at their houses.

## Persistence

- Persist the authoritative `GameState` as versioned JSON in `Application.persistentDataPath`; keep its inventory and owned-hex collections in serializable lists for `JsonUtility`.
- Write to a temporary file in the save directory and replace the save atomically. Preserve corrupt or unsupported saves as adjacent backups before starting a new game.
- Restore inventory, owned hexes, Home and player positions, Health/Energy, captured boss IDs, pending boss respawn delays, male NPC stable IDs, per-house gatherer resources, and gate assignments without charging resources or creating duplicate world objects. Older saves without Health/Energy load with both at their maximum; older saves without gate assignment fields load with no assignments.
- Older saves containing the retired `DragonDefeated` boolean load normally, ignore that field, and make an uncaptured Dragon available again because `CapturedBossIds` is empty.
- Save after Home placement, land purchases, boss capture, boss defeat, Home teleport completion, and Home restore; also save periodically during play and when the application quits.
- Keep save deletion as an Editor-only utility; do not add save controls to player-facing UI until requested.
- Older saves containing retired Dog raid fields remain valid; loaders ignore those fields.
- Saves store `HasStable`, `StablePosition`, and the serializable `OwnedHorses` records (`MonsterData` public fields with unique IDs). Older saves without these fields load with no stable and no horses.
- Saved owned horses are validated for valid species, IDs, HP, and unique IDs, but are never capped to the current horse limit; over-limit horses load and remain displayed. Stable visuals and stable-owned horse visuals are rebuilt from `GameState` without charging resources. Mounted state is not saved, so loading always restores the player on foot.

## Territory and construction

- At most one Home may exist in the game.
- A new game starts with zero owned hexes; no starting hex is granted. The fallback dragon site skips the player's current hex so the boss does not spawn on the player.
- The first Home may be placed on any valid hex, including an unowned hex. Claim an unowned Home hex at no land-purchase cost, and charge the Home's normal Wood cost unless `freeBuildForTesting` is enabled. All other land, cost, gate, and building rules remain unchanged.
- The `L` land-purchase input does nothing until a Home exists. Afterward, a purchase is valid only for an unowned hex adjacent to an owned hex; reject invalid purchases before charging resources.
- Do not place walls manually. Home placement and successful land purchases automatically rebuild perimeter walls: clear previous wall instances first, create walls only along exposed edges, and remove shared interior walls between owned hexes.
- Keep a gate in the outer perimeter. The player and friendly NPCs can pass through it; monsters cannot. Filter player/NPC collisions with the gate and prevent monsters from crossing perimeter colliders.
- Perimeter walls and the gate have configurable maximum HP; their current HP and damage stay keyed to the hex edge and persist in saves. Press `R` within repair range to repair the nearest damaged segment using the configured Wood cost.

## Clan levels and NPC houses

- The clan starts at level `1` and has a maximum level of `3`. Clan level is stored in `GameState`.
- Level `2` requires `2` owned hexes and `20` Wood. Level `3` requires `4` owned hexes and `40` Wood. These requirements are Inspector-editable on `BuildManager`.
- Press `U` to attempt a clan upgrade. All Wood costs use `PlayerInventory.Spend` and are skipped when `freeBuildForTesting` is enabled.
- The NPC house limit is equal to the current clan level. Press `N` to place an NPC house on owned land. Houses cost `15` Wood and use the all-or-nothing `Spend` transaction; the cost is skipped with `freeBuildForTesting`.
- Each house creates exactly one female gatherer and one male NPC. The male is idle. Each house chooses what its female gatherer collects: Wood, Water, Coal, Gold, Berries, or Healing Herb (default Wood).
- Within `3.5` units of an NPC house, the HUD shows `Gatherer: <resource> (K to change)`. Pressing `K` cycles the nearest house in range through Wood, Water, Coal, Gold, Berries, Healing Herb and saves immediately.
- The gatherer only targets available nodes of her house's selected resource and adds that item to inventory. If the choice changes while she is carrying an item, she delivers it first under its original item ID, then switches. If she is walking to or gathering from an old node with empty hands, she retargets immediately.
- When no available, reachable node of the selected resource exists, the gatherer waits and retries until one becomes available or refills, then resumes from the nearest available matching node.
- Gatherers route through the territory gate and between the gate and Home rather than crossing perimeter walls. When gathering outside owned land, they travel from the gate to the node and return from the node through the gate. Selection changes do not alter this routing.

## NPC save data

- The versioned JSON save stores `ClanLevel`, the serialized world positions of placed NPC houses, and each house's selected gatherer resource keyed by house position.
- Each male NPC has a persistent string `StableId` distinct from its runtime `NpcId`. The save records male identities by stable ID and unique house position. Loading reuses those IDs for the corresponding restored male NPCs instead of generating replacements.
- Older saves without gatherer preferences, or saves containing unknown item IDs, load those houses as Wood. The save schema version is unchanged; changing a gatherer's resource saves immediately.
- Older saves without male identity records generate one stable ID per restored male while loading and save those IDs immediately, even if no gate assignment has been made.
- Loading rebuilds only the saved houses and spawns each house's two NPCs once. Existing house/NPC visuals are cleared before restoration to prevent duplicates; duplicate or orphaned save identities are normalized.
- The save also stores `GateGuardNpcIds` (up to two unique male stable IDs) and `GateBossId` (one captured boss definition ID, or empty). Stale IDs are ignored and removed during restoration. Older saves without these fields load with no gate assignments.
- Older saves that do not contain these fields load as clan level `1` with zero NPC houses.

## Compatibility

Preserve existing gameplay behavior during refactoring except where the rules above explicitly define a change.

- Existing save files are preserved; the save schema version is unchanged and no migration or deletion is required.
- Region biomes depend only on hex coordinates, and resource nodes are not persisted. On load, deterministic region resources spawn for the current layout while saved owned hexes, Home and NPC houses, inventory, walls/gates, and gate position restore as before.
- An old save that recorded the original starting hex as owned keeps that hex. Only a new game starts with zero owned hexes. If a saved hex falls in a different region under the new layout, ownership and buildings there remain valid, and the region's resources follow the new table.

## HUD polish

- The existing HUD shows one objective line: Gather Wood, Place Home, Buy a second hex, Upgrade clan, Place an NPC house, Defeat the dragon, then Free play.
- Objective progress is derived from inventory, `GameState`, owned hexes, NPC houses, clan level, and captured Dragon state so loaded saves show the correct objective.
- Press `H` to toggle the on-screen help panel and `I` to toggle a simple inventory panel showing item counts and a `Bosses` section listing captured boss names.
- The HUD shows owned horses against the current limit (including over-limit loaded saves) and briefly shows refused-action feedback for insufficient resources, non-adjacent land, NPC house limits, missing stables, horse limits, ineligible horse capture, and ineligible boss capture.
- Capturing a boss briefly shows a `VICTORY` message using its definition name while leaving the game in free play. Killing a boss without capturing it shows that it will return instead of victory.
