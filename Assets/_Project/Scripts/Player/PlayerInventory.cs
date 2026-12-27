using System;
using System.Collections.Generic;
using Civilization.Core;
using UnityEngine;

namespace Civilization.Player
{
    /// <summary>
    /// Runtime resource amounts held by the player.
    /// </summary>
    public sealed class PlayerInventory
    {
        private readonly Dictionary<ResourceType, int> _amounts = new()
        {
            { ResourceType.Water, 0 },
            { ResourceType.Wood, 0 },
            { ResourceType.Coal, 0 },
            { ResourceType.Gold, 0 }
        };

        /// <summary>
        /// Adds a non-negative amount of a resource to the inventory.
        /// </summary>
        public void Add(ResourceType resourceType, int amount)
        {
            ValidateResourceType(resourceType);
            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Amount cannot be negative.");
            }

            _amounts[resourceType] = checked(_amounts[resourceType] + amount);
        }

        /// <summary>
        /// Consumes an amount of a resource if the inventory contains enough.
        /// </summary>
        public bool TryConsume(ResourceType resourceType, int amount)
        {
            ValidateResourceType(resourceType);
            if (amount <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be greater than zero.");
            }

            int currentAmount = _amounts[resourceType];
            if (currentAmount < amount)
            {
                return false;
            }

            _amounts[resourceType] = currentAmount - amount;
            return true;
        }

        /// <summary>
        /// Returns the current amount of a resource.
        /// </summary>
        public int GetAmount(ResourceType resourceType)
        {
            ValidateResourceType(resourceType);
            return _amounts[resourceType];
        }

        /// <summary>
        /// Writes the current amounts of all resources to the Console.
        /// </summary>
        public void LogInventory()
        {
            Debug.Log(
                $"Inventory: Water={_amounts[ResourceType.Water]}, " +
                $"Wood={_amounts[ResourceType.Wood]}, " +
                $"Coal={_amounts[ResourceType.Coal]}, " +
                $"Gold={_amounts[ResourceType.Gold]}");
        }

        private void ValidateResourceType(ResourceType resourceType)
        {
            if (!_amounts.ContainsKey(resourceType))
            {
                throw new ArgumentOutOfRangeException(nameof(resourceType), resourceType, "Unknown resource type.");
            }
        }
    }
}
