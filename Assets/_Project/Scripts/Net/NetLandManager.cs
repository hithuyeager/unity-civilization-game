using System;
using System.Collections.Generic;
using Civilization.Core;
using Civilization.Economy;
using Civilization.World;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace Civilization.Net
{
    /// <summary>
    /// One server-owned hex entry replicated to every client, including late joiners.
    /// </summary>
    public struct NetLandHexState : INetworkSerializable, IEquatable<NetLandHexState>
    {
        public int Q;
        public int R;
        public ulong OwnerId;
        public int ColorIndex;

        public NetLandHexState(HexCoord coord, ulong ownerId, int colorIndex)
        {
            Q = coord.q;
            R = coord.r;
            OwnerId = ownerId;
            ColorIndex = colorIndex;
        }

        public HexCoord Coord => new HexCoord(Q, R);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            serializer.SerializeValue(ref Q);
            serializer.SerializeValue(ref R);
            serializer.SerializeValue(ref OwnerId);
            serializer.SerializeValue(ref ColorIndex);
        }

        public bool Equals(NetLandHexState other)
        {
            return Q == other.Q &&
                   R == other.R &&
                   OwnerId == other.OwnerId &&
                   ColorIndex == other.ColorIndex;
        }

        public override bool Equals(object obj)
        {
            return obj is NetLandHexState other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Q, R, OwnerId, ColorIndex);
        }
    }

    /// <summary>
    /// One server-selected perimeter gate edge per land owner, replicated to every client.
    /// </summary>
    public struct NetLandGateState : INetworkSerializable, IEquatable<NetLandGateState>
    {
        public ulong OwnerId;
        public int Q;
        public int R;
        public int EdgeIndex;

        public NetLandGateState(ulong ownerId, HexCoord coord, int edgeIndex)
        {
            OwnerId = ownerId;
            Q = coord.q;
            R = coord.r;
            EdgeIndex = edgeIndex;
        }

        public HexCoord Coord => new HexCoord(Q, R);

        public WallEdgeKey Key => new WallEdgeKey(Coord, EdgeIndex);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            serializer.SerializeValue(ref OwnerId);
            serializer.SerializeValue(ref Q);
            serializer.SerializeValue(ref R);
            serializer.SerializeValue(ref EdgeIndex);
        }

        public bool Equals(NetLandGateState other)
        {
            return OwnerId == other.OwnerId &&
                   Q == other.Q &&
                   R == other.R &&
                   EdgeIndex == other.EdgeIndex;
        }

        public override bool Equals(object obj)
        {
            return obj is NetLandGateState other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(OwnerId, Q, R, EdgeIndex);
        }
    }

    /// <summary>
    /// One server-owned house reserve zone replicated to every client, including late joiners.
    /// </summary>
    public struct NetLandHouseState : INetworkSerializable, IEquatable<NetLandHouseState>
    {
        public ulong OwnerId;
        public int Q;
        public int R;
        public int ColorIndex;

        public NetLandHouseState(ulong ownerId, HexCoord coord, int colorIndex)
        {
            OwnerId = ownerId;
            Q = coord.q;
            R = coord.r;
            ColorIndex = colorIndex;
        }

        public HexCoord Coord => new HexCoord(Q, R);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            serializer.SerializeValue(ref OwnerId);
            serializer.SerializeValue(ref Q);
            serializer.SerializeValue(ref R);
            serializer.SerializeValue(ref ColorIndex);
        }

        public bool Equals(NetLandHouseState other)
        {
            return OwnerId == other.OwnerId &&
                   Q == other.Q &&
                   R == other.R &&
                   ColorIndex == other.ColorIndex;
        }

        public override bool Equals(object obj)
        {
            return obj is NetLandHouseState other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(OwnerId, Q, R, ColorIndex);
        }
    }

    /// <summary>
    /// One server-owned perimeter wall or gate segment's HP, replicated to every client.
    /// </summary>
    public struct NetLandWallState : INetworkSerializable, IEquatable<NetLandWallState>
    {
        public ulong OwnerId;
        public int Q;
        public int R;
        public int EdgeIndex;
        public float Hp;
        public bool IsGate;

        public NetLandWallState(ulong ownerId, HexCoord coord, int edgeIndex, float hp, bool isGate)
        {
            OwnerId = ownerId;
            Q = coord.q;
            R = coord.r;
            EdgeIndex = edgeIndex;
            Hp = hp;
            IsGate = isGate;
        }

        public HexCoord Coord => new HexCoord(Q, R);
        public WallEdgeKey Key => new WallEdgeKey(Coord, EdgeIndex);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer)
            where T : IReaderWriter
        {
            serializer.SerializeValue(ref OwnerId);
            serializer.SerializeValue(ref Q);
            serializer.SerializeValue(ref R);
            serializer.SerializeValue(ref EdgeIndex);
            serializer.SerializeValue(ref Hp);
            serializer.SerializeValue(ref IsGate);
        }

        public bool Equals(NetLandWallState other)
        {
            return OwnerId == other.OwnerId &&
                   Q == other.Q &&
                   R == other.R &&
                   EdgeIndex == other.EdgeIndex &&
                   Hp.Equals(other.Hp) &&
                   IsGate == other.IsGate;
        }

        public override bool Equals(object obj)
        {
            return obj is NetLandWallState other && Equals(other);
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(OwnerId, Q, R, EdgeIndex, Hp, IsGate);
        }
    }

    /// <summary>
    /// Server-authoritative per-player hex ownership with replicated owner-coloured overlays.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class NetLandManager : NetworkBehaviour
    {
        public const int DefaultGoldCost = 10;
        public const int DefaultWoodCost = 10;

        private const float OverlayAlpha = 0.58f;
        private const float OverlayRadiusScale = 0.96f;
        private const float OverlayHeightOffset = 0.03f;
        private const float ZoneOutlineWidth = 0.75f;
        private const float ZoneOutlineHeightOffset = 0.08f;

        private static readonly Color[] OwnerColors =
        {
            new Color(0.95f, 0.25f, 0.25f),
            new Color(0.20f, 0.50f, 0.98f),
            new Color(0.98f, 0.82f, 0.18f),
            new Color(0.86f, 0.25f, 0.90f),
            new Color(0.15f, 0.85f, 0.88f),
            new Color(1.00f, 0.52f, 0.14f),
            new Color(0.40f, 0.85f, 0.25f),
            new Color(0.52f, 0.30f, 0.92f),
            new Color(1.00f, 0.45f, 0.68f),
            new Color(0.10f, 0.62f, 0.58f),
            new Color(0.65f, 0.42f, 0.22f),
            new Color(0.20f, 0.28f, 0.65f),
            new Color(0.58f, 0.65f, 0.18f),
            new Color(0.70f, 0.16f, 0.32f),
            new Color(0.45f, 0.92f, 0.68f),
            new Color(0.55f, 0.60f, 0.72f),
            new Color(0.92f, 0.68f, 0.36f),
            new Color(0.72f, 0.40f, 0.95f),
            new Color(0.97f, 0.48f, 0.42f),
            new Color(0.22f, 0.72f, 0.85f)
        };

        [SerializeField] private HexGridManager hexGrid;
        [SerializeField, Min(0)] private int goldCost = DefaultGoldCost;
        [SerializeField, Min(0)] private int woodCost = DefaultWoodCost;
        [SerializeField, Min(1f)] private float wallMaxHp = 100f;
        [SerializeField, Min(1f)] private float gateMaxHp = 150f;
        [SerializeField, Min(0)] private int repairWoodCost = 5;
        [SerializeField, Min(0.1f)] private float repairRange = 3.5f;

        private NetworkList<NetLandHexState> _ownedHexes;
        private NetworkList<NetLandGateState> _gateStates;
        private NetworkList<NetLandHouseState> _houseStates;
        private NetworkList<NetLandWallState> _wallStates;
        private readonly Dictionary<HexCoord, NetLandHexState> _ownership = new();
        private readonly Dictionary<ulong, WallEdgeKey> _gateKeys = new();
        private readonly Dictionary<ulong, HexCoord> _houseCenters = new();
        private readonly Dictionary<ulong, Dictionary<WallEdgeKey, NetLandWallState>> _wallStatesByOwner = new();
        private readonly HashSet<ulong> _warnedNoGateOwners = new();
        private readonly Dictionary<int, Material> _overlayMaterials = new();
        private readonly Dictionary<int, Material> _zoneMaterials = new();
        private readonly List<Mesh> _overlayMeshes = new();
        private readonly List<NetWildMonster.WallSegment2D> _movementWallSegments =
            new List<NetWildMonster.WallSegment2D>();
        private GameObject _overlayRoot;
        private GameObject _zoneRoot;
        private bool _suppressGateRefresh;
        private bool _suppressWallRefresh;

        public event Action LandStateChanged;
        public event Action LandStateCleared;
        public event Action WallStateChanged;

        public int GoldCost => goldCost;
        public int WoodCost => woodCost;

        private void Awake()
        {
            _ownedHexes = new NetworkList<NetLandHexState>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);
            _gateStates = new NetworkList<NetLandGateState>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);
            _houseStates = new NetworkList<NetLandHouseState>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);
            _wallStates = new NetworkList<NetLandWallState>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);
            ResolveGrid();
        }

        public override void OnNetworkSpawn()
        {
            ResolveGrid();
            if (IsServer)
            {
                if (_ownedHexes.Count > 0)
                {
                    _ownedHexes.Clear();
                }

                if (_gateStates.Count > 0)
                {
                    _gateStates.Clear();
                }

                if (_houseStates.Count > 0)
                {
                    _houseStates.Clear();
                }

                if (_wallStates.Count > 0)
                {
                    _wallStates.Clear();
                }
            }

            _ownedHexes.OnListChanged += HandleOwnedHexesChanged;
            _gateStates.OnListChanged += HandleGateStatesChanged;
            _houseStates.OnListChanged += HandleHouseStatesChanged;
            _wallStates.OnListChanged += HandleWallStatesChanged;
            _warnedNoGateOwners.Clear();
            RefreshHouseStates();
            RefreshWallStates();
            RefreshState();
            RebuildZoneOutlines();
        }

        public override void OnNetworkDespawn()
        {
            if (_ownedHexes != null)
            {
                _ownedHexes.OnListChanged -= HandleOwnedHexesChanged;
            }

            if (_gateStates != null)
            {
                _gateStates.OnListChanged -= HandleGateStatesChanged;
            }

            if (_houseStates != null)
            {
                _houseStates.OnListChanged -= HandleHouseStatesChanged;
            }

            if (_wallStates != null)
            {
                _wallStates.OnListChanged -= HandleWallStatesChanged;
            }

            LandStateCleared?.Invoke();
            _ownership.Clear();
            _gateKeys.Clear();
            _houseCenters.Clear();
            _wallStatesByOwner.Clear();
            _warnedNoGateOwners.Clear();
            DestroyOverlays();
            DestroyZoneOutlines();
        }

        public override void OnDestroy()
        {
            DestroyOverlays();
            DestroyZoneOutlines();
            foreach (KeyValuePair<int, Material> entry in _overlayMaterials)
            {
                DestroyRuntimeObject(entry.Value);
            }

            _overlayMaterials.Clear();
            foreach (KeyValuePair<int, Material> entry in _zoneMaterials)
            {
                DestroyRuntimeObject(entry.Value);
            }

            _zoneMaterials.Clear();
            base.OnDestroy();
        }

        /// <summary>
        /// Returns whether the supplied world position maps to a hex in the generated grid.
        /// </summary>
        public bool TryGetHexAt(Vector3 worldPosition, out HexCoord coord)
        {
            coord = default;
            if (hexGrid == null)
            {
                return false;
            }

            coord = hexGrid.WorldToHex(worldPosition);
            return hexGrid.Tiles.ContainsKey(coord);
        }

        /// <summary>
        /// Server-only check used by house placement before any resource is charged or object spawned.
        /// </summary>
        public bool CanClaimHexForHouse(ulong ownerId, HexCoord coord, out string rejection)
        {
            rejection = null;
            if (!IsServer || !IsSpawned)
            {
                rejection = "the land manager is not running on the server.";
                return false;
            }

            if (hexGrid == null)
            {
                rejection = "the hex grid is not available on the server.";
                return false;
            }

            if (!hexGrid.Tiles.ContainsKey(coord))
            {
                rejection = $"the house hex {coord} is outside the playable grid.";
                return false;
            }

            if (_ownership.TryGetValue(coord, out NetLandHexState existing) && existing.OwnerId != ownerId)
            {
                rejection = $"hex {coord} is already owned by player {existing.OwnerId}.";
                return false;
            }

            return NetLandRules.TryValidateHousePlacement(
                coord,
                ownerId,
                CountOwnedBy(ownerId),
                ValidateTileExists,
                hexGrid.NeighborDirections,
                _houseCenters,
                out rejection);
        }

        /// <summary>
        /// Server-only: claims the house hex for free and publishes its reserved radius.
        /// Existing land owned by the same player is kept.
        /// </summary>
        public bool ClaimHexForHouse(ulong ownerId, HexCoord coord, out string rejection)
        {
            if (!CanClaimHexForHouse(ownerId, coord, out rejection))
            {
                return false;
            }

            if (_houseCenters.TryGetValue(ownerId, out HexCoord existingHouse) && existingHouse.Equals(coord))
            {
                return true;
            }

            int colorIndex = GetOrAssignColorIndex(ownerId);
            if (!_ownership.ContainsKey(coord))
            {
                var ownedState = new NetLandHexState(coord, ownerId, colorIndex);
                _ownedHexes.Add(ownedState);
                _ownership[coord] = ownedState;
            }

            _houseStates.Add(new NetLandHouseState(ownerId, coord, colorIndex));
            _houseCenters[ownerId] = coord;
            Debug.Log(
                $"[NetLand] House placement claimed hex {coord} for player {ownerId} for free " +
                $"with a reserve radius of {NetLandRules.HouseReserveRadius} hexes.");
            return true;
        }

        /// <summary>
        /// Server-only: buys the hex beneath the player's standing position from their clan store.
        /// </summary>
        public bool TryBuyStandingHex(
            ulong buyerId,
            Vector3 standingPosition,
            NetResourceGatherer gatherer,
            out string rejection)
        {
            if (hexGrid == null)
            {
                return RejectBuy(buyerId, "the hex grid is not available on the server.", out rejection);
            }

            HexCoord coord = hexGrid.WorldToHex(standingPosition);
            return TryBuyHex(buyerId, coord, gatherer, out rejection);
        }

        /// <summary>
        /// Server-only: validates ownership, adjacency, and payment before adding a bought hex.
        /// </summary>
        public bool TryBuyHex(
            ulong buyerId,
            HexCoord coord,
            NetResourceGatherer gatherer,
            out string rejection)
        {
            rejection = null;
            if (!IsServer || !IsSpawned)
            {
                return RejectBuy(buyerId, "the land manager is not running on the server.", out rejection);
            }

            if (hexGrid == null)
            {
                return RejectBuy(buyerId, "the hex grid is not available on the server.", out rejection);
            }

            if (!NetLandRules.TryValidatePurchase(
                    coord,
                    buyerId,
                    CountOwnedBy(buyerId),
                    ValidateTileExists,
                    GetOwnerOrNull,
                    neighbor => IsOwnedBy(neighbor, buyerId),
                    hexGrid.NeighborDirections,
                    _houseCenters,
                    out string ruleRejection))
            {
                return RejectBuy(buyerId, ruleRejection, out rejection);
            }

            if (!ResourceCosts.AreNonNegative(goldCost, woodCost))
            {
                return RejectBuy(
                    buyerId,
                    $"the server's land cost is invalid ({goldCost} Gold and {woodCost} Wood).",
                    out rejection);
            }

            if (gatherer == null || !gatherer.IsSpawned ||
                NetPlayerIdentity.ResolveOwnerKey(gatherer) != buyerId)
            {
                return RejectBuy(
                    buyerId,
                    "your player's clan store could not be verified on the server.",
                    out rejection);
            }

            if (!gatherer.TrySpendClanStore(goldCost, woodCost, out string fundsReason))
            {
                return RejectBuy(buyerId, fundsReason, out rejection);
            }

            int colorIndex = GetOrAssignColorIndex(buyerId);
            var purchasedState = new NetLandHexState(coord, buyerId, colorIndex);
            _ownedHexes.Add(purchasedState);
            _ownership[coord] = purchasedState;
            Debug.Log(
                $"[NetLand] Player {buyerId} bought hex {coord} for {goldCost} Gold and {woodCost} Wood " +
                "from their clan store.");
            return true;
        }

        /// <summary>
        /// Gets the replicated owner of a hex, if any.
        /// </summary>
        public bool TryGetOwner(HexCoord coord, out ulong ownerId)
        {
            if (_ownership.TryGetValue(coord, out NetLandHexState state))
            {
                ownerId = state.OwnerId;
                return true;
            }

            ownerId = 0;
            return false;
        }

        /// <summary>
        /// Copies all land owner ids currently present in replicated ownership.
        /// </summary>
        public void CopyOwnerIds(List<ulong> owners)
        {
            if (owners == null)
            {
                return;
            }

            owners.Clear();
            if (_ownedHexes == null)
            {
                return;
            }

            var seen = new HashSet<ulong>();
            for (int i = 0; i < _ownedHexes.Count; i++)
            {
                ulong ownerId = _ownedHexes[i].OwnerId;
                if (seen.Add(ownerId))
                {
                    owners.Add(ownerId);
                }
            }
        }

        /// <summary>
        /// Gets the replicated gate edge selected for one owner, if any.
        /// </summary>
        public bool TryGetGateKey(ulong ownerId, out WallEdgeKey gateKey)
        {
            if (_gateKeys.TryGetValue(ownerId, out gateKey))
            {
                return true;
            }

            gateKey = default;
            return false;
        }

        /// <summary>
        /// Gets the replicated HP of one owner's perimeter wall or gate segment.
        /// </summary>
        public bool TryGetWallHp(ulong ownerId, WallEdgeKey key, out float hp)
        {
            if (_wallStatesByOwner.TryGetValue(ownerId, out Dictionary<WallEdgeKey, NetLandWallState> ownerStates) &&
                ownerStates.TryGetValue(key, out NetLandWallState state))
            {
                hp = state.Hp;
                return true;
            }

            hp = 0f;
            return false;
        }

        /// <summary>
        /// Server-only: returns whether a movement from start to end crosses any player's intact wall or gate.
        /// </summary>
        public bool ServerIsMovementBlockedByWall(Vector3 start, Vector3 end)
        {
            if (!IsServer || !IsSpawned || hexGrid == null)
            {
                return false;
            }

            NetWildMonster.CollectActiveWallSegments(this, hexGrid, _movementWallSegments);
            return NetWildMonster.IsPathBlockedByWalls(_movementWallSegments, start, end);
        }

        /// <summary>
        /// Server-only: damages one intact owner segment, destroying it at zero HP.
        /// </summary>
        public bool DamageSegment(ulong ownerId, WallEdgeKey key, float amount)
        {
            if (!IsServer || !IsSpawned || !key.IsNormalized ||
                !PerimeterDefenseRules.IsValidDamageAmount(amount))
            {
                return false;
            }

            int index = FindWallStateIndex(ownerId, key);
            if (index < 0)
            {
                return false;
            }

            NetLandWallState state = _wallStates[index];
            if (state.Hp <= 0f)
            {
                return false;
            }

            state.Hp = PerimeterDefenseRules.CalculateHpAfterDamage(state.Hp, amount);
            if (state.Hp <= 0f)
            {
                state.Hp = 0f;
            }

            _wallStates.Set(index, state, true);
            return true;
        }

        /// <summary>
        /// Server-only: repairs the owner's nearest damaged or destroyed segment in range for Wood from their bag.
        /// </summary>
        public bool TryRepairNearestSegment(ulong ownerId, Vector3 position, NetResourceGatherer gatherer)
        {
            if (!IsServer || !IsSpawned || hexGrid == null)
            {
                return false;
            }

            if (gatherer == null || !gatherer.IsSpawned ||
                NetPlayerIdentity.ResolveOwnerKey(gatherer) != ownerId)
            {
                return false;
            }

            var segments = new List<PerimeterSegmentState>();
            BuildOwnerSegmentStates(ownerId, segments);
            if (!PerimeterDefenseRules.TrySelectNearestRepair(
                    position,
                    repairRange,
                    segments,
                    wallMaxHp,
                    gateMaxHp,
                    out PerimeterSegmentState best))
            {
                return false;
            }

            int index = FindWallStateIndex(ownerId, best.Key);
            if (index < 0)
            {
                return false;
            }

            if (repairWoodCost > 0 && !gatherer.TrySpend(ItemIds.Wood, repairWoodCost))
            {
                Debug.LogWarning($"Not enough Wood to repair. Required: {repairWoodCost}.", this);
                return false;
            }

            NetLandWallState state = _wallStates[index];
            state.IsGate = best.IsGate;
            state.Hp = PerimeterDefenseRules.GetMaxHp(state.IsGate, wallMaxHp, gateMaxHp);
            _wallStates.Set(index, state, true);
            return true;
        }

        /// <summary>
        /// Server-only: damages the nearest intact segment owned by another player in melee range.
        /// </summary>
        public bool TryDamageNearestEnemyWall(ulong attackerId, Vector3 origin, Vector3 forward, float amount)
        {
            if (!IsServer || !IsSpawned || hexGrid == null ||
                !PerimeterDefenseRules.IsValidDamageAmount(amount))
            {
                return false;
            }

            HashSet<HexCoord> outsideHexes =
                LandPurchaseRules.FindOutsideHexes(hexGrid.Tiles, hexGrid.NeighborDirections);
            var owners = new List<ulong>();
            CopyOwnerIds(owners);
            owners.Sort();

            bool found = false;
            ulong bestOwner = 0;
            WallEdgeKey bestKey = default;
            float bestDistanceSquared = NetCombatRules.AttackRange * NetCombatRules.AttackRange;
            var exposedKeys = new List<WallEdgeKey>();
            var validGateKeys = new HashSet<WallEdgeKey>();
            for (int i = 0; i < owners.Count; i++)
            {
                ulong ownerId = owners[i];
                if (ownerId == attackerId)
                {
                    continue;
                }

                NetLandWallRules.BuildOwnerPerimeter(
                    hexGrid.Tiles,
                    hexGrid.NeighborDirections,
                    ownerId,
                    outsideHexes,
                    exposedKeys,
                    validGateKeys);
                for (int j = 0; j < exposedKeys.Count; j++)
                {
                    WallEdgeKey key = exposedKeys[j];
                    if (!TryGetWallHp(ownerId, key, out float hp) || hp <= 0f)
                    {
                        continue;
                    }

                    TerritoryGeometry.GetHexEdgeGeometry(
                        hexGrid.HexToWorld(key.Hex),
                        hexGrid.HexRadius,
                        key.EdgeIndex,
                        out Vector3 start,
                        out Vector3 end,
                        out _,
                        out _);
                    Vector3 target = TerritoryGeometry.ClosestPointOnSegmentXZ(origin, start, end);
                    Vector3 toTarget = target - origin;
                    toTarget.y = 0f;
                    float distanceSquared = toTarget.sqrMagnitude;
                    if (distanceSquared > bestDistanceSquared)
                    {
                        continue;
                    }

                    if (!IsInFront(forward, toTarget))
                    {
                        continue;
                    }

                    if (found && distanceSquared >= bestDistanceSquared)
                    {
                        continue;
                    }

                    found = true;
                    bestOwner = ownerId;
                    bestKey = key;
                    bestDistanceSquared = distanceSquared;
                }
            }

            return found && DamageSegment(bestOwner, bestKey, amount);
        }

        /// <summary>
        /// Gets the palette colour used for a server-assigned colour slot.
        /// </summary>
        public static Color GetOwnerColor(int colorIndex)
        {
            return OwnerColors[PositiveModulo(colorIndex, OwnerColors.Length)];
        }

        private bool RejectBuy(ulong buyerId, string reason, out string rejection)
        {
            rejection = reason;
            Debug.LogWarning($"[NetLand] Buy rejected for player {buyerId}: {reason}", this);
            return false;
        }

        private bool IsOwnedBy(HexCoord coord, ulong ownerId)
        {
            return _ownership.TryGetValue(coord, out NetLandHexState state) && state.OwnerId == ownerId;
        }

        private bool ValidateTileExists(HexCoord coord)
        {
            return hexGrid != null && hexGrid.Tiles.ContainsKey(coord);
        }

        private ulong? GetOwnerOrNull(HexCoord coord)
        {
            return _ownership.TryGetValue(coord, out NetLandHexState state) ? state.OwnerId : (ulong?)null;
        }

        /// <summary>
        /// Gets the number of replicated hexes owned by the given player.
        /// </summary>
        public int CountOwnedBy(ulong ownerId)
        {
            if (_ownedHexes == null)
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < _ownedHexes.Count; i++)
            {
                if (_ownedHexes[i].OwnerId == ownerId)
                {
                    count++;
                }
            }

            return count;
        }

        public int GetOwnedHexCount(ulong ownerId)
        {
            return CountOwnedBy(ownerId);
        }

        private int GetOrAssignColorIndex(ulong ownerId)
        {
            for (int i = 0; i < _ownedHexes.Count; i++)
            {
                if (_ownedHexes[i].OwnerId == ownerId)
                {
                    return _ownedHexes[i].ColorIndex;
                }
            }

            var used = new bool[OwnerColors.Length];
            for (int i = 0; i < _ownedHexes.Count; i++)
            {
                int existingColor = _ownedHexes[i].ColorIndex;
                if (existingColor >= 0 && existingColor < used.Length)
                {
                    used[existingColor] = true;
                }
            }

            for (int i = 0; i < used.Length; i++)
            {
                if (!used[i])
                {
                    return i;
                }
            }

            int fallback = PositiveModulo((int)(ownerId % (ulong)OwnerColors.Length), OwnerColors.Length);
            Debug.LogWarning(
                $"[NetLand] More land owners than the {OwnerColors.Length} palette colours; " +
                $"player {ownerId} reuses colour slot {fallback}.",
                this);
            return fallback;
        }

        private void HandleOwnedHexesChanged(NetworkListEvent<NetLandHexState> changeEvent)
        {
            RefreshState();
            if (IsServer)
            {
                ServerRebuildGates();
                ServerRebuildWallStates();
            }
        }

        private void HandleGateStatesChanged(NetworkListEvent<NetLandGateState> changeEvent)
        {
            if (_suppressGateRefresh)
            {
                return;
            }

            RefreshState();
        }

        private void HandleHouseStatesChanged(NetworkListEvent<NetLandHouseState> changeEvent)
        {
            RefreshHouseStates();
            RebuildZoneOutlines();
        }

        private void HandleWallStatesChanged(NetworkListEvent<NetLandWallState> changeEvent)
        {
            if (_suppressWallRefresh)
            {
                return;
            }

            RefreshWallStates();
            WallStateChanged?.Invoke();
        }

        private void RefreshWallStates()
        {
            _wallStatesByOwner.Clear();
            if (_wallStates == null)
            {
                return;
            }

            for (int i = 0; i < _wallStates.Count; i++)
            {
                NetLandWallState state = _wallStates[i];
                if (!state.Key.IsNormalized)
                {
                    continue;
                }

                if (!_wallStatesByOwner.TryGetValue(state.OwnerId, out Dictionary<WallEdgeKey, NetLandWallState> ownerStates))
                {
                    ownerStates = new Dictionary<WallEdgeKey, NetLandWallState>();
                    _wallStatesByOwner[state.OwnerId] = ownerStates;
                }

                ownerStates[state.Key] = state;
            }
        }

        private void RefreshHouseStates()
        {
            _houseCenters.Clear();
            if (_houseStates == null)
            {
                return;
            }

            for (int i = 0; i < _houseStates.Count; i++)
            {
                NetLandHouseState state = _houseStates[i];
                _houseCenters[state.OwnerId] = state.Coord;
            }
        }

        private void RefreshState()
        {
            ResolveGrid();
            _ownership.Clear();
            for (int i = 0; i < _ownedHexes.Count; i++)
            {
                NetLandHexState state = _ownedHexes[i];
                _ownership[state.Coord] = state;
            }

            _gateKeys.Clear();
            for (int i = 0; i < _gateStates.Count; i++)
            {
                NetLandGateState gateState = _gateStates[i];
                if (gateState.EdgeIndex < 0 || gateState.EdgeIndex >= WallEdgeKey.EdgeCount)
                {
                    continue;
                }

                _gateKeys[gateState.OwnerId] = gateState.Key;
            }

            SyncGridOwnership();
            RebuildOverlays();
            LandStateChanged?.Invoke();
        }

        private void ServerRebuildGates()
        {
            if (!IsServer || hexGrid == null)
            {
                return;
            }

            HashSet<HexCoord> outsideHexes =
                LandPurchaseRules.FindOutsideHexes(hexGrid.Tiles, hexGrid.NeighborDirections);
            var owners = new List<ulong>();
            CopyOwnerIds(owners);
            owners.Sort();

            var currentIndices = new Dictionary<ulong, int>();
            for (int i = 0; i < _gateStates.Count; i++)
            {
                currentIndices[_gateStates[i].OwnerId] = i;
            }

            var desired = new Dictionary<ulong, WallEdgeKey>();
            var exposedKeys = new List<WallEdgeKey>();
            var validGateKeys = new HashSet<WallEdgeKey>();
            for (int i = 0; i < owners.Count; i++)
            {
                ulong ownerId = owners[i];
                NetLandWallRules.BuildOwnerPerimeter(
                    hexGrid.Tiles,
                    hexGrid.NeighborDirections,
                    ownerId,
                    outsideHexes,
                    exposedKeys,
                    validGateKeys);

                bool hasCurrent = currentIndices.TryGetValue(ownerId, out int currentIndex);
                WallEdgeKey currentKey = default;
                if (hasCurrent)
                {
                    currentKey = _gateStates[currentIndex].Key;
                }

                if (NetLandWallRules.SelectGateKey(
                        hasCurrent,
                        currentKey,
                        exposedKeys,
                        validGateKeys,
                        out WallEdgeKey gateKey))
                {
                    desired[ownerId] = gateKey;
                    _warnedNoGateOwners.Remove(ownerId);
                    if (hasCurrent && !currentKey.Equals(gateKey))
                    {
                        Debug.Log($"[NetLand] Gate for player {ownerId} moved from {currentKey} to {gateKey}.");
                    }
                }
                else if (_warnedNoGateOwners.Add(ownerId))
                {
                    string reason = exposedKeys.Count == 0
                        ? "the player has no exposed perimeter edges."
                        : "no exposed edge faces an unowned exterior hex; edges facing other players or the map boundary are not valid.";
                    Debug.LogWarning(
                        $"[NetLand] Player {ownerId} has land but no valid gate edge: {reason} No gate placed.",
                        this);
                }
            }

            bool changed = false;
            _suppressGateRefresh = true;
            try
            {
                for (int i = _gateStates.Count - 1; i >= 0; i--)
                {
                    if (!desired.ContainsKey(_gateStates[i].OwnerId))
                    {
                        _gateStates.RemoveAt(i);
                        changed = true;
                    }
                }

                foreach (KeyValuePair<ulong, WallEdgeKey> entry in desired)
                {
                    var next = new NetLandGateState(entry.Key, entry.Value.Hex, entry.Value.EdgeIndex);
                    int index = FindGateStateIndex(entry.Key);
                    if (index < 0)
                    {
                        _gateStates.Add(next);
                        changed = true;
                    }
                    else if (!_gateStates[index].Equals(next))
                    {
                        _gateStates.Set(index, next, true);
                        changed = true;
                    }
                }
            }
            finally
            {
                _suppressGateRefresh = false;
            }

            if (changed)
            {
                RefreshState();
            }
        }

        private int FindGateStateIndex(ulong ownerId)
        {
            for (int i = 0; i < _gateStates.Count; i++)
            {
                if (_gateStates[i].OwnerId == ownerId)
                {
                    return i;
                }
            }

            return -1;
        }

        private int FindWallStateIndex(ulong ownerId, WallEdgeKey key)
        {
            if (_wallStates == null)
            {
                return -1;
            }

            for (int i = 0; i < _wallStates.Count; i++)
            {
                NetLandWallState state = _wallStates[i];
                if (state.OwnerId == ownerId &&
                    state.Q == key.Hex.q &&
                    state.R == key.Hex.r &&
                    state.EdgeIndex == key.EdgeIndex)
                {
                    return i;
                }
            }

            return -1;
        }

        private void BuildOwnerSegmentStates(ulong ownerId, List<PerimeterSegmentState> segments)
        {
            segments.Clear();
            if (hexGrid == null)
            {
                return;
            }

            HashSet<HexCoord> outsideHexes =
                LandPurchaseRules.FindOutsideHexes(hexGrid.Tiles, hexGrid.NeighborDirections);
            var exposedKeys = new List<WallEdgeKey>();
            var validGateKeys = new HashSet<WallEdgeKey>();
            NetLandWallRules.BuildOwnerPerimeter(
                hexGrid.Tiles,
                hexGrid.NeighborDirections,
                ownerId,
                outsideHexes,
                exposedKeys,
                validGateKeys);
            bool hasGate = TryGetGateKey(ownerId, out WallEdgeKey gateKey);
            for (int i = 0; i < exposedKeys.Count; i++)
            {
                WallEdgeKey key = exposedKeys[i];
                bool isGate = hasGate && key.Equals(gateKey);
                float maxHp = PerimeterDefenseRules.GetMaxHp(isGate, wallMaxHp, gateMaxHp);
                float hp = TryGetWallHp(ownerId, key, out float storedHp) ? storedHp : maxHp;
                TerritoryGeometry.GetHexEdgeGeometry(
                    hexGrid.HexToWorld(key.Hex),
                    hexGrid.HexRadius,
                    key.EdgeIndex,
                    out Vector3 start,
                    out Vector3 end,
                    out Vector3 midpoint,
                    out Vector3 outward);
                segments.Add(new PerimeterSegmentState
                {
                    Key = key,
                    IsGate = isGate,
                    Hp = hp,
                    Start = start,
                    End = end,
                    Midpoint = midpoint,
                    Outward = outward
                });
            }
        }

        private void ServerRebuildWallStates()
        {
            if (!IsServer || !IsSpawned || hexGrid == null || _wallStates == null)
            {
                return;
            }

            HashSet<HexCoord> outsideHexes =
                LandPurchaseRules.FindOutsideHexes(hexGrid.Tiles, hexGrid.NeighborDirections);
            var owners = new List<ulong>();
            CopyOwnerIds(owners);
            owners.Sort();

            var desired = new List<NetLandWallState>();
            var desiredKeys = new HashSet<(ulong OwnerId, WallEdgeKey Key)>();
            var exposedKeys = new List<WallEdgeKey>();
            var validGateKeys = new HashSet<WallEdgeKey>();
            for (int i = 0; i < owners.Count; i++)
            {
                ulong ownerId = owners[i];
                NetLandWallRules.BuildOwnerPerimeter(
                    hexGrid.Tiles,
                    hexGrid.NeighborDirections,
                    ownerId,
                    outsideHexes,
                    exposedKeys,
                    validGateKeys);
                bool hasGate = TryGetGateKey(ownerId, out WallEdgeKey gateKey);
                _wallStatesByOwner.TryGetValue(
                    ownerId,
                    out Dictionary<WallEdgeKey, NetLandWallState> existingStates);
                for (int j = 0; j < exposedKeys.Count; j++)
                {
                    WallEdgeKey key = exposedKeys[j];
                    bool isGate = hasGate && key.Equals(gateKey);
                    float maxHp = PerimeterDefenseRules.GetMaxHp(isGate, wallMaxHp, gateMaxHp);
                    float hp = maxHp;
                    if (existingStates != null &&
                        existingStates.TryGetValue(key, out NetLandWallState oldState))
                    {
                        hp = PerimeterDefenseRules.GetRestoredHp(
                            oldState.Hp,
                            oldState.IsGate,
                            isGate,
                            wallMaxHp,
                            gateMaxHp,
                            maxHp);
                    }

                    desired.Add(new NetLandWallState(ownerId, key.Hex, key.EdgeIndex, hp, isGate));
                    desiredKeys.Add((ownerId, key));
                }
            }

            bool changed = false;
            _suppressWallRefresh = true;
            try
            {
                for (int i = _wallStates.Count - 1; i >= 0; i--)
                {
                    NetLandWallState state = _wallStates[i];
                    if (!desiredKeys.Contains((state.OwnerId, state.Key)))
                    {
                        _wallStates.RemoveAt(i);
                        changed = true;
                    }
                }

                for (int i = 0; i < desired.Count; i++)
                {
                    NetLandWallState next = desired[i];
                    int index = FindWallStateIndex(next.OwnerId, next.Key);
                    if (index < 0)
                    {
                        _wallStates.Add(next);
                        changed = true;
                    }
                    else if (!_wallStates[index].Equals(next))
                    {
                        _wallStates.Set(index, next, true);
                        changed = true;
                    }
                }
            }
            finally
            {
                _suppressWallRefresh = false;
            }

            if (changed)
            {
                RefreshWallStates();
                WallStateChanged?.Invoke();
            }
        }

        private static bool IsInFront(Vector3 forward, Vector3 toTarget)
        {
            toTarget.y = 0f;
            if (toTarget.sqrMagnitude <= 0.0001f)
            {
                return true;
            }

            forward.y = 0f;
            if (forward.sqrMagnitude <= 0.0001f)
            {
                return true;
            }

            return Vector3.Dot(forward.normalized, toTarget.normalized) > NetCombatRules.AttackFacingDotMin;
        }

        private void SyncGridOwnership()
        {
            if (hexGrid == null)
            {
                return;
            }

            foreach (KeyValuePair<HexCoord, HexTileData> entry in hexGrid.Tiles)
            {
                entry.Value.IsOwned = false;
                entry.Value.OwnerId = 0;
            }

            for (int i = 0; i < _ownedHexes.Count; i++)
            {
                NetLandHexState state = _ownedHexes[i];
                if (hexGrid.Tiles.TryGetValue(state.Coord, out HexTileData tile))
                {
                    tile.IsOwned = true;
                    tile.OwnerId = state.OwnerId;
                }
            }
        }

        private void RebuildOverlays()
        {
            DestroyOverlays();
            if (hexGrid == null || _ownedHexes.Count == 0)
            {
                return;
            }

            var groups = new SortedDictionary<int, List<NetLandHexState>>();
            for (int i = 0; i < _ownedHexes.Count; i++)
            {
                NetLandHexState state = _ownedHexes[i];
                if (!groups.TryGetValue(state.ColorIndex, out List<NetLandHexState> group))
                {
                    group = new List<NetLandHexState>();
                    groups.Add(state.ColorIndex, group);
                }

                group.Add(state);
            }

            _overlayRoot = new GameObject("Net Land Overlays");
            foreach (KeyValuePair<int, List<NetLandHexState>> entry in groups)
            {
                Mesh mesh = BuildOverlayMesh(entry.Value);
                _overlayMeshes.Add(mesh);

                var overlay = new GameObject($"Owner Colour {entry.Key}");
                overlay.transform.SetParent(_overlayRoot.transform, false);

                MeshFilter filter = overlay.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;

                MeshRenderer renderer = overlay.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = GetOverlayMaterial(entry.Key);
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }

        private Mesh BuildOverlayMesh(List<NetLandHexState> states)
        {
            var vertices = new List<Vector3>(states.Count * 7);
            var triangles = new List<int>(states.Count * 18);
            float radius = hexGrid.HexRadius * OverlayRadiusScale;
            float height = HexGridManager.RegionGroundY + OverlayHeightOffset;

            for (int i = 0; i < states.Count; i++)
            {
                Vector3 center = hexGrid.HexToWorld(states[i].Coord);
                center.y = height;
                int centerIndex = vertices.Count;
                vertices.Add(center);

                for (int edge = 0; edge < 6; edge++)
                {
                    float angle = edge * 60f * Mathf.Deg2Rad;
                    vertices.Add(new Vector3(
                        center.x + Mathf.Cos(angle) * radius,
                        height,
                        center.z + Mathf.Sin(angle) * radius));
                }

                for (int edge = 0; edge < 6; edge++)
                {
                    int current = centerIndex + 1 + edge;
                    int next = centerIndex + 1 + ((edge + 1) % 6);
                    triangles.Add(centerIndex);
                    triangles.Add(next);
                    triangles.Add(current);
                }
            }

            var mesh = new Mesh
            {
                name = "Net Land Hex Overlay"
            };
            if (vertices.Count > ushort.MaxValue)
            {
                mesh.indexFormat = IndexFormat.UInt32;
            }

            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private Material GetOverlayMaterial(int colorIndex)
        {
            if (_overlayMaterials.TryGetValue(colorIndex, out Material existing))
            {
                return existing;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Unlit/Color")
                ?? Shader.Find("Sprites/Default");
            var material = new Material(shader)
            {
                name = $"Net Land Owner {colorIndex}"
            };

            Color color = GetOwnerColor(colorIndex);
            color.a = OverlayAlpha;
            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", color);
            }

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", color);
            }

            if (shader.name.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal))
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.SetFloat("_Cull", (float)CullMode.Off);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.SetOverrideTag("RenderType", "Transparent");
                material.renderQueue = (int)RenderQueue.Transparent;
            }

            _overlayMaterials.Add(colorIndex, material);
            return material;
        }

        private void DestroyOverlays()
        {
            if (_overlayRoot != null)
            {
                _overlayRoot.SetActive(false);
                DestroyRuntimeObject(_overlayRoot);
                _overlayRoot = null;
            }

            for (int i = 0; i < _overlayMeshes.Count; i++)
            {
                DestroyRuntimeObject(_overlayMeshes[i]);
            }

            _overlayMeshes.Clear();
        }

        private void RebuildZoneOutlines()
        {
            DestroyZoneOutlines();
            if (hexGrid == null || _houseStates == null || _houseStates.Count == 0)
            {
                return;
            }

            float height = HexGridManager.RegionGroundY + ZoneOutlineHeightOffset;
            for (int i = 0; i < _houseStates.Count; i++)
            {
                NetLandHouseState house = _houseStates[i];
                if (!hexGrid.Tiles.ContainsKey(house.Coord))
                {
                    continue;
                }

                List<Vector3> positions = BuildZoneOutlinePositions(house.Coord, height);
                if (positions.Count < 3)
                {
                    continue;
                }

                if (_zoneRoot == null)
                {
                    _zoneRoot = new GameObject("Net House Reserve Zones");
                }

                var zoneObject = new GameObject($"House Reserve {house.OwnerId}");
                zoneObject.transform.SetParent(_zoneRoot.transform, false);

                LineRenderer line = zoneObject.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.loop = true;
                line.positionCount = positions.Count;
                line.SetPositions(positions.ToArray());
                line.widthMultiplier = ZoneOutlineWidth;
                line.alignment = LineAlignment.View;
                line.textureMode = LineTextureMode.Stretch;
                line.numCornerVertices = 2;
                line.numCapVertices = 2;
                line.shadowCastingMode = ShadowCastingMode.Off;
                line.receiveShadows = false;
                line.sharedMaterial = GetZoneMaterial(house.ColorIndex);

                Color color = GetOwnerColor(house.ColorIndex);
                color.a = 1f;
                line.startColor = color;
                line.endColor = color;
            }
        }

        private List<Vector3> BuildZoneOutlinePositions(HexCoord houseCenter, float height)
        {
            var zone = new HashSet<HexCoord>();
            for (int dq = -NetLandRules.HouseReserveRadius; dq <= NetLandRules.HouseReserveRadius; dq++)
            {
                for (int dr = -NetLandRules.HouseReserveRadius; dr <= NetLandRules.HouseReserveRadius; dr++)
                {
                    var coord = new HexCoord(houseCenter.q + dq, houseCenter.r + dr);
                    if (coord.DistanceTo(houseCenter) <= NetLandRules.HouseReserveRadius &&
                        hexGrid.Tiles.ContainsKey(coord))
                    {
                        zone.Add(coord);
                    }
                }
            }

            var points = new List<Vector3>(zone.Count);
            IReadOnlyList<HexCoord> directions = hexGrid.NeighborDirections;
            foreach (HexCoord coord in zone)
            {
                Vector3 tileCenter = hexGrid.HexToWorld(coord);
                for (int edgeIndex = 0; edgeIndex < directions.Count; edgeIndex++)
                {
                    HexCoord direction = directions[edgeIndex];
                    var neighbor = new HexCoord(coord.q + direction.q, coord.r + direction.r);
                    if (zone.Contains(neighbor))
                    {
                        continue;
                    }

                    TerritoryGeometry.GetHexEdgeGeometry(
                        tileCenter,
                        hexGrid.HexRadius,
                        edgeIndex,
                        out Vector3 start,
                        out _,
                        out _,
                        out _);
                    start.y = height;
                    points.Add(start);
                }
            }

            Vector3 zoneCenter = hexGrid.HexToWorld(houseCenter);
            points.Sort((first, second) =>
            {
                float firstAngle = Mathf.Atan2(first.z - zoneCenter.z, first.x - zoneCenter.x);
                float secondAngle = Mathf.Atan2(second.z - zoneCenter.z, second.x - zoneCenter.x);
                int angleComparison = firstAngle.CompareTo(secondAngle);
                if (angleComparison != 0)
                {
                    return angleComparison;
                }

                float firstDistance = (first - zoneCenter).sqrMagnitude;
                float secondDistance = (second - zoneCenter).sqrMagnitude;
                return firstDistance.CompareTo(secondDistance);
            });
            return points;
        }

        private Material GetZoneMaterial(int colorIndex)
        {
            if (_zoneMaterials.TryGetValue(colorIndex, out Material existing))
            {
                return existing;
            }

            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Unlit/Color")
                ?? Shader.Find("Sprites/Default");
            var material = new Material(shader)
            {
                name = $"Net House Reserve {colorIndex}"
            };

            Color color = GetOwnerColor(colorIndex);
            color.a = 1f;
            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", color);
            }

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", color);
            }

            _zoneMaterials.Add(colorIndex, material);
            return material;
        }

        private void DestroyZoneOutlines()
        {
            if (_zoneRoot == null)
            {
                return;
            }

            _zoneRoot.SetActive(false);
            DestroyRuntimeObject(_zoneRoot);
            _zoneRoot = null;
        }

        private void ResolveGrid()
        {
            if (hexGrid == null)
            {
                hexGrid = FindAnyObjectByType<HexGridManager>();
            }
        }

        private static int PositiveModulo(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        private static void DestroyRuntimeObject(UnityEngine.Object value)
        {
            if (value == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(value);
            }
            else
            {
                DestroyImmediate(value);
            }
        }
    }
}
