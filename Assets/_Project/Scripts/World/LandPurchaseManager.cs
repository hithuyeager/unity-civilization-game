using System.Collections.Generic;
using Civilization.Clan;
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
        private const float GateWidth = 3f;

        [SerializeField] private HexGridManager gridManager;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private PlayerGatherer playerGatherer;
        [SerializeField, Min(0)] private int goldCost = 10;
        [SerializeField, Min(0)] private int woodCost = 10;
        [SerializeField] private bool freeBuyForTesting = true;

        private readonly List<Collider> _perimeterColliders = new();
        private Collider[] _playerColliders;
        private Collider _gateCollider;
        private NpcManager _npcManager;
        private GameState _gameState;
        private GameSaveManager _saveManager;
        private bool _hasHome;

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

            _hasHome = FindAnyObjectByType<HomeBuilding>(FindObjectsInactive.Include) != null;
            if (playerTransform != null)
            {
                _playerColliders = playerTransform.GetComponentsInChildren<Collider>(true);
            }

            _npcManager = GetComponent<NpcManager>();
            _saveManager = FindAnyObjectByType<GameSaveManager>();
            if (_npcManager != null)
            {
                _npcManager.NpcSpawned += ApplyNpcGateCollision;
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

            if (_saveManager == null)
            {
                Debug.LogError("LandPurchaseManager requires a GameSaveManager reference.", this);
            }
        }

        private void OnDestroy()
        {
            if (_npcManager != null)
            {
                _npcManager.NpcSpawned -= ApplyNpcGateCollision;
            }
        }

        private void Start()
        {
            if (playerGatherer == null || gridManager == null)
            {
                return;
            }

            _gameState = playerGatherer.State;
            if (_gameState == null)
            {
                Debug.LogError("LandPurchaseManager requires the player's GameState.", this);
                return;
            }

            _gameState.OwnedHexes.Clear();
            foreach (KeyValuePair<HexCoord, HexTileData> entry in gridManager.Tiles)
            {
                if (entry.Value.IsOwned)
                {
                    _gameState.OwnedHexes.Add(entry.Key);
                }
            }

            HomeBuilding existingHome = FindAnyObjectByType<HomeBuilding>(FindObjectsInactive.Include);
            if (existingHome != null)
            {
                _gameState.HomePosition = existingHome.transform.position;
                _gameState.HasHome = true;
            }

            _hasHome = _gameState.HasHome || existingHome != null;
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.lKey.wasPressedThisFrame)
            {
                return;
            }

            if (!_hasHome)
            {
                Debug.Log("Place a Home before purchasing land.", this);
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
            if (gridManager == null || playerGatherer == null || _gameState == null)
            {
                Debug.LogError("Cannot purchase a hex until the grid and player inventory are assigned.", this);
                return false;
            }

            if (!_hasHome)
            {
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

            if (!IsAdjacentToOwnedHex(coord))
            {
                Debug.Log($"Cannot purchase hex {coord}: it must be adjacent to owned land.", this);
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Land not adjacent");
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

                var cost = new Dictionary<string, int>(2);
                if (goldCost > 0)
                {
                    cost.Add(ItemIds.Gold, goldCost);
                }

                if (woodCost > 0)
                {
                    cost.Add(ItemIds.Wood, woodCost);
                }

                if (!inventory.Spend(cost))
                {
                    Debug.LogWarning(
                        $"Cannot purchase hex {coord}: requires {goldCost} Gold and {woodCost} Wood.",
                        this);
                    Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Not enough resources");
                    return false;
                }

                Debug.Log($"Inventory: {inventory}", this);
            }

            tile.IsOwned = true;
            tile.OwnerId = ownerId;
            RegisterOwnedHex(coord);
            if (!TryBuildWallsForOwnedHex(coord))
            {
                Debug.LogError($"Failed to build perimeter walls for purchased hex {coord}.", this);
            }

            Debug.Log(
                $"Purchased hex {coord} for owner {ownerId}. Total owned hexes: {CountOwnedHexes()}.",
                this);
            _saveManager?.SaveNow();
            return true;
        }

        /// <summary>
        /// Finds a valid hex at a world position.
        /// </summary>
        public bool TryGetHexAt(Vector3 worldPosition, out HexCoord coord)
        {
            if (gridManager == null)
            {
                Debug.LogError("Cannot find a hex without a HexGridManager reference.", this);
                coord = default;
                return false;
            }

            coord = gridManager.WorldToHex(worldPosition);
            return gridManager.Tiles.ContainsKey(coord);
        }

        /// <summary>
        /// Gets the world position of the territory gate when it has been rebuilt.
        /// </summary>
        public bool TryGetGatePosition(out Vector3 gatePosition)
        {
            if (_gateCollider != null)
            {
                gatePosition = _gateCollider.transform.position;
                return true;
            }

            gatePosition = default;
            return false;
        }

        /// <summary>
        /// Claims a valid hex for the first Home without charging land-purchase costs.
        /// </summary>
        public bool TryClaimHexForHome(HexCoord coord, ulong ownerId)
        {
            if (gridManager == null)
            {
                Debug.LogError("Cannot claim a Home hex without a HexGridManager reference.", this);
                return false;
            }

            if (!gridManager.Tiles.TryGetValue(coord, out HexTileData tile))
            {
                return false;
            }

            if (_gameState == null)
            {
                Debug.LogError("Cannot claim a Home hex without the player's GameState.", this);
                return false;
            }

            if (!tile.IsOwned)
            {
                tile.IsOwned = true;
                tile.OwnerId = ownerId;
            }

            RegisterOwnedHex(coord);
            _hasHome = true;
            _gameState.HasHome = true;
            RebuildPerimeterWalls();
            return true;
        }

        /// <summary>
        /// Restores ownership and perimeter walls from saved state without charging resources.
        /// </summary>
        public bool RestoreFromState(GameState gameState)
        {
            if (gameState == null)
            {
                Debug.LogError("Cannot restore territory without a GameState.", this);
                return false;
            }

            if (gridManager == null)
            {
                Debug.LogError("Cannot restore territory without a HexGridManager.", this);
                return false;
            }

            gameState.EnsureInitialized();
            foreach (HexCoord coord in gameState.OwnedHexes)
            {
                if (!gridManager.Tiles.ContainsKey(coord))
                {
                    Debug.LogError($"Cannot restore unknown owned hex {coord}.", this);
                    return false;
                }
            }

            if (gameState.HasHome)
            {
                HexCoord homeHex = gridManager.WorldToHex(gameState.HomePosition);
                if (!gameState.OwnedHexes.Contains(homeHex))
                {
                    Debug.LogError("Cannot restore a Home on unowned land.", this);
                    return false;
                }
            }

            _gameState = gameState;
            foreach (HexTileData tile in gridManager.Tiles.Values)
            {
                tile.IsOwned = false;
                tile.OwnerId = 0;
            }

            foreach (HexCoord coord in gameState.OwnedHexes)
            {
                HexTileData tile = gridManager.Tiles[coord];
                tile.IsOwned = true;
                tile.OwnerId = gameState.OwnerId;
            }

            _hasHome = gameState.HasHome;
            if (_hasHome)
            {
                RebuildPerimeterWalls();
            }
            else
            {
                ClearPerimeterWalls();
            }

            return true;
        }

        /// <summary>
        /// Finds the hex at a world position and reports whether it is owned.
        /// </summary>
        public bool TryGetOwnedHexAt(Vector3 worldPosition, out HexCoord coord)
        {
            return TryGetHexAt(worldPosition, out coord) && IsHexOwned(coord);
        }

        /// <summary>
        /// Rebuilds exposed-edge walls for the owned territory.
        /// </summary>
        public bool TryBuildWallsForOwnedHex(HexCoord coord)
        {
            if (!IsHexOwned(coord))
            {
                return false;
            }

            RebuildPerimeterWalls();
            return true;
        }

        internal bool IsMonsterBlockedByPerimeter(Vector3 start, Vector3 end)
        {
            Vector3 displacement = end - start;
            float distance = displacement.magnitude;
            if (distance <= 0f)
            {
                return false;
            }

            Ray movement = new Ray(start, displacement / distance);
            foreach (Collider perimeterCollider in _perimeterColliders)
            {
                if (perimeterCollider == null)
                {
                    continue;
                }

                if (perimeterCollider.Raycast(movement, out _, distance))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Returns whether the supplied hex is owned.
        /// </summary>
        public bool IsHexOwned(HexCoord coord)
        {
            return gridManager != null &&
                   gridManager.Tiles.TryGetValue(coord, out HexTileData tile) &&
                   tile.IsOwned;
        }

        private bool IsAdjacentToOwnedHex(HexCoord coord)
        {
            IReadOnlyList<HexCoord> neighborDirections = gridManager.NeighborDirections;
            for (int i = 0; i < neighborDirections.Count; i++)
            {
                HexCoord direction = neighborDirections[i];
                HexCoord neighbor = new HexCoord(coord.q + direction.q, coord.r + direction.r);
                if (IsHexOwned(neighbor))
                {
                    return true;
                }
            }

            return false;
        }

        private void RegisterOwnedHex(HexCoord coord)
        {
            if (!_gameState.OwnedHexes.Contains(coord))
            {
                _gameState.OwnedHexes.Add(coord);
            }
        }

        private void RebuildPerimeterWalls()
        {
            ClearPerimeterWalls();

            bool gateBuilt = false;
            foreach (KeyValuePair<HexCoord, HexTileData> entry in gridManager.Tiles)
            {
                if (!entry.Value.IsOwned)
                {
                    continue;
                }

                HexCoord coord = entry.Key;
                Vector3 center = gridManager.HexToWorld(coord);
                float radius = gridManager.HexRadius;

                IReadOnlyList<HexCoord> neighborDirections = gridManager.NeighborDirections;
                for (int edgeIndex = 0; edgeIndex < neighborDirections.Count; edgeIndex++)
                {
                    HexCoord direction = neighborDirections[edgeIndex];
                    HexCoord neighbor = new HexCoord(coord.q + direction.q, coord.r + direction.r);
                    if (IsHexOwned(neighbor))
                    {
                        continue;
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

                    if (!gateBuilt)
                    {
                        BuildGateSegment(start, end);
                        gateBuilt = true;
                    }
                    else
                    {
                        CreatePerimeterSegment(start, end);
                    }
                }
            }
        }

        private void ClearPerimeterWalls()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);
                if (child.name == "Territory Wall" || child.name == "Territory Gate")
                {
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
            }

            _perimeterColliders.Clear();
            _gateCollider = null;
        }

        private void BuildGateSegment(Vector3 start, Vector3 end)
        {
            Vector3 direction = (end - start).normalized;
            float width = Mathf.Min(GateWidth, Vector3.Distance(start, end) * 0.5f);
            Vector3 halfGate = direction * (width * 0.5f);
            Vector3 midpoint = (start + end) * 0.5f;
            CreatePerimeterSegment(start, midpoint - halfGate);
            CreatePerimeterSegment(midpoint + halfGate, end);

            GameObject gate = BuildManager.CreateWallSegment(midpoint - halfGate, midpoint + halfGate);
            gate.name = "Territory Gate";
            gate.GetComponent<Renderer>().material.color = new Color(0.55f, 0.3f, 0.1f);
            gate.transform.SetParent(transform, true);
            _gateCollider = gate.GetComponent<Collider>();
            if (_gateCollider != null)
            {
                _perimeterColliders.Add(_gateCollider);
                ApplyGateCollisionFilters();
            }
        }

        private void CreatePerimeterSegment(Vector3 start, Vector3 end)
        {
            GameObject wall = BuildManager.CreateWallSegment(start, end);
            wall.transform.SetParent(transform, true);
            Collider wallCollider = wall.GetComponent<Collider>();
            if (wallCollider != null)
            {
                _perimeterColliders.Add(wallCollider);
            }
        }

        private void ApplyGateCollisionFilters()
        {
            if (_gateCollider == null || _playerColliders == null)
            {
                return;
            }

            foreach (Collider playerCollider in _playerColliders)
            {
                if (playerCollider != null)
                {
                    Physics.IgnoreCollision(_gateCollider, playerCollider);
                }
            }

            if (_npcManager != null)
            {
                foreach (GameObject npcObject in _npcManager.NpcObjects)
                {
                    ApplyNpcGateCollision(npcObject);
                }
            }
        }

        private void ApplyNpcGateCollision(GameObject npcObject)
        {
            if (_gateCollider == null || npcObject == null)
            {
                return;
            }

            ApplyGateCollisionFilters(npcObject.GetComponentsInChildren<Collider>(true));
        }

        private void ApplyGateCollisionFilters(Collider[] friendlyColliders)
        {
            if (_gateCollider == null)
            {
                return;
            }

            foreach (Collider friendlyCollider in friendlyColliders)
            {
                if (friendlyCollider != null)
                {
                    Physics.IgnoreCollision(_gateCollider, friendlyCollider);
                }
            }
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