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
        [SerializeField] private HexGridManager gridManager;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private PlayerGatherer playerGatherer;
        [SerializeField, Min(0)] private int goldCost = 10;
        [SerializeField, Min(0)] private int woodCost = 10;
        [SerializeField] private bool freeBuyForTesting = true;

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
            Debug.Log(
                $"Purchased hex {coord} for owner {ownerId}. Total owned hexes: {CountOwnedHexes()}.",
                this);
            return true;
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
