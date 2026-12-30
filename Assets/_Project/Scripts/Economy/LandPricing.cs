using System.Collections.Generic;

namespace Civilization.Economy
{
    /// <summary>
    /// Inspector-supplied land purchase and wall repair prices.
    /// </summary>
    public readonly struct LandPricing
    {
        public LandPricing(
            int goldCost,
            int woodCost,
            bool freeBuyForTesting,
            int repairWoodCost)
        {
            GoldCost = goldCost;
            WoodCost = woodCost;
            FreeBuyForTesting = freeBuyForTesting;
            RepairWoodCost = repairWoodCost;
        }

        public int GoldCost { get; }
        public int WoodCost { get; }
        public bool FreeBuyForTesting { get; }
        public int RepairWoodCost { get; }

        /// <summary>
        /// Creates the purchase cost dictionary when both configured costs are non-negative.
        /// </summary>
        public bool TryCreatePurchaseCost(out Dictionary<string, int> cost)
        {
            if (!ResourceCosts.AreNonNegative(GoldCost, WoodCost))
            {
                cost = null;
                return false;
            }

            cost = ResourceCosts.ForLandPurchase(GoldCost, WoodCost);
            return true;
        }

        /// <summary>
        /// Creates the all-or-nothing Wood cost for repairing one wall or gate segment.
        /// </summary>
        public Dictionary<string, int> CreateRepairCost()
        {
            return ResourceCosts.ForWood(RepairWoodCost);
        }
    }
}
