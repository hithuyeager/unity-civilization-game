using System;
using System.Collections.Generic;
using Civilization.Core;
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
    public struct WallDamageEntry
    {
        public HexCoord Hex;
        public int EdgeIndex;
        public float Hp;
    }

    [Serializable]
    public struct RaidDogState
    {
        public Vector3 Position;
        public float Hp;
        public float MaxHp;
        public float LeaveSecondsRemaining;
    }

    [Serializable]
    public sealed class GameState : PlayerState
    {
        public List<InventoryStack> Inventory = new();
        public List<HexCoord> OwnedHexes = new();
        public List<Vector3> NpcHousePositions = new();
        public Vector3 HomePosition;
        public bool HasHome;
        public bool DragonDefeated;
        public int ClanLevel = 1;

        public List<WallDamageEntry> WallDamage = new();
        public bool HasGate;
        public HexCoord GateHex;
        public int GateEdgeIndex;

        /// <summary>
        /// Play-time seconds until the next scheduled Dog raid; -1 means no timer yet (old save or no Home).
        /// </summary>
        public float RaidSecondsUntilNext = -1f;
        public bool RaidActive;
        public List<RaidDogState> RaidDogs = new();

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

            if (WallDamage == null)
            {
                WallDamage = new List<WallDamageEntry>();
            }

            if (RaidDogs == null)
            {
                RaidDogs = new List<RaidDogState>();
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
