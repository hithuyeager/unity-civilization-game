using System.Collections.Generic;
using Civilization.Building;
using Civilization.Core;
using Civilization.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Civilization.World
{
    /// <summary>
    /// Purchases unowned hexes with player resources.
    /// </summary>
    public sealed class LandPurchaseManager : MonoBehaviour
    {
        private static readonly HexCoord[] HexNeighborDirections =
        {
            new HexCoord(1, 0),
            new HexCoord(0, 1),
            new HexCoord(-1, 1),
            new HexCoord(-1, 0),
            new HexCoord(0, -1),
            new HexCoord(1, -1)
        };

        [SerializeField] private HexGridManager gridManager;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private PlayerGatherer playerGatherer;
        [SerializeField, Min(0)] private int goldCost = 10;
        [SerializeField, Min(0)] private int woodCost = 10;
        [SerializeField] private bool freeBuyForTesting = true;

        private readonly Dictionary<string, GameObject> _wallSegmentsByEdge = new();

        private void OnValidate()
        {
            if (playerGatherer == null)
            {
                playerGatherer = GetComponent<PlayerGatherer>();
            }

            if (playerTransform == null && playerGatherer != null)
            {
                playerTransform = playerGatherer.transform;
            }
        }

        private void Awake()
        {
            if (playerGatherer == null)
            {
                playerGatherer = GetComponent<PlayerGatherer>();
            }

            if (playerTransform == null && playerGatherer != null)
            {
                playerTransform = playerGatherer.transform;
            }

            if (gridManager == null)
            {
                Debug.LogError("LandPurchaseManager requires a HexGridManager reference.", this);
            }

            if (playerGatherer == null)
            {
                Debug.LogError("LandPurchaseManager requires a PlayerGatherer reference.", this);
            }

            if (playerTransform == null)
            {
                Debug.LogError("LandPurchaseManager requires a player Transform reference.", this);
            }
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.lKey.wasPressedThisFrame)
            {
                return;
            }

            if (gridManager == null || playerGatherer == null || playerTransform == null)
            {
                return;
            }

            HexCoord currentCoord = gridManager.WorldToHex(playerTransform.position);
            BuyHex(currentCoord, 1UL);
        }

        /// <summary>
        /// Purchases an unowned hex for the specified owner.
        /// </summary>
        /// <returns>True if the hex was purchased; otherwise, false.</returns>
        public bool BuyHex(HexCoord coord, ulong ownerId)
        {
            if (gridManager == null || playerGatherer == null)
            {
                Debug.LogError("Cannot purchase a hex until the grid and player inventory are assigned.", this);
                return false;
            }

            if (!gridManager.Tiles.TryGetValue(coord, out HexTileData tile))
            {
                Debug.LogWarning($"Cannot purchase hex {coord}: it does not exist.", this);
                return false;
            }

            if (tile.IsOwned)
            {
                Debug.LogWarning($"Cannot purchase hex {coord}: it is already owned.", this);
                return false;
            }

            PlayerInventory inventory = playerGatherer.Inventory;
            if (!freeBuyForTesting)
            {
                if (goldCost < 0 || woodCost < 0)
                {
                    Debug.LogError("Hex purchase costs cannot be negative.", this);
                    return false;
                }

                if (inventory.GetAmount(ResourceType.Gold) < goldCost ||
                    inventory.GetAmount(ResourceType.Wood) < woodCost)
                {
                    Debug.LogWarning(
                        $"Cannot purchase hex {coord}: requires {goldCost} Gold and {woodCost} Wood.",
                        this);
                    return false;
                }

                if (goldCost > 0 && !inventory.TryConsume(ResourceType.Gold, goldCost))
                {
                    Debug.LogError("Failed to consume Gold after confirming the purchase was affordable.", this);
                    return false;
                }

                if (woodCost > 0 && !inventory.TryConsume(ResourceType.Wood, woodCost))
                {
                    Debug.LogError("Failed to consume Wood after confirming the purchase was affordable.", this);
                    return false;
                }

                inventory.LogInventory();
            }

            tile.IsOwned = true;
            tile.OwnerId = ownerId;
            if (!TryBuildWallsForOwnedHex(coord))
            {
                Debug.LogError($"Failed to build perimeter walls for purchased hex {coord}.", this);
            }

            Debug.Log(
                $"Purchased hex {coord} for owner {ownerId}. Total owned hexes: {CountOwnedHexes()}.",
                this);
            return true;
        }

        /// <summary>
        /// Finds the hex at a world position and reports whether it is owned.
        /// </summary>
        public bool TryGetOwnedHexAt(Vector3 worldPosition, out HexCoord coord)
        {
            if (gridManager == null)
            {
                Debug.LogError("Cannot check land ownership without a HexGridManager reference.", this);
                coord = default;
                return false;
            }

            coord = gridManager.WorldToHex(worldPosition);
            return IsHexOwned(coord);
        }

        /// <summary>
        /// Builds exposed-edge walls for an already-owned hex.
        /// </summary>
        public bool TryBuildWallsForOwnedHex(HexCoord coord)
        {
            if (!IsHexOwned(coord))
            {
                return false;
            }

            BuildWallSegmentsForHex(coord);
            return true;
        }

        private bool IsHexOwned(HexCoord coord)
        {
            return gridManager != null &&
                   gridManager.Tiles.TryGetValue(coord, out HexTileData tile) &&
                   tile.IsOwned;
        }

        private void BuildWallSegmentsForHex(HexCoord coord)
        {
            Vector3 center = gridManager.HexToWorld(coord);
            float radius = gridManager.HexRadius;

            for (int edgeIndex = 0; edgeIndex < HexNeighborDirections.Length; edgeIndex++)
            {
                HexCoord neighborDirection = HexNeighborDirections[edgeIndex];
                HexCoord neighborCoord = new HexCoord(
                    coord.q + neighborDirection.q,
                    coord.r + neighborDirection.r);
                string edgeKey = GetEdgeKey(coord, neighborCoord);
                bool neighborIsOwned =
                    gridManager.Tiles.TryGetValue(neighborCoord, out HexTileData neighborTile) &&
                    neighborTile.IsOwned;

                if (neighborIsOwned)
                {
                    if (_wallSegmentsByEdge.TryGetValue(edgeKey, out GameObject sharedWall))
                    {
                        if (sharedWall != null)
                        {
                            Destroy(sharedWall);
                        }

                        _wallSegmentsByEdge.Remove(edgeKey);
                    }

                    continue;
                }

                if (_wallSegmentsByEdge.TryGetValue(edgeKey, out GameObject existingWall))
                {
                    if (existingWall != null)
                    {
                        continue;
                    }

                    _wallSegmentsByEdge.Remove(edgeKey);
                }

                float startAngle = edgeIndex * 60f * Mathf.Deg2Rad;
                float endAngle = (edgeIndex + 1) * 60f * Mathf.Deg2Rad;
                Vector3 start = center + new Vector3(
                    Mathf.Cos(startAngle) * radius,
                    0f,
                    Mathf.Sin(startAngle) * radius);
                Vector3 end = center + new Vector3(
                    Mathf.Cos(endAngle) * radius,
                    0f,
                    Mathf.Sin(endAngle) * radius);

                GameObject wall = BuildManager.CreateWallSegment(start, end);
                wall.transform.SetParent(transform, true);
                _wallSegmentsByEdge.Add(edgeKey, wall);
            }
        }

        private static string GetEdgeKey(HexCoord first, HexCoord second)
        {
            if (first.q > second.q || (first.q == second.q && first.r > second.r))
            {
                HexCoord temp = first;
                first = second;
                second = temp;
            }

            return $"{first.q},{first.r}:{second.q},{second.r}";
        }

        private int CountOwnedHexes()
        {
            int ownedCount = 0;
            foreach (HexTileData tile in gridManager.Tiles.Values)
            {
                if (tile.IsOwned)
                {
                    ownedCount++;
                }
            }

            return ownedCount;
        }
    }
}
