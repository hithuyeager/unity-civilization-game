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
        Gold
    }

    public static class ItemIds
    {
        public const string Water = "water";
        public const string Wood = "wood";
        public const string Coal = "coal";
        public const string Gold = "gold";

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
                _ => throw new ArgumentOutOfRangeException(nameof(resourceType), resourceType, "Unknown resource type.")
            };
        }
    }
}
