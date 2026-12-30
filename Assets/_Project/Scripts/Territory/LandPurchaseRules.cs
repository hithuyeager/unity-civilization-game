using System;
using System.Collections.Generic;

namespace Civilization.World
{
    /// <summary>
    /// Pure land ownership, gate selection, and exterior-region rules.
    /// </summary>
    public static class LandPurchaseRules
    {
        /// <summary>
        /// Returns whether any axial neighbor of the supplied hex is owned.
        /// </summary>
        public static bool IsAdjacentToOwnedHex(
            HexCoord coord,
            IReadOnlyList<HexCoord> neighborDirections,
            Func<HexCoord, bool> isOwned)
        {
            if (neighborDirections == null || isOwned == null)
            {
                return false;
            }

            for (int i = 0; i < neighborDirections.Count; i++)
            {
                HexCoord direction = neighborDirections[i];
                HexCoord neighbor = new HexCoord(coord.q + direction.q, coord.r + direction.r);
                if (isOwned(neighbor))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Resolves the owned inner hex and unowned outer hex sharing a gate edge.
        /// </summary>
        public static bool TryGetGateHexes(
            WallEdgeKey gateKey,
            IReadOnlyList<HexCoord> neighborDirections,
            Func<HexCoord, bool> isOwned,
            out HexCoord inner,
            out HexCoord outer)
        {
            inner = default;
            outer = default;
            if (neighborDirections == null ||
                isOwned == null ||
                gateKey.EdgeIndex < 0 ||
                gateKey.EdgeIndex >= neighborDirections.Count)
            {
                return false;
            }

            HexCoord direction = neighborDirections[gateKey.EdgeIndex];
            inner = gateKey.Hex;
            outer = new HexCoord(inner.q + direction.q, inner.r + direction.r);
            if (!isOwned(inner) || isOwned(outer))
            {
                inner = default;
                outer = default;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Selects the gate edge using saved preference, current runtime preference, then exposed-order fallback.
        /// In-grid facing edges take priority over map-boundary edges when any exist.
        /// </summary>
        public static bool SelectGateKey(
            bool savedHasGate,
            WallEdgeKey savedGateKey,
            bool currentHasGate,
            WallEdgeKey currentGateKey,
            IReadOnlyList<WallEdgeKey> exposedKeys,
            HashSet<WallEdgeKey> gateCandidates,
            HashSet<WallEdgeKey> inGridGateCandidates,
            out WallEdgeKey gateKey)
        {
            HashSet<WallEdgeKey> allowedGateKeys = inGridGateCandidates != null && inGridGateCandidates.Count > 0
                ? inGridGateCandidates
                : gateCandidates;
            if (allowedGateKeys == null)
            {
                gateKey = default;
                return false;
            }

            if (savedHasGate && allowedGateKeys.Contains(savedGateKey))
            {
                gateKey = savedGateKey;
                return true;
            }

            if (currentHasGate && allowedGateKeys.Contains(currentGateKey))
            {
                gateKey = currentGateKey;
                return true;
            }

            if (exposedKeys != null)
            {
                for (int i = 0; i < exposedKeys.Count; i++)
                {
                    if (allowedGateKeys.Contains(exposedKeys[i]))
                    {
                        gateKey = exposedKeys[i];
                        return true;
                    }
                }
            }

            gateKey = default;
            return false;
        }

        /// <summary>
        /// Flood-fills unowned hexes connected to the map exterior without crossing owned land.
        /// </summary>
        public static HashSet<HexCoord> FindOutsideHexes(
            IReadOnlyDictionary<HexCoord, HexTileData> tiles,
            IReadOnlyList<HexCoord> neighborDirections)
        {
            var outside = new HashSet<HexCoord>();
            if (tiles == null || neighborDirections == null)
            {
                return outside;
            }

            var queue = new Queue<HexCoord>();
            foreach (KeyValuePair<HexCoord, HexTileData> entry in tiles)
            {
                if (entry.Value.IsOwned)
                {
                    continue;
                }

                for (int i = 0; i < neighborDirections.Count; i++)
                {
                    HexCoord direction = neighborDirections[i];
                    var neighbor = new HexCoord(entry.Key.q + direction.q, entry.Key.r + direction.r);
                    if (!tiles.ContainsKey(neighbor))
                    {
                        if (outside.Add(entry.Key))
                        {
                            queue.Enqueue(entry.Key);
                        }
                        break;
                    }
                }
            }

            while (queue.Count > 0)
            {
                HexCoord current = queue.Dequeue();
                for (int i = 0; i < neighborDirections.Count; i++)
                {
                    HexCoord direction = neighborDirections[i];
                    var neighbor = new HexCoord(current.q + direction.q, current.r + direction.r);
                    if (!tiles.TryGetValue(neighbor, out HexTileData tile) ||
                        tile.IsOwned ||
                        !outside.Add(neighbor))
                    {
                        continue;
                    }

                    queue.Enqueue(neighbor);
                }
            }

            return outside;
        }
    }
}
