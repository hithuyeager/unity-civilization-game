using System;
using System.Collections.Generic;
using Civilization.Core;
using Civilization.Monsters;
using Civilization.World;
using UnityEngine;
using UnityEngine.Serialization;

namespace Civilization.Player
{
    [Serializable]
    public sealed class InventoryStack
    {
        public string ItemId;
        public int Amount;
    }

    [Serializable]
    public sealed class BossRespawnEntry
    {
        public string BossId;
        public float RemainingSeconds;
    }

    [Serializable]
    public sealed class NpcIdentityRecord
    {
        public string StableId;
        public Vector3 HousePosition;
    }

    [Serializable]
    public sealed class NpcHouseGatherPreference
    {
        public Vector3 HousePosition;
        public string ItemId;
    }

    [Serializable]
    public struct WallDamageEntry
    {
        public HexCoord Hex;
        public int EdgeIndex;
        public float Hp;
    }

    [Serializable]
    public sealed class GameState : PlayerState
    {
        public List<InventoryStack> Inventory = new();
        public List<HexCoord> OwnedHexes = new();
        public List<Vector3> NpcHousePositions = new();
        public List<NpcIdentityRecord> NpcIdentities = new();
        public List<NpcHouseGatherPreference> NpcHouseGatherPreferences = new();
        public Vector3 HomePosition;
        public bool HasHome;
        public bool HasStable;
        public Vector3 StablePosition;
        public List<MonsterData> OwnedHorses = new();
        public List<string> CapturedBossIds = new();
        public List<BossRespawnEntry> BossRespawns = new();
        [FormerlySerializedAs("ClanLevel")]
        [SerializeField] private int clanLevel = 1;

        public List<WallDamageEntry> WallDamage = new();
        public bool HasGate;
        public HexCoord GateHex;
        public int GateEdgeIndex;
        public List<string> GateGuardNpcIds = new();
        public string GateBossId = "";

        public int Currency;

        [FormerlySerializedAs("Health")]
        [SerializeField] private float health = 100f;
        [FormerlySerializedAs("Energy")]
        [SerializeField] private float energy = 100f;
        [SerializeField, Min(0.01f)] private float maxHealth = 100f;
        [SerializeField, Min(0.01f)] private float maxEnergy = 100f;

        /// <summary>
        /// Raised when Health or its configured maximum changes.
        /// </summary>
        public event Action<float, float> HealthChanged;

        /// <summary>
        /// Raised when Energy or its configured maximum changes.
        /// </summary>
        public event Action<float, float> EnergyChanged;

        /// <summary>
        /// Raised when the clan level changes to a different clamped value.
        /// </summary>
        public event Action<int> ClanLevelChanged;

        /// <summary>
        /// Gets or sets the clan level, clamped between 1 and 3.
        /// </summary>
        public int ClanLevel
        {
            get => clanLevel;
            set
            {
                int clampedLevel = Mathf.Clamp(value, 1, 3);
                if (clanLevel == clampedLevel)
                {
                    return;
                }

                clanLevel = clampedLevel;
                ClanLevelChanged?.Invoke(clanLevel);
            }
        }

        /// <summary>
        /// Gets the current Health.
        /// </summary>
        public float Health => health;

        /// <summary>
        /// Gets the maximum Health.
        /// </summary>
        public float MaxHealth => maxHealth;

        /// <summary>
        /// Gets the current Energy.
        /// </summary>
        public float Energy => energy;

        /// <summary>
        /// Gets the maximum Energy.
        /// </summary>
        public float MaxEnergy => maxEnergy;

        /// <summary>
        /// Sets Health, clamped between zero and its configured maximum.
        /// </summary>
        public void SetHealth(float value)
        {
            ValidateFinite(value, nameof(value));
            float clamped = Mathf.Clamp(value, 0f, maxHealth);
            if (health == clamped)
            {
                return;
            }

            health = clamped;
            HealthChanged?.Invoke(health, maxHealth);
        }

        /// <summary>
        /// Sets Energy, clamped between zero and its configured maximum.
        /// </summary>
        public void SetEnergy(float value)
        {
            ValidateFinite(value, nameof(value));
            float clamped = Mathf.Clamp(value, 0f, maxEnergy);
            if (energy == clamped)
            {
                return;
            }

            energy = clamped;
            EnergyChanged?.Invoke(energy, maxEnergy);
        }

        /// <summary>
        /// Consumes one configured consumable and restores its target stat unless that stat is full.
        /// </summary>
        public bool TryUseConsumable(ItemDefinition definition, PlayerInventory inventory)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (inventory == null)
            {
                throw new ArgumentNullException(nameof(inventory));
            }

            if (definition.Category != ItemCategory.Consumable ||
                definition.RestoreAmount <= 0f ||
                !IsFinite(definition.RestoreAmount))
            {
                return false;
            }

            switch (definition.UseEffect)
            {
                case ItemUseEffect.RestoreHealth when Health < MaxHealth:
                case ItemUseEffect.RestoreEnergy when Energy < MaxEnergy:
                    break;
                default:
                    return false;
            }

            var cost = new Dictionary<string, int>
            {
                { definition.Id, 1 }
            };
            if (!inventory.Spend(cost))
            {
                return false;
            }

            if (definition.UseEffect == ItemUseEffect.RestoreHealth)
            {
                SetHealth(Health + definition.RestoreAmount);
            }
            else
            {
                SetEnergy(Energy + definition.RestoreAmount);
            }

            return true;
        }

        /// <summary>
        /// Configures the maximum Health and clamps the current value to it.
        /// </summary>
        public void SetMaxHealth(float value)
        {
            ValidateMaximum(value, nameof(value));
            if (maxHealth == value)
            {
                return;
            }

            maxHealth = value;
            health = Mathf.Clamp(health, 0f, maxHealth);
            HealthChanged?.Invoke(health, maxHealth);
        }

        /// <summary>
        /// Configures the maximum Energy and clamps the current value to it.
        /// </summary>
        public void SetMaxEnergy(float value)
        {
            ValidateMaximum(value, nameof(value));
            if (maxEnergy == value)
            {
                return;
            }

            maxEnergy = value;
            energy = Mathf.Clamp(energy, 0f, maxEnergy);
            EnergyChanged?.Invoke(energy, maxEnergy);
        }

        /// <summary>
        /// Gets whether the supplied boss ID has been captured.
        /// </summary>
        public bool IsBossCaptured(string bossId)
        {
            if (string.IsNullOrWhiteSpace(bossId) || CapturedBossIds == null)
            {
                return false;
            }

            for (int i = 0; i < CapturedBossIds.Count; i++)
            {
                if (CapturedBossIds[i] == bossId)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Records one captured boss and clears any pending respawn for that boss.
        /// </summary>
        public bool CaptureBoss(string bossId)
        {
            if (string.IsNullOrWhiteSpace(bossId))
            {
                throw new ArgumentException("Boss IDs must not be empty.", nameof(bossId));
            }

            EnsureInitialized();
            bossId = bossId.Trim();
            if (IsBossCaptured(bossId))
            {
                return false;
            }

            CapturedBossIds.Add(bossId);
            ClearBossRespawnInternal(bossId);
            return true;
        }

        /// <summary>
        /// Gets the remaining play-time respawn delay for a boss, or null when none is pending.
        /// </summary>
        public BossRespawnEntry FindBossRespawn(string bossId)
        {
            if (string.IsNullOrWhiteSpace(bossId) || BossRespawns == null)
            {
                return null;
            }

            for (int i = 0; i < BossRespawns.Count; i++)
            {
                BossRespawnEntry entry = BossRespawns[i];
                if (entry != null && entry.BossId == bossId)
                {
                    return entry;
                }
            }

            return null;
        }

        /// <summary>
        /// Sets the remaining play-time respawn delay for an uncaptured boss.
        /// </summary>
        public void SetBossRespawn(string bossId, float remainingSeconds)
        {
            if (string.IsNullOrWhiteSpace(bossId))
            {
                throw new ArgumentException("Boss IDs must not be empty.", nameof(bossId));
            }

            EnsureInitialized();
            bossId = bossId.Trim();
            if (IsBossCaptured(bossId))
            {
                ClearBossRespawnInternal(bossId);
                return;
            }

            float remaining = IsFinite(remainingSeconds) ? Mathf.Max(0f, remainingSeconds) : 0f;
            BossRespawnEntry entry = FindBossRespawn(bossId);
            if (entry == null)
            {
                BossRespawns.Add(new BossRespawnEntry
                {
                    BossId = bossId,
                    RemainingSeconds = remaining
                });
            }
            else
            {
                entry.RemainingSeconds = remaining;
            }
        }

        /// <summary>
        /// Removes a pending respawn entry for the supplied boss ID.
        /// </summary>
        public bool ClearBossRespawn(string bossId)
        {
            if (string.IsNullOrWhiteSpace(bossId) || BossRespawns == null)
            {
                return false;
            }

            return ClearBossRespawnInternal(bossId);
        }

        /// <summary>
        /// Assigns one existing male NPC to the gate when fewer than two guards are assigned.
        /// </summary>
        public bool AssignGateGuard(string stableId)
        {
            EnsureInitialized();
            string trimmedId = stableId?.Trim();
            if (string.IsNullOrEmpty(trimmedId) ||
                GateGuardNpcIds.Count >= 2 ||
                GateGuardNpcIds.Contains(trimmedId) ||
                !HasNpcIdentity(trimmedId))
            {
                return false;
            }

            GateGuardNpcIds.Add(trimmedId);
            return true;
        }

        /// <summary>
        /// Removes a male NPC from the gate guard assignment.
        /// </summary>
        public bool RemoveGateGuard(string stableId)
        {
            EnsureInitialized();
            string trimmedId = stableId?.Trim();
            if (string.IsNullOrEmpty(trimmedId))
            {
                return false;
            }

            return GateGuardNpcIds.Remove(trimmedId);
        }

        /// <summary>
        /// Assigns one captured boss to the gate when no other boss is assigned.
        /// </summary>
        public bool AssignGateBoss(string bossId)
        {
            EnsureInitialized();
            string trimmedId = bossId?.Trim();
            if (string.IsNullOrEmpty(trimmedId) ||
                !string.IsNullOrEmpty(GateBossId) ||
                !IsBossCaptured(trimmedId))
            {
                return false;
            }

            GateBossId = trimmedId;
            return true;
        }

        /// <summary>
        /// Removes the assigned gate boss, if any.
        /// </summary>
        public bool ClearGateBoss()
        {
            EnsureInitialized();
            if (string.IsNullOrEmpty(GateBossId))
            {
                return false;
            }

            GateBossId = string.Empty;
            return true;
        }

        /// <summary>
        /// Gets the selected gather resource for a house, defaulting to Wood.
        /// </summary>
        public string GetHouseGatherItemId(Vector3 housePosition)
        {
            if (NpcHouseGatherPreferences != null)
            {
                for (int i = 0; i < NpcHouseGatherPreferences.Count; i++)
                {
                    NpcHouseGatherPreference preference = NpcHouseGatherPreferences[i];
                    if (preference != null && preference.HousePosition == housePosition)
                    {
                        return NpcHouseGatherResources.Normalize(preference.ItemId);
                    }
                }
            }

            return NpcHouseGatherResources.DefaultItemId;
        }

        /// <summary>
        /// Advances a house gatherer's selected resource to the next option and returns it.
        /// </summary>
        public string CycleHouseGatherItemId(Vector3 housePosition)
        {
            if (NpcHouseGatherPreferences == null)
            {
                NpcHouseGatherPreferences = new List<NpcHouseGatherPreference>();
            }

            string nextItemId = NpcHouseGatherResources.GetNext(GetHouseGatherItemId(housePosition));
            for (int i = 0; i < NpcHouseGatherPreferences.Count; i++)
            {
                NpcHouseGatherPreference preference = NpcHouseGatherPreferences[i];
                if (preference != null && preference.HousePosition == housePosition)
                {
                    preference.ItemId = nextItemId;
                    return nextItemId;
                }
            }

            NpcHouseGatherPreferences.Add(new NpcHouseGatherPreference
            {
                HousePosition = housePosition,
                ItemId = nextItemId
            });
            return nextItemId;
        }

        internal void EnsureInitialized()
        {
            if (Inventory == null)
            {
                Inventory = new List<InventoryStack>();
            }

            if (OwnedHexes == null)
            {
                OwnedHexes = new List<HexCoord>();
            }

            if (NpcHousePositions == null)
            {
                NpcHousePositions = new List<Vector3>();
            }

            if (NpcIdentities == null)
            {
                NpcIdentities = new List<NpcIdentityRecord>();
            }

            if (NpcHouseGatherPreferences == null)
            {
                NpcHouseGatherPreferences = new List<NpcHouseGatherPreference>();
            }

            if (GateGuardNpcIds == null)
            {
                GateGuardNpcIds = new List<string>();
            }

            if (GateBossId == null)
            {
                GateBossId = string.Empty;
            }

            if (OwnedHorses == null)
            {
                OwnedHorses = new List<MonsterData>();
            }

            if (CapturedBossIds == null)
            {
                CapturedBossIds = new List<string>();
            }

            if (BossRespawns == null)
            {
                BossRespawns = new List<BossRespawnEntry>();
            }

            NormalizeBossState();
            NormalizeNpcIdentities();
            NormalizeNpcHouseGatherPreferences();
            NormalizeGateAssignments();

            if (WallDamage == null)
            {
                WallDamage = new List<WallDamageEntry>();
            }

            ClanLevel = Mathf.Clamp(ClanLevel, 1, 3);

            if (!IsValidMaximum(maxHealth))
            {
                maxHealth = 100f;
            }

            if (!IsValidMaximum(maxEnergy))
            {
                maxEnergy = 100f;
            }

            health = IsFinite(health) ? Mathf.Clamp(health, 0f, maxHealth) : maxHealth;
            energy = IsFinite(energy) ? Mathf.Clamp(energy, 0f, maxEnergy) : maxEnergy;
        }

        private bool ClearBossRespawnInternal(string bossId)
        {
            if (BossRespawns == null)
            {
                return false;
            }

            bool removed = false;
            for (int i = BossRespawns.Count - 1; i >= 0; i--)
            {
                BossRespawnEntry entry = BossRespawns[i];
                if (entry != null && entry.BossId == bossId)
                {
                    BossRespawns.RemoveAt(i);
                    removed = true;
                }
            }

            return removed;
        }

        private void NormalizeBossState()
        {
            var seenCaptured = new HashSet<string>(StringComparer.Ordinal);
            var normalizedCaptured = new List<string>(CapturedBossIds.Count);
            for (int i = 0; i < CapturedBossIds.Count; i++)
            {
                string bossId = CapturedBossIds[i]?.Trim();
                if (!string.IsNullOrEmpty(bossId) && seenCaptured.Add(bossId))
                {
                    normalizedCaptured.Add(bossId);
                }
            }

            CapturedBossIds.Clear();
            CapturedBossIds.AddRange(normalizedCaptured);

            var seenRespawns = new HashSet<string>(StringComparer.Ordinal);
            var normalizedRespawns = new List<BossRespawnEntry>(BossRespawns.Count);
            for (int i = 0; i < BossRespawns.Count; i++)
            {
                BossRespawnEntry entry = BossRespawns[i];
                if (entry == null)
                {
                    continue;
                }

                string bossId = entry.BossId?.Trim();
                if (string.IsNullOrEmpty(bossId) ||
                    seenCaptured.Contains(bossId) ||
                    !seenRespawns.Add(bossId))
                {
                    continue;
                }

                normalizedRespawns.Add(new BossRespawnEntry
                {
                    BossId = bossId,
                    RemainingSeconds = IsFinite(entry.RemainingSeconds)
                        ? Mathf.Max(0f, entry.RemainingSeconds)
                        : 0f
                });
            }

            BossRespawns.Clear();
            BossRespawns.AddRange(normalizedRespawns);
        }

        private void NormalizeNpcIdentities()
        {
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenHouses = new HashSet<Vector3>();
            var normalized = new List<NpcIdentityRecord>(NpcIdentities.Count);
            for (int i = 0; i < NpcIdentities.Count; i++)
            {
                NpcIdentityRecord record = NpcIdentities[i];
                string stableId = record?.StableId?.Trim();
                if (string.IsNullOrEmpty(stableId) ||
                    !IsFinite(record.HousePosition) ||
                    !seenIds.Add(stableId) ||
                    !seenHouses.Add(record.HousePosition))
                {
                    continue;
                }

                normalized.Add(new NpcIdentityRecord
                {
                    StableId = stableId,
                    HousePosition = record.HousePosition
                });
            }

            NpcIdentities.Clear();
            NpcIdentities.AddRange(normalized);
        }

        private void NormalizeNpcHouseGatherPreferences()
        {
            var seenHouses = new HashSet<Vector3>();
            int writeIndex = 0;
            for (int i = 0; i < NpcHouseGatherPreferences.Count; i++)
            {
                NpcHouseGatherPreference preference = NpcHouseGatherPreferences[i];
                if (preference == null || !seenHouses.Add(preference.HousePosition))
                {
                    continue;
                }

                preference.ItemId = NpcHouseGatherResources.Normalize(preference.ItemId);
                NpcHouseGatherPreferences[writeIndex] = preference;
                writeIndex++;
            }

            if (writeIndex < NpcHouseGatherPreferences.Count)
            {
                NpcHouseGatherPreferences.RemoveRange(
                    writeIndex,
                    NpcHouseGatherPreferences.Count - writeIndex);
            }
        }

        private void NormalizeGateAssignments()
        {
            var normalizedGuards = new List<string>(2);
            for (int i = 0; i < GateGuardNpcIds.Count && normalizedGuards.Count < 2; i++)
            {
                string stableId = GateGuardNpcIds[i]?.Trim();
                if (string.IsNullOrEmpty(stableId) ||
                    normalizedGuards.Contains(stableId) ||
                    !HasNpcIdentity(stableId))
                {
                    continue;
                }

                normalizedGuards.Add(stableId);
            }

            GateGuardNpcIds.Clear();
            GateGuardNpcIds.AddRange(normalizedGuards);

            string bossId = GateBossId?.Trim() ?? string.Empty;
            GateBossId = !string.IsNullOrEmpty(bossId) && IsBossCaptured(bossId)
                ? bossId
                : string.Empty;
        }

        private bool HasNpcIdentity(string stableId)
        {
            for (int i = 0; i < NpcIdentities.Count; i++)
            {
                if (NpcIdentities[i].StableId == stableId)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static void ValidateFinite(float value, string parameterName)
        {
            if (!IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(parameterName, "Stat values must be finite.");
            }
        }

        private static void ValidateMaximum(float value, string parameterName)
        {
            if (!IsValidMaximum(value))
            {
                throw new ArgumentOutOfRangeException(parameterName, "Stat maximums must be finite and greater than zero.");
            }
        }

        private static bool IsValidMaximum(float value)
        {
            return IsFinite(value) && value > 0f;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
