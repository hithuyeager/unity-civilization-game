using System.Collections.Generic;
using Civilization.Clan;
using Civilization.Building;
using Civilization.Core;
using Civilization.DayNight;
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

        private sealed class PerimeterSegment
        {
            public WallEdgeKey Key;
            public bool IsGate;
            public float Hp;
            public Vector3 Start;
            public Vector3 End;
            public Vector3 Midpoint;
            public Vector3 Outward;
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
        public int IntactSegmentCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _segmentList.Count; i++)
                {
                    if (_segmentList[i].Hp > 0f)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>
        /// Gets whether at least one perimeter wall or gate segment is intact.
        /// </summary>
        public bool HasIntactPerimeter => IntactSegmentCount > 0;

        /// <summary>
        /// Gets whether at least one perimeter segment has been destroyed.
        /// </summary>
        public bool HasBreach => _segmentList.Count > 0 && IntactSegmentCount < _segmentList.Count;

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

            midpoint = segment.Midpoint;
            Vector3 direction = segment.End - segment.Start;
            direction.y = 0f;
            alongWall = direction.sqrMagnitude > 0.000001f
                ? direction.normalized
                : Vector3.right;
            outward = segment.Outward;
            outward.y = 0f;
            outward = outward.sqrMagnitude > 0.000001f
                ? outward.normalized
                : Vector3.forward;
            clearWidth = Mathf.Min(GateWidth, direction.magnitude * 0.5f);
            return true;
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
            if (!IsFinite(from) || !IsFinite(to))
            {
                return false;
            }

            for (int i = 0; i < _segmentList.Count; i++)
            {
                PerimeterSegment segment = _segmentList[i];
                if (segment.Hp <= 0f)
                {
                    continue;
                }

                if (SegmentsIntersectXZ(from, to, segment.Start, segment.End))
                {
                    return true;
                }
            }

            return false;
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
            key = default;
            midpoint = default;
            outward = default;
            if (!IsFinite(from))
            {
                return false;
            }

            bool found = false;
            float bestDistanceSquared = float.PositiveInfinity;
            for (int i = 0; i < _segmentList.Count; i++)
            {
                PerimeterSegment segment = _segmentList[i];
                if (segment.Hp > 0f)
                {
                    continue;
                }

                Vector3 point = ClosestPointOnSegmentXZ(from, segment.Start, segment.End);
                float dx = from.x - point.x;
                float dz = from.z - point.z;
                float distanceSquared = dx * dx + dz * dz;
                bool closer = distanceSquared < bestDistanceSquared - 0.000001f;
                bool tieAndEarlier = Mathf.Abs(distanceSquared - bestDistanceSquared) <= 0.000001f &&
                                     NightRaidTargeting.CompareWallKeys(segment.Key, key) < 0;
                if (!found || closer || tieAndEarlier)
                {
                    found = true;
                    bestDistanceSquared = distanceSquared;
                    key = segment.Key;
                    midpoint = segment.Midpoint;
                    outward = segment.Outward;
                }
            }

            return found;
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

            IReadOnlyList<HexCoord> neighborDirections = gridManager.NeighborDirections;
            if (_gateKey.EdgeIndex < 0 || _gateKey.EdgeIndex >= neighborDirections.Count)
            {
                return false;
            }

            HexCoord direction = neighborDirections[_gateKey.EdgeIndex];
            inner = _gateKey.Hex;
            outer = new HexCoord(inner.q + direction.q, inner.r + direction.r);
            if (!IsHexOwned(inner) || IsHexOwned(outer))
            {
                inner = default;
                outer = default;
                return false;
            }

            return true;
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
            if (amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return false;
            }

            if (!_segments.TryGetValue(key, out PerimeterSegment segment) || segment.Hp <= 0f)
            {
                return false;
            }

            float maxHp = GetMaxHp(segment);
            segment.Hp = Mathf.Max(0f, segment.Hp - amount);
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
            bool found = false;
            float bestDistance = maxDistance;
            status = default;
            for (int i = 0; i < _segmentList.Count; i++)
            {
                PerimeterSegment segment = _segmentList[i];
                float maxHp = GetMaxHp(segment);
                if (segment.Hp >= maxHp - 0.0001f)
                {
                    continue;
                }

                Vector3 point = ClosestPointOnSegmentXZ(from, segment.Start, segment.End);
                float candidateDistance = FlatDistanceXZ(from, point);
                if (candidateDistance <= bestDistance)
                {
                    bestDistance = candidateDistance;
                    status = new WallSegmentStatus
                    {
                        Found = true,
                        IsGate = segment.IsGate,
                        Hp = segment.Hp,
                        MaxHp = maxHp,
                        Distance = candidateDistance,
                        Midpoint = segment.Midpoint
                    };
                    found = true;
                }
            }

            return found;
        }

        /// <summary>
        /// Attempts to fully repair the nearest damaged or destroyed segment in range, paying Wood all-or-nothing.
        /// </summary>
        public bool TryRepairNearest(Vector3 position)
        {
            PerimeterSegment best = null;
            float bestDistance = repairRange;
            for (int i = 0; i < _segmentList.Count; i++)
            {
                PerimeterSegment segment = _segmentList[i];
                float maxHp = GetMaxHp(segment);
                if (segment.Hp >= maxHp - 0.0001f)
                {
                    continue;
                }

                Vector3 point = ClosestPointOnSegmentXZ(position, segment.Start, segment.End);
                float candidateDistance = FlatDistanceXZ(position, point);
                if (candidateDistance <= bestDistance)
                {
                    bestDistance = candidateDistance;
                    best = segment;
                }
            }

            if (best == null)
            {
                return false;
            }

            if (repairWoodCost > 0)
            {
                if (playerGatherer == null || playerGatherer.Inventory == null)
                {
                    return false;
                }

                var cost = new Dictionary<string, int>
                {
                    { ItemIds.Wood, repairWoodCost }
                };
                if (!playerGatherer.Inventory.Spend(cost))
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
            bool savedHasGate = _gameState != null && _gameState.HasGate;
            WallEdgeKey savedGateKey = savedHasGate
                ? new WallEdgeKey(_gameState.GateHex, _gameState.GateEdgeIndex)
                : default;
            ClearPerimeterWalls();

            HashSet<HexCoord> outsideHexes = FindOutsideHexes();
            _outsideHexes.Clear();
            foreach (HexCoord outsideHex in outsideHexes)
            {
                _outsideHexes.Add(outsideHex);
            }

            var exposed = new List<ExposedEdge>();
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
                    GetEdgeGeometry(coord, edgeIndex, out Vector3 start, out Vector3 end, out Vector3 midpoint, out Vector3 outward);
                    var key = new WallEdgeKey(coord, edgeIndex);
                    exposed.Add(new ExposedEdge(key, start, end, midpoint, outward));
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

            HashSet<WallEdgeKey> allowedGateKeys = inGridGateCandidates.Count > 0
                ? inGridGateCandidates
                : gateCandidates;
            bool hasGate = false;
            WallEdgeKey gateKey = default;
            if (savedHasGate && allowedGateKeys.Contains(savedGateKey))
            {
                gateKey = savedGateKey;
                hasGate = true;
            }

            if (!hasGate && _hasGate && allowedGateKeys.Contains(_gateKey))
            {
                gateKey = _gateKey;
                hasGate = true;
            }

            if (!hasGate)
            {
                for (int i = 0; i < exposed.Count; i++)
                {
                    if (allowedGateKeys.Contains(exposed[i].Key))
                    {
                        gateKey = exposed[i].Key;
                        hasGate = true;
                        break;
                    }
                }
            }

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
                    ? GetRestoredHp(saved, isGate, maxHp)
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
            GameObject wall = BuildManager.CreateWallSegment(start, end);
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

        private void GetEdgeGeometry(
            HexCoord coord,
            int edgeIndex,
            out Vector3 start,
            out Vector3 end,
            out Vector3 midpoint,
            out Vector3 outward)
        {
            Vector3 center = gridManager.HexToWorld(coord);
            float radius = gridManager.HexRadius;
            float startAngle = edgeIndex * 60f * Mathf.Deg2Rad;
            float endAngle = (edgeIndex + 1) * 60f * Mathf.Deg2Rad;
            start = center + new Vector3(
                Mathf.Cos(startAngle) * radius,
                0f,
                Mathf.Sin(startAngle) * radius);
            end = center + new Vector3(
                Mathf.Cos(endAngle) * radius,
                0f,
                Mathf.Sin(endAngle) * radius);
            midpoint = (start + end) * 0.5f;
            outward = midpoint - center;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.0001f)
            {
                outward = Vector3.forward;
            }
            else
            {
                outward.Normalize();
            }
        }

        private HashSet<HexCoord> FindOutsideHexes()
        {
            var outside = new HashSet<HexCoord>();
            var queue = new Queue<HexCoord>();
            IReadOnlyList<HexCoord> neighborDirections = gridManager.NeighborDirections;
            foreach (KeyValuePair<HexCoord, HexTileData> entry in gridManager.Tiles)
            {
                if (entry.Value.IsOwned)
                {
                    continue;
                }

                for (int i = 0; i < neighborDirections.Count; i++)
                {
                    HexCoord direction = neighborDirections[i];
                    var neighbor = new HexCoord(entry.Key.q + direction.q, entry.Key.r + direction.r);
                    if (!gridManager.Tiles.ContainsKey(neighbor))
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
                    if (!gridManager.Tiles.TryGetValue(neighbor, out HexTileData tile)
                        || tile.IsOwned
                        || !outside.Add(neighbor))
                    {
                        continue;
                    }

                    queue.Enqueue(neighbor);
                }
            }

            return outside;
        }

        private float GetRestoredHp(SavedSegmentHealth saved, bool isGate, float maxHp)
        {
            float hp = Mathf.Max(0f, saved.Hp);
            if (hp <= 0f)
            {
                return 0f;
            }

            if (saved.WasGate != isGate)
            {
                float oldMaxHp = saved.WasGate ? gateMaxHp : wallMaxHp;
                return Mathf.Clamp01(hp / oldMaxHp) * maxHp;
            }

            return Mathf.Clamp(hp, 0f, maxHp);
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
                if (entry.EdgeIndex < 0 || entry.EdgeIndex >= 6 || float.IsNaN(entry.Hp) || float.IsInfinity(entry.Hp))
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
                if (segment.Hp < maxHp - 0.0001f)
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
            return segment.IsGate ? gateMaxHp : wallMaxHp;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool SegmentsIntersectXZ(Vector3 firstStart, Vector3 firstEnd, Vector3 secondStart, Vector3 secondEnd)
        {
            float firstStartX = firstStart.x;
            float firstStartZ = firstStart.z;
            float firstDx = firstEnd.x - firstStartX;
            float firstDz = firstEnd.z - firstStartZ;
            float secondStartX = secondStart.x;
            float secondStartZ = secondStart.z;
            float secondDx = secondEnd.x - secondStartX;
            float secondDz = secondEnd.z - secondStartZ;

            const float epsilon = 0.000001f;
            float denominator = firstDx * secondDz - firstDz * secondDx;
            if (Mathf.Abs(denominator) > epsilon)
            {
                float offsetX = secondStartX - firstStartX;
                float offsetZ = secondStartZ - firstStartZ;
                float firstT = (offsetX * secondDz - offsetZ * secondDx) / denominator;
                float secondT = (offsetX * firstDz - offsetZ * firstDx) / denominator;
                return firstT >= -epsilon &&
                       firstT <= 1f + epsilon &&
                       secondT >= -epsilon &&
                       secondT <= 1f + epsilon;
            }

            float cross = (secondStartX - firstStartX) * firstDz - (secondStartZ - firstStartZ) * firstDx;
            if (Mathf.Abs(cross) > epsilon)
            {
                return false;
            }

            float firstLengthSquared = firstDx * firstDx + firstDz * firstDz;
            if (firstLengthSquared <= epsilon)
            {
                return false;
            }

            float t0 = ((secondStartX - firstStartX) * firstDx + (secondStartZ - firstStartZ) * firstDz) / firstLengthSquared;
            float t1 = ((secondEnd.x - firstStartX) * firstDx + (secondEnd.z - firstStartZ) * firstDz) / firstLengthSquared;
            float minT = Mathf.Min(t0, t1);
            float maxT = Mathf.Max(t0, t1);
            return maxT >= -epsilon && minT <= 1f + epsilon;
        }

        private static Vector3 ClosestPointOnSegmentXZ(Vector3 point, Vector3 start, Vector3 end)
        {
            float dx = end.x - start.x;
            float dz = end.z - start.z;
            float lengthSquared = dx * dx + dz * dz;
            float t = 0f;
            if (lengthSquared > 0.000001f)
            {
                t = Mathf.Clamp01(((point.x - start.x) * dx + (point.z - start.z) * dz) / lengthSquared);
            }

            return new Vector3(start.x + dx * t, point.y, start.z + dz * t);
        }

        private static float FlatDistanceXZ(Vector3 first, Vector3 second)
        {
            float dx = first.x - second.x;
            float dz = first.z - second.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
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
