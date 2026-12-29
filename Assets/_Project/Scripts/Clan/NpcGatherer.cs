using System.Collections.Generic;
using Civilization.Building;
using Civilization.Core;
using Civilization.Player;
using Civilization.World;
using UnityEngine;

namespace Civilization.Clan
{
    /// <summary>
    /// Gathers Wood and delivers it Home. Routes hex by hex so walls are only crossed at the gate.
    /// </summary>
    public sealed class NpcGatherer : MonoBehaviour
    {
        [SerializeField, Min(0.1f)] private float moveSpeed = 3f;
        [SerializeField, Min(0.1f)] private float gatherSeconds = 1f;
        [SerializeField, Min(0.1f)] private float arrivalDistance = 0.25f;
        [SerializeField, Min(1)] private int woodPerGather = 2;

        private readonly List<Vector3> _path = new List<Vector3>();
        private LandPurchaseManager _land;
        private HexGridManager _grid;
        private BuildManager _buildManager;
        private PlayerInventory _inventory;
        private Vector3 _housePosition;
        private ResourceNode _targetNode;
        private Phase _phase = Phase.Waiting;
        private float _timer;
        private Vector3 _knownGate;
        private int _knownOwnedCount;

        private enum Phase { Waiting, ToNode, Gathering, ToHome }

        public void Initialize(
            Vector3 housePosition,
            LandPurchaseManager landPurchaseManager,
            BuildManager buildManager,
            PlayerInventory inventory)
        {
            _housePosition = housePosition;
            _land = landPurchaseManager;
            _buildManager = buildManager;
            _inventory = inventory;
            _grid = FindAnyObjectByType<HexGridManager>();
            _timer = 0f; // Plan on the first Update, after walls have been rebuilt.
        }

        private Vector3 HomePosition =>
            _buildManager != null && _buildManager.Home != null
                ? _buildManager.Home.transform.position
                : _housePosition;

        private void Update()
        {
            if (_inventory == null || _grid == null || _land == null)
            {
                return;
            }

            if (TerritoryChanged() && (_phase == Phase.ToNode || _phase == Phase.ToHome))
            {
                Replan();
            }

            if (_phase == Phase.Waiting)
            {
                _timer -= Time.deltaTime;
                if (_timer <= 0f)
                {
                    StartTrip();
                }
                return;
            }

            if (_phase == Phase.Gathering)
            {
                _timer -= Time.deltaTime;
                if (_timer <= 0f)
                {
                    if (_targetNode != null)
                    {
                        int gathered = _targetNode.Gather(woodPerGather);
                        if (gathered > 0)
                        {
                            _inventory.TryAdd(ItemIds.Wood, gathered);
                        }
                    }
                    _phase = Phase.ToHome;
                    Replan();
                }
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

            Vector3 target = new Vector3(_path[0].x, transform.position.y, _path[0].z);
            transform.position = Vector3.MoveTowards(transform.position, target, moveSpeed * Time.deltaTime);
            if (Vector3.Distance(transform.position, target) > arrivalDistance)
            {
                return;
            }

            _path.RemoveAt(0);
            if (_path.Count > 0)
            {
                return;
            }

            if (_phase == Phase.ToNode)
            {
                _phase = Phase.Gathering;
                _timer = gatherSeconds;
            }
            else
            {
                StartTrip();
            }
        }

        private void StartTrip()
        {
            Vector3 origin = transform.position;
            var nodes = new List<ResourceNode>();
            foreach (ResourceNode node in FindObjectsByType<ResourceNode>(FindObjectsInactive.Exclude))
            {
                if (node.ItemId == ItemIds.Wood && node.RemainingAmount > 0)
                {
                    nodes.Add(node);
                }
            }
            nodes.Sort((a, b) => (a.transform.position - origin).sqrMagnitude
                .CompareTo((b.transform.position - origin).sqrMagnitude));

            foreach (ResourceNode node in nodes)
            {
                if (TryPlan(node.transform.position))
                {
                    _targetNode = node;
                    _phase = Phase.ToNode;
                    return;
                }
            }

            _phase = Phase.Waiting;
            _timer = 2f;
        }

        private void Replan()
        {
            if (_phase == Phase.ToNode)
            {
                if (_targetNode == null || !TryPlan(_targetNode.transform.position))
                {
                    StartTrip();
                }
            }
            else if (!TryPlan(HomePosition))
            {
                _timer = 2f;
            }
        }

        private bool TerritoryChanged()
        {
            _land.TryGetGatePosition(out Vector3 gate);
            int owned = 0;
            foreach (var tile in _grid.Tiles.Values)
            {
                if (tile.IsOwned)
                {
                    owned++;
                }
            }

            bool changed = gate != _knownGate || owned != _knownOwnedCount;
            _knownGate = gate;
            _knownOwnedCount = owned;
            return changed;
        }

        private bool TryPlan(Vector3 goal)
        {
            _path.Clear();
            if (!_land.TryGetGatePosition(out Vector3 gate))
            {
                _path.Add(goal); // No walls yet.
                return true;
            }

            HexCoord start = _grid.WorldToHex(transform.position);
            HexCoord end = _grid.WorldToHex(goal);
            bool startInside = _land.IsHexOwned(start);
            bool endInside = _land.IsHexOwned(end);

            bool found;
            if (startInside == endInside)
            {
                found = AddHexRoute(start, end, startInside);
            }
            else
            {
                found = TryGetGateHexes(gate, out HexCoord inner, out HexCoord outer)
                    && AddHexRoute(start, startInside ? inner : outer, startInside);
                if (found)
                {
                    _path.Add(gate);
                    found = AddHexRoute(endInside ? inner : outer, end, endInside);
                }
            }

            if (found)
            {
                _path.Add(goal);
            }
            else
            {
                _path.Clear();
            }
            return found;
        }

        // The gate sits on the edge shared by one owned and one unowned hex.
        private bool TryGetGateHexes(Vector3 gate, out HexCoord inner, out HexCoord outer)
        {
            inner = default;
            outer = default;
            bool hasInner = false;
            bool hasOuter = false;
            foreach (var pair in _grid.Tiles)
            {
                Vector3 offset = _grid.HexToWorld(pair.Key) - gate;
                offset.y = 0f;
                if (offset.magnitude > _grid.HexRadius * 0.95f)
                {
                    continue;
                }

                if (pair.Value.IsOwned)
                {
                    inner = pair.Key;
                    hasInner = true;
                }
                else
                {
                    outer = pair.Key;
                    hasOuter = true;
                }
            }
            return hasInner && hasOuter;
        }

        // Breadth-first search through hexes on one side of the wall, adding their centres.
        private bool AddHexRoute(HexCoord from, HexCoord to, bool inside)
        {
            var cameFrom = new Dictionary<HexCoord, HexCoord> { { from, from } };
            var queue = new Queue<HexCoord>();
            queue.Enqueue(from);

            while (queue.Count > 0 && !cameFrom.ContainsKey(to))
            {
                HexCoord current = queue.Dequeue();
                foreach (HexCoord step in _grid.NeighborDirections)
                {
                    var next = new HexCoord(current.q + step.q, current.r + step.r);
                    if (cameFrom.ContainsKey(next) || !_grid.Tiles.ContainsKey(next)
                        || _land.IsHexOwned(next) != inside)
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
    }
}