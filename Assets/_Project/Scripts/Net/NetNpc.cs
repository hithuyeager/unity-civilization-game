using System;
using System.Collections.Generic;
using Civilization.Building;
using Civilization.Clan;
using Civilization.Core;
using Civilization.World;
using Unity.Collections;
using Unity.Netcode;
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

        private readonly List<Vector3> _path = new List<Vector3>();
        private string _selectedItemId = NpcHouseGatherResources.DefaultItemId;
        private Renderer _renderer;
        private Material _material;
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
                if (_land != null)
                {
                    _land.LandStateChanged += HandleLandStateChanged;
                }
                _groundY = transform.position.y;
                _hasGroundY = true;
                _knownHasGate = false;
                _knownGateKey = default;
                _knownOwnedCount = 0;
                _territoryDirty = false;
            }
        }

        public override void OnNetworkDespawn()
        {
            NpcColor.OnValueChanged -= HandleColorChanged;
            Position.OnValueChanged -= HandlePositionChanged;
            HomeRotation.OnValueChanged -= HandleRotationChanged;
            VisualScale.OnValueChanged -= HandleScaleChanged;
            DisplayName.OnValueChanged -= HandleDisplayNameChanged;
            if (_land != null)
            {
                _land.LandStateChanged -= HandleLandStateChanged;
                _land = null;
            }
            _grid = null;
            _path.Clear();
            _hasGroundY = false;
        }

        private void Update()
        {
            if (!IsSpawned || !IsServer || !IsGatherer())
            {
                return;
            }

            ServerTick();
        }

        private void ServerTick()
        {
            if (!EnsureRoutingReferences())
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
                if (_land != null)
                {
                    _land.LandStateChanged += HandleLandStateChanged;
                }
            }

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
            if (!IsServer || !IsGatherer())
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
            transform.SetPositionAndRotation(Position.Value, HomeRotation.Value);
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
    }
}
