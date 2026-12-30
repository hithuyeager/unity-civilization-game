namespace Civilization.Economy
{
    /// <summary>
    /// Inspector-supplied building and clan upgrade prices.
    /// </summary>
    public readonly struct BuildPricing
    {
        public const int HomeWoodCost = 10;

        public BuildPricing(
            int npcHouseWoodCost,
            int stableWoodCost,
            int level2OwnedHexes,
            int level2WoodCost,
            int level3OwnedHexes,
            int level3WoodCost)
        {
            NpcHouseWoodCost = npcHouseWoodCost;
            StableWoodCost = stableWoodCost;
            Level2OwnedHexes = level2OwnedHexes;
            Level2WoodCost = level2WoodCost;
            Level3OwnedHexes = level3OwnedHexes;
            Level3WoodCost = level3WoodCost;
        }

        public int NpcHouseWoodCost { get; }
        public int StableWoodCost { get; }
        public int Level2OwnedHexes { get; }
        public int Level2WoodCost { get; }
        public int Level3OwnedHexes { get; }
        public int Level3WoodCost { get; }

        /// <summary>
        /// Gets the owned-hex and Wood requirements for the next clan level.
        /// Level 1 upgrades use the level 2 requirements; every other upgrade uses level 3.
        /// </summary>
        public void GetClanUpgradeRequirement(
            int currentClanLevel,
            out int requiredHexes,
            out int requiredWood)
        {
            if (currentClanLevel == 1)
            {
                requiredHexes = Level2OwnedHexes;
                requiredWood = Level2WoodCost;
            }
            else
            {
                requiredHexes = Level3OwnedHexes;
                requiredWood = Level3WoodCost;
            }
        }

        /// <summary>
        /// Returns whether the clan can upgrade from its current level with the supplied owned hex count.
        /// </summary>
        public bool CanUpgradeClanByLand(
            int currentClanLevel,
            int ownedHexCount,
            out int requiredHexes,
            out int requiredWood)
        {
            GetClanUpgradeRequirement(currentClanLevel, out requiredHexes, out requiredWood);
            return currentClanLevel < 3 && ownedHexCount >= requiredHexes;
        }
    }
}
