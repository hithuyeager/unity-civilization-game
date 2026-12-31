using System;
using System.Collections.Generic;
using Civilization.World;

namespace Civilization.Net
{
    /// <summary>
    /// Pure server-side land rules shared by house placement and hex purchases.
    /// </summary>
    public static class NetLandRules
    {
        public const int MaxHexesPerPlayer = 40;
        public const int HouseReserveRadius = 5;
        public const int MinHouseSpacing = 12;
        public const int MinHouseEdgeDistance = 5;

        /// <summary>
        /// Returns whether a hex lies inside a house's reserved radius.
        /// </summary>
        public static bool IsInsideReserve(HexCoord coord, HexCoord houseCenter)
        {
            return coord.DistanceTo(houseCenter) <= HouseReserveRadius;
        }

        /// <summary>
        /// Returns the shortest path in hexes from a tile to a tile touching the map edge.
        /// Returns -1 when the supplied coordinate is not part of the grid.
        /// </summary>
        public static int GetDistanceToMapEdge(
            HexCoord coord,
            Func<HexCoord, bool> tileExists,
            IReadOnlyList<HexCoord> neighborDirections)
        {
            if (tileExists == null || neighborDirections == null || !tileExists(coord))
            {
                return -1;
            }

            var visited = new HashSet<HexCoord> { coord };
            var frontier = new Queue<KeyValuePair<HexCoord, int>>();
            frontier.Enqueue(new KeyValuePair<HexCoord, int>(coord, 0));
            while (frontier.Count > 0)
            {
                KeyValuePair<HexCoord, int> current = frontier.Dequeue();
                for (int i = 0; i < neighborDirections.Count; i++)
                {
                    HexCoord direction = neighborDirections[i];
                    var neighbor = new HexCoord(current.Key.q + direction.q, current.Key.r + direction.r);
                    if (!tileExists(neighbor))
                    {
                        return current.Value;
                    }

                    if (visited.Add(neighbor))
                    {
                        frontier.Enqueue(new KeyValuePair<HexCoord, int>(neighbor, current.Value + 1));
                    }
                }
            }

            return -1;
        }

        /// <summary>
        /// Validates a house placement against edge clearance, house spacing, one-house-per-owner,
        /// and the per-player land cap.
        /// </summary>
        public static bool TryValidateHousePlacement(
            HexCoord coord,
            ulong ownerId,
            int ownerOwnedHexCount,
            Func<HexCoord, bool> tileExists,
            IReadOnlyList<HexCoord> neighborDirections,
            IReadOnlyDictionary<ulong, HexCoord> houseCenters,
            out string rejection)
        {
            rejection = null;
            if (tileExists == null || neighborDirections == null)
            {
                rejection = "the hex grid is not available on the server.";
                return false;
            }

            if (!tileExists(coord))
            {
                rejection = $"the house hex {coord} is outside the playable grid.";
                return false;
            }

            if (houseCenters != null && houseCenters.TryGetValue(ownerId, out HexCoord existingHouse))
            {
                if (existingHouse.Equals(coord))
                {
                    return true;
                }

                rejection = "you already have a house reserve zone.";
                return false;
            }

            if (ownerOwnedHexCount >= MaxHexesPerPlayer)
            {
                rejection = $"you already own the maximum of {MaxHexesPerPlayer} hexes.";
                return false;
            }

            int edgeDistance = GetDistanceToMapEdge(coord, tileExists, neighborDirections);
            if (edgeDistance < MinHouseEdgeDistance)
            {
                rejection =
                    $"houses must be at least {MinHouseEdgeDistance} hexes from the map edge " +
                    $"(hex {coord} is {edgeDistance} away).";
                return false;
            }

            if (houseCenters != null)
            {
                foreach (KeyValuePair<ulong, HexCoord> entry in houseCenters)
                {
                    if (entry.Key == ownerId)
                    {
                        continue;
                    }

                    int distance = coord.DistanceTo(entry.Value);
                    if (distance < MinHouseSpacing)
                    {
                        rejection =
                            $"houses must be at least {MinHouseSpacing} hexes apart; " +
                            $"player {entry.Key}'s house is {distance} hexes away.";
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Validates a hex purchase: unowned, below the cap, inside the buyer's own reserve zone,
        /// outside every other reserve zone, and adjacent to the buyer's own land.
        /// </summary>
        public static bool TryValidatePurchase(
            HexCoord coord,
            ulong buyerId,
            int buyerOwnedHexCount,
            Func<HexCoord, bool> tileExists,
            Func<HexCoord, ulong?> getOwner,
            Func<HexCoord, bool> isOwnedByBuyer,
            IReadOnlyList<HexCoord> neighborDirections,
            IReadOnlyDictionary<ulong, HexCoord> houseCenters,
            out string rejection)
        {
            rejection = null;
            if (tileExists == null || getOwner == null || isOwnedByBuyer == null || neighborDirections == null)
            {
                rejection = "the hex grid is not available on the server.";
                return false;
            }

            if (!tileExists(coord))
            {
                rejection = $"hex {coord} is outside the playable grid.";
                return false;
            }

            ulong? existingOwner = getOwner(coord);
            if (existingOwner.HasValue)
            {
                rejection = existingOwner.Value == buyerId
                    ? $"you already own hex {coord}."
                    : $"hex {coord} is already owned by player {existingOwner.Value}.";
                return false;
            }

            if (buyerOwnedHexCount >= MaxHexesPerPlayer)
            {
                rejection = $"you already own the maximum of {MaxHexesPerPlayer} hexes.";
                return false;
            }

            if (houseCenters == null || !houseCenters.TryGetValue(buyerId, out HexCoord buyerHouse))
            {
                rejection = "you do not have a house reserve zone yet; place a house first.";
                return false;
            }

            if (houseCenters != null)
            {
                foreach (KeyValuePair<ulong, HexCoord> entry in houseCenters)
                {
                    if (entry.Key != buyerId && IsInsideReserve(coord, entry.Value))
                    {
                        rejection = $"hex {coord} is in player {entry.Key}'s reserved house zone.";
                        return false;
                    }
                }
            }

            if (!IsInsideReserve(coord, buyerHouse))
            {
                rejection =
                    $"hex {coord} is outside your reserved house zone " +
                    $"(radius {HouseReserveRadius} around your house).";
                return false;
            }

            if (!IsAdjacentToOwnedHex(coord, neighborDirections, isOwnedByBuyer))
            {
                rejection = $"hex {coord} is not adjacent to your own land.";
                return false;
            }

            return true;
        }

        private static bool IsAdjacentToOwnedHex(
            HexCoord coord,
            IReadOnlyList<HexCoord> neighborDirections,
            Func<HexCoord, bool> isOwned)
        {
            for (int i = 0; i < neighborDirections.Count; i++)
            {
                HexCoord direction = neighborDirections[i];
                var neighbor = new HexCoord(coord.q + direction.q, coord.r + direction.r);
                if (isOwned(neighbor))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
