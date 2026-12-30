using System;
using System.Collections.Generic;
using Civilization.Player;

namespace Civilization.Economy
{
    /// <summary>
    /// Pure all-or-nothing cost validation and stack deduction rules for inventories.
    /// </summary>
    public static class InventoryCostRules
    {
        /// <summary>
        /// Validates every requested cost entry and reports whether all amounts are available.
        /// </summary>
        public static bool ValidateAndCanAfford(
            IReadOnlyDictionary<string, int> cost,
            Action<string> validateItemId,
            Func<string, int> getAmount)
        {
            if (cost == null)
            {
                throw new ArgumentNullException(nameof(cost));
            }

            foreach (KeyValuePair<string, int> entry in cost)
            {
                validateItemId(entry.Key);
                if (entry.Value < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(cost), "Costs cannot be negative.");
                }

                if (getAmount(entry.Key) < entry.Value)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Removes every requested amount from the backing stacks.
        /// Call only after ValidateAndCanAfford returned true.
        /// </summary>
        public static void DeductFromStacks(
            List<InventoryStack> stacks,
            IReadOnlyDictionary<string, int> cost)
        {
            foreach (KeyValuePair<string, int> entry in cost)
            {
                int remaining = entry.Value;
                for (int i = 0; i < stacks.Count && remaining > 0; i++)
                {
                    InventoryStack stack = stacks[i];
                    if (stack.ItemId != entry.Key)
                    {
                        continue;
                    }

                    int spent = Math.Min(stack.Amount, remaining);
                    stack.Amount -= spent;
                    remaining -= spent;
                }
            }
        }
    }
}
