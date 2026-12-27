using System;

namespace Civilization.World
{
    public enum BiomeType
    {
        Grassland,
        Forest,
        RiverLake,
        Mountain
    }

    /// <summary>
    /// Pure simulation data for one hex tile (decoupled from visuals for future multiplayer).
    /// </summary>
    [Serializable]
    public class HexTileData
    {
        public HexCoord Coord;
        public BiomeType Biome;
        public ulong OwnerId;
        public bool IsOwned;
        public bool HasRareDragonSite;

        public HexTileData(HexCoord coord, BiomeType biome, bool isOwned = false, ulong ownerId = 0)
        {
            Coord = coord;
            Biome = biome;
            IsOwned = isOwned;
            OwnerId = ownerId;
        }
    }
}
