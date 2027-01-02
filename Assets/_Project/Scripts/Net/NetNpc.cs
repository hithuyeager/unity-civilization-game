using System;
using System.Collections.Generic;
using Civilization.Building;
using Civilization.Clan;
using Civilization.Core;
using Civilization.Monsters;
using Civilization.UI;
using Civilization.World;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace Civilization.Net
{
    /// <summary>
    /// Networked visual/state representation of a house NPC. The server moves
    /// gatherer NPCs straight to resource nodes and delivers to the owner's clan store.
    /// </summary>
    public sealed class NetNpc : NetworkBehaviour
    {
        [SerializeField, Min(0.1f)] private float moveSpeed = 3f;
        [SerializeField, Min(0.1f)] private float gatherSeconds = 1f;
        [SerializeField, Min(0.1f)] private float arrivalDistance = 0.25f;
        [SerializeField, Min(1)] private int gatherAmount = 2;
        [SerializeField, Min(0f)] private float idleSeconds = 2f;

        private const float GuardDetectionRange = 10f;
        private const float GuardLeashRange = 15f;
        private const float GuardAttackRange = 2f;
        private const float GuardAttackDamage = 20f;
        private const float GuardAttackInterval = 1.5f;
        private const float GuardMoveSpeed = 2.5f;
        private const float GuardBaseMaxHp = 100f;
        private const float GuardHpBonusPerClanLevelAbove1 = 0.2f;
        private const float GuardClearance = 0.45f;
        private const float GuardHealFractionPerSecond = 0.05f;
        private const float GuardHealDelaySeconds = 10f;
        private const float GuardKnockoutSeconds = 60f;
        private const float GuardBossRestSeconds = 300f;
        private const string GuardJob = "Guarding Gate";

        private static readonly float[] GuardReturnAngles =
        {
            45f, -45f, 90f, -90f, 135f, -135f, 180f
        };

        public enum GuardMode
        {
            Idle = 0,
            Guarding = 1,
            Chasing = 2,
            Returning = 3,
            Down = 4
        }

        public readonly NetworkVariable<int> NpcId = new NetworkVariable<int>(
            0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<ulong> OwnerId = new NetworkVariable<ulong>(
            0UL, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> IsFemale = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<Vector3> Position = new NetworkVariable<Vector3>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<Vector3> HomePosition = new NetworkVariable<Vector3>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<Quaternion> HomeRotation = new NetworkVariable<Quaternion>(
            Quaternion.identity, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> VisualScale = new NetworkVariable<float>(
            1f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<Color> NpcColor = new NetworkVariable<Color>(
            Color.white, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<FixedString64Bytes> StableId = new NetworkVariable<FixedString64Bytes>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<FixedString64Bytes> DisplayName = new NetworkVariable<FixedString64Bytes>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<FixedString64Bytes> CurrentJob = new NetworkVariable<FixedString64Bytes>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<FixedString64Bytes> GatherItemId = new NetworkVariable<FixedString64Bytes>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> GuardHealth = new NetworkVariable<float>(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<float> GuardMaxHealth = new NetworkVariable<float>(
            0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> GuardIsDown = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<bool> GuardAssigned = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<int> GuardState = new NetworkVariable<int>(
            (int)GuardMode.Idle, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        public readonly NetworkVariable<Quaternion> GuardRotation = new NetworkVariable<Quaternion>(
            Quaternion.identity, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private readonly List<Vector3> _path = new List<Vector3>();
        private string _selectedItemId = NpcHouseGatherResources.DefaultItemId;
        private Renderer _renderer;
        private Material _material;
        private NetworkTransform _networkTransform;
        private ResourceNode _targetNode;
        private ServerPhase _phase = ServerPhase.Waiting;
        private float _timer;
        private int _carriedAmount;
        private string _carriedItemId;
        private NetLandManager _land;
        private HexGridManager _grid;
        private float _groundY;
        private bool _hasGroundY;
        private bool _knownHasGate;
        private WallEdgeKey _knownGateKey;
        private int _knownOwnedCount;
        private bool _territoryDirty;
        private bool _landEventsSubscribed;

        private readonly List<NetWildMonster.WallSegment2D> _guardWallSegments =
            new List<NetWildMonster.WallSegment2D>();
        private GateDefenseSession _guardDefense;
        private string _guardStableId;
        private string _guardIdleJob;
        private Vector3 _guardHomePosition;
        private Quaternion _guardHomeRotation = Quaternion.identity;
        private Vector3 _guardPostPosition;
        private Quaternion _guardPostRotation = Quaternion.identity;
        private bool _guardHasPost;
        private bool _guardAtHomeSet;
        private bool _guardPostDirty = true;
        private bool _guardWallsDirty = true;
        private bool _guardReturning;
        private float _guardCooldownRemaining;
        private int _guardSlotIndex = -1;
        private int _guardClanLevel = 1;
        private NetWildMonster _guardTargetMonster;
        private NetPlayerCombat _guardTargetPlayer;
        private NetVampireRaider _guardTargetVampire;
        private UnitHealthBar _guardHealthBar;
        private Collider[] _guardColliders;
        private bool[] _guardColliderEnabled;

        public GuardMode Mode => (GuardMode)GuardState.Value;
        public int ServerGuardSlotIndex => _guardSlotIndex;

        private enum ServerPhase { Waiting, ToNode, Gathering, ToHome }

        private void Awake()
        {
            _renderer = GetComponent<Renderer>();
        }

        public override void OnNetworkSpawn()
        {
            NpcColor.OnValueChanged += HandleColorChanged;
            Position.OnValueChanged += HandlePositionChanged;
            HomeRotation.OnValueChanged += HandleRotationChanged;
            VisualScale.OnValueChanged += HandleScaleChanged;
            DisplayName.OnValueChanged += HandleDisplayNameChanged;
            GuardHealth.OnValueChanged += HandleGuardHealthChanged;
            GuardMaxHealth.OnValueChanged += HandleGuardMaxHealthChanged;
            GuardIsDown.OnValueChanged += HandleGuardIsDownChanged;
            GuardAssigned.OnValueChanged += HandleGuardAssignedChanged;
            GuardState.OnValueChanged += HandleGuardStateChanged;
            GuardRotation.OnValueChanged += HandleGuardRotationChanged;
            ApplyVisuals();

            if (IsServer)
            {
                _phase = ServerPhase.Waiting;
                _timer = 0f;
                _carriedAmount = 0;
                _carriedItemId = null;
                _targetNode = null;
                _selectedItemId = GetSelectedItemId();
                _path.Clear();
                _land = FindAnyObjectByType<NetLandManager>();
                _grid = FindAnyObjectByType<HexGridManager>();
                SubscribeLandEvents();
                _groundY = transform.position.y;
                _hasGroundY = true;
                _knownHasGate = false;
                _knownGateKey = default;
                _knownOwnedCount = 0;
                _territoryDirty = false;
                if (!IsFemale.Value)
                {
                    InitializeGuardServer();
                }
            }

            if (!IsFemale.Value)
            {
                ApplyGuardPresentation();
            }
        }

        public override void OnNetworkDespawn()
        {
            NpcColor.OnValueChanged -= HandleColorChanged;
            Position.OnValueChanged -= HandlePositionChanged;
            HomeRotation.OnValueChanged -= HandleRotationChanged;
            VisualScale.OnValueChanged -= HandleScaleChanged;
            DisplayName.OnValueChanged -= HandleDisplayNameChanged;
            GuardHealth.OnValueChanged -= HandleGuardHealthChanged;
            GuardMaxHealth.OnValueChanged -= HandleGuardMaxHealthChanged;
            GuardIsDown.OnValueChanged -= HandleGuardIsDownChanged;
            GuardAssigned.OnValueChanged -= HandleGuardAssignedChanged;
            GuardState.OnValueChanged -= HandleGuardStateChanged;
            GuardRotation.OnValueChanged -= HandleGuardRotationChanged;
            UnsubscribeLandEvents();
            if (_guardHealthBar != null)
            {
                _guardHealthBar.Dispose();
                _guardHealthBar = null;
            }
            if (IsServer)
            {
                SetGuardCollidersEnabled(true);
            }
            _guardColliders = null;
            _guardColliderEnabled = null;
            _guardDefense = null;
            _guardTargetMonster = null;
            _guardTargetPlayer = null;
            _guardTargetVampire = null;
            _land = null;
            _grid = null;
            _path.Clear();
            _hasGroundY = false;
        }

        private void Update()
        {
            if (!IsSpawned || !IsServer)
            {
                return;
            }

            if (IsFemale.Value)
            {
                if (IsGatherer())
                {
                    ServerTick();
                }
                return;
            }

            ServerGuardTick();
        }

        private void ServerTick()
        {
            if (!EnsureRoutingReferences() || GuardAssigned.Value)
            {
                return;
            }

            string selectedItemId = GetSelectedItemId();
            if (selectedItemId != _selectedItemId)
            {
                _selectedItemId = selectedItemId;
                if (_carriedAmount <= 0 &&
                    (_phase == ServerPhase.Waiting ||
                     _phase == ServerPhase.ToNode ||
                     _phase == ServerPhase.Gathering))
                {
                    StartTrip();
                    return;
                }
            }

            if (TerritoryChanged() &&
                (_phase == ServerPhase.ToNode || _phase == ServerPhase.ToHome))
            {
                Replan();
            }

            if ((_phase == ServerPhase.ToNode || _phase == ServerPhase.Gathering) &&
                (_targetNode == null || !_targetNode.IsAvailable))
            {
                StartTrip();
                return;
            }

            if (_phase == ServerPhase.Waiting)
            {
                _timer -= Time.deltaTime;
                if (_timer <= 0f)
                {
                    StartTrip();
                }
                return;
            }

            if (_phase == ServerPhase.Gathering)
            {
                _timer -= Time.deltaTime;
                if (_timer > 0f)
                {
                    return;
                }

                if (_targetNode == null)
                {
                    StartTrip();
                    return;
                }

                string itemId = _targetNode.ItemId;
                int gathered = _targetNode.Gather(gatherAmount);
                if (gathered <= 0)
                {
                    StartTrip();
                    return;
                }

                _carriedItemId = itemId;
                _carriedAmount += gathered;
                _phase = ServerPhase.ToHome;
                _timer = 0f;
                Replan();
                return;
            }

            if (_path.Count == 0)
            {
                // No route yet. Try again instead of walking through a wall.
                _timer -= Time.deltaTime;
                if (_timer <= 0f)
                {
                    Replan();
                }
                return;
            }

            if (!MoveTowards(_path[0]))
            {
                return;
            }

            _path.RemoveAt(0);
            if (_path.Count > 0)
            {
                return;
            }

            if (_phase == ServerPhase.ToNode)
            {
                _phase = ServerPhase.Gathering;
                _timer = gatherSeconds;
                return;
            }

            _timer -= Time.deltaTime;
            if (_timer > 0f)
            {
                return;
            }

            if (TryDeliverToClanStore())
            {
                StartTrip();
            }
            else
            {
                _timer = Mathf.Max(idleSeconds, 0.1f);
            }
        }

        private void HandleLandStateChanged()
        {
            _territoryDirty = true;
            _guardWallsDirty = true;
            _guardPostDirty = true;
        }

        private void HandleWallStateChanged()
        {
            _guardWallsDirty = true;
            _guardPostDirty = true;
        }

        private void SubscribeLandEvents()
        {
            if (_land == null || _landEventsSubscribed)
            {
                return;
            }

            _land.LandStateChanged += HandleLandStateChanged;
            _land.WallStateChanged += HandleWallStateChanged;
            _land.LandStateCleared += HandleLandStateChanged;
            _landEventsSubscribed = true;
        }

        private void UnsubscribeLandEvents()
        {
            if (_land != null && _landEventsSubscribed)
            {
                _land.LandStateChanged -= HandleLandStateChanged;
                _land.WallStateChanged -= HandleWallStateChanged;
                _land.LandStateCleared -= HandleLandStateChanged;
            }
            _landEventsSubscribed = false;
        }

        private bool EnsureRoutingReferences()
        {
            if (_grid == null)
            {
                _grid = FindAnyObjectByType<HexGridManager>();
            }

            if (_land == null)
            {
                _land = FindAnyObjectByType<NetLandManager>();
            }
            SubscribeLandEvents();

            if (!_hasGroundY)
            {
                _groundY = transform.position.y;
                _hasGroundY = true;
            }

            return _grid != null && _land != null;
        }

        private void StartTrip()
        {
            if (_carriedAmount > 0)
            {
                _phase = ServerPhase.ToHome;
                _timer = 0f;
                Replan();
                return;
            }

            _selectedItemId = GetSelectedItemId();
            _targetNode = null;
            Vector3 origin = transform.position;
            var candidates = new List<ResourceNode>();
            ResourceNode[] nodes = FindObjectsByType<ResourceNode>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < nodes.Length; i++)
            {
                ResourceNode node = nodes[i];
                if (node == null || !node.IsAvailable || node.ItemId != _selectedItemId)
                {
                    continue;
                }

                if (IsInsideForeignLand(node.transform.position))
                {
                    continue;
                }

                candidates.Add(node);
            }

            candidates.Sort((a, b) => (a.transform.position - origin).sqrMagnitude
                .CompareTo((b.transform.position - origin).sqrMagnitude));

            for (int i = 0; i < candidates.Count; i++)
            {
                ResourceNode node = candidates[i];
                if (TryPlan(node.transform.position))
                {
                    _targetNode = node;
                    _phase = ServerPhase.ToNode;
                    _timer = 0f;
                    return;
                }
            }

            _phase = ServerPhase.Waiting;
            _timer = Mathf.Max(idleSeconds, 0.1f);
        }

        private void Replan()
        {
            if (_carriedAmount > 0)
            {
                _phase = ServerPhase.ToHome;
                if (TryPlan(HomePosition.Value))
                {
                    _timer = 0f;
                }
                else
                {
                    _timer = Mathf.Max(idleSeconds, 0.1f);
                }
                return;
            }

            if (_phase == ServerPhase.ToNode)
            {
                if (_targetNode == null ||
                    !_targetNode.IsAvailable ||
                    !TryPlan(_targetNode.transform.position))
                {
                    StartTrip();
                }
            }
            else if (!TryPlan(HomePosition.Value))
            {
                _timer = Mathf.Max(idleSeconds, 0.1f);
            }
        }

        private bool TerritoryChanged()
        {
            bool hasGate = _land.TryGetGateKey(OwnerId.Value, out WallEdgeKey gateKey);
            int owned = _land.CountOwnedBy(OwnerId.Value);
            bool changed = _territoryDirty ||
                hasGate != _knownHasGate ||
                (hasGate && !gateKey.Equals(_knownGateKey)) ||
                owned != _knownOwnedCount;
            _territoryDirty = false;
            _knownHasGate = hasGate;
            _knownGateKey = gateKey;
            _knownOwnedCount = owned;
            return changed;
        }

        private bool IsInsideForeignLand(Vector3 worldPosition)
        {
            HexCoord hex = _grid.WorldToHex(worldPosition);
            return _land.TryGetOwner(hex, out ulong ownerId) && ownerId != OwnerId.Value;
        }

        private bool IsOwnedByOwner(HexCoord hex)
        {
            return _land.TryGetOwner(hex, out ulong ownerId) && ownerId == OwnerId.Value;
        }

        private bool IsForeignOwned(HexCoord hex)
        {
            return _land.TryGetOwner(hex, out ulong ownerId) && ownerId != OwnerId.Value;
        }

        private bool IsAllowedHex(HexCoord hex, bool inside)
        {
            if (!_grid.Tiles.ContainsKey(hex))
            {
                return false;
            }

            bool ownedByOwner = IsOwnedByOwner(hex);
            if (inside)
            {
                return ownedByOwner;
            }

            return !_land.TryGetOwner(hex, out _);
        }

        private bool TryGetGateInfo(out Vector3 gatePosition, out HexCoord inner, out HexCoord outer)
        {
            gatePosition = default;
            inner = default;
            outer = default;
            if (!_land.TryGetGateKey(OwnerId.Value, out WallEdgeKey gateKey))
            {
                return false;
            }

            inner = gateKey.Hex;
            if (!_grid.Tiles.ContainsKey(inner) || !IsOwnedByOwner(inner))
            {
                return false;
            }

            Vector3 center = _grid.HexToWorld(inner);
            TerritoryGeometry.GetHexEdgeGeometry(
                center,
                _grid.HexRadius,
                gateKey.EdgeIndex,
                out _,
                out _,
                out Vector3 midpoint,
                out Vector3 outward);
            gatePosition = midpoint;

            Vector3 flatOutward = new Vector3(outward.x, 0f, outward.z);
            if (flatOutward.sqrMagnitude <= 1e-6f)
            {
                return false;
            }
            flatOutward.Normalize();

            float bestDot = float.NegativeInfinity;
            bool found = false;
            foreach (HexCoord step in _grid.NeighborDirections)
            {
                var neighbor = new HexCoord(inner.q + step.q, inner.r + step.r);
                if (!_grid.Tiles.ContainsKey(neighbor))
                {
                    continue;
                }

                Vector3 toNeighbor = _grid.HexToWorld(neighbor) - center;
                toNeighbor.y = 0f;
                if (toNeighbor.sqrMagnitude <= 1e-6f)
                {
                    continue;
                }

                float dot = Vector3.Dot(toNeighbor.normalized, flatOutward);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    outer = neighbor;
                    found = true;
                }
            }

            return found;
        }

        private bool TryPlan(Vector3 goal)
        {
            _path.Clear();
            if (_grid == null || _land == null)
            {
                return false;
            }

            HexCoord start = _grid.WorldToHex(transform.position);
            HexCoord end = _grid.WorldToHex(goal);
            if (IsForeignOwned(start) || IsForeignOwned(end))
            {
                _path.Clear();
                return false;
            }

            bool startInside = IsOwnedByOwner(start);
            bool endInside = IsOwnedByOwner(end);
            bool found;
            if (startInside == endInside)
            {
                found = AddHexRoute(start, end, startInside);
            }
            else
            {
                found = TryGetGateInfo(out Vector3 gate, out HexCoord inner, out HexCoord outer) &&
                    AddHexRoute(start, startInside ? inner : outer, startInside);
                if (found)
                {
                    _path.Add(gate);
                    found = AddHexRoute(endInside ? inner : outer, end, endInside);
                }
            }

            if (found)
            {
                _path.Add(goal);
                if (_path.Count >= 2 && SegmentStaysOnSide(transform.position, _path[1], startInside))
                {
                    _path.RemoveAt(0);
                }
            }
            else
            {
                _path.Clear();
            }
            return found;
        }

        // Checks the straight XZ segment against every hex the side may not enter.
        private bool SegmentStaysOnSide(Vector3 from, Vector3 to, bool inside)
        {
            float apothem = _grid.HexRadius * Mathf.Sqrt(3f) * 0.5f;
            foreach (var pair in _grid.Tiles)
            {
                HexCoord hex = pair.Key;
                bool ownedByOwner = IsOwnedByOwner(hex);
                bool anyOwner = _land.TryGetOwner(hex, out _);
                bool allowed = inside ? ownedByOwner : !anyOwner;
                if (allowed)
                {
                    continue;
                }

                if (SegmentIntersectsHex(from, to, _grid.HexToWorld(hex), apothem))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SegmentIntersectsHex(Vector3 from, Vector3 to, Vector3 center, float apothem)
        {
            float x0 = from.x - center.x;
            float z0 = from.z - center.z;
            float dx = to.x - from.x;
            float dz = to.z - from.z;
            float halfSqrt3 = Mathf.Sqrt(3f) * 0.5f;
            float tMin = 0f;
            float tMax = 1f;
            return ClipHexAxis(z0, dz, apothem, ref tMin, ref tMax)
                && ClipHexAxis(x0 * halfSqrt3 + z0 * 0.5f, dx * halfSqrt3 + dz * 0.5f, apothem, ref tMin, ref tMax)
                && ClipHexAxis(-x0 * halfSqrt3 + z0 * 0.5f, -dx * halfSqrt3 + dz * 0.5f, apothem, ref tMin, ref tMax);
        }

        private static bool ClipHexAxis(float start, float delta, float limit, ref float tMin, ref float tMax)
        {
            if (Mathf.Abs(delta) < 1e-6f)
            {
                return Mathf.Abs(start) <= limit;
            }

            float t1 = (-limit - start) / delta;
            float t2 = (limit - start) / delta;
            if (t1 > t2)
            {
                float swap = t1;
                t1 = t2;
                t2 = swap;
            }

            tMin = Mathf.Max(tMin, t1);
            tMax = Mathf.Min(tMax, t2);
            return tMin <= tMax;
        }

        // Breadth-first search through hexes on one side of the wall, adding their centres.
        private bool AddHexRoute(HexCoord from, HexCoord to, bool inside)
        {
            if (!IsAllowedHex(from, inside) || !IsAllowedHex(to, inside))
            {
                return false;
            }

            var cameFrom = new Dictionary<HexCoord, HexCoord> { { from, from } };
            var queue = new Queue<HexCoord>();
            queue.Enqueue(from);

            while (queue.Count > 0 && !cameFrom.ContainsKey(to))
            {
                HexCoord current = queue.Dequeue();
                foreach (HexCoord step in _grid.NeighborDirections)
                {
                    var next = new HexCoord(current.q + step.q, current.r + step.r);
                    if (cameFrom.ContainsKey(next) || !IsAllowedHex(next, inside))
                    {
                        continue;
                    }
                    cameFrom.Add(next, current);
                    queue.Enqueue(next);
                }
            }

            if (!cameFrom.ContainsKey(to))
            {
                return false;
            }

            int insertAt = _path.Count;
            for (HexCoord hex = to; ; hex = cameFrom[hex])
            {
                _path.Insert(insertAt, _grid.HexToWorld(hex));
                if (hex.Equals(from))
                {
                    return true;
                }
            }
        }

        private bool MoveTowards(Vector3 destination)
        {
            Vector3 current = new Vector3(transform.position.x, _groundY, transform.position.z);
            Vector3 target = new Vector3(destination.x, _groundY, destination.z);
            Vector3 next = Vector3.MoveTowards(current, target, moveSpeed * Time.deltaTime);
            next.y = _groundY;
            if (next != transform.position)
            {
                transform.position = next;
                Position.Value = next;
            }

            return Vector3.Distance(next, target) <= arrivalDistance;
        }

        private bool TryDeliverToClanStore()
        {
            if (_carriedAmount <= 0)
            {
                return true;
            }

            if (string.IsNullOrEmpty(_carriedItemId))
            {
                return false;
            }

            if (!NetResourceGatherer.ServerAddClanItemForOwner(
                    OwnerId.Value, _carriedItemId, _carriedAmount))
            {
                return false;
            }

            _carriedAmount = 0;
            _carriedItemId = null;
            return true;
        }

        private bool IsGatherer()
        {
            string job = CurrentJob.Value.ToString();
            return !string.IsNullOrEmpty(job) &&
                job.IndexOf("gather", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Server-only: advances this gatherer's selected resource to the next option.
        /// </summary>
        public bool ServerCycleGatherResource()
        {
            if (!IsServer || !IsGatherer() || GuardAssigned.Value)
            {
                return false;
            }

            GatherItemId.Value = new FixedString64Bytes(
                NpcHouseGatherResources.GetNext(GetSelectedItemId()));
            return true;
        }

        private string GetSelectedItemId()
        {
            return NpcHouseGatherResources.Normalize(GatherItemId.Value.ToString());
        }

        /// <summary>
        /// Server-only. Called before the NetworkObject is spawned so the initial
        /// state is included for existing clients and all late joiners.
        /// </summary>
        public void ConfigureServer(
            int npcId,
            ulong ownerId,
            bool isFemale,
            Vector3 position,
            Vector3 homePosition,
            Quaternion homeRotation,
            float visualScale,
            Color color,
            string stableId,
            string displayName,
            string currentJob,
            string gatherItemId = null)
        {
            NpcId.Value = npcId;
            OwnerId.Value = ownerId;
            IsFemale.Value = isFemale;
            Position.Value = position;
            HomePosition.Value = homePosition;
            HomeRotation.Value = homeRotation;
            VisualScale.Value = visualScale > 0f ? visualScale : 1f;
            NpcColor.Value = color;
            StableId.Value = string.IsNullOrEmpty(stableId)
                ? default
                : new FixedString64Bytes(stableId);
            DisplayName.Value = new FixedString64Bytes(displayName ?? string.Empty);
            CurrentJob.Value = new FixedString64Bytes(currentJob ?? "None");
            GatherItemId.Value = new FixedString64Bytes(
                NpcHouseGatherResources.Normalize(gatherItemId));
            if (!isFemale)
            {
                GuardRotation.Value = homeRotation;
                int clanLevel = NetLandPlayer.GetServerClanLevel(ownerId);
                float maxHp = ClanCombatScaling.ScaleDefenderHealth(
                    GuardBaseMaxHp,
                    clanLevel,
                    GuardHpBonusPerClanLevelAbove1);
                GuardMaxHealth.Value = maxHp;
                GuardHealth.Value = maxHp;
                GuardIsDown.Value = false;
                GuardAssigned.Value = false;
                GuardState.Value = (int)GuardMode.Idle;
            }
            ApplyVisuals();
        }

        public NpcData ToNpcData()
        {
            string stableId = StableId.Value.ToString();
            return new NpcData
            {
                NpcId = NpcId.Value,
                StableId = string.IsNullOrEmpty(stableId) ? null : stableId,
                Name = DisplayName.Value.ToString(),
                Position = Position.Value,
                HomePosition = HomePosition.Value,
                HomeRotation = HomeRotation.Value,
                OwnerId = OwnerId.Value,
                CurrentJob = CurrentJob.Value.ToString(),
                IsFemale = IsFemale.Value
            };
        }

        private void ApplyVisuals()
        {
            ApplyTransform();
            ApplyDisplayName();
            ApplyColor();
        }

        private void ApplyTransform()
        {
            float scale = VisualScale.Value > 0f ? VisualScale.Value : 1f;
            Quaternion rotation = IsFemale.Value ? HomeRotation.Value : GuardRotation.Value;
            transform.SetPositionAndRotation(Position.Value, rotation);
            transform.localScale = Vector3.one * scale;
        }

        private void ApplyDisplayName()
        {
            string displayName = DisplayName.Value.ToString();
            if (!string.IsNullOrEmpty(displayName))
            {
                gameObject.name = displayName;
            }
        }

        private void ApplyColor()
        {
            if (_renderer == null)
            {
                _renderer = GetComponent<Renderer>();
            }

            if (_renderer == null)
            {
                return;
            }

            if (_material == null)
            {
                _material = _renderer.material;
            }

            _material.color = NpcColor.Value;
        }

        private void HandleColorChanged(Color previous, Color current)
        {
            ApplyColor();
        }

        private void HandlePositionChanged(Vector3 previous, Vector3 current)
        {
            ApplyTransform();
        }

        private void HandleRotationChanged(Quaternion previous, Quaternion current)
        {
            ApplyTransform();
        }

        private void HandleScaleChanged(float previous, float current)
        {
            ApplyTransform();
        }

        private void HandleDisplayNameChanged(FixedString64Bytes previous, FixedString64Bytes current)
        {
            ApplyDisplayName();
        }

        private void HandleGuardHealthChanged(float previous, float current)
        {
            RefreshGuardHealthBar();
        }

        private void HandleGuardMaxHealthChanged(float previous, float current)
        {
            RefreshGuardHealthBar();
        }

        private void HandleGuardIsDownChanged(bool previous, bool current)
        {
            ApplyGuardPresentation();
        }

        private void HandleGuardAssignedChanged(bool previous, bool current)
        {
            ApplyGuardPresentation();
        }

        private void HandleGuardStateChanged(int previous, int current)
        {
            ApplyGuardPresentation();
        }

        private void HandleGuardRotationChanged(Quaternion previous, Quaternion current)
        {
            ApplyTransform();
        }

        private DefenderHandle GuardHandle => DefenderHandle.ForGuard(_guardStableId ?? string.Empty);

        private void InitializeGuardServer()
        {
            if (IsFemale.Value || _guardDefense != null)
            {
                return;
            }

            _guardStableId = StableId.Value.ToString();
            if (string.IsNullOrEmpty(_guardStableId))
            {
                _guardStableId = $"NetNpc-{NpcId.Value}";
            }

            _guardHomePosition = HomePosition.Value;
            _guardHomeRotation = HomeRotation.Value;
            _guardIdleJob = CurrentJob.Value.ToString();
            if (string.IsNullOrEmpty(_guardIdleJob))
            {
                _guardIdleJob = "None";
            }

            _guardSlotIndex = -1;
            _guardClanLevel = NetLandPlayer.GetServerClanLevel(OwnerId.Value);
            _guardDefense = new GateDefenseSession(
                GuardHealFractionPerSecond,
                GuardHealDelaySeconds,
                GuardKnockoutSeconds,
                GuardBossRestSeconds);
            _guardDefense.RegisterOrUpdateMaxHp(GuardHandle, CalculateGuardMaxHp(_guardClanLevel));
            _guardPostDirty = false;
            _guardWallsDirty = true;
            _guardHasPost = false;
            _guardAtHomeSet = true;
            SyncGuardHealthFromDefense();
        }

        private float CalculateGuardMaxHp(int clanLevel)
        {
            return ClanCombatScaling.ScaleDefenderHealth(
                GuardBaseMaxHp,
                clanLevel,
                GuardHpBonusPerClanLevelAbove1);
        }

        private void UpdateGuardClanLevel()
        {
            int level = NetLandPlayer.GetServerClanLevel(OwnerId.Value);
            if (level == _guardClanLevel)
            {
                return;
            }

            _guardClanLevel = level;
            if (_guardDefense != null)
            {
                _guardDefense.SetMaxHp(GuardHandle, CalculateGuardMaxHp(level));
                SyncGuardHealthFromDefense();
            }
        }

        private void SyncGuardHealthFromDefense()
        {
            if (_guardDefense == null ||
                !_guardDefense.TryGetHealth(
                    GuardHandle,
                    out GateDefenseSession.HealthSnapshot snapshot))
            {
                return;
            }

            GuardMaxHealth.Value = snapshot.MaxHp;
            GuardHealth.Value = snapshot.CurrentHp;
            GuardIsDown.Value = snapshot.IsDown;
            RefreshGuardHealthBar();
        }

        /// <summary>
        /// Computes the owner's gate frame from the networked gate key and hex geometry.
        /// </summary>
        public static bool TryGetGateFrame(
            NetLandManager land,
            HexGridManager grid,
            ulong ownerId,
            out GateFrame frame)
        {
            frame = default;
            if (land == null || grid == null ||
                !land.TryGetGateKey(ownerId, out WallEdgeKey gateKey))
            {
                return false;
            }

            HexCoord inner = gateKey.Hex;
            if (!grid.Tiles.ContainsKey(inner))
            {
                return false;
            }

            Vector3 center = grid.HexToWorld(inner);
            TerritoryGeometry.GetHexEdgeGeometry(
                center,
                grid.HexRadius,
                gateKey.EdgeIndex,
                out Vector3 start,
                out Vector3 end,
                out Vector3 midpoint,
                out Vector3 outward);
            if (!TerritoryGeometry.TryCalculateGateFrame(
                    start,
                    end,
                    midpoint,
                    outward,
                    NetLandWallRules.GateWidth,
                    out Vector3 frameMidpoint,
                    out Vector3 alongWall,
                    out Vector3 frameOutward,
                    out float clearWidth))
            {
                return false;
            }

            frame = new GateFrame(frameMidpoint, alongWall, frameOutward, clearWidth);
            return true;
        }

        private bool TryRefreshGuardPostServer()
        {
            if (_grid == null || _land == null ||
                !TryGetGateFrame(_land, _grid, OwnerId.Value, out GateFrame frame))
            {
                return false;
            }

            int slot = _guardSlotIndex;
            if (slot < 0 || slot >= GateAssignmentRules.MaxGuardCount)
            {
                return false;
            }

            float scale = VisualScale.Value > 0f ? VisualScale.Value : 1f;
            if (!GateAssignmentRules.TryCalculateGuardStation(
                    frame,
                    slot,
                    scale,
                    GuardClearance,
                    out Vector3 post,
                    out Quaternion rotation))
            {
                return false;
            }

            _guardPostDirty = false;
            bool postChanged = !_guardHasPost ||
                (post - _guardPostPosition).sqrMagnitude > 0.000001f ||
                Quaternion.Angle(rotation, _guardPostRotation) > 0.01f;
            if (postChanged)
            {
                _guardPostPosition = post;
                _guardPostRotation = rotation;
                _guardHasPost = true;
                _guardAtHomeSet = false;
                CancelGuardStateServer();
                TeleportGuard(post, rotation);
                if (GuardState.Value != (int)GuardMode.Down)
                {
                    GuardState.Value = (int)GuardMode.Guarding;
                }
            }

            if (CurrentJob.Value.ToString() != GuardJob)
            {
                CurrentJob.Value = new FixedString64Bytes(GuardJob);
            }
            SetGuardCollidersEnabled(false);
            return true;
        }

        private void HandleGuardNoGate()
        {
            bool wasPosted = _guardHasPost;
            _guardHasPost = false;
            _guardPostDirty = false;
            CancelGuardStateServer();
            SetGuardCollidersEnabled(true);
            if (wasPosted || !_guardAtHomeSet)
            {
                _guardAtHomeSet = true;
                GuardRotation.Value = _guardHomeRotation;
                Position.Value = _guardHomePosition;
                transform.SetPositionAndRotation(_guardHomePosition, _guardHomeRotation);
            }

            if (CurrentJob.Value.ToString() != _guardIdleJob)
            {
                CurrentJob.Value = new FixedString64Bytes(_guardIdleJob ?? "None");
            }
            if (GuardState.Value != (int)GuardMode.Idle)
            {
                GuardState.Value = (int)GuardMode.Idle;
            }
            ApplyGuardPresentation();
        }

        /// <summary>
        /// Server-only: assigns this male NPC to a gate station slot.
        /// </summary>
        public bool ServerTryAssignGuard(int slotIndex)
        {
            if (!IsServer || !IsSpawned || IsFemale.Value || GuardAssigned.Value)
            {
                return false;
            }

            if (slotIndex < 0 || slotIndex >= GateAssignmentRules.MaxGuardCount)
            {
                return false;
            }

            if (!EnsureRoutingReferences() ||
                !TryGetGateFrame(_land, _grid, OwnerId.Value, out GateFrame frame))
            {
                return false;
            }

            float scale = VisualScale.Value > 0f ? VisualScale.Value : 1f;
            if (!GateAssignmentRules.TryCalculateGuardStation(
                    frame,
                    slotIndex,
                    scale,
                    GuardClearance,
                    out Vector3 post,
                    out Quaternion rotation))
            {
                return false;
            }

            if (_guardDefense == null)
            {
                InitializeGuardServer();
            }

            _guardSlotIndex = slotIndex;
            _guardClanLevel = NetLandPlayer.GetServerClanLevel(OwnerId.Value);
            if (_guardDefense != null)
            {
                _guardDefense.RegisterOrUpdateMaxHp(GuardHandle, CalculateGuardMaxHp(_guardClanLevel));
                SyncGuardHealthFromDefense();
            }

            _guardPostPosition = post;
            _guardPostRotation = rotation;
            _guardHasPost = true;
            _guardAtHomeSet = false;
            _guardPostDirty = false;
            _guardWallsDirty = true;
            CancelGuardStateServer();
            GuardState.Value = GuardIsDown.Value ? (int)GuardMode.Down : (int)GuardMode.Guarding;
            GuardAssigned.Value = true;
            TeleportGuard(post, rotation);
            SetGuardCollidersEnabled(false);
            if (CurrentJob.Value.ToString() != GuardJob)
            {
                CurrentJob.Value = new FixedString64Bytes(GuardJob);
            }
            ApplyGuardPresentation();
            return true;
        }

        /// <summary>
        /// Server-only: removes this NPC from gate duty and returns it to normal work.
        /// </summary>
        public bool ServerRemoveGuard()
        {
            if (!IsServer || !IsSpawned || IsFemale.Value || !GuardAssigned.Value)
            {
                return false;
            }

            CancelGuardStateServer();
            _guardHasPost = false;
            _guardPostDirty = false;
            _guardAtHomeSet = true;
            _guardSlotIndex = -1;
            if (_guardDefense != null)
            {
                _guardDefense.Reset();
                _guardDefense.RegisterOrUpdateMaxHp(GuardHandle, CalculateGuardMaxHp(_guardClanLevel));
                SyncGuardHealthFromDefense();
            }

            GuardRotation.Value = _guardHomeRotation;
            Position.Value = _guardHomePosition;
            transform.SetPositionAndRotation(_guardHomePosition, _guardHomeRotation);
            if (CurrentJob.Value.ToString() != _guardIdleJob)
            {
                CurrentJob.Value = new FixedString64Bytes(_guardIdleJob ?? "None");
            }
            GuardState.Value = (int)GuardMode.Idle;
            GuardAssigned.Value = false;
            SetGuardCollidersEnabled(true);
            ApplyGuardPresentation();
            return true;
        }

        private void ServerGuardTick()
        {
            if (!EnsureRoutingReferences())
            {
                return;
            }

            if (_guardDefense == null)
            {
                InitializeGuardServer();
            }

            if (!GuardAssigned.Value)
            {
                return;
            }

            float deltaTime = Time.deltaTime;
            if (_guardDefense != null)
            {
                _guardDefense.Tick(deltaTime);
            }
            UpdateGuardClanLevel();
            SyncGuardHealthFromDefense();

            if (!TryRefreshGuardPostServer())
            {
                HandleGuardNoGate();
                return;
            }

            if (GuardIsDown.Value)
            {
                if (GuardState.Value != (int)GuardMode.Down)
                {
                    CancelGuardStateServer();
                    SnapGuardToPostIfNeeded();
                    GuardState.Value = (int)GuardMode.Down;
                }
                else
                {
                    SnapGuardToPostIfNeeded();
                }
                return;
            }

            if (GuardState.Value == (int)GuardMode.Down)
            {
                CancelGuardStateServer();
                SnapGuardToPostIfNeeded();
                GuardState.Value = (int)GuardMode.Guarding;
            }

            if (_guardCooldownRemaining > 0f)
            {
                _guardCooldownRemaining = Mathf.Max(0f, _guardCooldownRemaining - deltaTime);
            }

            Vector3 currentPosition = transform.position;
            currentPosition.y = _guardPostPosition.y;
            if (_guardTargetMonster != null || _guardTargetPlayer != null || _guardTargetVampire != null)
            {
                if (!IsGuardTargetValid())
                {
                    BeginGuardReturn();
                }
                else
                {
                    Vector3 targetPosition = GetGuardTargetPosition();
                    if (IsBeyondGuardLeash(targetPosition) ||
                        IsGuardPathBlocked(currentPosition, targetPosition))
                    {
                        BeginGuardReturn();
                    }
                    else
                    {
                        UpdateGuardChase(currentPosition, targetPosition, deltaTime);
                        return;
                    }
                }
            }

            if (_guardReturning)
            {
                UpdateGuardReturn(currentPosition, deltaTime);
                return;
            }

            SnapGuardToPostIfNeeded();
            if (FindGuardTarget())
            {
                _guardReturning = false;
                _guardCooldownRemaining = 0f;
                GuardState.Value = (int)GuardMode.Chasing;
            }
            else if (GuardState.Value != (int)GuardMode.Guarding)
            {
                GuardState.Value = (int)GuardMode.Guarding;
            }
        }

        private void SnapGuardToPostIfNeeded()
        {
            if (!_guardHasPost || IsGuardAtPostServer())
            {
                return;
            }

            SnapGuardToPostServer();
        }

        private bool IsGuardAtPostServer()
        {
            return FlatDistance(transform.position, _guardPostPosition) <= 0.001f &&
                   Quaternion.Angle(transform.rotation, _guardPostRotation) <= 0.01f;
        }

        private void UpdateGuardChase(Vector3 currentPosition, Vector3 targetPosition, float deltaTime)
        {
            FaceGuardToward(currentPosition, targetPosition);
            float distance = FlatDistance(currentPosition, targetPosition);
            if (distance <= GuardAttackRange)
            {
                float attackDamage = ClanCombatScaling.ScaleDamage(
                    GuardAttackDamage,
                    _guardClanLevel);
                if (_guardCooldownRemaining <= 0f && attackDamage > 0f)
                {
                    ApplyGuardAttack(attackDamage);
                    _guardCooldownRemaining = GuardAttackInterval;
                    if (!IsGuardTargetValid())
                    {
                        BeginGuardReturn();
                    }
                }
                return;
            }

            float step = GuardMoveSpeed * deltaTime;
            if (step <= 0f)
            {
                return;
            }

            Vector3 desired = Vector3.MoveTowards(currentPosition, targetPosition, step);
            desired.y = _guardPostPosition.y;
            desired = ClampGuardToLeash(desired);
            if (!CanGuardOccupy(currentPosition, desired))
            {
                return;
            }

            SetGuardPositionAndFacing(desired, currentPosition, desired);
            if (GuardState.Value != (int)GuardMode.Chasing)
            {
                GuardState.Value = (int)GuardMode.Chasing;
            }
        }

        private void ApplyGuardAttack(float attackDamage)
        {
            if (_guardTargetMonster != null)
            {
                _guardTargetMonster.TakeDamageFromDefender(attackDamage, OwnerId.Value, this);
                return;
            }

            if (_guardTargetPlayer != null)
            {
                _guardTargetPlayer.ApplyDamage(attackDamage);
                return;
            }

            if (_guardTargetVampire != null)
            {
                _guardTargetVampire.TakeDamage(attackDamage, OwnerId.Value);
            }
        }

        private void UpdateGuardReturn(Vector3 currentPosition, float deltaTime)
        {
            Vector3 postPosition = _guardPostPosition;
            if (FlatDistance(currentPosition, postPosition) <= 0.001f)
            {
                SnapGuardToPostServer();
                _guardReturning = false;
                if (GuardState.Value != (int)GuardMode.Guarding)
                {
                    GuardState.Value = (int)GuardMode.Guarding;
                }
                return;
            }

            float moveStep = GuardMoveSpeed * deltaTime;
            if (moveStep <= 0f)
            {
                return;
            }

            Vector3 nextPosition = MoveGuardTowardPost(currentPosition, moveStep);
            if ((nextPosition - currentPosition).sqrMagnitude <= 0.0000001f)
            {
                return;
            }

            SetGuardPositionAndFacing(nextPosition, currentPosition, nextPosition);
            if (FlatDistance(nextPosition, postPosition) <= 0.001f)
            {
                SnapGuardToPostServer();
                _guardReturning = false;
                if (GuardState.Value != (int)GuardMode.Guarding)
                {
                    GuardState.Value = (int)GuardMode.Guarding;
                }
            }
            else if (GuardState.Value != (int)GuardMode.Returning)
            {
                GuardState.Value = (int)GuardMode.Returning;
            }
        }

        private Vector3 MoveGuardTowardPost(Vector3 currentPosition, float step)
        {
            Vector3 postPosition = _guardPostPosition;
            Vector3 direction = postPosition - currentPosition;
            direction.y = 0f;
            float distance = direction.magnitude;
            if (distance <= 0.0001f)
            {
                return currentPosition;
            }

            float stepLength = Mathf.Min(step, distance);
            Vector3 unit = direction / distance;
            Vector3 desired = currentPosition + unit * stepLength;
            desired.y = postPosition.y;
            desired = ClampGuardToLeash(desired);
            if (CanGuardOccupy(currentPosition, desired))
            {
                return desired;
            }

            for (int i = 0; i < GuardReturnAngles.Length; i++)
            {
                Vector3 rotated = Quaternion.Euler(0f, GuardReturnAngles[i], 0f) * unit;
                Vector3 candidate = currentPosition + rotated * stepLength;
                candidate.y = postPosition.y;
                candidate = ClampGuardToLeash(candidate);
                if (CanGuardOccupy(currentPosition, candidate))
                {
                    return candidate;
                }
            }

            return currentPosition;
        }

        private bool FindGuardTarget()
        {
            Vector3 rangeCenter = _guardPostPosition;
            float maxDistanceSq = GuardDetectionRange * GuardDetectionRange;
            NetWildMonster bestMonster = null;
            NetPlayerCombat bestPlayer = null;
            NetVampireRaider bestVampire = null;
            float bestDistanceSq = float.PositiveInfinity;
            NetWildMonster[] monsters = FindObjectsByType<NetWildMonster>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < monsters.Length; i++)
            {
                NetWildMonster monster = monsters[i];
                if (!IsGuardMonsterTarget(monster))
                {
                    continue;
                }

                Vector3 monsterPosition = monster.transform.position;
                float deltaX = monsterPosition.x - rangeCenter.x;
                float deltaZ = monsterPosition.z - rangeCenter.z;
                float distanceSq = deltaX * deltaX + deltaZ * deltaZ;
                if (distanceSq > maxDistanceSq || distanceSq >= bestDistanceSq)
                {
                    continue;
                }

                if (IsGuardPathBlocked(rangeCenter, monsterPosition))
                {
                    continue;
                }

                bestMonster = monster;
                bestPlayer = null;
                bestVampire = null;
                bestDistanceSq = distanceSq;
            }

            NetPlayerCombat[] players = FindObjectsByType<NetPlayerCombat>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < players.Length; i++)
            {
                NetPlayerCombat player = players[i];
                if (!IsGuardPlayerTarget(player))
                {
                    continue;
                }

                Vector3 playerPosition = player.transform.position;
                float deltaX = playerPosition.x - rangeCenter.x;
                float deltaZ = playerPosition.z - rangeCenter.z;
                float distanceSq = deltaX * deltaX + deltaZ * deltaZ;
                if (distanceSq > maxDistanceSq || distanceSq >= bestDistanceSq)
                {
                    continue;
                }

                if (IsGuardPathBlocked(rangeCenter, playerPosition))
                {
                    continue;
                }

                bestPlayer = player;
                bestMonster = null;
                bestVampire = null;
                bestDistanceSq = distanceSq;
            }

            NetVampireRaider[] vampires = FindObjectsByType<NetVampireRaider>(
                FindObjectsInactive.Exclude,
                FindObjectsSortMode.None);
            for (int i = 0; i < vampires.Length; i++)
            {
                NetVampireRaider vampire = vampires[i];
                if (!IsGuardVampireTarget(vampire))
                {
                    continue;
                }

                Vector3 vampirePosition = vampire.transform.position;
                float deltaX = vampirePosition.x - rangeCenter.x;
                float deltaZ = vampirePosition.z - rangeCenter.z;
                float distanceSq = deltaX * deltaX + deltaZ * deltaZ;
                if (distanceSq > maxDistanceSq || distanceSq >= bestDistanceSq)
                {
                    continue;
                }

                if (IsGuardPathBlocked(rangeCenter, vampirePosition))
                {
                    continue;
                }

                bestVampire = vampire;
                bestMonster = null;
                bestPlayer = null;
                bestDistanceSq = distanceSq;
            }

            _guardTargetMonster = bestMonster;
            _guardTargetPlayer = bestPlayer;
            _guardTargetVampire = bestVampire;
            return bestMonster != null || bestPlayer != null || bestVampire != null;
        }

        private static bool IsGuardVampireTarget(NetVampireRaider vampire)
        {
            return vampire != null &&
                   vampire.IsSpawned &&
                   vampire.IsAlive;
        }

        private bool IsGuardMonsterTarget(NetWildMonster monster)
        {
            if (monster == null ||
                !monster.IsSpawned ||
                !monster.IsAlive ||
                monster.Species != MonsterSpecies.Dog)
            {
                return false;
            }

            if (monster.IsGateDisplay && monster.GateDefenseOwnerKey == OwnerId.Value)
            {
                return false;
            }

            return true;
        }

        private bool IsGuardPlayerTarget(NetPlayerCombat player)
        {
            return player != null &&
                   player.IsSpawned &&
                   player.IsAlive &&
                   !player.IsRespawnProtected &&
                   NetPlayerIdentity.ResolveOwnerKey(player) != OwnerId.Value;
        }

        private bool IsGuardTargetValid()
        {
            if (_guardTargetMonster != null)
            {
                return IsGuardMonsterTarget(_guardTargetMonster);
            }

            if (_guardTargetPlayer != null)
            {
                return IsGuardPlayerTarget(_guardTargetPlayer);
            }

            if (_guardTargetVampire != null)
            {
                return IsGuardVampireTarget(_guardTargetVampire);
            }

            return false;
        }

        private Vector3 GetGuardTargetPosition()
        {
            if (_guardTargetMonster != null)
            {
                return _guardTargetMonster.transform.position;
            }

            if (_guardTargetPlayer != null)
            {
                return _guardTargetPlayer.transform.position;
            }

            if (_guardTargetVampire != null)
            {
                return _guardTargetVampire.transform.position;
            }

            return _guardPostPosition;
        }

        private bool IsBeyondGuardLeash(Vector3 position)
        {
            return FlatDistance(_guardPostPosition, position) > GuardLeashRange;
        }

        private bool CanGuardOccupy(Vector3 from, Vector3 to)
        {
            if (_grid == null || _land == null)
            {
                return false;
            }

            if (_land.TryGetOwner(_grid.WorldToHex(to), out _))
            {
                return false;
            }

            return !IsGuardPathBlocked(from, to);
        }

        private bool IsGuardPathBlocked(Vector3 from, Vector3 to)
        {
            return _land != null && _land.ServerIsMovementBlockedByWall(from, to);
        }

        private void RefreshGuardWallSegments()
        {
            _guardWallSegments.Clear();
            _guardWallsDirty = false;
            if (_land == null || _grid == null)
            {
                return;
            }

            var owners = new List<ulong>();
            _land.CopyOwnerIds(owners);
            if (owners.Count == 0)
            {
                return;
            }

            HashSet<HexCoord> outsideHexes = LandPurchaseRules.FindOutsideHexes(
                _grid.Tiles,
                _grid.NeighborDirections);
            var exposedKeys = new List<WallEdgeKey>();
            var validGateKeys = new HashSet<WallEdgeKey>();
            for (int i = 0; i < owners.Count; i++)
            {
                ulong ownerId = owners[i];
                NetLandWallRules.BuildOwnerPerimeter(
                    _grid.Tiles,
                    _grid.NeighborDirections,
                    ownerId,
                    outsideHexes,
                    exposedKeys,
                    validGateKeys);
                bool hasGate = _land.TryGetGateKey(ownerId, out WallEdgeKey gateKey);
                for (int j = 0; j < exposedKeys.Count; j++)
                {
                    WallEdgeKey key = exposedKeys[j];
                    if (hasGate && ownerId == OwnerId.Value && key.Equals(gateKey))
                    {
                        continue;
                    }

                    if (_land.TryGetWallHp(ownerId, key, out float hp) && hp <= 0f)
                    {
                        continue;
                    }

                    TerritoryGeometry.GetHexEdgeGeometry(
                        _grid.HexToWorld(key.Hex),
                        _grid.HexRadius,
                        key.EdgeIndex,
                        out Vector3 start,
                        out Vector3 end,
                        out _,
                        out _);
                    _guardWallSegments.Add(new NetWildMonster.WallSegment2D(
                        new Vector2(start.x, start.z),
                        new Vector2(end.x, end.z)));
                }
            }
        }

        private Vector3 ClampGuardToLeash(Vector3 position)
        {
            Vector3 postPosition = _guardPostPosition;
            Vector3 offset = position - postPosition;
            offset.y = 0f;
            float distanceSq = offset.sqrMagnitude;
            float maxDistanceSq = GuardLeashRange * GuardLeashRange;
            if (distanceSq <= maxDistanceSq || distanceSq <= 0.000001f)
            {
                position.y = postPosition.y;
                return position;
            }

            float scale = GuardLeashRange / Mathf.Sqrt(distanceSq);
            Vector3 clamped = postPosition + offset * scale;
            clamped.y = postPosition.y;
            return clamped;
        }

        private void FaceGuardToward(Vector3 from, Vector3 to)
        {
            Vector3 look = to - from;
            look.y = 0f;
            if (look.sqrMagnitude <= 0.0001f)
            {
                return;
            }

            Quaternion rotation = Quaternion.LookRotation(look, Vector3.up);
            GuardRotation.Value = rotation;
            transform.rotation = rotation;
        }

        private void SetGuardPositionAndFacing(Vector3 position, Vector3 from, Vector3 to)
        {
            Vector3 look = to - from;
            look.y = 0f;
            Quaternion rotation = look.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(look, Vector3.up)
                : GuardRotation.Value;
            SetGuardTransform(position, rotation);
        }

        private void SetGuardTransform(Vector3 position, Quaternion rotation)
        {
            GuardRotation.Value = rotation;
            Position.Value = position;
            transform.SetPositionAndRotation(position, rotation);
        }

        private void TeleportGuard(Vector3 position, Quaternion rotation)
        {
            GuardRotation.Value = rotation;
            Position.Value = position;
            if (_networkTransform == null)
            {
                _networkTransform = GetComponent<NetworkTransform>();
            }

            if (_networkTransform != null)
            {
                _networkTransform.Teleport(position, rotation, transform.localScale);
            }
            else
            {
                transform.SetPositionAndRotation(position, rotation);
            }
        }

        private void SnapGuardToPostServer()
        {
            if (!_guardHasPost)
            {
                return;
            }

            SetGuardTransform(_guardPostPosition, _guardPostRotation);
        }

        private void BeginGuardReturn()
        {
            _guardTargetMonster = null;
            _guardTargetPlayer = null;
            _guardTargetVampire = null;
            _guardCooldownRemaining = 0f;
            _guardReturning = true;
            _path.Clear();
        }

        private void CancelGuardStateServer()
        {
            _guardTargetMonster = null;
            _guardTargetPlayer = null;
            _guardTargetVampire = null;
            _guardCooldownRemaining = 0f;
            _guardReturning = false;
            _path.Clear();
        }

        private void SetGuardCollidersEnabled(bool enabled)
        {
            if (enabled)
            {
                if (_guardColliders == null || _guardColliderEnabled == null)
                {
                    return;
                }

                for (int i = 0; i < _guardColliders.Length; i++)
                {
                    Collider collider = _guardColliders[i];
                    if (collider != null && i < _guardColliderEnabled.Length)
                    {
                        collider.enabled = _guardColliderEnabled[i];
                    }
                }
                return;
            }

            if (_guardColliders == null)
            {
                _guardColliders = GetComponentsInChildren<Collider>(true);
                _guardColliderEnabled = new bool[_guardColliders.Length];
                for (int i = 0; i < _guardColliders.Length; i++)
                {
                    Collider collider = _guardColliders[i];
                    _guardColliderEnabled[i] = collider != null && collider.enabled;
                }
            }

            for (int i = 0; i < _guardColliders.Length; i++)
            {
                Collider collider = _guardColliders[i];
                if (collider != null)
                {
                    collider.enabled = false;
                }
            }
        }

        private static float FlatDistance(Vector3 first, Vector3 second)
        {
            float deltaX = first.x - second.x;
            float deltaZ = first.z - second.z;
            return Mathf.Sqrt(deltaX * deltaX + deltaZ * deltaZ);
        }

        /// <summary>
        /// Server-only: returns whether another player can damage this guard right now.
        /// </summary>
        public bool ServerCanBeAttackedBy(ulong attackerOwnerKey)
        {
            return IsServer &&
                   IsSpawned &&
                   !IsFemale.Value &&
                   GuardAssigned.Value &&
                   attackerOwnerKey != OwnerId.Value &&
                   _guardHasPost &&
                   !GuardIsDown.Value &&
                   GuardHealth.Value > 0f &&
                   GuardState.Value != (int)GuardMode.Idle &&
                   GuardState.Value != (int)GuardMode.Down;
        }

        /// <summary>
        /// Server-only: returns whether a fighting wild Dog may target this guard.
        /// </summary>
        public bool ServerCanBeTargetedByDog()
        {
            return IsServer &&
                   IsSpawned &&
                   !IsFemale.Value &&
                   GuardAssigned.Value &&
                   _guardHasPost &&
                   !GuardIsDown.Value &&
                   GuardHealth.Value > 0f &&
                   GuardState.Value != (int)GuardMode.Idle &&
                   GuardState.Value != (int)GuardMode.Down;
        }

        /// <summary>
        /// Server-only: returns the defender handle and position for a vampire raider target.
        /// </summary>
        public bool ServerTryGetVampireDefender(out DefenderHandle handle, out Vector3 position)
        {
            handle = default;
            position = transform.position;
            if (!ServerCanBeTargetedByDog())
            {
                return false;
            }

            handle = GuardHandle;
            return true;
        }

        /// <summary>
        /// Server-only: applies vampire raider damage to a stationed guard.
        /// </summary>
        public bool ServerApplyVampireDamage(float amount)
        {
            return ServerApplyDogDamage(amount);
        }

        /// <summary>
        /// Server-only: applies retaliation damage from a Dog to a stationed guard.
        /// </summary>
        public bool ServerApplyDogDamage(float amount)
        {
            if (!IsServer || !IsSpawned || IsFemale.Value || _guardDefense == null ||
                amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return false;
            }

            if (!GuardAssigned.Value || !_guardHasPost || GuardIsDown.Value)
            {
                return false;
            }

            GateDefenseSession.DamageResult result = _guardDefense.ApplyDamage(GuardHandle, amount);
            if (!result.Applied)
            {
                return false;
            }

            if (result.KnockedOut)
            {
                CancelGuardStateServer();
                SnapGuardToPostServer();
                GuardState.Value = (int)GuardMode.Down;
            }

            SyncGuardHealthFromDefense();
            return true;
        }

        /// <summary>
        /// Server-only: applies player melee damage to a stationed guard.
        /// </summary>
        public bool ServerApplyDamage(float amount, ulong attackerOwnerKey)
        {
            if (!IsServer || !IsSpawned || IsFemale.Value || _guardDefense == null ||
                amount <= 0f || float.IsNaN(amount) || float.IsInfinity(amount))
            {
                return false;
            }

            if (attackerOwnerKey == OwnerId.Value || !GuardAssigned.Value || !_guardHasPost || GuardIsDown.Value)
            {
                return false;
            }

            GateDefenseSession.DamageResult result = _guardDefense.ApplyDamage(GuardHandle, amount);
            if (!result.Applied)
            {
                return false;
            }

            if (result.KnockedOut)
            {
                CancelGuardStateServer();
                SnapGuardToPostServer();
                GuardState.Value = (int)GuardMode.Down;
            }

            SyncGuardHealthFromDefense();
            return true;
        }

        private void ApplyGuardPresentation()
        {
            if (IsFemale.Value)
            {
                return;
            }

            ApplyTransform();
            SetGuardCollidersEnabled(GuardState.Value == (int)GuardMode.Idle);
            bool active = GuardAssigned.Value &&
                GuardMaxHealth.Value > 0f &&
                GuardState.Value != (int)GuardMode.Idle;
            if (active && _guardHealthBar == null)
            {
                _guardHealthBar = UnitHealthBar.Attach(gameObject, false, false, 0f);
            }
            RefreshGuardHealthBar();
        }

        private void RefreshGuardHealthBar()
        {
            if (IsFemale.Value || _guardHealthBar == null)
            {
                return;
            }

            bool active = GuardAssigned.Value &&
                GuardMaxHealth.Value > 0f &&
                GuardState.Value != (int)GuardMode.Idle;
            _guardHealthBar.SetHealth(GuardHealth.Value, GuardMaxHealth.Value);
            _guardHealthBar.SetKnockedOut(
                GuardIsDown.Value || GuardState.Value == (int)GuardMode.Down);
            _guardHealthBar.SetVisible(active);
        }
    }
}
