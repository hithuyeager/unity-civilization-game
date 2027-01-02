# Civilization: master plan for the AI architect

Replaces PHASE1.md. Updated 2 Jan 2027. Numbers are starting values; tune after playtests.

## 0. Your role (AI architect)
You turn this plan into small prompts for a coding agent. You do not write the code.
- One task per agent session. Work on main for small tasks; use a branch for risky ones (server, save/load, war). The agent plans first; Hithesh approves.
- Use the prompt template in section 10.
- Never invent numbers, features or files. If the plan is silent, ask Hithesh, with a proposed default.
- Decide small implementation choices yourself. Be honest and short, in simple English.
- Do not bring back removed features (timed raids) unasked. Night raids are approved.
- Review the agent's plan for: server authority, late joiners, save/load, data-driven design, phone performance, scope.
- After each task, Hithesh compiles and tests in Unity. Only then give commit, push and merge commands (Windows PowerShell).

## 1. Project facts
- Unity 6 (6000.7.1f1), C#, Netcode for GameObjects 3.3.1.
- Android first: touch controls, 30 FPS on a mid-range phone.
- Dedicated server; phones are only clients. Host/client may still be used for quick development tests.
- Hosting: Hithesh's PC for testing, a rented Linux server later.
- Each world has 10-15 players, its own map and its own save. One server process runs one world.
- First map: desert only. Every world uses the same layout with a separate save. Random maps later.
- Repo: https://github.com/hithuyeager/unity-civilization-game
- Multiplayer scene: Assets/Scenes/NetWorld.unity. Player: Assets/_Project/NetWorldPlayer.prefab.
- Net code: Assets/_Project/Scripts/Net. Data: Assets/_Project/Data. Tests: Assets/_Project/Tests.
- Existing definitions: ItemDefinition, MonsterDefinition, BossDefinition, NpcDefinition, BuildingDefinition, RaidDefinition. Extend these first.
- Single-player is frozen. Do not add features to it.

Known gaps (from code reading before task 1, not a play test)
- NetWorld save/load, server-only start, touch controls and desert biome: not built.
- Night raids exist. Do not rebuild; read the existing code and change it.
- Clan level stops at 3.
- NetPlayerCombat, NetWildMonster and NetNpc are very large.
- NetWorld day/night is set to 20 s / 20 s (code default is 300 / 90).
- Horses exist in code. They are turned off for now; keep the code.

Open bug
- After a client disconnects and rejoins a running server, bosses and resource nodes are missing. Cause not proven.

## 2. The game
Third-person action, creatures and clan building in one shared world.
Loop: gather and hunt → deposit → upgrade → night raid → war → pulls → explore further.
Each player has an own bag, clan, store, land and creatures. Land and resource nodes are shared.

### Desert resources
| Resource | Source |
|---|---|
| Wood | Dry trees |
| Coal, Gold | Rocky patches |
| Water | Oasis |

## 3. Rules
### Clan levels (like Union Level: no stats, only unlocks and caps)
Character and boss level cap = clan level x 5.

| Level | Wood / Coal / Gold | Hexes needed to upgrade | Store cap per resource | Unlocks |
|---|---|---|---|---|
| 1 | - | - | 500 | Start |
| 2 | 300 / 90 / 0 | 4 | 1000 | Guards |
| 3 | 700 / 250 / 100 | 8 | 1800 | War |
| 4 | 1300 / 500 / 300 | 14 | 3000 | Dragon |
| 5 | 2100 / 800 / 600 | 20 | 4000 | Phase 1 win |

- Pace target: about 5 hours to level 5.
- Land: 10 gold + 10 wood per hex, max 40 owned per player, about 80-hex reserved zone per clan.
- Gathering: hold to gather, 10 per tick.
- Bag cap 100 per resource; every building cost must fit. Full store: NPCs rest.

### Combat (inspired by Wuthering Waves; no copied names or assets)
- Sword only for now. 3-hit combo (1, 1, 1.75), held heavy, perfect dodge (~0.3 s) + counter, one skill, one ultimate, boss stagger bar. Parry later. No mid-fight swapping.
- damage = ATK x combo x 100/(100+DEF) x crit. PvP x 0.5.
- Feel: hit-stop, camera shake, damage numbers, dodge cancel.

| Stat | Char level 1 | Per level | Level 25 |
|---|---|---|---|
| ATK | 20 | +0.6 | 34.4 |
| DEF | 0 | +1.7 | 40.8 |
| HP | 100 | +2.5 | 160 |
| Crit rate | 5% | +0.6% | 19.4% |
| Crit damage | 150% | +1.5% | 186% |

### XP
Next level = 100 x current level. Hunt 50, raid 200, war win 1000, loss 200, XP pack 500. Bosses get the same XP only for fights they join.

Reaching character level 20 (19,000 XP) fits the 5-hour game. Levels 21-25 are a long-term goal.

### Creatures
- Epic = boss. X is captured, Y comes only from pulls. Equal total strength. Fight, explore, guard. Never transformable.
- Rare: explore, player can transform into them, weaker, never guard. One form in Phase 1.
- One boss attacks in war, one guards. A defeated boss rests; never lost.
- Boss damage must scale with level.
- Dragon is locked until clan level 4, with an admin command for testing.
- Dragon (proposed: Epic X): energy for flight and fire; on low energy it lands and rests 10 s.

### Characters and pulls
- Proposed: Blade, Guardian, Hunter. Same sword moves, different skill and ultimate. One free.
- Crystals are earned only. 10 per pull. Base rate 2% (proposed), guaranteed by pull 60, then reset.
- Prizes: characters and Y bosses; otherwise XP packs or materials. Duplicate refunds 5.

### Night raid
- Starts at clan level 2, after guards unlock.
- No warning. The raid starts at dusk and lasts the whole night (240 s).
- Vampires (later other monsters) keep spawning in waves. Each wave is stronger, and more dangerous monsters appear as the night goes on.
- Starting strength follows clan level. Growth resets every night.
- 30 alive at once per world, shared equally between raided clans, at most 10 per clan.
- Dawn ends the raid. You win if they never reached your Home.
- Win: 5 x clan level gold, 20 crystals, 200 XP. Vampires reach your Home: lose 10% of the store.
- Proposed (not approved): 4 waves of 60 s, each adding 25% HP and damage.

### Defences
Walls, gates, guards, towers and traps. All are needed for the first playtest.
- Players build them on own land at any time. They cost normal resources (wood, coal, gold).
- They stay after the night and need no repair. Old traps become weak compared with stronger monsters.
- Towers and traps have a placement limit.
- They attack monsters automatically. They attack another player only during a declared war between the two, and only that opponent.
- Server decides targets, hits and damage; data in BuildingDefinition.

Proposed starting values (not approved):
| Defence | Cost | Unlock | Limit per clan | Effect |
|---|---|---|---|---|
| Tower | 60 wood + 30 coal | Clan level 2 | Clan level | Shoots the nearest target in 12 m every 2 s |
| Trap | 20 wood + 10 coal | Clan level 2 | 3 x clan level | Damages a target that steps on it |

### Clan war
- Level 3+, at most 1 level apart, both online, daytime, one war per clan.
- 2 min warning, 5 min battle, attacker fee 50 wood. Store and bags locked from declaration.
- Attacker wins: break gate, hold house 30 s. Gets 20% of store and 100 crystals. Lower-level target: half.
- Defender wins: 60 crystals and the fee. Loser: small XP, 20 min protection.
- Loot above the winner's cap is not taken. Crystals once per opponent per real day.
- Disconnect: 60 s to rejoin. The war timer keeps running.
- Attacker not back after 60 s: forfeit. Defender quits: war continues.
- Server restart: cancel the war and refund the fee.
- 2+ levels apart: friendly duel, no rewards.

## 4. Architecture
Four layers. Lower layers never depend on higher ones.
1. Data: ScriptableObjects with permanent string IDs.
2. Rules: plain C#, no scene access, unit tested.
3. Server systems: Combat, Progression, Economy, Creature, NpcJob, Building, Raid, War, Gacha, Save.
4. Network and view: requests, sync, UI, animation.

- The server decides damage, loot, pulls, levels and costs. Never trust client values.
- The server must run with no local player, camera or UI. Nothing may depend on a host.
- Test keys are admin commands, checked on the server.
- Clients play animations at once (anticipation); server confirms results.
- State that late joiners need goes in NetworkVariables or NetworkLists, not one-off RPCs.
- Design so each phone can later receive only nearby objects: do not assume every client has every object. Build the filtering after the server works.
- One balance asset for global numbers. No gameplay numbers hard-coded.
- New logic goes in a new system, not into the large existing classes. Move old code only when a task touches it. No big rewrite.

## 5. Save
- Permanent player ID (local GUID for testing, account login before public release). Server keys all ownership by it. Names are for display only. Two test clients on one PC need different IDs.
- One save per world, on the server.
- Per player: bag, store, clan level, character levels and XP, owned characters, creatures, crystals, pity count, home, buildings, NPCs, land, walls, gates, cooldowns.
- World: day/night time and changed resource nodes.
- Save a version number; write migrations when fields change. Save by content ID, never by list position.
- Write to a temporary file, then replace, so a crash cannot corrupt the save.

## 6. How to add content (keep this true as the game grows)
| Add | Data needed | Code needed only if |
|---|---|---|
| Resource | Item: ID, stack cap, node, yield, respawn | It has a new gathering action |
| Character | Stats, skill, ultimate, model, rarity, pull pool | The skill has a new effect type |
| Dragon or boss | Stats, attacks, energy, X or Y, movement type | A new movement or attack type |
| Rare form | Model, movement type, speed, camera | A new movement type |
| Clan building | Cost, size, required clan level, function | A new function |
| NPC job | Input, output, work time, station building | A new behaviour |
| Banner or raid | Pool and rates, or waves and rewards | A new rule |

Each NPC job follows: find station → take input → work → deliver output → rest.
Each building has one function: store, job station, defence or decoration.

## 7. Roadmap
Phase 1: playable loop. Do in order.

| # | Task | Done when |
|---|---|---|
| 1 | Permanent player ID (in testing) | Rejoin keeps land and home ownership |
| 2 | Dedicated server build | Runs with no local player; two clients join and play |
| 3 | Save/load per world | Rejoin and server restart keep everything |
| 4 | Touch controls and Android test build | Current features playable on a phone; FPS measured |
| 5 | Desert map | All resources obtainable; bosses spawn; no horses |
| 6 | Day/night 300 s / 240 s; item/balance data, bag and store caps, hold to gather | Values change without code edits |
| 7 | Damage calculator and character stats | Tests pass; server and clients agree on damage |
| 8 | XP, clan levels 1-5, caps, guards | Level 5 reachable; gates enforced |
| 9 | Change the current raids to match section 3 | Waves grow through the night; works for two players and a late joiner |
| 10 | Towers and traps | Hit monsters, ignore players outside war; saved, and seen by a late joiner |
| 11 | Playtest 30 min with friends on phones | Fix what is boring or broken |
| 12 | Send each phone only nearby objects | Measured before and after; nothing missing on rejoin |
| 13 | Clan war | Every disconnect case works; defences hit only the war opponent |
| 14 | Dodge counter, skill, ultimate, stagger | Feels fair on a phone |
| 15 | Creature data, X and Y bosses, dragon unlock | Guard and attack slots work |
| 16 | Characters, crystals, pulls | Reconnect cannot reroll |
| 17 | One rare transform form | Other players see it correctly |

Finish 1-11 first.

Phase 2: farming, kitchen and dining, free building and decoration, boss level-up area, more NPC jobs, weapon classes, parry.
Phase 3: random maps, more dragons, characters, bosses, resources, regions, world events.
Phase 4 (before public release): account login, rented Linux server, database instead of save file, anti-cheat.

## 8. Testing each task
Server + two clients (from task 4, one on Android). Check as a client, join late, disconnect mid-action, restart the server. Until task 2 is done, use host + one client.

## 9. Agent rules
AGENTS.md holds them and must match this plan.

## 10. Agent prompt template
    Task: <one outcome>
    Read: docs/MASTER_PLAN.md sections <n>; <files>
    Give a plan first and wait for approval.
    Requirements: <exact rules and numbers>
    Server/late-join/save behaviour: <what>
    Setup: editor setup script if prefab or scene changes are needed.
    Tests: <plain rules only, or none>. Don't open or compile Unity.
    Use only repo files; no web search.
    Do nothing beyond this task.
    Reply with files changed and how to check (3 lines).

## 11. Open questions
- Heavy, counter, skill and ultimate numbers; boss stats per level; character and rare-form designs; final name for crystals.
- Who may use admin commands? Proposed: only the server console.
- Where do berries and healing herbs come from in the desert? Proposed: the oasis.
- Tower and trap values, limits and wave growth (section 3). Proposed: use those values, tune at the playtest.
- How do players replace weak traps? Proposed: stronger tiers unlock with clan level; removing an old one frees its slot.
- What happens after vampires reach Home? Proposed: lose 10% once, and that clan's raid ends for the night.
- Keep "every third night is double"? Proposed: drop it, since waves already grow.
- In war, do defences work during the 2 min warning? Proposed: no, only in the 5 min battle.
- Is a 240 s night long enough for vampires to reach Home? Proposed: measure at task 9.