using System.Collections.Generic;
using Civilization.Clan;
using Civilization.Building;
using Civilization.Core;
using Civilization.Economy;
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
        [Header("Wall defense")]
        [SerializeField, Min(1f)] private float wallMaxHp = 100f;
        [SerializeField, Min(1f)] private float gateMaxHp = 150f;
        [SerializeField, Min(0)] private int repairWoodCost = 5;
        [SerializeField, Min(0.1f)] private float repairRange = 3.5f;

        private sealed class PerimeterSegment : PerimeterSegmentState
        {
            public readonly List<GameObject> Objects = new();
            public readonly List<Collider> Colliders = new();
        }

        private readonly struct ExposedEdge
        {
            public ExposedEdge(WallEdgeKey key, Vector3 start, Vector3 end, Vector3 midpoint, Vector3 outward)
            {
                Key = key;
                Start = start;
                End = end;
                Midpoint = midpoint;
                Outward = outward;
            }

            public WallEdgeKey Key { get; }
            public Vector3 Start { get; }
            public Vector3 End { get; }
            public Vector3 Midpoint { get; }
            public Vector3 Outward { get; }
        }

        private readonly struct SavedSegmentHealth
        {
            public SavedSegmentHealth(float hp, bool wasGate)
            {
                Hp = hp;
                WasGate = wasGate;
            }

            public float Hp { get; }
            public bool WasGate { get; }
        }

        private readonly List<Collider> _perimeterColliders = new();
        private readonly Dictionary<WallEdgeKey, PerimeterSegment> _segments = new();
        private readonly List<PerimeterSegment> _segmentList = new();
        private readonly HashSet<HexCoord> _outsideHexes = new();
        private Collider[] _playerColliders;
        private Collider _gateCollider;
        private NpcManager _npcManager;
        private BuildManager _buildManager;
        private GameState _gameState;
        private GameSaveManager _saveManager;
        private bool _hasHome;
        private bool _hasGate;
        private WallEdgeKey _gateKey;

        /// <summary>
        /// Raised after the perimeter segments are rebuilt or a segment's HP changes.
        /// </summary>
        public event System.Action PerimeterChanged;

        /// <summary>
        /// Raised after one perimeter segment is damaged, repaired, or rebuilt.
        /// </summary>
        public event System.Action<WallEdgeKey> WallSegmentChanged;

        /// <summary>
        /// Gets the total number of perimeter wall and gate segments.
        /// </summary>
        public int SegmentCount => _segmentList.Count;

        /// <summary>
        /// Gets the number of perimeter segments that still have HP.
        /// </summary>
        public int IntactSegmentCount => PerimeterDefenseRules.CountIntact(_segmentList);

        /// <summary>
        /// Gets whether at least one perimeter wall or gate segment is intact.
        /// </summary>
        public bool HasIntactPerimeter => IntactSegmentCount > 0;

        /// <summary>
        /// Gets whether at least one perimeter segment has been destroyed.
        /// </summary>
        public bool HasBreach =>
            PerimeterDefenseRules.HasBreach(_segmentList.Count, IntactSegmentCount);

        /// <summary>
        /// Gets the Wood cost to fully repair one damaged or destroyed segment.
        /// </summary>
        public int RepairWoodCost => repairWoodCost;

        /// <summary>
        /// Gets how close the player must stand to a segment to repair it.
        /// </summary>
        public float RepairRange => repairRange;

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
            _buildManager = FindAnyObjectByType<BuildManager>();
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
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.rKey.wasPressedThisFrame && playerTransform != null && _gameState != null)
            {
                TryRepairNearest(playerTransform.position);
            }

            if (!keyboard.lKey.wasPressedThisFrame)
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

            if (!LandPurchaseRules.IsAdjacentToOwnedHex(
                    coord,
                    gridManager.NeighborDirections,
                    IsHexOwned))
            {
                Debug.Log($"Cannot purchase hex {coord}: it must be adjacent to owned land.", this);
                Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Land not adjacent");
                return false;
            }

            PlayerInventory inventory = playerGatherer.Inventory;
            if (!freeBuyForTesting)
            {
                var pricing = new LandPricing(goldCost, woodCost, freeBuyForTesting, repairWoodCost);
                if (!pricing.TryCreatePurchaseCost(out Dictionary<string, int> cost))
                {
                    Debug.LogError("Hex purchase costs cannot be negative.", this);
                    return false;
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
        /// Gets the world position of the territory gate's edge midpoint, even when that segment is destroyed.
        /// </summary>
        public bool TryGetGatePosition(out Vector3 gatePosition)
        {
            if (_hasGate && _segments.TryGetValue(_gateKey, out PerimeterSegment segment))
            {
                gatePosition = segment.Midpoint;
                return true;
            }

            gatePosition = default;
            return false;
        }

        /// <summary>
        /// Gets the gate's world midpoint, wall direction, outward direction and opening width.
        /// Geometry remains available for a destroyed gate at the same edge.
        /// </summary>
        public bool TryGetGateFrame(
            out Vector3 midpoint,
            out Vector3 alongWall,
            out Vector3 outward,
            out float clearWidth)
        {
            if (!_hasGate || !_segments.TryGetValue(_gateKey, out PerimeterSegment segment))
            {
                midpoint = default;
                alongWall = default;
                outward = default;
                clearWidth = 0f;
                return false;
            }

            return TerritoryGeometry.TryCalculateGateFrame(
                segment.Start,
                segment.End,
                segment.Midpoint,
                segment.Outward,
                GateWidth,
                out midpoint,
                out alongWall,
                out outward,
                out clearWidth);
        }

        /// <summary>
        /// Returns whether a collider belongs to an intact perimeter wall or gate segment.
        /// </summary>
        public bool IsPerimeterCollider(Collider collider)
        {
            return collider != null && _perimeterColliders.Contains(collider);
        }

        /// <summary>
        /// Reports whether the supplied world position is on owned territory.
        /// </summary>
        public bool IsPointInsideTerritory(Vector3 worldPosition)
        {
            if (gridManager == null)
            {
                return false;
            }

            HexCoord coord = gridManager.WorldToHex(worldPosition);
            return IsHexOwned(coord);
        }

        /// <summary>
        /// Reports whether the supplied world position is on an unowned hex connected to the map exterior.
        /// </summary>
        public bool IsExteriorPerimeterPoint(Vector3 worldPosition)
        {
            if (gridManager == null || _segments.Count == 0)
            {
                return false;
            }

            HexCoord coord = gridManager.WorldToHex(worldPosition);
            return !IsHexOwned(coord) && _outsideHexes.Contains(coord);
        }

        /// <summary>
        /// Copies read-only snapshots of every perimeter wall and gate segment.
        /// </summary>
        public bool IsRouteBlockedByPerimeter(Vector3 from, Vector3 to)
        {
            return PerimeterDefenseRules.IsRouteBlocked(from, to, _segmentList);
        }

        /// <summary>
        /// Finds the destroyed segment nearest to the supplied position and returns its passage geometry.
        /// </summary>
        public bool TryGetNearestBreachSegment(
            Vector3 from,
            out WallEdgeKey key,
            out Vector3 midpoint,
            out Vector3 outward)
        {
            return PerimeterDefenseRules.TrySelectNearestBreach(
                from,
                _segmentList,
                out key,
                out midpoint,
                out outward);
        }

        /// <summary>
        /// Copies read-only snapshots of every perimeter wall and gate segment.
        /// </summary>
        public void CopyPerimeterSegments(List<PerimeterSegmentSnapshot> results)
        {
            if (results == null)
            {
                return;
            }

            results.Clear();
            for (int i = 0; i < _segmentList.Count; i++)
            {
                PerimeterSegment segment = _segmentList[i];
                results.Add(CreateSegmentSnapshot(segment));
            }
        }

        /// <summary>
        /// Gets a read-only snapshot of one segment when it is currently part of the perimeter.
        /// </summary>
        public bool TryGetSegmentSnapshot(WallEdgeKey key, out PerimeterSegmentSnapshot snapshot)
        {
            if (_segments.TryGetValue(key, out PerimeterSegment segment))
            {
                snapshot = CreateSegmentSnapshot(segment);
                return true;
            }

            snapshot = default;
            return false;
        }

        /// <summary>
        /// Gets the owned and unowned hexes sharing the territory gate's edge.
        /// </summary>
        public bool TryGetGateHexes(out HexCoord inner, out HexCoord outer)
        {
            inner = default;
            outer = default;
            if (!_hasGate || gridManager == null)
            {
                return false;
            }

            return LandPurchaseRules.TryGetGateHexes(
                _gateKey,
                gridManager.NeighborDirections,
                IsHexOwned,
                out inner,
                out outer);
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
                ClearWallStateInGameState();
                PerimeterChanged?.Invoke();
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

        /// <summary>
        /// Applies damage to the intact segment on the supplied edge, destroying it at zero HP.
        /// </summary>
        public bool DamageSegment(WallEdgeKey key, float amount)
        {
            if (!PerimeterDefenseRules.IsValidDamageAmount(amount))
            {
                return false;
            }

            if (!_segments.TryGetValue(key, out PerimeterSegment segment) || segment.Hp <= 0f)
            {
                return false;
            }

            segment.Hp = PerimeterDefenseRules.CalculateHpAfterDamage(segment.Hp, amount);
            bool destroyed = segment.Hp <= 0f;
            if (destroyed)
            {
                segment.Hp = 0f;
                DestroySegmentObjects(segment);
            }

            WriteWallStateToGameState();
            WallSegmentChanged?.Invoke(key);
            PerimeterChanged?.Invoke();
            if (destroyed)
            {
                Debug.Log($"{(segment.IsGate ? "Gate" : "Wall")} segment {key} destroyed.", this);
                _saveManager?.SaveNow();
            }

            return true;
        }

        /// <summary>
        /// Returns the nearest damaged or destroyed segment within the supplied range.
        /// </summary>
        public bool TryGetNearestDamagedSegment(Vector3 from, float maxDistance, out WallSegmentStatus status)
        {
            return PerimeterDefenseRules.TrySelectNearestDamaged(
                from,
                maxDistance,
                _segmentList,
                wallMaxHp,
                gateMaxHp,
                out status);
        }

        /// <summary>
        /// Attempts to fully repair the nearest damaged or destroyed segment in range, paying Wood all-or-nothing.
        /// </summary>
        public bool TryRepairNearest(Vector3 position)
        {
            if (!PerimeterDefenseRules.TrySelectNearestRepair(
                    position,
                    repairRange,
                    _segmentList,
                    wallMaxHp,
                    gateMaxHp,
                    out PerimeterSegmentState bestState))
            {
                return false;
            }

            PerimeterSegment best = (PerimeterSegment)bestState;
            if (repairWoodCost > 0)
            {
                if (playerGatherer == null || playerGatherer.Inventory == null)
                {
                    return false;
                }

                var pricing = new LandPricing(goldCost, woodCost, freeBuyForTesting, repairWoodCost);
                if (!playerGatherer.Inventory.Spend(pricing.CreateRepairCost()))
                {
                    Debug.LogWarning($"Not enough Wood to repair. Required: {repairWoodCost}.", this);
                    Civilization.UI.PlayerVitalsHud.ShowRefusedAction("Not enough resources");
                    return false;
                }
            }

            bool needsObjects = best.Objects.Count == 0;
            best.Hp = GetMaxHp(best);
            if (needsObjects)
            {
                CreateSegmentObjects(best);
            }

            WriteWallStateToGameState();
            WallSegmentChanged?.Invoke(best.Key);
            PerimeterChanged?.Invoke();
            Debug.Log($"Repaired {(best.IsGate ? "gate" : "wall")} segment {best.Key}.", this);
            _saveManager?.SaveNow();
            return true;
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
            bool savedHasGate = _gameState != null && _gameState.HasGate;
            WallEdgeKey savedGateKey = savedHasGate
                ? new WallEdgeKey(_gameState.GateHex, _gameState.GateEdgeIndex)
                : default;
            ClearPerimeterWalls();

            HashSet<HexCoord> outsideHexes = LandPurchaseRules.FindOutsideHexes(
                gridManager.Tiles,
                gridManager.NeighborDirections);
            _outsideHexes.Clear();
            foreach (HexCoord outsideHex in outsideHexes)
            {
                _outsideHexes.Add(outsideHex);
            }

            var exposed = new List<ExposedEdge>();
            var exposedKeys = new List<WallEdgeKey>();
            var gateCandidates = new HashSet<WallEdgeKey>();
            var inGridGateCandidates = new HashSet<WallEdgeKey>();
            foreach (KeyValuePair<HexCoord, HexTileData> entry in gridManager.Tiles)
            {
                if (!entry.Value.IsOwned)
                {
                    continue;
                }

                HexCoord coord = entry.Key;
                IReadOnlyList<HexCoord> neighborDirections = gridManager.NeighborDirections;
                for (int edgeIndex = 0; edgeIndex < neighborDirections.Count; edgeIndex++)
                {
                    HexCoord direction = neighborDirections[edgeIndex];
                    HexCoord neighbor = new HexCoord(coord.q + direction.q, coord.r + direction.r);
                    if (IsHexOwned(neighbor))
                    {
                        continue;
                    }

                    bool hasInGridOuterNeighbor = gridManager.Tiles.ContainsKey(neighbor);
                    bool facesOutside = !hasInGridOuterNeighbor || outsideHexes.Contains(neighbor);
                    TerritoryGeometry.GetHexEdgeGeometry(
                        gridManager.HexToWorld(coord),
                        gridManager.HexRadius,
                        edgeIndex,
                        out Vector3 start,
                        out Vector3 end,
                        out Vector3 midpoint,
                        out Vector3 outward);
                    var key = new WallEdgeKey(coord, edgeIndex);
                    exposed.Add(new ExposedEdge(key, start, end, midpoint, outward));
                    exposedKeys.Add(key);
                    if (facesOutside)
                    {
                        gateCandidates.Add(key);
                        if (hasInGridOuterNeighbor)
                        {
                            inGridGateCandidates.Add(key);
                        }
                    }
                }
            }

            bool hasGate = LandPurchaseRules.SelectGateKey(
                savedHasGate,
                savedGateKey,
                _hasGate,
                _gateKey,
                exposedKeys,
                gateCandidates,
                inGridGateCandidates,
                out WallEdgeKey gateKey);
            _hasGate = hasGate;
            _gateKey = gateKey;

            Dictionary<WallEdgeKey, SavedSegmentHealth> savedHealth = ReadSavedWallHealth(savedHasGate, savedGateKey);
            for (int i = 0; i < exposed.Count; i++)
            {
                ExposedEdge edge = exposed[i];
                bool isGate = hasGate && edge.Key.Equals(gateKey);
                var segment = new PerimeterSegment
                {
                    Key = edge.Key,
                    IsGate = isGate,
                    Start = edge.Start,
                    End = edge.End,
                    Midpoint = edge.Midpoint,
                    Outward = edge.Outward
                };
                float maxHp = GetMaxHp(segment);
                segment.Hp = savedHealth.TryGetValue(edge.Key, out SavedSegmentHealth saved)
                    ? PerimeterDefenseRules.GetRestoredHp(
                        saved.Hp,
                        saved.WasGate,
                        isGate,
                        wallMaxHp,
                        gateMaxHp,
                        maxHp)
                    : maxHp;

                _segments.Add(edge.Key, segment);
                _segmentList.Add(segment);
            }

            for (int i = 0; i < _segmentList.Count; i++)
            {
                PerimeterSegment segment = _segmentList[i];
                if (segment.Hp > 0f)
                {
                    CreateSegmentObjects(segment);
                }
            }

            RebuildPerimeterColliderList();
            if (_gateCollider != null)
            {
                ApplyGateCollisionFilters();
            }

            WriteWallStateToGameState();
            PerimeterChanged?.Invoke();
            for (int i = 0; i < _segmentList.Count; i++)
            {
                WallSegmentChanged?.Invoke(_segmentList[i].Key);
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
            _segments.Clear();
            _segmentList.Clear();
            _outsideHexes.Clear();
            _gateCollider = null;
        }

        private PerimeterSegmentSnapshot CreateSegmentSnapshot(PerimeterSegment segment)
        {
            return new PerimeterSegmentSnapshot(
                segment.Key,
                segment.IsGate,
                segment.Hp,
                GetMaxHp(segment),
                segment.Start,
                segment.End,
                segment.Midpoint,
                segment.Outward);
        }

        private void CreateSegmentObjects(PerimeterSegment segment)
        {
            if (segment.Objects.Count > 0)
            {
                return;
            }

            if (!segment.IsGate)
            {
                CreateWallPart(segment, segment.Start, segment.End, false);
                RebuildPerimeterColliderList();
                return;
            }

            Vector3 midpoint = segment.Midpoint;
            Vector3 direction = (segment.End - segment.Start).normalized;
            float width = Mathf.Min(GateWidth, Vector3.Distance(segment.Start, segment.End) * 0.5f);
            Vector3 halfGate = direction * (width * 0.5f);
            CreateWallPart(segment, segment.Start, midpoint - halfGate, false);
            CreateWallPart(segment, midpoint + halfGate, segment.End, false);
            CreateWallPart(segment, midpoint - halfGate, midpoint + halfGate, true);
            RebuildPerimeterColliderList();
            ApplyGateCollisionFilters();
        }

        private void CreateWallPart(PerimeterSegment segment, Vector3 start, Vector3 end, bool isGateCenter)
        {
            BuildingDefinition wallDefinition = _buildManager != null
                ? _buildManager.GetBuildingDefinition(BuildingType.Wall)
                : null;
            GameObject wall = BuildManager.CreateWallSegment(start, end, wallDefinition);
            if (isGateCenter)
            {
                wall.name = "Territory Gate";
                wall.GetComponent<Renderer>().material.color = new Color(0.55f, 0.3f, 0.1f);
            }

            wall.transform.SetParent(transform, true);
            segment.Objects.Add(wall);
            Collider wallCollider = wall.GetComponent<Collider>();
            if (wallCollider != null)
            {
                segment.Colliders.Add(wallCollider);
                if (isGateCenter)
                {
                    _gateCollider = wallCollider;
                }
            }
        }

        private void DestroySegmentObjects(PerimeterSegment segment)
        {
            for (int i = 0; i < segment.Objects.Count; i++)
            {
                GameObject wallObject = segment.Objects[i];
                if (wallObject != null)
                {
                    wallObject.SetActive(false);
                    Destroy(wallObject);
                }
            }

            segment.Objects.Clear();
            segment.Colliders.Clear();
            if (segment.IsGate && _gateCollider != null && !IsColliderOnIntactSegment(_gateCollider))
            {
                _gateCollider = null;
            }

            RebuildPerimeterColliderList();
        }

        private bool IsColliderOnIntactSegment(Collider collider)
        {
            for (int i = 0; i < _segmentList.Count; i++)
            {
                PerimeterSegment segment = _segmentList[i];
                if (segment.Hp > 0f && segment.Colliders.Contains(collider))
                {
                    return true;
                }
            }

            return false;
        }

        private void RebuildPerimeterColliderList()
        {
            _perimeterColliders.Clear();
            for (int i = 0; i < _segmentList.Count; i++)
            {
                PerimeterSegment segment = _segmentList[i];
                for (int j = 0; j < segment.Colliders.Count; j++)
                {
                    Collider collider = segment.Colliders[j];
                    if (collider != null)
                    {
                        _perimeterColliders.Add(collider);
                    }
                }
            }
        }

        private Dictionary<WallEdgeKey, SavedSegmentHealth> ReadSavedWallHealth(
            bool savedHasGate,
            WallEdgeKey savedGateKey)
        {
            var savedHealth = new Dictionary<WallEdgeKey, SavedSegmentHealth>();
            if (_gameState == null || _gameState.WallDamage == null)
            {
                return savedHealth;
            }

            foreach (WallDamageEntry entry in _gameState.WallDamage)
            {
                if (!PerimeterDefenseRules.IsValidSavedDamageEntry(entry.EdgeIndex, entry.Hp))
                {
                    continue;
                }

                var key = new WallEdgeKey(entry.Hex, entry.EdgeIndex);
                if (!savedHealth.ContainsKey(key))
                {
                    bool wasGate = savedHasGate && key.Equals(savedGateKey);
                    savedHealth.Add(key, new SavedSegmentHealth(Mathf.Max(0f, entry.Hp), wasGate));
                }
            }

            return savedHealth;
        }

        private void WriteWallStateToGameState()
        {
            if (_gameState == null)
            {
                return;
            }

            _gameState.WallDamage.Clear();
            for (int i = 0; i < _segmentList.Count; i++)
            {
                PerimeterSegment segment = _segmentList[i];
                float maxHp = GetMaxHp(segment);
                if (PerimeterDefenseRules.IsDamaged(segment.Hp, maxHp))
                {
                    _gameState.WallDamage.Add(new WallDamageEntry
                    {
                        Hex = segment.Key.Hex,
                        EdgeIndex = segment.Key.EdgeIndex,
                        Hp = Mathf.Max(0f, segment.Hp)
                    });
                }
            }

            _gameState.HasGate = _hasGate;
            _gameState.GateHex = _hasGate ? _gateKey.Hex : default;
            _gameState.GateEdgeIndex = _hasGate ? _gateKey.EdgeIndex : 0;
        }

        private void ClearWallStateInGameState()
        {
            _hasGate = false;
            _gateKey = default;
            if (_gameState == null)
            {
                return;
            }

            _gameState.WallDamage.Clear();
            _gameState.HasGate = false;
            _gameState.GateHex = default;
            _gameState.GateEdgeIndex = 0;
        }

        private float GetMaxHp(PerimeterSegment segment)
        {
            return PerimeterDefenseRules.GetMaxHp(segment.IsGate, wallMaxHp, gateMaxHp);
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
