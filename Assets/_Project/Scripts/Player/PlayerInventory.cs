using System;
using System.Collections.Generic;
using System.Text;
using Civilization.Core;

namespace Civilization.Player
{
    /// <summary>
    /// Runtime inventory amounts keyed by stable item IDs.
    /// </summary>
    public sealed class PlayerInventory
    {
        private readonly List<InventoryStack> _stacks;
        private readonly Dictionary<string, ItemInfo> _definitions = new();
        private readonly List<ItemInfo> _orderedDefinitions = new();

        /// <summary>
        /// Creates an inventory backed by the supplied serializable state and item definitions.
        /// </summary>
        public PlayerInventory(List<InventoryStack> stacks, IReadOnlyList<ItemDefinition> definitions)
        {
            _stacks = stacks ?? throw new ArgumentNullException(nameof(stacks));
            if (definitions == null)
            {
                throw new ArgumentNullException(nameof(definitions));
            }

            for (int i = 0; i < definitions.Count; i++)
            {
                ItemDefinition definition = definitions[i];
                if (definition == null ||
                    string.IsNullOrWhiteSpace(definition.Id) ||
                    string.IsNullOrWhiteSpace(definition.DisplayName) ||
                    definition.StackLimit < 1)
                {
                    throw new ArgumentException("Every item definition must have an ID, display name, and positive stack limit.", nameof(definitions));
                }

                var itemInfo = new ItemInfo(definition.Id, definition.DisplayName, definition.StackLimit);
                if (_definitions.ContainsKey(itemInfo.ItemId))
                {
                    throw new ArgumentException($"Duplicate item ID '{itemInfo.ItemId}'.", nameof(definitions));
                }

                _definitions.Add(itemInfo.ItemId, itemInfo);
                _orderedDefinitions.Add(itemInfo);
            }

            foreach (InventoryStack stack in _stacks)
            {
                if (stack == null ||
                    !_definitions.TryGetValue(stack.ItemId, out ItemInfo itemInfo) ||
                    stack.Amount < 0 ||
                    stack.Amount > itemInfo.StackLimit)
                {
                    throw new ArgumentException("The saved inventory contains an invalid item stack.", nameof(stacks));
                }
            }
        }

        /// <summary>
        /// Returns the current amount of an item.
        /// </summary>
        public int GetAmount(string itemId)
        {
            ValidateItemId(itemId);

            int amount = 0;
            foreach (InventoryStack stack in _stacks)
            {
                if (stack.ItemId == itemId)
                {
                    amount = checked(amount + stack.Amount);
                }
            }

            return amount;
        }

        /// <summary>
        /// Returns the remaining capacity for an item.
        /// </summary>
        public int GetAvailableCapacity(string itemId)
        {
            ItemInfo itemInfo = ValidateItemId(itemId);
            return itemInfo.StackLimit - GetAmount(itemId);
        }

        /// <summary>
        /// Adds the complete amount if it fits within the item's stack limit.
        /// </summary>
        public bool TryAdd(string itemId, int amount)
        {
            ValidateItemId(itemId);
            if (amount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(amount), "Amount cannot be negative.");
            }

            if (amount == 0)
            {
                return true;
            }

            if (amount > GetAvailableCapacity(itemId))
            {
                return false;
            }

            InventoryStack stack = FindStack(itemId);
            if (stack == null)
            {
                _stacks.Add(new InventoryStack { ItemId = itemId, Amount = amount });
            }
            else
            {
                stack.Amount += amount;
            }

            return true;
        }

        /// <summary>
        /// Spends all requested item amounts, or changes nothing if any amount is unavailable.
        /// </summary>
        public bool Spend(IReadOnlyDictionary<string, int> cost)
        {
            if (cost == null)
            {
                throw new ArgumentNullException(nameof(cost));
            }

            foreach (KeyValuePair<string, int> entry in cost)
            {
                ValidateItemId(entry.Key);
                if (entry.Value < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(cost), "Costs cannot be negative.");
                }

                if (GetAmount(entry.Key) < entry.Value)
                {
                    return false;
                }
            }

            foreach (KeyValuePair<string, int> entry in cost)
            {
                int remaining = entry.Value;
                for (int i = 0; i < _stacks.Count && remaining > 0; i++)
                {
                    InventoryStack stack = _stacks[i];
                    if (stack.ItemId != entry.Key)
                    {
                        continue;
                    }

                    int spent = Math.Min(stack.Amount, remaining);
                    stack.Amount -= spent;
                    remaining -= spent;
                }
            }

            return true;
        }

        /// <summary>
        /// Formats all known item amounts for the existing inventory Console log.
        /// </summary>
        public override string ToString()
        {
            var output = new StringBuilder();
            for (int i = 0; i < _orderedDefinitions.Count; i++)
            {
                if (i > 0)
                {
                    output.Append(", ");
                }

                ItemInfo itemInfo = _orderedDefinitions[i];
                output.Append(itemInfo.DisplayName)
                    .Append('=')
                    .Append(GetAmount(itemInfo.ItemId));
            }

            return output.ToString();
        }

        private ItemInfo ValidateItemId(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId) || !_definitions.TryGetValue(itemId, out ItemInfo itemInfo))
            {
                throw new ArgumentException($"Unknown item ID '{itemId}'.", nameof(itemId));
            }

            return itemInfo;
        }

        private InventoryStack FindStack(string itemId)
        {
            foreach (InventoryStack stack in _stacks)
            {
                if (stack.ItemId == itemId)
                {
                    return stack;
                }
            }

            return null;
        }

        private sealed class ItemInfo
        {
            public ItemInfo(string itemId, string displayName, int stackLimit)
            {
                ItemId = itemId;
                DisplayName = displayName;
                StackLimit = stackLimit;
            }

            public string ItemId { get; }
            public string DisplayName { get; }
            public int StackLimit { get; }
        }
    }
}
