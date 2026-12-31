using System.Collections.Generic;
using Civilization.World;

namespace Civilization.Net
{
    /// <summary>
    /// Per-owner perimeter and gate-selection rules derived from the single-player land rules.
    /// </summary>
    public static class NetLandWallRules
    {
        public const float GateWidth = 3f;

        /// <summary>
        /// Builds exposed perimeter edges for one owner and the subset of edges that may hold a gate.
        /// A gate edge must face an in-grid unowned hex connected to the map exterior.
        /// </summary>
        public static void BuildOwnerPerimeter(
            IReadOnlyDictionary<HexCoord, HexTileData> tiles,
            IReadOnlyList<HexCoord> neighborDirections,
            ulong ownerId,
            HashSet<HexCoord> outsideHexes,
            List<WallEdgeKey> exposedKeys,
            HashSet<WallEdgeKey> validGateKeys)
        {
            if (exposedKeys == null || validGateKeys == null)
            {
                return;
            }

            exposedKeys.Clear();
            validGateKeys.Clear();
            if (tiles == null || neighborDirections == null || outsideHexes == null)
            {
                return;
            }

            foreach (KeyValuePair<HexCoord, HexTileData> entry in tiles)
            {
                HexTileData tile = entry.Value;
                if (tile == null || !tile.IsOwned || tile.OwnerId != ownerId)
                {
                    continue;
                }

                HexCoord coord = entry.Key;
                for (int edgeIndex = 0; edgeIndex < neighborDirections.Count; edgeIndex++)
                {
                    HexCoord direction = neighborDirections[edgeIndex];
                    HexCoord neighbor = new HexCoord(coord.q + direction.q, coord.r + direction.r);
                    bool neighborExists =
                        tiles.TryGetValue(neighbor, out HexTileData neighborTile) && neighborTile != null;
                    if (neighborExists && neighborTile.IsOwned && neighborTile.OwnerId == ownerId)
                    {
                        continue;
                    }

                    var key = new WallEdgeKey(coord, edgeIndex);
                    exposedKeys.Add(key);

                    if (neighborExists &&
                        !neighborTile.IsOwned &&
                        outsideHexes.Contains(neighbor))
                    {
                        validGateKeys.Add(key);
                    }
                }
            }
        }

        /// <summary>
        /// Keeps the current gate while it remains valid; otherwise selects the first valid exposed edge.
        /// </summary>
        public static bool SelectGateKey(
            bool hasCurrentGate,
            WallEdgeKey currentGateKey,
            IReadOnlyList<WallEdgeKey> exposedKeys,
            HashSet<WallEdgeKey> validGateKeys,
            out WallEdgeKey gateKey)
        {
            return LandPurchaseRules.SelectGateKey(
                false,
                default,
                hasCurrentGate,
                currentGateKey,
                exposedKeys,
                validGateKeys,
                validGateKeys,
                out gateKey);
        }
    }
}
