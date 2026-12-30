using System.Collections.Generic;
using Civilization.Core;

namespace Civilization.Economy
{
    /// <summary>
    /// Pure builders for item-keyed resource costs.
    /// </summary>
    public static class ResourceCosts
    {
        /// <summary>
        /// Creates a single-entry cost for any item ID.
        /// </summary>
        public static Dictionary<string, int> ForItem(string itemId, int amount)
        {
            return new Dictionary<string, int>(1)
            {
                { itemId, amount }
            };
        }

        /// <summary>
        /// Creates a Wood-only cost.
        /// </summary>
        public static Dictionary<string, int> ForWood(int amount)
        {
            return ForItem(ItemIds.Wood, amount);
        }

        /// <summary>
        /// Creates a land purchase cost, omitting any resource whose configured cost is zero.
        /// </summary>
        public static Dictionary<string, int> ForLandPurchase(int goldCost, int woodCost)
        {
            var cost = new Dictionary<string, int>(2);
            if (goldCost > 0)
            {
                cost.Add(ItemIds.Gold, goldCost);
            }

            if (woodCost > 0)
            {
                cost.Add(ItemIds.Wood, woodCost);
            }

            return cost;
        }

        /// <summary>
        /// Returns whether a pair of land costs is valid and can be converted into a resource cost.
        /// </summary>
        public static bool AreNonNegative(int goldCost, int woodCost)
        {
            return goldCost >= 0 && woodCost >= 0;
        }
    }
}
