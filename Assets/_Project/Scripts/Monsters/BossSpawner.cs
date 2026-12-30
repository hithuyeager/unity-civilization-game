using System;
using System.Collections.Generic;
using Civilization.Core;
using Civilization.Player;
using Civilization.UI;
using Civilization.World;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// Spawns configured bosses on rare sites or the closest unowned hex and manages capture and play-time respawns.
    /// </summary>
    public sealed class BossSpawner : MonoBehaviour
    {
        [Serializable]
        public sealed class BossSpawnEntry
        {
            [SerializeField] private BossDefinition definition;
            [SerializeField] private GameObject prefab;

            public BossDefinition Definition => definition;
            public GameObject Prefab => prefab;
        }

        [SerializeField] private HexGridManager gridManager;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private ThirdPersonLandMover playerMover;
        [SerializeField] private BossSpawnEntry[] bosses = Array.Empty<BossSpawnEntry>();

        private readonly Dictionary<string, Boss> _activeBosses = new(StringComparer.Ordinal);
        private readonly HashSet<HexCoord> _activeSites = new();
        private GameSaveManager _saveManager;
        private bool _restored;

        private void Awake()
        {
            if (playerTransform == null && playerMover != null)
            {
                playerTransform = playerMover.transform;
            }

            if (playerTransform == null)
            {
                playerTransform = transform;
            }

            if (playerMover == null)
            {
                playerMover = playerTransform.GetComponent<ThirdPersonLandMover>();
            }

            if (playerMover != null)
            {
                _saveManager = playerMover.GetComponent<GameSaveManager>();
            }
        }

        private void Start()
        {
            if (_restored || playerMover == null || playerMover.State == null)
            {
                return;
            }

            RestoreBossState(playerMover.State);
        }

        private void Update()
        {
            if (!_restored || playerMover == null || playerMover.State == null)
            {
                return;
            }

            GameState state = playerMover.State;
            if (state.BossRespawns == null)
            {
                state.EnsureInitialized();
            }

            float deltaTime = Time.deltaTime;
            for (int i = state.BossRespawns.Count - 1; i >= 0; i--)
            {
                BossRespawnEntry entry = state.BossRespawns[i];
                if (entry == null)
                {
                    state.BossRespawns.RemoveAt(i);
                    continue;
                }

                if (state.IsBossCaptured(entry.BossId))
                {
                    state.BossRespawns.RemoveAt(i);
                    continue;
                }

                if (!TryGetDefinition(entry.BossId, out BossDefinition definition))
                {
                    continue;
                }

                if (entry.RemainingSeconds > 0f)
                {
                    entry.RemainingSeconds = Mathf.Max(0f, entry.RemainingSeconds - deltaTime);
                    if (entry.RemainingSeconds > 0f)
                    {
                        continue;
                    }
                }

                if (_activeBosses.ContainsKey(definition.Id))
                {
                    state.BossRespawns.RemoveAt(i);
                    continue;
                }

                if (TrySpawnBoss(definition, false, out _))
                {
                    state.BossRespawns.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Reconciles active bosses and pending respawns with the persisted game state.
        /// </summary>
        public void RestoreBossState(GameState state)
        {
            if (state == null)
            {
                Debug.LogError("BossSpawner cannot restore boss state without a GameState.", this);
                return;
            }

            if (gridManager == null || playerTransform == null || playerMover == null)
            {
                Debug.LogError("BossSpawner requires the grid and player references before spawning.", this);
                return;
            }

            state.EnsureInitialized();
            ClearExistingBosses();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            if (bosses != null)
            {
                for (int i = 0; i < bosses.Length; i++)
                {
                    BossSpawnEntry entry = bosses[i];
                    BossDefinition definition = entry?.Definition;
                    if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
                    {
                        Debug.LogError("BossSpawner has a boss entry without a valid BossDefinition.", this);
                        continue;
                    }

                    string bossId = definition.Id.Trim();
                    if (!seenIds.Add(bossId))
                    {
                        Debug.LogError($"BossSpawner has a duplicate BossDefinition ID '{bossId}'.", this);
                        continue;
                    }

                    if (state.IsBossCaptured(bossId))
                    {
                        state.ClearBossRespawn(bossId);
                        continue;
                    }

                    BossRespawnEntry pending = state.FindBossRespawn(bossId);
                    if (pending != null && pending.RemainingSeconds > 0f)
                    {
                        continue;
                    }

                    if (TrySpawnBoss(definition, true, out _))
                    {
                        if (pending != null)
                        {
                            state.ClearBossRespawn(bossId);
                        }
                    }
                    else if (pending != null)
                    {
                        pending.RemainingSeconds = 0f;
                    }
                    else if (FindEntry(bossId)?.Prefab != null)
                    {
                        state.SetBossRespawn(bossId, 0f);
                    }
                }
            }

            _restored = true;
        }

        /// <summary>
        /// Gets whether the boss can currently be captured by the player.
        /// </summary>
        public bool CanCaptureBoss(Boss boss)
        {
            return boss != null &&
                   boss.CanBeCaptured() &&
                   playerMover != null &&
                   playerMover.State != null;
        }

        /// <summary>
        /// Captures a weakened boss, records it permanently and saves immediately.
        /// </summary>
        public bool TryCaptureBoss(Boss boss)
        {
            if (!CanCaptureBoss(boss))
            {
                return false;
            }

            BossDefinition definition = boss.Definition;
            GameState state = playerMover.State;
            state.EnsureInitialized();
            if (state.IsBossCaptured(definition.Id) || !state.CaptureBoss(definition.Id))
            {
                return false;
            }

            if (!boss.TryCapture())
            {
                state.CapturedBossIds.Remove(definition.Id);
                return false;
            }

            RemoveActiveBoss(boss);
            string displayName = GetDisplayName(definition);
            PlayerVitalsHud.ShowVictory(displayName);
            if (_saveManager != null)
            {
                _saveManager.SaveNow();
            }
            else
            {
                Debug.LogError("Cannot save the captured boss without a GameSaveManager.", this);
            }

            Debug.Log($"Captured {displayName} ({definition.Id}).", this);
            return true;
        }

        /// <summary>
        /// Resolves a configured boss definition by stable ID.
        /// </summary>
        public bool TryGetDefinition(string bossId, out BossDefinition definition)
        {
            definition = null;
            if (string.IsNullOrWhiteSpace(bossId) || bosses == null)
            {
                return false;
            }

            string trimmedId = bossId.Trim();
            for (int i = 0; i < bosses.Length; i++)
            {
                BossDefinition candidate = bosses[i]?.Definition;
                if (candidate != null && candidate.Id == trimmedId)
                {
                    definition = candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Creates a stationary visual for a captured boss without registering it as a wild boss.
        /// The visual has no active behaviours or colliders and never affects respawn state.
        /// </summary>
        public bool TryCreateCapturedBossDisplay(string bossId, Transform parent, out GameObject display)
        {
            display = null;
            if (!TryGetDefinition(bossId, out BossDefinition definition))
            {
                return false;
            }

            BossSpawnEntry entry = FindEntry(definition.Id);
            if (entry?.Prefab == null)
            {
                return false;
            }

            display = Instantiate(entry.Prefab, parent, false);
            display.name = $"{GetDisplayName(definition)} Gate Display";
            display.SetActive(false);

            MonoBehaviour[] behaviours = display.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                behaviours[i].enabled = false;
            }

            Collider[] colliders = display.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                colliders[i].enabled = false;
            }

            display.SetActive(true);
            return true;
        }

        private bool TrySpawnBoss(BossDefinition definition, bool logFailure, out Boss boss)
        {
            boss = null;
            if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
            {
                return false;
            }

            if (_activeBosses.ContainsKey(definition.Id))
            {
                return false;
            }

            BossSpawnEntry entry = FindEntry(definition.Id);
            if (entry == null || entry.Prefab == null)
            {
                if (logFailure)
                {
                    Debug.LogError($"BossSpawner has no visual prefab for boss '{definition.Id}'.", this);
                }

                return false;
            }

            if (!TryChooseSite(out HexCoord siteHex))
            {
                if (logFailure)
                {
                    Debug.LogError($"BossSpawner could not find a spawn site for boss '{definition.Id}'.", this);
                }

                return false;
            }

            Vector3 position = gridManager.HexToWorld(siteHex) + Vector3.up * 2.5f;
            GameObject bossObject = Instantiate(entry.Prefab, position, Quaternion.identity);
            bossObject.name = $"{GetDisplayName(definition)} Boss";
            boss = bossObject.GetComponent<Boss>();
            if (boss == null)
            {
                boss = bossObject.AddComponent<Boss>();
            }

            boss.Initialize(definition, siteHex, position, playerMover);
            boss.Defeated += HandleBossDefeated;
            _activeBosses.Add(definition.Id, boss);
            _activeSites.Add(siteHex);
            return true;
        }

        private void HandleBossDefeated(Boss boss)
        {
            if (boss == null)
            {
                return;
            }

            BossDefinition definition = boss.Definition;
            if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
            {
                return;
            }

            _activeBosses.Remove(definition.Id);
            if (boss.Data != null)
            {
                _activeSites.Remove(boss.Data.SiteHex);
            }

            string displayName = GetDisplayName(definition);
            GameState state = playerMover != null ? playerMover.State : null;
            if (state != null)
            {
                state.SetBossRespawn(definition.Id, definition.RespawnDelaySeconds);
            }

            PlayerVitalsHud.ShowBossDefeated(displayName);
            if (_saveManager != null)
            {
                _saveManager.SaveNow();
            }
            else
            {
                Debug.LogError("Cannot save the defeated boss without a GameSaveManager.", this);
            }

            Debug.Log(
                $"{displayName} defeated! It will return in {Mathf.Max(0f, definition.RespawnDelaySeconds):0.#} seconds of play.",
                this);
            boss.gameObject.SetActive(false);
            Destroy(boss.gameObject);
        }

        private void RemoveActiveBoss(Boss boss)
        {
            BossDefinition definition = boss.Definition;
            if (definition != null)
            {
                _activeBosses.Remove(definition.Id);
            }

            if (boss.Data != null)
            {
                _activeSites.Remove(boss.Data.SiteHex);
            }

            boss.gameObject.SetActive(false);
            Destroy(boss.gameObject);
        }

        private void ClearExistingBosses()
        {
            Boss[] existingBosses = FindObjectsByType<Boss>(FindObjectsInactive.Include);
            for (int i = 0; i < existingBosses.Length; i++)
            {
                Boss existingBoss = existingBosses[i];
                if (existingBoss == null)
                {
                    continue;
                }

                existingBoss.gameObject.SetActive(false);
                Destroy(existingBoss.gameObject);
            }

            _activeBosses.Clear();
            _activeSites.Clear();
        }

        private BossSpawnEntry FindEntry(string bossId)
        {
            if (bosses == null || string.IsNullOrWhiteSpace(bossId))
            {
                return null;
            }

            string trimmedId = bossId.Trim();
            for (int i = 0; i < bosses.Length; i++)
            {
                BossSpawnEntry entry = bosses[i];
                if (entry?.Definition != null && entry.Definition.Id == trimmedId)
                {
                    return entry;
                }
            }

            return null;
        }

        private bool TryChooseSite(out HexCoord siteHex)
        {
            if (gridManager == null || playerTransform == null)
            {
                siteHex = default;
                return false;
            }

            foreach (var tileEntry in gridManager.Tiles)
            {
                HexTileData tile = tileEntry.Value;
                if (tile.Biome == BiomeType.Mountain &&
                    tile.HasRareDragonSite &&
                    !_activeSites.Contains(tileEntry.Key))
                {
                    siteHex = tileEntry.Key;
                    return true;
                }
            }

            bool foundUnownedTile = false;
            float closestDistanceSquared = float.PositiveInfinity;
            siteHex = default;
            HexCoord playerHex = gridManager.WorldToHex(playerTransform.position);

            foreach (var tileEntry in gridManager.Tiles)
            {
                if (tileEntry.Value.IsOwned ||
                    tileEntry.Key.Equals(playerHex) ||
                    _activeSites.Contains(tileEntry.Key))
                {
                    continue;
                }

                Vector3 tilePosition = gridManager.HexToWorld(tileEntry.Key);
                float distanceSquared = (tilePosition - playerTransform.position).sqrMagnitude;
                if (distanceSquared < closestDistanceSquared)
                {
                    closestDistanceSquared = distanceSquared;
                    siteHex = tileEntry.Key;
                    foundUnownedTile = true;
                }
            }

            return foundUnownedTile;
        }

        private static string GetDisplayName(BossDefinition definition)
        {
            return string.IsNullOrWhiteSpace(definition.DisplayName) ? definition.Id : definition.DisplayName;
        }
    }
}
