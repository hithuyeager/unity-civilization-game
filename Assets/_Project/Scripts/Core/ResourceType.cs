using System;

namespace Civilization.Core
{
    /// <summary>
    /// Resource kinds tracked by the player and harvestable world nodes.
    /// </summary>
    public enum ResourceType
    {
        Water,
        Wood,
        Coal,
        Gold,
        Berries,
        HealingHerb
    }

    public static class ItemIds
    {
        public const string Water = "water";
        public const string Wood = "wood";
        public const string Coal = "coal";
        public const string Gold = "gold";
        public const string Berries = "berries";
        public const string HealingHerb = "healing_herb";

        /// <summary>
        /// Maps a resource kind to its stable inventory item ID.
        /// </summary>
        public static string ForResource(ResourceType resourceType)
        {
            return resourceType switch
            {
                ResourceType.Water => Water,
                ResourceType.Wood => Wood,
                ResourceType.Coal => Coal,
                ResourceType.Gold => Gold,
                ResourceType.Berries => Berries,
                ResourceType.HealingHerb => HealingHerb,
                _ => throw new ArgumentOutOfRangeException(nameof(resourceType), resourceType, "Unknown resource type.")
            };
        }
    }

    /// <summary>
    /// Defines the resources an NPC house gatherer can select and their HUD names.
    /// </summary>
    public static class NpcHouseGatherResources
    {
        public const string DefaultItemId = ItemIds.Wood;
        private static readonly string[] CycleOrder =
        {
            ItemIds.Wood,
            ItemIds.Water,
            ItemIds.Coal,
            ItemIds.Gold,
            ItemIds.Berries,
            ItemIds.HealingHerb
        };

        public static bool IsValid(string itemId)
        {
            for (int i = 0; i < CycleOrder.Length; i++)
            {
                if (string.Equals(CycleOrder[i], itemId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public static string Normalize(string itemId)
        {
            return IsValid(itemId) ? itemId : DefaultItemId;
        }

        public static string GetNext(string itemId)
        {
            string normalized = Normalize(itemId);
            for (int i = 0; i < CycleOrder.Length; i++)
            {
                if (CycleOrder[i] == normalized)
                {
                    return CycleOrder[(i + 1) % CycleOrder.Length];
                }
            }

            return DefaultItemId;
        }

        public static string GetDisplayName(string itemId)
        {
            return Normalize(itemId) switch
            {
                ItemIds.Water => "Water",
                ItemIds.Coal => "Coal",
                ItemIds.Gold => "Gold",
                ItemIds.Berries => "Berries",
                ItemIds.HealingHerb => "Healing Herb",
                _ => "Wood"
            };
        }
    }
}
