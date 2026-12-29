using Civilization.Player;
using Civilization.World;
using UnityEngine;

namespace Civilization.Monsters
{
    /// <summary>
    /// Spawns a dragon boss on a rare site or the closest unowned hex for testing.
    /// </summary>
    public sealed class DragonSpawner : MonoBehaviour
    {
        [SerializeField] private HexGridManager gridManager;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private ThirdPersonLandMover playerMover;

        private void Awake()
        {
            if (playerTransform == null && playerMover != null)
            {
                playerTransform = playerMover.transform;
            }

            if (playerTransform == null)
            {
                playerTransform = transform;
            }

            if (playerMover == null)
            {
                playerMover = playerTransform.GetComponent<ThirdPersonLandMover>();
            }
        }

        private void Start()
        {
            if (playerMover != null && playerMover.State.DragonDefeated)
            {
                RemoveExistingDragons();
                return;
            }

            if (gridManager == null)
            {
                Debug.LogError("DragonSpawner requires a HexGridManager reference.", this);
                return;
            }

            if (playerTransform == null || playerMover == null)
            {
                Debug.LogError("DragonSpawner requires the player's Transform and ThirdPersonLandMover.", this);
                return;
            }

            if (FindAnyObjectByType<DragonBoss>() != null)
            {
                return;
            }

            SpawnDragon();
        }

        /// <summary>
        /// Reconciles the active dragon with the persisted defeated state.
        /// </summary>
        public void RestoreDragonState(bool defeated)
        {
            if (playerMover == null)
            {
                Debug.LogError("DragonSpawner cannot restore dragon state without the player mover.", this);
                return;
            }

            playerMover.State.DragonDefeated = defeated;
            RemoveExistingDragons();
            if (!defeated)
            {
                SpawnDragon();
            }
        }

        private void SpawnDragon()
        {
            if (gridManager == null || playerTransform == null || playerMover == null)
            {
                Debug.LogError("DragonSpawner requires the grid and player references before spawning.", this);
                return;
            }

            if (!TryChooseSite(out HexCoord siteHex))
            {
                Debug.LogError("DragonSpawner could not find a rare or unowned hex.", this);
                return;
            }

            Vector3 position = gridManager.HexToWorld(siteHex) + Vector3.up * 2.5f;
            GameObject dragonObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            dragonObject.name = "Dragon Boss";
            dragonObject.transform.position = position;
            dragonObject.transform.localScale = Vector3.one * 5f;
            dragonObject.GetComponent<Renderer>().material.color = Color.red;

            DragonBoss boss = dragonObject.AddComponent<DragonBoss>();
            boss.Initialize(siteHex, position, playerMover);
        }

        private static void RemoveExistingDragons()
        {
            DragonBoss[] existingDragons = FindObjectsByType<DragonBoss>(FindObjectsInactive.Include);
            foreach (DragonBoss existingDragon in existingDragons)
            {
                if (existingDragon != null)
                {
                    existingDragon.gameObject.SetActive(false);
                    Destroy(existingDragon.gameObject);
                }
            }
        }

        private bool TryChooseSite(out HexCoord siteHex)
        {
            foreach (var tileEntry in gridManager.Tiles)
            {
                HexTileData tile = tileEntry.Value;
                if (tile.Biome == BiomeType.Mountain && tile.HasRareDragonSite)
                {
                    siteHex = tileEntry.Key;
                    return true;
                }
            }

            bool foundUnownedTile = false;
            float closestDistanceSquared = float.PositiveInfinity;
            siteHex = default;
            HexCoord playerHex = gridManager.WorldToHex(playerTransform.position);

            foreach (var tileEntry in gridManager.Tiles)
            {
                if (tileEntry.Value.IsOwned || tileEntry.Key.Equals(playerHex))
                {
                    continue;
                }

                Vector3 tilePosition = gridManager.HexToWorld(tileEntry.Key);
                float distanceSquared = (tilePosition - playerTransform.position).sqrMagnitude;
                if (distanceSquared < closestDistanceSquared)
                {
                    closestDistanceSquared = distanceSquared;
                    siteHex = tileEntry.Key;
                    foundUnownedTile = true;
                }
            }

            return foundUnownedTile;
        }
    }
}
